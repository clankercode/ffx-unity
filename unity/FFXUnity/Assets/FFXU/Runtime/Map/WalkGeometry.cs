#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The walk mesh as drawable geometry in Unity space, built off the main thread from plain arrays: the floor
    /// (a vertex per corner, so each triangle carries its own kind), the rim along its open edges, the gates on
    /// the exits, and the floor field (below).
    /// </summary>
    public sealed class WalkGeometry
    {
        /// <summary>The colour's red channel marks a triangle the player cannot enter.</summary>
        public Vector3[] FloorVertices = Array.Empty<Vector3>();
        public Color32[] FloorColours = Array.Empty<Color32>();
        public int[] FloorIndices = Array.Empty<int>();

        /// <summary>Glowing strips: uv.y is 0 on the edge and 1 at the far side; uv.x runs along it in world units.</summary>
        public readonly Strip Rim = new(), Skirt = new(), Gates = new();

        /// <summary>The open (walkable) triangles' bounds; all of them when none is open.</summary>
        public Bounds Bounds;
        /// <summary>The open floor's outline seen from above (its convex hull, each point at its own height): what the room map frames.</summary>
        public Vector3[] Hull = Array.Empty<Vector3>();
        public int OpenTriangles, BorderEdges;

        /// <summary>
        /// The floor field: for each texel over the room, the distance to the walkable floor (0 on it) and the
        /// height of the nearest floor, in Unity units. Two floats a texel, row-major.
        /// </summary>
        public float[] Field = Array.Empty<float>();
        public int FieldSize;
        /// <summary>The field's rectangle on the ground: x, z of its corner and its width and depth.</summary>
        public Vector4 FieldRect;

        /// <summary>
        /// Quads along an edge. Both pairs of vertices sit on the edge; the normal is the offset to the far side
        /// (uv.y 1), which the shader applies so a strip never gets thinner than a few pixels.
        /// </summary>
        public sealed class Strip
        {
            public readonly List<Vector3> Vertices = new(), Normals = new();
            public readonly List<Vector2> Uvs = new();
            public readonly List<Color32> Colours = new();
            public readonly List<int> Indices = new();
            public int Quads => Indices.Count / 6;
            public void Quad(Vector3 a, Vector3 b, Vector3 offset, float length, Color32 colour)
            {
                int n = Vertices.Count;
                Vertices.Add(a); Vertices.Add(b); Vertices.Add(b); Vertices.Add(a);
                Uvs.Add(new Vector2(0, 0)); Uvs.Add(new Vector2(length, 0)); Uvs.Add(new Vector2(length, 1)); Uvs.Add(new Vector2(0, 1));
                for (int i = 0; i < 4; i++) { Normals.Add(offset); Colours.Add(colour); }
                Indices.Add(n); Indices.Add(n + 1); Indices.Add(n + 2); Indices.Add(n); Indices.Add(n + 2); Indices.Add(n + 3);
            }
        }

        public const float RimWidth = 1.6f, FenceHeight = 5f, SkirtDepth = 14f, GateHeight = 15f, Lift = .35f;
        public const int DefaultFieldSize = 160;
        private static readonly Color32 RimFlat = new(255, 255, 255, 255), RimFence = new(255, 255, 255, 110);
        private static readonly Color32 SkirtColour = new(255, 255, 255, 255), GateColour = new(255, 255, 255, 255);

        /// <summary>How far past the floor the field reaches: what fades out around the room lies within it.</summary>
        public static float Reach(Bounds b) => Mathf.Clamp(Mathf.Max(b.size.x, b.size.z) * .45f, 40, 170);

        /// <summary>
        /// The reach in a room whose geometry ends near its floor (an interior): no further than half way from the
        /// floor's bounds to the geometry's furthest side, and never under 24. The walls stand at the floor's edge;
        /// what lies in the outer half is the view through a door or a window (the Crusaders Lodge's forest
        /// backdrop was drawn as a quad floating beside the room). Outdoors the geometry runs far past the floor,
        /// and the reach is unchanged.
        /// </summary>
        public static float ReachWithin(float reach, Bounds floor, Bounds shell)
        {
            float over = Mathf.Max(Mathf.Max(shell.max.x - floor.max.x, floor.min.x - shell.min.x), Mathf.Max(shell.max.z - floor.max.z, floor.min.z - shell.min.z));
            return Mathf.Min(reach, Mathf.Max(24, over * .5f));
        }

        public static WalkGeometry Build(WalkMesh mesh, IReadOnlyList<MapExit>? exits = null, int fieldSize = DefaultFieldSize)
        {
            var g = new WalkGeometry();
            int vertexCount = mesh.Vertices.Length / 3, n = mesh.TriangleCount;
            var points = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                points[i] = MapData.World(mesh.Vertices[i * 3], mesh.Vertices[i * 3 + 1], mesh.Vertices[i * 3 + 2]);

            g.FloorVertices = new Vector3[n * 3];
            g.FloorColours = new Color32[n * 3];
            g.FloorIndices = new int[n * 3];
            bool any = false, anyOpen = false;
            Bounds all = default, open = default;
            for (int t = 0; t < n; t++)
            {
                bool blocked = mesh.Blocked(t);
                var colour = new Color32((byte)(blocked ? 255 : 0), 0, 0, 255);
                Vector3 a = points[mesh.Triangles[t * 7]], b = points[mesh.Triangles[t * 7 + 1]], c = points[mesh.Triangles[t * 7 + 2]];
                // field space is mirrored into Unity's: wind every triangle to face up
                bool flip = Vector3.Cross(b - a, c - a).y < 0;
                g.FloorVertices[t * 3] = a; g.FloorVertices[t * 3 + 1] = flip ? c : b; g.FloorVertices[t * 3 + 2] = flip ? b : c;
                for (int k = 0; k < 3; k++) { g.FloorColours[t * 3 + k] = colour; g.FloorIndices[t * 3 + k] = t * 3 + k; }
                for (int k = 0; k < 3; k++)
                {
                    var p = points[mesh.Triangles[t * 7 + k]];
                    if (!any) { all = new Bounds(p, Vector3.zero); any = true; } else all.Encapsulate(p);
                    if (blocked) continue;
                    if (!anyOpen) { open = new Bounds(p, Vector3.zero); anyOpen = true; } else open.Encapsulate(p);
                }
                if (blocked) continue;
                g.OpenTriangles++;
                // an open edge: no neighbour, or a neighbour the player cannot enter (edge k joins vertices k and k+1)
                for (int k = 0; k < 3; k++)
                {
                    int other = mesh.Triangles[t * 7 + 3 + k];
                    if (other >= 0 && other < n && !mesh.Blocked(other)) continue;
                    Vector3 e0 = points[mesh.Triangles[t * 7 + k]], e1 = points[mesh.Triangles[t * 7 + (k + 1) % 3]];
                    Vector3 third = points[mesh.Triangles[t * 7 + (k + 2) % 3]];
                    Vector3 along = e1 - e0;
                    float length = along.magnitude;
                    if (length < 1e-3f) continue;
                    along /= length;
                    Vector3 inward = third - e0;
                    inward -= along * Vector3.Dot(inward, along);
                    inward.y = 0;
                    if (inward.sqrMagnitude < 1e-6f) continue;
                    inward.Normalize();
                    g.BorderEdges++;
                    var up = Vector3.up * Lift;
                    g.Rim.Quad(e0 + up, e1 + up, inward * RimWidth, length, RimFlat);
                    g.Rim.Quad(e0 + up, e1 + up, Vector3.up * FenceHeight, length, RimFence);
                    g.Skirt.Quad(e0, e1, Vector3.down * SkirtDepth, length, SkirtColour);
                }
            }
            g.Bounds = anyOpen ? open : all;
            g.Hull = ConvexHull(g.FloorVertices, g.FloorColours, anyOpen);
            if (exits != null)
                foreach (var exit in exits)
                {
                    if (!exit.IsLine) continue;
                    float length = (exit.B - exit.A).magnitude;
                    g.Gates.Quad(exit.A + Vector3.up * Lift, exit.B + Vector3.up * Lift, Vector3.up * GateHeight, length, GateColour);
                }
            g.BakeField(mesh, points, fieldSize);
            return g;
        }

        /// <summary>
        /// What the room map frames: the floor's outline pushed outwards by <paramref name="margin"/> (the walls and
        /// ground around the floor that the map still draws), at the floor's height and <paramref name="rise"/>
        /// above it (the walls' tops). <paramref name="shell"/> is the bounds of the room's own geometry: the
        /// outline is not pushed past it, so a room with tight walls is framed on its walls. It always keeps
        /// <paramref name="least"/> around the floor, also where the floor reaches past the geometry.
        /// </summary>
        public static Vector3[] Outline(Vector3[] hull, Bounds? shell, float margin, float rise, float least = 12)
        {
            if (hull.Length == 0) return hull;
            var middle = Vector3.zero;
            foreach (var p in hull) middle += p;
            middle /= hull.Length;
            var outline = new Vector3[hull.Length * 2];
            for (int i = 0; i < hull.Length; i++)
            {
                var p = hull[i];
                var away = new Vector3(p.x - middle.x, 0, p.z - middle.z);
                away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.zero;
                var far = p + away * Mathf.Max(margin, least);
                float top = p.y + rise;
                if (shell is { } s)
                {
                    var near = p + away * least;
                    // no further out than the room's geometry, and never nearer than the least margin
                    far.x = away.x >= 0 ? Mathf.Max(Mathf.Min(far.x, s.max.x), near.x) : Mathf.Min(Mathf.Max(far.x, s.min.x), near.x);
                    far.z = away.z >= 0 ? Mathf.Max(Mathf.Min(far.z, s.max.z), near.z) : Mathf.Min(Mathf.Max(far.z, s.min.z), near.z);
                    top = Mathf.Max(Mathf.Min(top, s.max.y), p.y);
                }
                outline[i * 2] = far;
                outline[i * 2 + 1] = new Vector3(far.x, top, far.z);
            }
            return outline;
        }

        /// <summary>The convex hull on the ground (Andrew's monotone chain) of the open floor's corners.</summary>
        private static Vector3[] ConvexHull(Vector3[] vertices, Color32[] colours, bool openOnly)
        {
            var points = new List<Vector3>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
                if (!openOnly || colours[i].r == 0) points.Add(vertices[i]);
            points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
            if (points.Count < 3) return points.ToArray();
            static float Turn(Vector3 o, Vector3 a, Vector3 b) => (a.x - o.x) * (b.z - o.z) - (a.z - o.z) * (b.x - o.x);
            var hull = new Vector3[points.Count * 2];
            int k = 0;
            for (int i = 0; i < points.Count; i++)
            {
                while (k >= 2 && Turn(hull[k - 2], hull[k - 1], points[i]) <= 0) k--;
                hull[k++] = points[i];
            }
            for (int i = points.Count - 2, lower = k + 1; i >= 0; i--)
            {
                while (k >= lower && Turn(hull[k - 2], hull[k - 1], points[i]) <= 0) k--;
                hull[k++] = points[i];
            }
            Array.Resize(ref hull, k - 1);
            return hull;
        }

        /// <summary>
        /// Rasterises the open floor into a grid (the highest floor wins where floors overlap), then spreads each
        /// floor texel's place outwards (an 8-neighbour sequential distance transform), so every texel knows how
        /// far the floor is and how high the nearest floor lies.
        /// </summary>
        private void BakeField(WalkMesh mesh, Vector3[] points, int size)
        {
            float reach = Reach(Bounds);
            float margin = reach + Mathf.Max(Bounds.size.x, Bounds.size.z) * .05f + 4;
            float x0 = Bounds.min.x - margin, z0 = Bounds.min.z - margin;
            float w = Bounds.size.x + margin * 2, d = Bounds.size.z + margin * 2;
            FieldSize = size;
            FieldRect = new Vector4(x0, z0, w, d);
            float sx = w / size, sz = d / size;
            var height = new float[size * size];
            var seed = new int[size * size];
            for (int i = 0; i < seed.Length; i++) { seed[i] = -1; height[i] = float.NegativeInfinity; }

            void Mark(int cx, int cz, float y)
            {
                if ((uint)cx >= (uint)size || (uint)cz >= (uint)size) return;
                int i = cz * size + cx;
                if (y > height[i]) height[i] = y;
                seed[i] = i;
            }
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = points[mesh.Triangles[t * 7]], b = points[mesh.Triangles[t * 7 + 1]], c = points[mesh.Triangles[t * 7 + 2]];
                float ax = (a.x - x0) / sx, az = (a.z - z0) / sz, bx = (b.x - x0) / sx, bz = (b.z - z0) / sz, cx = (c.x - x0) / sx, cz = (c.z - z0) / sz;
                int minX = Mathf.FloorToInt(Mathf.Min(ax, Mathf.Min(bx, cx))), maxX = Mathf.FloorToInt(Mathf.Max(ax, Mathf.Max(bx, cx)));
                int minZ = Mathf.FloorToInt(Mathf.Min(az, Mathf.Min(bz, cz))), maxZ = Mathf.FloorToInt(Mathf.Max(az, Mathf.Max(bz, cz)));
                float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
                if (Mathf.Abs(area) > 1e-6f)
                    for (int z = Mathf.Max(minZ, 0); z <= Mathf.Min(maxZ, size - 1); z++)
                        for (int x = Mathf.Max(minX, 0); x <= Mathf.Min(maxX, size - 1); x++)
                        {
                            float px = x + .5f, pz = z + .5f;
                            float u = ((bx - px) * (cz - pz) - (bz - pz) * (cx - px)) / area;
                            float v = ((cx - px) * (az - pz) - (cz - pz) * (ax - px)) / area;
                            float q = 1 - u - v;
                            if (u < 0 || v < 0 || q < 0) continue;
                            Mark(x, z, a.y * u + b.y * v + c.y * q);
                        }
                // triangles thinner than a texel: their corners and edges still count
                Edge(a, b); Edge(b, c); Edge(c, a);
                void Edge(Vector3 p, Vector3 r)
                {
                    float px = (p.x - x0) / sx, pz = (p.z - z0) / sz, rx = (r.x - x0) / sx, rz = (r.z - z0) / sz;
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(rx - px), Mathf.Abs(rz - pz)) * 2));
                    for (int i = 0; i <= steps; i++)
                    {
                        float k = (float)i / steps;
                        Mark(Mathf.FloorToInt(Mathf.Lerp(px, rx, k)), Mathf.FloorToInt(Mathf.Lerp(pz, rz, k)), Mathf.Lerp(p.y, r.y, k));
                    }
                }
            }

            float Distance(int i, int s)
            {
                if (s < 0) return float.PositiveInfinity;
                float dx = (i % size - s % size) * sx, dz = (i / size - s / size) * sz;
                return dx * dx + dz * dz;
            }
            void Take(int i, int x, int z)
            {
                if ((uint)x >= (uint)size || (uint)z >= (uint)size) return;
                int s = seed[z * size + x];
                if (s >= 0 && Distance(i, s) < Distance(i, seed[i])) seed[i] = s;
            }
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++) { int i = z * size + x; Take(i, x - 1, z); Take(i, x, z - 1); Take(i, x - 1, z - 1); Take(i, x + 1, z - 1); }
                for (int x = size - 1; x >= 0; x--) Take(z * size + x, x + 1, z);
            }
            for (int z = size - 1; z >= 0; z--)
            {
                for (int x = size - 1; x >= 0; x--) { int i = z * size + x; Take(i, x + 1, z); Take(i, x, z + 1); Take(i, x + 1, z + 1); Take(i, x - 1, z + 1); }
                for (int x = 0; x < size; x++) Take(z * size + x, x - 1, z);
            }
            Field = new float[size * size * 2];
            for (int i = 0; i < seed.Length; i++)
            {
                int s = seed[i];
                Field[i * 2] = s < 0 ? 1e4f : Mathf.Sqrt(Distance(i, s));
                Field[i * 2 + 1] = s < 0 ? Bounds.center.y : height[s];
            }
        }

        /// <summary>The field at a point on the ground: the distance to the floor and the nearest floor's height.</summary>
        public Vector2 SampleField(float x, float z)
        {
            if (FieldSize == 0) return new Vector2(1e4f, 0);
            int cx = Mathf.Clamp(Mathf.FloorToInt((x - FieldRect.x) / FieldRect.z * FieldSize), 0, FieldSize - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((z - FieldRect.y) / FieldRect.w * FieldSize), 0, FieldSize - 1);
            int i = (cz * FieldSize + cx) * 2;
            return new Vector2(Field[i], Field[i + 1]);
        }
    }
}
