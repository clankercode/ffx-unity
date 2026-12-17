// FFXU (lane B506, arena-helper): mod API 50 — every arena list row's fiend name in the player's language
// (ffxu.state.arena.names), for the arena window's fiend lists. The names come from ArenaRegion.cs's reader (the
// enemy editor's whole-language monster list); this file only shows them to a mod at API 50 or newer.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary>API 50 (lane B506): ffxu.state.arena.names, one name per arena list row.</summary>
            internal Table ArenaNames;
            /// <summary>API 50 (lane B506): ffxu.state.arena.area_names, keyed by Area Conquest area id.</summary>
            internal Table ArenaAreaNames;
        }

        /// <summary>Adds API 50's names tables into ffxu.state.arena (after API 41's monsters and region tables).</summary>
        private void Api50Tables(Mod m)
        {
            m.ArenaNames = new Table(m.Script);
            m.Arena.Set("names", ReadOnly(m, m.ArenaNames, "ffxu.state.arena.names"));
            m.ArenaAreaNames = new Table(m.Script);
            m.Arena.Set("area_names", ReadOnly(m, m.ArenaAreaNames, "ffxu.state.arena.area_names"));
        }

        /// <summary>
        /// Copies API 50's names into the mod's read-only tables where they changed, gated on
        /// <see cref="ModState.ArenaNamesVersion"/> and <see cref="ModState.ArenaAreaNamesVersion"/> so the walks
        /// cost nothing while the names hold.
        /// </summary>
        private void PushState50(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.ArenaNamesVersion != s.ArenaNamesVersion)
            {
                p.ArenaNamesVersion = s.ArenaNamesVersion;
                PushNames(m.ArenaNames, p.ArenaNames, s.ArenaNames, all);
            }
            if (all || p.ArenaAreaNamesVersion != s.ArenaAreaNamesVersion)
            {
                p.ArenaAreaNamesVersion = s.ArenaAreaNamesVersion;
                PushAreaNames(m.ArenaAreaNames, p.ArenaAreaNames, s.ArenaAreaNames, all);
            }
        }

        /// <summary>One name per list row, 1-based; a row's name is replaced when it differs (never nil: "" for none).</summary>
        private static void PushNames(Table t, string[] pushed, string[] now, bool all)
        {
            for (int i = 0; i < now.Length && i < pushed.Length; i++)
            {
                string name = now[i] ?? "";
                if (!all && pushed[i] == name) continue;
                pushed[i] = name;
                t.Set(i + 1, DynValue.NewString(name));
            }
        }

        /// <summary>The keeper screens' area names keyed by their area id; an area without a keeper screen has no key.</summary>
        private static void PushAreaNames(Table t, string[] pushed, string[] now, bool all)
        {
            for (int area = 0; area < now.Length && area < pushed.Length; area++)
            {
                string name = now[area] ?? "";
                if (name.Length == 0)
                {
                    if (string.IsNullOrEmpty(pushed[area])) continue; // no keeper screen: the key stays nil
                    pushed[area] = ""; // a name that went away (an unnamed area in this language) clears, never goes stale
                    t.Set(area, DynValue.Nil);
                    continue;
                }
                if (!all && pushed[area] == name) continue;
                pushed[area] = name;
                t.Set(area, DynValue.NewString(name));
            }
        }

        /// <summary>A stopped mod's tables go with it (a reloaded mod pushes everything again).</summary>
        private static void StopApi50(Mod m)
        {
            m.ArenaNames = null;
            m.ArenaAreaNames = null;
        }
    }
}
