#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B117 (formation): Triangle-menu Formation page state (native/include/ffx_unity_formation.h, ffxu_formation_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_formation_state(IntPtr g, byte[] buffer, uint cap);

        private bool _noFormationState;

        /// <summary>
        /// Copies the newest update's Formation state record ("FXFM", 192 bytes) into <paramref name="buffer"/>
        /// (at least 192 bytes). Returns 192 while Formation is open, 0 when closed, without a game, or with an
        /// older native library that lacks this entry point.
        /// </summary>
        public int FormationState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noFormationState || buffer == null || buffer.Length < 192) return 0;
            try
            {
                return Math.Max(0, ffxu_formation_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noFormationState = true;
                return 0;
            }
        }
    }
}
