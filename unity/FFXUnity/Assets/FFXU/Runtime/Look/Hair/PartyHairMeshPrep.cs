// FFXU (lanes B185 hair, B198 hair-roots, B227 hair-sway-seam): load-time per-vertex 4-chain hair weight preparation (UV4/UV5) for party models.
// Pure deterministic per-strand scalp-root geodesic analysis; cached per mesh in ClassicLibrary; zero runtime vertex cost.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>Metadata recorded when a party character mesh is prepared with 4-chain hair weights in UV4/UV5.</summary>
    internal sealed class PartyHairMeshInfo
    {
        public readonly PartyHairProfile Profile;
        public readonly int HeadUnityBone;
        /// <summary>Head bone bindpose matrix (<c>mesh.bindposes[HeadUnityBone]</c>) mapping mesh bind space -> bone space.</summary>
        public readonly Matrix4x4 HeadBindPose;
        /// <summary>Head collision sphere center in mesh bind space (transformed live via <c>head.localToWorld * HeadBindPose</c>).</summary>
        public readonly Vector3 HeadCenterBind;
        /// <summary>Per-chain rest root positions in mesh bind space (Back, Left, Right, Front).</summary>
        public readonly Vector3[] ChainRootsBind;
        /// <summary>Per-chain rest tip positions in mesh bind space (Back, Left, Right, Front).</summary>
        public readonly Vector3[] ChainTipsBind;
        /// <summary>Submesh indices carrying non-zero hair weights.</summary>
        public readonly int[] HairSubmeshes;
        public readonly int WeightedVertices;

        public PartyHairMeshInfo(
            PartyHairProfile profile,
            int headUnityBone,
            Matrix4x4 headBindPose,
            Vector3 headCenterBind,
            Vector3[] chainRootsBind,
            Vector3[] chainTipsBind,
            int[] hairSubmeshes,
            int weightedVertices)
        {
            Profile = profile;
            HeadUnityBone = headUnityBone;
            HeadBindPose = headBindPose;
            HeadCenterBind = headCenterBind;
            ChainRootsBind = chainRootsBind;
            ChainTipsBind = chainTipsBind;
            HairSubmeshes = hairSubmeshes;
            WeightedVertices = weightedVertices;
        }
    }

    /// <summary>Per-strand root/tip topology extracted from one connected component of a hair submesh (lane B198).</summary>
    internal sealed class HairStrandComponent
    {
        public readonly int Submesh;
        public readonly int[] RootVertices;
        public readonly int[] TipVertices;
        public readonly bool IsUpright;
        public readonly bool IsFront;
        public readonly int SharedOpaqueCount;
        public readonly float MaxGeoDistance;
        /// <summary>Lane B227, the field: how many of the card's free vertices took it, and by how much they moved on average.</summary>
        public readonly int FieldVertices;
        public readonly float FieldShift;
        /// <summary>Lane B227: every mesh vertex of the card's welded component, roots included (which card a vertex is on).</summary>
        public readonly int[] Vertices;
        /// <summary>Lane B227: the surface normal of each of <see cref="Vertices"/> in the bind pose (what lies on what).</summary>
        public readonly Vector3[] Normals;

        public HairStrandComponent(
            int submesh,
            int[] rootVertices,
            int[] tipVertices,
            bool isUpright,
            bool isFront,
            int sharedOpaqueCount,
            float maxGeoDistance,
            int fieldVertices = 0,
            float fieldShift = 0f,
            int[]? vertices = null,
            Vector3[]? normals = null)
        {
            Submesh = submesh;
            RootVertices = rootVertices;
            TipVertices = tipVertices;
            IsUpright = isUpright;
            IsFront = isFront;
            SharedOpaqueCount = sharedOpaqueCount;
            MaxGeoDistance = maxGeoDistance;
            FieldVertices = fieldVertices;
            FieldShift = fieldShift;
            Vertices = vertices ?? Array.Empty<int>();
            Normals = normals ?? Array.Empty<Vector3>();
        }
    }

    internal static class PartyHairMeshPrep
    {
        private const float WeldTol = 0.002f; // 2e-3 weld tolerance keeps double-sided & UV-split hair cards welded
        private const float OpaqueGridCell = 0.25f;
        private const float ExactScalpEps = 0.025f;
        private const float RefStrandGeoLen = 0.75f;

        /// <summary>
        /// Lane B227, the field: one amplitude for a position. A card's weights were its own (its geodesic distance from its
        /// own roots over its own length), so two cards at one spot swung by different amounts and the freer one slid over
        /// the other and bared the dark strip between them (HD Yuna from behind: a dark wedge mid-back with sway on, gone
        /// with sway off). A hanging card's free vertex that has another hanging card within reach now swings no more than
        /// the least local average of the weights around it in the bind pose (roots count as 0): a card may not swing more
        /// than what lies under or beside it, place by place, so cards that overlap or share an edge move together. Every
        /// vertex votes inversely to the kernel mass around it, so a dense card does not outweigh a sparse one. The hold
        /// rises smoothly from 5 % of the votes coming from other cards to 35 % of them, so hair that lies alone keeps its
        /// own weights exactly; nothing ever swings more than before. Roots are never touched and upright cards (the
        /// fringe) are not in the field (B198). The radius is in bind units, 0 turns the field off; a dev build takes it
        /// from <c>--hair-field=R</c>. The radius is the trade: 0.10 closes HD Yuna's seam in the close-up (0.05 leaves it
        /// open and 0.07 leaves a speck in the first frame), and the smaller the radius, the less hair is held to a stiffer
        /// neighbour. The cards' mean instead of their least was tried three ways (plain, only beyond B198's root band, with
        /// the band held whole) and left that seam open: a free end lies over a rooted top end there, which stays at 0, so
        /// only the card over it can give way. Counting only the cards that lie on a vertex (parallel to it, or in front of
        /// or behind it along a normal) was tried too: at 0.10 it moved the sway kept by one point, so every card within
        /// reach counts.
        /// </summary>
        internal const float FieldDefaultRadius = 0.10f;
        private const float FieldOtherMin = 0.05f, FieldOtherFull = 0.35f;
        private static readonly float FieldDev = BuildFlavor.IsDev ? GameSettings.Float("hair-field", FieldDefaultRadius) : FieldDefaultRadius;
        /// <summary>Tests force a radius (0: off); otherwise the dev flag or the default.</summary>
        internal static float? FieldForced;
        internal static float FieldRadius => FieldForced ?? FieldDev;

        /// <summary>
        /// Clones <paramref name="source"/> (unless <paramref name="mutateInPlace"/> is true) and writes smooth
        /// 4-chain remastered hair weights into <c>UV4 = (wBack, wLeft)</c> and <c>UV5 = (wRight, wFront)</c> for
        /// qualifying alpha-masked head-bone hair submeshes of party character <paramref name="profile"/>.
        /// Every hair strand's scalp-attached root vertices are strictly pinned to 0 weight (zero offset from the
        /// skinned head bone), ramping smoothly as a quadratic cantilever along geodesic distance toward free tips.
        /// Opaque face/skin/eye/bandana/clothing submeshes, eyelashes, bone-seam vertices and non-head vertices stay at 0.
        /// Lane B246: the whole preparation run on one thread; the player reads, solves on a worker and writes
        /// (<see cref="ReadWeights"/>, <see cref="SolveWeights"/>, <see cref="WriteWeights"/>).
        /// </summary>
        internal static Mesh Prepare(
            Mesh source,
            Material[]? materials,
            bool[]? clothSubmeshes,
            PartyHairProfile profile,
            bool mutateInPlace,
            out PartyHairMeshInfo? info)
        {
            info = null;
            if (source == null || profile == null) return source!;
            long read = HairPrepCost.Mark();
            var input = ReadWeights(source, materials, clothSubmeshes);
            long solve = HairPrepCost.Mark();
            HairPrepCost.Add(HairPrepCost.WeightsRead, read);
            if (input == null) return source;
            var weights = SolveWeights(input, profile);
            long write = HairPrepCost.Mark();
            HairPrepCost.Add(HairPrepCost.WeightsSolve, solve);
            var result = WriteWeights(source, weights, mutateInPlace, out info);
            HairPrepCost.Add(HairPrepCost.WeightsWrite, write);
            return result;
        }

        /// <summary>
        /// What one mesh's materials are to the hair analysis, per submesh: none (no material entry), an ordinary
        /// material, an alpha cut at a threshold above 0.05 (a hair card or eyelashes), or the cloth shader.
        /// </summary>
        internal const byte MaterialNone = 0, MaterialPlain = 1, MaterialCut = 2, MaterialCloth = 3;

        /// <summary>
        /// Lane B246: what the strand analysis and the weight solve read from a mesh, captured in one pass on the
        /// main thread (<see cref="HairMeshData.Read"/>) so that everything after it is pure work on arrays.
        /// </summary>
        internal sealed class HairMeshData
        {
            internal readonly Vector3[] Vertices;
            internal readonly BoneWeight[] Weights;
            /// <summary>Each submesh's triangle indices (one per submesh).</summary>
            internal readonly int[][] Triangles;
            /// <summary>Per submesh, <see cref="MaterialNone"/>..<see cref="MaterialCloth"/>.</summary>
            internal readonly byte[] Materials;
            /// <summary>Per submesh, true where the game drives it as cloth (never hair).</summary>
            internal readonly bool[]? ClothSubmeshes;
            internal int SubmeshCount => Triangles.Length;
            internal int VertexCount => Vertices.Length;

            internal HairMeshData(Vector3[] vertices, BoneWeight[] weights, int[][] triangles, byte[] materials, bool[]? clothSubmeshes)
            {
                Vertices = vertices;
                Weights = weights;
                Triangles = triangles;
                Materials = materials;
                ClothSubmeshes = clothSubmeshes;
            }

            /// <summary>Main thread: every array the analysis reads, read once.</summary>
            internal static HairMeshData Read(Mesh source, Material[]? materials, bool[]? clothSubmeshes)
            {
                int subCount = source.subMeshCount;
                var triangles = new int[subCount][];
                var kinds = new byte[subCount];
                for (int s = 0; s < subCount; s++)
                {
                    triangles[s] = source.GetTriangles(s);
                    if (materials != null && s < materials.Length && materials[s] is { } mat)
                    {
                        kinds[s] = mat.shader != null && string.Equals(mat.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal)
                            ? MaterialCloth
                            : mat.HasProperty("_AlphaThreshold") && mat.GetFloat("_AlphaThreshold") > 0.05f ? MaterialCut : MaterialPlain;
                    }
                }
                return new HairMeshData(source.vertices, source.boneWeights, triangles, kinds, clothSubmeshes);
            }

            /// <summary>True when the submesh is a hair card candidate: not cloth, and cut at a threshold (or with no material).</summary>
            internal bool MayBeHair(int s) => Materials[s] != MaterialCloth && Materials[s] != MaterialPlain;

            /// <summary>True when the submesh cannot be opaque head skin (the game draws it as cloth, or it is alpha cut).</summary>
            internal bool IsNotOpaque(int s) => Materials[s] == MaterialCloth || Materials[s] == MaterialCut;
        }

        /// <summary>What the weight solve reads beyond the mesh: the bone matrices and the UV4/UV5 it keeps elsewhere.</summary>
        internal sealed class HairWeightsInput
        {
            internal readonly HairMeshData Mesh;
            internal readonly Matrix4x4[] Bindposes;
            /// <summary>Existing UV4 (<c>(x, y)</c> is the first guide pair), zero-filled where the mesh has none.</summary>
            internal readonly Vector2[] Uv4;
            internal readonly Vector2[] Uv5;

            internal HairWeightsInput(HairMeshData mesh, Matrix4x4[] bindposes, Vector2[] uv4, Vector2[] uv5)
            { Mesh = mesh; Bindposes = bindposes; Uv4 = uv4; Uv5 = uv5; }
        }

        /// <summary>The weight solve's result: the two guide channels and the hair metadata (null when no submesh qualified).</summary>
        internal sealed class HairWeights
        {
            internal readonly Vector2[] Uv4;
            internal readonly Vector2[] Uv5;
            internal readonly PartyHairMeshInfo Info;

            internal HairWeights(Vector2[] uv4, Vector2[] uv5, PartyHairMeshInfo info)
            { Uv4 = uv4; Uv5 = uv5; Info = info; }
        }

        /// <summary>
        /// Lane B246, main thread: reads a mesh for the weight solve. Null when the mesh cannot carry weights
        /// (no vertices, weights that do not match, no bindposes).
        /// </summary>
        internal static HairWeightsInput? ReadWeights(Mesh source, Material[]? materials, bool[]? clothSubmeshes)
        {
            var uv4List = new List<Vector2>(source.vertexCount);
            var uv5List = new List<Vector2>(source.vertexCount);
            source.GetUVs(4, uv4List);
            source.GetUVs(5, uv5List);
            var uv4 = new Vector4[uv4List.Count];
            var uv5 = new Vector4[uv5List.Count];
            for (int i = 0; i < uv4.Length; i++) uv4[i] = new Vector4(uv4List[i].x, uv4List[i].y, 0f, 0f);
            for (int i = 0; i < uv5.Length; i++) uv5[i] = new Vector4(uv5List[i].x, uv5List[i].y, 0f, 0f);
            return ReadWeights(HairMeshData.Read(source, materials, clothSubmeshes), source.bindposes, uv4, uv5);
        }

        /// <summary>
        /// Lane B246, worker: <see cref="ReadWeights(Mesh, Material[], bool[])"/> over arrays already read, as
        /// four-component channels give them back (<paramref name="uv4"/>, <paramref name="uv5"/>: null or shorter than
        /// the vertex count when the mesh has none there).
        /// </summary>
        internal static HairWeightsInput? ReadWeights(HairMeshData data, Matrix4x4[] binds, Vector4[]? uv4, Vector4[]? uv5)
        {
            int vCount = data.VertexCount;
            if (vCount == 0 || data.Weights.Length != vCount || binds.Length == 0) return null;

            // Preserve any existing UV4/UV5 channels on non-hair submeshes (e.g. PS2 cloth index UVs on channels 4/5).
            return new HairWeightsInput(data, binds,
                uv4 != null && uv4.Length == vCount ? ToVector2(uv4) : new Vector2[vCount],
                uv5 != null && uv5.Length == vCount ? ToVector2(uv5) : new Vector2[vCount]);
        }

        private static Vector2[] ToVector2(Vector4[] v)
        {
            var result = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++) result[i] = new Vector2(v[i].x, v[i].y);
            return result;
        }

        /// <summary>Pure work on arrays (lane B246: runs on a worker): the hair weights of one mesh.</summary>
        internal static HairWeights? SolveWeights(HairWeightsInput input, PartyHairProfile profile)
        {
            var src = input.Mesh;
            var verts = src.Vertices;
            int vCount = verts.Length;
            var weights = src.Weights;
            var binds = input.Bindposes;
            int subCount = src.SubmeshCount;
            var uv4 = input.Uv4;
            var uv5 = input.Uv5;
            bool[]? clothSubmeshes = src.ClothSubmeshes;

            // Global crown height in mesh bind space (-Y is up in FFX glTF bind pose).
            float globalMinY = float.MaxValue;
            for (int i = 0; i < vCount; i++)
                if (verts[i].y < globalMinY) globalMinY = verts[i].y;

            var candidateSubs = new List<int>(8);
            var boneTopAccum = new Dictionary<int, float>(16);

            for (int s = 0; s < subCount; s++)
            {
                // Skip PS2 cloth submeshes (already driven by ClothView).
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                // Only non-cloth alpha-masked hair card submeshes qualify (never opaque face/skin/eyes/bandana,
                // and never submeshes already bound to ClassicCloth displacement transfer such as swapped Wakka c105).
                if (!src.MayBeHair(s)) continue;

                var tris = src.Triangles[s];
                if (tris.Length < 3) continue;

                float minY = float.MaxValue, maxY = float.MinValue, maxZ = float.MinValue, maxAbsX = 0f;
                int uniqueTop = 0;
                var seen = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seen.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    if (p.z > maxZ) maxZ = p.z;
                    float ax = Mathf.Abs(p.x);
                    if (ax > maxAbsX) maxAbsX = ax;
                    if (p.y <= globalMinY + 2.3f)
                    {
                        uniqueTop++;
                        var bw = weights[vi];
                        if (bw.weight0 > 0f) Accum(boneTopAccum, bw.boneIndex0, bw.weight0);
                        if (bw.weight1 > 0f) Accum(boneTopAccum, bw.boneIndex1, bw.weight1);
                        if (bw.weight2 > 0f) Accum(boneTopAccum, bw.boneIndex2, bw.weight2);
                        if (bw.weight3 > 0f) Accum(boneTopAccum, bw.boneIndex3, bw.weight3);
                    }
                }

                if (uniqueTop < 24 || minY > globalMinY + 2.6f) continue;
                // Exclude front-of-face eyewear cards (e.g. Auron's sunglasses: small, narrow, purely in front of eyes).
                if (seen.Count < 140 && (maxY - minY) < 0.65f && maxZ < -1.0f && maxAbsX < 0.75f) continue;
                candidateSubs.Add(s);
            }

            if (candidateSubs.Count == 0 || boneTopAccum.Count == 0) return null;

            // Pick the Head bone: highest-weight bone among top-of-head vertices whose bind position sits near the head.
            int headBone = -1;
            float bestBoneScore = -1f;
            foreach (var kv in boneTopAccum)
            {
                int bi = kv.Key;
                if ((uint)bi >= (uint)binds.Length) continue;
                Matrix4x4 inv = binds[bi].inverse;
                Vector3 bpos = new Vector3(inv.m03, inv.m13, inv.m23);
                // Allow up to 4.6 units below crown (Wakka's upright pompadour extends 3.81 units above his head bone).
                if (Mathf.Abs(bpos.x) > 0.75f || bpos.y > globalMinY + 4.6f) continue;
                if (kv.Value > bestBoneScore)
                {
                    bestBoneScore = kv.Value;
                    headBone = bi;
                }
            }
            if (headBone < 0) return null;

            Matrix4x4 headInvBind = binds[headBone].inverse;
            Vector3 headPosBind = new Vector3(headInvBind.m03, headInvBind.m13, headInvBind.m23);

            // Analyze connected hair strand components and compute strictly root-pinned geodesic cantilever weights.
            // Lane B230 (d): Prepare only needs the weights and strand count; skip HairStrandComponent / Vertices / Normals.
            AnalyzeStrandsCore(
                src, headBone, headPosBind,
                candidateSubs, profile,
                buildComponents: false, includeGeometry: false,
                out int strandCount, out var vertexCantilever, out var vertexIsUpright, out var vertexInQualifyingSub);

            if (strandCount == 0) return null;

            var chainTipSum = new Vector3[PartyHairProfile.ChainCount];
            var chainTipWeight = new float[PartyHairProfile.ChainCount];
            var activeSubSet = new HashSet<int>();
            int weightedVerts = 0;

            for (int vi = 0; vi < vCount; vi++)
            {
                if (!vertexInQualifyingSub[vi]) continue;
                float cant = vertexCantilever[vi];
                if (cant <= 1e-5f)
                {
                    uv4[vi] = Vector2.zero;
                    uv5[vi] = Vector2.zero;
                    continue;
                }

                Vector3 p = verts[vi];
                Vector4 w = ComputeStrandVertexWeights(p, headPosBind, cant, vertexIsUpright[vi], profile);
                float sum = w.x + w.y + w.z + w.w;
                if (sum <= 1e-4f)
                {
                    uv4[vi] = Vector2.zero;
                    uv5[vi] = Vector2.zero;
                    continue;
                }

                uv4[vi] = new Vector2(w.x, w.y);
                uv5[vi] = new Vector2(w.z, w.w);
                weightedVerts++;

                if (w.x > 0.05f) { chainTipSum[0] += p * w.x; chainTipWeight[0] += w.x; }
                if (w.y > 0.05f) { chainTipSum[1] += p * w.y; chainTipWeight[1] += w.y; }
                if (w.z > 0.05f) { chainTipSum[2] += p * w.z; chainTipWeight[2] += w.z; }
                if (w.w > 0.05f) { chainTipSum[3] += p * w.w; chainTipWeight[3] += w.w; }
            }

            if (weightedVerts == 0) return null;

            // A strand can span several hair submeshes (review fix): every candidate submesh holding a weighted
            // vertex gets the runtime's displacement block, not only the submesh of a strand's first vertex.
            for (int ci = 0; ci < candidateSubs.Count; ci++)
            {
                int sub = candidateSubs[ci];
                var ctris = src.Triangles[sub];
                for (int ti = 0; ti < ctris.Length; ti++)
                {
                    int vi = ctris[ti];
                    if ((uint)vi >= (uint)vCount || !vertexInQualifyingSub[vi]) continue;
                    if (uv4[vi].x + uv4[vi].y + uv5[vi].x + uv5[vi].y > 1e-4f)
                    {
                        activeSubSet.Add(sub);
                        break;
                    }
                }
            }

            if (activeSubSet.Count == 0) return null;
            var qualifyingSubList = new List<int>(activeSubSet);
            qualifyingSubList.Sort();

            // Convert profile head-space offsets (Y-up) into mesh bind space (-Y is up, X mirrored).
            Vector3 headCenterBind = new Vector3(
                headPosBind.x - profile.HeadColliderOffset.x,
                headPosBind.y - profile.HeadColliderOffset.y,
                headPosBind.z + profile.HeadColliderOffset.z);

            var rootsBind = new Vector3[PartyHairProfile.ChainCount];
            var tipsBind = new Vector3[PartyHairProfile.ChainCount];
            for (int c = 0; c < PartyHairProfile.ChainCount; c++)
            {
                var ch = profile.Chains[c];
                Vector3 rBind = new Vector3(
                    headPosBind.x - ch.RootLocal.x,
                    headPosBind.y - ch.RootLocal.y,
                    headPosBind.z + ch.RootLocal.z);
                Vector3 fallbackTip = rBind + new Vector3(-ch.TipOffsetLocal.x, -ch.TipOffsetLocal.y, ch.TipOffsetLocal.z);
                Vector3 tBind = chainTipWeight[c] > 0.5f ? chainTipSum[c] / chainTipWeight[c] : fallbackTip;
                rootsBind[c] = rBind;
                tipsBind[c] = tBind;
            }

            return new HairWeights(uv4, uv5, new PartyHairMeshInfo(
                profile,
                headBone,
                binds[headBone],
                headCenterBind,
                rootsBind,
                tipsBind,
                qualifyingSubList.ToArray(),
                weightedVerts));
        }

        /// <summary>
        /// Lane B246, main thread: clones <paramref name="source"/> (unless <paramref name="mutateInPlace"/> is true) and
        /// gives it the solved guides. A null <paramref name="weights"/> (no hair to weight) returns the mesh unchanged.
        /// </summary>
        internal static Mesh WriteWeights(Mesh source, HairWeights? weights, bool mutateInPlace, out PartyHairMeshInfo? info)
        {
            info = null;
            if (weights == null) return source;
            long clone = HairPrepCost.Mark();
            Mesh dst = mutateInPlace ? source : UnityEngine.Object.Instantiate(source);
            if (!mutateInPlace) dst.name = source.name + " (PartyHair)";
            long uvs = HairPrepCost.Mark();
            HairPrepCost.Add(HairPrepCost.WeightsClone, clone);
            dst.SetUVs(4, weights.Uv4);
            dst.SetUVs(5, weights.Uv5);
            HairPrepCost.Add(HairPrepCost.WeightsUvs, uvs);
            info = weights.Info;
            return dst;
        }

        /// <summary>
        /// Lane B230 (a): alpha-masked head-region hair card submeshes skipped by <see cref="Prepare"/> only because
        /// <c>ClothView.BindDisplacement</c> drives their motion via <c>ClassicCloth</c> on swapped high-detail models
        /// (e.g. Wakka c105, Rikku c107). They keep cloth displacement (no double sway) and join the non-casting hair
        /// submesh set so hair cards stop shading hair beneath them. Opaque displaced parts (e.g. Lulu c106 bun) keep
        /// casting.
        /// </summary>
        internal static int[] FindDisplacedHairSubmeshes(
            Mesh source,
            Material[]? materials,
            bool[]? clothSubmeshes,
            int meshIndex,
            int[]? primitiveIndices,
            ModelDetail.ClothRetargetMap? clothRetarget,
            float? modelMinY = null)
        {
            if (source == null || materials == null || clothRetarget == null
                || clothRetarget.DisplacementTargets.Count == 0
                || meshIndex < 0 || primitiveIndices == null)
                return Array.Empty<int>();
            if (source.vertexCount == 0) return Array.Empty<int>();

            long read = HairPrepCost.Mark();
            var verts = source.vertices;
            HairPrepCost.Add(HairPrepCost.DisplacedRead, read);
            int subCount = Math.Min(source.subMeshCount, Math.Min(materials.Length, primitiveIndices.Length));
            var triangles = new int[subCount][];
            var alphaCut = new bool[subCount];
            for (int s = 0; s < subCount; s++)
            {
                triangles[s] = source.GetTriangles(s);
                var mat = materials[s];
                alphaCut[s] = mat != null && mat.HasProperty("_AlphaThreshold") && mat.GetFloat("_AlphaThreshold") > 0.05f;
            }
            return FindDisplacedHairSubmeshes(verts, triangles, clothSubmeshes, alphaCut, meshIndex, primitiveIndices, clothRetarget, modelMinY);
        }

        /// <summary>
        /// Lane B246, worker: the same four gates over arrays already read (<paramref name="triangles"/> and
        /// <paramref name="alphaCut"/>: one entry per submesh of the mesh, the second true where the submesh's material
        /// is an alpha cut).
        /// </summary>
        internal static int[] FindDisplacedHairSubmeshes(
            Vector3[] verts,
            int[][] triangles,
            bool[]? clothSubmeshes,
            bool[]? alphaCut,
            int meshIndex,
            int[] primitiveIndices,
            ModelDetail.ClothRetargetMap? clothRetarget,
            float? modelMinY = null)
        {
            if (clothRetarget == null || clothRetarget.DisplacementTargets.Count == 0)
                return Array.Empty<int>();
            int vCount = verts.Length;
            if (vCount == 0) return Array.Empty<int>();

            float globalMinY = modelMinY ?? float.MaxValue;
            for (int i = 0; i < vCount; i++)
                if (verts[i].y < globalMinY) globalMinY = verts[i].y;

            var found = new List<int>(4);
            int subCount = Math.Min(triangles.Length, primitiveIndices.Length);
            for (int s = 0; s < subCount; s++)
            {
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                if (!clothRetarget.TryGetDisplacementTarget(meshIndex, primitiveIndices[s], out _)) continue;
                if (alphaCut == null || s >= alphaCut.Length || !alphaCut[s]) continue;
                var tris = triangles[s];
                if (tris == null || tris.Length < 3) continue;

                float minY = float.MaxValue, maxY = float.MinValue, maxZ = float.MinValue, maxAbsX = 0f;
                int uniqueTop = 0;
                var seen = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seen.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    if (p.z > maxZ) maxZ = p.z;
                    float ax = Mathf.Abs(p.x);
                    if (ax > maxAbsX) maxAbsX = ax;
                    if (p.y <= globalMinY + 2.3f) uniqueTop++;
                }

                if (uniqueTop < 24 || minY > globalMinY + 2.6f) continue;
                if (seen.Count < 140 && (maxY - minY) < 0.65f && maxZ < -1.0f && maxAbsX < 0.75f) continue;
                found.Add(s);
            }
            return found.Count > 0 ? found.ToArray() : Array.Empty<int>();
        }

        /// <summary>
        /// Lane B198 / B230 (d): partitions qualifying hair submeshes into welded connected strand components,
        /// identifies each strand's scalp-attached root vertices (exact opaque-head contact, bone-seam boundaries,
        /// skull-base radial fans, and curved multi-bin root edges), and computes per-vertex geodesic quadratic
        /// cantilever weights strictly equal to 0 at every root vertex.
        /// <see cref="HairStrandComponent.Vertices"/> and <see cref="HairStrandComponent.Normals"/> (and the
        /// bind-pose surface normal pass behind them) are built only when <paramref name="includeGeometry"/> is true.
        /// </summary>
        internal static List<HairStrandComponent> AnalyzeStrands(
            Mesh source,
            Material[]? materials,
            bool[]? clothSubmeshes,
            int headBone,
            Vector3 headPosBind,
            IList<int> candidateSubmeshes,
            PartyHairProfile profile,
            out float[] vertexCantilever,
            out bool[] vertexIsUpright,
            out bool[] vertexInQualifyingSub,
            bool includeGeometry = false) =>
            AnalyzeStrandsCore(
                HairMeshData.Read(source, materials, clothSubmeshes), headBone, headPosBind,
                candidateSubmeshes, profile,
                buildComponents: true, includeGeometry: includeGeometry,
                out _, out vertexCantilever, out vertexIsUpright, out vertexInQualifyingSub);

        /// <summary>
        /// Lane B246: the same analysis over captured arrays (<see cref="HairMeshData"/>), so it can run on a worker.
        /// </summary>
        internal static List<HairStrandComponent> AnalyzeStrandsCore(
            HairMeshData source,
            int headBone,
            Vector3 headPosBind,
            IList<int> candidateSubmeshes,
            PartyHairProfile profile,
            bool buildComponents,
            bool includeGeometry,
            out int strandCount,
            out float[] vertexCantilever,
            out bool[] vertexIsUpright,
            out bool[] vertexInQualifyingSub)
        {
            var verts = source.Vertices;
            int vCount = verts.Length;
            var weights = source.Weights;
            bool[]? clothSubmeshes = source.ClothSubmeshes;
            strandCount = 0;
            vertexCantilever = new float[vCount];
            vertexIsUpright = new bool[vCount];
            vertexInQualifyingSub = new bool[vCount];
            var result = buildComponents ? new List<HairStrandComponent>(32) : new List<HairStrandComponent>(0);
            if (vCount == 0 || weights.Length != vCount || candidateSubmeshes.Count == 0) return result;

            // Build spatial hash of opaque head/scalp vertices (excluding cloth and alpha-masked hair submeshes).
            var candSet = new HashSet<int>();
            for (int i = 0; i < candidateSubmeshes.Count; i++) candSet.Add(candidateSubmeshes[i]);

            var opGrid = new Dictionary<long, List<Vector3>>(256);
            float opaqueMinY = float.MaxValue;
            int opaqueCount = 0;
            int subCount = source.SubmeshCount;
            for (int s = 0; s < subCount; s++)
            {
                if (candSet.Contains(s)) continue;
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                if (source.IsNotOpaque(s)) continue;

                var tris = source.Triangles[s];
                var seenOp = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seenOp.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y <= headPosBind.y + 1.5f
                        && Mathf.Abs(p.x - headPosBind.x) < 2.4f
                        && Mathf.Abs(p.z - headPosBind.z) < 2.4f)
                    {
                        if (p.y < opaqueMinY) opaqueMinY = p.y;
                        long ck = CellKey(p, OpaqueGridCell);
                        if (!opGrid.TryGetValue(ck, out var list))
                        {
                            list = new List<Vector3>(8);
                            opGrid[ck] = list;
                        }
                        list.Add(p);
                        opaqueCount++;
                    }
                }
            }
            bool hasOpaque = opaqueCount > 0;

            var vertexPinned = new bool[vCount];
            var hairCards = new List<HairCard>(result.Capacity);
            var heapDist = new List<float>(128);
            var heapNode = new List<int>(128);

            // Review fix (B198): one welded strand graph over ALL qualifying hair submeshes. A strand whose cards
            // cross a material seam (Tidus c001 subs 0/2, Wakka c105 subs 1/8: 1,124 and 840 coincident seam
            // vertex pairs) was analysed as two strands, the second one rooted (weight 0) at the material seam
            // while the first one's tip (weight up to 1) sat on the same spot, so the hair tore apart there.
            // Every hair submesh gets the same chain displacement at run time, so the strand is one piece.
            var isHead = new bool[vCount];
            var subOfVertex = new Dictionary<int, int>(1024);
            var subVerts = new List<int>(1024);
            var trisList = new List<int>(4096);
            int headVertCount = 0;
            for (int csi = 0; csi < candidateSubmeshes.Count; csi++)
            {
                int cs = candidateSubmeshes[csi];
                var ctris = source.Triangles[cs];
                if (ctris.Length < 3) continue;

                var csVerts = new List<int>(ctris.Length / 2);
                var csSeen = new HashSet<int>();
                int csHead = 0;
                for (int ti = 0; ti < ctris.Length; ti++)
                {
                    int vi = ctris[ti];
                    if ((uint)vi >= (uint)vCount || !csSeen.Add(vi)) continue;
                    csVerts.Add(vi);
                    if (BoneWeightFor(weights[vi], headBone) >= 0.70f && verts[vi].y <= headPosBind.y + 3.2f)
                        csHead++;
                }
                if (csHead < 16) continue;
                trisList.AddRange(ctris);
                for (int si = 0; si < csVerts.Count; si++)
                {
                    int vi = csVerts[si];
                    if (subOfVertex.ContainsKey(vi)) continue;
                    subOfVertex[vi] = cs;
                    subVerts.Add(vi);
                    if (BoneWeightFor(weights[vi], headBone) >= 0.70f && verts[vi].y <= headPosBind.y + 3.2f)
                    {
                        isHead[vi] = true;
                        vertexInQualifyingSub[vi] = true;
                        headVertCount++;
                    }
                }
            }

            if (headVertCount >= 16)
            {
                var tris = trisList.ToArray();

                // Any head-weighted vertex sharing a triangle with a non-head-weighted vertex is a bone seam -> must stay pinned.
                var seamVerts = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                    if ((uint)a >= (uint)vCount || (uint)b >= (uint)vCount || (uint)c >= (uint)vCount) continue;
                    bool ha = isHead[a], hb = isHead[b], hc = isHead[c];
                    if ((ha || hb || hc) && !(ha && hb && hc))
                    {
                        if (ha) seamVerts.Add(a);
                        if (hb) seamVerts.Add(b);
                        if (hc) seamVerts.Add(c);
                    }
                }

                // Weld head-weighted vertices within WeldTol (2e-3) checking 3x3x3 neighbor cells so pairs
                // straddling a grid plane never split double-sided or UV-seam hair cards.
                var weldGrid = new Dictionary<long, List<int>>(headVertCount);
                var v2w = new Dictionary<int, int>(headVertCount);
                var w2v = new List<List<int>>(headVertCount);
                var wPos = new List<Vector3>(headVertCount);
                var wSeam = new List<bool>(headVertCount);
                const float weldTolSq = WeldTol * WeldTol;

                for (int si = 0; si < subVerts.Count; si++)
                {
                    int vi = subVerts[si];
                    if (!isHead[vi]) continue;
                    Vector3 p = verts[vi];
                    int wi = FindOrAddWeldedVertex(p, weldGrid, wPos, w2v, wSeam, weldTolSq);
                    v2w[vi] = wi;
                    w2v[wi].Add(vi);
                    if (seamVerts.Contains(vi)) wSeam[wi] = true;
                }

                int wCount = wPos.Count;
                var adj = new List<int>[wCount];
                for (int i = 0; i < wCount; i++) adj[i] = new List<int>(6);
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    if (!v2w.TryGetValue(tris[ti], out int a)
                        || !v2w.TryGetValue(tris[ti + 1], out int b)
                        || !v2w.TryGetValue(tris[ti + 2], out int c))
                        continue;
                    AddEdge(adj, a, b);
                    AddEdge(adj, b, c);
                    AddEdge(adj, c, a);
                }

                // Lane B227 / B230 (d): each welded vertex's surface normal, only built when tests ask for
                // HairStrandComponent.Vertices/Normals (ApplyField uses distance only). Faces count with their area,
                // each turned to the side of the first face met at the vertex, so double-sided cards do not cancel.
                Vector3[]? wNormal = null;
                if (buildComponents && includeGeometry)
                {
                    wNormal = new Vector3[wCount];
                    var firstFace = new Vector3[wCount];
                    void AddNormal(int u, Vector3 dir, float area)
                    {
                        if (firstFace[u].sqrMagnitude < 0.5f) firstFace[u] = dir;
                        wNormal[u] += Vector3.Dot(dir, firstFace[u]) >= 0f ? dir * area : -dir * area;
                    }
                    for (int ti = 0; ti < tris.Length; ti += 3)
                    {
                        if (!v2w.TryGetValue(tris[ti], out int a)
                            || !v2w.TryGetValue(tris[ti + 1], out int b)
                            || !v2w.TryGetValue(tris[ti + 2], out int c))
                            continue;
                        Vector3 face = Vector3.Cross(wPos[b] - wPos[a], wPos[c] - wPos[a]);
                        float area = face.magnitude;
                        if (area < 1e-10f) continue;
                        Vector3 dir = face / area;
                        AddNormal(a, dir, area);
                        AddNormal(b, dir, area);
                        AddNormal(c, dir, area);
                    }
                    for (int i = 0; i < wCount; i++) wNormal[i] = wNormal[i].sqrMagnitude > 1e-12f ? wNormal[i].normalized : firstFace[i];
                }

                var seen = new bool[wCount];
                var q = new Queue<int>(64);
                var geoDist = new float[wCount];
                for (int i = 0; i < wCount; i++) geoDist[i] = float.PositiveInfinity;

                for (int start = 0; start < wCount; start++)
                {
                    if (seen[start]) continue;
                    seen[start] = true;
                    q.Enqueue(start);
                    var comp = new List<int>(32);
                    while (q.Count > 0)
                    {
                        int u = q.Dequeue();
                        comp.Add(u);
                        var nbs = adj[u];
                        for (int ni = 0; ni < nbs.Count; ni++)
                        {
                            int nb = nbs[ni];
                            if (!seen[nb]) { seen[nb] = true; q.Enqueue(nb); }
                        }
                    }

                    int n = comp.Count;
                    if (n < 4) continue;

                    float minX = float.MaxValue, maxX = float.MinValue;
                    float minY = float.MaxValue, maxY = float.MinValue;
                    float minZ = float.MaxValue, maxZ = float.MinValue;
                    float sumZ = 0f;
                    for (int ci = 0; ci < n; ci++)
                    {
                        Vector3 p = wPos[comp[ci]];
                        if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                        if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
                        if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
                        sumZ += p.z;
                    }

                    float h = maxY - minY;
                    float dxSpan = maxX - minX;
                    float dzSpan = maxZ - minZ;
                    float horizSpan = Mathf.Sqrt(dxSpan * dxSpan + dzSpan * dzSpan);
                    float ext = Mathf.Sqrt(dxSpan * dxSpan + h * h + dzSpan * dzSpan);

                    // Exclude degenerate shards, front-of-face eyelashes/brows, and lower-body/collar fringes.
                    if (ext < 0.25f) continue;
                    if (h < 0.18f && maxZ < headPosBind.z - 0.55f && (!hasOpaque || minY > opaqueMinY + 0.35f)) continue;
                    if (minY > headPosBind.y + 0.45f) continue;

                    var dOp = new float[n];
                    float minOp = float.MaxValue, maxOp = 0f;
                    var sharedIdx = new List<int>(16);
                    for (int ci = 0; ci < n; ci++)
                    {
                        float d = hasOpaque ? DistOpaque(wPos[comp[ci]], opGrid, OpaqueGridCell) : 999f;
                        dOp[ci] = d;
                        if (d < minOp) minOp = d;
                        if (d > maxOp) maxOp = d;
                        if (d <= ExactScalpEps) sharedIdx.Add(ci);
                    }

                    // Determine growth orientation (upright/outward spike vs hanging lock).
                    var yOrder = new int[n];
                    for (int ci = 0; ci < n; ci++) yOrder[ci] = ci;
                    Array.Sort(yOrder, (ia, ib) => wPos[comp[ia]].y.CompareTo(wPos[comp[ib]].y));
                    int k25 = Math.Max(1, n / 4);
                    float opTop = 0f, opBot = 0f;
                    for (int k = 0; k < k25; k++)
                    {
                        opTop += dOp[yOrder[k]];
                        opBot += dOp[yOrder[n - 1 - k]];
                    }
                    opTop /= k25;
                    opBot /= k25;

                    bool isUpright = false;
                    if (profile.UprightCrown)
                    {
                        isUpright = minY < headPosBind.y - profile.UprightRootAboveHead;
                    }
                    else if (hasOpaque && minY <= opaqueMinY + 0.35f)
                    {
                        isUpright = (minY < opaqueMinY - 0.15f && opBot < opTop - 0.04f)
                            || (opTop > opBot + 0.12f && opTop > 0.20f);
                    }

                    // Collect strictly-pinned scalp-root vertices for this strand component.
                    var roots = new HashSet<int>();
                    for (int ci = 0; ci < n; ci++)
                        if (wSeam[comp[ci]]) roots.Add(comp[ci]);
                    for (int k = 0; k < sharedIdx.Count; k++)
                        roots.Add(comp[sharedIdx[k]]);

                    if (sharedIdx.Count >= 2)
                    {
                        // Exact scalp-welded hairline (e.g. Rikku c007 fringe, Yuna c002, Auron c003, Kimahri, Wakka).
                        // Wide HD hair shells (e.g. Lulu c106 forehead bangs, Rikku c107 outer temple cards) can have
                        // only a handful of exact scalp contacts at one side while the rest of their curved hairline sits
                        // slightly off the opaque head (0.02..0.14 units). Supplement unpinned bins near the scalp without
                        // pinning swept-up free tips far off the skull (e.g. Auron c003 dOp ~ 0.29).
                        if (hasOpaque && horizSpan > 0.40f && n >= 12)
                        {
                            AnchorMultiBinHairline(
                                comp, wPos, dOp, n, minX, maxX, minY, maxY, minZ, maxZ, h, dxSpan, dzSpan, horizSpan,
                                isUpright, onlyUnpinnedBins: true, maxScalpDist: 0.16f, roots);
                        }
                    }
                    else if (hasOpaque && minOp < 0.10f && maxOp > minOp + 0.28f && opTop > 0.25f && opBot > 0.25f)
                    {
                        // 3D radial fan emerging from skull (e.g. Rikku c007 ponytail spikes fanning up and down).
                        float cut = minOp + 0.06f;
                        for (int ci = 0; ci < n; ci++)
                            if (dOp[ci] <= cut) roots.Add(comp[ci]);
                    }
                    else
                    {
                        // Outer-layer strand card: anchor root boundary (multi-bin for wide curved hairlines like c107/c106/c102).
                        if (horizSpan > 0.45f && n >= 12)
                        {
                            AnchorMultiBinHairline(
                                comp, wPos, dOp, n, minX, maxX, minY, maxY, minZ, maxZ, h, dxSpan, dzSpan, horizSpan,
                                isUpright, onlyUnpinnedBins: false, maxScalpDist: float.PositiveInfinity, roots);
                        }

                        // Always also anchor the primary root end of the component.
                        float band = Mathf.Clamp(h * 0.15f, 0.04f, 0.16f);
                        for (int ci = 0; ci < n; ci++)
                        {
                            float py = wPos[comp[ci]].y;
                            if (isUpright ? py >= maxY - band : py <= minY + band)
                                roots.Add(comp[ci]);
                        }
                    }

                    // For Wakka upright crown, strictly pin everything at or below the bandana line.
                    if (profile.UprightCrown && isUpright)
                    {
                        float bandanaY = headPosBind.y - profile.UprightRootAboveHead;
                        for (int ci = 0; ci < n; ci++)
                            if (wPos[comp[ci]].y >= bandanaY) roots.Add(comp[ci]);
                    }

                    if (roots.Count == 0) continue;

                    // Multi-source Dijkstra along welded edges from roots (binary min-heap, zero per-step allocations).
                    heapDist.Clear();
                    heapNode.Clear();
                    foreach (int r in roots)
                    {
                        geoDist[r] = 0f;
                        HeapPush(heapDist, heapNode, 0f, r);
                    }

                    while (heapNode.Count > 0)
                    {
                        HeapPop(heapDist, heapNode, out float d, out int u);
                        if (d > geoDist[u]) continue;
                        Vector3 pu = wPos[u];
                        var nbs = adj[u];
                        for (int ni = 0; ni < nbs.Count; ni++)
                        {
                            int nb = nbs[ni];
                            float nd = d + Vector3.Distance(pu, wPos[nb]);
                            if (nd < geoDist[nb])
                            {
                                geoDist[nb] = nd;
                                HeapPush(heapDist, heapNode, nd, nb);
                            }
                        }
                    }

                    float maxGeo = 0f;
                    for (int ci = 0; ci < n; ci++)
                    {
                        float gd = geoDist[comp[ci]];
                        if (float.IsFinite(gd) && gd > maxGeo) maxGeo = gd;
                    }
                    if (maxGeo < 0.08f) continue;

                    float lenScale = Mathf.Clamp01(maxGeo / RefStrandGeoLen);
                    float invSpan = 1f / Mathf.Max(maxGeo, 0.20f);
                    float tipCut = maxGeo * 0.80f;

                    var rootOrig = buildComponents ? new List<int>(roots.Count * 2) : null;
                    var tipOrig = buildComponents ? new List<int>(n) : null;

                    for (int ci = 0; ci < n; ci++)
                    {
                        int u = comp[ci];
                        float gd = geoDist[u];
                        float cant = 0f;
                        if (float.IsFinite(gd) && gd > 1e-5f)
                        {
                            float t = Mathf.Clamp01(gd * invSpan);
                            cant = t * t * lenScale;
                        }

                        var orig = w2v[u];
                        bool isRoot = roots.Contains(u);
                        bool isTip = buildComponents && float.IsFinite(gd) && gd >= tipCut;
                        for (int oi = 0; oi < orig.Count; oi++)
                        {
                            int vi = orig[oi];
                            if (isRoot)
                            {
                                // Roots take strict precedence over any duplicate overlap across submeshes.
                                vertexPinned[vi] = true;
                                vertexCantilever[vi] = 0f;
                                rootOrig?.Add(vi);
                            }
                            else if (!vertexPinned[vi] && cant > vertexCantilever[vi])
                            {
                                vertexCantilever[vi] = cant;
                                vertexIsUpright[vi] = isUpright;
                            }
                            if (isTip) tipOrig!.Add(vi);
                        }
                    }

                    // Lane B227, the field: the card as the pass after this loop reads it; its component is built
                    // after that pass when requested.
                    var card = new HairCard(
                        comp, roots, subOfVertex[w2v[comp[0]][0]],
                        rootOrig != null ? rootOrig.ToArray() : Array.Empty<int>(),
                        tipOrig != null ? tipOrig.ToArray() : Array.Empty<int>(),
                        isUpright,
                        (sumZ / n) < headPosBind.z - 0.15f, sharedIdx.Count, maxGeo);
                    hairCards.Add(card);
                }

                strandCount = hairCards.Count;
                // Lane B227, the field: one amplitude for a position.
                ApplyField(hairCards, wPos, w2v, vertexPinned, vertexCantilever);
                if (buildComponents)
                {
                    for (int i = 0; i < hairCards.Count; i++)
                    {
                        var c = hairCards[i];
                        int[]? vertsArr = null;
                        Vector3[]? normsArr = null;
                        if (includeGeometry && wNormal != null)
                        {
                            var cardVertices = new List<int>(c.Comp.Count * 2);
                            var cardNormals = new List<Vector3>(c.Comp.Count * 2);
                            for (int k = 0; k < c.Comp.Count; k++)
                                foreach (int vi in w2v[c.Comp[k]])
                                {
                                    cardVertices.Add(vi); cardNormals.Add(wNormal[c.Comp[k]]);
                                }
                            vertsArr = cardVertices.ToArray();
                            normsArr = cardNormals.ToArray();
                        }
                        result.Add(new HairStrandComponent(
                            c.Submesh, c.RootOrig, c.TipOrig, c.Upright, c.Front, c.Shared, c.MaxGeo,
                            c.FieldCount, c.FieldShift, vertsArr, normsArr));
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Lane B227: one welded hair card as <see cref="ApplyField"/> reads it, carrying what its
        /// <see cref="HairStrandComponent"/> is built from.
        /// </summary>
        private sealed class HairCard
        {
            public readonly List<int> Comp;
            public readonly HashSet<int> Roots;
            public readonly int Submesh;
            public readonly int[] RootOrig;
            public readonly int[] TipOrig;
            public readonly bool Upright;
            public readonly bool Front;
            public readonly int Shared;
            public readonly float MaxGeo;
            /// <summary>Lane B227, the field: the card's free vertices that took it, and the mean of their shifts.</summary>
            public int FieldCount;
            public float FieldShift;
            public HairCard(
                List<int> comp,
                HashSet<int> roots,
                int submesh,
                int[] rootOrig,
                int[] tipOrig,
                bool upright,
                bool front,
                int shared,
                float maxGeo)
            {
                Comp = comp;
                Roots = roots;
                Submesh = submesh;
                RootOrig = rootOrig;
                TipOrig = tipOrig;
                Upright = upright;
                Front = front;
                Shared = shared;
                MaxGeo = maxGeo;
            }
        }

        /// <summary>
        /// Lane B227, the field (see <see cref="FieldDefaultRadius"/>). <paramref name="cards"/> are the welded hair cards
        /// with <paramref name="wPos"/> their bind positions and
        /// <paramref name="w2v"/> the mesh vertices behind each; <paramref name="cant"/> holds each vertex's own weight and
        /// takes the field. For every free vertex of a hanging card other hanging card within reach of it gets a
        /// local average of its weights (roots 0), every vertex voting inversely to the kernel mass around it; the least of
        /// these averages is what may swing there. The vertex comes down from its own weight to it as the votes from those
        /// cards rise from <see cref="FieldOtherMin"/> to <see cref="FieldOtherFull"/> of all votes; it never goes up. Roots
        /// are never touched. Returns the number of vertices changed.
        /// </summary>
        private static int ApplyField(
            IReadOnlyList<HairCard> cards,
            List<Vector3> wPos,
            List<List<int>> w2v,
            bool[] pinned,
            float[] cant)
        {
            float sigma = FieldRadius;
            if (sigma <= 1e-4f || cards.Count < 2) return 0;
            float reach = 2.5f * sigma, reach2 = reach * reach, cell = 1.25f * sigma, inv = 1f / (2f * sigma * sigma);
            int n = wPos.Count;
            var cardOf = new int[n];
            for (int i = 0; i < n; i++) cardOf[i] = -1;
            var member = new List<int>(n); var own = new List<float>(n);
            var grid = new Dictionary<long, List<int>>(n / 4 + 8);
            for (int ci = 0; ci < cards.Count; ci++)
            {
                if (cards[ci].Upright) continue;
                for (int k = 0; k < cards[ci].Comp.Count; k++)
                {
                    int u = cards[ci].Comp[k];
                    cardOf[u] = ci;
                    int first = w2v[u][0];
                    member.Add(u);
                    own.Add(pinned[first] ? 0f : Mathf.Clamp01(cant[first]));
                    long key = CellKey(wPos[u], cell);
                    if (!grid.TryGetValue(key, out var inCell)) grid.Add(key, inCell = new List<int>(8));
                    inCell.Add(member.Count - 1);
                }
            }
            int count = member.Count;
            var mass = new float[count];       // the kernel mass around a vertex: its vote is g / mass, so a dense card does not outweigh a sparse one
            var sumK = new float[count]; var sumOther = new float[count]; var low = new float[count];
            var cardK = new float[cards.Count]; var cardW = new float[cards.Count]; var touched = new List<int>(16);
            var near = new List<int>(512);
            void BuildNear(Vector3 c0)
            {
                near.Clear();
                int cx = Mathf.FloorToInt(c0.x / cell), cy = Mathf.FloorToInt(c0.y / cell), cz = Mathf.FloorToInt(c0.z / cell);
                for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                for (int dz = -2; dz <= 2; dz++)
                    if (grid.TryGetValue(PackCellKey(cx + dx, cy + dy, cz + dz), out var around)) near.AddRange(around);
            }
            foreach (var kv in grid)
            {
                BuildNear(wPos[member[kv.Value[0]]]);
                foreach (int i in kv.Value)
                {
                    Vector3 p = wPos[member[i]];
                    for (int j = 0; j < near.Count; j++)
                    {
                        float d2 = (p - wPos[member[near[j]]]).sqrMagnitude;
                        if (d2 <= reach2) mass[near[j]] += Mathf.Exp(-d2 * inv);
                    }
                }
            }
            foreach (var kv in grid)
            {
                BuildNear(wPos[member[kv.Value[0]]]);
                foreach (int i in kv.Value)
                {
                    Vector3 p = wPos[member[i]]; int u = member[i], card = cardOf[u];
                    float k = 0f, otherK = 0f, least = float.PositiveInfinity;
                    touched.Clear();
                    for (int j = 0; j < near.Count; j++)
                    {
                        int m = near[j], v = member[m];
                        Vector3 offset = p - wPos[v];
                        float d2 = offset.sqrMagnitude;
                        if (d2 > reach2) continue;
                        int c = cardOf[v];
                        float g = Mathf.Exp(-d2 * inv) / Mathf.Max(mass[m], 1e-12f);
                        if (cardK[c] == 0f) touched.Add(c);
                        cardK[c] += g; cardW[c] += g * own[m];
                    }
                    foreach (int c in touched)
                    {
                        float average = cardW[c] / cardK[c];
                        if (average < least) least = average;
                        k += cardK[c];
                        if (c != card) otherK += cardK[c];
                        cardK[c] = 0f; cardW[c] = 0f;
                    }
                    sumK[i] = k; sumOther[i] = otherK;
                    low[i] = k > 1e-12f ? least : own[i];
                }
            }
            int changed = 0;
            for (int i = 0; i < count; i++)
            {
                if (sumK[i] <= 1e-12f) continue;
                float b = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((sumOther[i] / sumK[i] - FieldOtherMin) / (FieldOtherFull - FieldOtherMin)));
                if (b <= 1e-4f) continue;
                var card = cards[cardOf[member[i]]];
                foreach (int vi in w2v[member[i]])
                {
                    if (pinned[vi] || cant[vi] <= 0f) continue;
                    float before = cant[vi];
                    float after = before + b * Mathf.Min(0f, low[i] - before);
                    if (Mathf.Abs(after - before) <= 1e-5f) continue;
                    cant[vi] = after;
                    changed++;
                    card.FieldCount++; card.FieldShift += before - after;
                }
            }
            return changed;
        }

        /// <summary>
        /// Distributes a per-vertex root-pinned cantilever amplitude <paramref name="cantilever"/> smoothly across
        /// the 4 directional hair chains <c>(wBack, wLeft, wRight, wFront)</c> using raised-cosine angular lobes.
        /// Strictly returns <see cref="Vector4.zero"/> when <paramref name="cantilever"/> is 0 (root vertices).
        /// </summary>
        internal static Vector4 ComputeStrandVertexWeights(
            Vector3 pBind,
            Vector3 headPosBind,
            float cantilever,
            bool isUprightComponent,
            PartyHairProfile profile)
        {
            if (cantilever <= 1e-5f) return Vector4.zero;

            // Relative to head center in glTF/character-front convention:
            // dx > 0 is character's right (since mesh bind X is glTFast-mirrored), dz > 0 is back, dz < 0 is front.
            float dx = -(pBind.x - headPosBind.x);
            float dz = pBind.z - headPosBind.z;
            float horizR = Mathf.Sqrt(dx * dx + dz * dz);

            float nx = horizR > 1e-4f ? dx / horizR : 0f;
            float nz = horizR > 1e-4f ? dz / horizR : 1f;
            float aBack = Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * nz), 1.5f);
            float aFront = Mathf.Pow(Mathf.Clamp01(0.5f - 0.5f * nz), 1.5f) * profile.FrontWeightScale;
            float aLeft = Mathf.Pow(Mathf.Clamp01(0.5f - 0.5f * nx), 1.5f);
            float aRight = Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * nx), 1.5f);

            if (profile.UprightCrown)
            {
                if (isUprightComponent)
                {
                    float sumU = aLeft + aRight + aFront + 1e-5f;
                    return new Vector4(0f, cantilever * (aLeft / sumU), cantilever * (aRight / sumU), cantilever * (aFront / sumU));
                }
                if (dz > 0.05f && pBind.y > headPosBind.y - 0.2f)
                {
                    float backGate = Mathf.Clamp01((dz - 0.05f) / 0.35f);
                    return new Vector4(cantilever * backGate, 0f, 0f, 0f);
                }
                return Vector4.zero;
            }

            float total = aBack + aLeft + aRight + aFront;
            if (total <= 1e-5f) return Vector4.zero;
            float norm = Mathf.Clamp01(cantilever) / total;
            return new Vector4(aBack * norm, aLeft * norm, aRight * norm, aFront * norm);
        }

        /// <summary>
        /// Pure single-point fallback weight function in mesh bind space (<c>-Y</c> up, <c>-Z</c> face front) kept for
        /// point-level profile unit tests; full mesh preparation uses <see cref="AnalyzeStrands"/> +
        /// <see cref="ComputeStrandVertexWeights"/> so every strand's scalp root is strictly pinned at 0.
        /// </summary>
        internal static Vector4 ComputeVertexWeights(
            Vector3 pBind,
            Vector3 headPosBind,
            float hairMinY,
            float hairMaxY,
            PartyHairProfile profile)
        {
            if (profile.UprightCrown)
            {
                float rootY = headPosBind.y - profile.UprightRootAboveHead;
                if (pBind.y < rootY)
                {
                    float span = Mathf.Max(rootY - hairMinY, 0.5f);
                    float t = Mathf.Clamp01((rootY - pBind.y) / span);
                    return ComputeStrandVertexWeights(pBind, headPosBind, t * t, isUprightComponent: true, profile);
                }
                float napeRootY = headPosBind.y - 0.2f;
                if (pBind.z - headPosBind.z > 0.05f && pBind.y > napeRootY)
                {
                    float napeSpan = Mathf.Max(hairMaxY - napeRootY, 0.4f);
                    float t = Mathf.Clamp01((pBind.y - napeRootY) / napeSpan);
                    return ComputeStrandVertexWeights(pBind, headPosBind, t * t, isUprightComponent: false, profile);
                }
                return Vector4.zero;
            }

            float pinY = hairMinY + profile.CrownPinDepth;
            if (pBind.y <= pinY) return Vector4.zero;
            float hangSpan = Mathf.Max(hairMaxY - pinY, 0.5f);
            float tDown = Mathf.Clamp01((pBind.y - pinY) / hangSpan);
            return ComputeStrandVertexWeights(pBind, headPosBind, tDown * tDown, isUprightComponent: false, profile);
        }

        private static void HeapPush(List<float> dists, List<int> nodes, float d, int node)
        {
            int i = dists.Count;
            dists.Add(d);
            nodes.Add(node);
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (dists[parent] <= d) break;
                dists[i] = dists[parent];
                nodes[i] = nodes[parent];
                i = parent;
            }
            dists[i] = d;
            nodes[i] = node;
        }

        private static void HeapPop(List<float> dists, List<int> nodes, out float d, out int node)
        {
            d = dists[0];
            node = nodes[0];
            int last = dists.Count - 1;
            float ld = dists[last];
            int ln = nodes[last];
            dists.RemoveAt(last);
            nodes.RemoveAt(last);
            if (last == 0) return;

            int i = 0;
            while (true)
            {
                int l = (i << 1) + 1;
                if (l >= last) break;
                int r = l + 1;
                int best = (r < last && dists[r] < dists[l]) ? r : l;
                if (ld <= dists[best]) break;
                dists[i] = dists[best];
                nodes[i] = nodes[best];
                i = best;
            }
            dists[i] = ld;
            nodes[i] = ln;
        }

        private static void AddEdge(List<int>[] adj, int a, int b)
        {
            if (a == b) return;
            if (!adj[a].Contains(b)) adj[a].Add(b);
            if (!adj[b].Contains(a)) adj[b].Add(a);
        }

        private static void AnchorMultiBinHairline(
            List<int> comp,
            List<Vector3> wPos,
            float[] dOp,
            int n,
            float minX, float maxX, float minY, float maxY, float minZ, float maxZ,
            float h, float dxSpan, float dzSpan, float horizSpan,
            bool isUpright,
            bool onlyUnpinnedBins,
            float maxScalpDist,
            HashSet<int> roots)
        {
            int bins = Mathf.Clamp(Mathf.CeilToInt(horizSpan / 0.16f), 2, 12);
            var binMinY = new float[bins];
            var binMaxY = new float[bins];
            var binCnt = new int[bins];
            var binHasRoot = new bool[bins];
            for (int b = 0; b < bins; b++) { binMinY[b] = float.MaxValue; binMaxY[b] = float.MinValue; }

            bool useX = dxSpan >= dzSpan;
            float axisMin = useX ? minX : minZ;
            float axisSpan = Mathf.Max(useX ? dxSpan : dzSpan, 1e-4f);
            var binOf = new int[n];
            for (int ci = 0; ci < n; ci++)
            {
                Vector3 p = wPos[comp[ci]];
                float coord = useX ? p.x : p.z;
                int b = Mathf.Clamp((int)(((coord - axisMin) / axisSpan) * bins), 0, bins - 1);
                binOf[ci] = b;
                binCnt[b]++;
                if (p.y < binMinY[b]) binMinY[b] = p.y;
                if (p.y > binMaxY[b]) binMaxY[b] = p.y;
                if (roots.Contains(comp[ci])) binHasRoot[b] = true;
            }

            for (int ci = 0; ci < n; ci++)
            {
                int b = binOf[ci];
                if (onlyUnpinnedBins && binHasRoot[b]) continue;
                if (binCnt[b] < 2) continue;
                float bSpan = binMaxY[b] - binMinY[b];
                if (bSpan < 0.20f) continue;
                // Reject flared tip bins whose entire range sits in the far tip half of the strand.
                if (isUpright ? binMaxY[b] < maxY - 0.45f * h : binMinY[b] > minY + 0.45f * h)
                    continue;
                if (dOp[ci] > maxScalpDist) continue;
                float bBand = Mathf.Clamp(bSpan * 0.15f, 0.04f, 0.14f);
                float py = wPos[comp[ci]].y;
                if (isUpright ? py >= binMaxY[b] - bBand : py <= binMinY[b] + bBand)
                    roots.Add(comp[ci]);
            }
        }

        /// <summary>
        /// Computes a per-vertex geodesic scalp-root pin multiplier in <c>[0, 1]</c> for swapped high-detail
        /// displacement-target hair submeshes (used by <c>HighDetailClothRetarget.ApplyDisplacementUvs</c>).
        /// Vertices touching the opaque head/scalp mesh (<c>d &lt;= 0.025</c>) or bone seams get strictly <c>0</c>,
        /// ramping smoothly as <c>t^2</c> to <c>1</c> over <c>0.50</c> geodesic units so free hair tips retain
        /// their full cluster displacement while scalp roots stay fixed.
        /// </summary>
        internal static float[] ComputeDisplacementRootPinFactors(
            Mesh source,
            int headBone,
            HashSet<int> targetSubmeshes)
        {
            int subCount = source.subMeshCount;
            var triangles = new int[subCount][];
            for (int s = 0; s < subCount; s++) triangles[s] = source.GetTriangles(s);
            return ComputeDisplacementRootPinFactors(source.vertices, source.boneWeights, source.bindposes, triangles,
                headBone, targetSubmeshes);
        }

        /// <summary>
        /// Lane B246, worker: the same factors over arrays already read (<paramref name="triangles"/>: one entry per
        /// submesh of the mesh).
        /// </summary>
        internal static float[] ComputeDisplacementRootPinFactors(
            Vector3[] verts,
            BoneWeight[] weights,
            Matrix4x4[] binds,
            int[][] triangles,
            int headBone,
            HashSet<int> targetSubmeshes)
        {
            int vCount = verts.Length;
            var factors = new float[vCount];
            for (int i = 0; i < vCount; i++) factors[i] = 1f;
            if (vCount == 0 || headBone < 0 || targetSubmeshes.Count == 0) return factors;
            if (weights.Length != vCount || headBone >= binds.Length) return factors;

            Matrix4x4 headInv = binds[headBone].inverse;
            Vector3 headPosBind = new Vector3(headInv.m03, headInv.m13, headInv.m23);

            // Collect opaque head/scalp reference vertices from non-target submeshes near the head.
            var opGrid = new Dictionary<long, List<Vector3>>(256);
            int opaqueCount = 0;
            for (int s = 0; s < triangles.Length; s++)
            {
                if (targetSubmeshes.Contains(s)) continue;
                var tris = triangles[s];
                var seenOp = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seenOp.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y <= headPosBind.y + 1.5f
                        && Mathf.Abs(p.x - headPosBind.x) < 2.4f
                        && Mathf.Abs(p.z - headPosBind.z) < 2.4f)
                    {
                        long ck = CellKey(p, OpaqueGridCell);
                        if (!opGrid.TryGetValue(ck, out var list))
                        {
                            list = new List<Vector3>(8);
                            opGrid[ck] = list;
                        }
                        list.Add(p);
                        opaqueCount++;
                    }
                }
            }
            if (opaqueCount == 0) return factors;

            var pinned = new bool[vCount];
            var heapDist = new List<float>(128);
            var heapNode = new List<int>(128);
            const float weldTolSq = WeldTol * WeldTol;
            const float rampGeo = 0.50f;

            // Review fix (B198): one welded graph over all target submeshes, so a strand crossing a material seam
            // gets one geodesic field and its coincident seam vertices the same pin factor (no tear at the seam).
            var unionTris = new List<int>(4096);
            foreach (int ts in targetSubmeshes)
            {
                if ((uint)ts >= (uint)triangles.Length) continue;
                var ttris = triangles[ts];
                if (ttris.Length >= 3) unionTris.AddRange(ttris);
            }
            if (unionTris.Count >= 3)
            {
                var tris = unionTris.ToArray();

                var isHead = new bool[vCount];
                var subVerts = new List<int>(tris.Length / 2);
                var subSeen = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !subSeen.Add(vi)) continue;
                    subVerts.Add(vi);
                    if (BoneWeightFor(weights[vi], headBone) >= 0.50f)
                        isHead[vi] = true;
                }

                var seamVerts = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                    if ((uint)a >= (uint)vCount || (uint)b >= (uint)vCount || (uint)c >= (uint)vCount) continue;
                    bool ha = isHead[a], hb = isHead[b], hc = isHead[c];
                    if ((ha || hb || hc) && !(ha && hb && hc))
                    {
                        if (ha) seamVerts.Add(a);
                        if (hb) seamVerts.Add(b);
                        if (hc) seamVerts.Add(c);
                    }
                }

                var weldGrid = new Dictionary<long, List<int>>(subVerts.Count);
                var v2w = new Dictionary<int, int>(subVerts.Count);
                var w2v = new List<List<int>>(subVerts.Count);
                var wPos = new List<Vector3>(subVerts.Count);
                var wSeam = new List<bool>(subVerts.Count);

                for (int si = 0; si < subVerts.Count; si++)
                {
                    int vi = subVerts[si];
                    if (!isHead[vi]) continue;
                    int wi = FindOrAddWeldedVertex(verts[vi], weldGrid, wPos, w2v, wSeam, weldTolSq);
                    v2w[vi] = wi;
                    w2v[wi].Add(vi);
                    if (seamVerts.Contains(vi)) wSeam[wi] = true;
                }

                int wCount = wPos.Count;
                if (wCount == 0) return factors;

                var adj = new List<int>[wCount];
                for (int i = 0; i < wCount; i++) adj[i] = new List<int>(6);
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    if (!v2w.TryGetValue(tris[ti], out int a)
                        || !v2w.TryGetValue(tris[ti + 1], out int b)
                        || !v2w.TryGetValue(tris[ti + 2], out int c))
                        continue;
                    AddEdge(adj, a, b);
                    AddEdge(adj, b, c);
                    AddEdge(adj, c, a);
                }

                var geoDist = new float[wCount];
                for (int i = 0; i < wCount; i++) geoDist[i] = float.PositiveInfinity;
                heapDist.Clear();
                heapNode.Clear();

                for (int wi = 0; wi < wCount; wi++)
                {
                    float d = DistOpaque(wPos[wi], opGrid, OpaqueGridCell);
                    if (wSeam[wi] || d <= ExactScalpEps)
                    {
                        geoDist[wi] = 0f;
                        HeapPush(heapDist, heapNode, 0f, wi);
                    }
                }

                if (heapNode.Count == 0) return factors;

                while (heapNode.Count > 0)
                {
                    HeapPop(heapDist, heapNode, out float d, out int u);
                    if (d > geoDist[u]) continue;
                    Vector3 pu = wPos[u];
                    var nbs = adj[u];
                    for (int ni = 0; ni < nbs.Count; ni++)
                    {
                        int nb = nbs[ni];
                        float nd = d + Vector3.Distance(pu, wPos[nb]);
                        if (nd < geoDist[nb])
                        {
                            geoDist[nb] = nd;
                            HeapPush(heapDist, heapNode, nd, nb);
                        }
                    }
                }

                for (int wi = 0; wi < wCount; wi++)
                {
                    float gd = geoDist[wi];
                    if (!float.IsFinite(gd)) continue;
                    float f;
                    bool isRoot = gd <= 1e-5f;
                    if (isRoot) f = 0f;
                    else
                    {
                        float t = Mathf.Clamp01(gd / rampGeo);
                        f = t * t;
                    }
                    var orig = w2v[wi];
                    for (int oi = 0; oi < orig.Count; oi++)
                    {
                        int vi = orig[oi];
                        if (isRoot)
                        {
                            pinned[vi] = true;
                            factors[vi] = 0f;
                        }
                        else if (!pinned[vi] && f < factors[vi])
                        {
                            factors[vi] = f;
                        }
                    }
                }
            }

            return factors;
        }

        private static int FindOrAddWeldedVertex(
            Vector3 p,
            Dictionary<long, List<int>> weldGrid,
            List<Vector3> wPos,
            List<List<int>> w2v,
            List<bool> wSeam,
            float tolSq)
        {
            long bx = Mathf.FloorToInt(p.x / WeldTol);
            long by = Mathf.FloorToInt(p.y / WeldTol);
            long bz = Mathf.FloorToInt(p.z / WeldTol);

            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                long ck = PackCellKey(bx + dx, by + dy, bz + dz);
                if (!weldGrid.TryGetValue(ck, out var bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    int wi = bucket[i];
                    if ((wPos[wi] - p).sqrMagnitude <= tolSq)
                        return wi;
                }
            }

            int created = wPos.Count;
            wPos.Add(p);
            w2v.Add(new List<int>(2));
            wSeam.Add(false);
            long ownKey = PackCellKey(bx, by, bz);
            if (!weldGrid.TryGetValue(ownKey, out var ownBucket))
            {
                ownBucket = new List<int>(2);
                weldGrid[ownKey] = ownBucket;
            }
            ownBucket.Add(created);
            return created;
        }

        private static long PackCellKey(long ix, long iy, long iz)
        {
            long x = (ix + 524288L) & 0xFFFFFL;
            long y = (iy + 524288L) & 0xFFFFFL;
            long z = (iz + 524288L) & 0xFFFFFL;
            return (x << 40) | (y << 20) | z;
        }

        private static long CellKey(Vector3 p, float cell)
        {
            long ix = Mathf.FloorToInt(p.x / cell);
            long iy = Mathf.FloorToInt(p.y / cell);
            long iz = Mathf.FloorToInt(p.z / cell);
            return PackCellKey(ix, iy, iz);
        }

        private static float DistOpaque(Vector3 p, Dictionary<long, List<Vector3>> grid, float cell)
        {
            long bx = Mathf.FloorToInt(p.x / cell);
            long by = Mathf.FloorToInt(p.y / cell);
            long bz = Mathf.FloorToInt(p.z / cell);
            float bestSq = float.MaxValue;

            // Inner 3x3x3 ring finds every point within <= cell (0.25) immediately.
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                long ck = PackCellKey(bx + dx, by + dy, bz + dz);
                if (!grid.TryGetValue(ck, out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    float d2 = (p - list[i]).sqrMagnitude;
                    if (d2 < bestSq) bestSq = d2;
                }
            }
            if (bestSq <= cell * cell) return Mathf.Sqrt(bestSq);

            // Outer ring (radius 2) covers up to 0.50 units when needed.
            for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++)
            for (int dz = -2; dz <= 2; dz++)
            {
                if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1 && Math.Abs(dz) <= 1) continue;
                long ck = PackCellKey(bx + dx, by + dy, bz + dz);
                if (!grid.TryGetValue(ck, out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    float d2 = (p - list[i]).sqrMagnitude;
                    if (d2 < bestSq) bestSq = d2;
                }
            }
            return bestSq < float.MaxValue ? Mathf.Sqrt(bestSq) : 999f;
        }

        private static void Accum(Dictionary<int, float> map, int bone, float weight)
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
    }
}
