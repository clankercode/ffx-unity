#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B419 (mimic-look): active off-world character slots (ClassCharacter +0x20 != 0)
    // and per-frame extra mesh instances queued through graphicAddMeshMatrix
    // (native/include/ffx_unity_mesh_matrices.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mesh_matrices(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noMeshMatrices;

        /// <summary>
        /// The off-world character slots and <c>graphicAddMeshMatrix</c> draws recorded for
        /// <paramref name="update"/> (negative: the newest), copied into <paramref name="buffer"/>
        /// (grown when too small): "MMTX", LE32 update, LE32 off_world_count, LE32 entry_count,
        /// padded LE16 off-world slots, then 68-byte records (LE16 slot, LE16 signed model_id,
        /// 16 LE32 floats). Returns the byte length; 0 when none is recorded or with an older
        /// native library that lacks this entry point.
        /// </summary>
        public int MeshMatricesInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noMeshMatrices) return 0;
            try
            {
                return CopyInto(ffxu_mesh_matrices(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noMeshMatrices = true;
                return 0;
            }
        }
    }
}
