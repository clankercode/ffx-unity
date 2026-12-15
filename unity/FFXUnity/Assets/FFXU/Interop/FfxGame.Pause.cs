#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B418 (pause-menu-polish): the game's own pause transition and "Quit to Start Screen"
    // (native/include/ffx_unity_core.h: ffxu_pause_fade, ffxu_request_title).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_pause_fade(IntPtr g);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_request_title(IntPtr g);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_take_title_result(IntPtr g);

        private bool _noPauseFade;

        /// <summary>
        /// The newest update's pause depth: 0 (none) to 64 (in full), <c>0x80 - g_PauseFade</c> while <c>g_PauseOn</c>; the
        /// game's Start steps it by 4 an update, 16 updates in and 16 out. -1 with a native library from before this
        /// call existed (the caller then times its own fade); 0 without a game.
        /// </summary>
        public int PauseFade()
        {
            if (_game == IntPtr.Zero) return 0;
            if (_noPauseFade) return -1;
            try
            {
                return (int)ffxu_pause_fade(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noPauseFade = true;
                return -1;
            }
        }

        /// <summary>
        /// "Quit to Start Screen": back to the title the game's own way (<c>AtelJumpGameOver</c>, as after a lost battle)
        /// at the next boundary, where a load could go (<see cref="LoadAvailability"/> 1 or 7, not at the title). The
        /// outcome arrives in <see cref="RequestResults"/> ("title: ..."). False when refused or the library lacks it.
        /// </summary>
        public bool RequestTitle()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_request_title(_game) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>The last <see cref="RequestTitle"/>'s outcome once the game ran it: 1 jumped, -1 refused, 0 not yet.
        /// A non-zero answer is read once.</summary>
        public int TakeTitleResult()
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_take_title_result(_game); }
            catch (EntryPointNotFoundException) { return -1; }
        }
    }
}
