// FFXU (lane B371, map-fog): mod API 19 — read-only map fog-of-war state (ffxu.map.fog, ffxu.map.revealed_share).
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 19: read-only snapshot of the current room's fog-of-war state for <c>ffxu.map</c>.
    /// </summary>
    public readonly struct ModMapFogState
    {
        public readonly bool Available;
        public readonly bool Active;
        public readonly bool Enabled;
        public readonly int RevealedCells;
        public readonly int TotalCells;
        public readonly int WalkableRevealed;
        public readonly int WalkableTotal;
        public readonly float RevealedShare;
        public readonly uint Generation;

        public ModMapFogState(
            bool available,
            bool active,
            bool enabled,
            int revealedCells,
            int totalCells,
            int walkableRevealed,
            int walkableTotal,
            float revealedShare,
            uint generation)
        {
            Available = available;
            Active = active;
            Enabled = enabled;
            RevealedCells = revealedCells;
            TotalCells = totalCells;
            WalkableRevealed = walkableRevealed;
            WalkableTotal = walkableTotal;
            RevealedShare = revealedShare;
            Generation = generation;
        }
    }

    /// <summary>
    /// API 19: map fog-of-war read service for <c>ffxu.map</c> (no cheat gate). Kept apart from
    /// <see cref="IModServices"/> so older test fakes keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModMap
    {
        ModMapFogState ReadMapFog();
    }

    public sealed partial class ModHost
    {
        private static readonly DynValue MapUnavailableAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("map data is not available in this FFXU"));
        private static readonly DynValue MapNoGameAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));

        public sealed partial class Mod
        {
            internal bool MapFogCached;
            internal bool MapFogActive, MapFogEnabled;
            internal uint MapFogGeneration;
            internal int MapFogWalkableTotal, MapFogWalkableRevealed, MapFogRevealedCells;
            internal DynValue MapFogTableValue;
            internal DynValue MapFogShareValue;
        }

        private void Api19(Mod m, Table ffxu)
        {
            var map = new Table(m.Script);
            map.Set("fog", DynValue.NewCallback((c, a) => MapFogRead(m), "fog"));
            map.Set("revealed_share", DynValue.NewCallback((c, a) => MapFogRevealedShare(m), "revealed_share"));
            ffxu.Set("map", ReadOnly(m, map, "ffxu.map"));
        }

        private bool TryRefreshMapFog(Mod m, out ModMapFogState s, out DynValue error)
        {
            if (_services is not IModMap map)
            {
                s = default;
                error = MapUnavailableAnswer;
                return false;
            }
            s = map.ReadMapFog();
            if (!s.Available)
            {
                error = MapNoGameAnswer;
                return false;
            }
            if (!m.MapFogCached
                || m.MapFogActive != s.Active
                || m.MapFogEnabled != s.Enabled
                || m.MapFogGeneration != s.Generation
                || m.MapFogWalkableTotal != s.WalkableTotal
                || m.MapFogWalkableRevealed != s.WalkableRevealed
                || m.MapFogRevealedCells != s.RevealedCells)
            {
                var tbl = new Table(m.Script);
                tbl.Set("active", DynValue.NewBoolean(s.Active));
                tbl.Set("enabled", DynValue.NewBoolean(s.Enabled));
                tbl.Set("revealed_share", DynValue.NewNumber(s.RevealedShare));
                tbl.Set("revealed_cells", DynValue.NewNumber(s.Active ? s.RevealedCells : 0));
                tbl.Set("total_cells", DynValue.NewNumber(s.Active ? s.TotalCells : 0));
                tbl.Set("walkable_revealed", DynValue.NewNumber(s.Active ? s.WalkableRevealed : 0));
                tbl.Set("walkable_total", DynValue.NewNumber(s.Active ? s.WalkableTotal : 0));
                m.MapFogTableValue = ReadOnly(m, tbl, "ffxu.map.fog");
                m.MapFogShareValue = DynValue.NewNumber(s.RevealedShare);
                m.MapFogActive = s.Active;
                m.MapFogEnabled = s.Enabled;
                m.MapFogGeneration = s.Generation;
                m.MapFogWalkableTotal = s.WalkableTotal;
                m.MapFogWalkableRevealed = s.WalkableRevealed;
                m.MapFogRevealedCells = s.RevealedCells;
                m.MapFogCached = true;
            }
            error = null;
            return true;
        }

        private DynValue MapFogRead(Mod m)
        {
            return TryRefreshMapFog(m, out _, out var err) ? m.MapFogTableValue : err;
        }

        private DynValue MapFogRevealedShare(Mod m)
        {
            return TryRefreshMapFog(m, out _, out var err) ? m.MapFogShareValue : err;
        }
    }
}
