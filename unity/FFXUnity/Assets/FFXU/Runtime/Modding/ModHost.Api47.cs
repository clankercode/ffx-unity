// FFXU (lane B518, save-editor-5): mod API 47 — the save editor's blitzball players: a read-only ffxu.save.blitzball
// (the six teams with the Aurochs first, each player's level, tech slots in use/available, the five equipped techs and
// the learned techs, then the free agents), the game's player, team and tech names in ffxu.data
// (blitz_player_name, blitz_team_name, blitz_tech_name), and cheat-gated edits in ffxu.cheats (save_set_blitz_level,
// save_set_blitz_tech_learned, save_set_blitz_equipped) through API 26's queue (ModHost.Api26.cs). The native side
// owns every rule (native/ffx-unity-core/src/save_editor/blitz.rs): this file parses Lua arguments, queues typed edits
// and turns native JSON into Lua tables. Names are the game's own text.
using System;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 47: the game's blitzball technique names. A service of its own so the API 21 fakes
    /// (<see cref="IModBlitzScorers"/>) keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModBlitzTechNames
    {
        /// <summary>The game's name of tech <paramref name="techId"/> (1..60) in the player's language, or empty when
        /// no game is loaded or it has none.</summary>
        string ResolveBlitzTechName(int techId);
    }

    public sealed partial class ModHost
    {
        /// <summary>The blitzball players the save holds (ids <c>0..59</c>) and the techs (<c>1..60</c>).</summary>
        private const int SaveBlitzPlayers = 60, SaveBlitzTeams = 6, SaveBlitzTechFirst = 1, SaveBlitzTechLast = 60;
        private const int SaveBlitzEquippedSlots = 5, SaveBlitzFreeAgentTeam = 0xff, SaveBlitzLevelMin = 1, SaveBlitzLevelMax = 99;

        /// <summary>Adds API 47 (<c>ffxu.save.blitzball</c>) to an API 47+ mod's <c>ffxu.save</c> (built by
        /// <see cref="Api26"/>).</summary>
        private void Api47Save(Mod m, Table save)
        {
            save.Set("blitzball", DynValue.NewCallback((c, a) => SaveReadBlitzball(m), "blitzball"));
        }

        /// <summary>Adds API 47 (<c>ffxu.cheats.save_set_blitz_level</c>, <c>save_set_blitz_tech_learned</c>,
        /// <c>save_set_blitz_equipped</c>) to an API 47+ mod's <c>ffxu.cheats</c> (built by
        /// <see cref="Api26Cheats"/>).</summary>
        private void Api47Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_blitz_level", DynValue.NewCallback((c, a) => SaveSetBlitzLevel(m, a), "save_set_blitz_level"));
            cheats.Set("save_set_blitz_tech_learned", DynValue.NewCallback((c, a) => SaveSetBlitzTechLearned(m, a), "save_set_blitz_tech_learned"));
            cheats.Set("save_set_blitz_equipped", DynValue.NewCallback((c, a) => SaveSetBlitzEquipped(m, a), "save_set_blitz_equipped"));
        }

        /// <summary>Adds API 47 (<c>ffxu.data.blitz_player_name</c>, <c>blitz_team_name</c>,
        /// <c>blitz_tech_name</c>) to an API 47+ mod's <c>ffxu.data</c> (built by <see cref="Api3"/>).</summary>
        private void Api47Data(Mod m, Table data)
        {
            data.Set("blitz_player_name", DynValue.NewCallback((c, a) => DataBlitzPlayerName(m, a), "blitz_player_name"));
            data.Set("blitz_team_name", DynValue.NewCallback((c, a) => DataBlitzTeamName(m, a), "blitz_team_name"));
            data.Set("blitz_tech_name", DynValue.NewCallback((c, a) => DataBlitzTechName(m, a), "blitz_tech_name"));
        }

        // ---- ffxu.save.blitzball (API 47, read-only, nil when no game is loaded) ------------------------------------

        private DynValue SaveReadBlitzball(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("blitzball", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("players", DynValue.NewNumber(Int(root, "players")));

            var teamsTbl = new Table(script);
            if (root["teams"] is JArray teams)
            {
                int n = 0;
                foreach (var row in teams)
                {
                    var team = new Table(script);
                    team.Set("team", DynValue.NewNumber(Int(row, "team")));
                    team.Set("size", DynValue.NewNumber(Int(row, "size")));
                    team.Set("players", SaveBlitzPlayerList(m, row["players"] as JArray,
                        "ffxu.save.blitzball.teams[" + (n + 1) + "].players"));
                    teamsTbl.Set(++n, ReadOnly(m, team, "ffxu.save.blitzball.teams[" + n + "]"));
                }
            }
            tbl.Set("teams", ReadOnly(m, teamsTbl, "ffxu.save.blitzball.teams"));
            tbl.Set("free_agents", SaveBlitzPlayerList(m, root["free_agents"] as JArray, "ffxu.save.blitzball.free_agents"));
            return ReadOnly(m, tbl, "ffxu.save.blitzball");
        }

        private DynValue SaveBlitzPlayerList(Mod m, JArray rows, string what)
        {
            var script = m.Script;
            var list = new Table(script);
            if (rows == null) return ReadOnly(m, list, what);
            int n = 0;
            foreach (var row in rows)
            {
                var p = new Table(script);
                p.Set("player", DynValue.NewNumber(Int(row, "player")));
                p.Set("team", DynValue.NewNumber(Int(row, "team")));
                p.Set("level", DynValue.NewNumber(Int(row, "level")));
                p.Set("slots", DynValue.NewNumber(Int(row, "slots")));
                p.Set("slots_by_level", DynValue.NewNumber(Int(row, "slots_by_level")));
                p.Set("max_slots", DynValue.NewNumber(Int(row, "max_slots")));
                var equipped = new Table(script);
                if (row["equipped"] is JArray equippedRows)
                {
                    for (int i = 0; i < equippedRows.Count; i++)
                        equipped.Set(i + 1, DynValue.NewNumber((int)equippedRows[i]));
                }
                p.Set("equipped", ReadOnly(m, equipped, what + "[" + (n + 1) + "].equipped"));
                var learned = new Table(script);
                if (row["learned"] is JArray learnedRows)
                {
                    for (int i = 0; i < learnedRows.Count; i++)
                        learned.Set(i + 1, DynValue.NewNumber((int)learnedRows[i]));
                }
                p.Set("learned", ReadOnly(m, learned, what + "[" + (n + 1) + "].learned"));
                list.Set(++n, ReadOnly(m, p, what + "[" + n + "]"));
            }
            return ReadOnly(m, list, what);
        }

        // ---- ffxu.data blitzball names (API 47, read-only, not cheat-gated) -----------------------------------------

        /// <summary><c>ffxu.data.blitz_player_name(id)</c>: the game's name of blitzball player <paramref name="id"/>
        /// (<c>0..59</c>) in the player's language; or <c>nil, reason</c> while no game is loaded or it has none.</summary>
        private DynValue DataBlitzPlayerName(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(ItemNameReadSteps);
            var v = a[0];
            if (v.Type != DataType.Number || Math.Floor(v.Number) != v.Number || v.Number < 0 || v.Number >= SaveBlitzPlayers)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"blitzball player must be 0..{SaveBlitzPlayers - 1}"));
            int id = (int)v.Number;
            string name = BlitzPlayerNameOrNull(id);
            if (string.IsNullOrEmpty(name))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"no name for blitzball player {id}: no game is loaded, or it has no such player"));
            return DynValue.NewString(Clip(name, MaxStringLength));
        }

        /// <summary><c>ffxu.data.blitz_team_name(id)</c>: the game's name of blitzball team <paramref name="id"/>
        /// (<c>0..5</c>, or <c>0xff</c> for the free agents); or <c>nil, reason</c> while no game is loaded.</summary>
        private DynValue DataBlitzTeamName(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(ItemNameReadSteps);
            var v = a[0];
            if (v.Type != DataType.Number || Math.Floor(v.Number) != v.Number
                || !((v.Number >= 0 && v.Number < SaveBlitzTeams) || v.Number == SaveBlitzFreeAgentTeam))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"blitzball team must be 0..{SaveBlitzTeams - 1} or {SaveBlitzFreeAgentTeam} (free agents)"));
            int id = (int)v.Number;
            string name = BlitzTeamNameOrNull(id);
            if (string.IsNullOrEmpty(name))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"no name for blitzball team {id}: no game is loaded, or it has no such team"));
            return DynValue.NewString(Clip(name, MaxStringLength));
        }

        /// <summary><c>ffxu.data.blitz_tech_name(id)</c>: the game's name of blitzball tech <paramref name="id"/>
        /// (<c>1..60</c>) in the player's language; or <c>nil, reason</c> while no game is loaded or it has none.</summary>
        private DynValue DataBlitzTechName(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(ItemNameReadSteps);
            var v = a[0];
            if (v.Type != DataType.Number || Math.Floor(v.Number) != v.Number
                || v.Number < SaveBlitzTechFirst || v.Number > SaveBlitzTechLast)
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"blitzball tech must be {SaveBlitzTechFirst}..{SaveBlitzTechLast}"));
            int id = (int)v.Number;
            string name = BlitzTechNameOrNull(id);
            if (string.IsNullOrEmpty(name))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"no name for blitzball tech {id}: no game is loaded, or it has no such tech"));
            return DynValue.NewString(Clip(name, MaxStringLength));
        }

        // ---- ffxu.cheats.save_* (API 47, cheat-gated, frame-boundary queued) ----------------------------------------

        private DynValue SaveSetBlitzLevel(Mod m, CallbackArguments a)
        {
            int player = SaveWholeNumber(a, 0, 0, SaveBlitzPlayers - 1, "a blitzball player id 0..59", "ffxu.cheats.save_set_blitz_level");
            int level = SaveWholeNumber(a, 1, SaveBlitzLevelMin, SaveBlitzLevelMax, "a level 1..99", "ffxu.cheats.save_set_blitz_level");
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_blitz_level");
            string what = $"set {BlitzPlayerName(player)} level to {level.ToString(CultureInfo.InvariantCulture)}";
            string req = new JObject
            {
                ["op"] = "set_blitz_level",
                ["player"] = player,
                ["level"] = level,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetBlitzTechLearned(Mod m, CallbackArguments a)
        {
            int player = SaveWholeNumber(a, 0, 0, SaveBlitzPlayers - 1, "a blitzball player id 0..59", "ffxu.cheats.save_set_blitz_tech_learned");
            int tech = SaveWholeNumber(a, 1, SaveBlitzTechFirst, SaveBlitzTechLast, "a tech id 1..60", "ffxu.cheats.save_set_blitz_tech_learned");
            if (a.Count < 3 || a[2].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_blitz_tech_learned: third argument must be a boolean (learned)");
            bool learned = a[2].Boolean;
            var done = OptionalCallback(a, 3, "ffxu.cheats.save_set_blitz_tech_learned");
            string what = $"{(learned ? "learn" : "forget")} {BlitzPlayerName(player)} tech {BlitzTechName(tech)}";
            string req = new JObject
            {
                ["op"] = "set_blitz_tech_learned",
                ["player"] = player,
                ["tech"] = tech,
                ["learned"] = learned,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetBlitzEquipped(Mod m, CallbackArguments a)
        {
            int player = SaveWholeNumber(a, 0, 0, SaveBlitzPlayers - 1, "a blitzball player id 0..59", "ffxu.cheats.save_set_blitz_equipped");
            int slot = SaveWholeNumber(a, 1, 0, SaveBlitzEquippedSlots - 1, "an equipped tech slot 0..4", "ffxu.cheats.save_set_blitz_equipped");
            int tech = SaveWholeNumber(a, 2, 0, SaveBlitzTechLast, "0 (clear) or a tech id 1..60", "ffxu.cheats.save_set_blitz_equipped");
            var done = OptionalCallback(a, 3, "ffxu.cheats.save_set_blitz_equipped");
            string what = tech == 0
                ? $"clear {BlitzPlayerName(player)} slot {slot + 1}"
                : $"equip {BlitzTechName(tech)} to {BlitzPlayerName(player)} slot {slot + 1}";
            string req = new JObject
            {
                ["op"] = "set_blitz_equipped",
                ["player"] = player,
                ["slot"] = slot,
                ["tech"] = tech,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        /// <summary>The toast and log line of an answered API 47 edit.</summary>
        private string SaveBlitzSummary(JObject result, bool compact)
        {
            int player = (int?)result["player"] ?? 0;
            string who = BlitzPlayerName(player);
            switch ((string)result["op"] ?? "")
            {
                case "set_blitz_level":
                {
                    int before = (int?)result["level_before"] ?? 0;
                    int after = (int?)result["level_after"] ?? 0;
                    int slots = (int?)result["slots_after"] ?? 0;
                    if (compact) return before == after ? $"{who} Lv {after}" : $"{who} Lv {before} → {after}";
                    return before == after
                        ? $"{who}: level {after}, {slots} tech slots (unchanged)"
                        : $"{who}: level {before} → {after}, {slots} tech slots";
                }
                case "set_blitz_tech_learned":
                {
                    int tech = (int?)result["tech"] ?? 0;
                    string techName = BlitzTechName(tech);
                    bool after = (bool?)result["learned_after"] == true;
                    bool changed = (bool?)result["changed"] == true;
                    if (!changed) return after ? $"{techName} already learned" : $"{techName} not learned";
                    return after ? $"{who} learned {techName}" : $"{who} forgot {techName}";
                }
                case "set_blitz_equipped":
                {
                    int slot = (int?)result["slot"] ?? 0;
                    int tech = (int?)result["tech_after"] ?? 0;
                    if ((bool?)result["changed"] != true)
                        return $"{who}: equipped slot {slot + 1} unchanged";
                    if (compact)
                        return tech == 0 ? $"{who} slot {slot + 1} cleared" : $"{who} slot {slot + 1}: {BlitzTechName(tech)}";
                    return tech == 0 ? $"{who}: equipped slot {slot + 1} cleared" : $"{who}: equipped slot {slot + 1} ← {BlitzTechName(tech)}";
                }
                default:
                    return "save updated";
            }
        }

        private string BlitzPlayerNameOrNull(int id)
        {
            if (_services is not IModBlitzScorers svc) return null;
            string resolved = svc.ResolveBlitzPlayerName(id);
            // the API 21 reader answers "#id" while no game is loaded or the player has no name
            if (string.IsNullOrEmpty(resolved) || resolved[0] == '#') return null;
            return resolved;
        }

        private string BlitzTeamNameOrNull(int id)
        {
            if (_services is not IModBlitzScorers svc) return null;
            string resolved = svc.ResolveBlitzTeamName(id);
            return string.IsNullOrEmpty(resolved) ? null : resolved;
        }

        private string BlitzTechNameOrNull(int id)
        {
            if (_services is not IModBlitzTechNames svc) return null;
            string resolved = svc.ResolveBlitzTechName(id);
            return string.IsNullOrEmpty(resolved) ? null : resolved;
        }

        /// <summary>The player's name for toasts and logs, or <c>player id</c> when the game has none.</summary>
        private string BlitzPlayerName(int id) => BlitzPlayerNameOrNull(id) ?? $"player {id.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>The tech's name for toasts and logs, or <c>tech id</c> when the game has none.</summary>
        private string BlitzTechName(int id) => BlitzTechNameOrNull(id) ?? $"tech {id.ToString(CultureInfo.InvariantCulture)}";
    }
}
