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
    }
}
