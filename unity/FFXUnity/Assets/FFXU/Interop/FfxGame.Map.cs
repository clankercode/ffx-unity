#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B12 (map): the map's own reads of the game (native/include/ffx_unity_map.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_map_place(IntPtr g, uint room, int triangle, float x, float z);

        public bool PlaceOnMap(int room, int triangle, float x, float z) =>
            IsDevBuild && _game != IntPtr.Zero && ffxu_map_place(_game, (uint)room, triangle, x, z) == 1;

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

        /// <summary>
        /// Lane B371 (map-fog): the field guide's fog-of-war state and cell transform (<c>ffxu_map_fog_info</c> in
        /// <c>ffx_unity_map.h</c>).
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct MapFogInfo
        {
            public uint Generation;
            public uint Active;
            public uint Changed;
            public uint RevealedBits;
            public float OriginX;
            public float OriginZ;
            public float CellSize;
            public uint GridSize;

            public bool IsActive => Active != 0;
            public bool IsChanged => Changed != 0;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_map_fog(IntPtr g, uint lastGeneration, out MapFogInfo info, [Out] byte[]? bitmapOut, uint bitmapCap);

        /// <summary>
        /// Lane B371 (map-fog): reads the current guide's fog state into <paramref name="info"/>. Copies the 512-byte
        /// 64x64 bitmap into <paramref name="bitmap"/> (length &gt;= 512) only when active and changed since
        /// <paramref name="lastGeneration"/>. False before the game runs.
        /// </summary>
        public bool ReadMapFog(uint lastGeneration, out MapFogInfo info, byte[]? bitmap)
        {
            info = default;
            if (_game == IntPtr.Zero) return false;
            uint cap = bitmap != null ? (uint)bitmap.Length : 0u;
            return ffxu_map_fog(_game, lastGeneration, out info, bitmap, cap) != 0;
        }

        /// <summary>
        /// Lane B436: one Jecht Sphere a room's event script places (<c>ffxu_jecht_sphere</c> in
        /// <c>ffx_unity_map.h</c>): where it stands in field space (y down), its bit of the save's sphere flags,
        /// whether the save holds that bit, and whether the game shows the sphere now.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct JechtSphere
        {
            public float X, Y, Z;
            public uint Bit, Taken, Shown;

            public bool IsTaken => Taken != 0;
            public bool IsShown => Shown != 0;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_jecht_spheres(IntPtr g, ushort map, [Out] JechtSphere[] out_, uint cap);

        /// <summary>
        /// Lane B436: copies up to <c>into.Length</c> placed spheres of room <paramref name="map"/> into
        /// <paramref name="into"/>. -2 while the room's script is still being read (ask again), -1 with no game
        /// running or no archive open (also for a room number that is not a <c>u16</c>), else the room's count.
        /// </summary>
        public int ReadJechtSpheres(int map, JechtSphere[] into)
        {
            if (_game == IntPtr.Zero || into == null || into.Length == 0 || map < 0 || map > 0xffff) return -1;
            return ffxu_jecht_spheres(_game, (ushort)map, into, (uint)into.Length);
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_jecht_sphere_progress(IntPtr g, out int taken, out int total, out uint mask, out int tenth);

        /// <summary>
        /// Lane B436, and lane B485 for the last three: 1 with how many Jecht Spheres the save holds
        /// (<paramref name="taken"/>), of the ten there are (<paramref name="total"/>: the nine the rooms place and the
        /// one the story gives at Macalania Woods), which placed spheres they are (<paramref name="mask"/>: bit n for
        /// placed sphere n; the story's has no bit), and whether the story's is held (<paramref name="tenth"/>: 1 once
        /// the story passed the Spring's scene), or 0 with no game behind it.
        /// </summary>
        public int ReadJechtSphereProgress(out int taken, out int total, out int mask, out int tenth)
        {
            taken = total = mask = tenth = 0;
            if (_game == IntPtr.Zero) return 0;
            int ok = ffxu_jecht_sphere_progress(_game, out taken, out total, out uint bits, out tenth);
            mask = unchecked((int)bits);
            return ok;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_forced_lines(IntPtr g, ushort map, [Out] int[] rows, uint cap);

        private bool _noForcedLines;
        /// <summary>Ints in one row <see cref="ReadForcedLines"/> writes, as <c>ffxu_forced_line</c> is: worker, direction,
        /// to_x, to_z.</summary>
        public const int ForcedRowInts = 4;

        /// <summary>
        /// Lane B579 (sin-forced-paths): copies up to <c>rows.Length / 4</c> of room <paramref name="map"/>'s forced
        /// passages into <paramref name="rows"/>: four ints a row (the event line trigger's worker, its
        /// direction, and the x and z of the place the script first carries the player to, in thousandths of a field unit), as <c>ffxu_forced_line</c> in <c>ffx_unity_map.h</c> lays them out. The room's script is read on a thread the
        /// first time its map is asked for. Returns the room's count (only the lines the reader decides are listed; a count
        /// past what the buffer holds is cut to it), -2 while the script is still being read (ask again later), and -1 with no
        /// game running, with a room number that is not a <c>u16</c>, with no room for a whole row, and when the loaded plug-in
        /// has no such export: a plug-in older than this read is "no arrows", never an exception. Never throws.
        /// </summary>
        public int ReadForcedLines(int map, int[] rows)
        {
            if (_game == IntPtr.Zero || _noForcedLines || rows == null || rows.Length < ForcedRowInts || map < 0 || map > 0xffff) return -1;
            try
            {
                int capacity = rows.Length / ForcedRowInts;
                int n = ffxu_forced_lines(_game, (ushort)map, rows, (uint)capacity);
                return n > capacity ? capacity : n;
            }
            catch (EntryPointNotFoundException) { _noForcedLines = true; return -1; }
            catch (DllNotFoundException) { _noForcedLines = true; return -1; }
        }
    }
}
