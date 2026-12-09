// FFXU (lane B192, ko-ragdoll): battle floor placement and local visible-ground sampling for KO ragdolls.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Computes where a battle's ragdoll floor collider sits (always centered under the battle arena, never fixed at
    /// world origin) and samples the battle map's visible opaque upward-facing floor triangles around the party so bodies
    /// come to rest on the visible ground on distant, raised, stepped or sloped battle maps.
    /// </summary>
    internal static class RagdollFloor
    {
        /// <summary>Maximum raised upward-facing triangles kept for an uneven local terrain collider (keeps PhysX cheap).</summary>
        public const int MaxLocalTriangles = 2048;

        /// <summary>Minimum rise above party ground before a local raised-terrain MeshCollider is added over the flat floor box.</summary>
        public const float UnevenThreshold = 1.25f;

        /// <summary>Minimum box span in X and Z (centered on the battle arena).</summary>
        public const float MinFloorSpan = 4000f;

        /// <summary>Thickness of the flat floor BoxCollider below its top surface.</summary>
        public const float FloorThickness = 40f;

        private const float MinUpwardNormalY = 0.65f;
        private const float RaisedMarginY = 0.15f;

        internal readonly struct ArenaLayout
        {
            public readonly Vector3 Centre;
            public readonly Vector3 PartyCentre;
            public readonly float Radius;
            public readonly float PartyFloorY;

            public ArenaLayout(Vector3 centre, Vector3 partyCentre, float radius, float partyFloorY)
            {
                Centre = centre;
                PartyCentre = partyCentre;
                Radius = radius;
                PartyFloorY = partyFloorY;
            }
        }

        internal readonly struct FloorBox
        {
            public readonly Vector3 Position;
            public readonly Vector3 Size;
            public readonly Vector3 Center;

            public FloorBox(Vector3 position, Vector3 size, Vector3 center)
            {
                Position = position;
                Size = size;
                Center = center;
            }
        }

        internal readonly struct VisibleFloorSample
        {
            public readonly bool HasGround;
            public readonly bool Uneven;
            public readonly float PartyGroundY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly int TriangleCount;

            public VisibleFloorSample(bool hasGround, bool uneven, float partyGroundY, float minGroundY, float maxGroundY, int triangleCount)
            {
                HasGround = hasGround;
                Uneven = uneven;
                PartyGroundY = partyGroundY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                TriangleCount = triangleCount;
            }
        }

        private static readonly List<Vector3> Verts = new List<Vector3>(4096);
        private static readonly List<Vector3> Norms = new List<Vector3>(4096);
        private static readonly List<int> Indices = new List<int>(16384);
        private static readonly List<Material> Mats = new List<Material>(8);
        private static readonly List<bool> FootHit = new List<bool>(8);
        private static readonly List<float> FootGroundY = new List<float>(8);

        /// <summary>
        /// Computes the battle arena centre, radius and base party foot height from drawn party and fighter positions.
        /// Uses the minimum grounded party foot Y (never averaging a mid-air jumper or staggered underwater heights so a
        /// lower fighter can never spawn inside the floor collider).
        /// </summary>
        public static ArenaLayout ComputeArena(IReadOnlyList<Vector3> partyFeet, IReadOnlyList<Vector3> fighters, Vector3 fallenPos)
        {
            float partyFloorY = fallenPos.y;
            Vector3 partySum = Vector3.zero;
            int partyCount = 0;
            for (int i = 0; i < partyFeet.Count; i++)
            {
                var p = partyFeet[i];
                partySum += p;
                partyCount++;
                // Ignore extreme off-screen outliers more than 40 units below the fallen fighter; covers all underwater
                // battles (max vertical party spread across all 863 formations is 35 units in genk09_00).
                if (p.y < partyFloorY && fallenPos.y - p.y <= 40f)
                    partyFloorY = p.y;
            }
            Vector3 partyCentre = partyCount > 0 ? partySum / partyCount : fallenPos;
            partyCentre.y = partyFloorY;

            Vector3 sum = Vector3.zero;
            int count = fighters.Count;
            for (int i = 0; i < count; i++) sum += fighters[i];
            Vector3 centre = count > 0 ? sum / count : fallenPos;
            centre.y = partyFloorY;

            float most = 0f;
            for (int i = 0; i < count; i++)
            {
                var d = fighters[i] - centre;
                d.y = 0f;
                float m = d.magnitude;
                if (m > most) most = m;
            }
            float radius = Mathf.Max(most + 25f, 60f);
            return new ArenaLayout(centre, partyCentre, radius, partyFloorY);
        }

        /// <summary>
        /// Places the flat floor BoxCollider centered horizontally on <paramref name="arenaCentre"/> (never fixed at world
        /// origin, so distant field-map battles like kino02 at Z=3247 or kino03 at Z=3140 always have solid ground).
        /// </summary>
        public static FloorBox FloorBoxPose(Vector3 arenaCentre, float floorY, float arenaRadius)
        {
            float span = Mathf.Max(MinFloorSpan, arenaRadius * 4f);
            return new FloorBox(
                new Vector3(arenaCentre.x, floorY, arenaCentre.z),
                new Vector3(span, FloorThickness, span),
                new Vector3(0f, -FloorThickness * 0.5f, 0f));
        }

        /// <summary>
        /// Upward lift applied when rescuing a body that slipped below <paramref name="floorY"/>: guarantees the entire
        /// ragdoll (including its lowest capsule) clears the floor surface instead of re-spawning buried inside it.
        /// </summary>
        public static float RescueLift(float floorY, float hipsY, float lowestY, float rigSize)
        {
            float fromHips = floorY + 0.15f * rigSize - hipsY;
            float fromLowest = floorY + 0.5f - lowestY;
            return Mathf.Max(0f, Mathf.Max(fromHips, fromLowest));
        }

        /// <summary>
        /// Samples static opaque upward-facing floor triangles of the current battle map around the party in two passes:
        /// pass 1 finds the supporting visible ground height directly beneath grounded party feet; pass 2 emits only
        /// raised walkable triangles above that base floor so the triangle cap is never consumed by flat ground and zero
        /// unreferenced vertices are produced. Called once per KO/relocation, never per frame.
        /// </summary>
        public static VisibleFloorSample SampleVisibleFloor(
            IReadOnlyList<ClassicLibrary.Part> mapParts,
            IReadOnlyList<Vector3> partyFeet,
            Vector3 partyCentre,
            float arenaRadius,
            float partyFloorY,
            List<Vector3> outVerts,
            List<int> outTris)
        {
            outVerts.Clear();
            outTris.Clear();
            if (mapParts == null || mapParts.Count == 0 || partyFeet.Count == 0)
                return new VisibleFloorSample(false, false, partyFloorY, partyFloorY, partyFloorY, 0);

            try
            {
                // ---- Pass 1: find visible opaque ground directly beneath each grounded party foot ----
                FootHit.Clear();
                FootGroundY.Clear();
                float footMinX = float.PositiveInfinity, footMaxX = float.NegativeInfinity;
                float footMinZ = float.PositiveInfinity, footMaxZ = float.NegativeInfinity;
                float footMaxY = partyFloorY;
                for (int i = 0; i < partyFeet.Count; i++)
                {
                    var f = partyFeet[i];
                    FootHit.Add(false);
                    FootGroundY.Add(float.NegativeInfinity);
                    if (f.x < footMinX) footMinX = f.x;
                    if (f.x > footMaxX) footMaxX = f.x;
                    if (f.z < footMinZ) footMinZ = f.z;
                    if (f.z > footMaxZ) footMaxZ = f.z;
                    if (f.y > footMaxY && f.y <= partyFloorY + 12f) footMaxY = f.y;
                }
                var feetBounds = new Bounds();
                feetBounds.SetMinMax(
                    new Vector3(footMinX - 1f, partyFloorY - 2.5f, footMinZ - 1f),
                    new Vector3(footMaxX + 1f, footMaxY + 2f, footMaxZ + 1f));

                for (int p = 0; p < mapParts.Count; p++)
                {
                    var part = mapParts[p];
                    if (!IsEligibleFloorPart(part, feetBounds, out var mr)) continue;

                    Mats.Clear();
                    mr.GetSharedMaterials(Mats);
                    if (!HasSupportingSubmesh(part.Mesh, Mats)) continue;

                    part.Mesh.GetVertices(Verts);
                    part.Mesh.GetNormals(Norms);
                    bool hasNorm = Norms.Count == Verts.Count;
                    var l2w = mr.transform.localToWorldMatrix;
                    bool flip = l2w.determinant < 0f;
                    var normalMatrix = hasNorm ? l2w.inverse.transpose : Matrix4x4.identity;
                    int subCount = part.Mesh.subMeshCount;
                    for (int sub = 0; sub < subCount; sub++)
                    {
                        if (part.Mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                        if (!IsOpaqueFloorMaterial(Mats, sub)) continue;
                        part.Mesh.GetIndices(Indices, sub);
                        for (int t = 0; t + 2 < Indices.Count; t += 3)
                        {
                            int i0 = Indices[t], i1 = Indices[t + 1], i2 = Indices[t + 2];
                            var a = l2w.MultiplyPoint3x4(Verts[i0]);
                            var b = l2w.MultiplyPoint3x4(Verts[i1]);
                            var c = l2w.MultiplyPoint3x4(Verts[i2]);

                            float tMinY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                            float tMaxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                            if (tMaxY < partyFloorY - 2f || tMinY > footMaxY + 1.5f) continue;

                            if (!IsUpwardTriangle(a, b, c, hasNorm, i0, i1, i2, normalMatrix, flip, out _)) continue;

                            for (int i = 0; i < partyFeet.Count; i++)
                            {
                                var foot = partyFeet[i];
                                if (!TryTriangleHeightAt(a, b, c, foot.x, foot.z, out float y)) continue;
                                if (y >= foot.y - 2f && y <= foot.y + 1.5f && y > FootGroundY[i])
                                {
                                    FootHit[i] = true;
                                    FootGroundY[i] = y;
                                }
                            }
                        }
                    }
                }

                // Base floor height: minimum supporting ground across grounded feet (ignoring mid-air jumpers well above
                // partyFloorY so a jumping ally never lifts the box, and a mild slope never embeds the lower fighter).
                bool hitParty = false;
                float partyGroundY = float.PositiveInfinity;
                for (int i = 0; i < partyFeet.Count; i++)
                {
                    if (!FootHit[i]) continue;
                    // On a stepped/jumping formation, prefer feet near partyFloorY for the flat base floor; if none hit,
                    // fall back to any grounded foot below.
                    if (partyFeet[i].y <= partyFloorY + 2f)
                    {
                        hitParty = true;
                        if (FootGroundY[i] < partyGroundY) partyGroundY = FootGroundY[i];
                    }
                }
                if (!hitParty)
                {
                    for (int i = 0; i < partyFeet.Count; i++)
                    {
                        if (!FootHit[i]) continue;
                        hitParty = true;
                        if (FootGroundY[i] < partyGroundY) partyGroundY = FootGroundY[i];
                    }
                }
                if (!hitParty)
                    return new VisibleFloorSample(false, false, partyFloorY, partyFloorY, partyFloorY, 0);

                // ---- Pass 2: collect only raised upward-facing triangles above partyGroundY + RaisedMarginY ----
                float scanRadius = Mathf.Clamp(arenaRadius + 30f, 90f, 180f);
                float scanRadiusSq = scanRadius * scanRadius;
                float keepAboveY = partyGroundY + RaisedMarginY;
                float bandMaxY = partyGroundY + 12f;
                var scanBounds = new Bounds();
                scanBounds.SetMinMax(
                    new Vector3(partyCentre.x - scanRadius, keepAboveY - 0.5f, partyCentre.z - scanRadius),
                    new Vector3(partyCentre.x + scanRadius, bandMaxY + 0.5f, partyCentre.z + scanRadius));

                float minGroundY = partyGroundY;
                float maxGroundY = partyGroundY;

                for (int p = 0; p < mapParts.Count; p++)
                {
                    var part = mapParts[p];
                    if (!IsEligibleFloorPart(part, scanBounds, out var mr)) continue;

                    Mats.Clear();
                    mr.GetSharedMaterials(Mats);
                    if (!HasSupportingSubmesh(part.Mesh, Mats)) continue;

                    part.Mesh.GetVertices(Verts);
                    part.Mesh.GetNormals(Norms);
                    bool hasNorm = Norms.Count == Verts.Count;
                    var l2w = mr.transform.localToWorldMatrix;
                    bool flip = l2w.determinant < 0f;
                    var normalMatrix = hasNorm ? l2w.inverse.transpose : Matrix4x4.identity;
                    int subCount = part.Mesh.subMeshCount;
                    for (int sub = 0; sub < subCount; sub++)
                    {
                        if (part.Mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                        if (!IsOpaqueFloorMaterial(Mats, sub)) continue;
                        part.Mesh.GetIndices(Indices, sub);
                        for (int t = 0; t + 2 < Indices.Count; t += 3)
                        {
                            int i0 = Indices[t], i1 = Indices[t + 1], i2 = Indices[t + 2];
                            var a = l2w.MultiplyPoint3x4(Verts[i0]);
                            var b = l2w.MultiplyPoint3x4(Verts[i1]);
                            var c = l2w.MultiplyPoint3x4(Verts[i2]);

                            float tMinY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                            float tMaxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                            if (tMaxY <= keepAboveY || tMinY > bandMaxY) continue;

                            float cx = Mathf.Clamp(partyCentre.x, Mathf.Min(a.x, Mathf.Min(b.x, c.x)), Mathf.Max(a.x, Mathf.Max(b.x, c.x))) - partyCentre.x;
                            float cz = Mathf.Clamp(partyCentre.z, Mathf.Min(a.z, Mathf.Min(b.z, c.z)), Mathf.Max(a.z, Mathf.Max(b.z, c.z))) - partyCentre.z;
                            if (cx * cx + cz * cz > scanRadiusSq) continue;

                            if (!IsUpwardTriangle(a, b, c, hasNorm, i0, i1, i2, normalMatrix, flip, out float crossY)) continue;

                            // Exclude overhead roofs/beams directly over any party member (checked against THAT member's foot).
                            bool overhead = false;
                            for (int i = 0; i < partyFeet.Count; i++)
                            {
                                var foot = partyFeet[i];
                                if (TryTriangleHeightAt(a, b, c, foot.x, foot.z, out float y) && y > foot.y + 1.5f)
                                {
                                    overhead = true;
                                    break;
                                }
                            }
                            if (overhead) continue;

                            if (tMaxY > maxGroundY) maxGroundY = tMaxY;
                            if (tMinY < minGroundY) minGroundY = tMinY;

                            if (outTris.Count < MaxLocalTriangles * 3)
                            {
                                int baseIdx = outVerts.Count;
                                outVerts.Add(a);
                                outVerts.Add(b);
                                outVerts.Add(c);
                                // Emit world-space triangles with upward (+Y) geometric winding so PhysX MeshCollider
                                // contacts and downward raycasts always hit front-facing triangles (even for double-sided
                                // or negative-scale map parts).
                                if (crossY < 0f)
                                {
                                    outTris.Add(baseIdx);
                                    outTris.Add(baseIdx + 2);
                                    outTris.Add(baseIdx + 1);
                                }
                                else
                                {
                                    outTris.Add(baseIdx);
                                    outTris.Add(baseIdx + 1);
                                    outTris.Add(baseIdx + 2);
                                }
                            }
                        }
                    }
                }

                bool uneven = (maxGroundY - partyGroundY) > UnevenThreshold && outTris.Count >= 3;
                if (!uneven)
                {
                    outVerts.Clear();
                    outTris.Clear();
                }
                return new VisibleFloorSample(true, uneven, partyGroundY, minGroundY, maxGroundY, outTris.Count / 3);
            }
            finally
            {
                Mats.Clear();
                Verts.Clear();
                Norms.Clear();
                Indices.Clear();
            }
        }

        private static bool IsEligibleFloorPart(in ClassicLibrary.Part part, in Bounds bounds, out MeshRenderer mr)
        {
            mr = null!;
            // DobjKind == 1 is far-background sky / distant shell geometry in FFX maps (never physical floor).
            if (part.Meta.DobjKind == 1) return false;
            if (part.Mesh == null || !part.Mesh.isReadable) return false;
            if (part.Renderer is not MeshRenderer renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff)
                return false;
            if (!renderer.bounds.Intersects(bounds)) return false;
            mr = renderer;
            return true;
        }

        private static bool HasSupportingSubmesh(Mesh mesh, List<Material> mats)
        {
            int subCount = mesh.subMeshCount;
            for (int sub = 0; sub < subCount; sub++)
            {
                if (mesh.GetTopology(sub) == MeshTopology.Triangles && IsOpaqueFloorMaterial(mats, sub))
                    return true;
            }
            return false;
        }

        private static bool IsUpwardTriangle(
            Vector3 a, Vector3 b, Vector3 c,
            bool hasNorm, int i0, int i1, int i2,
            in Matrix4x4 normalMatrix, bool flip,
            out float crossY)
        {
            var cross = Vector3.Cross(b - a, c - a);
            crossY = cross.y;
            float len = cross.magnitude;
            if (len < 1e-5f) return false;
            var n = cross / len;
            if (hasNorm)
            {
                var vn = normalMatrix.MultiplyVector(Norms[i0] + Norms[i1] + Norms[i2]);
                if (vn.sqrMagnitude > 1e-10f && Vector3.Dot(vn, n) < 0f) n = -n;
                else if (vn.sqrMagnitude <= 1e-10f && flip) n = -n;
            }
            else if (flip)
            {
                n = -n;
            }
            return n.y > MinUpwardNormalY;
        }

        /// <summary>
        /// Solid opaque floor materials only: rejects transparent/alpha-test queues, FFXU's renderQueue=2000 water
        /// shaders, alpha-cutout foliage cards (<c>FFX_ALPHA_TEST</c>), blended layers (<c>_DstBlend &gt; 0.5</c>), and
        /// no-ZWrite decals (<c>_ZWrite &lt; 0.5</c>).
        /// </summary>
        internal static bool IsOpaqueFloorMaterial(List<Material> mats, int sub)
        {
            if (mats.Count == 0) return true;
            var mat = sub < mats.Count ? mats[sub] : mats[0];
            if (mat == null) return true;
            if (mat.renderQueue >= 2450) return false;
            if (mat.shader != null && mat.shader.name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (mat.name.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                || mat.name.IndexOf("wave", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (mat.IsKeywordEnabled("FFX_ALPHA_TEST")) return false;
            if (mat.HasProperty("_DstBlend") && mat.GetFloat("_DstBlend") > 0.5f) return false;
            if (mat.HasProperty("_ZWrite") && mat.GetFloat("_ZWrite") < 0.5f) return false;
            return true;
        }

        /// <summary>
        /// Interpolated Y height of triangle (<paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>) at
        /// horizontal point (<paramref name="x"/>, <paramref name="z"/>); false when outside the triangle's XZ footprint.
        /// </summary>
        internal static bool TryTriangleHeightAt(Vector3 a, Vector3 b, Vector3 c, float x, float z, out float y)
        {
            y = 0f;
            float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
            float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            if (x < minX - 1e-4f || x > maxX + 1e-4f) return false;
            float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
            float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
            if (z < minZ - 1e-4f || z > maxZ + 1e-4f) return false;

            float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(det) < 1e-6f) return false;
            float l1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det;
            float l2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det;
            float l3 = 1f - l1 - l2;
            if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) return false;
            y = l1 * a.y + l2 * b.y + l3 * c.y;
            return true;
        }

        internal static MeshExtras MakeTestMeshExtras(long dobjKind) =>
            new MeshExtras(new Newtonsoft.Json.Linq.JObject { ["ffx_dobj_kind"] = dobjKind });
    }
}
