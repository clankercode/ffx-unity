// FFXU (lane B484, save-editor-2): mod API 39 — the party's and the aeons' attributes: read-only ffxu.save.stats(chr)
// and ffxu.save.abilities(chr), and cheat-gated edits in ffxu.cheats (save_set_stat, save_set_ap, save_set_slv,
// save_set_kills, save_set_overdrive_mode, save_set_overdrive_current, save_set_learned) through API 26's queue
// (ModHost.Api26.cs). The native side owns every rule (native/ffx-unity-core/src/save_editor/stats.rs): this file
// parses Lua arguments, queues typed edits and turns native JSON into Lua tables. Names are the game's.
using System;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private const int SaveCharacterLast = 17, SaveStatValueLast = 99_999, SaveSlvLast = 99, SaveOverdriveModeLast = 16;
        private const uint SavePageCommandFirst = 0x3000, SavePageCommandLast = 0x305f;

        /// <summary>Native refusal of <c>save_set_overdrive_mode</c> when the game's Overdrive data cannot be read.</summary>
        public const string SaveNoOverdriveData = "the game's Overdrive data could not be read";

        private const string SaveCharacterWhat = "a character index 0..17 (0 Tidus .. 6 Rikku, 7 Seymour, 8 Valefor .. 17 Mindy)";

        /// <summary>The twelve values <c>ffxu.cheats.save_set_stat</c> sets, in <c>ffxu.save.stats</c>'s order: the key
        /// (as Lua takes it) and the label toasts, logs and answers say.</summary>
        private static readonly string[,] SaveStatKinds =
        {
            { "hp", "HP" }, { "mp", "MP" }, { "max_hp", "max HP" }, { "max_mp", "max MP" },
            { "strength", "Strength" }, { "defense", "Defense" }, { "magic", "Magic" }, { "magic_defense", "Magic Defense" },
            { "agility", "Agility" }, { "luck", "Luck" }, { "evasion", "Evasion" }, { "accuracy", "Accuracy" },
        };

        /// <summary>Character names before a game is loaded, in the save's order (7 is Seymour's guest record).</summary>
        private static readonly string[] SaveCharacterNames =
        {
            "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour",
            "Valefor", "Ifrit", "Ixion", "Shiva", "Bahamut", "Anima", "Yojimbo", "Cindy", "Sandy", "Mindy",
        };

        /// <summary>Adds API 39 (<c>ffxu.save.stats</c>, <c>abilities</c>) to an API 39+ mod's <c>ffxu.save</c> (built by
        /// <see cref="Api26"/>).</summary>
        private void Api39Save(Mod m, Table save)
        {
            save.Set("stats", DynValue.NewCallback((c, a) => SaveReadStats(m, a), "stats"));
            save.Set("abilities", DynValue.NewCallback((c, a) => SaveReadAbilities(m, a), "abilities"));
        }

        /// <summary>Adds API 39 (<c>ffxu.cheats.save_set_stat</c>, <c>save_set_ap</c>, <c>save_set_slv</c>,
        /// <c>save_set_kills</c>, <c>save_set_overdrive_mode</c>, <c>save_set_overdrive_current</c>,
        /// <c>save_set_learned</c>) to an API 39+ mod's <c>ffxu.cheats</c> (built by <see cref="Api26Cheats"/>).</summary>
        private void Api39Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_stat", DynValue.NewCallback((c, a) => SaveSetStat(m, a), "save_set_stat"));
            cheats.Set("save_set_ap", DynValue.NewCallback((c, a) => SaveSetAp(m, a), "save_set_ap"));
            cheats.Set("save_set_slv", DynValue.NewCallback((c, a) => SaveSetSlv(m, a), "save_set_slv"));
            cheats.Set("save_set_kills", DynValue.NewCallback((c, a) => SaveSetKills(m, a), "save_set_kills"));
            cheats.Set("save_set_overdrive_mode", DynValue.NewCallback((c, a) => SaveSetOverdriveMode(m, a), "save_set_overdrive_mode"));
            cheats.Set("save_set_overdrive_current", DynValue.NewCallback((c, a) => SaveSetOverdriveCurrent(m, a), "save_set_overdrive_current"));
            cheats.Set("save_set_learned", DynValue.NewCallback((c, a) => SaveSetLearned(m, a), "save_set_learned"));
        }

        // ---- ffxu.save.stats / ffxu.save.abilities (API 39, read-only, nil when no game is loaded) ----------------------

        /// <summary><c>ffxu.save.stats(chr)</c>: one character's (or aeon's) attributes: HP, MP, their maximums, the eight
        /// stats (with gear), <c>base_*</c> (the same before gear: what <c>save_set_stat</c> sets), <c>min_*</c> (the
        /// least an edit takes), <c>limit_max_hp</c> / <c>limit_max_mp</c> (9,999 / 999 unless Break Limits are worn),
        /// kills; party members also AP, total AP, S.Lv, <c>slv_spent</c>, <c>next_ap</c>, <c>overdrive_mode</c> and the 17
        /// <c>overdrive_modes</c> (aeons: <c>nil</c>). Overdrive mode names are the status page's.</summary>
        private DynValue SaveReadStats(Mod m, CallbackArguments a)
        {
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, "ffxu.save.stats");
            if (_services is not IModSaveEditor svc
                || !svc.SaveEditorState("stats:" + chr.ToString(CultureInfo.InvariantCulture), out string json)
                || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            foreach (var property in root.Properties())
            {
                var tok = property.Value;
                string key = property.Name;
                if (tok == null || tok.Type == JTokenType.Null || key == "op" || key == "ok" || key == "overdrive_modes") continue;
                if (tok.Type == JTokenType.Integer) tbl.Set(key, DynValue.NewNumber((double)tok));
                else if (tok.Type == JTokenType.Boolean) tbl.Set(key, DynValue.NewBoolean((bool)tok));
                else if (tok.Type == JTokenType.String) tbl.Set(key, DynValue.NewString(Clip((string)tok ?? "", MaxStringLength)));
            }
            if (root["chr"] != null && root["chr"].Type == JTokenType.Integer)
                tbl.Set("name", DynValue.NewString(LivePartyName((int)root["chr"], (string)root["name"] ?? "")));

            var modesTbl = new Table(script);
            if (root["overdrive_modes"] is JArray modes)
            {
                int n = 0;
                foreach (var row in modes)
                {
                    var r = new Table(script);
                    r.Set("mode", DynValue.NewNumber(SaveInt(row, "mode")));
                    r.Set("learned", DynValue.NewBoolean(Flag(row, "learned")));
                    r.Set("learnable", DynValue.NewBoolean(Flag(row, "learnable")));
                    r.Set("required", NumberOrNil(row, "required"));
                    r.Set("left", NumberOrNil(row, "left"));
                    r.Set("name", DynValue.NewString(SaveOverdriveModeName((int?)row["mode"] ?? 0)));
                    modesTbl.Set(++n, ReadOnly(m, r, "ffxu.save.stats.overdrive_modes[" + n + "]"));
                }
            }
            if (root["overdrive_modes"] is JArray) // an aeon has none: nil, as the party's fields are for it
                tbl.Set("overdrive_modes", ReadOnly(m, modesTbl, "ffxu.save.stats.overdrive_modes"));
            return ReadOnly(m, tbl, "ffxu.save.stats");
        }

        /// <summary><c>ffxu.save.abilities(chr)</c>: the character's (or aeon's) learned abilities, tab by tab (the
        /// game's own lists: skill, special, black, white): each command with its name, whether it is learned, whether
        /// the character starts with it or the sphere grid teaches it (so it cannot be forgotten), and the native refusal
        /// (<c>refuse</c>, or <c>nil</c>) of forgetting it.</summary>
        private DynValue SaveReadAbilities(Mod m, CallbackArguments a)
        {
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, "ffxu.save.abilities");
            if (_services is not IModSaveEditor svc
                || !svc.SaveEditorState("abilities:" + chr.ToString(CultureInfo.InvariantCulture), out string json)
                || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("name", DynValue.NewString(LivePartyName(chr, (string)root["name"] ?? "")));
            tbl.Set("aeon", DynValue.NewBoolean(Flag(root, "aeon")));
            tbl.Set("joined", DynValue.NewBoolean(Flag(root, "joined")));
            var tabsTbl = new Table(script);
            int t = 0;
            if (root["tabs"] is JArray tabs)
            {
                foreach (var tab in tabs)
                {
                    t++;
                    var tt = new Table(script);
                    tt.Set("tab", DynValue.NewString(Clip((string)tab["tab"] ?? "", MaxStringLength)));
                    tt.Set("learned", DynValue.NewNumber(SaveInt(tab, "learned")));
                    var rowsTbl = new Table(script);
                    int n = 0;
                    if (tab["abilities"] is JArray rows)
                    {
                        foreach (var row in rows)
                        {
                            int cmd = (int?)row["cmd"] ?? 0;
                            n++;
                            var r = new Table(script);
                            r.Set("cmd", DynValue.NewNumber(cmd));
                            r.Set("name", DynValue.NewString(Clip(ResolveCommandName((uint)cmd), MaxStringLength)));
                            r.Set("learned", DynValue.NewBoolean(Flag(row, "learned")));
                            r.Set("starting", DynValue.NewBoolean(Flag(row, "starting")));
                            r.Set("grid", DynValue.NewBoolean(Flag(row, "grid")));
                            r.Set("can_forget", DynValue.NewBoolean(Flag(row, "can_forget")));
                            string refuse = (string)row["refuse"] ?? "";
                            r.Set("refuse", refuse.Length == 0 ? DynValue.Nil : DynValue.NewString(Clip(refuse, MaxStringLength)));
                            rowsTbl.Set(n, ReadOnly(m, r, "ffxu.save.abilities.tabs[" + t + "].abilities[" + n + "]"));
                        }
                    }
                    tt.Set("abilities", ReadOnly(m, rowsTbl, "ffxu.save.abilities.tabs[" + t + "].abilities"));
                    tabsTbl.Set(t, ReadOnly(m, tt, "ffxu.save.abilities.tabs[" + t + "]"));
                }
            }
            tbl.Set("tabs", ReadOnly(m, tabsTbl, "ffxu.save.abilities.tabs"));
            return ReadOnly(m, tbl, "ffxu.save.abilities");
        }

                private static int SaveInt(JToken token, string name) => (int?)token[name] ?? 0;

        private static DynValue NumberOrNil(JToken token, string name)
        {
            var value = token[name];
            return value != null && value.Type == JTokenType.Integer ? DynValue.NewNumber((int)value) : DynValue.Nil;
        }

        /// <summary>The status page's name of Overdrive mode <paramref name="mode"/> (the game's text when the status page
        /// has it, else its own list).</summary>
        public static string SaveOverdriveModeName(int mode) =>
            FFXU.Runtime.UI.FieldMenu.StatusOverdriveTheme.OverdriveModeName(unchecked((byte)mode));

        private static string SaveStatKey(CallbackArguments a, int index, string fn)
        {
            var v = a.Count > index ? a[index] : DynValue.Nil;
            if (v.Type == DataType.String)
                for (int i = 0; i < SaveStatKinds.GetLength(0); i++)
                    if (string.Equals(v.String, SaveStatKinds[i, 0], StringComparison.OrdinalIgnoreCase)) return SaveStatKinds[i, 0];
            throw new ScriptRuntimeException(fn + ": argument " + (index + 1)
                + " must be hp, mp, max_hp, max_mp or a stat's name (strength, defense, magic, magic_defense, agility, luck, evasion, accuracy)");
        }

        private static string SaveStatLabel(string key)
        {
            for (int i = 0; i < SaveStatKinds.GetLength(0); i++)
                if (SaveStatKinds[i, 0] == key) return SaveStatKinds[i, 1];
            return key;
        }

                /// <summary>A character's name for a log line: the game's own when a save is loaded, else the save's name.</summary>
        private string SaveCharacterName(int chr) =>
            LivePartyName(chr, (uint)chr < (uint)SaveCharacterNames.Length ? SaveCharacterNames[chr] : "");

        private static string Num(JToken value) => ((int?)value ?? 0).ToString("N0", CultureInfo.InvariantCulture);

        // ---- ffxu.cheats.save_* (API 39, cheat-gated, frame-boundary queued) ----------------------------------------

        /// <summary><c>ffxu.cheats.save_set_stat(chr, stat, value, done)</c>: HP or MP (never 0 HP, never above the
        /// maximum), a maximum or a stat before gear; the game's limits apply and refusals say why.</summary>
        private DynValue SaveSetStat(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_stat";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            string stat = SaveStatKey(a, 1, fn);
            int value = SaveWholeNumber(a, 2, 0, SaveStatValueLast, "a whole number 0..99,999 (value)", fn);
            var done = OptionalCallback(a, 3, fn);
            string what = "set " + SaveCharacterName(chr) + "'s " + SaveStatLabel(stat) + " to " + value.ToString(CultureInfo.InvariantCulture);
            string req = new JObject
            {
                ["op"] = "set_stat",
                ["chr"] = chr,
                ["stat"] = stat,
                ["value"] = value,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetAp(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_ap";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int ap = SaveWholeNumber(a, 1, 0, 999_999_999, "a whole number 0..999,999,999 (AP)", fn);
            var done = OptionalCallback(a, 2, fn);
            string req = new JObject { ["op"] = "set_ap", ["chr"] = chr, ["value"] = ap }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, "set " + SaveCharacterName(chr) + "'s AP to " + ap.ToString(CultureInfo.InvariantCulture), done);
        }

        private DynValue SaveSetSlv(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_slv";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int slv = SaveWholeNumber(a, 1, 0, SaveSlvLast, "a whole number 0..99 (S.Lv)", fn);
            var done = OptionalCallback(a, 2, fn);
            string req = new JObject { ["op"] = "set_slv", ["chr"] = chr, ["value"] = slv }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, "set " + SaveCharacterName(chr) + "'s S.Lv to " + slv.ToString(CultureInfo.InvariantCulture), done);
        }

        private DynValue SaveSetKills(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_kills";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int kills = SaveWholeNumber(a, 1, 0, 99_999_999, "a whole number 0..99,999,999 (kills)", fn);
            var done = OptionalCallback(a, 2, fn);
            string req = new JObject { ["op"] = "set_kills", ["chr"] = chr, ["value"] = kills }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, "set " + SaveCharacterName(chr) + "'s kills to " + kills.ToString(CultureInfo.InvariantCulture), done);
        }

        private static bool SaveBoolean(CallbackArguments a, int index, string what, string fn)
        {
            if (a.Count > index && a[index].Type == DataType.Boolean) return a[index].Boolean;
            throw new ScriptRuntimeException(fn + ": argument " + (index + 1) + " must be a boolean (" + what + ")");
        }

        private DynValue SaveSetOverdriveMode(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_overdrive_mode";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int mode = SaveWholeNumber(a, 1, 0, SaveOverdriveModeLast, "an Overdrive mode 0..16", fn);
            bool learned = SaveBoolean(a, 2, "learned", fn);
            var done = OptionalCallback(a, 3, fn);
            string req = new JObject { ["op"] = "set_overdrive_mode", ["chr"] = chr, ["mode"] = mode, ["learned"] = learned }
                .ToString(Newtonsoft.Json.Formatting.None);
            string what = (learned ? "have " : "make ") + SaveCharacterName(chr) + (learned ? " learn Overdrive mode " : " forget Overdrive mode ")
                + SaveOverdriveModeName(mode);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetOverdriveCurrent(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_overdrive_current";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int mode = SaveWholeNumber(a, 1, 0, SaveOverdriveModeLast, "an Overdrive mode 0..16", fn);
            var done = OptionalCallback(a, 2, fn);
            string req = new JObject { ["op"] = "set_overdrive_current", ["chr"] = chr, ["mode"] = mode }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, "switch " + SaveCharacterName(chr) + " to Overdrive mode " + SaveOverdriveModeName(mode), done);
        }

        private DynValue SaveSetLearned(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_learned";
            int chr = SaveWholeNumber(a, 0, 0, SaveCharacterLast, SaveCharacterWhat, fn);
            int cmd = SaveWholeNumber(a, 1, (int)SavePageCommandFirst, (int)SavePageCommandLast, "an ability id 0x3000..0x305f", fn);
            bool learned = SaveBoolean(a, 2, "learned", fn);
            var done = OptionalCallback(a, 3, fn);
            string req = new JObject { ["op"] = "set_learned", ["chr"] = chr, ["cmd"] = cmd, ["learned"] = learned }
                .ToString(Newtonsoft.Json.Formatting.None);
            string name = ResolveCommandName((uint)cmd);
            string what = (learned ? "have " : "make ") + SaveCharacterName(chr) + (learned ? " learn " : " forget ") + name;
            return QueueSaveEdit(m, req, what, done);
        }

        /// <summary>The log line of an answered API 39 edit, and its toast when <paramref name="compact"/>: a toast is one
        /// row, so it says who and the new value only.</summary>
        private string SaveStatsSummary(JObject result, bool compact)
        {
            string who = LivePartyName((int?)result["chr"] ?? -1, (string)result["name"] ?? "");
            bool changed = (bool?)result["changed"] == true;
            switch ((string)result["op"] ?? "")
            {
                case "set_stat":
                {
                    string label = SaveStatLabel((string)result["stat"] ?? "");
                    if (compact) return $"{who} {label} {Num(result["value_after"])}";
                    return changed
                        ? $"{who}: {label} {Num(result["value_before"])} → {Num(result["value_after"])}"
                        : $"{who}: {label} stays {Num(result["value_after"])}";
                }
                case "set_ap":
                    if (compact) return $"{who} AP {Num(result["ap_after"])}";
                    return changed ? $"{who}: AP {Num(result["ap_before"])} → {Num(result["ap_after"])}" : $"{who}: AP stays {Num(result["ap_after"])}";
                case "set_slv":
                    if (compact) return $"{who} S.Lv {Num(result["slv_after"])}";
                    return changed ? $"{who}: S.Lv {Num(result["slv_before"])} → {Num(result["slv_after"])}" : $"{who}: S.Lv stays {Num(result["slv_after"])}";
                case "set_kills":
                    return compact ? $"{who} {Num(result["kills_after"])} kills" : $"{who}: {Num(result["kills_after"])} kills";
                case "set_overdrive_mode":
                {
                    string mode = SaveOverdriveModeName((int?)result["mode"] ?? 0);
                    bool learned = (bool?)result["learned"] == true;
                    if (compact && changed) return learned ? $"{who} learned {mode}" : $"{who} forgot {mode}";
                    if (!changed) return learned ? $"{mode} already learned" : $"{mode} not learned";
                    return learned ? $"{who}: Overdrive mode {mode} learned" : $"{who}: Overdrive mode {mode} forgotten";
                }
                case "set_overdrive_current":
                    return $"{who}: Overdrive {SaveOverdriveModeName((int?)result["mode"] ?? 0)}";
                case "set_learned":
                {
                    string ability = ResolveCommandName((uint)((int?)result["cmd"] ?? 0));
                    bool learned = (bool?)result["learned"] == true;
                    if (!changed) return learned ? $"{ability} already learned" : $"{ability} not learned";
                    return learned ? $"{who} learned {ability}" : $"{who} forgot {ability}";
                }
                default:
                    return "save updated";
            }
        }
    }
}
