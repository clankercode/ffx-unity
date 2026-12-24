// FFXU (lane mp-fiends-host): where a thing a mod moves over the field can stand: one room's walk mesh, asked in the
// game's own coordinates (field units, y down), as ffxu.state.leader and ffxu.field.figure have them. Not to be mixed up
// with Rooms3D.WalkMeshFloor, which publishes the same mesh in Unity's space for cloth and feet.
//   TrySample   the floor over or under a point, of several storeys the nearest;
//   TryNearest  the nearest place to stand;
//   TryStep     one step along the ground: from triangle to triangle over the links the game's file has, never over a gap,
//               into a part that keeps the player out, off a ledge, or up or down a cliff.
// Pure arithmetic over arrays made once per room: no allocation and no clock, the same question has the same answer.
// Asked from one thread at a time.
#nullable enable
using System;
using FFXU.Runtime.RoomMap;

namespace FFXU.Runtime.Field
{
    internal sealed class WalkMeshFloor
    {
        /// <summary>A floor further over or under a point than this (field units) is not that point's.</summary>
        public const float Reach = 60f;
        /// <summary>The furthest <see cref="TryNearest"/> looks, and the longest step.</summary>
        public const float MaxRadius = 200f, MaxStep = 200f;
        public const float MaxPosition = 1e5f;
        /// <summary>Ground steeper than this (rise over way, about 72 degrees) that rises more than <see cref="MaxRise"/> in one
        /// go is a cliff. Some rooms' files link the ground over and under one.</summary>
        public const float Steepest = 3f, MaxRise = 10f;

        /// <summary>How far beside a triangle a point still counts as on it; a step ends nearer, so it can be gone on from.</summary>
        private const double Slack = 0.02, StepSlack = 0.01;
        /// <summary>A triangle narrower than this seen from above is an upright face (or a seam): a line with heights.</summary>
        private const double Thin = 0.02;
        /// <summary>Two linked triangles meet where their heights are this near.</summary>
        private const double Meeting = 0.5;
        /// <summary>Triangles over one spot this near in height are one floor.</summary>
        private const double OneFloor = 0.05;

        private readonly WalkMesh _mesh;
        private readonly int _n;
        /// <summary>Nine a triangle: its corners' x, y, z.</summary>
        private readonly float[] _p;
        /// <summary>Nine a triangle: for each edge a, b, c with a * x + b * z + c the way inside it.</summary>
        private readonly double[] _edge;
        /// <summary>The height's change along x and z.</summary>
        private readonly double[] _gx, _gz;
        /// <summary>Three a triangle: the one across the edge 0-1, 1-2, 2-0; -1 none.</summary>
        private readonly int[] _link;
        private readonly bool[] _usable, _thin, _cliff, _blocked;
        private readonly int[] _switch;

        // the triangles by square of ground (upright faces are left out: nothing stands on them)
        private readonly double _x0, _z0, _x1, _z1, _cell = 1;
        private readonly int _nx, _nz;
        private readonly int[] _start = Array.Empty<int>(), _in = Array.Empty<int>();

        // one question's scratch
        private readonly int[] _mark, _queue;
        private readonly double[] _lo, _hi;
        private int _stamp;

