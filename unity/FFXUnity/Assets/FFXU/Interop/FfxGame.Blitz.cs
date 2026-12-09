#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B154 (blitz-ui): a blitzball match's state (native/include/ffx_unity_blitz.h, ffxu_blitz_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_state(IntPtr g, byte[] buffer, uint cap);

        private bool _noBlitzState;

        /// <summary>
        /// Copies the newest update's match record ("FXBZ", 384 bytes) into <paramref name="buffer"/> (at least 384
        /// bytes). Returns 384 while a match runs; 0 otherwise, without a game, or with an older native library.
        /// </summary>
        public int BlitzState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBlitzState || buffer == null || buffer.Length < 384) return 0;
            try
            {
                return Math.Max(0, ffxu_blitz_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzState = true;
                return 0;
            }
        }
    }
}
