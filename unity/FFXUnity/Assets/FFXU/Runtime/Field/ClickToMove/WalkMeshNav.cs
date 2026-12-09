#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>Result of casting a pointer ray against the room's walkable floor.</summary>
    public struct WalkRayHit
    {
        /// <summary>Hit point on open floor, in Unity world space.</summary>
        public Vector3 Point;
        /// <summary>Index of the open walk-mesh triangle containing <see cref="Point"/>.</summary>
        public int Triangle;
        /// <summary>True when the ray missed open floor (blocked or off-mesh) and snapped to a nearby open point.</summary>
        public bool Snapped;
        /// <summary>Ray distance to the hit (or to the fallback point before snapping).</summary>
        public float RayDistance;
    }

    /// <summary>
    /// Cached walk-mesh navigation in Unity space (lane B70): ray intersection against open triangles (with
    /// nearby snap for blocked/off-mesh clicks), A* triangle-corridor search, and Simple Stupid Funnel
    /// string-pulling for straight-line corners. Reuses its scratch buffers so queries allocate nothing.
    /// </summary>
    public sealed class WalkMeshNav
    {
        /// <summary>Maximum horizontal distance (field/Unity units) to snap a blocked or off-mesh click to open floor.</summary>
        public const float DefaultSnapRadius = 24f;
        /// <summary>Inward portal margin (units) so funnel corners stay clear of wall vertices and character collision.</summary>
        public const float DefaultCornerMargin = 1.6f;

        private readonly WalkMesh _mesh;
        private readonly Vector3[] _verts;
        private readonly Vector3[] _centroids;
        private readonly bool[] _blocked;
        private readonly int _triCount;
        private Bounds _openBounds;
        private bool _hasOpen;
        // Lane B167: the triangles whose kind is a switch (0x30..0x3f) and the kind map they were last resolved with.
        private readonly int[] _switchTris;
        private readonly uint[] _kindMap = new uint[WalkMesh.SwitchKinds];

        // Reusable A* & funnel scratch buffers (zero allocation per query).
        private readonly float[] _gCost;
        private readonly int[] _parent;
        private readonly int[] _closedStamp;
        private readonly int[] _openStamp;
        private int _stamp;
        private int[] _heapTris;
        private float[] _heapF;
        private int _heapSize;
        private readonly List<int> _corridor = new List<int>(64);
        private readonly List<Vector3> _portalLeft = new List<Vector3>(64);
        private readonly List<Vector3> _portalRight = new List<Vector3>(64);

        public int TriangleCount => _triCount;
        public bool HasOpenFloor => _hasOpen;
        public Bounds OpenBounds => _openBounds;
        public WalkMesh Mesh => _mesh;

        public WalkMeshNav(WalkMesh mesh)
        {
            _mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            int vCount = mesh.Vertices.Length / 3;
            _verts = new Vector3[vCount];
            for (int i = 0; i < vCount; i++)
                _verts[i] = MapData.World(mesh.Vertices[i * 3], mesh.Vertices[i * 3 + 1], mesh.Vertices[i * 3 + 2]);

            _triCount = mesh.TriangleCount;
            _centroids = new Vector3[_triCount];
            _blocked = new bool[_triCount];
            Bounds bounds = default;
            bool anyOpen = false;
            for (int t = 0; t < _triCount; t++)
            {
                bool blocked = mesh.Blocked(t);
                _blocked[t] = blocked;
                int b = t * 7;
                Vector3 v0 = _verts[mesh.Triangles[b]];
                Vector3 v1 = _verts[mesh.Triangles[b + 1]];
                Vector3 v2 = _verts[mesh.Triangles[b + 2]];
                _centroids[t] = (v0 + v1 + v2) * (1f / 3f);
                if (!blocked)
                {
                    if (!anyOpen) { bounds = new Bounds(v0, Vector3.zero); anyOpen = true; }
                    else bounds.Encapsulate(v0);
                    bounds.Encapsulate(v1);
                    bounds.Encapsulate(v2);
                }
            }
            _hasOpen = anyOpen;
            _openBounds = bounds;

            var switches = new List<int>();
            for (int t = 0; t < _triCount; t++)
                if (WalkMesh.IsSwitchKind(mesh.Kind(t))) switches.Add(t);
            _switchTris = switches.ToArray();

            _gCost = new float[_triCount];
            _parent = new int[_triCount];
            _closedStamp = new int[_triCount];
            _openStamp = new int[_triCount];
            int heapCap = Math.Max(32, Math.Min(_triCount + 1, 256));
            _heapTris = new int[heapCap];
            _heapF = new float[heapCap];
        }

        /// <summary>Returns the three Unity-space corners of triangle <paramref name="t"/>.</summary>
        public void GetTriangle(int t, out Vector3 a, out Vector3 b, out Vector3 c)
        {
            int o = t * 7;
            a = _verts[_mesh.Triangles[o]];
            b = _verts[_mesh.Triangles[o + 1]];
            c = _verts[_mesh.Triangles[o + 2]];
        }

        /// <summary>How many triangles have a switch kind (0x30..0x3f), which <see cref="SetKindMap"/> resolves.</summary>
        public int SwitchTriangleCount => _switchTris.Length;

        /// <summary>
        /// Lane B167: resolves the switch-kind triangles (0x30..0x3f) through the game's live kind map
        /// (<c>g_ChrIdMapTable</c>, 16 entries; <see cref="WalkMesh.KindBlocksPlayer"/>), as the game does each step,
        /// so a part of the room a script has closed (lchb13's dock, kinds 48-52) is not walked across and one it
        /// has opened is. Rebuilds the open bounds only when a triangle changes. Returns whether one did.
        /// </summary>
        public bool SetKindMap(uint[] kindMap)
        {
            if (kindMap == null || kindMap.Length < WalkMesh.SwitchKinds || _switchTris.Length == 0) return false;
            bool same = true;
            for (int i = 0; i < WalkMesh.SwitchKinds; i++)
                if (_kindMap[i] != kindMap[i]) { same = false; break; }
            if (same) return false;
            Array.Copy(kindMap, _kindMap, WalkMesh.SwitchKinds);

            bool changed = false;
            foreach (int t in _switchTris)
            {
                bool blocked = WalkMesh.KindBlocksPlayer((uint)_mesh.Kind(t), _kindMap);
                if (blocked == _blocked[t]) continue;
                _blocked[t] = blocked;
                changed = true;
            }
            if (!changed) return false;

            Bounds bounds = default;
            bool anyOpen = false;
            for (int t = 0; t < _triCount; t++)
            {
                if (_blocked[t]) continue;
                GetTriangle(t, out Vector3 a, out Vector3 b, out Vector3 c);
                if (!anyOpen) { bounds = new Bounds(a, Vector3.zero); anyOpen = true; }
                else bounds.Encapsulate(a);
                bounds.Encapsulate(b);
                bounds.Encapsulate(c);
            }
            _hasOpen = anyOpen;
            _openBounds = bounds;
            return true;
        }

        public bool IsBlocked(int t) => (uint)t >= (uint)_triCount || _blocked[t];

        /// <summary>True when triangle <paramref name="t"/> and all three of its edge neighbours are open.</summary>
        public bool IsInteriorOpen(int t)
        {
            if (IsBlocked(t)) return false;
            int o = t * 7;
            for (int e = 0; e < 3; e++)
            {
                int n = _mesh.Triangles[o + 3 + e];
                if (n < 0 || n >= _triCount || _blocked[n]) return false;
            }
            return true;
        }

        /// <summary>
        /// Casts <paramref name="ray"/> against the open walk-mesh triangles (nearest hit).
        /// If no open triangle is hit, checks blocked triangles or the horizontal plane at
        /// <paramref name="fallbackY"/> and snaps to the nearest open point within <paramref name="snapRadius"/>.
        /// </summary>
        public bool Raycast(Ray ray, out WalkRayHit hit, float snapRadius = DefaultSnapRadius, float? fallbackY = null)
        {
            hit = default;
            if (!_hasOpen || _triCount == 0) return false;

            float bestT = float.PositiveInfinity;
            int bestTri = -1;
            Vector3 bestPoint = default;

            // Quick AABB rejection only when snapRadius == 0; with snapRadius > 0 we still test expanded bounds.
            Bounds queryBounds = _openBounds;
            queryBounds.Expand(snapRadius * 2f + 4f);
            if (!queryBounds.IntersectRay(ray)) return false;

            float blockedT = float.PositiveInfinity;
            Vector3 blockedPoint = default;

            for (int t = 0; t < _triCount; t++)
            {
                int o = t * 7;
                Vector3 a = _verts[_mesh.Triangles[o]];
                Vector3 b = _verts[_mesh.Triangles[o + 1]];
                Vector3 c = _verts[_mesh.Triangles[o + 2]];
                if (!RayTriangle(ray, a, b, c, out float dist)) continue;
                if (!_blocked[t])
                {
                    if (dist < bestT)
                    {
                        bestT = dist;
                        bestTri = t;
                        bestPoint = ray.origin + ray.direction * dist;
                    }
                }
                else if (dist < blockedT)
                {
                    blockedT = dist;
                    blockedPoint = ray.origin + ray.direction * dist;
                }
            }

            if (bestTri >= 0)
            {
                hit = new WalkRayHit { Point = bestPoint, Triangle = bestTri, Snapped = false, RayDistance = bestT };
                return true;
            }

            if (snapRadius <= 0f) return false;

            // Off open floor: use the nearest blocked hit, or intersect the floor plane at fallbackY / bounds centre.
            bool hasMiss = blockedT < float.PositiveInfinity;
            Vector3 missPoint = blockedPoint;
            float missT = blockedT;
            if (!hasMiss && Mathf.Abs(ray.direction.y) > 1e-4f)
            {
                float planeY = fallbackY ?? _openBounds.center.y;
                float tPlane = (planeY - ray.origin.y) / ray.direction.y;
                if (tPlane > 0f && tPlane < 50000f)
                {
                    hasMiss = true;
                    missT = tPlane;
                    missPoint = ray.origin + ray.direction * tPlane;
                }
            }
            if (!hasMiss) return false;

            if (!NearestOpenPoint(missPoint, snapRadius, out Vector3 snapped, out int snapTri))
                return false;

            // Pull slightly inward toward the triangle centroid so the point sits clearly on walkable floor.
            Vector3 inward = _centroids[snapTri] - snapped;
            float inwardLen = inward.magnitude;
            if (inwardLen > 1e-4f)
                snapped += inward * (Mathf.Min(1.0f, inwardLen * 0.25f) / inwardLen);

            hit = new WalkRayHit { Point = snapped, Triangle = snapTri, Snapped = true, RayDistance = missT };
            return true;
        }

        /// <summary>Finds the nearest point on any open triangle within <paramref name="maxHorizontalDistance"/>.</summary>
        public bool NearestOpenPoint(Vector3 query, float maxHorizontalDistance, out Vector3 point, out int triangle)
        {
            point = default;
            triangle = -1;
            if (!_hasOpen) return false;
            float maxSq = maxHorizontalDistance * maxHorizontalDistance;
            float maxY = maxHorizontalDistance * 2.0f + 16f;
            float bestScore = float.PositiveInfinity;

            for (int t = 0; t < _triCount; t++)
            {
                if (_blocked[t]) continue;
                int o = t * 7;
                Vector3 a = _verts[_mesh.Triangles[o]];
                Vector3 b = _verts[_mesh.Triangles[o + 1]];
                Vector3 c = _verts[_mesh.Triangles[o + 2]];
                Vector3 closest = ClosestPointOnTriangle(query, a, b, c);
                float dx = closest.x - query.x;
                float dz = closest.z - query.z;
                float hSq = dx * dx + dz * dz;
                if (hSq > maxSq) continue;
                float dy = Mathf.Abs(closest.y - query.y);
                if (dy > maxY) continue;
                float score = hSq + dy * dy * 0.25f;
                if (score < bestScore)
                {
                    bestScore = score;
                    point = closest;
                    triangle = t;
                }
            }
            return triangle >= 0;
        }

        /// <summary>
        /// The open triangle containing <paramref name="p"/> in XZ (nearest in Y when levels overlap),
        /// else the open triangle with the nearest point to <paramref name="p"/>. Returns -1 when no open floor exists.
        /// </summary>
        public int FindTriangle(Vector3 p)
        {
            if (!_hasOpen) return -1;
            int under = -1;
            float underDy = float.PositiveInfinity;
            int nearest = -1;
            float nearestSq = float.PositiveInfinity;

            for (int t = 0; t < _triCount; t++)
            {
                if (_blocked[t]) continue;
                int o = t * 7;
                Vector3 a = _verts[_mesh.Triangles[o]];
                Vector3 b = _verts[_mesh.Triangles[o + 1]];
                Vector3 c = _verts[_mesh.Triangles[o + 2]];
                float s0 = CrossXZ(a, b, p);
                float s1 = CrossXZ(b, c, p);
                float s2 = CrossXZ(c, a, p);
                bool inside = (s0 >= -1e-4f && s1 >= -1e-4f && s2 >= -1e-4f)
                    || (s0 <= 1e-4f && s1 <= 1e-4f && s2 <= 1e-4f);
                if (inside)
                {
                    float y = SampleHeight(a, b, c, p.x, p.z);
                    float dy = Mathf.Abs(y - p.y);
                    if (dy < underDy) { underDy = dy; under = t; }
                }
                Vector3 closest = ClosestPointOnTriangle(p, a, b, c);
                float dSq = (closest - p).sqrMagnitude;
                if (dSq < nearestSq) { nearestSq = dSq; nearest = t; }
            }
            return under >= 0 ? under : nearest;
        }

        /// <summary>
        /// Finds a straight-line path from <paramref name="start"/> to <paramref name="goal"/> over open triangles
        /// using A* + Simple Stupid Funnel string-pulling. Writes waypoints (corners, ending with <paramref name="goal"/>)
        /// into <paramref name="outWaypoints"/>. Returns false when no open corridor connects them.
        /// </summary>
        public bool FindPath(
            Vector3 start,
            Vector3 goal,
            List<Vector3> outWaypoints,
            int startTriHint = -1,
            int goalTriHint = -1,
            float cornerMargin = DefaultCornerMargin)
        {
            outWaypoints.Clear();
            if (!_hasOpen) return false;

            int startTri = IsOpen(startTriHint) ? startTriHint : FindTriangle(start);
            int goalTri = IsOpen(goalTriHint) ? goalTriHint : FindTriangle(goal);
            if (startTri < 0 || goalTri < 0) return false;

            if (startTri == goalTri)
            {
                outWaypoints.Add(goal);
                return true;
            }

            if (!FindCorridorAStar(startTri, goalTri, goal))
                return false;

            BuildFunnelPath(start, goal, cornerMargin, outWaypoints);
            return outWaypoints.Count > 0;
        }

        private bool IsOpen(int t) => (uint)t < (uint)_triCount && !_blocked[t];

        private bool FindCorridorAStar(int startTri, int goalTri, Vector3 goal)
        {
            _corridor.Clear();
            _stamp++;
            if (_stamp == int.MaxValue)
            {
                Array.Clear(_closedStamp, 0, _closedStamp.Length);
                Array.Clear(_openStamp, 0, _openStamp.Length);
                _stamp = 1;
            }

            _heapSize = 0;
            _gCost[startTri] = 0f;
            _parent[startTri] = -1;
            _openStamp[startTri] = _stamp;
            HeapPush(startTri, Vector3.Distance(_centroids[startTri], goal));

            bool found = false;
            while (_heapSize > 0)
            {
                int current = HeapPop();
                if (_closedStamp[current] == _stamp) continue;
                _closedStamp[current] = _stamp;
                if (current == goalTri) { found = true; break; }

                int baseIdx = current * 7;
                float gCur = _gCost[current];
                Vector3 cCur = _centroids[current];

                for (int k = 0; k < 3; k++)
                {
                    int nb = _mesh.Triangles[baseIdx + 3 + k];
                    if ((uint)nb >= (uint)_triCount || _blocked[nb] || _closedStamp[nb] == _stamp) continue;

                    float step = Vector3.Distance(cCur, _centroids[nb]);
                    float tentativeG = gCur + step;
                    if (_openStamp[nb] == _stamp && tentativeG >= _gCost[nb]) continue;

                    _gCost[nb] = tentativeG;
                    _parent[nb] = current;
                    _openStamp[nb] = _stamp;
                    float f = tentativeG + Vector3.Distance(_centroids[nb], goal);
                    HeapPush(nb, f);
                }
            }

            if (!found) return false;

            for (int t = goalTri; t >= 0; t = _parent[t])
                _corridor.Add(t);
            _corridor.Reverse();
            return true;
        }

        private void BuildFunnelPath(Vector3 start, Vector3 goal, float cornerMargin, List<Vector3> outWaypoints)
        {
            _portalLeft.Clear();
            _portalRight.Clear();

            // Portal 0: degenerate at start.
            _portalLeft.Add(start);
            _portalRight.Add(start);

            for (int i = 0; i < _corridor.Count - 1; i++)
            {
                int cur = _corridor[i];
                int next = _corridor[i + 1];
                if (!GetSharedPortal(cur, next, out Vector3 left, out Vector3 right)) continue;
                if (cornerMargin > 0f)
                {
                    Vector3 span = right - left;
                    float len = Mathf.Sqrt(span.x * span.x + span.z * span.z);
                    if (len > 1e-3f)
                    {
                        float inset = Mathf.Min(cornerMargin, len * 0.20f) / len;
                        Vector3 newLeft = left + span * inset;
                        Vector3 newRight = right - span * inset;
                        left = newLeft;
                        right = newRight;
                    }
                }
                _portalLeft.Add(left);
                _portalRight.Add(right);
            }

            // Last portal: degenerate at goal.
            _portalLeft.Add(goal);
            _portalRight.Add(goal);

            // Simple Stupid Funnel Algorithm (Mikko Mononen / Recast, XZ plane).
            // Convention: CrossXZ(a, b, c) > 0 means c is LEFT of a->b; < 0 means c is RIGHT of a->b.
            int count = _portalLeft.Count;
            Vector3 apex = _portalLeft[0];
            Vector3 portalLeft = _portalLeft[0];
            Vector3 portalRight = _portalRight[0];
            int apexIndex = 0, leftIndex = 0, rightIndex = 0;

            for (int i = 1; i < count; i++)
            {
                Vector3 left = _portalLeft[i];
                Vector3 right = _portalRight[i];

                // Update right vertex.
                if (CrossXZ(apex, portalRight, right) >= 0f)
                {
                    if (SameXZ(apex, portalRight) || CrossXZ(apex, portalLeft, right) < 0f)
                    {
                        portalRight = right;
                        rightIndex = i;
                    }
                    else
                    {
                        // Right crossed over left: emit left corner and restart funnel from it.
                        AddCorner(outWaypoints, start, portalLeft);
                        apex = portalLeft;
                        apexIndex = leftIndex;
                        portalLeft = apex;
                        portalRight = apex;
                        leftIndex = apexIndex;
                        rightIndex = apexIndex;
                        i = apexIndex;
                        continue;
                    }
                }

                // Update left vertex.
                if (CrossXZ(apex, portalLeft, left) <= 0f)
                {
                    if (SameXZ(apex, portalLeft) || CrossXZ(apex, portalRight, left) > 0f)
                    {
                        portalLeft = left;
                        leftIndex = i;
                    }
                    else
                    {
                        // Left crossed over right: emit right corner and restart funnel from it.
                        AddCorner(outWaypoints, start, portalRight);
                        apex = portalRight;
                        apexIndex = rightIndex;
                        portalLeft = apex;
                        portalRight = apex;
                        leftIndex = apexIndex;
                        rightIndex = apexIndex;
                        i = apexIndex;
                        continue;
                    }
                }
            }

            // Always end at the exact goal point.
            if (outWaypoints.Count == 0 || !SameXZ(outWaypoints[outWaypoints.Count - 1], goal))
                outWaypoints.Add(goal);
            else
                outWaypoints[outWaypoints.Count - 1] = goal;
        }

        private static void AddCorner(List<Vector3> outWaypoints, Vector3 start, Vector3 corner)
        {
            Vector3 prev = outWaypoints.Count > 0 ? outWaypoints[outWaypoints.Count - 1] : start;
            if (!SameXZ(prev, corner)) outWaypoints.Add(corner);
        }

        /// <summary>
        /// Extracts the portal edge between adjacent triangles <paramref name="a"/> and <paramref name="b"/>,
        /// oriented with <paramref name="left"/> on the left and <paramref name="right"/> on the right when
        /// stepping from <paramref name="a"/> into <paramref name="b"/> (in Unity XZ, y up).
        /// </summary>
        private bool GetSharedPortal(int a, int b, out Vector3 left, out Vector3 right)
        {
            int o = a * 7;
            for (int k = 0; k < 3; k++)
            {
                if (_mesh.Triangles[o + 3 + k] != b) continue;
                Vector3 e0 = _verts[_mesh.Triangles[o + k]];
                Vector3 e1 = _verts[_mesh.Triangles[o + (k + 1) % 3]];
                Vector3 third = _verts[_mesh.Triangles[o + (k + 2) % 3]];
                // Looking from 'third' (inside triangle a) across edge (e0, e1) toward triangle b:
                // CrossXZ(third, e0, e1) < 0 means e1 is to the right of third->e0, so e0 is left and e1 is right.
                if (CrossXZ(third, e0, e1) <= 0f)
                {
                    left = e0;
                    right = e1;
                }
                else
                {
                    left = e1;
                    right = e0;
                }
                return true;
            }
            // Fallback: find two shared vertex indices even if neighbour table was one-sided.
            int ob = b * 7;
            int found = 0;
            Vector3 p0 = default, p1 = default;
            Vector3 other = _centroids[a];
            for (int i = 0; i < 3; i++)
            {
                int vi = _mesh.Triangles[o + i];
                bool shared = vi == _mesh.Triangles[ob] || vi == _mesh.Triangles[ob + 1] || vi == _mesh.Triangles[ob + 2];
                if (shared)
                {
                    if (found == 0) p0 = _verts[vi];
                    else if (found == 1) p1 = _verts[vi];
                    found++;
                }
                else
                {
                    other = _verts[vi];
                }
            }
            if (found >= 2)
            {
                if (CrossXZ(other, p0, p1) <= 0f) { left = p0; right = p1; }
                else { left = p1; right = p0; }
                return true;
            }
            left = right = default;
            return false;
        }

        private void HeapPush(int tri, float f)
        {
            if (_heapSize >= _heapTris.Length)
            {
                int newCap = _heapTris.Length * 2;
                Array.Resize(ref _heapTris, newCap);
                Array.Resize(ref _heapF, newCap);
            }
            int i = _heapSize++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_heapF[p] <= f) break;
                _heapTris[i] = _heapTris[p];
                _heapF[i] = _heapF[p];
                i = p;
            }
            _heapTris[i] = tri;
            _heapF[i] = f;
        }

        private int HeapPop()
        {
            int root = _heapTris[0];
            _heapSize--;
            if (_heapSize > 0)
            {
                int lastTri = _heapTris[_heapSize];
                float lastF = _heapF[_heapSize];
                int i = 0;
                while (true)
                {
                    int l = (i << 1) + 1;
                    if (l >= _heapSize) break;
                    int r = l + 1;
                    int best = (r < _heapSize && _heapF[r] < _heapF[l]) ? r : l;
                    if (_heapF[best] >= lastF) break;
                    _heapTris[i] = _heapTris[best];
                    _heapF[i] = _heapF[best];
                    i = best;
                }
                _heapTris[i] = lastTri;
                _heapF[i] = lastF;
            }
            return root;
        }

        /// <summary>2D cross product in Unity XZ: > 0 means <paramref name="c"/> is left of <paramref name="a"/>-><paramref name="b"/>.</summary>
        internal static float CrossXZ(Vector3 a, Vector3 b, Vector3 c) =>
            (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);

        private static bool SameXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz < 1e-4f;
        }

        private static float SampleHeight(Vector3 a, Vector3 b, Vector3 c, float x, float z)
        {
            float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(det) < 1e-6f) return (a.y + b.y + c.y) * (1f / 3f);
            float u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det;
            float v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det;
            float w = 1f - u - v;
            return u * a.y + v * b.y + w * c.y;
        }

        /// <summary>Double-sided Möller–Trumbore ray-triangle intersection (<paramref name="t"/> &gt; 0).</summary>
        public static bool RayTriangle(Ray ray, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
        {
            t = 0f;
            Vector3 e1 = v1 - v0;
            Vector3 e2 = v2 - v0;
            Vector3 h = Vector3.Cross(ray.direction, e2);
            float a = Vector3.Dot(e1, h);
            if (a > -1e-7f && a < 1e-7f) return false;
            float f = 1f / a;
            Vector3 s = ray.origin - v0;
            float u = f * Vector3.Dot(s, h);
            if (u < -1e-5f || u > 1f + 1e-5f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float v = f * Vector3.Dot(ray.direction, q);
            if (v < -1e-5f || u + v > 1f + 1e-5f) return false;
            float dist = f * Vector3.Dot(e2, q);
            if (dist <= 1e-4f) return false;
            t = dist;
            return true;
        }

        /// <summary>Closest point on triangle (<paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>) to <paramref name="p"/> (Ericson, Real-Time Collision Detection).</summary>
        public static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;

            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                return a + v * ab;
            }

            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                return a + w * ac;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return b + w * (c - b);
            }

            float denom = 1f / (va + vb + vc);
            float v2 = vb * denom;
            float w2 = vc * denom;
            return a + ab * v2 + ac * w2;
        }
    }
}
