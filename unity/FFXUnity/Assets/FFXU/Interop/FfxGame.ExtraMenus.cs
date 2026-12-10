#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B196 (aeon-tutorial): the Triangle menu's sections without their own reader yet: Aeons (slot 7), Customize
    // (slot 9) and the other option slots (native/include/ffx_unity_extra_menus.h, ffxu_extra_menus_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_extra_menus_state(IntPtr g, byte[] buffer, uint cap);

        private bool _noExtraMenusState;

        /// <summary>The record's size (version 2, lane B211; <c>ExtraMenusState.WireBytes</c>).</summary>
        public const int ExtraMenusStateBytes = 2784;

        /// <summary>
        /// Copies the newest update's extra menus record ("FXXM", <see cref="ExtraMenusStateBytes"/>) into <paramref name="buffer"/> (at least
        /// that size). Returns its length while a watched slot is open, 0 when shut, without a game, or with an older
        /// native library that lacks this entry point.
        /// </summary>
        public int ExtraMenusState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noExtraMenusState || buffer == null || buffer.Length < ExtraMenusStateBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_extra_menus_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noExtraMenusState = true;
                return 0;
            }
        }
    }
}
