#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B151 (items-page): Triangle › Items page state (native/include/ffx_unity_items.h, ffxu_items_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_items_state(IntPtr g, out NativeMethods.Buffer state);

        private bool _noItemsState;

        /// <summary>
        /// Copies the newest update's Items page state record ("FXIT", version 1) into <paramref name="buffer"/>,
        /// grown when needed. Returns its length, or 0 without a game, while Items is closed, or on a native library
        /// from before this call existed.
        /// </summary>
        public int ItemsState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noItemsState) return 0;
            try
            {
                return ffxu_items_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noItemsState = true;
                return 0;
            }
        }
    }
}
