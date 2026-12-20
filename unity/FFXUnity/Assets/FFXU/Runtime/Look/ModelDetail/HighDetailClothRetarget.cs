// FFXU (lane B158, hd-faces): live PS2 cloth transfer from low-poly c00x actors onto swapped
// high-detail c10x field models (direct barycentric cloth-to-cloth transfer + bone-local
// displacement transfer for hair cloth that exists only on c00x, e.g. Wakka c005->c105).
// Pure C# implementation (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Hair;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    /// <summary>
    /// Cached cloth-retargeting tables between one low-poly <c>c00x</c> model and its swapped high-poly
    /// <c>c10x</c> counterpart. Built once per model pair from GLB bind-pose geometry; zero per-frame allocations.
    /// </summary>
    internal sealed class ClothRetargetMap
    {
        internal readonly struct TriBind
        {
            public readonly int A, B, C;
            public readonly float U, V, W, H;

            public TriBind(int a, int b, int c, float u, float v, float w, float h)
            {
                A = a; B = b; C = c; U = u; V = v; W = w; H = h;
            }
        }

        internal sealed class SurfaceTransfer
        {
            public readonly ClothView.Surface HighSurface;
            public readonly ClothView.Surface LowSurface;
            public readonly TriBind[] Binds;
            /// <summary>
            /// Lane B247: per slot, how much the surface's own pin holds it (null: nothing). The low-poly cloth is sewn to
            /// the body elsewhere than the high-detail one; without this the garment left its own pins.
            /// </summary>
            public float[]? Hold;

            public SurfaceTransfer(ClothView.Surface highSurface, ClothView.Surface lowSurface, TriBind[] binds)
            {
                HighSurface = highSurface;
                LowSurface = lowSurface;
                Binds = binds;
            }
        }

        internal sealed class DisplacementSegment
        {
            public readonly ClothView.Surface LowSurface;
            public readonly int SlotOffset;
            public readonly int ClusterIndex;
            /// <summary>Bind-pose positions of each low cloth slot in Unity space local to <see cref="DisplacementGroup.LowBoneElement"/>.</summary>
            public readonly Vector3[] RestInBoneUnity;
            /// <summary>Bind-pose positions in glTF space (used once at mesh-clone time to bind high vertices).</summary>
            public readonly Vector3[] RestGltf;
            /// <summary>Per-slot tip emphasis weights in [0.1, 1.0] so active moving tips drive the cluster mean.</summary>
            public readonly float[] SlotWeights;
            public readonly float MinY;
            public readonly float MaxY;
            public readonly Vector3 BoundsMin;
            public readonly Vector3 BoundsMax;

            public DisplacementSegment(
                ClothView.Surface lowSurface,
                int slotOffset,
                int clusterIndex,
                Vector3[] restInBoneUnity,
                Vector3[] restGltf,
                float[] slotWeights,
                float minY,
                float maxY,
                Vector3 boundsMin,
                Vector3 boundsMax)
            {
                LowSurface = lowSurface;
                SlotOffset = slotOffset;
                ClusterIndex = clusterIndex;
                RestInBoneUnity = restInBoneUnity;
                RestGltf = restGltf;
                SlotWeights = slotWeights;
                MinY = minY;
                MaxY = maxY;
                BoundsMin = boundsMin;
                BoundsMax = boundsMax;
            }
        }

        /// <summary>
        /// Lane B185: one spatially-coherent cluster of overlapping unclaimed low cloth segments on the same bone
        /// (e.g. Wakka's upright pompadour as cluster 0 and back nape as cluster 1, separated by the rigid bandana).
        /// Every vertex in the cluster reads the same smooth atlas slot weighted by a C1 monotonic root-to-tip
        /// cantilever mask, eliminating Voronoi card tearing and bottom-front jelly wobble for the whole class.
        /// </summary>
        internal sealed class DisplacementCluster
        {
            public readonly int SlotIndex;
            public readonly int[] SegmentIndices;
            public readonly Vector3 BoundsMin;
            public readonly Vector3 BoundsMax;
            /// <summary>True when the cluster grows upward away from its dominant bone (e.g. Wakka pompadour); false for hanging hair/bangs.</summary>
            public readonly bool IsUpright;
            /// <summary>glTF Y of the anchored root boundary (bandana/scalp; -Y is up).</summary>
            public readonly float RootY;
            /// <summary>glTF Y of the farthest free tips on the target high-detail hair (-Y is up).</summary>
            public readonly float TipY;
            /// <summary>Unit growth direction (root -> tip) in <see cref="DisplacementGroup.LowBoneElement"/> Unity space.</summary>
            public readonly Vector3 GrowthDirInBoneUnity;
            /// <summary>Soft amplitude cap in game units (tighter for stiff upright hair tufts than hanging strands).</summary>
            public readonly float MaxDisplacement;
            /// <summary>Max inward compression toward the root/head along the growth axis (prevents hair collapsing into skull/bandana).</summary>
            public readonly float MaxCompression;

            public DisplacementCluster(
                int slotIndex,
                int[] segmentIndices,
                Vector3 boundsMin,
                Vector3 boundsMax,
                bool isUpright,
                float rootY,
                float tipY,
                Vector3 growthDirInBoneUnity,
                float maxDisplacement,
                float maxCompression)
            {
                SlotIndex = slotIndex;
                SegmentIndices = segmentIndices;
                BoundsMin = boundsMin;
                BoundsMax = boundsMax;
                IsUpright = isUpright;
                RootY = rootY;
                TipY = tipY;
                GrowthDirInBoneUnity = growthDirInBoneUnity;
                MaxDisplacement = maxDisplacement;
                MaxCompression = maxCompression;
            }
        }

        internal sealed class DisplacementGroup
        {
            public readonly int LowBoneElement;
            public readonly int HighBoneElement;
            public readonly DisplacementSegment[] Segments;
            public readonly DisplacementCluster[] Clusters;
            public readonly int TotalSlots;

            public DisplacementGroup(
                int lowBone,
                int highBone,
                DisplacementSegment[] segments,
                DisplacementCluster[] clusters)
            {
                LowBoneElement = lowBone;
                HighBoneElement = highBone;
                Segments = segments;
                Clusters = clusters;
                TotalSlots = clusters.Length;
            }
        }

        public readonly string LowModel, HighModel;
        /// <summary>(highModelId, highPiece, highCount) -> barycentric transfer from a matching c00x cloth segment.</summary>
        public readonly Dictionary<(int Model, int Piece, int Count), SurfaceTransfer> Surfaces = new();
        /// <summary>(highMeshIndex, highPrimitiveIndex) -> displacement group driving a non-cloth high submesh (e.g. Wakka hair).</summary>
        public readonly Dictionary<(int Mesh, int Primitive), DisplacementGroup> DisplacementTargets = new();
        public int MatchedClothSurfaces => Surfaces.Count;
        public int DisplacementTargetCount => DisplacementTargets.Count;

        public ClothRetargetMap(string lowModel, string highModel)
        {
            LowModel = lowModel;
            HighModel = highModel;
        }

        public bool TryGetSurface(ClothView.Surface highSurface, out SurfaceTransfer transfer) =>
            Surfaces.TryGetValue((highSurface.Model, highSurface.Piece, highSurface.Count), out transfer!);

        public bool TryGetDisplacementTarget(int meshIndex, int primitiveIndex, out DisplacementGroup group) =>
            DisplacementTargets.TryGetValue((meshIndex, primitiveIndex), out group!);
    }

    internal static class HighDetailClothRetarget
    {
        private sealed class ClothPrim
        {
            public readonly int MeshIndex, PrimIndex;
            public readonly ClothView.Surface Surface;
            public readonly Vector3[] Positions; // glTF space
            public readonly int[] ClothSlots;    // per-vertex slot in [0, Surface.Count), -1 if invalid
            public readonly int[] Indices;       // triangle indices into Positions
            public readonly int DominantBone;    // SkeletonNode element id (-1 if none)
            public readonly float DominantWeight;
            /// <summary>Per-vertex colour red (0..1; about 0.1 marks a pin): null when the file has none.</summary>
            public float[]? PinRed;
            public readonly Vector3 BoundsMin, BoundsMax;

            public ClothPrim(
                int meshIndex,
                int primIndex,
                ClothView.Surface surface,
                Vector3[] positions,
                int[] clothSlots,
                int[] indices,
                int domBone,
                float domWeight)
            {
                MeshIndex = meshIndex;
                PrimIndex = primIndex;
                Surface = surface;
                Positions = positions;
                ClothSlots = clothSlots;
                Indices = indices;
                DominantBone = domBone;
                DominantWeight = domWeight;

                Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 p = positions[i];
                    if (p.x < mn.x) mn.x = p.x; if (p.x > mx.x) mx.x = p.x;
                    if (p.y < mn.y) mn.y = p.y; if (p.y > mx.y) mx.y = p.y;
                    if (p.z < mn.z) mn.z = p.z; if (p.z > mx.z) mx.z = p.z;
                }
                BoundsMin = mn;
                BoundsMax = mx;
            }
        }

        private sealed class RigidPrim
        {
            public readonly int MeshIndex, PrimIndex;
            public readonly Vector3[] Positions;
            public readonly int DominantBone;
            public readonly float DominantWeight;
            public readonly Vector3 BoundsMin, BoundsMax;

            public RigidPrim(int meshIndex, int primIndex, Vector3[] positions, int domBone, float domWeight)
            {
                MeshIndex = meshIndex;
                PrimIndex = primIndex;
                Positions = positions;
                DominantBone = domBone;
                DominantWeight = domWeight;
                Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 p = positions[i];
                    if (p.x < mn.x) mn.x = p.x; if (p.x > mx.x) mx.x = p.x;
                    if (p.y < mn.y) mn.y = p.y; if (p.y > mx.y) mx.y = p.y;
                    if (p.z < mn.z) mn.z = p.z; if (p.z > mx.z) mx.z = p.z;
                }
                BoundsMin = mn;
                BoundsMax = mx;
            }
        }

        private static readonly Dictionary<(string Low, string High), ClothRetargetMap?> Cache = new();

        internal static void ClearCache() => Cache.Clear();

        /// <summary>
        /// Builds (and caches) a cloth transfer map from <paramref name="lowGlbPath"/> to <paramref name="highGlbPath"/>.
        /// </summary>
        internal static ClothRetargetMap? GetOrBuild(
            string lowModel,
            string lowGlbPath,
            string highModel,
            string highGlbPath,
            SkeletonRetargetMap? skeletonMap)
        {
            var key = (lowModel, highModel);
            if (Cache.TryGetValue(key, out var cached)) return cached;

            try
            {
                var map = Build(lowModel, lowGlbPath, highModel, highGlbPath, skeletonMap);
                Debug.Log(
                    $"ffx model-detail: cloth retarget {lowModel}->{highModel}: " +
                    $"surfaces={map.MatchedClothSurfaces}, displacement_targets={map.DisplacementTargetCount}");
                Cache[key] = map;
                return map;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx model-detail: cloth retarget {lowModel}->{highModel} failed: {e.Message}");
                Cache[key] = null;
                return null;
            }
        }

        /// <summary>
        /// Evaluates a single high cloth vertex from three live low-cloth world positions and weights in Unity field space.
        /// </summary>
        internal static void EvalTriangle(
            Vector3 qa, Vector3 qb, Vector3 qc,
            float wa, float wb, float wc,
            in ClothRetargetMap.TriBind bind,
            out Vector3 q, out float w)
        {
            w = Mathf.Clamp01(bind.U * wa + bind.V * wb + bind.W * wc);
            q = bind.U * qa + bind.V * qb + bind.W * qc;
            if (Mathf.Abs(bind.H) > 1e-5f)
            {
                Vector3 cross = Vector3.Cross(qb - qa, qc - qa);
                float lenSq = cross.sqrMagnitude;
                if (lenSq > 1e-6f)
                    q += cross * (bind.H / Mathf.Sqrt(lenSq));
            }
        }

        /// <summary>
        /// Projects point <paramref name="p"/> onto triangle (<paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>)
        /// returning clamped barycentric coordinates and squared distance.
        /// </summary>
        internal static float ClosestPointOnTriangle(
            Vector3 p, Vector3 a, Vector3 b, Vector3 c,
            out float u, out float v, out float w)
        {
            // Christer Ericson, Real-Time Collision Detection (Voronoi region projection).
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { u = 1f; v = 0f; w = 0f; return (p - a).sqrMagnitude; }

            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { u = 0f; v = 1f; w = 0f; return (p - b).sqrMagnitude; }

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float denom = d1 - d3;
                v = denom > 1e-12f ? d1 / denom : 0f;
                u = 1f - v; w = 0f;
                return (p - (a + v * ab)).sqrMagnitude;
            }

            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { u = 0f; v = 0f; w = 1f; return (p - c).sqrMagnitude; }

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float denom = d2 - d6;
                w = denom > 1e-12f ? d2 / denom : 0f;
                u = 1f - w; v = 0f;
                return (p - (a + w * ac)).sqrMagnitude;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float denom = (d4 - d3) + (d5 - d6);
                w = denom > 1e-12f ? (d4 - d3) / denom : 0f;
                u = 0f; v = 1f - w;
                return (p - (b + w * (c - b))).sqrMagnitude;
            }

            float sum = va + vb + vc;
            float inv = sum > 1e-12f ? 1f / sum : 0f;
            v = vb * inv;
            w = vc * inv;
            u = 1f - v - w;
            return (p - (a + v * ab + w * ac)).sqrMagnitude;
        }

        /// <summary>
        /// Writes <c>TEXCOORD_2</c> (<c>(lowClothSlot, maskWeight)</c>) onto displacement-target submeshes of a
        /// cloned swapped high-detail <paramref name="mesh"/>, preserving existing cloth UVs on all other submeshes.
        /// Lane B246: the synchronous form of <see cref="DisplacementUvs"/>, over the mesh's arrays.
        /// </summary>
        internal static bool ApplyDisplacementUvs(
            Mesh mesh,
            int meshIndex,
            int[] primitiveIndices,
            ClothRetargetMap map)
        {
            if (mesh == null || primitiveIndices == null || map.DisplacementTargets.Count == 0)
                return false;
            int subCount = Math.Min(mesh.subMeshCount, primitiveIndices.Length);
            var triangles = new int[subCount][];
            for (int s = 0; s < subCount; s++) triangles[s] = mesh.GetTriangles(s);
            var existing = new List<Vector4>(mesh.vertexCount);
            mesh.GetUVs(2, existing);
            var uv2 = DisplacementUvs(mesh.vertices, mesh.boneWeights, mesh.bindposes, triangles, meshIndex,
                primitiveIndices, map, existing.Count == mesh.vertexCount ? existing.ToArray() : null);
            if (uv2 == null) return false;
            mesh.SetUVs(2, uv2);
            return true;
        }

        /// <summary>
        /// Lane B246, worker: <see cref="ApplyDisplacementUvs"/> over arrays already read (<paramref name="triangles"/>
        /// has one entry per submesh of the mesh). Returns UV2, two components a vertex (<c>(slot, mask)</c>), or
        /// null when the mesh has no displacement target here.
        /// </summary>
        internal static Vector2[]? DisplacementUvs(
            Vector3[] verts,
            BoneWeight[]? boneWeights,
            Matrix4x4[] binds,
            int[][] triangles,
            int meshIndex,
            int[] primitiveIndices,
            ClothRetargetMap map,
            Vector4[]? existingUv2)
        {
            if (primitiveIndices == null || map.DisplacementTargets.Count == 0 || triangles.Length == 0)
                return null;

            var targetSubmeshes = new HashSet<int>();
            int subCount = Math.Min(triangles.Length, primitiveIndices.Length);
            for (int s = 0; s < subCount; s++)
            {
                if (map.TryGetDisplacementTarget(meshIndex, primitiveIndices[s], out _))
                    targetSubmeshes.Add(s);
            }
            if (targetSubmeshes.Count == 0) return null;

            int vCount = verts.Length;
            if (vCount == 0) return null;
            bool hasWeights = boneWeights != null && boneWeights.Length == vCount;

            var uv2 = new Vector2[vCount];
            if (existingUv2 != null && existingUv2.Length == vCount)
                for (int i = 0; i < vCount; i++) uv2[i] = new Vector2(existingUv2[i].x, existingUv2[i].y);

            var visited = new HashSet<int>();
            var boneAccum = new Dictionary<int, float>(8);
            var pinCache = new Dictionary<int, float[]>(2);
            for (int s = 0; s < subCount; s++)
            {
                if (!map.TryGetDisplacementTarget(meshIndex, primitiveIndices[s], out var group)
                    || group.Clusters.Length == 0)
                    continue;

                var tris = triangles[s];
                int domUnityBone = -1;
                if (hasWeights)
                {
                    boneAccum.Clear();
                    for (int ti = 0; ti < tris.Length; ti++)
                    {
                        int vi = tris[ti];
                        if ((uint)vi >= (uint)vCount) continue;
                        var bw = boneWeights![vi];
                        if (bw.weight0 > 0f) AccumBone(boneAccum, bw.boneIndex0, bw.weight0);
                        if (bw.weight1 > 0f) AccumBone(boneAccum, bw.boneIndex1, bw.weight1);
                        if (bw.weight2 > 0f) AccumBone(boneAccum, bw.boneIndex2, bw.weight2);
                        if (bw.weight3 > 0f) AccumBone(boneAccum, bw.boneIndex3, bw.weight3);
                    }
                    float bestW = 0f;
                    foreach (var kv in boneAccum)
                    {
                        if (kv.Value > bestW) { bestW = kv.Value; domUnityBone = kv.Key; }
                    }
                }

                // Lane B198: geodesic scalp-root pin mask ensures hair vertices welded to the opaque head/scalp
                // (e.g. Rikku c107 prim 13 hairline, Wakka c105 scalp seam) stay strictly at 0 while tips keep full sway.
                float[]? rootPinFactors = null;
                if (domUnityBone >= 0 && !pinCache.TryGetValue(domUnityBone, out rootPinFactors))
                {
                    rootPinFactors = PartyHairMeshPrep.ComputeDisplacementRootPinFactors(
                        verts, hasWeights ? boneWeights : Array.Empty<BoneWeight>(), binds, triangles, domUnityBone, targetSubmeshes);
                    pinCache[domUnityBone] = rootPinFactors;
                }

                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !visited.Add(vi)) continue;

                    // Keep stray non-head vertices (e.g. chest strap or face/brow verts in the same submesh) strictly anchored.
                    if (hasWeights && domUnityBone >= 0 && BoneWeightFor(boneWeights![vi], domUnityBone) < 0.5f)
                    {
                        uv2[vi] = Vector2.zero;
                        continue;
                    }

                    // Convert Unity mesh vertex back to glTF bind space (undo glTFast MirrorX).
                    Vector3 vp = verts[vi];
                    Vector3 pGltf = new Vector3(-vp.x, vp.y, vp.z);

                    int bestSlot = 0;
                    float bestMask = 0f;
                    for (int ci = 0; ci < group.Clusters.Length; ci++)
                    {
                        var cluster = group.Clusters[ci];
                        float m = ComputeDisplacementMask(
                            pGltf,
                            cluster.BoundsMin,
                            cluster.BoundsMax,
                            cluster.IsUpright,
                            cluster.RootY,
                            cluster.TipY);
                        if (m > bestMask)
                        {
                            bestMask = m;
                            bestSlot = cluster.SlotIndex;
                        }
                    }
                    if (rootPinFactors != null)
                        bestMask *= rootPinFactors[vi];
                    uv2[vi] = new Vector2(bestSlot, bestMask);
                }
            }

            return uv2;
        }

        /// <summary>
        /// Lane B185: monotonic, C1-smooth quadratic cantilever weight for one displacement cluster in glTF space
        /// (<c>-Y</c> is up). Strictly 0 at and past the anchored root boundary (bandana/scalp) so hair roots never
        /// wobble like jelly, ramping smoothly as <c>t^2</c> to 1 at the free hair tips (even when high-detail tips
        /// extend further than the low-poly cloth segment), gated laterally so unrelated geometry stays anchored.
        /// </summary>
        internal static float ComputeDisplacementMask(
            Vector3 pGltf,
            Vector3 clusterMin,
            Vector3 clusterMax,
            bool isUpright,
            float rootY,
            float tipY)
        {
            // Lateral XZ distance outside the cluster's horizontal footprint (never attenuates tall upright/long hanging tips).
            float dx = pGltf.x < clusterMin.x ? clusterMin.x - pGltf.x : (pGltf.x > clusterMax.x ? pGltf.x - clusterMax.x : 0f);
            float dz = pGltf.z < clusterMin.z ? clusterMin.z - pGltf.z : (pGltf.z > clusterMax.z ? pGltf.z - clusterMax.z : 0f);
            float lateralDist = Mathf.Sqrt(dx * dx + dz * dz);
            float lateralMask = 1f - SmoothStep(0.35f, 1.05f, lateralDist);
            if (lateralMask <= 0f) return 0f;

            float t;
            if (isUpright)
            {
                // Upright hair (e.g. Wakka pompadour): anchored at rootY (bottom/bandana), grows toward -Y (tipY < rootY).
                if (pGltf.y >= rootY) return 0f;
                float span = Mathf.Max(rootY - tipY, 0.50f);
                t = Mathf.Clamp01((rootY - pGltf.y) / span);
            }
            else
            {
                // Hanging hair (bangs, nape, side locks): anchored at rootY (top/scalp), hangs toward +Y (tipY > rootY).
                if (pGltf.y <= rootY) return 0f;
                float span = Mathf.Max(tipY - rootY, 0.35f);
                t = Mathf.Clamp01((pGltf.y - rootY) / span);
                // Guard against far-below unrelated geometry (e.g. chest/collar below the hanging hair).
                float belowTip = pGltf.y - tipY;
                if (belowTip > 0f)
                {
                    float tailFade = 1f - SmoothStep(0.25f, 0.90f, belowTip);
                    if (tailFade <= 0f) return 0f;
                    lateralMask *= tailFade;
                }
            }

            // Quadratic cantilever profile: zero value AND zero slope at the root, smooth bend peaking at the free tips.
            return Mathf.Clamp01(t * t * lateralMask);
        }

        private static void AccumBone(Dictionary<int, float> map, int bone, float weight)
        {
            map.TryGetValue(bone, out float cur);
            map[bone] = cur + weight;
        }

        private static float BoneWeightFor(BoneWeight bw, int bone)
        {
            float w = 0f;
            if (bw.boneIndex0 == bone) w += bw.weight0;
            if (bw.boneIndex1 == bone) w += bw.weight1;
            if (bw.boneIndex2 == bone) w += bw.weight2;
            if (bw.boneIndex3 == bone) w += bw.weight3;
            return w;
        }

        private static ClothRetargetMap Build(
            string lowModel,
            string lowGlbPath,
            string highModel,
            string highGlbPath,
            SkeletonRetargetMap? skeletonMap)
        {
            var map = new ClothRetargetMap(lowModel, highModel);
            ReadGlb(lowGlbPath, out var lowJson, out var lowBin);
            ReadGlb(highGlbPath, out var highJson, out var highBin);

            var lowCloth = ExtractClothPrimitives(lowJson, lowBin);
            var highCloth = ExtractClothPrimitives(highJson, highBin);
            var claimedLow = new HashSet<int>();

            // 1. Direct barycentric cloth-to-cloth matching for every c10x cloth submesh.
            for (int hi = 0; hi < highCloth.Count; hi++)
            {
                var hp = highCloth[hi];
                if (hp.Surface.Count <= 0 || hp.Positions.Length == 0) continue;

                int bestLowIdx = -1;
                float bestMedian = 0.55f;
                float bestP95 = 1.50f;
                for (int li = 0; li < lowCloth.Count; li++)
                {
                    var lp = lowCloth[li];
                    if (lp.Surface.Count <= 0 || lp.Indices.Length < 3) continue;
                    if (!BoundsClose(hp.BoundsMin, hp.BoundsMax, lp.BoundsMin, lp.BoundsMax, 1.6f))
                        continue;

                    ComputeVertexDistanceStats(hp.Positions, lp.Positions, out float med, out float p95);
                    if (med < bestMedian && p95 < bestP95)
                    {
                        bestMedian = med;
                        bestP95 = p95;
                        bestLowIdx = li;
                    }
                }

                if (bestLowIdx < 0) continue;
                var matchedLow = lowCloth[bestLowIdx];
                claimedLow.Add(bestLowIdx);

                var binds = BuildBarycentricBinds(hp, matchedLow);
                var transfer = new ClothRetargetMap.SurfaceTransfer(hp.Surface, matchedLow.Surface, binds);
                // lane B247: the garment keeps the pins it is sewn on with
                if (hp.PinRed != null && binds.Length == hp.Surface.Count)
                {
                    var pin = new bool[hp.PinRed.Length];
                    for (int i = 0; i < pin.Length; i++) pin[i] = hp.PinRed[i] <= 0.3f;
                    transfer.Hold = Effects.GarmentSkin.PinHold(hp.Indices, hp.ClothSlots, pin, hp.Surface.Count);
                }
                map.Surfaces[(hp.Surface.Model, hp.Surface.Piece, hp.Surface.Count)] = transfer;
            }

            // 2. Unclaimed low single-bone cloth segments -> displacement transfer onto overlapping high submeshes
            //    (e.g. Wakka c005 top/back hair cloth p3/p4 -> c105 rigid hair p1/p5/p8).
            if (skeletonMap != null && lowCloth.Count > claimedLow.Count)
            {
                var lowBoneWorlds = ReadBoneWorldMatrices(lowJson);
                var highRigid = ExtractRigidPrimitives(highJson, highBin);

                // Invert skeletonMap (lowBone -> highBone) for exact/chain matched bones.
                var lowToHighBone = new Dictionary<int, int>();
                foreach (var kv in skeletonMap.HighToLowElement)
                {
                    if (!lowToHighBone.ContainsKey(kv.Value))
                        lowToHighBone[kv.Value] = kv.Key;
                }

                var byLowBone = new Dictionary<int, List<ClothPrim>>();
                for (int li = 0; li < lowCloth.Count; li++)
                {
                    if (claimedLow.Contains(li)) continue;
                    var lp = lowCloth[li];
                    if (lp.Surface.Count < 16 || lp.DominantBone < 0 || lp.DominantWeight < 0.60f) continue;
                    if (!lowToHighBone.ContainsKey(lp.DominantBone) || !lowBoneWorlds.ContainsKey(lp.DominantBone)) continue;
                    if (!byLowBone.TryGetValue(lp.DominantBone, out var list))
                        byLowBone[lp.DominantBone] = list = new List<ClothPrim>();
                    list.Add(lp);
                }

                foreach (var kv in byLowBone)
                {
                    int lowBone = kv.Key;
                    int highBone = lowToHighBone[lowBone];
                    var segs = kv.Value;
                    Matrix4x4 lowBoneWorld = lowBoneWorlds[lowBone];
                    Vector3 lowBonePosGltf = new Vector3(lowBoneWorld.m03, lowBoneWorld.m13, lowBoneWorld.m23);
                    Matrix4x4 lowBoneInvUnity = ModelRetarget.MirrorX(lowBoneWorld.inverse);

                    // Group overlapping/adjacent unclaimed segments on the same bone into spatial clusters so
                    // layered hair shells (e.g. Rikku/Lulu/Yuna) move as one coherent unit while distinct regions
                    // separated by a headband (e.g. Wakka pompadour vs nape) keep separate clusters.
                    var clusterOfSeg = ClusterOverlappingSegments(segs, 0.35f, out int clusterCount);

                    var rawSegs = new List<(ClothPrim Prim, Vector3[] RestGltf, Vector3[] RestInBone, float MinY, float MaxY, Vector3 BMin, Vector3 BMax)>(segs.Count);
                    for (int si = 0; si < segs.Count; si++)
                    {
                        var lp = segs[si];
                        int count = lp.Surface.Count;
                        var restGltf = BuildPerSlotPositions(lp);
                        var restInBone = new Vector3[count];
                        float minY = float.MaxValue, maxY = float.MinValue;
                        Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                        for (int k = 0; k < count; k++)
                        {
                            Vector3 pg = restGltf[k];
                            if (pg.y < minY) minY = pg.y;
                            if (pg.y > maxY) maxY = pg.y;
                            if (pg.x < bMin.x) bMin.x = pg.x; if (pg.x > bMax.x) bMax.x = pg.x;
                            if (pg.y < bMin.y) bMin.y = pg.y; if (pg.y > bMax.y) bMax.y = pg.y;
                            if (pg.z < bMin.z) bMin.z = pg.z; if (pg.z > bMax.z) bMax.z = pg.z;
                            // glTFast mirrors X when importing bind positions into Unity character space.
                            Vector3 pUnity = new Vector3(-pg.x, pg.y, pg.z);
                            restInBone[k] = lowBoneInvUnity.MultiplyPoint3x4(pUnity);
                        }
                        rawSegs.Add((lp, restGltf, restInBone, minY, maxY, bMin, bMax));
                    }

                    // Find matching rigid high submeshes first so each cluster knows the true tip extent of the high hair.
                    var matchingHigh = new List<RigidPrim>();
                    for (int ri = 0; ri < highRigid.Count; ri++)
                    {
                        var rp = highRigid[ri];
                        if (rp.DominantBone != highBone || rp.DominantWeight < 0.75f) continue;
                        int near = CountNearVerticesRaw(rp.Positions, rawSegs, 1.40f);
                        if (near >= 40) matchingHigh.Add(rp);
                    }
                    if (matchingHigh.Count == 0) continue;

                    var clusters = new ClothRetargetMap.DisplacementCluster[clusterCount];
                    for (int ci = 0; ci < clusterCount; ci++)
                    {
                        var segIdxs = new List<int>(4);
                        Vector3 cMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 cMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                        for (int si = 0; si < rawSegs.Count; si++)
                        {
                            if (clusterOfSeg[si] != ci) continue;
                            segIdxs.Add(si);
                            cMin = Vector3.Min(cMin, rawSegs[si].BMin);
                            cMax = Vector3.Max(cMax, rawSegs[si].BMax);
                        }
                        float centerY = 0.5f * (cMin.y + cMax.y);
                        // In glTF bind space -Y is up: a cluster sitting clearly above the bone center is upright (e.g. pompadour).
                        bool isUpright = centerY < lowBonePosGltf.y - 0.60f && cMax.y <= lowBonePosGltf.y - 0.25f;
                        float rootY = isUpright ? cMax.y - 0.15f : cMin.y + 0.12f;
                        float tipY = isUpright ? cMin.y : cMax.y;

                        // Expand tipY to the true tip of matching high-poly hair vertices laterally aligned with this cluster.
                        for (int hi = 0; hi < matchingHigh.Count; hi++)
                        {
                            var hpos = matchingHigh[hi].Positions;
                            for (int vi = 0; vi < hpos.Length; vi++)
                            {
                                Vector3 hp = hpos[vi];
                                if (hp.x < cMin.x - 0.85f || hp.x > cMax.x + 0.85f || hp.z < cMin.z - 0.85f || hp.z > cMax.z + 0.85f)
                                    continue;
                                if (isUpright)
                                {
                                    if (hp.y < rootY && hp.y >= cMin.y - 1.8f && hp.y < tipY)
                                        tipY = hp.y;
                                }
                                else
                                {
                                    if (hp.y > rootY && hp.y <= cMax.y + 1.0f && hp.y > tipY)
                                        tipY = hp.y;
                                }
                            }
                        }

                        // Growth direction in Unity bind space (glTF -Y is up; MirrorX leaves Y unchanged).
                        Vector3 growthBindUnity = isUpright ? new Vector3(0f, -1f, 0f) : new Vector3(0f, 1f, 0f);
                        Vector3 growthDirInBone = lowBoneInvUnity.MultiplyVector(growthBindUnity);
                        growthDirInBone = growthDirInBone.sqrMagnitude > 1e-6f ? growthDirInBone.normalized : growthBindUnity;

                        // Stiff upright tufts (e.g. Wakka pompadour) flex subtly; hanging hair/bangs get a softer cap.
                        float maxDisp = isUpright ? 0.32f : 0.46f;
                        float maxComp = isUpright ? 0.05f : 0.14f;
                        clusters[ci] = new ClothRetargetMap.DisplacementCluster(
                            ci, segIdxs.ToArray(), cMin, cMax, isUpright, rootY, tipY, growthDirInBone, maxDisp, maxComp);
                    }

                    var dispSegs = new ClothRetargetMap.DisplacementSegment[rawSegs.Count];
                    int totalLowSlots = 0;
                    for (int si = 0; si < rawSegs.Count; si++)
                    {
                        var r = rawSegs[si];
                        int ci = clusterOfSeg[si];
                        var cl = clusters[ci];
                        int count = r.RestGltf.Length;
                        var slotW = new float[count];
                        float segSpan = Mathf.Max(r.MaxY - r.MinY, 0.25f);
                        for (int k = 0; k < count; k++)
                        {
                            float tLow = cl.IsUpright
                                ? Mathf.Clamp01((r.MaxY - r.RestGltf[k].y) / segSpan)
                                : Mathf.Clamp01((r.RestGltf[k].y - r.MinY) / segSpan);
                            slotW[k] = 0.15f + 0.85f * tLow * tLow;
                        }
                        dispSegs[si] = new ClothRetargetMap.DisplacementSegment(
                            r.Prim.Surface, totalLowSlots, ci, r.RestInBone, r.RestGltf, slotW, r.MinY, r.MaxY, r.BMin, r.BMax);
                        totalLowSlots += count;
                    }

                    var group = new ClothRetargetMap.DisplacementGroup(lowBone, highBone, dispSegs, clusters);
                    for (int hi = 0; hi < matchingHigh.Count; hi++)
                        map.DisplacementTargets[(matchingHigh[hi].MeshIndex, matchingHigh[hi].PrimIndex)] = group;
                }
            }

            return map;
        }

        private static Vector3 ToFieldSpace(Vector3 gltf) => new Vector3(gltf.x, -gltf.y, gltf.z);

        private static ClothRetargetMap.TriBind[] BuildBarycentricBinds(ClothPrim high, ClothPrim low)
        {
            int highCount = high.Surface.Count;
            var highSlots = BuildPerSlotPositions(high);
            var binds = new ClothRetargetMap.TriBind[highCount];

            // Pre-convert low vertices to field space (x, -y, z) so triangle normals share ClothView's handedness.
            int lowVertCount = low.Positions.Length;
            var lowField = new Vector3[lowVertCount];
            for (int i = 0; i < lowVertCount; i++) lowField[i] = ToFieldSpace(low.Positions[i]);

            int triCount = low.Indices.Length / 3;
            int lowCount = low.Surface.Count;

            for (int k = 0; k < highCount; k++)
            {
                Vector3 pH = ToFieldSpace(highSlots[k]);
                int bestA = 0, bestB = 0, bestC = 0;
                float bestU = 1f, bestV = 0f, bestW = 0f;
                float bestDistSq = float.MaxValue;
                Vector3 bestNorm = Vector3.zero;
                bool bestHasNorm = false;

                for (int t = 0; t < triCount; t++)
                {
                    int ia = low.Indices[t * 3 + 0];
                    int ib = low.Indices[t * 3 + 1];
                    int ic = low.Indices[t * 3 + 2];
                    if ((uint)ia >= (uint)lowVertCount || (uint)ib >= (uint)lowVertCount || (uint)ic >= (uint)lowVertCount)
                        continue;
                    int ca = low.ClothSlots[ia], cb = low.ClothSlots[ib], cc = low.ClothSlots[ic];
                    if ((uint)ca >= (uint)lowCount || (uint)cb >= (uint)lowCount || (uint)cc >= (uint)lowCount)
                        continue;

                    Vector3 pa = lowField[ia], pb = lowField[ib], pc = lowField[ic];
                    float d2 = ClosestPointOnTriangle(pH, pa, pb, pc, out float u, out float v, out float w);
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        bestA = ca; bestB = cb; bestC = cc;
                        bestU = u; bestV = v; bestW = w;
                        Vector3 cr = Vector3.Cross(pb - pa, pc - pa);
                        float area2 = cr.sqrMagnitude;
                        if (area2 > 1e-6f)
                        {
                            bestNorm = cr / Mathf.Sqrt(area2);
                            bestHasNorm = true;
                        }
                        else
                        {
                            bestHasNorm = false;
                        }
                    }
                }

                float hOff = 0f;
                if (bestHasNorm && bestDistSq < 0.36f)
                {
                    // Project residual onto rest triangle normal; clamp to avoid spikes on thin strips.
                    Vector3 proj = bestU * ToFieldSpace(GetSlotPos(low, bestA))
                        + bestV * ToFieldSpace(GetSlotPos(low, bestB))
                        + bestW * ToFieldSpace(GetSlotPos(low, bestC));
                    hOff = Mathf.Clamp(Vector3.Dot(pH - proj, bestNorm), -0.30f, 0.30f);
                }

                binds[k] = new ClothRetargetMap.TriBind(bestA, bestB, bestC, bestU, bestV, bestW, hOff);
            }
            return binds;
        }

        private static Vector3 GetSlotPos(ClothPrim prim, int slot)
        {
            for (int i = 0; i < prim.ClothSlots.Length; i++)
                if (prim.ClothSlots[i] == slot) return prim.Positions[i];
            return prim.Positions.Length > 0 ? prim.Positions[0] : Vector3.zero;
        }

        private static Vector3[] BuildPerSlotPositions(ClothPrim prim)
        {
            int count = prim.Surface.Count;
            var sums = new Vector3[count];
            var counts = new int[count];
            for (int i = 0; i < prim.Positions.Length; i++)
            {
                int slot = prim.ClothSlots[i];
                if ((uint)slot >= (uint)count) continue;
                sums[slot] += prim.Positions[i];
                counts[slot]++;
            }
            Vector3 fallback = prim.Positions.Length > 0 ? prim.Positions[0] : Vector3.zero;
            for (int k = 0; k < count; k++)
                sums[k] = counts[k] > 0 ? sums[k] / counts[k] : fallback;
            return sums;
        }

        private static bool BoundsClose(Vector3 aMin, Vector3 aMax, Vector3 bMin, Vector3 bMax, float pad) =>
            aMin.x <= bMax.x + pad && aMax.x >= bMin.x - pad &&
            aMin.y <= bMax.y + pad && aMax.y >= bMin.y - pad &&
            aMin.z <= bMax.z + pad && aMax.z >= bMin.z - pad;

        private static void ComputeVertexDistanceStats(Vector3[] a, Vector3[] b, out float median, out float p95)
        {
            var dists = new float[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                Vector3 pa = a[i];
                float best = float.MaxValue;
                for (int j = 0; j < b.Length; j++)
                {
                    float d2 = (pa - b[j]).sqrMagnitude;
                    if (d2 < best) best = d2;
                }
                dists[i] = Mathf.Sqrt(best);
            }
            FloatSort.Sort(dists, dists.Length); // lane B315: the order of Array.Sort, no comparer a call
            median = dists[dists.Length / 2];
            p95 = dists[Math.Min(dists.Length - 1, (int)(dists.Length * 0.95f))];
        }

        private static int[] ClusterOverlappingSegments(List<ClothPrim> segs, float pad, out int clusterCount)
        {
            int n = segs.Count;
            var clusterOf = new int[n];
            for (int i = 0; i < n; i++) clusterOf[i] = -1;
            int nextCluster = 0;
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                if (clusterOf[i] >= 0) continue;
                clusterOf[i] = nextCluster;
                queue.Enqueue(i);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    for (int j = 0; j < n; j++)
                    {
                        if (clusterOf[j] >= 0) continue;
                        if (BoundsClose(segs[cur].BoundsMin, segs[cur].BoundsMax, segs[j].BoundsMin, segs[j].BoundsMax, pad))
                        {
                            clusterOf[j] = nextCluster;
                            queue.Enqueue(j);
                        }
                    }
                }
                nextCluster++;
            }
            clusterCount = nextCluster;
            return clusterOf;
        }

        private static int CountNearVerticesRaw(
            Vector3[] verts,
            List<(ClothPrim Prim, Vector3[] RestGltf, Vector3[] RestInBone, float MinY, float MaxY, Vector3 BMin, Vector3 BMax)> segs,
            float maxDist)
        {
            float maxD2 = maxDist * maxDist;
            int count = 0;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 vp = verts[i];
                bool near = false;
                for (int si = 0; si < segs.Count && !near; si++)
                {
                    var rpos = segs[si].RestGltf;
                    for (int j = 0; j < rpos.Length; j++)
                    {
                        if ((vp - rpos[j]).sqrMagnitude <= maxD2) { near = true; break; }
                    }
                }
                if (near) count++;
            }
            return count;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float denom = edge1 - edge0;
            if (Mathf.Abs(denom) < 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        // ---- Lightweight GLB binary reader (no glTFast instantiation) ----

        internal static void ReadGlb(string path, out JObject root, out byte[] bin)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadUInt32() != 0x46546C67)
                throw new InvalidDataException("Not a GLB file");
            if (reader.ReadUInt32() != 2)
                throw new InvalidDataException("Unsupported GLB version");
            long total = reader.ReadUInt32();
            int jsonLen = checked((int)reader.ReadUInt32());
            if (reader.ReadUInt32() != 0x4E4F534A || jsonLen > total - 20)
                throw new InvalidDataException("Invalid GLB JSON chunk");
            string json = Encoding.UTF8.GetString(reader.ReadBytes(jsonLen));
            root = JObject.Parse(json);

            if (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
            {
                int binLen = checked((int)reader.ReadUInt32());
                uint binType = reader.ReadUInt32();
                if (binType == 0x004E4942 && binLen > 0)
                    bin = reader.ReadBytes(binLen);
                else
                    bin = Array.Empty<byte>();
            }
            else
            {
                bin = Array.Empty<byte>();
            }
        }

        private static List<ClothPrim> ExtractClothPrimitives(JObject root, byte[] bin)
        {
            var result = new List<ClothPrim>();
            if (root["nodes"] is not JArray nodes || root["meshes"] is not JArray meshes) return result;
            var nodeToElem = BuildNodeElements(nodes);
            var skinJoints = BuildSkinJoints(root);

            for (int ni = 0; ni < nodes.Count; ni++)
            {
                if (nodes[ni] is not JObject nd) continue;
                int meshIdx = GltfExtras.Integer(nd["mesh"], -1);
                if (meshIdx < 0 || meshIdx >= meshes.Count) continue;
                int skinIdx = GltfExtras.Integer(nd["skin"], -1);
                int[]? joints = skinIdx >= 0 && skinIdx < skinJoints.Count ? skinJoints[skinIdx] : null;
                if (meshes[meshIdx]?["primitives"] is not JArray prims) continue;

                for (int pi = 0; pi < prims.Count; pi++)
                {
                    if (prims[pi] is not JObject prim) continue;
                    if (prim["extras"]?["ffx_cloth"] is not JArray c || c.Count < 5) continue;
                    var surf = new ClothView.Surface(
                        GltfExtras.Integer(c[0], 0), GltfExtras.Integer(c[1], 0),
                        GltfExtras.Integer(c[2], 0), GltfExtras.Integer(c[3], 0),
                        GltfExtras.Integer(c[4], 2));
                    if (surf.Count <= 0 || surf.UV < 2 || surf.UV >= 8) continue;

                    var attrs = prim["attributes"] as JObject;
                    if (attrs == null) continue;
                    int posAcc = GltfExtras.Integer(attrs["POSITION"], -1);
                    int uvAcc = GltfExtras.Integer(attrs["TEXCOORD_" + surf.UV], -1);
                    if (posAcc < 0 || uvAcc < 0) continue;

                    var positions = ReadVec3(root, bin, posAcc);
                    var uvs = ReadVec2(root, bin, uvAcc);
                    var slots = new int[positions.Length];
                    for (int i = 0; i < positions.Length; i++)
                        slots[i] = i < uvs.Length ? Mathf.RoundToInt(uvs[i].x) - surf.First : -1;

                    int idxAcc = GltfExtras.Integer(prim["indices"], -1);
                    var indices = idxAcc >= 0 ? ReadIndices(root, bin, idxAcc) : SequentialIndices(positions.Length);
                    ReadDominantBone(root, bin, attrs, joints, nodeToElem, out int domBone, out float domWeight);
                    var clothPrim = new ClothPrim(meshIdx, pi, surf, positions, slots, indices, domBone, domWeight);
                    clothPrim.PinRed = ReadColourRed(root, bin, GltfExtras.Integer(attrs["COLOR_0"], -1), positions.Length);
                    result.Add(clothPrim);
                }
            }
            return result;
        }

        /// <summary>
        /// Lane B194: every cloth primitive of a GLB as <see cref="ClothFallback"/> builds it from the imported mesh
        /// (slots, pins from vertex colour red, edges, tethers; pinless pieces pinned at their bone's end). For the census.
        /// </summary>
        internal static List<(int Mesh, int Prim, ClothView.Surface Surface, ClothFallback.Topology? Topology)> FallbackTopologies(
            string glbPath)
        {
            var result = new List<(int, int, ClothView.Surface, ClothFallback.Topology?)>();
            ReadGlb(glbPath, out var root, out var bin);
            if (root["nodes"] is not JArray nodes || root["meshes"] is not JArray meshes) return result;
            var skins = root["skins"] as JArray;
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                if (nodes[ni] is not JObject nd) continue;
                int meshIdx = GltfExtras.Integer(nd["mesh"], -1);
                if (meshIdx < 0 || meshIdx >= meshes.Count || meshes[meshIdx]?["primitives"] is not JArray prims) continue;
                int skinIdx = GltfExtras.Integer(nd["skin"], -1);
                Vector3[]? origins = null;
                if (skins != null && skinIdx >= 0 && skinIdx < skins.Count
                    && GltfExtras.Integer(skins[skinIdx]?["inverseBindMatrices"], -1) is int ibm && ibm >= 0)
                {
                    origins = ReadBindOrigins(root, bin, ibm);
                }
                for (int pi = 0; pi < prims.Count; pi++)
                {
                    if (prims[pi] is not JObject prim || prim["extras"]?["ffx_cloth"] is not JArray c || c.Count < 5) continue;
                    var surf = new ClothView.Surface(
                        GltfExtras.Integer(c[0], 0), GltfExtras.Integer(c[1], 0),
                        GltfExtras.Integer(c[2], 0), GltfExtras.Integer(c[3], 0),
                        GltfExtras.Integer(c[4], 2));
                    if (prim["attributes"] is not JObject attrs) continue;
                    var pos = ReadVec3(root, bin, GltfExtras.Integer(attrs["POSITION"], -1));
                    var uv = ReadVec2(root, bin, GltfExtras.Integer(attrs["TEXCOORD_" + surf.UV], -1));
                    if (pos.Length == 0 || uv.Length != pos.Length) { result.Add((meshIdx, pi, surf, null)); continue; }
                    var u = new float[uv.Length];
                    for (int i = 0; i < u.Length; i++) u[i] = uv[i].x;
                    float[]? red = ReadColourRed(root, bin, GltfExtras.Integer(attrs["COLOR_0"], -1), pos.Length);
                    BoneWeight[]? weights = null;
                    int jAcc = GltfExtras.Integer(attrs["JOINTS_0"], -1), wAcc = GltfExtras.Integer(attrs["WEIGHTS_0"], -1);
                    if (jAcc >= 0 && wAcc >= 0)
                    {
                        var j = ReadJoints4(root, bin, jAcc);
                        var w = ReadVec4(root, bin, wAcc);
                        if (j.Length == 4 * pos.Length && w.Length == pos.Length)
                        {
                            weights = new BoneWeight[pos.Length];
                            for (int i = 0; i < pos.Length; i++)
                                weights[i] = new BoneWeight
                                {
                                    boneIndex0 = j[4 * i], boneIndex1 = j[4 * i + 1], boneIndex2 = j[4 * i + 2], boneIndex3 = j[4 * i + 3],
                                    weight0 = w[i].x, weight1 = w[i].y, weight2 = w[i].z, weight3 = w[i].w,
                                };
                        }
                    }
                    int idxAcc = GltfExtras.Integer(prim["indices"], -1);
                    var tris = idxAcc >= 0 ? ReadIndices(root, bin, idxAcc) : SequentialIndices(pos.Length);
                    result.Add((meshIdx, pi, surf, ClothFallback.Build(pos, u, red, tris, weights, surf.First, surf.Count, origins)));
                }
            }
            return result;
        }

        /// <summary>
        /// Lane B551 (the census): a GLB's vertices and weights, which of them are body (not a cloth primitive), and how
        /// many bones its skin has, as <see cref="ClothFallback.FitBody"/> takes them.
        /// </summary>
        internal static (Vector3[] Verts, BoneWeight[] Weights, bool[] Body, int BoneCount) CensusBody(string glbPath)
        {
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var body = new List<bool>();
            int boneCount = 0;
            ReadGlb(glbPath, out var root, out var bin);
            if (root["nodes"] is not JArray nodes || root["meshes"] is not JArray meshes)
                return (Array.Empty<Vector3>(), Array.Empty<BoneWeight>(), Array.Empty<bool>(), 0);
            var skins = root["skins"] as JArray;
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                if (nodes[ni] is not JObject nd) continue;
                int meshIdx = GltfExtras.Integer(nd["mesh"], -1);
                if (meshIdx < 0 || meshIdx >= meshes.Count || meshes[meshIdx]?["primitives"] is not JArray prims) continue;
                int skinIdx = GltfExtras.Integer(nd["skin"], -1);
                if (skins != null && skinIdx >= 0 && skinIdx < skins.Count
                    && GltfExtras.Integer(skins[skinIdx]?["inverseBindMatrices"], -1) is int ibm && ibm >= 0)
                    boneCount = Math.Max(boneCount, ReadBindOrigins(root, bin, ibm)?.Length ?? 0);
                for (int pi = 0; pi < prims.Count; pi++)
                {
                    if (prims[pi] is not JObject prim || prim["attributes"] is not JObject attrs) continue;
                    bool cloth = prim["extras"]?["ffx_cloth"] is JArray c && c.Count >= 5;
                    var pos = ReadVec3(root, bin, GltfExtras.Integer(attrs["POSITION"], -1));
                    int jAcc = GltfExtras.Integer(attrs["JOINTS_0"], -1), wAcc = GltfExtras.Integer(attrs["WEIGHTS_0"], -1);
                    if (pos.Length == 0 || jAcc < 0 || wAcc < 0) continue;
                    var j = ReadJoints4(root, bin, jAcc);
                    var w = ReadVec4(root, bin, wAcc);
                    if (j.Length != 4 * pos.Length || w.Length != pos.Length) continue;
                    for (int i = 0; i < pos.Length; i++)
                    {
                        verts.Add(pos[i]);
                        weights.Add(new BoneWeight
                        {
                            boneIndex0 = j[4 * i], boneIndex1 = j[4 * i + 1], boneIndex2 = j[4 * i + 2], boneIndex3 = j[4 * i + 3],
                            weight0 = w[i].x, weight1 = w[i].y, weight2 = w[i].z, weight3 = w[i].w,
                        });
                        body.Add(!cloth);
                    }
                }
            }
            return (verts.ToArray(), weights.ToArray(), body.ToArray(), boneCount);
        }

        private static float[]? ReadColourRed(JObject root, byte[] bin, int accIdx, int expect)
        {
            if (accIdx < 0 || !GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct) || count != expect)
                return null;
            var red = new float[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                red[i] = ct switch
                {
                    5126 when p + 4 <= bin.Length => BitConverter.ToSingle(bin, p),
                    5121 when p + 1 <= bin.Length => bin[p] / 255f,
                    5123 when p + 2 <= bin.Length => BitConverter.ToUInt16(bin, p) / 65535f,
                    _ => 1f,
                };
            }
            return red;
        }

        /// <summary>Each joint's origin in bind space: the translation of its inverse bind matrix's inverse.</summary>
        private static Vector3[]? ReadBindOrigins(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct) || ct != 5126) return null;
            var origins = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (p + 64 > bin.Length) return null;
                var m = new Matrix4x4();
                for (int k = 0; k < 16; k++) m[k % 4, k / 4] = BitConverter.ToSingle(bin, p + 4 * k); // column-major
                origins[i] = m.inverse.MultiplyPoint3x4(Vector3.zero);
            }
            return origins;
        }

        private static List<RigidPrim> ExtractRigidPrimitives(JObject root, byte[] bin)
        {
            var result = new List<RigidPrim>();
            if (root["nodes"] is not JArray nodes || root["meshes"] is not JArray meshes) return result;
            var nodeToElem = BuildNodeElements(nodes);
            var skinJoints = BuildSkinJoints(root);

            for (int ni = 0; ni < nodes.Count; ni++)
            {
                if (nodes[ni] is not JObject nd) continue;
                int meshIdx = GltfExtras.Integer(nd["mesh"], -1);
                if (meshIdx < 0 || meshIdx >= meshes.Count) continue;
                int skinIdx = GltfExtras.Integer(nd["skin"], -1);
                int[]? joints = skinIdx >= 0 && skinIdx < skinJoints.Count ? skinJoints[skinIdx] : null;
                if (meshes[meshIdx]?["primitives"] is not JArray prims) continue;

                for (int pi = 0; pi < prims.Count; pi++)
                {
                    if (prims[pi] is not JObject prim) continue;
                    if (prim["extras"]?["ffx_cloth"] != null) continue;
                    var attrs = prim["attributes"] as JObject;
                    if (attrs == null) continue;
                    int posAcc = GltfExtras.Integer(attrs["POSITION"], -1);
                    if (posAcc < 0) continue;
                    var positions = ReadVec3(root, bin, posAcc);
                    ReadDominantBone(root, bin, attrs, joints, nodeToElem, out int domBone, out float domWeight);
                    result.Add(new RigidPrim(meshIdx, pi, positions, domBone, domWeight));
                }
            }
            return result;
        }

        private static Dictionary<int, int> BuildNodeElements(JArray nodes)
        {
            var map = new Dictionary<int, int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                string? name = GltfExtras.Str(nodes[i]?["name"]);
                if (StateView3D.BoneDriver.TryParseSkeletonElement(name, out int elem))
                    map[i] = elem;
            }
            return map;
        }

        private static List<int[]> BuildSkinJoints(JObject root)
        {
            var list = new List<int[]>();
            if (root["skins"] is not JArray skins) return list;
            for (int i = 0; i < skins.Count; i++)
            {
                if (skins[i]?["joints"] is JArray ja)
                {
                    var arr = new int[ja.Count];
                    for (int k = 0; k < ja.Count; k++) arr[k] = GltfExtras.Integer(ja[k], -1);
                    list.Add(arr);
                }
                else list.Add(Array.Empty<int>());
            }
            return list;
        }

        internal static Dictionary<int, Matrix4x4> ReadBoneWorldMatricesJson(string json) =>
            ReadBoneWorldMatrices(JObject.Parse(json));

        private static Dictionary<int, Matrix4x4> ReadBoneWorldMatrices(JObject root)
        {
            var result = new Dictionary<int, Matrix4x4>();
            if (root["nodes"] is not JArray nodes || nodes.Count == 0) return result;
            int count = nodes.Count;
            var parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = -1;
            var locals = new Matrix4x4[count];
            var elems = new int[count];
            var primaries = new bool[count];
            for (int i = 0; i < count; i++)
            {
                elems[i] = -1;
                if (nodes[i] is not JObject obj) { locals[i] = Matrix4x4.identity; continue; }
                string? name = GltfExtras.Str(obj["name"]);
                if (StateView3D.BoneDriver.TryParseSkeletonElement(name, out int e, out bool primary))
                {
                    elems[i] = e;
                    primaries[i] = primary;
                }
                locals[i] = ReadLocalMatrix(obj);
                if (obj["children"] is JArray kids)
                {
                    foreach (var kv in kids)
                    {
                        int c = GltfExtras.Integer(kv, -1);
                        if (c >= 0 && c < count) parent[c] = i;
                    }
                }
            }
            var worlds = new Matrix4x4[count];
            var done = new bool[count];
            Matrix4x4 Compute(int idx)
            {
                if (done[idx]) return worlds[idx];
                done[idx] = true;
                int p = parent[idx];
                worlds[idx] = p >= 0 ? Compute(p) * locals[idx] : locals[idx];
                return worlds[idx];
            }
            var chosenPrimary = new Dictionary<int, bool>();
            for (int i = 0; i < count; i++)
            {
                Compute(i);
                if (elems[i] < 0) continue;
                int elem = elems[i];
                bool isPrimary = primaries[i];
                if (result.ContainsKey(elem) && (chosenPrimary[elem] || !isPrimary)) continue;
                result[elem] = worlds[i];
                chosenPrimary[elem] = isPrimary;
            }
            return result;
        }

        private static Matrix4x4 ReadLocalMatrix(JObject obj)
        {
            if (obj["matrix"] is JArray mat && mat.Count == 16)
            {
                var m = new Matrix4x4();
                for (int col = 0; col < 4; col++)
                    m.SetColumn(col, new Vector4(
                        (float)(GltfExtras.Number(mat[col * 4 + 0]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 1]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 2]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 3]) ?? 0)));
                return m;
            }
            Vector3 t = Vector3.zero, s = Vector3.one;
            Quaternion r = Quaternion.identity;
            if (obj["translation"] is JArray ta && ta.Count == 3)
                t = new Vector3((float)(GltfExtras.Number(ta[0]) ?? 0), (float)(GltfExtras.Number(ta[1]) ?? 0), (float)(GltfExtras.Number(ta[2]) ?? 0));
            if (obj["rotation"] is JArray ra && ra.Count == 4)
                r = new Quaternion((float)(GltfExtras.Number(ra[0]) ?? 0), (float)(GltfExtras.Number(ra[1]) ?? 0), (float)(GltfExtras.Number(ra[2]) ?? 0), (float)(GltfExtras.Number(ra[3]) ?? 1));
            if (obj["scale"] is JArray sa && sa.Count == 3)
                s = new Vector3((float)(GltfExtras.Number(sa[0]) ?? 1), (float)(GltfExtras.Number(sa[1]) ?? 1), (float)(GltfExtras.Number(sa[2]) ?? 1));
            return Matrix4x4.TRS(t, r, s);
        }

        private static void ReadDominantBone(
            JObject root, byte[] bin, JObject attrs, int[]? joints, Dictionary<int, int> nodeToElem,
            out int domBone, out float domWeight)
        {
            domBone = -1;
            domWeight = 0f;
            if (joints == null || joints.Length == 0) return;
            int jAcc = GltfExtras.Integer(attrs["JOINTS_0"], -1);
            int wAcc = GltfExtras.Integer(attrs["WEIGHTS_0"], -1);
            if (jAcc < 0 || wAcc < 0) return;

            var jData = ReadJoints4(root, bin, jAcc);
            var wData = ReadVec4(root, bin, wAcc);
            int n = Math.Min(jData.Length / 4, wData.Length);
            var accum = new Dictionary<int, float>(8);
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector4 w = wData[i];
                Accum(accum, joints, nodeToElem, jData[i * 4 + 0], w.x, ref total);
                Accum(accum, joints, nodeToElem, jData[i * 4 + 1], w.y, ref total);
                Accum(accum, joints, nodeToElem, jData[i * 4 + 2], w.z, ref total);
                Accum(accum, joints, nodeToElem, jData[i * 4 + 3], w.w, ref total);
            }
            if (total <= 1e-4f) return;
            float best = 0f;
            foreach (var kv in accum)
            {
                if (kv.Value > best) { best = kv.Value; domBone = kv.Key; }
            }
            domWeight = best / total;
        }

        private static void Accum(
            Dictionary<int, float> accum, int[] joints, Dictionary<int, int> nodeToElem,
            int jointIdx, float weight, ref float total)
        {
            if (weight <= 0f || (uint)jointIdx >= (uint)joints.Length) return;
            if (!nodeToElem.TryGetValue(joints[jointIdx], out int elem)) return;
            accum.TryGetValue(elem, out float cur);
            accum[elem] = cur + weight;
            total += weight;
        }

        private static bool GetAccessorLayout(JObject root, int accIdx, out int offset, out int stride, out int count, out int compType)
        {
            offset = stride = count = compType = 0;
            if (root["accessors"] is not JArray accs || (uint)accIdx >= (uint)accs.Count) return false;
            if (accs[accIdx] is not JObject acc) return false;
            int bvIdx = GltfExtras.Integer(acc["bufferView"], -1);
            if (root["bufferViews"] is not JArray bvs || (uint)bvIdx >= (uint)bvs.Count) return false;
            if (bvs[bvIdx] is not JObject bv) return false;

            compType = GltfExtras.Integer(acc["componentType"], 0);
            count = GltfExtras.Integer(acc["count"], 0);
            offset = GltfExtras.Integer(bv["byteOffset"], 0) + GltfExtras.Integer(acc["byteOffset"], 0);
            int compSize = compType switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => 0 };
            int numComp = GltfExtras.Str(acc["type"]) switch
            {
                "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => 0
            };
            int elemBytes = compSize * numComp;
            if (elemBytes <= 0 || count <= 0) return false;
            stride = GltfExtras.Integer(bv["byteStride"], elemBytes);
            if (stride < elemBytes) stride = elemBytes;
            return true;
        }

        private static Vector3[] ReadVec3(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct) || ct != 5126)
                return Array.Empty<Vector3>();
            var arr = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (p + 12 > bin.Length) break;
                arr[i] = new Vector3(
                    BitConverter.ToSingle(bin, p),
                    BitConverter.ToSingle(bin, p + 4),
                    BitConverter.ToSingle(bin, p + 8));
            }
            return arr;
        }

        private static Vector2[] ReadVec2(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct) || ct != 5126)
                return Array.Empty<Vector2>();
            var arr = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (p + 8 > bin.Length) break;
                arr[i] = new Vector2(BitConverter.ToSingle(bin, p), BitConverter.ToSingle(bin, p + 4));
            }
            return arr;
        }

        internal static Vector4[] ReadVec4(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct) || ct != 5126)
                return Array.Empty<Vector4>();
            var arr = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (p + 16 > bin.Length) break;
                arr[i] = new Vector4(
                    BitConverter.ToSingle(bin, p),
                    BitConverter.ToSingle(bin, p + 4),
                    BitConverter.ToSingle(bin, p + 8),
                    BitConverter.ToSingle(bin, p + 12));
            }
            return arr;
        }

        internal static int[] ReadJoints4(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct))
                return Array.Empty<int>();
            var arr = new int[count * 4];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (ct == 5121 && p + 4 <= bin.Length)
                {
                    arr[i * 4 + 0] = bin[p + 0];
                    arr[i * 4 + 1] = bin[p + 1];
                    arr[i * 4 + 2] = bin[p + 2];
                    arr[i * 4 + 3] = bin[p + 3];
                }
                else if (ct == 5123 && p + 8 <= bin.Length)
                {
                    arr[i * 4 + 0] = BitConverter.ToUInt16(bin, p + 0);
                    arr[i * 4 + 1] = BitConverter.ToUInt16(bin, p + 2);
                    arr[i * 4 + 2] = BitConverter.ToUInt16(bin, p + 4);
                    arr[i * 4 + 3] = BitConverter.ToUInt16(bin, p + 6);
                }
            }
            return arr;
        }

        private static int[] ReadIndices(JObject root, byte[] bin, int accIdx)
        {
            if (!GetAccessorLayout(root, accIdx, out int off, out int stride, out int count, out int ct))
                return Array.Empty<int>();
            var arr = new int[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + i * stride;
                if (ct == 5123 && p + 2 <= bin.Length) arr[i] = BitConverter.ToUInt16(bin, p);
                else if (ct == 5125 && p + 4 <= bin.Length) arr[i] = (int)BitConverter.ToUInt32(bin, p);
                else if (ct == 5121 && p + 1 <= bin.Length) arr[i] = bin[p];
            }
            return arr;
        }

        private static int[] SequentialIndices(int n)
        {
            var arr = new int[n];
            for (int i = 0; i < n; i++) arr[i] = i;
            return arr;
        }
    }
}
