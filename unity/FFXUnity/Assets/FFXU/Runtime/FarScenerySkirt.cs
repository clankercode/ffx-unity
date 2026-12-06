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

        /// <summary>
        /// Builds a downward skirt mesh in <paramref name="source"/>'s local space from the open bottom-rim boundary
        /// edges of <paramref name="submesh"/>. Returns null if no valid bottom rim is found or if a blended rim
        /// already fades out below <see cref="MinBlendedRimAlpha"/>.
        /// </summary>
        internal static Mesh? BuildSkirtMesh(Mesh source, int submesh, float yBottom, bool isWater, bool blended, out int triangleCount)
        {
            triangleCount = 0;
            if (source == null || submesh < 0 || submesh >= source.subMeshCount) return null;
            var tris = source.GetTriangles(submesh);
            if (tris == null || tris.Length < 3) return null;
            var srcVerts = source.vertices;
            if (srcVerts == null || srcVerts.Length == 0) return null;

            // Compute submesh bounds from referenced vertices only.
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < tris.Length; i++)
            {
                int vi = tris[i];
                if (vi < 0 || vi >= srcVerts.Length) continue;
                var v = srcVerts[vi];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.y > maxY) maxY = v.y;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
            }
            if (!float.IsFinite(minY)) return null;
            float height = maxY - minY;
            float width = Mathf.Max(maxX - minX, maxZ - minZ);
            if (!(width > 0f) || height < 0.01f * width) return null;

            // Count undirected boundary edges using quantized positions so split UV-seam vertices weld cleanly.
            var edgeCount = new Dictionary<UndirectedEdge, int>(tris.Length);
            var edgeInfo = new Dictionary<UndirectedEdge, RimEdge>(tris.Length);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= srcVerts.Length || i1 >= srcVerts.Length || i2 >= srcVerts.Length) continue;
                var q0 = new QuantizedPos(srcVerts[i0]);
                var q1 = new QuantizedPos(srcVerts[i1]);
                var q2 = new QuantizedPos(srcVerts[i2]);
                CountEdge(edgeCount, edgeInfo, q0, q1, i0, i1, i2);
                CountEdge(edgeCount, edgeInfo, q1, q2, i1, i2, i0);
                CountEdge(edgeCount, edgeInfo, q2, q0, i2, i0, i1);
            }

            float yThresh = minY + Mathf.Max(2f, 0.20f * height);
            float cx = 0.5f * (minX + maxX);
            float cz = 0.5f * (minZ + maxZ);
            var rim = new List<RimEdge>();
            int sectorMask = 0;
            foreach (var pair in edgeCount)
            {
                if (pair.Value != 1) continue;
                var e = edgeInfo[pair.Key];
                var va = srcVerts[e.A];
                var vb = srcVerts[e.B];
                var vc = srcVerts[e.C];
                if (Mathf.Max(va.y, vb.y) > yThresh) continue;
                float midY = 0.5f * (va.y + vb.y);
                if (vc.y <= midY + 1e-3f) continue; // triangle must sit above the bottom rim
                float dx = vb.x - va.x, dz = vb.z - va.z;
                float horizLen = Mathf.Sqrt(dx * dx + dz * dz);
                if (horizLen < 0.5f * Mathf.Abs(vb.y - va.y) || horizLen < 1e-3f) continue;
                rim.Add(e);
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
                var va = srcVerts[e.A];
                var vb = srcVerts[e.B];
                var vc = srcVerts[e.C];
                float botY = Mathf.Min(yBottom, Mathf.Min(va.y, vb.y) - 10f);
                var vaBot = new Vector3(va.x, botY, va.z);
                var vbBot = new Vector3(vb.x, botY, vb.z);

                int vBase = i * 4;
                // Vertices: 0=B (top), 1=A (top), 2=A_bot, 3=B_bot.
                outVerts[vBase] = vb;
                outVerts[vBase + 1] = va;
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
                        float dyTri = vc.y - 0.5f * (va.y + vb.y);
                        if (dyTri > 1e-3f)
                        {
                            float dvPerY = Mathf.Clamp((srcUv0[e.C].y - 0.5f * (ua.y + ub.y)) / dyTri, -MaxWaterUvSlope, MaxWaterUvSlope);
                            uaBot.y = ua.y + dvPerY * (botY - va.y);
                            ubBot.y = ub.y + dvPerY * (botY - vb.y);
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
                        float dyTri = vc.y - 0.5f * (va.y + vb.y);
                        if (dyTri > 1e-3f)
                        {
                            float dvPerY = Mathf.Clamp((srcUv1[e.C].y - 0.5f * (ua.y + ub.y)) / dyTri, -MaxWaterUvSlope, MaxWaterUvSlope);
                            uaBot.y = ua.y + dvPerY * (botY - va.y);
                            ubBot.y = ub.y + dvPerY * (botY - vb.y);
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
                outVerts[centerIndex] = new Vector3(cx, yBottom, cz);
                if (outNorms != null) outNorms[centerIndex] = Vector3.up;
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
            mesh.RecalculateBounds();
            triangleCount = outIndices.Length / 3;
            return mesh;
        }

        private static void CountEdge(
            Dictionary<UndirectedEdge, int> counts,
            Dictionary<UndirectedEdge, RimEdge> info,
            QuantizedPos qa, QuantizedPos qb, int ia, int ib, int ic)
        {
            if (qa.Equals(qb)) return;
            var key = new UndirectedEdge(qa, qb);
            if (counts.TryGetValue(key, out int n)) counts[key] = n + 1;
            else { counts[key] = 1; info[key] = new RimEdge(ia, ib, ic); }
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

            float roomWidth = SkyToggle.RoomWidth(parts);
            if (!(roomWidth > 0f)) return 0;

            float roomMinY = float.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                var mesh = parts[i].Mesh;
                if (mesh != null && mesh.bounds.min.y < roomMinY) roomMinY = mesh.bounds.min.y;
            }
            if (!float.IsFinite(roomMinY)) roomMinY = 0f;

            // Collect candidate parts separated into non-water and water groups.
            var candidates = new List<(ClassicLibrary.Part Part, bool Water, float MinY, float Width)>();
            float minYNonWater = float.PositiveInfinity, maxWNonWater = 0f;
            float minYWater = float.PositiveInfinity, maxWWater = 0f;

            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null || p.Mesh == null) continue;
                var mats = p.Renderer.sharedMaterials;
                bool water = false, uv = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (MaterialIsWater(mats[m])) water = true;
                    if (MaterialIsUvScrolled(mats[m])) uv = true;
                }
                var b = p.Mesh.bounds;
                if (!IsFarShellCandidate(p.Meta.DobjKind == 1, uv, water, b, roomWidth)) continue;
                float w = Mathf.Max(b.size.x, b.size.z);
                candidates.Add((p, water, b.min.y, w));
                if (water)
                {
                    if (b.min.y < minYWater) minYWater = b.min.y;
                    if (w > maxWWater) maxWWater = w;
                }
                else
                {
                    if (b.min.y < minYNonWater) minYNonWater = b.min.y;
                    if (w > maxWNonWater) maxWNonWater = w;
                }
            }

            int totalTris = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                float grpMinY = c.Water ? minYWater : minYNonWater;
                float grpMaxW = c.Water ? maxWWater : maxWNonWater;
                if (!IsLowestInGroup(c.MinY, grpMinY, grpMaxW)) continue;

                var mats = c.Part.Renderer.sharedMaterials;
                float yBot = SkirtBottomY(c.MinY, roomMinY, c.Width);
                int subCount = Mathf.Min(c.Part.Mesh.subMeshCount, mats.Length);
                for (int sub = 0; sub < subCount; sub++)
                {
                    var mat = mats[sub];
                    if (mat == null) continue;
                    bool subWater = MaterialIsWater(mat);
                    bool blended = MaterialIsBlended(mat);
                    var skirtMesh = BuildSkirtMesh(c.Part.Mesh, sub, yBot, subWater, blended, out int tris);
                    if (skirtMesh == null || tris == 0) continue;

                    var go = new GameObject($"FFXU Skirt {c.Part.Renderer.name}#{sub}");
                    go.layer = c.Part.Renderer.gameObject.layer;
                    go.transform.SetParent(c.Part.Renderer.transform, false);
                    var mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = skirtMesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.forceRenderingOff = true;

                    model.Skirts.Add(mr);
                    model.SkirtMeshes.Add(skirtMesh);
                    totalTris += tris;
                }
            }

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
