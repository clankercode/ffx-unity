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

        private bool _noMessageSkip;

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
    }
}
