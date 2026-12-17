// FFXU (lane B506, arena-helper): mod API 45 — every arena list row's fiend name in the player's language
// (ffxu.state.arena.names), for the arena window's fiend lists. The names come from ArenaRegion.cs's reader (the
// enemy editor's whole-language monster list); this file only shows them to a mod at API 45 or newer.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary>API 45 (lane B506): ffxu.state.arena.names, one name per arena list row.</summary>
            internal Table ArenaNames;
        }

        /// <summary>Adds API 45's names table into ffxu.state.arena (after API 41's monsters and region tables).</summary>
        private void Api45Tables(Mod m)
        {
            m.ArenaNames = new Table(m.Script);
            m.Arena.Set("names", ReadOnly(m, m.ArenaNames, "ffxu.state.arena.names"));
        }

        /// <summary>
        /// Copies API 45's names into the mod's read-only table where they changed: one row when its string differs,
        /// gated on <see cref="ModState.ArenaNamesVersion"/> so the walk costs nothing while the names hold.
        /// </summary>
        private void PushState45(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.ArenaNamesVersion != s.ArenaNamesVersion)
            {
                p.ArenaNamesVersion = s.ArenaNamesVersion;
                PushNames(m.ArenaNames, p.ArenaNames, s.ArenaNames, all);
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

        /// <summary>A stopped mod's table goes with it (a reloaded mod pushes everything again).</summary>
        private static void StopApi45(Mod m)
        {
            m.ArenaNames = null;
        }
    }
}
