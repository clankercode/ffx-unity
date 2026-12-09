#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B162 (status-page): Triangle › Status & Overdrive page states
    // (native/include/ffx_unity_status_overdrive.h, ffxu_status_state, ffxu_overdrive_menu_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_status_state(IntPtr g, out NativeMethods.Buffer state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_menu_state(IntPtr g, out NativeMethods.Buffer state);

        private bool _noStatusState;
        private bool _noOverdriveMenuState;

        /// <summary>
        /// Copies the newest update's Status page state record ("FXST", version 1) into <paramref name="buffer"/>,
        /// grown when needed. Returns its length, or 0 without a game, while Status is closed, or on an older native library.
        /// </summary>
        public int StatusState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noStatusState) return 0;
            try
            {
                return ffxu_status_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noStatusState = true;
                return 0;
            }
        }

        /// <summary>
        /// Copies the newest update's Overdrive page state record ("FXOL", version 1) into <paramref name="buffer"/>,
        /// grown when needed. Returns its length, or 0 without a game, while Overdrive is closed, or on an older native library.
        /// </summary>
        public int OverdriveMenuState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noOverdriveMenuState) return 0;
            try
            {
                return ffxu_overdrive_menu_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noOverdriveMenuState = true;
                return 0;
            }
        }
    }
}
