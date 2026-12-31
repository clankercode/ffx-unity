// FFXU (lane B514, walk-model-yuna): the walk floor of the painted 2D room on screen, for what must stand on it. A 2D
// room has no floor mesh of its own (the painting shows one), so cloth hung from a character fell through it: the
// wedding dress's train hung below the floor in hiku02 (owner report 1617). The rebuilt room publishes its shown scene's
// walkable triangles here while it draws; cloth asks for the floor plane under a character once a frame and keeps its
// joints above it. Zero allocations per query.
// Lane B577 (owner, maca01: "we should do this for all walkable surfaces"): under that, a base floor of the room's walk
// mesh (WalkMeshFloor) for every room, 3D rooms, ledges and stairs included; a rebuilt 2D room's floor wins over it.
// Lane B585 (owner, hiku19: the train "flickering a lot and clips into the ground a lot"): a 3D room's walk mesh is not
// its drawn floor. Airship plating lies above the walk mesh, so cloth resting on the walk mesh lay under the plating and
// showed only where the plating dips. Beside the base floor, the drawn floor (DrawnFloor: the room's opaque upward
// triangles) is published too, and a point's floor is the highest of the two under it.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    internal static class WalkFloor
    {
        /// <summary>A floor this far above a point (world units) still counts as under it (a foot sunk into a step).</summary>
        internal const float StepUp = 1.5f;
        /// <summary>The before picture (<c>--no-under-floor</c>): no floor for cloth and no under-floor depth.</summary>
        internal static bool Off => _off ??= GameSettings.Flag("no-under-floor");
        private static bool? _off;

        private static object? _owner;
        private static Vector3[] _ownTris = System.Array.Empty<Vector3>();
        private static int _ownCount;
        private static object? _baseOwner;
        private static Vector3[] _baseTris = System.Array.Empty<Vector3>();
        private static int _baseCount;
        private static object? _drawnOwner;
        private static FloorTris? _drawnTris;
        // the floor in use: the rebuilt room's when it has one, else the base
        private static Vector3[] _tris = System.Array.Empty<Vector3>();
        private static int _count;
        // Lane B585: the drawn floor in use beside it (none while a rebuilt room's floor is)
        private static FloorTris? _tris2;

        /// <summary>Lane B585: the drawn floor counts (off only in tests that show the fault without it).</summary>
        internal static bool UseDrawn = true;
        /// <summary>Lane B585: a link's floor is the highest under it, its last triangle only breaking a tie (off only in
        /// the test that shows the fault without it: the last triangle kept while it was still under the link).</summary>
        internal static bool HighestFirst = true;

        /// <summary>Whether a floor is published (a rebuilt 2D room is drawing, or a room's walk mesh or drawn floor is read).</summary>
        internal static bool Active => _count > 0 || _tris2 != null;

        /// <summary>Changes whenever another floor is published or the floor is withdrawn (chains restart their contact).</summary>
        internal static int Version { get; private set; }

        /// <summary>Publishes <paramref name="tris"/> (three corners a triangle, world space) for <paramref name="owner"/>.</summary>
        internal static void Set(object owner, Vector3[] tris, int count)
        {
            if (ReferenceEquals(_owner, owner) && ReferenceEquals(_ownTris, tris) && _ownCount == count) return;
            _owner = owner;
            _ownTris = tris;
            _ownCount = count;
            Resolve();
        }

        /// <summary>Withdraws the floor if <paramref name="owner"/> published it.</summary>
        internal static void Clear(object owner)
        {
            if (!ReferenceEquals(_owner, owner)) return;
            _owner = null;
            _ownTris = System.Array.Empty<Vector3>();
            _ownCount = 0;
            Resolve();
        }

        /// <summary>Lane B577: publishes the base floor (the room's walk mesh), used while no rebuilt room's floor is.</summary>
        internal static void SetBase(object owner, Vector3[] tris, int count)
        {
            if (ReferenceEquals(_baseOwner, owner) && ReferenceEquals(_baseTris, tris) && _baseCount == count) return;
            _baseOwner = owner;
            _baseTris = tris;
            _baseCount = count;
            Resolve();
        }

        /// <summary>Lane B577: withdraws the base floor if <paramref name="owner"/> published it.</summary>
        internal static void ClearBase(object owner)
        {
            if (!ReferenceEquals(_baseOwner, owner)) return;
            _baseOwner = null;
            _baseTris = System.Array.Empty<Vector3>();
            _baseCount = 0;
            Resolve();
        }

        /// <summary>Lane B585: publishes the drawn floor (a 3D room's opaque upward triangles), used beside the base
        /// floor while no rebuilt room's floor is.</summary>
        internal static void SetDrawn(object owner, FloorTris tris)
        {
            if (ReferenceEquals(_drawnOwner, owner) && ReferenceEquals(_drawnTris, tris)) return;
            _drawnOwner = owner;
            _drawnTris = tris;
            Resolve();
        }

        /// <summary>Lane B585: the drawn floor's moving parts changed (cloth gathers its triangles again).</summary>
        internal static void DrawnMoved(object owner)
        {
            if (!ReferenceEquals(_drawnOwner, owner) || _tris2 == null) return;
            _drawnMoving = _tris2.AnyDynamic;
            Version++;
        }

        private static bool _drawnMoving;

        /// <summary>Lane B585: withdraws the drawn floor if <paramref name="owner"/> published it.</summary>
        internal static void ClearDrawn(object owner)
        {
            if (!ReferenceEquals(_drawnOwner, owner)) return;
            _drawnOwner = null;
            _drawnTris = null;
            Resolve();
        }

        private static void Resolve()
        {
            bool own = _owner != null && _ownCount > 0;
            var tris = own ? _ownTris : _baseOwner != null && _baseCount > 0 ? _baseTris : System.Array.Empty<Vector3>();
            int count = own ? _ownCount : ReferenceEquals(tris, _baseTris) ? _baseCount : 0;
            var tris2 = !own && UseDrawn && _drawnOwner != null && _drawnTris is { Count: > 0 } d ? d : null;
            if (ReferenceEquals(tris, _tris) && count == _count && ReferenceEquals(tris2, _tris2)) return;
            _tris = tris;
            _count = count;
            _tris2 = tris2;
            _drawnMoving = tris2 != null && tris2.AnyDynamic;
            Version++;
        }

        internal static void ResetForTest()
        {
            _owner = _baseOwner = _drawnOwner = null;
            _ownTris = _baseTris = _tris = System.Array.Empty<Vector3>();
            _drawnTris = _tris2 = null;
            _ownCount = _baseCount = _count = 0;
            UseDrawn = true;
            HighestFirst = true;
            _off = null;
            Version++;
        }

        /// <summary>
        /// The plane of the floor triangle under <paramref name="at"/>: the highest one no more than <see cref="StepUp"/>
        /// above it (so a balcony overhead is not the floor). False with no floor or none under the point.
        /// </summary>
        internal static bool TryPlaneUnder(Vector3 at, out Plane plane)
        {
            plane = default;
            if (!Active) return false;
            float best = float.NegativeInfinity, top = at.y + StepUp;
            Vector3[]? arr = null;
            int hit = -1;
            Highest(_tris, _count, at, top, ref best, ref arr, ref hit);
            _tris2?.Highest(at, top, ref best, ref arr, ref hit);
            if (arr == null || hit < 0) return false;
            Vector3 n = Vector3.Cross(arr[hit + 1] - arr[hit], arr[hit + 2] - arr[hit]);
            if (n.y < 0f) n = -n;
            if (n.sqrMagnitude < 1e-12f) return false;
            plane = new Plane(n.normalized, arr[hit]);
            return true;
        }

        internal static void Highest(Vector3[] tris, int count, Vector3 at, float top, ref float best, ref Vector3[]? arr, ref int hit)
        {
            for (int i = 0; i + 2 < count; i += 3)
            {
                if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[i], tris[i + 1], tris[i + 2], at.x, at.z, out float y)) continue;
                if (y > top || y <= best) continue;
                best = y;
                arr = tris;
                hit = i;
            }
        }

        /// <summary>
        /// Lane B577 (maca01, the train's outer edge cut one frame and not the next): copies into <paramref name="into"/>
        /// the walk floor triangles (lane B585: not the drawn floor's, which cloth asks through its grid,
        /// <see cref="TryDrawnAbove"/>) whose footprint comes within <paramref name="reach"/> of <paramref name="at"/> horizontally
        /// and that lie between <paramref name="below"/> under it and <see cref="StepUp"/> over it, so cloth can rest each
        /// link on the floor under that link rather than on the plane under the character. Grows <paramref name="into"/>
        /// only when it is too small; returns the corners copied (three a triangle). Lane B616: <paramref name="climb"/>
        /// raises the top with the distance (<see cref="FloorTris.Near"/>).
        /// </summary>
        internal static int GatherNear(Vector3 at, float reach, float below, ref Vector3[] into, float climb = 0f)
        {
            if (!Active) return 0;
            float top = at.y + StepUp, bottom = at.y - below;
            int n = 0;
            for (int i = 0; i + 2 < _count; i += 3)
                if (FloorTris.Near(_tris[i], _tris[i + 1], _tris[i + 2], at, reach, top, bottom, climb))
                    FloorTris.Add(ref into, ref n, _tris[i], _tris[i + 1], _tris[i + 2]);
            return n;
        }

        /// <summary>
        /// Lane B585: the drawn floor's highest corner among its triangles within <paramref name="reach"/> of
        /// <paramref name="at"/> horizontally and between <paramref name="below"/> under it and <see cref="StepUp"/> over it;
        /// false with none. Cloth skips the per-link search for joints higher than this.
        /// </summary>
        internal static bool DrawnTopNear(Vector3 at, float reach, float below, float climb, out Vector3 highest,
            out bool sloped)
        {
            highest = default;
            sloped = false;
            return _tris2 != null && _tris2.TopNear(at, reach, at.y + StepUp, at.y - below, climb, out highest, out sloped);
        }

        /// <summary>Lane B585: as <see cref="DrawnTopNear"/> for the drawn floor's moving pieces (asked every tick).</summary>
        internal static bool DrawnMovingTopNear(Vector3 at, float reach, float below, out Vector3 highest)
        {
            highest = default;
            return _drawnMoving && _tris2 != null && _tris2.DynamicTopNear(at, reach, at.y + StepUp, at.y - below, out highest);
        }

        /// <summary>Lane B616: raises <paramref name="top"/> and <paramref name="close"/> to the drawn floor's still
        /// part near <paramref name="at"/> (<see cref="FloorTris.Tops"/>), the floors up a slope among it.</summary>
        internal static void DrawnTops(Vector3 at, float reach, float below, float climb, float near, ref float top, ref float close) =>
            _tris2?.TopsNear(at, reach, at.y + StepUp, at.y - below, climb, near, ref top, ref close);

        /// <summary>Lane B585: whether a drawn floor is in use.</summary>
        internal static bool HasDrawn => _tris2 != null;

        /// <summary>
        /// Lane B585: the drawn floor triangle under <paramref name="at"/> no higher than <paramref name="ceiling"/>, if it
        /// is higher than <paramref name="best"/> (then <paramref name="best"/> and <paramref name="plane"/> become it).
        /// </summary>
        internal static bool TryDrawnAbove(Vector3 at, float ceiling, ref float best, ref Plane plane) =>
            TryDrawnAbove(at, ceiling, ref best, ref plane, out _, out _);

        /// <summary>Lane B616: as above, with the triangle found (<paramref name="arr"/> from <paramref name="hit"/>).</summary>
        internal static bool TryDrawnAbove(Vector3 at, float ceiling, ref float best, ref Plane plane, out Vector3[]? arr,
            out int hit)
        {
            arr = null;
            hit = -1;
            if (_tris2 == null) return false;
            _tris2.Highest(at, ceiling, ref best, ref arr, ref hit);
            if (arr == null || hit < 0) return false;
            Vector3 n = Vector3.Cross(arr[hit + 1] - arr[hit], arr[hit + 2] - arr[hit]);
            if (n.y < 0f) n = -n;
            if (n.sqrMagnitude < 1e-12f) return false;
            plane = new Plane(n.normalized, arr[hit]);
            return true;
        }

        /// <summary>
        /// Lane B577: the plane of the floor triangle among <paramref name="tris"/> (<paramref name="count"/> corners)
        /// under <paramref name="at"/>'s footprint and no higher than <paramref name="ceiling"/>: the highest such.
        /// Lane B585: the triangle at corner <paramref name="hint"/> (a link's last one) only breaks a tie. Taken
        /// whenever it was still under the point, a link that met the walk mesh kept it after moving over the drawn
        /// floor above it, and sank under the drawn floor. <paramref name="tri"/> is the corner index used, -1 with none
        /// (an edge or a gap: the caller keeps its own floor).
        /// </summary>
        internal static bool TryPlaneUnderIn(Vector3[] tris, int count, Vector3 at, float ceiling, int hint,
            out Plane plane, out int tri)
        {
            plane = default;
            tri = -1;
            if (!HighestFirst && hint >= 0 && hint + 2 < count
                && Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[hint], tris[hint + 1], tris[hint + 2], at.x, at.z,
                    out float oy) && oy <= ceiling)
                tri = hint;
            else
            {
                float best = float.NegativeInfinity;
                for (int i = 0; i + 2 < count; i += 3)
                {
                    if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[i], tris[i + 1], tris[i + 2], at.x, at.z,
                            out float y))
                        continue;
                    if (y > ceiling || y <= best) continue;
                    best = y;
                    tri = i;
                }
                if (tri < 0) return false;
                if (hint >= 0 && hint != tri && hint + 2 < count
                    && Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[hint], tris[hint + 1], tris[hint + 2], at.x, at.z,
                        out float hy) && hy <= ceiling && hy >= best - TieHeight)
                    tri = hint;
            }
            Vector3 nrm = Vector3.Cross(tris[tri + 1] - tris[tri], tris[tri + 2] - tris[tri]);
            if (nrm.y < 0f) nrm = -nrm;
            if (nrm.sqrMagnitude < 1e-12f) { tri = -1; return false; }
            plane = new Plane(nrm.normalized, tris[tri]);
            return true;
        }

        /// <summary>Lane B585: a link's last triangle within this height (world units) of the highest still counts as it.</summary>
        internal const float TieHeight = 0.01f;
    }

    /// <summary>
    /// Lane B585 round 3 (review: cloth 15.5 ms at hiku19, most of it floor searches): an XZ grid over a cloth driver's
    /// gathered walk triangles, so the triangle under a point costs a cell, not the gather (about 540 triangles at hiku19,
    /// asked a few thousand times a frame). Exactly <see cref="WalkFloor.TryPlaneUnderIn"/>: each cell lists its
    /// triangles in gather order and a triangle is in every cell its footprint (widened by the height test's tolerance)
    /// touches, so the same first-highest triangle wins. Rebuilt only when the driver gathers again. No allocation once
    /// its arrays have grown.
    /// </summary>
    internal sealed class NearTris
    {
        private Vector3[] _tris = System.Array.Empty<Vector3>();
        private int _count;
        private float _x0, _z0, _x1, _z1, _inv;
        private int _nx, _nz;
        private int[] _cellStart = new int[2];
        private int[] _cellTris = System.Array.Empty<int>();
        private int[] _fill = System.Array.Empty<int>();
        // Lane B585 (round 3 cost): each triangle's footprint (min x, max x, min z, max z, as the height test takes them),
        // so a triangle the point is not over is passed without reading its corners
        private float[] _box = System.Array.Empty<float>();
        // Lane B616: each triangle that lies wholly above the height given to Build (a slope's floor up behind her)
        private bool[] _high = System.Array.Empty<bool>();
        /// <summary>Lane B616: whether any triangle is not level.</summary>
        internal bool Sloped { get; private set; }
        /// <summary>Lane B616: whether the triangle of corner <paramref name="corner"/> is wholly above Build's height.</summary>
        internal bool High(int corner) => corner / 3 < _high.Length && _high[corner / 3];
        /// <summary>The footprint slack of <see cref="Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt"/>, and a little.</summary>
        private const float Slack = 2e-4f;

        /// <summary>Indexes <paramref name="tris"/> (<paramref name="count"/> corners); the array is read, not copied, so
        /// the caller must rebuild after changing it.</summary>
        /// <param name="above">Lane B616: triangles wholly above this height are high: found only by a search that asks
        /// for them.</param>
        internal void Build(Vector3[] tris, int count, float above = float.PositiveInfinity)
        {
            Sloped = false;
            _tris = tris;
            _count = count - count % 3;
            int n = _count / 3;
            if (n == 0) { _nx = _nz = 0; return; }
            float minX = float.PositiveInfinity, minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < _count; i++)
            {
                Vector3 p = tris[i];
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.z < minZ) minZ = p.z;
                if (p.z > maxZ) maxZ = p.z;
            }
            if (!float.IsFinite(minX + maxX + minZ + maxZ)) { _nx = _nz = 0; _count = 0; return; }
            if (_box.Length < n * 4) _box = new float[Mathf.Max(n * 4, _box.Length * 2)];
            if (_high.Length < n) _high = new bool[Mathf.Max(n, _high.Length * 2)];
            for (int t = 0; t < n; t++)
            {
                Vector3 a = tris[t * 3], b = tris[t * 3 + 1], c = tris[t * 3 + 2];
                FloorTris.Footprint(a, b, c, _box, t * 4);
                _high[t] = Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > above;
                if (!Sloped) Sloped = !FloorTris.Level(a, b, c);
            }
            _x0 = minX - Slack; _z0 = minZ - Slack; _x1 = maxX + Slack; _z1 = maxZ + Slack;
            float w = Mathf.Max(_x1 - _x0, 1e-3f), d = Mathf.Max(_z1 - _z0, 1e-3f);
            // about two triangles a cell, at most 64 cells a side
            float cell = Mathf.Max(Mathf.Sqrt(w * d / n) * 1.5f, Mathf.Max(w, d) / 64f);
            _nx = Mathf.Clamp(Mathf.CeilToInt(w / cell), 1, 64);
            _nz = Mathf.Clamp(Mathf.CeilToInt(d / cell), 1, 64);
            _inv = 1f / cell;
            int cells = _nx * _nz;
            if (_cellStart.Length < cells + 1) _cellStart = new int[cells + 1];
            if (_fill.Length < cells) _fill = new int[cells];
            System.Array.Clear(_cellStart, 0, cells + 1);
            for (int t = 0; t < n; t++)
            {
                Range(t, out int ax, out int az, out int bx, out int bz);
                for (int z = az; z <= bz; z++)
                    for (int x = ax; x <= bx; x++) _cellStart[z * _nx + x + 1]++;
            }
            for (int c = 0; c < cells; c++) _cellStart[c + 1] += _cellStart[c];
            int total = _cellStart[cells];
            if (_cellTris.Length < total) _cellTris = new int[Mathf.Max(total, _cellTris.Length * 2)];
            System.Array.Clear(_fill, 0, cells);
            for (int t = 0; t < n; t++)
            {
                Range(t, out int ax, out int az, out int bx, out int bz);
                for (int z = az; z <= bz; z++)
                    for (int x = ax; x <= bx; x++)
                    {
                        int c = z * _nx + x;
                        _cellTris[_cellStart[c] + _fill[c]++] = t * 3;
                    }
            }
        }

        private void Range(int t, out int ax, out int az, out int bx, out int bz)
        {
            Vector3 a = _tris[t * 3], b = _tris[t * 3 + 1], c = _tris[t * 3 + 2];
            ax = CellX(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - Slack);
            bx = CellX(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + Slack);
            az = CellZ(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - Slack);
            bz = CellZ(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + Slack);
        }

        private int CellX(float x) => Mathf.Clamp((int)((x - _x0) * _inv), 0, _nx - 1);
        private int CellZ(float z) => Mathf.Clamp((int)((z - _z0) * _inv), 0, _nz - 1);

        /// <summary>As <see cref="WalkFloor.TryPlaneUnderIn"/> over the indexed triangles.</summary>
        /// <param name="high">Lane B616: the triangles wholly above Build's height count too.</param>
        internal bool TryPlaneUnder(Vector3 at, float ceiling, int hint, out Plane plane, out int tri, bool high = false)
        {
            plane = default;
            tri = -1;
            if (_count == 0 || _nx == 0) return false;
            var tris = _tris;
            if (!WalkFloor.HighestFirst && hint >= 0 && hint + 2 < _count
                && Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[hint], tris[hint + 1], tris[hint + 2], at.x, at.z,
                    out float oy) && oy <= ceiling)
                tri = hint;
            else
            {
                // outside every footprint: no triangle can be under it
                if (!(at.x >= _x0 && at.x <= _x1 && at.z >= _z0 && at.z <= _z1)) return false;
                int c = CellZ(at.z) * _nx + CellX(at.x);
                float best = float.NegativeInfinity;
                var box = _box;
                for (int k = _cellStart[c], end = _cellStart[c + 1]; k < end; k++)
                {
                    int i = _cellTris[k];
                    int b = i / 3 * 4;
                    if (FloorTris.Outside(box, b, at.x, at.z) || (!high && _high[i / 3])) continue;
                    if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[i], tris[i + 1], tris[i + 2], at.x, at.z,
                            out float y))
                        continue;
                    if (y > ceiling || y <= best) continue;
                    best = y;
                    tri = i;
                }
                if (tri < 0) return false;
                if (hint >= 0 && hint != tri && hint + 2 < _count && (high || !_high[hint / 3])
                    && Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[hint], tris[hint + 1], tris[hint + 2], at.x, at.z,
                        out float hy) && hy <= ceiling && hy >= best - WalkFloor.TieHeight)
                    tri = hint;
            }
            Vector3 nrm = Vector3.Cross(tris[tri + 1] - tris[tri], tris[tri + 2] - tris[tri]);
            if (nrm.y < 0f) nrm = -nrm;
            if (nrm.sqrMagnitude < 1e-12f) { tri = -1; return false; }
            plane = new Plane(nrm.normalized, tris[tri]);
            return true;
        }
    }
}
