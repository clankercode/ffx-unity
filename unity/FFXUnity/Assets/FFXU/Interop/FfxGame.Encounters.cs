#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B614 (mp-encounters): random battles as a mod may steer them (native/include/ffx_unity_core.h,
    // ffxu_encounters_*). The game's own switch is never written.
    public sealed partial class FfxGame
    {
        /// <summary>Whether a step can lead to a random battle: <c>ffxu_encounters_state</c> (32 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct EncountersState
        {
            /// <summary>The game's own switch (<c>g_BattleEnable</c>).</summary>
            public uint GameOn;
            /// <summary>The player's booster: 0 none, 1 normal, 2 frequent.</summary>
            public uint Mode;
            /// <summary>0 while somebody wears No Encounters (it counts in mode 1 only).</summary>
            public uint GearOn;
            /// <summary>1 while the wish for none holds.</summary>
            public uint Off;
            /// <summary>1 while the wish to hold those that come does.</summary>
            public uint Hold;
            /// <summary>Battles held so far in this process: another number, another battle.</summary>
            public uint Held;
            /// <summary>The held battle: map &lt;&lt; 16 | formation; 0 when it cannot be read.</summary>
            public uint Label;
            /// <summary>How long it is still held at most, in milliseconds; 0 when none is.</summary>
            public uint LeftMs;
        }

        /// <summary><see cref="WantEncounters"/>'s flags: no random battles; hold those that come (a call without it lets
        /// the one held now start).</summary>
        public const uint EncountersOff = 1, EncountersHold = 2;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_encounters_want(IntPtr g, uint flags);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_encounters_status(IntPtr g, out EncountersState state);

        private bool _noEncounters;

        /// <summary>
        /// What is wanted of the random battles (<see cref="EncountersOff"/>, <see cref="EncountersHold"/>, 0 the game's own way). It holds for 10 s after
        /// it was last said: say it every frame while it is wanted. False without a game or with an older native library.
        /// </summary>
        public bool WantEncounters(uint flags)
        {
            if (_game == IntPtr.Zero || _noEncounters) return false;
            try { return ffxu_encounters_want(_game, flags) == 1; }
            catch (EntryPointNotFoundException) { _noEncounters = true; return false; }
        }

        /// <summary>The game's switches as they stand, and the wish. False without a running game or with an older native
        /// library.</summary>
        public bool TryEncounters(out EncountersState state)
        {
            state = default;
            if (_game == IntPtr.Zero || _noEncounters) return false;
            try { return ffxu_encounters_status(_game, out state) == 1; }
            catch (EntryPointNotFoundException) { _noEncounters = true; return false; }
        }
    }
}