        public WalkMeshFloor(WalkMesh mesh)
        {
            _mesh = mesh;
            _n = mesh.TriangleCount;
            _p = new float[_n * 9];
            _edge = new double[_n * 9];
            _gx = new double[_n];
            _gz = new double[_n];
            _link = new int[_n * 3];
            _usable = new bool[_n];
            _thin = new bool[_n];
            _cliff = new bool[_n];
            _blocked = new bool[_n];
            _mark = new int[_n];
            _queue = new int[_n];
            _lo = new double[_n];
            _hi = new double[_n];
            int switches = 0;
            for (int t = 0; t < _n; t++)
            {
                _usable[t] = Read(t);
                _blocked[t] = !_usable[t] || mesh.Blocked(t);
                if (_usable[t]) Shape(t);
                if (_usable[t] && WalkMesh.IsSwitchKind(mesh.Kind(t))) switches++;
            }
            _switch = new int[switches];
            for (int t = 0, i = 0; i < switches; t++) if (_usable[t] && WalkMesh.IsSwitchKind(mesh.Kind(t))) _switch[i++] = t;
            for (int t = 0; t < _n; t++)
                for (int e = 0; e < 3; e++)
                {
                    int to = mesh.Triangles[t * 7 + 3 + e];
                    _link[t * 3 + e] = (uint)to < (uint)_n && to != t && _usable[to] ? to : -1;
                }
            for (int t = 0; t < _n; t++) _cliff[t] = _usable[t] && Steep(t) && Rise(t) > MaxRise;

            _x0 = _z0 = double.PositiveInfinity;
            _x1 = _z1 = double.NegativeInfinity;
            int count = 0;
            for (int t = 0; t < _n; t++)
            {
                if (!Stands(t)) continue;
                count++;
                Box(t, out double ax, out double az, out double bx, out double bz);
                _x0 = Math.Min(_x0, ax); _z0 = Math.Min(_z0, az); _x1 = Math.Max(_x1, bx); _z1 = Math.Max(_z1, bz);
            }
            if (count == 0) return;
            _x0 -= Slack; _z0 -= Slack; _x1 += Slack; _z1 += Slack;
            double w = _x1 - _x0, d = _z1 - _z0;
            // about two triangles a square, at most 128 squares a side
            _cell = Math.Max(Math.Sqrt(w * d / count) * 1.5, Math.Max(w, d) / 128);
            _nx = Math.Max(1, (int)Math.Ceiling(w / _cell));
            _nz = Math.Max(1, (int)Math.Ceiling(d / _cell));
            _start = new int[_nx * _nz + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int t = 0; t < _n; t++)
                {
                    if (!Stands(t)) continue;
                    Box(t, out double ax, out double az, out double bx, out double bz);
                    int cx0 = CellX(ax - Slack), cx1 = CellX(bx + Slack), cz0 = CellZ(az - Slack), cz1 = CellZ(bz + Slack);
                    for (int cz = cz0; cz <= cz1; cz++)
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int c = cz * _nx + cx;
                            // counted first, then filled from each square's end down
                            if (pass == 0) _start[c]++; else _in[--_start[c]] = t;
                        }
                }
                if (pass != 0) break;
                int sum = 0;
                for (int c = 0; c <= _nx * _nz; c++) _start[c] = sum += _start[c];
                _in = new int[sum];
            }
        }

        // ---- the mesh ----------------------------------------------------------------------------------------------

        /// <summary>Whether the room's scripts can close or open parts of it (<see cref="SetKinds"/>).</summary>
        public bool HasSwitches => _switch.Length > 0;

        internal int Triangles => _n;
        /// <summary>Whether a triangle can be stepped onto now.</summary>
        internal bool Open(int triangle) => Stands(triangle) && !_blocked[triangle] && !_cliff[triangle];

        /// <summary>
        /// Takes what the switch kinds stand for now (the game's kind map: <see cref="WalkMesh.KindBlocksPlayer"/>). True when
        /// that closed or opened something.
        /// </summary>
        public bool SetKinds(uint[] kinds)
        {
            bool changed = false;
            for (int i = 0; i < _switch.Length; i++)
            {
                int t = _switch[i];
                bool blocked = WalkMesh.KindBlocksPlayer((uint)_mesh.Kind(t), kinds);
                changed |= blocked != _blocked[t];
                _blocked[t] = blocked;
            }
            return changed;
        }

        private bool Stands(int t) => _usable[t] && !_thin[t];

        /// <summary>The corners of a row; false for a row that names none, or places that are none.</summary>
        private bool Read(int t)
        {
            var v = _mesh.Vertices;
            for (int k = 0; k < 3; k++)
            {
                long at = _mesh.Triangles[t * 7 + k] * 3L;
                if (at < 0 || at + 2 >= v.Length) return false;
                for (int c = 0; c < 3; c++)
                {
                    float value = v[at + c];
                    if (!(Math.Abs(value) <= MaxPosition)) return false;
                    _p[t * 9 + k * 3 + c] = value;
                }
            }
            return true;
        }

        private void Shape(int t)
        {
            int o = t * 9, longest = 0;
            double most = -1;
            for (int e = 0; e < 3; e++)
            {
                double l = Length(o, e);
                if (l > most) { most = l; longest = e; }
            }
            double ux = _p[o + 3] - (double)_p[o], uy = _p[o + 4] - (double)_p[o + 1], uz = _p[o + 5] - (double)_p[o + 2];
            double vx = _p[o + 6] - (double)_p[o], vy = _p[o + 7] - (double)_p[o + 1], vz = _p[o + 8] - (double)_p[o + 2];
            double area = ux * vz - uz * vx;
            if (most < Thin || Math.Abs(area) / most < Thin)
            {
                // the line along its longest side, from both sides; no third edge
                _thin[t] = true;
                if (most > 1e-6) Edge(o, longest, 1, 0);
                for (int c = 0; c < 3; c++) _edge[o + 3 + c] = -_edge[o + c];
                return;
            }
            for (int e = 0; e < 3; e++) Edge(o, e, area > 0 ? 1 : -1, e);
            _gx[t] = (uy * vz - vy * uz) / area;
            _gz[t] = (ux * vy - vx * uy) / area;
        }

        private double Length(int o, int e)
        {
            int a = o + e * 3, b = o + (e + 1) % 3 * 3;
            double x = _p[b] - (double)_p[a], z = _p[b + 2] - (double)_p[a + 2];
            return Math.Sqrt(x * x + z * z);
        }

        private void Edge(int o, int e, int side, int into)
        {
            int a = o + e * 3, b = o + (e + 1) % 3 * 3;
            double l = side * Length(o, e);
            double nx = -(_p[b + 2] - (double)_p[a + 2]) / l, nz = (_p[b] - (double)_p[a]) / l;
            _edge[o + into * 3] = nx;
            _edge[o + into * 3 + 1] = nz;
            _edge[o + into * 3 + 2] = -(nx * _p[a] + nz * _p[a + 2]);
        }

        private void Box(int t, out double ax, out double az, out double bx, out double bz)
        {
            int o = t * 9;
            ax = Math.Min(_p[o], Math.Min(_p[o + 3], _p[o + 6]));
            bx = Math.Max(_p[o], Math.Max(_p[o + 3], _p[o + 6]));
            az = Math.Min(_p[o + 2], Math.Min(_p[o + 5], _p[o + 8]));
            bz = Math.Max(_p[o + 2], Math.Max(_p[o + 5], _p[o + 8]));
        }

        private int CellX(double x) => Math.Max(0, Math.Min(_nx - 1, (int)((x - _x0) / _cell)));
        private int CellZ(double z) => Math.Max(0, Math.Min(_nz - 1, (int)((z - _z0) / _cell)));

        private double Height(int t, double x, double z)
        {
            int o = t * 9;
            return _p[o + 1] + _gx[t] * (x - _p[o]) + _gz[t] * (z - _p[o + 2]);
        }

        // ---- cliffs ------------------------------------------------------------------------------------------------

        private bool Steep(int t) => _thin[t] || _gx[t] * _gx[t] + _gz[t] * _gz[t] > (double)Steepest * Steepest;

        /// <summary>
        /// How high the steep ground through the middle of a triangle is, straight up and down over the steep triangles that
        /// follow. Not the height of all steep ground joined to it: a kerb along a rising road is as high as a kerb.
        /// </summary>
        private double Rise(int t)
        {
            int o = t * 9;
            double x = 0, y = 0, z = 0;
            for (int k = 0; k < 3; k++) { x += _p[o + k * 3] / 3.0; y += _p[o + k * 3 + 1] / 3.0; z += _p[o + k * 3 + 2] / 3.0; }
            return Climb(t, x, y, z, 1) - Climb(t, x, y, z, -1);
        }

        /// <summary>The height reached from a point of a steep triangle going down (1: y grows) or up (-1).</summary>
        private double Climb(int t, double x, double y, double z, int way)
        {
            for (int steps = 0; steps < 64; steps++)
            {
                Level(t, out double sx, out double sz);
                double s = sx * x + sz * z, best = y, bx = x, bz = z;
                int over = -1, o = t * 9;
                for (int e = 0; e < 3; e++)
                {
                    int a = o + e * 3, b = o + (e + 1) % 3 * 3;
                    double sa = sx * _p[a] + sz * _p[a + 2] - s, sb = sx * _p[b] + sz * _p[b + 2] - s;
                    if ((sa > 1e-6 && sb > 1e-6) || (sa < -1e-6 && sb < -1e-6)) continue;
                    // where the edge crosses the line up the slope; an edge along that line ends it at its further corner
                    double u = Math.Abs(sa - sb) > 1e-6 ? Math.Max(0, Math.Min(1, sa / (sa - sb))) : way * (_p[b + 1] - _p[a + 1]) > 0 ? 1 : 0;
                    double at = _p[a + 1] + (_p[b + 1] - (double)_p[a + 1]) * u;
                    if (!(way * (at - best) > 1e-4)) continue;
                    best = at;
                    bx = _p[a] + (_p[b] - (double)_p[a]) * u;
                    bz = _p[a + 2] + (_p[b + 2] - (double)_p[a + 2]) * u;
                    over = _link[t * 3 + e];
                }
                y = best; x = bx; z = bz;
                if (over < 0 || !Steep(over)) break;
                t = over;
            }
            return y;
        }

        /// <summary>The direction along a triangle in which it stays level.</summary>
        private void Level(int t, out double sx, out double sz)
        {
            sx = -_gz[t];
            sz = _gx[t];
            if (_thin[t]) { sx = _edge[t * 9 + 1]; sz = -_edge[t * 9]; }
            double l = Math.Sqrt(sx * sx + sz * sz);
            if (l > 0) { sx /= l; sz /= l; }
        }

        // ---- the questions -----------------------------------------------------------------------------------------

        private static bool Place(double x, double y, double z) =>
            Math.Abs(x) <= MaxPosition && Math.Abs(y) <= MaxPosition && Math.Abs(z) <= MaxPosition;

        /// <summary>Whether a spot lies over a triangle, or less than <see cref="Slack"/> beside it.</summary>
        private bool Covers(int t, double x, double z)
        {
            int o = t * 9;
            for (int e = o; e < o + 9; e += 3) if (!(_edge[e] * x + _edge[e + 1] * z + _edge[e + 2] >= -Slack)) return false;
            Box(t, out double ax, out double az, out double bx, out double bz); // past a sharp corner the edges alone say yes too far
            return x >= ax - Slack && x <= bx + Slack && z >= az - Slack && z <= bz + Slack;
        }

        /// <summary>The square a spot is in; false off the mesh.</summary>
        private bool Square(double x, double z, out int from, out int to)
        {
            from = to = 0;
            if (_in.Length == 0 || !(x >= _x0 && x <= _x1 && z >= _z0 && z <= _z1)) return false;
            int c = CellZ(z) * _nx + CellX(x);
            from = _start[c];
            to = _start[c + 1];
            return true;
        }

        /// <summary>
        /// The walkable triangle over or under a point whose height there is nearest the point's own, at most
        /// <see cref="Reach"/> away; halfway between two storeys the lower one. False off the walk mesh.
        /// </summary>
        public bool TrySample(float x, float y, float z, out float floorY, out int triangle)
        {
            triangle = Place(x, y, z) ? Under(x, y, z, out double at) : Missing(out at);
            floorY = (float)at;
            return triangle >= 0;
        }

        private static int Missing(out double at) { at = 0; return -1; }

        private int Under(double x, double y, double z, out double at)
        {
            int found = Missing(out at);
            if (!Square(x, z, out int from, out int to)) return found;
            double best = Reach;
            for (int i = from; i < to; i++)
            {
                int t = _in[i];
                if (_blocked[t] || !Covers(t, x, z)) continue;
                double h = Height(t, x, z), away = Math.Abs(h - y);
                if (!(away <= best) || (away == best && found >= 0 && h <= at)) continue;
                best = away;
                at = h;
                found = t;
            }
            return found;
        }

        /// <summary>
        /// The nearest place to stand, at most <paramref name="maxRadius"/> (0 to <see cref="MaxRadius"/>) away over the ground
        /// and <see cref="Reach"/> up or down: the spot itself where it has a floor near its height, else the nearest edge,
        /// heights counted as much as ways (off a bridge the bridge, not the road under it). Never on a cliff.
        /// </summary>
        public bool TryNearest(float x, float y, float z, float maxRadius, out float nx, out float ny, out float nz)
        {
            nx = ny = nz = 0f;
            if (!Place(x, y, z) || !(maxRadius >= 0f && maxRadius <= MaxRadius) || _in.Length == 0) return false;
            int stamp = Stamp(), cx = CellX(x), cz = CellZ(z);
            int x0 = CellX((double)x - maxRadius), x1 = CellX((double)x + maxRadius), z0 = CellZ((double)z - maxRadius), z1 = CellZ((double)z + maxRadius);
            int rings = Math.Max(Math.Max(cx - x0, x1 - cx), Math.Max(cz - z0, z1 - cz));
            double best = double.PositiveInfinity, bx = 0, by = 0, bz = 0;
            for (int r = 0; r <= rings; r++)
            {
                double least = Math.Max(0, r - 1) * _cell; // nothing in this ring of squares is nearer
                if (least * least > best) break;
                for (int qz = Math.Max(z0, cz - r); qz <= Math.Min(z1, cz + r); qz++)
                {
                    // whole rows at the ring's top and bottom, its two ends between them
                    int step = r == 0 || qz == cz - r || qz == cz + r ? 1 : 2 * r;
                    for (int qx = cx - r; qx <= cx + r; qx += step)
                    {
                        if (qx < x0 || qx > x1) continue;
                        int c = qz * _nx + qx;
                        for (int i = _start[c]; i < _start[c + 1]; i++)
                        {
                            int t = _in[i];
                            if (_mark[t] == stamp) continue;
                            _mark[t] = stamp;
                            if (_blocked[t] || _cliff[t]) continue;
                            Closest(t, x, z, out double px, out double pz, out double way);
                            if (way > (double)maxRadius * maxRadius) continue;
                            double h = Height(t, px, pz), up = Math.Abs(h - y);
                            if (up > Reach || !(way + up * up < best)) continue;
                            best = way + up * up;
                            bx = px; by = h; bz = pz;
                        }
                    }
                }
            }
            if (double.IsInfinity(best)) return false;
            nx = (float)bx; ny = (float)by; nz = (float)bz;
            return true;
        }

        /// <summary>The spot of a triangle nearest another, seen from above, and the way there squared.</summary>
        private void Closest(int t, double x, double z, out double px, out double pz, out double way)
        {
            int o = t * 9;
            px = x; pz = z; way = 0;
            bool inside = true;
            for (int e = o; e < o + 9 && inside; e += 3) inside = _edge[e] * x + _edge[e + 1] * z + _edge[e + 2] >= 0;
            if (inside) return;
            way = double.PositiveInfinity;
            for (int e = 0; e < 3; e++)
            {
                int a = o + e * 3, b = o + (e + 1) % 3 * 3;
                double ex = _p[b] - (double)_p[a], ez = _p[b + 2] - (double)_p[a + 2];
                double u = Math.Max(0, Math.Min(1, ((x - _p[a]) * ex + (z - _p[a + 2]) * ez) / (ex * ex + ez * ez)));
                double qx = _p[a] + ex * u, qz = _p[a + 2] + ez * u, d = (qx - x) * (qx - x) + (qz - z) * (qz - z);
                if (!(d < way)) continue;
                way = d; px = qx; pz = qz;
            }
        }

        /// <summary>
        /// One step over the ground from the floor at a point (<see cref="TrySample"/>'s) by (<paramref name="dx"/>,
        /// <paramref name="dz"/>), at most <see cref="MaxStep"/> each: where it ends, with the floor's height there. False when
        /// the straight way leaves the walkable ground: an edge, a gap, a closed part, a cliff.
        /// </summary>
        public bool TryStep(float x, float y, float z, float dx, float dz, out float nx, out float ny, out float nz)
        {
            nx = ny = nz = 0f;
            double ex = (double)x + dx, ez = (double)z + dz;
            if (!Place(x, y, z) || !(Math.Abs(dx) <= MaxStep && Math.Abs(dz) <= MaxStep) || !Place(ex, y, ez)) return false;
            if (Under(x, y, z, out double floor) < 0) return false;
            int stamp = Stamp(), tail = 0;
            Square(x, z, out int from, out int to);
            // every triangle of this floor the step can begin on; on a cliff only where there is no other
            for (int pass = 0; pass < 2 && tail == 0; pass++)
                for (int i = from; i < to; i++)
                {
                    int t = _in[i];
                    if (_blocked[t] || _cliff[t] != (pass == 1) || !Covers(t, x, z) || Math.Abs(Height(t, x, z) - floor) > OneFloor) continue;
                    if (!Span(t, x, z, dx, dz, out _, out double hi)) hi = 0;
                    Reached(t, stamp, 0, hi, ref tail);
                }
            for (int head = 0; head < tail; head++)
            {
                int a = _queue[head];
                if (_hi[head] >= 1 && !_thin[a])
                {
                    nx = (float)ex; ny = (float)Height(a, ex, ez); nz = (float)ez;
                    return true;
                }
                for (int e = 0; e < 3; e++)
                {
                    int b = _link[a * 3 + e];
                    if (b < 0 || _mark[b] == stamp || _blocked[b] || (_cliff[b] && !_cliff[a])) continue;
                    if (!Span(b, x, z, dx, dz, out double lo, out double hi)) continue;
                    // linked triangles are one ground only where the way is over both, at one height
                    double l = Math.Max(lo, _lo[head]), h = Math.Min(hi, _hi[head]);
                    if (l <= h && Meet(a, b, x + dx * l, z + dz * l, x + dx * h, z + dz * h)) Reached(b, stamp, lo, hi, ref tail);
                }
            }
            return false;
        }

        private void Reached(int t, int stamp, double lo, double hi, ref int tail)
        {
            _mark[t] = stamp;
            _queue[tail] = t;
            _lo[tail] = lo;
            _hi[tail++] = hi;
        }

        private int Stamp()
        {
            if (_stamp == int.MaxValue) { Array.Clear(_mark, 0, _mark.Length); _stamp = 0; }
            return ++_stamp;
        }

        /// <summary>The part (0 to 1) of a way that lies over a triangle; false for none.</summary>
        private bool Span(int t, double x, double z, double dx, double dz, out double lo, out double hi)
        {
            lo = 0; hi = 1;
            int o = t * 9;
            for (int e = o; e < o + 9; e += 3)
                if (!Clip(_edge[e] * x + _edge[e + 1] * z + _edge[e + 2], _edge[e] * dx + _edge[e + 1] * dz, ref lo, ref hi)) return false;
            Box(t, out double ax, out double az, out double bx, out double bz);
            return Clip(x - ax, dx, ref lo, ref hi) && Clip(bx - x, -dx, ref lo, ref hi)
                && Clip(z - az, dz, ref lo, ref hi) && Clip(bz - z, -dz, ref lo, ref hi);
        }

        /// <summary>Keeps the part of a way on which <paramref name="at"/> + t * <paramref name="by"/> is not under -<see cref="StepSlack"/>.</summary>
        private static bool Clip(double at, double by, ref double lo, ref double hi)
        {
            at += StepSlack;
            if (Math.Abs(by) < 1e-12) return at >= 0;
            double t = -at / by;
            if (by > 0) lo = Math.Max(lo, t); else hi = Math.Min(hi, t);
            return lo <= hi;
        }

        /// <summary>Whether two triangles are at one height somewhere between two spots both lie under.</summary>
        private bool Meet(int a, int b, double x0, double z0, double x1, double z1)
        {
            Heights(a, x0, z0, x1, z1, out double a0, out double a1);
            Heights(b, x0, z0, x1, z1, out double b0, out double b1);
            if (_thin[a] || _thin[b])
                return Math.Min(a0, a1) <= Math.Max(b0, b1) + Meeting && Math.Min(b0, b1) <= Math.Max(a0, a1) + Meeting;
            double d0 = a0 - b0, d1 = a1 - b1;
            return d0 * d1 <= 0 || Math.Min(Math.Abs(d0), Math.Abs(d1)) <= Meeting;
        }

        /// <summary>A triangle's heights at two spots; an upright face's lowest and highest.</summary>
        private void Heights(int t, double x0, double z0, double x1, double z1, out double h0, out double h1)
        {
            if (!_thin[t]) { h0 = Height(t, x0, z0); h1 = Height(t, x1, z1); return; }
            int o = t * 9;
            h0 = Math.Min(_p[o + 1], Math.Min(_p[o + 4], _p[o + 7]));
            h1 = Math.Max(_p[o + 1], Math.Max(_p[o + 4], _p[o + 7]));
        }
    }
}
