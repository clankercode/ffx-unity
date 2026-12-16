// FFXU (lane B474, bridge-shadow): which room triangles hang over the walk mesh, so they cast though their part is too
// big to cast as a whole.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The walkable floor of a room, in world space (the walk mesh's open triangles: kinds 1 and 14 keep the player out
    /// and are left out), bucketed for "is there floor under this point" and cut into <see cref="OverheadCasters.Cell"/>
    /// cells for footprints. Built on a worker; read-only afterwards.
    /// </summary>
    internal sealed class OverheadFloor
    {
        private const float Bucket = 40;
        private readonly List<Vector3> _a = new(), _b = new(), _c = new();
        private readonly Dictionary<long, List<int>> _buckets = new();
        private readonly HashSet<long> _cells = new();

        /// <summary>The lowest floor height (world y), for a quick "too low to be over anything" test.</summary>
        public float MinY { get; private set; } = float.PositiveInfinity;

        /// <summary>How many <see cref="OverheadCasters.Cell"/>-unit cells of floor the room has (at least 1).</summary>
        public int CellCount => Math.Max(_cells.Count, 1);

        public int TriangleCount => _a.Count;

        /// <summary>A floor from world-space triangles (three points each).</summary>
        public static OverheadFloor Build(IReadOnlyList<Vector3> points, IReadOnlyList<int> triangles)
        {
            var f = new OverheadFloor();
            for (int t = 0; t + 2 < triangles.Count; t += 3)
                f.Add(points[triangles[t]], points[triangles[t + 1]], points[triangles[t + 2]]);
            return f;
        }

        /// <summary>The room's walk mesh as the actors stand on it (<see cref="RoomMap.MapData.World"/>), open triangles only.</summary>
        public static OverheadFloor FromWalk(RoomMap.WalkMesh walk)
        {
            var f = new OverheadFloor();
            int n = walk.TriangleCount;
            var v = walk.Vertices;
            for (int t = 0; t < n; t++)
            {
                if (walk.Blocked(t)) continue;
                Vector3 P(int k)
                {
                    int i = walk.Triangles[t * 7 + k] * 3;
                    return RoomMap.MapData.World(v[i], v[i + 1], v[i + 2]);
                }
                if ((uint)(walk.Triangles[t * 7] * 3 + 2) >= (uint)v.Length || (uint)(walk.Triangles[t * 7 + 1] * 3 + 2) >= (uint)v.Length
                    || (uint)(walk.Triangles[t * 7 + 2] * 3 + 2) >= (uint)v.Length) continue;
                f.Add(P(0), P(1), P(2));
            }
            return f;
        }

        private void Add(Vector3 a, Vector3 b, Vector3 c)
        {
            if (!Finite(a) || !Finite(b) || !Finite(c)) return;
            int index = _a.Count;
            _a.Add(a); _b.Add(b); _c.Add(c);
            MinY = Mathf.Min(MinY, Mathf.Min(a.y, Mathf.Min(b.y, c.y)));
            float x0 = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), x1 = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            float z0 = Mathf.Min(a.z, Mathf.Min(b.z, c.z)), z1 = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
            for (int gx = Floor(x0 / Bucket); gx <= Floor(x1 / Bucket); gx++)
                for (int gz = Floor(z0 / Bucket); gz <= Floor(z1 / Bucket); gz++)
                {
                    long key = Key(gx, gz);
                    if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = new List<int>(4);
                    list.Add(index);
                }
            // the floor's cells: a cell is floor when its centre lies on the triangle
            const float cell = OverheadCasters.Cell;
            for (int cx = Floor(x0 / cell); cx <= Floor(x1 / cell); cx++)
                for (int cz = Floor(z0 / cell); cz <= Floor(z1 / cell); cz++)
                    if (HeightAt(a, b, c, (cx + .5f) * cell, (cz + .5f) * cell, out _)) _cells.Add(Key(cx, cz));
        }

        /// <summary>Whether some floor lies under (x, z) at or below <paramref name="yTop"/>.</summary>
        public bool Below(float x, float z, float yTop)
        {
            if (!_buckets.TryGetValue(Key(Floor(x / Bucket), Floor(z / Bucket)), out var list)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                int t = list[i];
                if (HeightAt(_a[t], _b[t], _c[t], x, z, out float y) && y <= yTop) return true;
            }
            return false;
        }

        /// <summary>Whether the <see cref="OverheadCasters.Cell"/> cell (cx, cz) is floor.</summary>
        public bool IsFloorCell(int cx, int cz) => _cells.Contains(Key(cx, cz));

        private static bool HeightAt(Vector3 a, Vector3 b, Vector3 c, float x, float z, out float y)
        {
            y = 0;
            float d = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
            if (Mathf.Abs(d) < 1e-9f) return false;
            float u = ((b.x - x) * (c.z - z) - (c.x - x) * (b.z - z)) / d;
            float v = ((c.x - x) * (a.z - z) - (a.x - x) * (c.z - z)) / d;
            float w = 1 - u - v;
            const float eps = -1e-5f;
            if (u < eps || v < eps || w < eps) return false;
            y = a.y * u + b.y * v + c.y * w;
            return true;
        }

        internal static int Floor(float v) => (int)Mathf.Floor(v);
        internal static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        private static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
    }

    /// <summary>
    /// Lane B474: the overhead caster rule. A map part bigger than a prop never casts as a whole (its walls and ground
    /// would shade the room the game already painted); its triangles that hang over the walk mesh do, so a bridge deck,
    /// its rails, an arch, an awning or an overhanging cliff throws its shadow onto the path under it (the owner's
    /// Oldroad bridge, mihn05, cast only its struts: the foliage look's plant cards). A triangle is overhead when walkable
    /// floor lies at least <see cref="Clearance"/> under its lowest corner, under its centre or, unless it is a steep wall
    /// face, under a corner. A part whose overhead triangles cover more than <see cref="PartMax"/> of the floor is a
    /// ceiling or a dome; a room whose parts together (ceilings included) roof more than <see cref="RoomMax"/> of it is
    /// indoors: neither casts, nor do the beams and lamps hung under the roof.
    /// </summary>
    internal static class OverheadCasters
    {
        /// <summary>How far over the floor a triangle's lowest corner must be (game units; a person is about 18).</summary>
        public const float Clearance = 18;

        /// <summary>A triangle whose normal is this close to level (|n.y| under it) is a wall face: only its centre counts,
        /// so an upper wall band beside the floor does not throw a strip across it.</summary>
        public const float Steep = .5f;

        /// <summary>The footprint cell's side (game units).</summary>
        public const float Cell = 8;

        /// <summary>A part covering more than this share of the floor with overhead triangles is a ceiling or a dome.</summary>
        public const float PartMax = .25f;

        /// <summary>A room whose overhead parts (ceilings and domes included) cover more than this share of its floor is
        /// indoors: nothing overhead casts.</summary>
        public const float RoomMax = .5f;

        /// <summary>Whether the world-space triangle (a, b, c) hangs over the floor.</summary>
        public static bool IsOverhead(OverheadFloor floor, Vector3 a, Vector3 b, Vector3 c)
        {
            float top = Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - Clearance;
            if (!(top >= floor.MinY)) return false;
            var n = Vector3.Cross(b - a, c - a);
            float len = n.magnitude;
            if (!(len > 1e-9f)) return false;
            var centre = (a + b + c) / 3;
            if (floor.Below(centre.x, centre.z, top)) return true;
            if (Mathf.Abs(n.y) < Steep * len) return false;
            return floor.Below(a.x, a.z, top) || floor.Below(b.x, b.z, top) || floor.Below(c.x, c.z, top);
        }

        /// <summary>One part's world-space mesh: its points, and each submesh's triangles (null: the submesh can't cast).</summary>
        internal sealed class PartInput
        {
            public Vector3[] Points = Array.Empty<Vector3>();
            public int[]?[] Submeshes = Array.Empty<int[]?>();
            /// <summary>Sky parts never cast (dobj kind 1, or the sky toggle's far backdrops).</summary>
            public bool Sky;
        }

        /// <summary>What a part throws: each submesh's overhead triangles (indices into the part's points), its footprint.</summary>
        internal sealed class PartPlan
        {
            public int[][] Submeshes = Array.Empty<int[]>();
            public int Triangles;
            /// <summary>The share of the room's floor under its overhead triangles.</summary>
            public float Footprint;
            /// <summary>Kept: not sky and its footprint within <see cref="PartMax"/>.</summary>
            public bool Kept;
            internal HashSet<long>? Cells;
        }

        internal sealed class RoomPlan
        {
            public PartPlan?[] Parts = Array.Empty<PartPlan?>();
            /// <summary>The share of the floor under all the non-sky parts' overhead triangles (ceilings included: a room
            /// under one big ceiling is indoors even though the ceiling itself is not kept).</summary>
            public float RoomShare;
            /// <summary>Indoors (<see cref="RoomShare"/> over <see cref="RoomMax"/>): nothing overhead casts.</summary>
            public bool Roofed;
            /// <summary>Overhead triangles of parts that would cast (kept, not roofed).</summary>
            public int CastTriangles;
            public int CastParts;
            /// <summary>Overhead triangles seen in all parts (sky, ceilings and roofed rooms included).</summary>
            public int OverheadTriangles;
        }

        /// <summary>The room's plan: each part's overhead triangles, then the ceiling and indoor guards.</summary>
        public static RoomPlan Plan(OverheadFloor floor, IReadOnlyList<PartInput?> parts)
        {
            var room = new RoomPlan { Parts = new PartPlan?[parts.Count] };
            var union = new HashSet<long>();
            for (int p = 0; p < parts.Count; p++)
            {
                var input = parts[p];
                if (input == null) continue;
                var plan = PlanPart(floor, input);
                if (plan == null) continue;
                room.Parts[p] = plan;
                room.OverheadTriangles += plan.Triangles;
                plan.Kept = !input.Sky && plan.Footprint <= PartMax;
                // review B474: the roof counts every non-sky part, the ceilings PartMax drops too; counting only the
                // kept parts let the beams under one big ceiling (bvyt10, djyt01, dome01) cast indoors
                if (!input.Sky) union.UnionWith(plan.Cells!);
            }
            room.RoomShare = union.Contains(WholeFloor) ? 1 : Mathf.Min(1, union.Count / (float)floor.CellCount);
            room.Roofed = room.RoomShare > RoomMax;
            foreach (var plan in room.Parts)
            {
                if (plan == null) continue;
                plan.Cells = null;
                if (room.Roofed) plan.Kept = false;
                if (!plan.Kept) continue;
                room.CastTriangles += plan.Triangles;
                room.CastParts++;
            }
            return room;
        }

        private static PartPlan? PlanPart(OverheadFloor floor, PartInput input)
        {
            var pts = input.Points;
            var subs = new int[input.Submeshes.Length][];
            var cells = new HashSet<long>();
            var picked = new List<int>();
            int total = 0;
            bool whole = false;
            for (int s = 0; s < input.Submeshes.Length; s++)
            {
                subs[s] = Array.Empty<int>();
                var tris = input.Submeshes[s];
                if (tris == null) continue;
                picked.Clear();
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((uint)i0 >= (uint)pts.Length || (uint)i1 >= (uint)pts.Length || (uint)i2 >= (uint)pts.Length) continue;
                    Vector3 a = pts[i0], b = pts[i1], c = pts[i2];
                    if (!IsOverhead(floor, a, b, c)) continue;
                    picked.Add(i0); picked.Add(i1); picked.Add(i2);
                    int x0 = OverheadFloor.Floor(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / Cell), x1 = OverheadFloor.Floor(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / Cell);
                    int z0 = OverheadFloor.Floor(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) / Cell), z1 = OverheadFloor.Floor(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) / Cell);
                    // a huge triangle (a whole ceiling in one): counts as covering the whole floor, no cell walk
                    if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > MaxCellsPerTriangle) { whole = true; continue; }
                    for (int cx = x0; cx <= x1; cx++)
                        for (int cz = z0; cz <= z1; cz++)
                            if (floor.IsFloorCell(cx, cz)) cells.Add(OverheadFloor.Key(cx, cz));
                }
                if (picked.Count == 0) continue;
                subs[s] = picked.ToArray();
                total += picked.Count / 3;
            }
            if (total == 0) return null;
            float footprint = whole ? 1 : cells.Count / (float)floor.CellCount;
            if (whole) cells.Add(WholeFloor);
            return new PartPlan { Submeshes = subs, Triangles = total, Footprint = footprint, Cells = cells };
        }

        /// <summary>A kept part's overhead triangles as a mesh of their own: only the vertices they use, in the part's
        /// local space, one submesh per source submesh that has any (<see cref="SourceSubmesh"/>: its material).</summary>
        internal sealed class CompactMesh
        {
            public Vector3[] Vertices = Array.Empty<Vector3>();
            public Vector3[]? Normals;
            public Vector2[]? Uv0, Uv1;
            public Color[]? Colours;
            public int[][] Submeshes = Array.Empty<int[]>();
            public int[] SourceSubmesh = Array.Empty<int>();
            public int Triangles;
        }

        /// <summary>
        /// The mesh a kept part casts with: the picked triangles (<paramref name="picked"/>, indices into the source
        /// arrays, per source submesh) with their vertices copied out. An attribute array that does not match the
        /// vertex count is left out (Unity reads it as 0; the caster needs only the position, the normal and the UVs).
        /// </summary>
        public static CompactMesh Compact(int[][] picked, Vector3[] vertices, Vector3[]? normals, Vector2[]? uv0, Vector2[]? uv1, Color[]? colours)
        {
            int n = vertices.Length;
            var map = new Dictionary<int, int>();
            var order = new List<int>();
            var subs = new List<int[]>();
            var source = new List<int>();
            int triangles = 0;
            for (int s = 0; s < picked.Length; s++)
            {
                var tris = picked[s];
                if (tris == null || tris.Length < 3) continue;
                var outTris = new List<int>(tris.Length);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((uint)i0 >= (uint)n || (uint)i1 >= (uint)n || (uint)i2 >= (uint)n) continue;
                    outTris.Add(Index(i0)); outTris.Add(Index(i1)); outTris.Add(Index(i2));
                }
                if (outTris.Count == 0) continue;
                subs.Add(outTris.ToArray());
                source.Add(s);
                triangles += outTris.Count / 3;
            }
            int Index(int i)
            {
                if (!map.TryGetValue(i, out int j)) { j = order.Count; map[i] = j; order.Add(i); }
                return j;
            }
            T[]? Pick<T>(T[]? all)
            {
                if (all == null || all.Length != n) return null;
                var o = new T[order.Count];
                for (int k = 0; k < o.Length; k++) o[k] = all[order[k]];
                return o;
            }
            return new CompactMesh
            {
                Vertices = Pick(vertices) ?? Array.Empty<Vector3>(),
                Normals = Pick(normals),
                Uv0 = Pick(uv0),
                Uv1 = Pick(uv1),
                Colours = Pick(colours),
                Submeshes = subs.ToArray(),
                SourceSubmesh = source.ToArray(),
                Triangles = triangles,
            };
        }

        /// <summary>A triangle spanning more footprint cells than this counts as covering the whole floor.</summary>
        private const int MaxCellsPerTriangle = 4096;

        /// <summary>The cell key a whole-floor part adds, so the room's union reads as roofed.</summary>
        private const long WholeFloor = long.MinValue;
    }
}
