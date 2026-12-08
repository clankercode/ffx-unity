#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B153 (equipment-page): Triangle-menu Equipment page state (native/include/ffx_unity_equipment.h, ffxu_equipment_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_equipment_state(IntPtr g, out NativeMethods.Buffer state);

        private bool _noEquipmentState;

        /// <summary>
        /// Copies the newest update's Equipment state record ("FXEQ", version 1) into <paramref name="buffer"/>, grown
        /// when needed. Returns its length, or 0 without a game, while Equipment is closed, or on a native library from
        /// before this call existed.
        /// </summary>
        public int EquipmentState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noEquipmentState) return 0;
            try
            {
                return ffxu_equipment_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noEquipmentState = true;
                return 0;
            }
        }
    }
}
