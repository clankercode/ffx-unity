// FFXU (lane B476, menu-cursor-sound): the game's cursor sound, one per move the player makes
// (native/include/ffx_unity_cursor_sound.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_cursor_sound_quiet(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_cursor_sound_stats(IntPtr g, out uint played, out uint dropped, out uint asks);

        private bool _noCursorSound;

        /// <summary>
        /// Lane B476: from now, the game's cursor sound is not started for the next few game updates: an extra tap
        /// of a walk FFXU makes for the player has begun to be fed. The window ends by itself in the game, whether
        /// or not FFXU says anything more, so nothing stays muted. Does nothing without the native module (an
        /// older plug-in).
        /// </summary>
        public void CursorSoundQuiet()
        {
            if (_noCursorSound || _game == IntPtr.Zero) return;
            try { ffxu_cursor_sound_quiet(_game); }
            catch (EntryPointNotFoundException) { _noCursorSound = true; }
        }

        /// <summary>
        /// Lane B476: since the game started, the game's cursor sounds queued, the ones not queued inside a quiet
        /// window, and the quiet windows asked; -1 each without the native module.
        /// </summary>
        public (long Played, long Dropped, long Asks) CursorSoundStats()
        {
            if (_noCursorSound) return (-1, -1, -1);
            try
            {
                ffxu_cursor_sound_stats(_game, out uint played, out uint dropped, out uint asks);
                return (played, dropped, asks);
            }
            catch (EntryPointNotFoundException) { _noCursorSound = true; return (-1, -1, -1); }
        }
    }
}
