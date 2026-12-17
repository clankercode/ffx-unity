// FFXU (lane B416, save-editor-1): mod API 26 — read-only save-block inspection (ffxu.save.party, ffxu.save.omega,
// ffxu.save.ronso), cheat-gated save-block edits (ffxu.cheats.save_set_party_join, save_set_party_slot,
// save_set_chest, save_reset_omega_minigame, save_set_ronso_rage), and cheats-off section locking
// (ffxu.menu.section opts.cheats).
using System;
using System.Collections.Generic;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 26: save-block reader and typed edit queue for <c>ffxu.save</c> and <c>ffxu.cheats.save_*</c>. Kept apart
    /// from <see cref="IModServices"/> and <see cref="IModCheats"/> so older test fakes compile unchanged. Main thread only.
    /// </summary>
    public interface IModSaveEditor
    {
        /// <summary>Reads a save-editor section (<c>"party"</c>, <c>"omega"</c>) as JSON. False with no game loaded.</summary>
        bool SaveEditorState(string section, out string json);
        /// <summary>Queues a typed JSON edit request. Returns a ticket (&gt; 0), or 0 with <paramref name="error"/>.</summary>
        long SaveEditorApply(string requestJson, out string error);
        /// <summary>Ticket answer: 0 pending, 1 done (<paramref name="json"/> is native JSON), -1 unknown.</summary>
        int SaveEditorResult(long ticket, out string json);
    }

    public sealed partial class ModHost
    {
        private static readonly string[] SavePartyNames = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" };
        private static readonly Dictionary<string, int> SavePartyByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "tidus", 0 },
            { "yuna", 1 },
            { "auron", 2 },
            { "kimahri", 3 },
            { "wakka", 4 },
            { "lulu", 5 },
            { "rikku", 6 },
        };

        private void Api26(Mod m, Table ffxu)
        {
            var save = new Table(m.Script);
            save.Set("party", DynValue.NewCallback((c, a) => SaveReadParty(m), "party"));
            save.Set("omega", DynValue.NewCallback((c, a) => SaveReadOmega(m), "omega"));
            save.Set("ronso", DynValue.NewCallback((c, a) => SaveReadRonso(m), "ronso"));
            if (m.Manifest.Api >= 34) Api34Save(m, save); // lane B445 (room-flags)
            if (m.Manifest.Api >= 36) Api36Save(m, save); // lane B457
            if (m.Manifest.Api >= 39) Api39Save(m, save); // lane B484 (save-editor-2; 38 is B483 walk-model-mod)
            if (m.Manifest.Api >= 43) Api43Save(m, save); // lane B499 (save-editor-3; 40-42 elsewhere)
            if (m.Manifest.Api >= 47) Api47Save(m, save); // lane B518 (save-editor-5: blitzball)
            ffxu.Set("save", ReadOnly(m, save, "ffxu.save"));
        }

        private void Api26Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_party_join", DynValue.NewCallback((c, a) => SaveSetPartyJoin(m, a), "save_set_party_join"));
            cheats.Set("save_set_party_slot", DynValue.NewCallback((c, a) => SaveSetPartySlot(m, a), "save_set_party_slot"));
            cheats.Set("save_set_chest", DynValue.NewCallback((c, a) => SaveSetChest(m, a), "save_set_chest"));
            cheats.Set("save_reset_omega_minigame", DynValue.NewCallback((c, a) => SaveResetOmegaMinigame(m, a), "save_reset_omega_minigame"));
            cheats.Set("save_set_ronso_rage", DynValue.NewCallback((c, a) => SaveSetRonsoRage(m, a), "save_set_ronso_rage"));
            if (m.Manifest.Api >= 36) Api36Cheats(m, cheats); // lane B457
            if (m.Manifest.Api >= 39) Api39Cheats(m, cheats); // lane B484 (save-editor-2)
            if (m.Manifest.Api >= 43) Api43Cheats(m, cheats); // lane B499 (save-editor-3)
            if (m.Manifest.Api >= 47) Api47Cheats(m, cheats); // lane B518 (save-editor-5: blitzball)
        }

        // ---- ffxu.save (API 26, read-only, nil when no game is loaded) ----------------------------------------------

        private DynValue SaveReadParty(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("party", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);

            var membersTbl = new Table(script);
            if (root["members"] is JArray members)
            {
                int n = 0;
                foreach (var row in members)
                {
                    int idx = (int?)row["index"] ?? -1;
                    string name = LivePartyName(idx, (string)row["name"] ?? "");
                    var r = new Table(script);
                    r.Set("index", DynValue.NewNumber(idx));
                    r.Set("name", DynValue.NewString(name));
                    r.Set("flags", DynValue.NewNumber((int?)row["flags"] ?? 0));
                    r.Set("can_join", DynValue.NewBoolean((bool?)row["can_join"] == true));
                    r.Set("left", DynValue.NewBoolean((bool?)row["left"] == true));
                    r.Set("fixed", DynValue.NewBoolean((bool?)row["fixed"] == true));
                    r.Set("ever_joined", DynValue.NewBoolean((bool?)row["ever_joined"] == true));
                    r.Set("location", DynValue.NewString((string)row["location"] ?? "none"));
                    r.Set("slot", row["slot"] != null && row["slot"].Type != JTokenType.Null
                        ? DynValue.NewNumber((int)row["slot"]) : DynValue.Nil);
                    membersTbl.Set(++n, ReadOnly(m, r, "ffxu.save.party.members[" + n + "]"));
                }
            }
            tbl.Set("members", ReadOnly(m, membersTbl, "ffxu.save.party.members"));

            var frontTbl = new Table(script);
            if (root["front"] is JArray front)
            {
                for (int i = 0; i < front.Count; i++)
                    frontTbl.Set(i + 1, front[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)front[i]) : DynValue.Nil);
            }
            tbl.Set("front", ReadOnly(m, frontTbl, "ffxu.save.party.front"));

            var reserveTbl = new Table(script);
            if (root["reserve"] is JArray reserve)
            {
                for (int i = 0; i < reserve.Count; i++)
                    reserveTbl.Set(i + 1, DynValue.NewNumber((int)reserve[i]));
            }
            tbl.Set("reserve", ReadOnly(m, reserveTbl, "ffxu.save.party.reserve"));

            var aeonsTbl = new Table(script);
            if (root["aeons"] is JArray aeons)
            {
                int n = 0;
                foreach (var row in aeons)
                {
                    var r = new Table(script);
                    r.Set("index", DynValue.NewNumber((int?)row["index"] ?? -1));
                    r.Set("name", DynValue.NewString((string)row["name"] ?? ""));
                    r.Set("can_join", DynValue.NewBoolean((bool?)row["can_join"] == true));
                    r.Set("ever_joined", DynValue.NewBoolean((bool?)row["ever_joined"] == true));
                    aeonsTbl.Set(++n, ReadOnly(m, r, "ffxu.save.party.aeons[" + n + "]"));
                }
            }
            tbl.Set("aeons", ReadOnly(m, aeonsTbl, "ffxu.save.party.aeons"));
            return ReadOnly(m, tbl, "ffxu.save.party");
        }

        private DynValue SaveReadOmega(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("omega", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("current_map", DynValue.NewNumber((int?)root["current_map"] ?? 0));
            tbl.Set("in_omeg00", DynValue.NewBoolean((bool?)root["in_omeg00"] == true));
            tbl.Set("in_omeg01", DynValue.NewBoolean((bool?)root["in_omeg01"] == true));
            tbl.Set("last_save_sphere_omega", DynValue.NewBoolean((bool?)root["last_save_sphere_omega"] == true));
            tbl.Set("minigame_count", root["minigame_count"] != null && root["minigame_count"].Type == JTokenType.Integer
                ? DynValue.NewNumber((int)root["minigame_count"]) : DynValue.Nil);
            tbl.Set("minigame_next_reward", root["minigame_next_reward"] != null && root["minigame_next_reward"].Type == JTokenType.String
                ? DynValue.NewString((string)root["minigame_next_reward"]) : DynValue.Nil);

            var rewardsTbl = new Table(script);
            if (root["minigame_rewards"] is JArray rewards)
            {
                for (int i = 0; i < rewards.Count; i++)
                    rewardsTbl.Set(i + 1, DynValue.NewString((string)rewards[i] ?? ""));
            }
            tbl.Set("minigame_rewards", ReadOnly(m, rewardsTbl, "ffxu.save.omega.minigame_rewards"));

            var chestsTbl = new Table(script);
            if (root["chests"] is JArray chests)
            {
                int n = 0;
                foreach (var row in chests)
                {
                    var r = new Table(script);
                    r.Set("id", DynValue.NewString((string)row["id"] ?? ""));
                    r.Set("area", DynValue.NewString((string)row["area"] ?? ""));
                    r.Set("room", DynValue.NewString((string)row["room"] ?? ""));
                    r.Set("map", DynValue.NewNumber((int?)row["map"] ?? 0));
                    r.Set("label", DynValue.NewString((string)row["label"] ?? ""));
                    r.Set("opened", DynValue.NewBoolean((bool?)row["opened"] == true));
                    r.Set("gives", DynValue.NewString((string)row["gives"] ?? ""));
                    r.Set("cluster_size", DynValue.NewNumber((int?)row["cluster_size"] ?? 1));
                    r.Set("minigame", DynValue.NewBoolean((bool?)row["minigame"] == true));
                    r.Set("save_offset", DynValue.NewNumber((int?)row["save_offset"] ?? 0));
                    r.Set("bit_mask", DynValue.NewNumber((int?)row["bit_mask"] ?? 0));
                    var workersTbl = new Table(script);
                    if (row["workers"] is JArray workers)
                    {
                        for (int w = 0; w < workers.Count; w++)
                            workersTbl.Set(w + 1, DynValue.NewNumber((int)workers[w]));
                    }
                    r.Set("workers", ReadOnly(m, workersTbl, "ffxu.save.omega.chests[" + (n + 1) + "].workers"));
                    chestsTbl.Set(++n, ReadOnly(m, r, "ffxu.save.omega.chests[" + n + "]"));
                }
            }
            tbl.Set("chests", ReadOnly(m, chestsTbl, "ffxu.save.omega.chests"));

            var flagsTbl = new Table(script);
            if (root["flags"] is JArray flags)
            {
                int n = 0;
                foreach (var row in flags)
                {
                    var r = new Table(script);
                    r.Set("id", DynValue.NewString((string)row["id"] ?? ""));
                    r.Set("room", DynValue.NewString((string)row["room"] ?? ""));
                    r.Set("map", DynValue.NewNumber((int?)row["map"] ?? 0));
                    r.Set("label", DynValue.NewString((string)row["label"] ?? ""));
                    r.Set("set", DynValue.NewBoolean((bool?)row["set"] == true));
                    r.Set("writable", DynValue.NewBoolean((bool?)row["writable"] == true));
                    r.Set("save_offset", DynValue.NewNumber((int?)row["save_offset"] ?? 0));
                    r.Set("bit_mask", DynValue.NewNumber((int?)row["bit_mask"] ?? 0));
                    r.Set("note", DynValue.NewString((string)row["note"] ?? ""));
                    flagsTbl.Set(++n, ReadOnly(m, r, "ffxu.save.omega.flags[" + n + "]"));
                }
            }
            tbl.Set("flags", ReadOnly(m, flagsTbl, "ffxu.save.omega.flags"));
            return ReadOnly(m, tbl, "ffxu.save.omega");
        }

        private DynValue SaveReadRonso(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("ronso", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("kimahri_joined", DynValue.NewBoolean((bool?)root["kimahri_joined"] == true));
            tbl.Set("unlocked_count", DynValue.NewNumber((int?)root["unlocked_count"] ?? 0));
            tbl.Set("total", DynValue.NewNumber((int?)root["total"] ?? 12));

            var ragesTbl = new Table(script);
            if (root["rages"] is JArray rages)
            {
                int n = 0;
                foreach (var row in rages)
                {
                    int cmd = (int?)row["cmd"] ?? 0;
                    string name = ResolveCommandName((uint)cmd);
                    var r = new Table(script);
                    r.Set("cmd", DynValue.NewNumber(cmd));
                    r.Set("name", DynValue.NewString(name));
                    r.Set("unlocked", DynValue.NewBoolean((bool?)row["unlocked"] == true));
                    r.Set("starting", DynValue.NewBoolean((bool?)row["starting"] == true));
                    r.Set("save_offset", DynValue.NewNumber((int?)row["save_offset"] ?? 0));
                    r.Set("bit_mask", DynValue.NewNumber((int?)row["bit_mask"] ?? 0));
                    ragesTbl.Set(++n, ReadOnly(m, r, "ffxu.save.ronso.rages[" + n + "]"));
                }
            }
            tbl.Set("rages", ReadOnly(m, ragesTbl, "ffxu.save.ronso.rages"));
            return ReadOnly(m, tbl, "ffxu.save.ronso");
        }

        private string ResolveCommandName(uint cmdId)
        {
            if (_services is IModItemCheats items)
            {
                string live = items.ItemName(cmdId);
                if (!string.IsNullOrEmpty(live)) return live;
            }
            return string.Format(CultureInfo.InvariantCulture, "0x{0:x4}", cmdId);
        }

        private string LivePartyName(int index, string fallback)
        {
            if (_services is IModCheats cheats)
                foreach (var member in cheats.Members())
                    if (member.Index == index && !string.IsNullOrEmpty(member.Name)) return member.Name;
            if (!string.IsNullOrEmpty(fallback)) return fallback;
            return (uint)index < (uint)SavePartyNames.Length ? SavePartyNames[index] : "member " + index;
        }

        // ---- ffxu.cheats.save_* (API 26, cheat-gated, frame-boundary queued) ----------------------------------------

        private DynValue SaveSetPartyJoin(Mod m, CallbackArguments a)
        {
            int chr = ParseSavePartyIndex(a.Count > 0 ? a[0] : DynValue.Nil, "ffxu.cheats.save_set_party_join");
            if (a.Count < 2 || a[1].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_party_join: second argument must be a boolean (can_join)");
            bool canJoin = a[1].Boolean;
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_party_join");
            string name = LivePartyName(chr, SavePartyNames[chr]);
            string what = $"set {name} can_join={(canJoin ? "on" : "off")}";
            string req = new JObject
            {
                ["op"] = "set_party_join",
                ["chr"] = chr,
                ["can_join"] = canJoin,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetPartySlot(Mod m, CallbackArguments a)
        {
            int chr = ParseSavePartyIndex(a.Count > 0 ? a[0] : DynValue.Nil, "ffxu.cheats.save_set_party_slot");
            int slot = ParseSavePartySlot(a.Count > 1 ? a[1] : DynValue.Nil);
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_party_slot");
            string name = LivePartyName(chr, SavePartyNames[chr]);
            string slotText = slot < 3 ? "front " + (slot + 1).ToString(CultureInfo.InvariantCulture) : "reserve";
            string what = $"move {name} to {slotText}";
            string req = new JObject
            {
                ["op"] = "set_party_slot",
                ["chr"] = chr,
                ["slot"] = slot,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetChest(Mod m, CallbackArguments a)
        {
            if (a.Count < 1 || a[0].Type != DataType.String || string.IsNullOrWhiteSpace(a[0].String))
                throw new ScriptRuntimeException("ffxu.cheats.save_set_chest: first argument must be a chest id string");
            if (a.Count < 2 || a[1].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_chest: second argument must be a boolean (opened)");
            string id = a[0].String.Trim();
            bool opened = a[1].Boolean;
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_chest");
            string what = $"set chest {id} {(opened ? "opened" : "closed")}";
            string req = new JObject
            {
                ["op"] = "set_chest_flag",
                ["id"] = id,
                ["opened"] = opened,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveResetOmegaMinigame(Mod m, CallbackArguments a)
        {
            var done = OptionalCallback(a, 0, "ffxu.cheats.save_reset_omega_minigame");
            string req = new JObject { ["op"] = "reset_omega_minigame" }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, "reset Omega Ruins minigame chests", done);
        }

        private DynValue SaveSetRonsoRage(Mod m, CallbackArguments a)
        {
            if (a.Count < 1 || a[0].Type != DataType.Number || Math.Floor(a[0].Number) != a[0].Number
                || a[0].Number < 0x3068 || a[0].Number > 0x3073)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_ronso_rage: first argument must be a Ronso Rage command id (0x3068..0x3073)");
            if (a.Count < 2 || a[1].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_ronso_rage: second argument must be a boolean (unlocked)");
            int cmd = (int)a[0].Number;
            bool unlocked = a[1].Boolean;
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_ronso_rage");
            string name = ResolveCommandName((uint)cmd);
            string what = $"{(unlocked ? "unlock" : "lock")} Ronso Rage {name}";
            string req = new JObject
            {
                ["op"] = "set_ronso_rage",
                ["cmd"] = cmd,
                ["unlocked"] = unlocked,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue QueueSaveEdit(Mod m, string requestJson, string what, DynValue done)
        {
            string refused = CheatGate(m);
            if (refused == null && _services is not IModSaveEditor) refused = CheatsMissing;
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModSaveEditor)_services).SaveEditorApply(requestJson, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsSaveEditor = true });
            return DynValue.True;
        }

        private static int ParseSavePartyIndex(DynValue v, string fn)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n >= 0 && n <= 6 && Math.Floor(n) == n) return (int)n;
            }
            if (v.Type == DataType.String && SavePartyByName.TryGetValue(v.String.Trim(), out int idx)) return idx;
            throw new ScriptRuntimeException($"{fn}: character must be 0..6 or Tidus..Rikku");
        }

        private static int ParseSavePartySlot(DynValue v)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n >= 0 && n <= 3 && Math.Floor(n) == n) return (int)n;
            }
            if (v.Type == DataType.String)
            {
                switch (v.String.Trim().ToLowerInvariant())
                {
                    case "front1": return 0;
                    case "front2": return 1;
                    case "front3": return 2;
                    case "reserve": return 3;
                }
            }
            throw new ScriptRuntimeException("ffxu.cheats.save_set_party_slot: slot must be 0..3 or \"front1\"..\"front3\"/\"reserve\"");
        }

        private static DynValue OptionalCallback(CallbackArguments a, int index, string fn)
        {
            var done = a.Count > index ? a[index] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException($"{fn}: callback must be a function");
            return done;
        }

        private void AnsweredSaveEditor(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";
            string summary = ok ? SaveEditorSummary(result, compact: false) : "refused: " + error;
            string toastSummary = ok ? SaveEditorSummary(result, compact: true) : null;
            _services.Log(m.Id, "cheat save edit: " + summary, !ok);
            AnswerToast(m, ok, toastSummary, error);
            if (g.Done == null || !m.Running) return;

            var script = m.Script;
            var t = new Table(script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            if (result != null)
            {
                CopyIfPresent(result, t, "op", DataType.String);
                CopyIfPresent(result, t, "chr", DataType.Number);
                CopyIfPresent(result, t, "name", DataType.String);
                CopyIfPresent(result, t, "can_join_before", DataType.Boolean);
                CopyIfPresent(result, t, "can_join_after", DataType.Boolean);
                CopyIfPresent(result, t, "slot", DataType.Number);
                CopyIfPresent(result, t, "id", DataType.String);
                CopyIfPresent(result, t, "room", DataType.String);
                CopyIfPresent(result, t, "label", DataType.String);
                CopyIfPresent(result, t, "opened_before", DataType.Boolean);
                CopyIfPresent(result, t, "opened_after", DataType.Boolean);
                CopyIfPresent(result, t, "changed", DataType.Boolean);
                CopyIfPresent(result, t, "reload_needed", DataType.Boolean);
                CopyIfPresent(result, t, "bits_before", DataType.Number);
                CopyIfPresent(result, t, "bits_after", DataType.Number);
                CopyIfPresent(result, t, "cmd", DataType.Number);
                CopyIfPresent(result, t, "starting", DataType.Boolean);
                CopyIfPresent(result, t, "unlocked_before", DataType.Boolean);
                CopyIfPresent(result, t, "unlocked_after", DataType.Boolean);
                CopyIfPresent(result, t, "save_offset", DataType.Number);
                CopyIfPresent(result, t, "bit_mask", DataType.Number);
                CopyIfPresent(result, t, "map", DataType.Number); // lane B445 (set_room_flag)
                CopyIfPresent(result, t, "value_before", DataType.Number);
                CopyIfPresent(result, t, "value_after", DataType.Number);
                CopyIfPresent(result, t, "reloaded", DataType.Boolean);
                CopyIfPresent(result, t, "item", DataType.Number); // lane B457
                CopyIfPresent(result, t, "count_before", DataType.Number);
                CopyIfPresent(result, t, "count_after", DataType.Number);
                CopyIfPresent(result, t, "added", DataType.Boolean);
                CopyIfPresent(result, t, "removed", DataType.Boolean);
                CopyIfPresent(result, t, "held_before", DataType.Boolean);
                CopyIfPresent(result, t, "held_after", DataType.Boolean);
                CopyIfPresent(result, t, "story", DataType.Boolean);
                CopyIfPresent(result, t, "n", DataType.Number);
                CopyIfPresent(result, t, "known_before", DataType.Boolean);
                CopyIfPresent(result, t, "known_after", DataType.Boolean);
                CopyIfPresent(result, t, "known_count", DataType.Number);
                // lane B484 (save-editor-2): attributes
                CopyIfPresent(result, t, "stat", DataType.String);
                CopyIfPresent(result, t, "value", DataType.Number);
                CopyIfPresent(result, t, "base_before", DataType.Number);
                CopyIfPresent(result, t, "base_after", DataType.Number);
                CopyIfPresent(result, t, "hp_before", DataType.Number);
                CopyIfPresent(result, t, "hp_after", DataType.Number);
                CopyIfPresent(result, t, "mp_before", DataType.Number);
                CopyIfPresent(result, t, "mp_after", DataType.Number);
                CopyIfPresent(result, t, "max_hp_before", DataType.Number);
                CopyIfPresent(result, t, "max_hp_after", DataType.Number);
                CopyIfPresent(result, t, "max_mp_before", DataType.Number);
                CopyIfPresent(result, t, "max_mp_after", DataType.Number);
                CopyIfPresent(result, t, "ap", DataType.Number);
                CopyIfPresent(result, t, "ap_before", DataType.Number);
                CopyIfPresent(result, t, "ap_after", DataType.Number);
                CopyIfPresent(result, t, "total_ap_before", DataType.Number);
                CopyIfPresent(result, t, "total_ap_after", DataType.Number);
                CopyIfPresent(result, t, "slv_before", DataType.Number);
                CopyIfPresent(result, t, "slv_after", DataType.Number);
                CopyIfPresent(result, t, "slv_spent", DataType.Number);
                CopyIfPresent(result, t, "next_ap", DataType.Number);
                CopyIfPresent(result, t, "kills_before", DataType.Number);
                CopyIfPresent(result, t, "kills_after", DataType.Number);
                CopyIfPresent(result, t, "mode", DataType.Number);
                CopyIfPresent(result, t, "mode_before", DataType.Number);
                CopyIfPresent(result, t, "mode_after", DataType.Number);
                CopyIfPresent(result, t, "learned", DataType.Boolean);
                CopyIfPresent(result, t, "learned_before", DataType.Boolean);
                CopyIfPresent(result, t, "learned_after", DataType.Boolean);
                CopyIfPresent(result, t, "learned_in_tab", DataType.Number);
                CopyIfPresent(result, t, "modes_before", DataType.Number);
                CopyIfPresent(result, t, "modes_after", DataType.Number);
                CopyIfPresent(result, t, "left_after", DataType.Number);
                CopyIfPresent(result, t, "tab", DataType.String);
                // lane B499 (save-editor-3): gear answers
                CopyIfPresent(result, t, "name_record", DataType.Number);
                CopyIfPresent(result, t, "armor", DataType.Boolean);
                CopyIfPresent(result, t, "index", DataType.Number);
                CopyIfPresent(result, t, "ability_before", DataType.Number);
                CopyIfPresent(result, t, "ability_after", DataType.Number);
                CopyIfPresent(result, t, "equipped_by", DataType.Number);
                // lane B518 (save-editor-5): blitzball players
                CopyIfPresent(result, t, "player", DataType.Number);
                CopyIfPresent(result, t, "level_before", DataType.Number);
                CopyIfPresent(result, t, "level_after", DataType.Number);
                CopyIfPresent(result, t, "tech", DataType.Number);
                CopyIfPresent(result, t, "tech_before", DataType.Number);
                CopyIfPresent(result, t, "tech_after", DataType.Number);
                // both lanes: slot counts
                CopyIfPresent(result, t, "slots_before", DataType.Number);
                CopyIfPresent(result, t, "slots_after", DataType.Number);
                if (result["chr"] != null && result["chr"].Type == JTokenType.Integer)
                    t.Set("name", DynValue.NewString(LivePartyName((int)result["chr"], (string)result["name"] ?? "")));
                if (result["cmd"] != null && result["cmd"].Type == JTokenType.Integer)
                    t.Set("name", DynValue.NewString(ResolveCommandName((uint)(int)result["cmd"])));
                string op = (string)result["op"] ?? "";
                if ((op == "set_blitz_level" || op == "set_blitz_tech_learned" || op == "set_blitz_equipped")
                    && result["player"] != null && result["player"].Type == JTokenType.Integer)
                    t.Set("name", DynValue.NewString(BlitzPlayerName((int)result["player"])));
                if (result["cleared_slots"] is JArray clearedSlots)
                {
                    var cst = new Table(script);
                    for (int i = 0; i < clearedSlots.Count; i++)
                        cst.Set(i + 1, DynValue.NewNumber((int)clearedSlots[i]));
                    t.Set("cleared_slots", DynValue.NewTable(cst));
                }
                if ((op == "set_item_count" || op == "set_key_item") && result["item"] != null && result["item"].Type == JTokenType.Integer)
                    t.Set("name", DynValue.NewString(op == "set_item_count"
                        ? ItemName((uint)(int)result["item"]) : KeyItemName((uint)(int)result["item"])));
                if (result["front"] is JArray front)
                {
                    var ft = new Table(script);
                    for (int i = 0; i < front.Count; i++)
                        ft.Set(i + 1, front[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)front[i]) : DynValue.Nil);
                    t.Set("front", DynValue.NewTable(ft));
                }
                if (result["reserve"] is JArray reserve)
                {
                    var rt = new Table(script);
                    for (int i = 0; i < reserve.Count; i++)
                        rt.Set(i + 1, DynValue.NewNumber((int)reserve[i]));
                    t.Set("reserve", DynValue.NewTable(rt));
                }
                if (result["wearers"] is JArray wearers) // lane B499: wearers and rebuilt are 1-based Lua arrays
                {
                    var wt = new Table(script);
                    for (int i = 0; i < wearers.Count; i++)
                        wt.Set(i + 1, wearers[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)wearers[i]) : DynValue.Nil);
                    t.Set("wearers", DynValue.NewTable(wt));
                }
                if (result["rebuilt"] is JArray rebuilt)
                {
                    var bt = new Table(script);
                    for (int i = 0; i < rebuilt.Count; i++)
                        bt.Set(i + 1, rebuilt[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)rebuilt[i]) : DynValue.Nil);
                    t.Set("rebuilt", DynValue.NewTable(bt));
                }
            }
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "save edit callback");
        }

        private static void CopyIfPresent(JObject src, Table dst, string key, DataType kind)
        {
            var tok = src[key];
            if (tok == null || tok.Type == JTokenType.Null) return;
            switch (kind)
            {
                case DataType.String: dst.Set(key, DynValue.NewString((string)tok ?? "")); break;
                case DataType.Number: dst.Set(key, DynValue.NewNumber((double)tok)); break;
                case DataType.Boolean: dst.Set(key, DynValue.NewBoolean((bool)tok)); break;
            }
        }

        private string SaveEditorSummary(JObject result, bool compact)
        {
            string op = (string)result["op"] ?? "";
            switch (op)
            {
                case "set_party_join":
                {
                    int chr = (int?)result["chr"] ?? -1;
                    string name = LivePartyName(chr, (string)result["name"] ?? "");
                    bool after = (bool?)result["can_join_after"] == true;
                    return after ? $"{name} joined" : $"{name} removed";
                }
                case "set_party_slot":
                {
                    int chr = (int?)result["chr"] ?? -1;
                    string name = LivePartyName(chr, (string)result["name"] ?? "");
                    int slot = (int?)result["slot"] ?? 3;
                    string where = slot < 3 ? $"front {slot + 1}" : "reserve";
                    return $"{name} → {where}";
                }
                case "set_chest_flag":
                {
                    string label = (string)result["label"] ?? (string)result["id"] ?? "chest";
                    bool opened = (bool?)result["opened_after"] == true;
                    bool reload = (bool?)result["reload_needed"] == true;
                    string state = opened ? "opened" : "closed";
                    if (compact)
                    {
                        int paren = label.IndexOf(" (", StringComparison.Ordinal);
                        string shortLabel = paren > 0 ? label.Substring(0, paren) : label;
                        if (shortLabel.Length > 18) shortLabel = shortLabel.Substring(0, 18).TrimEnd();
                        return $"{shortLabel} {state}";
                    }
                    return reload ? $"{label}: {state} (re-enter room to update)" : $"{label}: {state}";
                }
                case "reset_omega_minigame":
                {
                    bool reload = (bool?)result["reload_needed"] == true;
                    if (compact) return reload ? "minigame reset (reload)" : "minigame reset";
                    return reload ? "Omega minigame chests reset (re-enter room to update)" : "Omega minigame chests reset";
                }
                case "set_ronso_rage":
                {
                    int cmd = (int?)result["cmd"] ?? 0;
                    string name = ResolveCommandName((uint)cmd);
                    bool after = (bool?)result["unlocked_after"] == true;
                    return after ? $"{name} unlocked" : $"{name} locked";
                }
                case "set_room_flag": // lane B445
                    return RoomFlagSummary(result, compact);
                case "set_item_count":
                case "set_key_item":
                case "set_primer":
                    return SaveListsSummary(result); // lane B457
                case "set_stat": // lane B484 (save-editor-2)
                case "set_ap":
                case "set_slv":
                case "set_kills":
                case "set_overdrive_mode":
                case "set_overdrive_current":
                case "set_learned":
                    return SaveStatsSummary(result, compact);
                case "set_gear_ability": // lane B499 (save-editor-3)
                case "clear_gear_ability":
                case "set_gear_slots":
                    return SaveGearSummary(result);
                case "set_blitz_level": // lane B518 (save-editor-5)
                case "set_blitz_tech_learned":
                case "set_blitz_equipped":
                    return SaveBlitzSummary(result, compact);
                default:
                    return "save updated";
            }
        }
    }
}
