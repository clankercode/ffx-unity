#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B163: whether one of the game's timed mini-games runs (native/include/ffx_unity_core.h, ffxu_minigame_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_minigame_state(IntPtr g);

        private bool _noMinigame;

        /// <summary>
        /// The newest update's mini-game: the reason in the low byte (0 none, 1 a raw-pad loop, 2 an Overdrive window,
        /// 3 a booster map, 4 booster magic, 5 a game clock, 6 a blitzball match, 7 a challenge loop, 8 a patrol, 9 the
        /// Bevelle conveyor, 10 the Thunder Plains' lightning dodge); for 1, 5, 7, 8, 9 and 10, the controller in bits 8..15 and
        /// the worker in bits 16..31. 0 without a game or with a native library from before this call existed.
        /// </summary>
        public uint MinigameState()
        {
            if (_game == IntPtr.Zero || _noMinigame) return 0;
            try
            {
                return ffxu_minigame_state(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noMinigame = true;
                return 0;
            }
        }
    }
}
