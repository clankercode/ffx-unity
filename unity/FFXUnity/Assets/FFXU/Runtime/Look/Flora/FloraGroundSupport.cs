#nullable enable
// FFXU (lane B100, kilika-flora): solid ground support index for procedural flora placement.
// Every generated above-water bush/fern needs a solid, visible, opaque, upward-facing, non-water room surface
// directly beneath it within a small drop distance — never floating over water, mid-air vines/canopies,
// blended layers, alpha-cut cards, or hidden parts.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>
    /// Uniform 2D XZ grid of solid, visible, upward-facing, non-water room triangles built once per room.
    /// Lets procedural flora verify that real opaque ground sits directly underneath each plant anchor.
    /// </summary>
    internal sealed class FloraGroundSupport
    {
        internal const float CellSize = 25f;
        /// <summary>Minimum world-space normal.y to count as walkable/plantable upward-facing ground (~53 deg).</summary>
        internal const float MinNormalY = .60f;
        /// <summary>Default maximum vertical drop from a plant anchor down to the solid surface under it (0.6 m).</summary>
        internal const float DefaultMaxDrop = 6f;
        /// <summary>Default maximum height a supporting surface may rise above the anchor's lowest vertex (0.3 m).</summary>
        internal const float DefaultMaxLift = 3f;
        /// <summary>Minimum clearance above the room's water surface inside the water area (0.15 m).</summary>
        internal const float MinAboveWater = 1.5f;

        private struct Tri
        {
            public Vector3 A, B, C;
        }

        private readonly List<Tri> _tris = new List<Tri>();
        private readonly Dictionary<(int, int), List<int>> _grid = new Dictionary<(int, int), List<int>>();

        public int TriangleCount => _tris.Count;

        /// <summary>
        /// Whether a material represents a solid opaque room surface that can physically support a land plant:
        /// opaque map/moss shaders only — never water, foliage cards, blended layers, alpha-cut cards, or no-ZWrite decals.
        /// </summary>
        internal static bool IsSupportingMaterial(Material? m)
        {
            if (m == null || m.shader == null) return false;
            string name = m.shader.name;
            if (name != "FFXU/Classic/Map" && name != "FFXU/Flora/MossMap" && name != "FFXU/Flora/LakeMap") return false;
            if (m.IsKeywordEnabled("FFX_ALPHA_TEST")) return false;
            if (m.HasProperty("_DstBlend") && m.GetFloat("_DstBlend") > .5f) return false;
            if (m.HasProperty("_ZWrite") && m.GetFloat("_ZWrite") < .5f) return false;
            return true;
        }

        /// <summary>Adds every solid, visible, upward-facing, non-water triangle from <paramref name="parts"/>.</summary>
        public void AddParts(IReadOnlyList<ClassicLibrary.Part> parts)
        {
            if (parts == null) return;
            var posBuf = new List<Vector3>();
            var normBuf = new List<Vector3>();
            var idxBuf = new List<int>();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var r = p.Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (p.Mesh == null || !p.Mesh.isReadable) continue;
                var shared = r.sharedMaterials;
                bool anySolid = false;
                for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                {
                    if (IsSupportingMaterial(shared[s])) { anySolid = true; break; }
                }
                if (!anySolid) continue;

                posBuf.Clear();
                normBuf.Clear();
                p.Mesh.GetVertices(posBuf);
                p.Mesh.GetNormals(normBuf);
                var toWorld = r.localToWorldMatrix;
                for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                {
                    if (!IsSupportingMaterial(shared[s])) continue;
                    idxBuf.Clear();
                    p.Mesh.GetTriangles(idxBuf, s);
                    AddTriangles(posBuf, normBuf.Count == posBuf.Count ? normBuf : null, idxBuf, toWorld);
                }
            }
        }

        /// <summary>Adds upward-facing triangles directly (shared by runtime and EditMode tests).</summary>
        internal void AddTriangles(IReadOnlyList<Vector3> vertices, IReadOnlyList<Vector3>? normals,
            IReadOnlyList<int> indices, Matrix4x4 localToWorld)
        {
            if (vertices == null || indices == null || indices.Count < 3) return;
            bool hasNorm = normals != null && normals.Count == vertices.Count;
            var normalMatrix = localToWorld.inverse.transpose;
            bool flip = localToWorld.determinant < 0f;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                int i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
                var a = localToWorld.MultiplyPoint3x4(vertices[i0]);
                var b = localToWorld.MultiplyPoint3x4(vertices[i1]);
                var c = localToWorld.MultiplyPoint3x4(vertices[i2]);
                var cross = Vector3.Cross(b - a, c - a);
                float len = cross.magnitude;
                if (len < 1e-6f) continue;
                var n = cross / len;
                if (hasNorm)
                {
                    var vn = normalMatrix.MultiplyVector(normals![i0] + normals[i1] + normals[i2]);
                    if (Vector3.Dot(vn, n) < 0f) n = -n;
                }
                else if (flip) n = -n;
                if (n.y < MinNormalY) continue;

                int tid = _tris.Count;
                _tris.Add(new Tri { A = a, B = b, C = c });
                int minX = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / CellSize);
                int maxX = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / CellSize);
                int minZ = Mathf.FloorToInt(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) / CellSize);
                int maxZ = Mathf.FloorToInt(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) / CellSize);
                for (int gx = minX; gx <= maxX; gx++)
                {
                    for (int gz = minZ; gz <= maxZ; gz++)
                    {
                        var key = (gx, gz);
                        if (!_grid.TryGetValue(key, out var list))
                        {
                            list = new List<int>(8);
                            _grid[key] = list;
                        }
                        list.Add(tid);
                    }
                }
            }
        }

        /// <summary>
        /// Finds the highest solid upward-facing non-water surface directly below <paramref name="position"/>
        /// within [<c>position.y - maxDrop</c>, <c>position.y + maxLift</c>].
        /// </summary>
        public bool TryFindGround(Vector3 position, float? waterLevel, Rect waterArea, out float groundY,
            float maxDrop = DefaultMaxDrop, float maxLift = DefaultMaxLift)
        {
            groundY = 0f;
            int gx = Mathf.FloorToInt(position.x / CellSize);
            int gz = Mathf.FloorToInt(position.z / CellSize);
            if (!_grid.TryGetValue((gx, gz), out var list)) return false;

            bool checkWater = waterLevel.HasValue && waterArea.Contains(new Vector2(position.x, position.z));
            float minY = position.y - maxDrop;
            if (checkWater) minY = Mathf.Max(minY, waterLevel!.Value + MinAboveWater);
            float maxY = position.y + maxLift;
            if (minY > maxY) return false;

            bool found = false;
            float bestY = float.NegativeInfinity;
            for (int i = 0; i < list.Count; i++)
            {
                var tri = _tris[list[i]];
                if (!SampleTriangleY(tri.A, tri.B, tri.C, position.x, position.z, out float y)) continue;
                if (y < minY || y > maxY) continue;
                if (!found || y > bestY) { bestY = y; found = true; }
            }
            if (found) groundY = bestY;
            return found;
        }

        private static bool SampleTriangleY(Vector3 a, Vector3 b, Vector3 c, float px, float pz, out float y)
        {
            y = 0f;
            float v0x = c.x - a.x, v0z = c.z - a.z;
            float v1x = b.x - a.x, v1z = b.z - a.z;
            float v2x = px - a.x, v2z = pz - a.z;
            float d00 = v0x * v0x + v0z * v0z;
            float d01 = v0x * v1x + v0z * v1z;
            float d11 = v1x * v1x + v1z * v1z;
            float denom = d00 * d11 - d01 * d01;
            if (Mathf.Abs(denom) < 1e-8f) return false;
            float d20 = v2x * v0x + v2z * v0z;
            float d21 = v2x * v1x + v2z * v1z;
            float inv = 1f / denom;
            float u = (d11 * d20 - d01 * d21) * inv;
            float v = (d00 * d21 - d01 * d20) * inv;
            if (u < -1e-4f || v < -1e-4f || u + v > 1.0001f) return false;
            float w = 1f - u - v;
            y = a.y * w + b.y * v + c.y * u;
            return true;
        }
    }
}
