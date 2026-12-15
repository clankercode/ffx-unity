// FFXU (lane B431, ability-unlearn): mod API 30 — the Ability Curator. Reads the rules' answer for the party's
// Abilities-page commands (ffxu.abilities.character, selection, command, kept), puts one action on Triangle › Abilities
// (ffxu.abilities.page_action), and cheat-gated edits: unlearn and learn again (ffxu.cheats.unlearn_ability,
// learn_ability) and the kept-unlearned set the game thread clears again whenever the game gives a bit back
// (ffxu.cheats.keep_unlearned). The rules live in native/ffx-unity-core/src/ability_curator.rs.
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.UI.FieldMenu;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 30: the Ability Curator's reader and typed edit queue (<c>ffxu.abilities</c>, <c>ffxu.cheats.*_ability</c>).
    /// Kept apart from <see cref="IModServices"/> so older test fakes compile unchanged. Main thread only.
    /// </summary>
    public interface IModAbilityCurator
    {
        /// <summary>Reads a section (<c>"selection"</c>, <c>"character:N"</c>, <c>"keep"</c>, <c>"command:CHR:CMD"</c>) as
        /// JSON. False with no game loaded or an unknown section.</summary>
        bool AbilityCuratorState(string section, out string json);
        /// <summary>Queues a typed JSON edit request. Returns a ticket (&gt; 0), or 0 with <paramref name="error"/>.</summary>
        long AbilityCuratorApply(string requestJson, out string error);
        /// <summary>Ticket answer: 0 pending, 1 done (<paramref name="json"/> is native JSON), -1 unknown.</summary>
        int AbilityCuratorResult(long ticket, out string json);
        /// <summary>Replaces the kept-unlearned set (<c>{"keep":[[cmd,...] x 7]}</c>). The number kept, or -1 with
        /// <paramref name="error"/>.</summary>
        int AbilityCuratorKeep(string keepJson, out string error);
    }

    /// <summary>The one action a mod put on Triangle › Abilities (<c>ffxu.abilities.page_action</c>).</summary>
    public sealed class ModPageAction
    {
        public string Label = "", Description = "";
        public bool Cheats;
        internal DynValue Fn;
    }

    public sealed partial class ModHost
    {
        /// <summary>The command ids the curator reads (the game's command table: 0x3000..0x3fff).</summary>
        public const int AbilityCommandFirst = 0x3000, AbilityCommandLast = 0x3fff;
        /// <summary>A party member's kept list may hold this many commands (as native <c>MAX_KEPT</c>).</summary>
        public const int MaxKeptPerCharacter = 128;
        /// <summary>Why an API 30 call is refused in a build without the curator.</summary>
        public const string CuratorMissing = "the ability curator is not available in this FFXU";

        public sealed partial class Mod
        {
            /// <summary>API 30: its Triangle › Abilities action, or null.</summary>
            internal ModPageAction PageAction;
            public ModPageAction AbilityPageAction => PageAction;
        }

        private void Api30(Mod m, Table ffxu)
        {
            var abilities = new Table(m.Script);
            abilities.Set("character", DynValue.NewCallback((c, a) => AbilitiesCharacter(m, a), "character"));
            abilities.Set("selection", DynValue.NewCallback((c, a) => AbilitiesSelection(m), "selection"));
            abilities.Set("command", DynValue.NewCallback((c, a) => AbilitiesCommand(m, a), "command"));
            abilities.Set("kept", DynValue.NewCallback((c, a) => AbilitiesKept(m), "kept"));
            abilities.Set("page_action", DynValue.NewCallback((c, a) => AbilitiesPageAction(m, a), "page_action"));
            abilities.Set("remove_page_action", DynValue.NewCallback((c, a) => AbilitiesRemovePageAction(m), "remove_page_action"));
            ffxu.Set("abilities", ReadOnly(m, abilities, "ffxu.abilities"));
        }

        private void Api30Cheats(Mod m, Table cheats)
        {
            cheats.Set("unlearn_ability", DynValue.NewCallback((c, a) => SetAbility(m, a, false), "unlearn_ability"));
            cheats.Set("learn_ability", DynValue.NewCallback((c, a) => SetAbility(m, a, true), "learn_ability"));
            cheats.Set("keep_unlearned", DynValue.NewCallback((c, a) => KeepUnlearned(m, a), "keep_unlearned"));
        }

        private void StopApi30(Mod m)
        {
            if (_keepOwner == m) _keepOwner = null; // the game keeps nothing for a mod that stopped (SyncKeep clears it)
            if (m.PageAction == null) return;
            m.PageAction = null;
            ActionsVersion++;
        }

        // ---- the game's kept set (review of B431) -------------------------------------------------------------------
        // The native kept set lives in the game, not in the mod: once a mod pushes it, the game clears those learned
        // bits at every frame boundary until told otherwise. So the host owns what the game should hold: the last list
        // the running mod gave while cheats are allowed, and nothing otherwise (mod stopped, switched off, reloaded,
        // all mods off, or Allow cheat mods off). SyncKeep pushes on a change and retries a refused push.

        /// <summary>The mod whose kept list the game should hold, or null.</summary>
        private Mod _keepOwner;
        /// <summary>That mod's last list as the game takes it (<c>{"keep":[...]}</c>).</summary>
        private string _keepJson;
        /// <summary>What the game holds as far as the host knows: the JSON last taken, or null when unknown.</summary>
        private string _keepInGame;
        internal const string KeepNothing = "{\"keep\":[]}";

        /// <summary>Records <paramref name="m"/>'s list (taken by the game just now, or reported back in an answer).</summary>
        private void OwnKeep(Mod m, string json, bool taken)
        {
            _keepOwner = m;
            _keepJson = json;
            if (taken) _keepInGame = json;
        }

        /// <summary>
        /// Brings the game's kept set in line with what the host allows: the owner's list while it runs and cheats are
        /// allowed, else nothing. One comparison while in line; a refused push is tried again on the next call.
        /// </summary>
        private void SyncKeep()
        {
            if (_keepInGame == null && _keepOwner == null) return; // nothing was ever pushed
            if (_services is not IModAbilityCurator curator) return;
            bool allowed = _keepOwner != null && _keepOwner.Running && CheatGate(_keepOwner) == null;
            string want = allowed ? _keepJson : KeepNothing;
            if (ReferenceEquals(want, _keepInGame) || want == _keepInGame) return;
            if (curator.AbilityCuratorKeep(want, out _) >= 0) _keepInGame = want;
        }

        // ---- ffxu.abilities (read-only, nil when no game is loaded) -------------------------------------------------

        private JObject CuratorState(string section)
        {
            if (_services is not IModAbilityCurator svc || !svc.AbilityCuratorState(section, out string json) || string.IsNullOrEmpty(json))
                return null;
            try { return JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        private DynValue AbilitiesCharacter(Mod m, CallbackArguments a)
        {
            int chr = ParseSavePartyIndex(a.Count > 0 ? a[0] : DynValue.Nil, "ffxu.abilities.character");
            var root = CuratorState("character:" + chr.ToString(CultureInfo.InvariantCulture));
            if (root == null) return DynValue.Nil;
            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("chr", DynValue.NewNumber(chr));
            tbl.Set("name", DynValue.NewString(LivePartyName(chr, SavePartyNames[chr])));
            var tabs = new Table(script);
            if (root["tabs"] is JArray rows)
            {
                int n = 0;
                foreach (var row in rows)
                {
                    var t = new Table(script);
                    t.Set("kind", DynValue.NewNumber((int?)row["kind"] ?? 0));
                    t.Set("label", DynValue.NewString((string)row["label"] ?? ""));
                    t.Set("learned", DynValue.NewNumber((int?)row["learned"] ?? 0));
                    t.Set("total", DynValue.NewNumber((int?)row["total"] ?? 0));
                    string where = "ffxu.abilities.character().tabs[" + (n + 1) + "]";
                    t.Set("commands", CommandList(m, row["commands"] as JArray, where + ".commands"));
                    tabs.Set(++n, ReadOnly(m, t, where));
                }
            }
            tbl.Set("tabs", ReadOnly(m, tabs, "ffxu.abilities.character().tabs"));
            tbl.Set("unlearned", CommandList(m, root["unlearned"] as JArray, "ffxu.abilities.character().unlearned"));
            return ReadOnly(m, tbl, "ffxu.abilities.character()");
        }

        private DynValue CommandList(Mod m, JArray rows, string what)
        {
            var list = new Table(m.Script);
            if (rows != null)
            {
                int n = 0;
                foreach (var row in rows)
                    if (row is JObject o) list.Set(++n, CommandRow(m, o, what + "[" + (n + 1) + "]"));
            }
            return ReadOnly(m, list, what);
        }

        /// <summary>One command's row: <c>cmd</c>, <c>name</c> (the game's text), the rules' answer.</summary>
        private DynValue CommandRow(Mod m, JObject row, string what)
        {
            var t = new Table(m.Script);
            int cmd = (int?)row["cmd"] ?? 0;
            t.Set("cmd", DynValue.NewNumber(cmd));
            t.Set("name", DynValue.NewString(ResolveCommandName((uint)cmd)));
            CopyIfPresent(row, t, "chr", DataType.Number);
            CopyIfPresent(row, t, "learned", DataType.Boolean);
            CopyIfPresent(row, t, "kept", DataType.Boolean);
            CopyIfPresent(row, t, "held", DataType.Boolean);
            CopyIfPresent(row, t, "can_unlearn", DataType.Boolean);
            CopyIfPresent(row, t, "can_learn", DataType.Boolean);
            CopyIfPresent(row, t, "refuse", DataType.String);
            CopyIfPresent(row, t, "starting", DataType.Boolean);
            CopyIfPresent(row, t, "grid_taught", DataType.Boolean);
            CopyIfPresent(row, t, "grid_has", DataType.Boolean);
            return ReadOnly(m, t, what);
        }

        private DynValue AbilitiesSelection(Mod m)
        {
            var root = CuratorState("selection");
            if (root == null) return DynValue.Nil;
            var t = new Table(m.Script);
            bool open = (bool?)root["page_open"] == true;
            t.Set("page_open", DynValue.NewBoolean(open));
            CopyIfPresent(root, t, "list_ready", DataType.Boolean);
            CopyIfPresent(root, t, "rows", DataType.Number);
            CopyIfPresent(root, t, "cursor", DataType.Number);
            CopyIfPresent(root, t, "learned", DataType.Boolean);
            CopyIfPresent(root, t, "can_unlearn", DataType.Boolean);
            CopyIfPresent(root, t, "refuse", DataType.String);
            CopyIfPresent(root, t, "kept", DataType.Boolean);
            CopyIfPresent(root, t, "grid_has", DataType.Boolean);
            int chr = (int?)root["chr"] ?? 0xff;
            if (open && chr >= 0 && chr < SavePartyNames.Length)
            {
                t.Set("chr", DynValue.NewNumber(chr));
                t.Set("character", DynValue.NewString(LivePartyName(chr, SavePartyNames[chr])));
            }
            if (root["cmd"] != null && root["cmd"].Type == JTokenType.Integer)
            {
                int cmd = (int)root["cmd"];
                t.Set("cmd", DynValue.NewNumber(cmd));
                t.Set("name", DynValue.NewString(ResolveCommandName((uint)cmd)));
            }
            return ReadOnly(m, t, "ffxu.abilities.selection()");
        }

        private DynValue AbilitiesCommand(Mod m, CallbackArguments a)
        {
            int chr = ParseSavePartyIndex(a.Count > 0 ? a[0] : DynValue.Nil, "ffxu.abilities.command");
            int cmd = ParseAbilityCommand(a.Count > 1 ? a[1] : DynValue.Nil, "ffxu.abilities.command");
            var root = CuratorState(CommandSection(chr, cmd));
            return root == null ? DynValue.Nil : CommandRow(m, root, "ffxu.abilities.command()");
        }

        private DynValue AbilitiesKept(Mod m)
        {
            var root = CuratorState("keep");
            if (root == null) return DynValue.Nil;
            return KeepTable(m, root["keep"] as JArray, "ffxu.abilities.kept()");
        }

        /// <summary>The kept set as Lua sees it: a list of 7 lists of command ids, Tidus first (index 1).</summary>
        private DynValue KeepTable(Mod m, JArray lists, string what)
        {
            var script = m.Script;
            var all = new Table(script);
            for (int chr = 0; chr < SavePartyNames.Length; chr++)
            {
                var l = new Table(script);
                if (lists != null && chr < lists.Count && lists[chr] is JArray cmds)
                {
                    int n = 0;
                    foreach (var c in cmds)
                        if (c.Type == JTokenType.Integer) l.Set(++n, DynValue.NewNumber((int)c));
                }
                all.Set(chr + 1, ReadOnly(m, l, what + "[" + (chr + 1) + "]"));
            }
            return ReadOnly(m, all, what);
        }

        private static string CommandSection(int chr, int cmd) =>
            "command:" + chr.ToString(CultureInfo.InvariantCulture) + ":" + cmd.ToString(CultureInfo.InvariantCulture);

        private static int ParseAbilityCommand(DynValue v, string fn)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n >= AbilityCommandFirst && n <= AbilityCommandLast && Math.Floor(n) == n) return (int)n;
            }
            throw new ScriptRuntimeException($"{fn}: the command must be an ability command id (0x3000..0x3fff)");
        }

        // ---- ffxu.abilities.page_action ------------------------------------------------------------------------------

        private DynValue AbilitiesPageAction(Mod m, CallbackArguments a)
        {
            string label = a.AsType(0, "page_action", DataType.String).String;
            var fn = a.Count > 1 ? a[1] : DynValue.Nil;
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.abilities.page_action: the handler must be a function");
            if (label.Trim().Length == 0) throw new ScriptRuntimeException("ffxu.abilities.page_action: the label is empty");
            string description = "";
            bool cheats = false;
            if (a.Count > 2 && !a[2].IsNil())
            {
                if (a[2].Type != DataType.Table)
                    throw new ScriptRuntimeException("ffxu.abilities.page_action: options must be a table");
                var opts = a[2].Table;
                var d = opts.Get("description");
                if (!d.IsNil())
                {
                    if (d.Type != DataType.String) throw new ScriptRuntimeException("ffxu.abilities.page_action: description must be a string");
                    description = d.String;
                }
                var ch = opts.Get("cheats");
                if (!ch.IsNil())
                {
                    if (ch.Type != DataType.Boolean) throw new ScriptRuntimeException("ffxu.abilities.page_action: cheats must be a boolean");
                    cheats = ch.Boolean;
                }
            }
            if (cheats && !m.Manifest.Cheats)
                throw new ScriptRuntimeException("ffxu.abilities.page_action: cheats = true needs cheats = true in mod.toml");
            m.PageAction = new ModPageAction
            {
                Label = Clip(OneLine(label), ButtonLabelLength),
                Description = Clip(OneLine(description), ActionDescriptionLength),
                Cheats = cheats,
                Fn = fn,
            };
            ActionsVersion++;
            return DynValue.True;
        }

        private DynValue AbilitiesRemovePageAction(Mod m)
        {
            if (m.PageAction == null) return DynValue.False;
            m.PageAction = null;
            ActionsVersion++;
            return DynValue.True;
        }

        /// <summary>The running mods with a Triangle › Abilities action, in load order.</summary>
        public void PageActionMods(List<Mod> into)
        {
            into.Clear();
            foreach (var m in _mods) if (m.Running && m.PageAction != null) into.Add(m);
        }

        /// <summary>
        /// The rules' answer for <paramref name="cmd"/> of party member <paramref name="chr"/> (the page asks it when its
        /// cursor or <see cref="AbilityPageActions.Version"/> moves): whether it may be unlearned now, why not, and its
        /// name in the game's text. Not allowed with no game loaded.
        /// </summary>
        public AbilityPageSelection CheckAbility(int chr, int cmd)
        {
            if (chr < 0 || chr >= SavePartyNames.Length || cmd < AbilityCommandFirst || cmd > AbilityCommandLast)
                return new AbilityPageSelection(chr, cmd, "", false, "not a party ability");
            string name = ResolveCommandName((uint)cmd);
            if (_services is not IModAbilityCurator) return new AbilityPageSelection(chr, cmd, name, false, CuratorMissing);
            var root = CuratorState(CommandSection(chr, cmd));
            if (root == null) return new AbilityPageSelection(chr, cmd, name, false, "no game is loaded");
            bool allowed = (bool?)root["can_unlearn"] == true;
            string refused = allowed ? "" : (string)root["refuse"] ?? "";
            return new AbilityPageSelection(chr, cmd, name, allowed, refused);
        }

        /// <summary>
        /// Runs mod <paramref name="modId"/>'s Triangle › Abilities action on <paramref name="sel"/> now (the page's
        /// confirmed press), under the event budget. Null when it ran, else why not; a cheat the action asked for and was
        /// refused at once is said whole (<see cref="RefusedCheat"/>).
        /// </summary>
        public string RunPageAction(string modId, AbilityPageSelection sel)
        {
            var m = Find(modId);
            if (m == null || !m.Running) return "the mod is not running";
            var action = m.PageAction;
            if (action == null || action.Fn == null) return "the mod no longer has that action";
            if (action.Cheats)
            {
                string gate = CheatGate(m);
                if (gate != null) return gate;
            }
            m.LastRefusal = null;
            var t = new Table(m.Script);
            t.Set("chr", DynValue.NewNumber(sel.Chr));
            t.Set("cmd", DynValue.NewNumber(sel.Cmd));
            t.Set("name", DynValue.NewString(sel.Name ?? ""));
            if (sel.Chr >= 0 && sel.Chr < SavePartyNames.Length)
                t.Set("character", DynValue.NewString(LivePartyName(sel.Chr, SavePartyNames[sel.Chr])));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, action.Fn, m.Args1, EventBudgetMs, "abilities page action");
            if (!m.Running) return m.Error;
            return string.IsNullOrEmpty(m.LastRefusal) ? null : m.LastRefusal;
        }

        // ---- ffxu.cheats.unlearn_ability / learn_ability / keep_unlearned (cheat-gated) -------------------------------

        private DynValue SetAbility(Mod m, CallbackArguments a, bool learned)
        {
            string fn = learned ? "ffxu.cheats.learn_ability" : "ffxu.cheats.unlearn_ability";
            int chr = ParseSavePartyIndex(a.Count > 0 ? a[0] : DynValue.Nil, fn);
            int cmd = ParseAbilityCommand(a.Count > 1 ? a[1] : DynValue.Nil, fn);
            var done = OptionalCallback(a, 2, fn);
            string who = LivePartyName(chr, SavePartyNames[chr]);
            string what = $"{(learned ? "learn again" : "unlearn")} {ResolveCommandName((uint)cmd)} ({who})";
            string req = new JObject
            {
                ["op"] = "set_ability",
                ["chr"] = chr,
                ["cmd"] = cmd,
                ["learned"] = learned,
            }.ToString(Newtonsoft.Json.Formatting.None);

            string refused = CheatGate(m);
            if (refused == null && _services is not IModAbilityCurator) refused = CuratorMissing;
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModAbilityCurator)_services).AbilityCuratorApply(req, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsAbilityCurator = true, AbilityLearn = learned });
            return DynValue.True;
        }

        /// <summary>
        /// <c>ffxu.cheats.keep_unlearned(lists)</c>: hands the game thread the commands to keep unlearned (a list of up to
        /// 7 lists, Tidus first). Answers at once: true and the number kept, or false and why.
        /// </summary>
        private DynValue KeepUnlearned(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.keep_unlearned";
            if (a.Count < 1 || a[0].Type != DataType.Table)
                throw new ScriptRuntimeException($"{fn}: the argument must be a list of up to 7 lists of command ids");
            var keep = new JArray();
            var lists = a[0].Table;
            int count = lists.Length;
            if (count > SavePartyNames.Length)
                throw new ScriptRuntimeException($"{fn}: at most {SavePartyNames.Length} lists (Tidus..Rikku)");
            for (int i = 1; i <= count; i++)
            {
                var l = lists.Get(i);
                var cmds = new JArray();
                if (!l.IsNil())
                {
                    if (l.Type != DataType.Table) throw new ScriptRuntimeException($"{fn}: list {i} must be a table of command ids");
                    int n = l.Table.Length;
                    if (n > MaxKeptPerCharacter) throw new ScriptRuntimeException($"{fn}: list {i} has more than {MaxKeptPerCharacter} commands");
                    for (int k = 1; k <= n; k++) cmds.Add(ParseAbilityCommand(l.Table.Get(k), fn));
                }
                keep.Add(cmds);
            }
            string req = new JObject { ["keep"] = keep }.ToString(Newtonsoft.Json.Formatting.None);

            string refused = CheatGate(m);
            if (refused == null && _services is not IModAbilityCurator) refused = CuratorMissing;
            int kept = -1;
            if (refused == null)
            {
                kept = ((IModAbilityCurator)_services).AbilityCuratorKeep(req, out string error);
                if (kept < 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
                else OwnKeep(m, req, true);
            }
            if (refused != null)
            {
                // logged, not toasted: the mod pushes its list on every load, and a toast each time would be noise
                _services.Log(m.Id, $"cheat keep unlearned: refused: {refused}", true);
                m.LastRefusal = refused;
                return Answer(refused);
            }
            AbilityPageActions.Touch();
            return DynValue.NewTuple(DynValue.True, DynValue.NewNumber(kept));
        }

        private void AnsweredAbilityCurator(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";
            string summary = ok ? CuratorSummary(result, g.AbilityLearn) : null;
            _services.Log(m.Id, "cheat ability: " + (ok ? summary : "refused: " + error), !ok);
            AnswerToast(m, ok, summary, error);
            if (!ok) m.LastRefusal = error;
            AbilityPageActions.Touch(); // the open page asks its row again
            if (ok && result["keep"] is JArray answered)
                OwnKeep(m, new JObject { ["keep"] = answered }.ToString(Newtonsoft.Json.Formatting.None), true);
            if (g.Done == null || !m.Running) return;

            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            if (result != null)
            {
                CopyIfPresent(result, t, "op", DataType.String);
                CopyIfPresent(result, t, "chr", DataType.Number);
                CopyIfPresent(result, t, "cmd", DataType.Number);
                CopyIfPresent(result, t, "learned_before", DataType.Boolean);
                CopyIfPresent(result, t, "learned_after", DataType.Boolean);
                CopyIfPresent(result, t, "changed", DataType.Boolean);
                CopyIfPresent(result, t, "grid_taught", DataType.Boolean);
                CopyIfPresent(result, t, "grid_has", DataType.Boolean);
                CopyIfPresent(result, t, "tab_learned_before", DataType.Number);
                CopyIfPresent(result, t, "tab_learned_after", DataType.Number);
                CopyIfPresent(result, t, "page_refreshed", DataType.Boolean);
                if (result["cmd"] != null && result["cmd"].Type == JTokenType.Integer)
                    t.Set("name", DynValue.NewString(ResolveCommandName((uint)(int)result["cmd"])));
                if (result["chr"] != null && result["chr"].Type == JTokenType.Integer)
                {
                    int chr = (int)result["chr"];
                    if (chr >= 0 && chr < SavePartyNames.Length)
                        t.Set("character", DynValue.NewString(LivePartyName(chr, SavePartyNames[chr])));
                }
                if (result["tab"] is JObject tab) t.Set("tab", DynValue.NewString((string)tab["label"] ?? ""));
                if (result["keep"] is JArray keep) t.Set("keep", KeepTable(m, keep, "result.keep"));
            }
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "ability edit callback");
        }

        /// <summary>"Extract Speed unlearned (Tidus)", "Extract Speed learned again (Tidus)".</summary>
        private string CuratorSummary(JObject result, bool learn)
        {
            int cmd = (int?)result["cmd"] ?? 0;
            int chr = (int?)result["chr"] ?? -1;
            string name = ResolveCommandName((uint)cmd);
            string who = chr >= 0 && chr < SavePartyNames.Length ? LivePartyName(chr, SavePartyNames[chr]) : "?";
            bool after = (bool?)result["learned_after"] == true;
            bool changed = (bool?)result["changed"] == true;
            if (learn) return after ? $"{name} learned again ({who})" : $"{name} off the unlearned list ({who})";
            return changed ? $"{name} unlearned ({who})" : $"{name} stays unlearned ({who})";
        }
    }
}
