#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B150 (party-picker): the game's character selects (native/include/ffx_unity_party_picker.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_party_picker_state(IntPtr g, byte[] buffer, uint cap);

        private bool _noPartyPickerState;

        /// <summary>
        /// Copies the newest update's character-select record ("FXPP", 96 bytes v2 or 64 bytes v1) into <paramref name="buffer"/>.
        /// Returns the record size while a member select, target window or member page is up; 0 otherwise, without a game, or with
        /// an older native library that lacks the entry point.
        /// </summary>
        public int PartyPickerState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noPartyPickerState || buffer == null || buffer.Length < 64) return 0;
            try
            {
                return Math.Max(0, ffxu_party_picker_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noPartyPickerState = true;
                return 0;
            }
        }
    }
}
