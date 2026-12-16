// FFXU (lane B473, mods-requests-2): mod API 41 — the arena list's own monster per row (ffxu.state.arena.monsters)
// and the arena fiends of the region the room lies in (ffxu.state.arena_region, the arena_region_changed event).
// The values come from ArenaRegion.cs; this file only shows them to a mod at API 41 or newer.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary>API 41 (lane B473): ffxu.state.arena.monsters, ffxu.state.arena_region and its rows.</summary>
            internal Table ArenaMonsters, ArenaRegion, ArenaRegionFiends;
        }

        /// <summary>
        /// Adds API 41's tables to a mod's state tables: after API 13's, which make ffxu.state.arena, and before
        /// ffxu.state is wrapped (the tables are set into it). A mod at API 40 or lower never gets them.
        /// </summary>
        private void Api41Tables(Mod m)
        {
            var script = m.Script;
            m.ArenaMonsters = new Table(script);
            m.Arena.Set("monsters", ReadOnly(m, m.ArenaMonsters, "ffxu.state.arena.monsters"));
            m.ArenaRegion = new Table(script);
            m.ArenaRegion.Set("known", DynValue.False);
            m.ArenaRegion.Set("area", DynValue.NewNumber(0));
            m.ArenaRegionFiends = new Table(script);
            m.ArenaRegion.Set("fiends", ReadOnly(m, m.ArenaRegionFiends, "ffxu.state.arena_region.fiends"));
            m.State.Set("arena_region", ReadOnly(m, m.ArenaRegion, "ffxu.state.arena_region"));
        }

        /// <summary>
        /// Copies API 41's fields into the mod's read-only tables where they changed: the 139-row monster array when
        /// <see cref="ModState.ArenaMonstersVersion"/> moved, the region when <see cref="ModState.ArenaRegionVersion"/>
        /// moved (then only the rows that differ are built anew).
        /// </summary>
        private void PushState41(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.ArenaMonstersVersion != s.ArenaMonstersVersion || p.ArenaMonstersKnown != s.ArenaMonstersKnown)
            {
                p.ArenaMonstersVersion = s.ArenaMonstersVersion;
                p.ArenaMonstersKnown = s.ArenaMonstersKnown;
                PushRows(m.ArenaMonsters, p.ArenaMonsters, s.ArenaMonsters, s.ArenaMonstersKnown, all);
            }
            if (!all && p.ArenaRegionVersion == s.ArenaRegionVersion) return;
            p.ArenaRegionVersion = s.ArenaRegionVersion;
            m.ArenaRegion.Set("known", DynValue.NewBoolean(s.ArenaRegionKnown));
            m.ArenaRegion.Set("area", DynValue.NewNumber(s.ArenaRegionArea));
            int n = s.ArenaRegionRows.Count;
            for (int i = 0; i < n; i++)
            {
                bool same = !all && i < p.ArenaRegionRows.Count && p.ArenaRegionRows[i] == s.ArenaRegionRows[i] && p.ArenaRegionNames[i] == s.ArenaRegionNames[i];
                if (same) continue;
                var row = new Table(m.Script);
                row.Set("row", DynValue.NewNumber(s.ArenaRegionRows[i]));
                row.Set("name", DynValue.NewString(s.ArenaRegionNames[i]));
                m.ArenaRegionFiends.Set(i + 1, ReadOnly(m, row, "ffxu.state.arena_region.fiends"));
            }
            while (p.ArenaRegionRows.Count > n)
            {
                m.ArenaRegionFiends.Remove(p.ArenaRegionRows.Count);
                p.ArenaRegionRows.RemoveAt(p.ArenaRegionRows.Count - 1);
                p.ArenaRegionNames.RemoveAt(p.ArenaRegionNames.Count - 1);
            }
            while (p.ArenaRegionRows.Count < n)
            {
                p.ArenaRegionRows.Add(-1);
                p.ArenaRegionNames.Add("");
            }
            for (int i = 0; i < n; i++)
            {
                p.ArenaRegionRows[i] = s.ArenaRegionRows[i];
                p.ArenaRegionNames[i] = s.ArenaRegionNames[i];
            }
        }

        /// <summary>A stopped mod's tables go with it (a reloaded mod pushes everything again).</summary>
        private static void StopApi41(Mod m)
        {
            m.ArenaMonsters = m.ArenaRegion = m.ArenaRegionFiends = null;
            m.Pushed.ArenaRegionRows.Clear();
            m.Pushed.ArenaRegionNames.Clear();
        }
    }
}
