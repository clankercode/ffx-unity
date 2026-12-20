// FFXU (lane B514, walk-model-yuna): the walk floor of the painted 2D room on screen, for what must stand on it. A 2D
// room has no floor mesh of its own (the painting shows one), so cloth hung from a character fell through it: the
// wedding dress's train hung below the floor in hiku02 (owner report 1617). The rebuilt room publishes its shown scene's
// walkable triangles here while it draws; cloth asks for the floor plane under a character once a frame and keeps its
// joints above it. Zero allocations per query.
// Lane B577 (owner, maca01: "we should do this for all walkable surfaces"): under that, a base floor of the room's walk
// mesh (WalkMeshFloor) for every room, 3D rooms, ledges and stairs included; a rebuilt 2D room's floor wins over it.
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
        // the floor in use: the rebuilt room's when it has one, else the base
        private static Vector3[] _tris = System.Array.Empty<Vector3>();
        private static int _count;

        /// <summary>Whether a floor is published (a rebuilt 2D room is drawing, or a room's walk mesh is read).</summary>
        internal static bool Active => _count > 0;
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

        private static void Resolve()
        {
            var tris = _owner != null && _ownCount > 0 ? _ownTris : _baseOwner != null && _baseCount > 0 ? _baseTris : System.Array.Empty<Vector3>();
            int count = ReferenceEquals(tris, _ownTris) ? _ownCount : ReferenceEquals(tris, _baseTris) ? _baseCount : 0;
            if (ReferenceEquals(tris, _tris) && count == _count) return;
            _tris = tris;
            _count = count;
            Version++;
        }

        internal static void ResetForTest()
        {
            _owner = _baseOwner = null;
            _ownTris = _baseTris = _tris = System.Array.Empty<Vector3>();
            _ownCount = _baseCount = _count = 0;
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
            float best = float.NegativeInfinity;
            int hit = -1;
            float top = at.y + StepUp;
            for (int i = 0; i + 2 < _count; i += 3)
            {
                Vector3 a = _tris[i], b = _tris[i + 1], c = _tris[i + 2];
                if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(a, b, c, at.x, at.z, out float y)) continue;
                if (y > top || y <= best) continue;
                best = y;
                hit = i;
            }
            if (hit < 0) return false;
            Vector3 n = Vector3.Cross(_tris[hit + 1] - _tris[hit], _tris[hit + 2] - _tris[hit]);
            if (n.y < 0f) n = -n;
            if (n.sqrMagnitude < 1e-12f) return false;
            plane = new Plane(n.normalized, _tris[hit]);
            return true;
        }

        /// <summary>
        /// Lane B577 (maca01, the train's outer edge cut one frame and not the next): copies into <paramref name="into"/>
        /// the floor triangles whose footprint comes within <paramref name="reach"/> of <paramref name="at"/> horizontally
        /// and that lie between <paramref name="below"/> under it and <see cref="StepUp"/> over it, so cloth can rest each
        /// link on the floor under that link rather than on the plane under the character. Grows <paramref name="into"/>
        /// only when it is too small; returns the corners copied (three a triangle).
        /// </summary>
        internal static int GatherNear(Vector3 at, float reach, float below, ref Vector3[] into)
        {
            if (!Active) return 0;
            int n = 0;
            float top = at.y + StepUp, bottom = at.y - below;
            for (int i = 0; i + 2 < _count; i += 3)
            {
                Vector3 a = _tris[i], b = _tris[i + 1], c = _tris[i + 2];
                if (Mathf.Max(a.x, Mathf.Max(b.x, c.x)) < at.x - reach || Mathf.Min(a.x, Mathf.Min(b.x, c.x)) > at.x + reach)
                    continue;
                if (Mathf.Max(a.z, Mathf.Max(b.z, c.z)) < at.z - reach || Mathf.Min(a.z, Mathf.Min(b.z, c.z)) > at.z + reach)
                    continue;
                if (Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > top || Mathf.Max(a.y, Mathf.Max(b.y, c.y)) < bottom) continue;
                if (n + 3 > into.Length) System.Array.Resize(ref into, Mathf.Max(48, into.Length * 2));
                into[n++] = a;
                into[n++] = b;
                into[n++] = c;
            }
            return n;
        }

        /// <summary>
        /// Lane B577: the plane of the floor triangle among <paramref name="tris"/> (<paramref name="count"/> corners)
        /// under <paramref name="at"/>'s footprint and no higher than <paramref name="ceiling"/>. The triangle at corner
        /// <paramref name="hint"/> (a link's last one) is taken when it still qualifies; else the highest that does.
        /// <paramref name="tri"/> is the corner index used, -1 with none (an edge or a gap: the caller keeps its own floor).
        /// </summary>
        internal static bool TryPlaneUnderIn(Vector3[] tris, int count, Vector3 at, float ceiling, int hint,
            out Plane plane, out int tri)
        {
            plane = default;
            tri = -1;
            if (hint >= 0 && hint + 2 < count
                && Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[hint], tris[hint + 1], tris[hint + 2], at.x, at.z,
                    out float hy) && hy <= ceiling)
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
            }
            Vector3 nrm = Vector3.Cross(tris[tri + 1] - tris[tri], tris[tri + 2] - tris[tri]);
            if (nrm.y < 0f) nrm = -nrm;
            if (nrm.sqrMagnitude < 1e-12f) { tri = -1; return false; }
            plane = new Plane(nrm.normalized, tris[tri]);
            return true;
        }
    }
}
