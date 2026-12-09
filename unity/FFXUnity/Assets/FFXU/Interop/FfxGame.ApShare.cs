// FFXU: optional full-party AP share at battle end (native/include/ffx_unity_ap_share.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_ap_share(IntPtr g, int enabled);

        private bool _noApShare;

        /// <summary>
        /// Enables (<c>true</c>) or disables (<c>false</c>, default) full-party AP share at the end of battle.
        /// </summary>
        public void SetApShare(bool enabled)
        {
            if (_noApShare) return;
            try { ffxu_set_ap_share(_game, enabled ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noApShare = true; }
        }
    }
}
