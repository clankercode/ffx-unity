#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B32: the sphere grid's zoom and open list panel (native/include/ffx_unity_sphere_grid.h,
    // ffxu_sphere_grid_panel).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_sphere_grid_panel(IntPtr g, byte[] buffer, uint cap);

        private bool _noSphereGridPanel;

        /// <summary>
        /// Copies the newest update's sphere grid panel record ("FXSG", 4096 bytes) into
        /// <paramref name="buffer"/> (at least 4096 bytes). Returns its length, 0 without one (also with a native
        /// library from before this call existed).
        /// </summary>
        public int SphereGridPanel(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noSphereGridPanel || buffer.Length < 4096) return 0;
            try
            {
                return Math.Max(0, ffxu_sphere_grid_panel(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noSphereGridPanel = true;
                return 0;
            }
        }

        /// <summary>Fixed byte size of the extended sphere grid board record ("FXSB" v1).</summary>
        public const int SphereGridBoardBytes = 24576;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_sphere_grid_board(IntPtr g, byte[] buffer, uint cap);

        private bool _noSphereGridBoard;

        /// <summary>
        /// Copies the newest update's extended sphere grid board record ("FXSB", 24576 bytes) into
        /// <paramref name="buffer"/> (at least 24576 bytes). Returns its length, 0 without one (also with a native
        /// library from before this call existed).
        /// </summary>
        public int SphereGridBoard(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noSphereGridBoard || buffer == null || buffer.Length < SphereGridBoardBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_sphere_grid_board(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noSphereGridBoard = true;
                return 0;
            }
        }
    }
}