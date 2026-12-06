// FFXU (lane B120, clear-gaps): bottom-rim skirts for far scenery shells (distant ocean cylinders, sky domes, horizon
// rings) so FFXU's own cameras (Third, First, Free) never look under a far rim into the camera clear colour.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B120 (<c>clear-gaps</c>): builds lightweight downward skirts along the open bottom rims of a 3D room's
    /// far scenery shells at map load time.
    /// <para>
    /// Many FFX rooms end their distant ocean cylinder or sky/horizon backdrop at a shallow angle below the horizon
    /// (e.g. Kilika <c>ptkl13</c>'s ocean cylinder <c>m29</c> stops at <c>y = -93.7</c>, <c>-4.4°</c>). The game's own
    /// fixed camera never looks past the foreground floor into that gap, so the room's clear colour never shows there.
    /// FFXU's Third-person, First-person and Free cameras do look down over the foreground edge and under the far rim.
    /// </para>
    /// <para>
    /// Extending the lowest open far-scenery rims downward in their own material, colour and fog continues the distant
    /// ocean or horizon seamlessly with no extra shader passes or material clones. Blended rims that already fade out
    /// to low alpha at their bottom edge (such as Airship <c>ssbt00</c> or Luca <c>luca01</c>) are left to
    /// <see cref="HorizonFillPass"/> behind them so there is no hard opacity seam.
    /// </para>
    /// </summary>
    internal static class FarScenerySkirt
    {
        /// <summary>Minimum horizontal width (map units; 100 = 1000 world units) for a <c>DobjKind == 1</c> far shell.</summary>
        internal const float MinFarWidth = 100f;

        /// <summary>Minimum horizontal width (map units; 200 = 2000 world units) for an unmarked wide sky/ocean shell.</summary>
        internal const float MinUnmarkedWidth = 200f;

        /// <summary>Minimum average bottom-rim vertex alpha for a blended mesh to receive a skirt (avoids hard seams on faded domes).</summary>
        internal const float MinBlendedRimAlpha = 0.5f;

        /// <summary>Maximum vertical UV rate (tiles per map unit) extrapolated on tiling water skirts.</summary>
        private const float MaxWaterUvSlope = 0.25f;

        /// <summary>Minimum angular sector coverage (out of 16) to close the skirt underside with a bottom cap.</summary>
        internal const int CapMinSectors = 10;

        /// <summary>Default dark neutral fallback for <see cref="HorizonFillPass"/> when a room has no active fog.</summary>
        internal static readonly Color DefaultFallbackColour = new Color(0.05f, 0.05f, 0.06f, 1f);

        /// <summary>
        /// Watertight 360° opaque depth-writing skirt envelope in map units. When the camera lies strictly inside
        /// this volume and its source shell renderer is active, every below-horizon ray hits opaque geometry and
        /// <see cref="HorizonFillPass"/> can be skipped completely.
        /// </summary>
        internal readonly struct OpaqueSeal
        {
            public readonly bool Valid;
            public readonly Renderer? Source;
            public readonly float CenterX, CenterZ, InnerRadius, BottomY, TopY;

            public OpaqueSeal(Renderer? source, float centerX, float centerZ, float innerRadius, float bottomY, float topY)
            {
                Valid = innerRadius > 0f && topY > bottomY + 5f;
                Source = source;
                CenterX = centerX;
                CenterZ = centerZ;
                InnerRadius = innerRadius;
                BottomY = bottomY;
                TopY = topY;
            }

            public bool ContainsCamera(Vector3 mapPos)
            {
                if (!Valid) return false;
                if (Source != null && (!Source.enabled || !Source.gameObject.activeInHierarchy || Source.forceRenderingOff))
                    return false;
                if (mapPos.y <= BottomY + 5f || mapPos.y >= TopY - 1f) return false;
                float dx = mapPos.x - CenterX, dz = mapPos.z - CenterZ;
                float r = InnerRadius * 0.9f;
                return dx * dx + dz * dz < r * r;
            }
        }

        private readonly struct QuantizedPos : IEquatable<QuantizedPos>
        {
            public readonly int X, Y, Z;
            public QuantizedPos(Vector3 v)
            {
                X = Mathf.RoundToInt(v.x * 20f);
                Y = Mathf.RoundToInt(v.y * 20f);
                Z = Mathf.RoundToInt(v.z * 20f);
            }
            public bool Equals(QuantizedPos o) => X == o.X && Y == o.Y && Z == o.Z;
            public override bool Equals(object? obj) => obj is QuantizedPos o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(X, Y, Z);
            public static int Compare(QuantizedPos a, QuantizedPos b)
            {
                int c = a.X.CompareTo(b.X);
                if (c != 0) return c;
                c = a.Y.CompareTo(b.Y);
                return c != 0 ? c : a.Z.CompareTo(b.Z);
            }
        }

        private readonly struct UndirectedEdge : IEquatable<UndirectedEdge>
        {
            public readonly QuantizedPos A, B;
            public UndirectedEdge(QuantizedPos p0, QuantizedPos p1)
            {
                if (QuantizedPos.Compare(p0, p1) <= 0) { A = p0; B = p1; }
                else { A = p1; B = p0; }
            }
            public bool Equals(UndirectedEdge o) => A.Equals(o.A) && B.Equals(o.B);
            public override bool Equals(object? obj) => obj is UndirectedEdge o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(A, B);
        }

        private readonly struct RimEdge
        {
            public readonly int A, B, C;
            public RimEdge(int a, int b, int c) { A = a; B = b; C = c; }
        }

        /// <summary>
        /// Whether one map mesh qualifies as a far-scenery shell whose open bottom rim should be skirted.
        /// Bounds are in the map's own units (before <see cref="ClassicLibrary.MapScale"/>).
        /// </summary>
        internal static bool IsFarShellCandidate(bool farBackground, bool uvScrolled, bool water, Bounds bounds, float roomWidth)
        {
            if (!(roomWidth > 0f)) return false;
            var size = bounds.size;
            float width = Mathf.Max(size.x, size.z);
            if (!(width > 0f) || size.y < 0.015f * width) return false;
            if (farBackground) return width >= 0.25f * roomWidth && width >= MinFarWidth;
            if (!(water || uvScrolled) || width < 0.65f * roomWidth || width < MinUnmarkedWidth) return false;
            var c = bounds.center;
            return Mathf.Abs(c.x) <= 0.2f * width && Mathf.Abs(c.z) <= 0.2f * width;
        }

        /// <summary>
        /// Whether a candidate at bottom elevation <paramref name="minY"/> belongs to the lowest-reaching ring in its
        /// group (water or non-water), skipping upper sky caps and fade strips that sit directly above a lower ring.
        /// </summary>
        internal static bool IsLowestInGroup(float minY, float groupMinY, float groupMaxWidth) =>
            minY <= groupMinY + Mathf.Max(5f, 0.03f * groupMaxWidth);

        /// <summary>
        /// Whether a skirt should be built for a submesh given whether its material blends and the average bottom-rim
        /// vertex alpha (<c>0..1</c>). Opaque materials ignore vertex alpha; blended materials need a solid rim.
        /// </summary>
        internal static bool ShouldBuildForRimAlpha(bool blended, float avgRimAlpha) =>
            !blended || avgRimAlpha >= MinBlendedRimAlpha;

        /// <summary>
        /// Computes the skirt's bottom elevation (in map units), safely below both the mesh's own bottom and the room's
        /// lowest geometry so steep downward camera rays never pass underneath.
        /// </summary>
        internal static float SkirtBottomY(float partMinY, float roomMinY, float partWidth) =>
            Mathf.Min(partMinY, roomMinY) - Mathf.Max(partWidth * 1.5f, 200f);

        private static bool MaterialIsWater(Material? m)
        {
            if (m == null) return false;
            string n = m.name;
            return n.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("wave", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MaterialIsUvScrolled(Material? m) =>
            m != null && m.name.IndexOf("UVAnimation", StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool MaterialIsBlended(Material? m)
        {
            if (m == null) return false;
            if (m.renderQueue >= 2500) return true;
            if (m.HasProperty("_DstBlend") && m.GetFloat("_DstBlend") > 0.5f) return true;
            return false;
        }

        private static bool MaterialWritesOpaqueDepth(Material? m)
        {
            if (m == null || MaterialIsBlended(m)) return false;
            if (m.HasProperty("_ZWrite") && m.GetFloat("_ZWrite") < 0.5f) return false;
            if (m.IsKeywordEnabled("FFX_ALPHA_TEST")) return false;
            return true;
        }

        /// <summary>
        /// Whether an unmarked (<c>DobjKind != 1</c>) non-water shell sits strictly above another wide, centered
        /// perimeter shell in the room (e.g. S.S. Liki <c>slik11</c>'s upper sky dome resting on top of a lower
        /// ocean/underwater cylinder) and should therefore not be extruded downward over that lower scenery.
        /// </summary>
        internal static bool IsAboveLowerPerimeterShell(bool farBackground, bool water, float minY, float lowestWideShellMinY, float roomWidth) =>
            !farBackground && !water && float.IsFinite(lowestWideShellMinY)
            && minY > lowestWideShellMinY + Mathf.Max(5f, 0.03f * roomWidth);

        /// <summary>
        /// Computes the map-space axis-aligned bounds of <paramref name="tris"/> in <paramref name="mapVerts"/>.
        /// </summary>
        private static bool TryComputeBounds(Vector3[] mapVerts, int[] tris, out Bounds bounds)
        {
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < tris.Length; i++)
            {
                int vi = tris[i];
                if (vi < 0 || vi >= mapVerts.Length) continue;
                var v = mapVerts[vi];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.y > maxY) maxY = v.y;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
            }
            if (!float.IsFinite(minY)) { bounds = default; return false; }
            bounds = new Bounds();
            bounds.SetMinMax(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
            return true;
        }

        private static Bounds TransformBounds(Bounds local, Matrix4x4 m)
        {
            if (m.isIdentity) return local;
            var c = local.center;
            var e = local.extents;
            var worldC = m.MultiplyPoint3x4(c);
            float ex = Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z;
            float ey = Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z;
            float ez = Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z;
            return new Bounds(worldC, new Vector3(ex * 2f, ey * 2f, ez * 2f));
        }

        private static bool IsWideCenteredVerticalShell(Bounds b, float roomWidth)
        {
            var size = b.size;
            float width = Mathf.Max(size.x, size.z);
            if (!(width > 0f) || width < 0.65f * roomWidth || width < MinUnmarkedWidth || size.y < 0.015f * width)
                return false;
            var c = b.center;
            return Mathf.Abs(c.x) <= 0.2f * width && Mathf.Abs(c.z) <= 0.2f * width;
        }

        /// <summary>
        /// Builds a downward skirt mesh in <paramref name="source"/>'s local space from the open bottom-rim boundary
        /// edges of <paramref name="submesh"/>. Returns null if no valid bottom rim is found or if a blended rim
        /// already fades out below <see cref="MinBlendedRimAlpha"/>.
        /// </summary>
        internal static Mesh? BuildSkirtMesh(Mesh source, int submesh, float yBottom, bool isWater, bool blended, out int triangleCount) =>
            BuildSkirtMesh(source, submesh, yBottom, isWater, blended, Matrix4x4.identity, out triangleCount);

        /// <summary>
        /// Transform-aware overload: evaluates bounds, boundary edges (welded across all submeshes of
        /// <paramref name="source"/>), bottom rim, and downward extrusion in map space via <paramref name="localToMap"/>,
        /// then maps output vertices back into <paramref name="source"/>'s local space.
        /// </summary>
        internal static Mesh? BuildSkirtMesh(Mesh source, int submesh, float yBottom, bool isWater, bool blended, Matrix4x4 localToMap, out int triangleCount) =>
            BuildSkirtMesh(source, submesh, yBottom, isWater, blended, localToMap, out triangleCount, out _);

        internal static Mesh? BuildSkirtMesh(
            Mesh source, int submesh, float yBottom, bool isWater, bool blended, Matrix4x4 localToMap,
            out int triangleCount, out OpaqueSeal seal)
        {
            triangleCount = 0;
            seal = default;
            if (source == null || submesh < 0 || submesh >= source.subMeshCount) return null;
            if (Mathf.Abs(localToMap.determinant) < 1e-6f) return null;
            var tris = source.GetTriangles(submesh);
            if (tris == null || tris.Length < 3) return null;
            var srcVerts = source.vertices;
            if (srcVerts == null || srcVerts.Length == 0) return null;

            bool isIdentity = localToMap.isIdentity;
            Matrix4x4 mapToLocal = isIdentity ? Matrix4x4.identity : localToMap.inverse;
            Vector3[] mapVerts;
            if (isIdentity)
            {
                mapVerts = srcVerts;
            }
            else
            {
                mapVerts = new Vector3[srcVerts.Length];
                for (int i = 0; i < srcVerts.Length; i++) mapVerts[i] = localToMap.MultiplyPoint3x4(srcVerts[i]);
            }

            if (!TryComputeBounds(mapVerts, tris, out var subBounds)) return null;
            float minX = subBounds.min.x, maxX = subBounds.max.x;
            float minY = subBounds.min.y, maxY = subBounds.max.y;
            float minZ = subBounds.min.z, maxZ = subBounds.max.z;
            float height = maxY - minY;
            float width = Mathf.Max(maxX - minX, maxZ - minZ);
            if (!(width > 0f) || height < 0.01f * width) return null;

            // Count undirected boundary edges across ALL submeshes of this mesh in map space so shared seams between
            // upper and lower submeshes weld cleanly (count >= 2) and are never mistaken for open bottom rims.
            var edgeCount = new Dictionary<UndirectedEdge, int>(tris.Length);
            var edgeInfo = new Dictionary<UndirectedEdge, RimEdge>(tris.Length);
            int subMeshCount = source.subMeshCount;
            for (int sm = 0; sm < subMeshCount; sm++)
            {
                var smTris = sm == submesh ? tris : source.GetTriangles(sm);
                if (smTris == null || smTris.Length < 3) continue;
                bool record = sm == submesh;
                for (int i = 0; i + 2 < smTris.Length; i += 3)
                {
                    int i0 = smTris[i], i1 = smTris[i + 1], i2 = smTris[i + 2];
                    if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= mapVerts.Length || i1 >= mapVerts.Length || i2 >= mapVerts.Length) continue;
                    var q0 = new QuantizedPos(mapVerts[i0]);
                    var q1 = new QuantizedPos(mapVerts[i1]);
                    var q2 = new QuantizedPos(mapVerts[i2]);
                    CountEdge(edgeCount, edgeInfo, record, q0, q1, i0, i1, i2);
                    CountEdge(edgeCount, edgeInfo, record, q1, q2, i1, i2, i0);
                    CountEdge(edgeCount, edgeInfo, record, q2, q0, i2, i0, i1);
                }
            }

            float yThresh = minY + Mathf.Max(2f, 0.20f * height);
            float cx = 0.5f * (minX + maxX);
            float cz = 0.5f * (minZ + maxZ);
            var rim = new List<RimEdge>();
            var rimVertexDegree = new Dictionary<QuantizedPos, int>();
            int sectorMask = 0;
            float topOpenMinY = maxY;
            float rimMaxY = float.NegativeInfinity;
            foreach (var pair in edgeInfo)
            {
                if (!edgeCount.TryGetValue(pair.Key, out int cnt) || cnt != 1) continue;
                var e = pair.Value;
                var va = mapVerts[e.A];
                var vb = mapVerts[e.B];
                var vc = mapVerts[e.C];
                float dx = vb.x - va.x, dz = vb.z - va.z;
                float horizLen = Mathf.Sqrt(dx * dx + dz * dz);
                bool isRim = Mathf.Max(va.y, vb.y) <= yThresh
                    && vc.y > 0.5f * (va.y + vb.y) + 1e-3f
                    && horizLen >= 0.5f * Mathf.Abs(vb.y - va.y)
                    && horizLen >= 1e-3f;
                if (!isRim)
                {
                    float lo = Mathf.Min(va.y, vb.y);
                    if (lo < topOpenMinY) topOpenMinY = lo;
                    continue;
                }
                rim.Add(e);
                float hi = Mathf.Max(va.y, vb.y);
                if (hi > rimMaxY) rimMaxY = hi;
                rimVertexDegree[pair.Key.A] = rimVertexDegree.TryGetValue(pair.Key.A, out int da) ? da + 1 : 1;
                rimVertexDegree[pair.Key.B] = rimVertexDegree.TryGetValue(pair.Key.B, out int db) ? db + 1 : 1;
                float mx = 0.5f * (va.x + vb.x) - cx;
                float mz = 0.5f * (va.z + vb.z) - cz;
                float ang = Mathf.Atan2(mx, mz);
                int sec = Mathf.FloorToInt(((ang + Mathf.PI) / (2f * Mathf.PI)) * 16f) & 15;
                sectorMask |= 1 << sec;
            }
            if (rim.Count == 0) return null;

            var srcCols = source.colors32;
            bool hasCols = srcCols != null && srcCols.Length == srcVerts.Length;
            if (hasCols)
            {
                float alphaSum = 0f;
                for (int i = 0; i < rim.Count; i++)
                    alphaSum += (srcCols![rim[i].A].a + srcCols[rim[i].B].a) * (0.5f / 255f);
                float avgAlpha = alphaSum / rim.Count;
                if (!ShouldBuildForRimAlpha(blended, avgAlpha)) return null;
            }

            int sectorCount = 0;
            for (int s = 0; s < 16; s++) if ((sectorMask & (1 << s)) != 0) sectorCount++;
            bool addCap = sectorCount >= CapMinSectors;

            var srcNorms = source.normals;
            bool hasNorms = srcNorms != null && srcNorms.Length == srcVerts.Length;
            var srcTans = source.tangents;
            bool hasTans = srcTans != null && srcTans.Length == srcVerts.Length;
            var srcUv0 = source.uv;
            bool hasUv0 = srcUv0 != null && srcUv0.Length == srcVerts.Length;
            var srcUv1 = source.uv2;
            bool hasUv1 = srcUv1 != null && srcUv1.Length == srcVerts.Length;

            int vertPerEdge = 4;
            int totalVerts = rim.Count * vertPerEdge + (addCap ? 1 : 0);
            int totalIndices = rim.Count * (addCap ? 9 : 6);

            var outVerts = new Vector3[totalVerts];
            var outNorms = hasNorms ? new Vector3[totalVerts] : null;
            var outTans = hasTans ? new Vector4[totalVerts] : null;
            var outUv0 = hasUv0 ? new Vector2[totalVerts] : null;
            var outUv1 = hasUv1 ? new Vector2[totalVerts] : null;
            var outCols = hasCols ? new Color32[totalVerts] : null;
            var outIndices = new int[totalIndices];

            Vector2 avgUv0 = Vector2.zero, avgUv1 = Vector2.zero;
            Vector4 avgCol = Vector4.zero;
            int centerIndex = addCap ? totalVerts - 1 : -1;
            int ii = 0;

            for (int i = 0; i < rim.Count; i++)
            {
                var e = rim[i];
                var vaMap = mapVerts[e.A];
                var vbMap = mapVerts[e.B];
                var vcMap = mapVerts[e.C];
                float botY = Mathf.Min(yBottom, Mathf.Min(vaMap.y, vbMap.y) - 10f);
                var vaBotMap = new Vector3(vaMap.x, botY, vaMap.z);
                var vbBotMap = new Vector3(vbMap.x, botY, vbMap.z);
                var vaBot = isIdentity ? vaBotMap : mapToLocal.MultiplyPoint3x4(vaBotMap);
                var vbBot = isIdentity ? vbBotMap : mapToLocal.MultiplyPoint3x4(vbBotMap);

                int vBase = i * 4;
                // Vertices: 0=B (top), 1=A (top), 2=A_bot, 3=B_bot.
                outVerts[vBase] = srcVerts[e.B];
                outVerts[vBase + 1] = srcVerts[e.A];
                outVerts[vBase + 2] = vaBot;
                outVerts[vBase + 3] = vbBot;

                if (outNorms != null)
                {
                    outNorms[vBase] = srcNorms![e.B];
                    outNorms[vBase + 1] = srcNorms[e.A];
                    outNorms[vBase + 2] = srcNorms[e.A];
                    outNorms[vBase + 3] = srcNorms[e.B];
                }
                if (outTans != null)
                {
                    outTans[vBase] = srcTans![e.B];
                    outTans[vBase + 1] = srcTans[e.A];
                    outTans[vBase + 2] = srcTans[e.A];
                    outTans[vBase + 3] = srcTans[e.B];
                }
                if (outUv0 != null)
                {
                    var ua = srcUv0![e.A];
                    var ub = srcUv0[e.B];
                    Vector2 uaBot = ua, ubBot = ub;
                    if (isWater)
                    {
                        float dyTri = vcMap.y - 0.5f * (vaMap.y + vbMap.y);
                        if (dyTri > 1e-3f)
                        {
                            float dvPerY = Mathf.Clamp((srcUv0[e.C].y - 0.5f * (ua.y + ub.y)) / dyTri, -MaxWaterUvSlope, MaxWaterUvSlope);
                            uaBot.y = ua.y + dvPerY * (botY - vaMap.y);
                            ubBot.y = ub.y + dvPerY * (botY - vbMap.y);
                        }
                    }
                    outUv0[vBase] = ub;
                    outUv0[vBase + 1] = ua;
                    outUv0[vBase + 2] = uaBot;
                    outUv0[vBase + 3] = ubBot;
                    avgUv0 += (uaBot + ubBot) * 0.5f;
                }
                if (outUv1 != null)
                {
                    var ua = srcUv1![e.A];
                    var ub = srcUv1[e.B];
                    Vector2 uaBot = ua, ubBot = ub;
                    if (isWater)
                    {
                        float dyTri = vcMap.y - 0.5f * (vaMap.y + vbMap.y);
                        if (dyTri > 1e-3f)
                        {
                            float dvPerY = Mathf.Clamp((srcUv1[e.C].y - 0.5f * (ua.y + ub.y)) / dyTri, -MaxWaterUvSlope, MaxWaterUvSlope);
                            uaBot.y = ua.y + dvPerY * (botY - vaMap.y);
                            ubBot.y = ub.y + dvPerY * (botY - vbMap.y);
                        }
                    }
                    outUv1[vBase] = ub;
                    outUv1[vBase + 1] = ua;
                    outUv1[vBase + 2] = uaBot;
                    outUv1[vBase + 3] = ubBot;
                    avgUv1 += (uaBot + ubBot) * 0.5f;
                }
                if (outCols != null)
                {
                    var ca = srcCols![e.A];
                    var cb = srcCols[e.B];
                    // Keep the rim's exact colour at the top edge and fully solid alpha at the bottom so no clear leaks through.
                    var caBot = new Color32(ca.r, ca.g, ca.b, blended ? (byte)255 : ca.a);
                    var cbBot = new Color32(cb.r, cb.g, cb.b, blended ? (byte)255 : cb.a);
                    outCols[vBase] = cb;
                    outCols[vBase + 1] = ca;
                    outCols[vBase + 2] = caBot;
                    outCols[vBase + 3] = cbBot;
                    avgCol += new Vector4(caBot.r + cbBot.r, caBot.g + cbBot.g, caBot.b + cbBot.b, caBot.a + cbBot.a) * 0.5f;
                }

                // Quad (B, A, A_bot, B_bot): matches winding of parent triangle (A, B, C) across shared edge (A, B).
                outIndices[ii++] = vBase;
                outIndices[ii++] = vBase + 1;
                outIndices[ii++] = vBase + 2;
                outIndices[ii++] = vBase;
                outIndices[ii++] = vBase + 2;
                outIndices[ii++] = vBase + 3;
                if (addCap)
                {
                    outIndices[ii++] = vBase + 3;
                    outIndices[ii++] = vBase + 2;
                    outIndices[ii++] = centerIndex;
                }
            }

            if (addCap)
            {
                float inv = 1f / rim.Count;
                var centerMap = new Vector3(cx, yBottom, cz);
                outVerts[centerIndex] = isIdentity ? centerMap : mapToLocal.MultiplyPoint3x4(centerMap);
                if (outNorms != null)
                    outNorms[centerIndex] = isIdentity ? Vector3.up : mapToLocal.MultiplyVector(Vector3.up).normalized;
                if (outTans != null) outTans[centerIndex] = new Vector4(1f, 0f, 0f, 1f);
                if (outUv0 != null) outUv0[centerIndex] = avgUv0 * inv;
                if (outUv1 != null) outUv1[centerIndex] = avgUv1 * inv;
                if (outCols != null)
                {
                    var c = avgCol * inv;
                    outCols[centerIndex] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.x), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.y), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.z), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.w), 0, 255));
                }
            }

            var mesh = new Mesh { name = $"FFXU Skirt {source.name}#{submesh}" };
            if (totalVerts > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = outVerts;
            if (outNorms != null) mesh.normals = outNorms;
            if (outTans != null) mesh.tangents = outTans;
            if (outUv0 != null) mesh.uv = outUv0;
            if (outUv1 != null) mesh.uv2 = outUv1;
            if (outCols != null) mesh.colors32 = outCols;
            mesh.SetTriangles(outIndices, 0, true);
            if (!blended && addCap && sectorCount == 16 && topOpenMinY > rimMaxY + 1e-2f)
            {
                bool closedLoop = rimVertexDegree.Count > 0;
                foreach (var deg in rimVertexDegree.Values)
                    if (deg < 2) { closedLoop = false; break; }
                if (closedLoop)
                {
                    float minR2 = float.PositiveInfinity;
                    for (int i = 0; i < tris.Length; i++)
                    {
                        int vi = tris[i];
                        if (vi < 0 || vi >= mapVerts.Length) continue;
                        var v = mapVerts[vi];
                        if (v.y > topOpenMinY + 1e-3f) continue;
                        float dx = v.x - cx, dz = v.z - cz;
                        float r2 = dx * dx + dz * dz;
                        if (r2 < minR2) minR2 = r2;
                    }
                    if (float.IsFinite(minR2) && minR2 > 1f)
                        seal = new OpaqueSeal(null, cx, cz, Mathf.Sqrt(minR2), yBottom, topOpenMinY);
                }
            }

            mesh.RecalculateBounds();
            triangleCount = outIndices.Length / 3;
            return mesh;
        }

        private static void CountEdge(
            Dictionary<UndirectedEdge, int> counts,
            Dictionary<UndirectedEdge, RimEdge> info,
            bool record,
            QuantizedPos qa, QuantizedPos qb, int ia, int ib, int ic)
        {
            if (qa.Equals(qb)) return;
            var key = new UndirectedEdge(qa, qb);
            if (counts.TryGetValue(key, out int n)) counts[key] = n + 1;
            else counts[key] = 1;
            if (record && !info.ContainsKey(key)) info[key] = new RimEdge(ia, ib, ic);
        }

        private readonly struct SubmeshCandidate
        {
            public readonly ClassicLibrary.Part Part;
            public readonly int Submesh;
            public readonly Material Material;
            public readonly Matrix4x4 LocalToMap;
            public readonly bool Water;
            public readonly float MinY;
            public readonly float Width;
            public SubmeshCandidate(ClassicLibrary.Part part, int submesh, Material material, Matrix4x4 localToMap, bool water, float minY, float width)
            {
                Part = part; Submesh = submesh; Material = material; LocalToMap = localToMap;
                Water = water; MinY = minY; Width = width;
            }
        }

        /// <summary>
        /// Builds and attaches far-scenery skirts onto <paramref name="model"/> once per map instance.
        /// Skirt renderers start hidden (<see cref="Renderer.forceRenderingOff"/> = true) and are toggled by
        /// <see cref="ApplyVisibility"/> so <see cref="Cameras.CameraMode.Game"/> stays untouched.
        /// </summary>
        internal static int BuildForMap(ClassicLibrary.Instance model, string level)
        {
            if (model.SkirtsBuilt) return model.Skirts.Count;
            model.SkirtsBuilt = true;
            model.HorizonFallback = DefaultFallbackColour;

            var parts = model.Parts;
            if (parts.Count == 0) return 0;

            Matrix4x4 rootWorldToLocal = model.Root != null ? model.Root.transform.worldToLocalMatrix : Matrix4x4.identity;
            var partTransforms = new Matrix4x4[parts.Count];
            float far = 0f;
            float roomMinY = float.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null || p.Mesh == null) continue;
                var m = rootWorldToLocal * p.Renderer.transform.localToWorldMatrix;
                partTransforms[i] = m;
                var b = TransformBounds(p.Mesh.bounds, m);
                far = Mathf.Max(far, Mathf.Max(
                    Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)),
                    Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z))));
                if (b.min.y < roomMinY) roomMinY = b.min.y;
            }
            float roomWidth = 2f * far;
            if (!(roomWidth > 0f)) return 0;
            if (!float.IsFinite(roomMinY)) roomMinY = 0f;

            // Find the lowest wide centered perimeter shell across the room so an unmarked upper dome resting on a
            // lower cylinder (such as S.S. Liki slik11) is not extruded down through the lower scenery.
            float lowestWideShellMinY = float.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null || p.Mesh == null) continue;
                var b = TransformBounds(p.Mesh.bounds, partTransforms[i]);
                if (IsWideCenteredVerticalShell(b, roomWidth) && b.min.y < lowestWideShellMinY)
                    lowestWideShellMinY = b.min.y;
            }

            // Collect per-submesh candidates in true map space, separated into non-water and water groups.
            var candidates = new List<SubmeshCandidate>();
            float minYNonWater = float.PositiveInfinity, maxWNonWater = 0f;
            float minYWater = float.PositiveInfinity, maxWWater = 0f;

            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null || p.Mesh == null) continue;
                var localToMap = partTransforms[i];
                if (Mathf.Abs(localToMap.determinant) < 1e-6f) continue;

                var mats = p.Renderer.sharedMaterials;
                int subCount = Mathf.Min(p.Mesh.subMeshCount, mats.Length);
                if (subCount <= 0) continue;

                bool farBg = p.Meta.DobjKind == 1;
                // Quick whole-mesh reject before reading vertices/triangles.
                var wholeBounds = TransformBounds(p.Mesh.bounds, localToMap);
                float wholeW = Mathf.Max(wholeBounds.size.x, wholeBounds.size.z);
                if (farBg)
                {
                    if (wholeW < 0.25f * roomWidth || wholeW < MinFarWidth) continue;
                }
                else
                {
                    bool anyMat = false;
                    for (int m = 0; m < subCount; m++)
                        if (MaterialIsWater(mats[m]) || MaterialIsUvScrolled(mats[m])) { anyMat = true; break; }
                    if (!anyMat || wholeW < 0.65f * roomWidth || wholeW < MinUnmarkedWidth) continue;
                }

                Vector3[]? mapVerts = null;
                for (int sub = 0; sub < subCount; sub++)
                {
                    var mat = mats[sub];
                    if (mat == null) continue;
                    bool subWater = MaterialIsWater(mat);
                    bool subUv = MaterialIsUvScrolled(mat);
                    Bounds subBounds;
                    if (subCount == 1)
                    {
                        subBounds = wholeBounds;
                    }
                    else
                    {
                        if (mapVerts == null)
                        {
                            var sv = p.Mesh.vertices;
                            if (localToMap.isIdentity) mapVerts = sv;
                            else
                            {
                                mapVerts = new Vector3[sv.Length];
                                for (int vi = 0; vi < sv.Length; vi++) mapVerts[vi] = localToMap.MultiplyPoint3x4(sv[vi]);
                            }
                        }
                        var tris = p.Mesh.GetTriangles(sub);
                        if (tris == null || tris.Length < 3 || !TryComputeBounds(mapVerts, tris, out subBounds)) continue;
                    }

                    if (!IsFarShellCandidate(farBg, subUv, subWater, subBounds, roomWidth)) continue;
                    if (IsAboveLowerPerimeterShell(farBg, subWater, subBounds.min.y, lowestWideShellMinY, roomWidth)) continue;

                    float w = Mathf.Max(subBounds.size.x, subBounds.size.z);
                    candidates.Add(new SubmeshCandidate(p, sub, mat, localToMap, subWater, subBounds.min.y, w));
                    if (subWater)
                    {
                        if (subBounds.min.y < minYWater) minYWater = subBounds.min.y;
                        if (w > maxWWater) maxWWater = w;
                    }
                    else
                    {
                        if (subBounds.min.y < minYNonWater) minYNonWater = subBounds.min.y;
                        if (w > maxWNonWater) maxWNonWater = w;
                    }
                }
            }

            int totalTris = 0;
            OpaqueSeal bestSeal = default;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                float grpMinY = c.Water ? minYWater : minYNonWater;
                float grpMaxW = c.Water ? maxWWater : maxWNonWater;
                if (!IsLowestInGroup(c.MinY, grpMinY, grpMaxW)) continue;

                float yBot = SkirtBottomY(c.MinY, roomMinY, c.Width);
                bool blended = MaterialIsBlended(c.Material);
                var skirtMesh = BuildSkirtMesh(c.Part.Mesh, c.Submesh, yBot, c.Water, blended, c.LocalToMap, out int tris, out var subSeal);
                if (skirtMesh == null || tris == 0) continue;

                var go = new GameObject($"FFXU Skirt {c.Part.Renderer.name}#{c.Submesh}");
                go.layer = c.Part.Renderer.gameObject.layer;
                go.transform.SetParent(c.Part.Renderer.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = skirtMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = c.Material;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.forceRenderingOff = true;

                if (subSeal.Valid && !c.Water && MaterialWritesOpaqueDepth(c.Material)
                    && (!bestSeal.Valid || subSeal.InnerRadius > bestSeal.InnerRadius))
                {
                    bestSeal = new OpaqueSeal(c.Part.Renderer, subSeal.CenterX, subSeal.CenterZ, subSeal.InnerRadius, subSeal.BottomY, subSeal.TopY);
                }

                model.Skirts.Add(mr);
                model.SkirtMeshes.Add(skirtMesh);
                totalTris += tris;
            }
            model.HorizonSeal = bestSeal;

            if (model.Skirts.Count > 0)
                Debug.Log($"ffx: clear-gaps: {level}: {model.Skirts.Count} far-scenery skirt(s), {totalTris} tris");
            return model.Skirts.Count;
        }

        /// <summary>Shows or hides all far-scenery skirt renderers on <paramref name="skirts"/> without touching <c>enabled</c>.</summary>
        internal static void ApplyVisibility(IReadOnlyList<Renderer> skirts, bool visible)
        {
            bool off = !visible;
            for (int i = 0; i < skirts.Count; i++)
                if (skirts[i] != null) skirts[i].forceRenderingOff = off;
        }
    }
}
