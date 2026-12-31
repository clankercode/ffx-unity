#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane mp-duel-battle-ui: how the running duel stands, for the battle's screens (native/include/ffx_unity_core.h,
    // ffxu_battle_sync_duel; docs/multiplayer-duel-engine.md). Read only. The import has a name of its own, so that the
    // duel's own interop can bind the same export beside it.
    public sealed partial class FfxGame
    {
        /// <summary>Where a duel stands: <c>ffxu_battle_duel_state</c> (16 bytes). It has no teams in it.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct DuelStanding
        {
            public const uint None = 0, Loads = 1, Fought = 2, Over = 3;

            /// <summary><see cref="None"/> yet, its battle <see cref="Loads"/>, its six are in place
            /// (<see cref="Fought"/>), <see cref="Over"/>. The last duel's stays <see cref="Over"/> until the next one.</summary>
            public uint Stage;
            /// <summary><c>FFXU_DUEL_*</c>: 0 no result yet, 1 A wins, 2 B wins, 3 a draw, 4 A forfeits, 5 B forfeits.</summary>
            public uint Result;
            /// <summary>The team that left: 0 A, 1 B, 3 none.</summary>
            public uint Forfeit;
            /// <summary>The stage's monsters, a bit for each slot: never shown, never in the battle.</summary>
            public uint Hidden;
        }

        [DllImport(NativeMethods.Library, EntryPoint = "ffxu_battle_sync_duel", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int read_duel_standing(IntPtr g, out DuelStanding state);

        private bool _noDuelStanding;

        /// <summary>How the running duel stands, else the last one. False without a game or with an older native library.</summary>
        public bool TryDuelStanding(out DuelStanding state)
        {
            state = default;
            if (_game == IntPtr.Zero || _noDuelStanding) return false;
            try { return read_duel_standing(_game, out state) == 1; }
            catch (EntryPointNotFoundException) { _noDuelStanding = true; return false; }
        }
    }
}
