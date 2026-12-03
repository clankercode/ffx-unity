#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B12 (map): the map's own reads of the game (native/include/ffx_unity_map.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_save_place(IntPtr g);

        /// <summary>
        /// The current place's index for <see cref="PlaceName"/>: what the save screens name a save made here.
        /// It can change inside one room. -1 before the game runs.
        /// </summary>
        public int SavePlace => ffxu_save_place(_game);
    }
}
