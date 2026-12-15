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

        // Lane B449 (auto-sale-marks): g_Equipment (200 x 22 bytes) as the newest update left it, for the auto-sale
        // watch (native/include/ffx_unity_equipment.h, ffxu_equipment_watch / _stamp / _table).
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_equipment_watch(IntPtr g, int on);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_equipment_stamp(IntPtr g, out uint generation, out uint update);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_equipment_table(IntPtr g, [Out] byte[] table, uint cap, out uint generation, out uint update);

        private bool _noEquipmentTable;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_equipment_record(IntPtr g, uint slot, [Out] byte[] record);

        private bool _noEquipmentRecord;

        /// <summary>Bytes of the whole g_Equipment table the watch reads.</summary>
        public const int EquipmentTableBytes = 200 * 22;

        /// <summary>
        /// The 22-byte <c>g_Equipment</c> record of <paramref name="slot"/> (0..199) read now into the first 22
        /// bytes of <paramref name="record"/>. Returns true while the slot holds gear; false without a game, for a
        /// free slot, or on a native library from before this call existed. The game may be mid-update: ask again
        /// rather than trust one read.
        /// </summary>
        public bool EquipmentRecord(int slot, byte[] record)
        {
            if (_game == IntPtr.Zero || _noEquipmentRecord || record == null || record.Length < 22
                || slot < 0 || slot >= 200) return false;
            try
            {
                return ffxu_equipment_record(_game, (uint)slot, record) > 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noEquipmentRecord = true;
                return false;
            }
        }

        /// <summary>
        /// Switches the native equipment table watch on or off. Off, the game's update does nothing for it. Does
        /// nothing without a game or on a native library from before this call existed.
        /// </summary>
        public void SetEquipmentWatch(bool on)
        {
            if (_game == IntPtr.Zero || _noEquipmentTable) return;
            try
            {
                ffxu_equipment_watch(_game, on ? 1 : 0);
            }
            catch (EntryPointNotFoundException)
            {
                _noEquipmentTable = true;
            }
        }

        /// <summary>
        /// The stamp of the table the native watch keeps: its generation in the high 32 bits and the update that
        /// wrote it in the low. 0 while nothing is kept (the watch off, no update since it came on, no game, or a
        /// native library from before this call existed).
        /// </summary>
        public ulong EquipmentTableStamp()
        {
            if (_game == IntPtr.Zero || _noEquipmentTable) return 0;
            try
            {
                ffxu_equipment_stamp(_game, out uint generation, out uint update);
                return ((ulong)generation << 32) | update;
            }
            catch (EntryPointNotFoundException)
            {
                _noEquipmentTable = true;
                return 0;
            }
        }

        /// <summary>
        /// Copies the kept table (4,400 bytes) into <paramref name="table"/> and returns its stamp as
        /// <see cref="EquipmentTableStamp"/> does; 0 and nothing copied while none is kept or the buffer is short.
        /// </summary>
        public ulong EquipmentTable(byte[] table)
        {
            if (_game == IntPtr.Zero || _noEquipmentTable || table == null || table.Length < EquipmentTableBytes) return 0;
            try
            {
                int bytes = ffxu_equipment_table(_game, table, (uint)table.Length, out uint generation, out uint update);
                return bytes <= 0 ? 0 : ((ulong)generation << 32) | update;
            }
            catch (EntryPointNotFoundException)
            {
                _noEquipmentTable = true;
                return 0;
            }
        }
    }
}
