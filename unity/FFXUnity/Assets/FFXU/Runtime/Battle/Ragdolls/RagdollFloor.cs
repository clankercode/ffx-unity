// FFXU (lane B192, ko-ragdoll): battle floor placement and local visible-ground sampling for KO ragdolls.
#nullable enable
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
        /// <summary>Maximum upward-facing triangles kept for an uneven local terrain collider (keeps PhysX cheap).</summary>
        public const int MaxLocalTriangles = 2048;

        /// <summary>Minimum rise above party ground before a local raised-terrain MeshCollider is added over the flat floor box.</summary>
        public const float UnevenThreshold = 1.25f;

        /// <summary>Minimum box span in X and Z (centered on the battle arena).</summary>
        public const float MinFloorSpan = 4000f;

        /// <summary>Thickness of the flat floor BoxCollider below its top surface.</summary>
        public const float FloorThickness = 40f;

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
        private static readonly List<int> Indices = new List<int>(16384);
        private static readonly List<Material> Mats = new List<Material>(8);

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
            return Mathf.Max(fromHips, fromLowest);
        }

        /// <summary>
        /// Samples static opaque upward-facing floor triangles of the current battle map around the party.
        /// Allocates only when growing reusable scratch buffers (called once per battle/relocation on KO, never per frame).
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

            // Scan around the party (capped so distant ocean bosses like Sin's Fin do not pull in the whole sea/ship).
            float scanRadius = Mathf.Clamp(arenaRadius + 30f, 90f, 180f);
            float scanRadiusSq = scanRadius * scanRadius;
            float bandMinY = partyFloorY - 12f;
            float bandMaxY = partyFloorY + 12f;
            var scanBounds = new Bounds(
                new Vector3(partyCentre.x, partyFloorY, partyCentre.z),
                new Vector3(scanRadius * 2f, 26f, scanRadius * 2f));

            bool hitParty = false;
            float partyGroundY = float.NegativeInfinity;
            float minGroundY = float.PositiveInfinity;
            float maxGroundY = float.NegativeInfinity;

            for (int p = 0; p < mapParts.Count; p++)
            {
                var part = mapParts[p];
                if (part.Mesh == null || !part.Mesh.isReadable) continue;
                if (part.Renderer is not MeshRenderer mr || !mr.enabled || !mr.gameObject.activeInHierarchy || mr.forceRenderingOff) continue;
                if (!mr.bounds.Intersects(scanBounds)) continue;

                Mats.Clear();
                mr.GetSharedMaterials(Mats);
                var l2w = mr.transform.localToWorldMatrix;
                bool flip = l2w.determinant < 0f;
                part.Mesh.GetVertices(Verts);
                int subCount = part.Mesh.subMeshCount;
                for (int sub = 0; sub < subCount; sub++)
                {
                    if (part.Mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                    if (!IsOpaqueFloorMaterial(Mats, sub)) continue;
                    part.Mesh.GetIndices(Indices, sub);
                    for (int t = 0; t + 2 < Indices.Count; t += 3)
                    {
                        var a = l2w.MultiplyPoint3x4(Verts[Indices[t]]);
                        var b = l2w.MultiplyPoint3x4(Verts[Indices[t + 1]]);
                        var c = l2w.MultiplyPoint3x4(Verts[Indices[t + 2]]);

                        // Vertical band reject
                        float tMinY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                        float tMaxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                        if (tMaxY < bandMinY || tMinY > bandMaxY) continue;

                        // Horizontal disk reject (use triangle AABB closest point to partyCentre)
                        float cx = Mathf.Clamp(partyCentre.x, Mathf.Min(a.x, Mathf.Min(b.x, c.x)), Mathf.Max(a.x, Mathf.Max(b.x, c.x))) - partyCentre.x;
                        float cz = Mathf.Clamp(partyCentre.z, Mathf.Min(a.z, Mathf.Min(b.z, c.z)), Mathf.Max(a.z, Mathf.Max(b.z, c.z))) - partyCentre.z;
                        if (cx * cx + cz * cz > scanRadiusSq) continue;

                        // Upward-facing normal check (left-handed Unity: Cross(b - a, c - a) points out of front face)
                        var n = Vector3.Cross(b - a, c - a);
                        float nLen = n.magnitude;
                        if (nLen < 1e-5f) continue;
                        float up = flip ? -n.y : n.y;
                        if (up <= 0.65f * nLen) continue;

                        // Check party foot coverage and exclude overhead roofs/beams directly over any party member
                        bool overhead = false;
                        for (int i = 0; i < partyFeet.Count; i++)
                        {
                            var foot = partyFeet[i];
                            if (!TryTriangleHeightAt(a, b, c, foot.x, foot.z, out float y)) continue;
                            if (y > partyFloorY + 1.5f) { overhead = true; break; }
                            if (y >= partyFloorY - 2f && y <= partyFloorY + 1.5f)
                            {
                                hitParty = true;
                                if (y > partyGroundY) partyGroundY = y;
                            }
                        }
                        if (overhead) continue;

                        if (tMinY < minGroundY) minGroundY = tMinY;
                        if (tMaxY > maxGroundY) maxGroundY = tMaxY;

                        if (outTris.Count < MaxLocalTriangles * 3)
                        {
                            int baseIdx = outVerts.Count;
                            outVerts.Add(a);
                            outVerts.Add(b);
                            outVerts.Add(c);
                            if (flip)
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

            if (!hitParty)
            {
                outVerts.Clear();
                outTris.Clear();
                return new VisibleFloorSample(false, false, partyFloorY, partyFloorY, partyFloorY, 0);
            }

            // Keep only raised walkable surfaces above the solid flat floor box (which sits at partyGroundY and prevents
            // thin-mesh tunneling); flat arenas and tiny <= 1.25u edge lips skip the MeshCollider completely.
            bool uneven = (maxGroundY - partyGroundY) > UnevenThreshold && outTris.Count >= 3;
            if (!uneven)
            {
                outVerts.Clear();
                outTris.Clear();
            }
            else
            {
                // Prune triangles that lie entirely at or below the flat floor box so PhysX only tests raised steps/slopes.
                float keepAboveY = partyGroundY + 0.15f;
                int writeTri = 0;
                for (int t = 0; t + 2 < outTris.Count; t += 3)
                {
                    int i0 = outTris[t], i1 = outTris[t + 1], i2 = outTris[t + 2];
                    float triMaxY = Mathf.Max(outVerts[i0].y, Mathf.Max(outVerts[i1].y, outVerts[i2].y));
                    if (triMaxY <= keepAboveY) continue;
                    outTris[writeTri++] = i0;
                    outTris[writeTri++] = i1;
                    outTris[writeTri++] = i2;
                }
                if (writeTri < 3)
                {
                    outVerts.Clear();
                    outTris.Clear();
                    uneven = false;
                }
                else if (writeTri < outTris.Count)
                {
                    outTris.RemoveRange(writeTri, outTris.Count - writeTri);
                }
            }
            return new VisibleFloorSample(true, uneven, partyGroundY, minGroundY, maxGroundY, outTris.Count / 3);
        }

        private static bool IsOpaqueFloorMaterial(List<Material> mats, int sub)
        {
            if (mats.Count == 0) return true;
            var mat = sub < mats.Count ? mats[sub] : mats[0];
            if (mat == null) return true;
            // Opaque geometry is < 2450 (Geometry = 2000); AlphaTest (2450) and Transparent (3000+) are foliage/water/decals.
            return mat.renderQueue < 2450;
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
    }
}
