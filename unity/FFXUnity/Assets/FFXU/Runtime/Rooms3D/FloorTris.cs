// FFXU (lane B585, wedding-train-floor): a room's drawn floor as triangles for cloth to rest on. Owner report hiku19
// (Airship bridge, build 277): "yuna's wedding dress tail/end does interact with the ground, but it's flickering a lot
// and clips into the ground a lot". The train rested on the walk mesh, which in a 3D room lies under the drawn floor
// plating: it showed only where the plating dips, so it came and went as she turned. These are the drawn floor's
// triangles (opaque, facing up) in world space, with an XZ grid so the triangle under a point costs a cell, not the
// room. Pieces that move (a room animation, a part the game hides) are baked again when their transform changes and
// are searched apart from the grid. No allocation per query.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    internal sealed class FloorTris
    {
        internal sealed class Piece
        {
            public Transform? T;
            public Renderer? R;
            /// <summary>The transform the world corners were baked with.</summary>
            public Matrix4x4 At;
            /// <summary>The piece's floor triangles in its own space, three corners each.</summary>
            public Vector3[] Local = System.Array.Empty<Vector3>();
            /// <summary>Its first corner in <see cref="FloorTris.Corners"/>.</summary>
            public int Start;
            /// <summary>Moved since the room was read: searched on its own, outside the grid.</summary>
            public bool Dynamic;
            public bool On = true;
            public Vector3 Min, Max;
        }

        /// <summary>World corners, three a triangle.</summary>
        public readonly Vector3[] Corners;
        /// <summary>The piece of each triangle.</summary>
        public readonly int[] PieceOf;
        public readonly Piece[] Pieces;
        public int Count => Corners.Length;
        public int Triangles => Corners.Length / 3;

        private readonly float _x0, _z0, _inv;
        private readonly int _nx, _nz;
        private readonly int[] _cellStart;
        private readonly int[] _cellTris;
        // Lane B585 (round 3 cost): the pieces searched apart from the grid (moved and shown), so a query walks those,
        // not every piece of the room; rebuilt by Refresh when one moves, hides or shows
        private readonly int[] _moving;
        private int _movingCount;
        // Lane B585 (round 3 cost): each triangle's footprint (Footprint), baked with its corners
        private readonly float[] _box;

        /// <summary>Lane B585 (round 3 cost): the footprint <see cref="Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt"/>
        /// tests first (min x, max x, min z, max z), worked out the same way, into <paramref name="box"/> at
        /// <paramref name="at"/>.</summary>
        internal static void Footprint(Vector3 a, Vector3 b, Vector3 c, float[] box, int at)
        {
            box[at] = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
            box[at + 1] = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            box[at + 2] = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
            box[at + 3] = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
        }

        /// <summary>Lane B585 (round 3 cost): true where the height test's own footprint test would refuse the point:
        /// the same comparisons on the same numbers, so a search gives what it gave without it.</summary>
        internal static bool Outside(float[] box, int at, float x, float z) =>
            x < box[at] - 1e-4f || x > box[at + 1] + 1e-4f || z < box[at + 2] - 1e-4f || z > box[at + 3] + 1e-4f;

        /// <summary>Builds the corners and the grid (any thread: touches no Unity object but the matrices given).</summary>
        internal FloorTris(Piece[] pieces)
        {
            Pieces = pieces;
            _moving = new int[pieces.Length];
            int corners = 0;
            for (int p = 0; p < pieces.Length; p++)
            {
                pieces[p].Start = corners;
                corners += pieces[p].Local.Length;
            }
            Corners = new Vector3[corners];
            PieceOf = new int[corners / 3];
            _box = new float[corners / 3 * 4];
            float minX = float.PositiveInfinity, minZ = float.PositiveInfinity, maxX = float.NegativeInfinity, maxZ = float.NegativeInfinity;
            for (int p = 0; p < pieces.Length; p++)
            {
                Bake(p);
                var pc = pieces[p];
                for (int t = pc.Start / 3; t < (pc.Start + pc.Local.Length) / 3; t++) PieceOf[t] = p;
                if (pc.Local.Length == 0) continue;
                minX = Mathf.Min(minX, pc.Min.x); maxX = Mathf.Max(maxX, pc.Max.x);
                minZ = Mathf.Min(minZ, pc.Min.z); maxZ = Mathf.Max(maxZ, pc.Max.z);
            }
            int tris = corners / 3;
            if (tris == 0 || !float.IsFinite(minX + maxX + minZ + maxZ))
            {
                _nx = _nz = 1;
                _x0 = _z0 = 0f;
                _inv = 0f;
                _cellStart = new int[2];
                _cellTris = System.Array.Empty<int>();
                return;
            }
            // about two triangles a cell on an even floor, at most 256 cells a side
            float w = Mathf.Max(maxX - minX, 1e-3f), d = Mathf.Max(maxZ - minZ, 1e-3f);
            float cell = Mathf.Max(Mathf.Sqrt(w * d / tris) * 1.5f, Mathf.Max(w, d) / 256f);
            _nx = Mathf.Clamp(Mathf.CeilToInt(w / cell), 1, 256);
            _nz = Mathf.Clamp(Mathf.CeilToInt(d / cell), 1, 256);
            _x0 = minX;
            _z0 = minZ;
            _inv = 1f / cell;
            _cellStart = new int[_nx * _nz + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                int[]? fill = pass == 1 ? new int[_nx * _nz] : null;
                for (int t = 0; t < tris; t++)
                {
                    Range(t, out int ax, out int az, out int bx, out int bz);
                    for (int z = az; z <= bz; z++)
                        for (int x = ax; x <= bx; x++)
                        {
                            int c = z * _nx + x;
                            if (fill == null) _cellStart[c + 1]++;
                            else _cellTris[_cellStart[c] + fill[c]++] = t;
                        }
                }
                if (pass == 0)
                {
                    for (int c = 0; c < _nx * _nz; c++) _cellStart[c + 1] += _cellStart[c];
                    _cellTris = new int[_cellStart[_nx * _nz]];
                }
            }
        }

        private void Range(int t, out int ax, out int az, out int bx, out int bz)
        {
            Vector3 a = Corners[t * 3], b = Corners[t * 3 + 1], c = Corners[t * 3 + 2];
            ax = CellX(Mathf.Min(a.x, Mathf.Min(b.x, c.x)));
            bx = CellX(Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
            az = CellZ(Mathf.Min(a.z, Mathf.Min(b.z, c.z)));
            bz = CellZ(Mathf.Max(a.z, Mathf.Max(b.z, c.z)));
        }

        private int CellX(float x) => Mathf.Clamp((int)((x - _x0) * _inv), 0, _nx - 1);
        private int CellZ(float z) => Mathf.Clamp((int)((z - _z0) * _inv), 0, _nz - 1);

        private void Bake(int p)
        {
            var pc = Pieces[p];
            var m = pc.At;
            Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = -min;
            for (int i = 0; i < pc.Local.Length; i++)
            {
                Vector3 w = m.MultiplyPoint3x4(pc.Local[i]);
                Corners[pc.Start + i] = w;
                min = Vector3.Min(min, w);
                max = Vector3.Max(max, w);
            }
            for (int t = pc.Start / 3; t < (pc.Start + pc.Local.Length) / 3; t++)
                Footprint(Corners[t * 3], Corners[t * 3 + 1], Corners[t * 3 + 2], _box, t * 4);
            pc.Min = min;
            pc.Max = max;
        }

        /// <summary>
        /// Main thread, once a frame while shown: a piece hidden or shown, or moved, is noted (a moved one is baked again
        /// and searched apart from the grid from then on). True when anything changed.
        /// </summary>
        internal bool Refresh()
        {
            bool changed = false;
            for (int p = 0; p < Pieces.Length; p++)
            {
                var pc = Pieces[p];
                bool on = pc.R != null && pc.T != null && pc.R.enabled && pc.R.gameObject.activeInHierarchy && !pc.R.forceRenderingOff;
                if (on != pc.On) { pc.On = on; changed = true; }
                if (!on || pc.T == null) continue;
                var m = pc.T.localToWorldMatrix;
                if (m == pc.At) continue;
                pc.At = m;
                // the first move takes the piece out of the grid (cloth's gathered tops change); later moves are read
                // where they are each query (DynamicTopNear)
                if (!pc.Dynamic) { pc.Dynamic = true; changed = true; }
                Bake(p);
            }
            if (changed) NoteMoving();
            return changed;
        }

        private void NoteMoving()
        {
            _movingCount = 0;
            for (int p = 0; p < Pieces.Length; p++)
            {
                var pc = Pieces[p];
                if (pc.On && pc.Dynamic && pc.Local.Length > 0) _moving[_movingCount++] = p;
            }
        }

        /// <summary>The highest triangle under <paramref name="at"/> no higher than <paramref name="top"/>, if higher than
        /// <paramref name="best"/>.</summary>
        internal void Highest(Vector3 at, float top, ref float best, ref Vector3[]? arr, ref int hit)
        {
            if (Corners.Length == 0) return;
            int c = CellZ(at.z) * _nx + CellX(at.x);
            for (int k = _cellStart[c]; k < _cellStart[c + 1]; k++)
            {
                int t = _cellTris[k];
                var pc = Pieces[PieceOf[t]];
                if (!pc.On || pc.Dynamic) continue;
                Test(t, at, top, ref best, ref arr, ref hit);
            }
            for (int m = 0; m < _movingCount; m++)
            {
                var pc = Pieces[_moving[m]];
                if (at.x < pc.Min.x || at.x > pc.Max.x || at.z < pc.Min.z || at.z > pc.Max.z || pc.Min.y > top) continue;
                for (int t = pc.Start / 3; t < (pc.Start + pc.Local.Length) / 3; t++) Test(t, at, top, ref best, ref arr, ref hit);
            }
        }

        private void Test(int t, Vector3 at, float top, ref float best, ref Vector3[]? arr, ref int hit)
        {
            int i = t * 3;
            if (Outside(_box, t * 4, at.x, at.z)) return;
            if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(Corners[i], Corners[i + 1], Corners[i + 2], at.x, at.z, out float y))
                return;
            if (y > top || y <= best) return;
            best = y;
            arr = Corners;
            hit = i;
        }

        /// <summary>The highest corner of the grid's (still) triangles near <paramref name="at"/> (see <see cref="Near"/>),
        /// capped at <paramref name="top"/>; false with none.</summary>
        /// <param name="climb">Lane B616: for <paramref name="sloped"/> alone, how much higher a triangle may lie for each
        /// unit it is away (<see cref="Near"/>).</param>
        /// <param name="sloped">Lane B616: whether any triangle near is not level.</param>
        internal bool TopNear(Vector3 at, float reach, float top, float bottom, float climb, out Vector3 highest, out bool sloped)
        {
            highest = default;
            sloped = false;
            float best = float.NegativeInfinity;
            if (Corners.Length == 0) return false;
            int ax = CellX(at.x - reach), bx = CellX(at.x + reach), az = CellZ(at.z - reach), bz = CellZ(at.z + reach);
            for (int z = az; z <= bz; z++)
                for (int x = ax; x <= bx; x++)
                {
                    int c = z * _nx + x;
                    for (int k = _cellStart[c]; k < _cellStart[c + 1]; k++)
                    {
                        int t = _cellTris[k];
                        var pc = Pieces[PieceOf[t]];
                        if (!pc.On || pc.Dynamic) continue;
                        int i = t * 3;
                        if (!sloped && Near(Corners[i], Corners[i + 1], Corners[i + 2], at, reach, top, bottom, climb))
                            sloped = !Level(Corners[i], Corners[i + 1], Corners[i + 2]);
                        if (!Near(Corners[i], Corners[i + 1], Corners[i + 2], at, reach, top, bottom)) continue;
                        for (int j = i; j < i + 3; j++)
                            if (Corners[j].y > best) { best = Corners[j].y; highest = Corners[j]; }
                    }
                }
            if (best == float.NegativeInfinity) return false;
            if (highest.y > top) highest.y = top;
            return true;
        }

        /// <summary>Lane B616: raises <paramref name="top"/> to a triangle's highest corner, and
        /// <paramref name="close"/> to a height none of it within <paramref name="near"/> of <paramref name="at"/>
        /// horizontally is over.</summary>
        internal static void Tops(Vector3 a, Vector3 b, Vector3 c, Vector3 at, float near, ref float top, ref float close)
        {
            float high = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            if (high > top) top = high;
            if (high <= close) return;
            float dx = Mathf.Clamp(at.x, Mathf.Min(a.x, Mathf.Min(b.x, c.x)), Mathf.Max(a.x, Mathf.Max(b.x, c.x))) - at.x;
            float dz = Mathf.Clamp(at.z, Mathf.Min(a.z, Mathf.Min(b.z, c.z)), Mathf.Max(a.z, Mathf.Max(b.z, c.z))) - at.z;
            if (dx * dx + dz * dz > near * near) return;
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Mathf.Abs(n.y) > 1e-6f)
            {
                // its plane at the point, and as much more as it rises over that distance
                float here = a.y - (n.x * (at.x - a.x) + n.z * (at.z - a.z)) / n.y;
                high = Mathf.Min(high, here + near * Mathf.Sqrt(n.x * n.x + n.z * n.z) / Mathf.Abs(n.y));
            }
            if (high > close) close = high;
        }

        /// <summary>Lane B616: <see cref="Tops"/> over the grid's (still) triangles near <paramref name="at"/>
        /// (<see cref="Near"/>).</summary>
        internal void TopsNear(Vector3 at, float reach, float highest, float bottom, float climb, float near, ref float top,
            ref float close)
        {
            if (Corners.Length == 0) return;
            int ax = CellX(at.x - reach), bx = CellX(at.x + reach), az = CellZ(at.z - reach), bz = CellZ(at.z + reach);
            for (int z = az; z <= bz; z++)
                for (int x = ax; x <= bx; x++)
                {
                    int c = z * _nx + x;
                    for (int k = _cellStart[c]; k < _cellStart[c + 1]; k++)
                    {
                        int t = _cellTris[k], i = t * 3;
                        var pc = Pieces[PieceOf[t]];
                        if (!pc.On || pc.Dynamic) continue;
                        if (Near(Corners[i], Corners[i + 1], Corners[i + 2], at, reach, highest, bottom, climb))
                            Tops(Corners[i], Corners[i + 1], Corners[i + 2], at, near, ref top, ref close);
                    }
                }
        }

        /// <summary>Lane B616: a triangle whose corners are at one height (within a hundredth of its width).</summary>
        internal static bool Level(Vector3 a, Vector3 b, Vector3 c)
        {
            float rise = Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            if (rise < 1e-4f) return true;
            Vector3 n = Vector3.Cross(b - a, c - a);
            return n.x * n.x + n.z * n.z <= 1e-4f * n.y * n.y;
        }

        /// <summary>Lane B616: how far a triangle runs along the way it slopes (horizontal units; 0 for a level one): a deck
        /// plate's bevel is a few tenths, a hillside's triangle many units.</summary>
        internal static float SlopeRun(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            float h = Mathf.Sqrt(n.x * n.x + n.z * n.z);
            if (h <= 0.01f * Mathf.Abs(n.y) || h < 1e-12f) return 0f;
            float gx = n.x / h, gz = n.z / h;
            float pa = a.x * gx + a.z * gz, pb = b.x * gx + b.z * gz, pc = c.x * gx + c.z * gz;
            return Mathf.Max(pa, Mathf.Max(pb, pc)) - Mathf.Min(pa, Mathf.Min(pb, pc));
        }

        /// <summary>The highest point of the moving pieces' bounds near <paramref name="at"/>, capped at
        /// <paramref name="top"/>; false with none (asked every tick: they move).</summary>
        internal bool DynamicTopNear(Vector3 at, float reach, float top, float bottom, out Vector3 highest)
        {
            highest = default;
            float best = float.NegativeInfinity;
            for (int m = 0; m < _movingCount; m++)
            {
                var pc = Pieces[_moving[m]];
                if (pc.Max.x < at.x - reach || pc.Min.x > at.x + reach || pc.Max.z < at.z - reach || pc.Min.z > at.z + reach) continue;
                if (pc.Min.y > top || pc.Max.y < bottom) continue;
                if (pc.Max.y > best) { best = pc.Max.y; highest = new Vector3(at.x, Mathf.Min(top, pc.Max.y), at.z); }
            }
            return best != float.NegativeInfinity;
        }

        /// <summary>Whether any piece has moved since the room was read (then <see cref="DynamicTopNear"/> is asked).</summary>
        internal bool AnyDynamic
        {
            get
            {
                for (int p = 0; p < Pieces.Length; p++) if (Pieces[p].Dynamic && Pieces[p].On) return true;
                return false;
            }
        }

        /// <summary>Whether a triangle's footprint comes within <paramref name="reach"/> of <paramref name="at"/>
        /// horizontally and it lies between <paramref name="bottom"/> and <paramref name="top"/>. Lane B616:
        /// <paramref name="climb"/> raises the top by that much for each unit the triangle reaches away from
        /// <paramref name="at"/>: the floor of a slope up behind her is higher the further it is.</summary>
        internal static bool Near(Vector3 a, Vector3 b, Vector3 c, Vector3 at, float reach, float top, float bottom,
            float climb = 0f)
        {
            if (Mathf.Max(a.x, Mathf.Max(b.x, c.x)) < at.x - reach || Mathf.Min(a.x, Mathf.Min(b.x, c.x)) > at.x + reach)
                return false;
            if (Mathf.Max(a.z, Mathf.Max(b.z, c.z)) < at.z - reach || Mathf.Min(a.z, Mathf.Min(b.z, c.z)) > at.z + reach)
                return false;
            if (climb > 0f)
            {
                float dx = Mathf.Max(at.x - Mathf.Min(a.x, Mathf.Min(b.x, c.x)), Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - at.x);
                float dz = Mathf.Max(at.z - Mathf.Min(a.z, Mathf.Min(b.z, c.z)), Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - at.z);
                top += climb * Mathf.Min(Mathf.Sqrt(dx * dx + dz * dz), reach * 1.5f);
            }
            return !(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > top || Mathf.Max(a.y, Mathf.Max(b.y, c.y)) < bottom);
        }

        /// <summary>Appends a triangle, growing <paramref name="into"/> only when it is full.</summary>
        internal static void Add(ref Vector3[] into, ref int n, Vector3 a, Vector3 b, Vector3 c)
        {
            if (n + 3 > into.Length) System.Array.Resize(ref into, Mathf.Max(48, into.Length * 2));
            into[n++] = a;
            into[n++] = b;
            into[n++] = c;
        }

        /// <summary>For tests: a floor of world triangles (three corners each) that never moves.</summary>
        internal static FloorTris Of(Vector3[] corners)
        {
            var piece = new Piece { Local = corners, At = Matrix4x4.identity };
            return new FloorTris(new[] { piece });
        }
    }
}
