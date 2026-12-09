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

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern float ffxu_camera_near(IntPtr g);

        /// <summary>
        /// Lane B163: the near plane the game's camera projects with (1 in the field rooms seen), or -1 before the
        /// game runs or with an unusable value. What sits nearer the camera than this the game clips away.
        /// </summary>
        public float CameraNear => _game == IntPtr.Zero ? -1 : ffxu_camera_near(_game);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_walk_kind_map(IntPtr g, [Out] uint[] out_, uint cap);

        /// <summary>
        /// Lane B167: copies the kinds the walk-mesh switch kinds 0x30..0x3f stand for now (the game's
        /// <c>g_ChrIdMapTable</c>, 16 entries) into <paramref name="into"/> (16 or more). False before the game runs.
        /// </summary>
        public bool ReadWalkKindMap(uint[] into)
        {
            if (_game == IntPtr.Zero || into == null || into.Length < 16) return false;
            return ffxu_walk_kind_map(_game, into, (uint)into.Length) == 16;
        }

        /// <summary>
        /// Lane B183: one active field minimap destination marker (<c>AtelGetGuideMapActorInfo</c>, flag <c>0x2000</c>),
        /// in field space (y down). Layout matches <c>ffxu_map_destination</c> in <c>ffx_unity_map.h</c>.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct MapDestination
        {
            public float X, Y, Z;
            public float StartX, StartZ;
            public float EndX, EndZ;
            public uint Worker;
            public uint Flags;
            public bool IsLine => (Flags & 1u) != 0;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_map_destinations(IntPtr g, [Out] MapDestination[] out_, uint cap);

        /// <summary>
        /// Lane B183: copies the active field minimap destination markers into <paramref name="into"/> and returns
        /// how many were written (0 before the game runs, outside a field event, or when none are shown).
        /// </summary>
        public int ReadMapDestinations(MapDestination[] into)
        {
            if (_game == IntPtr.Zero || into == null || into.Length == 0) return 0;
            int n = ffxu_map_destinations(_game, into, (uint)into.Length);
            return n > 0 ? Math.Min(n, into.Length) : 0;
        }
    }
}
