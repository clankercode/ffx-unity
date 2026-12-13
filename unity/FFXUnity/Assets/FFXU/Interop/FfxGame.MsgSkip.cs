// FFXU (lane B98, msg-skip): fast dismiss of unvoiced field dialogue lines (native/include/ffx_unity_msg_skip.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_message_skip(IntPtr g, int fast);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_cutscene_skip_active(IntPtr g, int active);

        private bool _noMessageSkip;
        private bool _noCutsceneSkipActive;

        /// <summary>
        /// Sets fast message skip on (<c>true</c>, default: 1/10 of the game's lock in game ticks with a 0.15 s
        /// real-time floor) or off (<c>false</c>, Classic: the game's own lock).
        /// </summary>
        public void SetMessageSkip(bool fast)
        {
            if (_noMessageSkip) return;
            try { ffxu_set_message_skip(_game, fast ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noMessageSkip = true; }
        }

        /// <summary>
        /// Review B294: tells the native voice hold whether FFXU's cutscene skip runs; while it does, a voiced line's
        /// end is never held above ×1, so the skip stays as fast as before.
        /// </summary>
        public void SetCutsceneSkipActive(bool active)
        {
            if (_noCutsceneSkipActive) return;
            try { ffxu_set_cutscene_skip_active(_game, active ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noCutsceneSkipActive = true; }
        }
    }
}
