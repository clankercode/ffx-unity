#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B152 (abilities-page): Triangle › Abilities page state (native/include/ffx_unity_abilities.h,
    // ffxu_abilities_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_abilities_state(IntPtr g, byte[] buffer, uint cap);

        private bool _noAbilitiesState;

        /// <summary>
        /// Copies the newest update's Abilities page record ("FXAB", 1232 bytes) into <paramref name="buffer"/>
        /// (at least that size). Returns its length while the page is open, 0 when shut, without a game, or with an
        /// older native library that lacks this entry point.
        /// </summary>
        public int AbilitiesState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noAbilitiesState || buffer == null || buffer.Length < 1232) return 0;
            try
            {
                return Math.Max(0, ffxu_abilities_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noAbilitiesState = true;
                return 0;
            }
        }
    }
}
