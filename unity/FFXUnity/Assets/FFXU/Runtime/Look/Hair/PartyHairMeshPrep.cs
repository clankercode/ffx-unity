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
        /// <summary>Lane B227: how many cards the stack rule damped (their free end lies over the rooted top of another card).</summary>
        public readonly int StackedCards;

        public PartyHairMeshInfo(
            PartyHairProfile profile,
            int headUnityBone,
            Matrix4x4 headBindPose,
            Vector3 headCenterBind,
            Vector3[] chainRootsBind,
            Vector3[] chainTipsBind,
            int[] hairSubmeshes,
            int weightedVertices,
            int stackedCards = 0)
        {
            Profile = profile;
            HeadUnityBone = headUnityBone;
            HeadBindPose = headBindPose;
            HeadCenterBind = headCenterBind;
            ChainRootsBind = chainRootsBind;
            ChainTipsBind = chainTipsBind;
            HairSubmeshes = hairSubmeshes;
            WeightedVertices = weightedVertices;
            StackedCards = stackedCards;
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
        /// <summary>
        /// Lane B227: the stack rule's factor on this card's weights; 1 when no rooted top end of another card lies
        /// under its free end. Roots stay 0 either way.
        /// </summary>
        public readonly float StackScale;
        /// <summary>Lane B227: the most weight this card's free end keeps (<see cref="PartyHairMeshPrep.StackAllow"/> of the
        /// lowest ledge under it); 1 when the rule did not bind.</summary>
        public readonly float StackLimit;
        /// <summary>Lane B227: the vertices whose weight this card gives (a vertex two cards share swings with the one
        /// that gives more); empty for a card the rule did not bind.</summary>
        public readonly int[] DrivenVertices;
        /// <summary>Lane B227, the field: how many of the card's free vertices took it, and by how much they moved on average.</summary>
        public readonly int FieldVertices;
        public readonly float FieldShift;
        /// <summary>Lane B227: every mesh vertex of the card's welded component, roots included (which card a vertex is on).</summary>
        public readonly int[] Vertices;
        /// <summary>Lane B227: the surface normal of each of <see cref="Vertices"/> in the bind pose (what lies on what).</summary>
        public readonly Vector3[] Normals;
        /// <summary>Lane B227: the geodesic distance of each of <see cref="Vertices"/> from the card's roots (B198's own
        /// measure of how far along the card a vertex is; 0 on a root).</summary>
        public readonly float[] Geo;
        /// <summary>Lane B227: B198's root band width of the card: its primary root end is this long.</summary>
        public readonly float RootBand;


        public HairStrandComponent(
            int submesh,
            int[] rootVertices,
            int[] tipVertices,
            bool isUpright,
            bool isFront,
            int sharedOpaqueCount,
            float maxGeoDistance,
            float stackScale = 1f,
            float stackLimit = 1f,
            int[]? drivenVertices = null,
            int fieldVertices = 0,
            float fieldShift = 0f,
            int[]? vertices = null,
            Vector3[]? normals = null,
            float[]? geo = null,
            float rootBand = 0f)
        {
            Submesh = submesh;
            RootVertices = rootVertices;
            TipVertices = tipVertices;
            IsUpright = isUpright;
            IsFront = isFront;
            SharedOpaqueCount = sharedOpaqueCount;
            MaxGeoDistance = maxGeoDistance;
            StackScale = stackScale;
            StackLimit = stackLimit;
            DrivenVertices = drivenVertices ?? Array.Empty<int>();
            FieldVertices = fieldVertices;
            FieldShift = fieldShift;
            Vertices = vertices ?? Array.Empty<int>();
            Normals = normals ?? Array.Empty<Vector3>();
            Geo = geo ?? Array.Empty<float>();
            RootBand = rootBand;
        }
    }

    internal static class PartyHairMeshPrep
    {
        private const float WeldTol = 0.002f; // 2e-3 weld tolerance keeps double-sided & UV-split hair cards welded
        private const float OpaqueGridCell = 0.25f;
        private const float ExactScalpEps = 0.025f;
        private const float RefStrandGeoLen = 0.75f;

        // ---- the stack rule (lane B227) -------------------------------------------------------------------------------
        /// <summary>The free end of a card: the last share of its root-to-tip length.</summary>
        private const float StackTipShare = 0.85f;
        /// <summary>A card's rooted top end: its roots in this share of the card's height at the top.</summary>
        private const float StackTopBand = 0.20f;
        /// <summary>A ledge: another card's rooted top end lies this far (at least / at most) below the free end, bind units.</summary>
        private const float StackGapMin = 0.15f, StackGapMax = 0.50f;
        /// <summary>... and within this distance of it across (x and z), bind units.</summary>
        private const float StackReach = 0.30f;
        /// <summary>
        /// Lane B227: the stack rule is off. It closes the cap's own tear, but the long cards lying over the cap keep
        /// their full sway and open larger ones: with sway on, the back of HD Yuna's hair (hiku08, close-up from behind)
        /// is darker than at rest over 177 pixels by more than 20 without the rule and over 746 with it. A dev build
        /// starts it with <c>--hair-stack</c>; tests force it (<see cref="StackRuleForced"/>). The seam needs one
        /// amplitude for a position shared by overlapping cards, not a factor per card.
        /// </summary>
        internal static bool? StackRuleForced;
        private static readonly bool StackRuleDev = BuildFlavor.IsDev && GameSettings.Flag("hair-stack");
        internal static bool StackRuleOn => StackRuleForced ?? StackRuleDev;

        /// <summary>
        /// Lane B227, the field: one amplitude for a position. A card's weights were its own (its geodesic distance from its
        /// own roots over its own length), so two cards at one spot swung by different amounts and the freer one slid over
        /// the other and bared the dark strip between them (HD Yuna from behind: a dark wedge mid-back with sway on, gone
        /// with sway off). A hanging card's free vertex that has another hanging card lying on it within reach now swings no
        /// more than the least of their local averages around it in the bind pose (roots count as 0): a card may not swing
        /// more than what lies under it, place by place, so cards that overlap or share an edge move together. Lying on it
        /// means parallel to it (within 45 degrees: layered over it, or joined to it edge to edge) or in front of or behind
        /// it along a normal (<see cref="Overlaps"/>); hair that merely crosses a card or passes by it is left alone, so a
        /// head of spikes that touch without lying on each other (HD Tidus) keeps its sway. Every vertex votes inversely to
        /// the kernel mass around it, so a dense card does not outweigh a sparse one. The hold rises smoothly from 5 % of
        /// the votes coming from other cards to 35 % of them, so hair that lies alone keeps its own weights exactly; nothing
        /// ever swings more than before. Roots are never touched and upright cards (the fringe) are not in the field
        /// (B198). The radius is in bind units, 0 turns the field off; a dev build takes it from <c>--hair-field=R</c>.
        /// The mean of the cards instead of their least was tried and enlarged the wedge: it lifts the card that lies over
        /// a rooted top.
        /// </summary>
        internal const float FieldDefaultRadius = 0.12f;
        private const float FieldOtherMin = 0.05f, FieldOtherFull = 0.35f;
        /// <summary>The cosine of 45 degrees: how parallel two pieces of hair, or an offset and a normal, must be to count
        /// as lying on each other.</summary>
        private const float FieldFacing = 0.7071f;
        /// <summary>TEMPORARY (lane B227): how far apart parallel hair may be and still lie on each other; infinity: any
        /// distance within the reach. A test compares the rules by it.</summary>
        internal static float? FieldParallelForced;
        private static readonly float FieldParallelDev = BuildFlavor.IsDev ? GameSettings.Float("hair-field-parallel", float.PositiveInfinity) : float.PositiveInfinity;
        /// <summary>TEMPORARY: the same from the command line in dev builds (<c>--hair-field-parallel=D</c>); tests set it.</summary>
        internal static float FieldParallelReach { get => FieldParallelForced ?? FieldParallelDev; set => FieldParallelForced = value; }

        /// <summary>TEMPORARY (lane B227): the field gives the lying cards' average weight instead of their least (cards
        /// then meet in the middle); a test compares the two by it. Dev builds: <c>--hair-field-average</c>.</summary>
        internal static bool? FieldAverageForced;
        private static readonly bool FieldAverageDev = BuildFlavor.IsDev && GameSettings.Flag("hair-field-average");
        internal static bool FieldAverage => FieldAverageForced ?? FieldAverageDev;

        /// <summary>TEMPORARY (lane B227): how the average keeps B198's root band. 0: not at all. 1: a vertex goes up only
        /// as far as it lies beyond its own band (nothing at the roots, the whole raise one band width on). 2: the same,
        /// and a card lying over a neighbour that is still in its band comes down to that neighbour. Dev builds:
        /// <c>--hair-field-band[=1|2]</c>.</summary>
        internal static int? FieldBandForced;
        private static readonly int FieldBandDev = BuildFlavor.IsDev
            ? Mathf.Clamp(GameSettings.Int("hair-field-band", GameSettings.Flag("hair-field-band") ? 2 : 0), 0, 2) : 0;
        internal static int FieldBandMode => FieldBandForced ?? FieldBandDev;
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

            var verts = source.vertices;
            int vCount = verts.Length;
            var weights = source.boneWeights;
            var binds = source.bindposes;
            if (vCount == 0 || weights.Length != vCount || binds.Length == 0) return source;

            // Global crown height in mesh bind space (-Y is up in FFX glTF bind pose).
            float globalMinY = float.MaxValue;
            for (int i = 0; i < vCount; i++)
                if (verts[i].y < globalMinY) globalMinY = verts[i].y;

            int subCount = source.subMeshCount;
            var candidateSubs = new List<int>(8);
            var boneTopAccum = new Dictionary<int, float>(16);

            for (int s = 0; s < subCount; s++)
            {
                // Skip PS2 cloth submeshes (already driven by ClothView).
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                // Only non-cloth alpha-masked hair card submeshes qualify (never opaque face/skin/eyes/bandana,
                // and never submeshes already bound to ClassicCloth displacement transfer such as swapped Wakka c105).
                if (materials != null && s < materials.Length && materials[s] != null)
                {
                    var mat = materials[s];
                    if (mat.shader != null && string.Equals(mat.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal))
                        continue;
                    if (!mat.HasProperty("_AlphaThreshold") || mat.GetFloat("_AlphaThreshold") <= 0.05f)
                        continue;
                }

                var tris = source.GetTriangles(s);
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

            if (candidateSubs.Count == 0 || boneTopAccum.Count == 0) return source;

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
            if (headBone < 0) return source;

            Matrix4x4 headInvBind = binds[headBone].inverse;
            Vector3 headPosBind = new Vector3(headInvBind.m03, headInvBind.m13, headInvBind.m23);

            // Analyze connected hair strand components and compute strictly root-pinned geodesic cantilever weights.
            var strands = AnalyzeStrands(
                source, materials, clothSubmeshes, headBone, headPosBind,
                candidateSubs, profile,
                out var vertexCantilever, out var vertexIsUpright, out var vertexInQualifyingSub, out int stackedCards);

            if (strands.Count == 0) return source;

            // Preserve any existing UV4/UV5 channels on non-hair submeshes (e.g. PS2 cloth index UVs on channels 4/5).
            var uv4List = new List<Vector2>(vCount);
            var uv5List = new List<Vector2>(vCount);
            source.GetUVs(4, uv4List);
            source.GetUVs(5, uv5List);
            var uv4 = uv4List.Count == vCount ? uv4List.ToArray() : new Vector2[vCount];
            var uv5 = uv5List.Count == vCount ? uv5List.ToArray() : new Vector2[vCount];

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

            if (weightedVerts == 0) return source;

            // A strand can span several hair submeshes (review fix): every candidate submesh holding a weighted
            // vertex gets the runtime's displacement block, not only the submesh of a strand's first vertex.
            for (int ci = 0; ci < candidateSubs.Count; ci++)
            {
                int sub = candidateSubs[ci];
                var ctris = source.GetTriangles(sub);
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

            if (activeSubSet.Count == 0) return source;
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

            Mesh dst = mutateInPlace ? source : UnityEngine.Object.Instantiate(source);
            if (!mutateInPlace) dst.name = source.name + " (PartyHair)";
            dst.SetUVs(4, uv4);
            dst.SetUVs(5, uv5);

            info = new PartyHairMeshInfo(
                profile,
                headBone,
                binds[headBone],
                headCenterBind,
                rootsBind,
                tipsBind,
                qualifyingSubList.ToArray(),
                weightedVerts,
                stackedCards);
            return dst;
        }

        /// <summary>
        /// Lane B198: partitions qualifying hair submeshes into welded connected strand components, identifies each
        /// strand's scalp-attached root vertices (exact opaque-head contact, bone-seam boundaries, skull-base radial
        /// fans, and curved multi-bin root edges), and computes per-vertex geodesic quadratic cantilever weights
        /// strictly equal to 0 at every root vertex.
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
            out int stackedCards)
        {
            var verts = source.vertices;
            int vCount = verts.Length;
            var weights = source.boneWeights;
            vertexCantilever = new float[vCount];
            vertexIsUpright = new bool[vCount];
            vertexInQualifyingSub = new bool[vCount];
            stackedCards = 0;
            var result = new List<HairStrandComponent>(32);
            if (vCount == 0 || weights.Length != vCount || candidateSubmeshes.Count == 0) return result;

            // Build spatial hash of opaque head/scalp vertices (excluding cloth and alpha-masked hair submeshes).
            var candSet = new HashSet<int>();
            for (int i = 0; i < candidateSubmeshes.Count; i++) candSet.Add(candidateSubmeshes[i]);

            var opGrid = new Dictionary<long, List<Vector3>>(256);
            float opaqueMinY = float.MaxValue;
            int opaqueCount = 0;
            int subCount = source.subMeshCount;
            for (int s = 0; s < subCount; s++)
            {
                if (candSet.Contains(s)) continue;
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                if (materials != null && s < materials.Length && materials[s] != null)
                {
                    var m = materials[s];
                    if (m.shader != null && string.Equals(m.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal))
                        continue;
                    if (m.HasProperty("_AlphaThreshold") && m.GetFloat("_AlphaThreshold") > 0.05f)
                        continue;
                }

                var tris = source.GetTriangles(s);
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
            // Lane B227: the card whose weight a vertex carries (a vertex used by two submeshes lies in two cards)
            var vertexOwner = new int[vCount];
            Array.Fill(vertexOwner, -1);
            var stackCards = new List<StackCard>(result.Capacity);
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
                var ctris = source.GetTriangles(cs);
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

                // Lane B227: each welded vertex's surface normal, for the field's test of what lies on what. Faces count
                // with their area, each turned to the side of the first face met at the vertex, so a card drawn double-sided
                // (the same triangles wound the other way) does not cancel itself out.
                var wNormal = new Vector3[wCount];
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

                    var rootOrig = new List<int>(roots.Count * 2);
                    var tipOrig = new List<int>(n);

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
                        bool isTip = float.IsFinite(gd) && gd >= tipCut;
                        for (int oi = 0; oi < orig.Count; oi++)
                        {
                            int vi = orig[oi];
                            if (isRoot)
                            {
                                // Roots take strict precedence over any duplicate overlap across submeshes.
                                vertexPinned[vi] = true;
                                vertexCantilever[vi] = 0f;
                                rootOrig.Add(vi);
                            }
                            else if (!vertexPinned[vi] && cant > vertexCantilever[vi])
                            {
                                vertexCantilever[vi] = cant;
                                vertexIsUpright[vi] = isUpright;
                                vertexOwner[vi] = stackCards.Count;
                            }
                            if (isTip) tipOrig.Add(vi);
                        }
                    }

                    // Lane B227 (the stack rule): the card as the pass after this loop sees it; its component is built
                    // once that pass has told how far the card may swing.
                    var card = new StackCard(
                        comp, roots, subOfVertex[w2v[comp[0]][0]], rootOrig.ToArray(), tipOrig.ToArray(), isUpright,
                        (sumZ / n) < headPosBind.z - 0.15f, sharedIdx.Count, maxGeo);
                    float freeCut = maxGeo * StackTipShare, topCut = minY + (maxY - minY) * StackTopBand;
                    float freeY = 0f, rootY = 0f;
                    for (int ci = 0; ci < n; ci++)
                    {
                        int u = comp[ci];
                        float gd = geoDist[u];
                        if (float.IsFinite(gd) && gd >= freeCut)
                        {
                            card.Free.Add(u);
                            freeY += wPos[u].y;
                        }
                    }
                    foreach (int r in roots)
                    {
                        rootY += wPos[r].y;
                        if (wPos[r].y <= topCut) card.TopRoots.Add(r);
                    }
                    // hanging: its free end is its lower end (bind +y is down) and its roots its upper end
                    card.Hanging = !isUpright && card.Free.Count > 0 && card.TopRoots.Count > 0
                        && freeY / card.Free.Count > rootY / roots.Count;
                    // lane B227: how far each vertex is from the roots, and how long the card's root end is (B198's band)
                    card.Geo = new float[n];
                    for (int ci = 0; ci < n; ci++) card.Geo[ci] = geoDist[comp[ci]];
                    card.Band = Mathf.Clamp(h * 0.15f, 0.04f, 0.16f);
                    stackCards.Add(card);
                }

                // Lane B227, the field: one amplitude for a position (before the stack rule, which is off by default).
                ApplyField(stackCards, wPos, wNormal, w2v, vertexPinned, vertexCantilever);
                stackedCards = ApplyStackRule(stackCards, wPos, w2v, vertexPinned, vertexCantilever, vertexOwner);
                for (int i = 0; i < stackCards.Count; i++)
                {
                    var c = stackCards[i];
                    var cardVertices = new List<int>(c.Comp.Count * 2);
                    var cardNormals = new List<Vector3>(c.Comp.Count * 2);
                    var cardGeo = new List<float>(c.Comp.Count * 2);
                    for (int k = 0; k < c.Comp.Count; k++)
                        foreach (int vi in w2v[c.Comp[k]])
                        {
                            cardVertices.Add(vi); cardNormals.Add(wNormal[c.Comp[k]]); cardGeo.Add(c.Geo[k]);
                        }
                    result.Add(new HairStrandComponent(
                        c.Submesh, c.RootOrig, c.TipOrig, c.Upright, c.Front, c.Shared, c.MaxGeo, c.Scale, c.Limit,
                        c.Scale < 1f ? c.Driven.ToArray() : null, c.FieldCount, c.FieldShift, cardVertices.ToArray(), cardNormals.ToArray(),
                        cardGeo.ToArray(), c.Band));
                }
            }

            return result;
        }

        /// <summary>
        /// Lane B227: one welded card as <see cref="ApplyStackRule"/> reads it, carrying what its
        /// <see cref="HairStrandComponent"/> is built from.
        /// </summary>
        private sealed class StackCard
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
            /// <summary>The free end (see <see cref="StackTipShare"/>).</summary>
            public readonly List<int> Free = new List<int>(16);
            /// <summary>The roots in the card's top band (see <see cref="StackTopBand"/>).</summary>
            public readonly List<int> TopRoots = new List<int>(8);
            /// <summary>The card's free end is its lower end and its roots its upper end (bind +y is down).</summary>
            public bool Hanging;
            public float Scale = 1f;
            public float Limit = 1f;
            public readonly List<int> Driven = new List<int>(64);
            /// <summary>Lane B227, the field: the card's free vertices that took it, and the mean of their shifts.</summary>
            public int FieldCount;
            public float FieldShift;
            /// <summary>Lane B227: each component vertex's geodesic distance from the roots, in the order of <see cref="Comp"/>.</summary>
            public float[] Geo = Array.Empty<float>();
            /// <summary>Lane B227: B198's root band width: the card's primary root end is this long.</summary>
            public float Band;
            public StackCard(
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
        /// with <paramref name="wPos"/> their bind positions and <paramref name="w2v"/> the mesh vertices behind each;
        /// <paramref name="cant"/> holds each vertex's own weight and takes the field. For every free vertex of a hanging
        /// card each hanging card within reach of its position gets a local average of its weights (roots 0), every vertex
        /// voting inversely to the kernel mass around it; the least of these averages is what may swing there. The vertex
        /// comes down from its own weight to it as the votes from other cards rise from <see cref="FieldOtherMin"/> to
        /// <see cref="FieldOtherFull"/> of all votes; it
        /// never goes up. Roots are never touched. Returns the number of vertices changed.
        /// </summary>
        /// <summary>
        /// Lane B227: whether hair at <paramref name="offset"/> from a vertex of one card lies on that card. Near it (the
        /// caller's reach) and either parallel to it, within <see cref="FieldFacing"/> (layered over it, or joined to it
        /// edge to edge), or in front of or behind it along a normal. Hair that merely crosses a card, or passes by it,
        /// does not lie on it and keeps its own sway. Either way round for normals, since cards are wound either way.
        /// </summary>
        internal static bool Overlaps(Vector3 a, Vector3 b, Vector3 offset)
        {
            float distance = offset.magnitude;
            if (Mathf.Abs(Vector3.Dot(a, b)) >= FieldFacing && distance <= FieldParallelReach) return true;
            if (distance < 1e-5f) return true;
            Vector3 dir = offset / distance;
            return Mathf.Abs(Vector3.Dot(a, dir)) >= FieldFacing || Mathf.Abs(Vector3.Dot(b, dir)) >= FieldFacing;
        }

        /// <summary>
        /// Lane B227, the field (see <see cref="FieldDefaultRadius"/>). <paramref name="cards"/> are the welded hair cards
        /// with <paramref name="wPos"/> their bind positions, <paramref name="wNormal"/> their surface normals and
        /// <paramref name="w2v"/> the mesh vertices behind each; <paramref name="cant"/> holds each vertex's own weight and
        /// takes the field. For every free vertex of a hanging card each other hanging card lying on it within reach gets a
        /// local average of its weights (roots 0), every vertex voting inversely to the kernel mass around it; the least of
        /// these averages is what may swing there. The vertex comes down from its own weight to it as the votes from those
        /// cards rise from <see cref="FieldOtherMin"/> to <see cref="FieldOtherFull"/> of all votes; it never goes up. Roots
        /// are never touched. Returns the number of vertices changed.
        /// </summary>
        private static int ApplyField(
            IReadOnlyList<StackCard> cards,
            List<Vector3> wPos,
            Vector3[] wNormal,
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
            var member = new List<int>(n); var own = new List<float>(n); var beyond = new List<float>(n);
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
                    beyond.Add(FieldBandMode == 0 ? 1f
                        : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cards[ci].Geo[k] / Mathf.Max(cards[ci].Band, 1e-4f))));
                    long key = CellKey(wPos[u], cell);
                    if (!grid.TryGetValue(key, out var inCell)) grid.Add(key, inCell = new List<int>(8));
                    inCell.Add(member.Count - 1);
                }
            }
            int count = member.Count;
            var mass = new float[count];       // the kernel mass around a vertex: its vote is g / mass, so a dense card does not outweigh a sparse one
            var sumK = new float[count]; var sumOther = new float[count]; var low = new float[count]; var mean = new float[count];
            var lowBeyond = new float[count];       // how far beyond its root band the least of the lying cards is
            var cardK = new float[cards.Count]; var cardW = new float[cards.Count]; var cardM = new float[cards.Count]; var touched = new List<int>(16);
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
                    float k = 0f, otherK = 0f, weights = 0f, least = float.PositiveInfinity, leastBeyond = 1f;
                    touched.Clear();
                    for (int j = 0; j < near.Count; j++)
                    {
                        int m = near[j], v = member[m];
                        Vector3 offset = p - wPos[v];
                        float d2 = offset.sqrMagnitude;
                        if (d2 > reach2) continue;
                        int c = cardOf[v];
                        if (c != card && !Overlaps(wNormal[u], wNormal[v], offset)) continue;
                        float g = Mathf.Exp(-d2 * inv) / Mathf.Max(mass[m], 1e-12f);
                        if (cardK[c] == 0f) touched.Add(c);
                        cardK[c] += g; cardW[c] += g * own[m]; cardM[c] += g * beyond[m];
                    }
                    foreach (int c in touched)
                    {
                        float average = cardW[c] / cardK[c];
                        if (average < least) { least = average; leastBeyond = cardM[c] / cardK[c]; }
                        k += cardK[c]; weights += cardW[c];
                        if (c != card) otherK += cardK[c];
                        cardK[c] = 0f; cardW[c] = 0f; cardM[c] = 0f;
                    }
                    sumK[i] = k; sumOther[i] = otherK;
                    low[i] = k > 1e-12f ? least : own[i];
                    mean[i] = k > 1e-12f ? weights / k : own[i];
                    lowBeyond[i] = leastBeyond;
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
                    float after;
                    if (!FieldAverage) after = before + b * Mathf.Min(0f, low[i] - before);
                    else
                    {
                        // the lying cards' average; a vertex goes up only as far as it is beyond its own root band, and over a
                        // neighbour that may not move yet (still in its band) the card comes down to that neighbour
                        float target = mean[i];
                        if (FieldBandMode == 2) target += (low[i] - mean[i]) * (1f - lowBeyond[i]);
                        after = target < before ? before + b * (target - before) : before + b * beyond[i] * (target - before);
                    }
                    if (Mathf.Abs(after - before) <= 1e-5f) continue;
                    cant[vi] = after;
                    changed++;
                    card.FieldCount++; card.FieldShift += before - after;
                }
            }
            return changed;
        }

        /// <summary>
        /// Lane B227, the stack rule (the owner's "a card may not swing more than what lies under it"): hair is built of
        /// cards stacked down the head, each swinging from its own roots. Where a card's free end comes down over the
        /// rooted top end of another card with a strip of scalp between (HD Yuna's cap cards over her nape strands,
        /// 0.26 apart), the upper end swung to its full weight over a lower end that is still: with sway on the strip
        /// widened and narrowed, a horizontal seam that is gone with sway off. The upper card now swings as a whole no
        /// more than hair of that gap's length hanging from the lower card's root would: every weight of the card is
        /// scaled by the least of (drop / <see cref="RefStrandGeoLen"/>)^2 over the ledges under its free end, divided by
        /// the card's greatest weight at its free end. Roots are never touched and nothing grows (B225's other way round, a root under a card
        /// following that card, inflated through the dense crown cluster); a fringe tip has no rooted top end under it
        /// and keeps its sway. Only the weights the card itself gives a vertex are scaled: a vertex used by two
        /// submeshes lies in two cards and swings with whichever gives it more. Returns the number of cards scaled.
        /// </summary>
        private static int ApplyStackRule(
            List<StackCard> cards,
            List<Vector3> wPos,
            List<List<int>> w2v,
            bool[] vertexPinned,
            float[] vertexCantilever,
            int[] vertexOwner)
        {
            int scaled = 0;
            if (!StackRuleOn) return scaled;
            for (int ci = 0; ci < cards.Count; ci++)
            {
                var c = cards[ci];
                if (!c.Hanging) continue;
                // the card swings as a whole: its heaviest free vertex sets the factor, so no vertex of it ends above
                // the allowance (a free end is wider on one side than on the other)
                float heaviest = 0f;
                for (int fi = 0; fi < c.Free.Count; fi++)
                {
                    var orig = w2v[c.Free[fi]];
                    for (int oi = 0; oi < orig.Count; oi++)
                    {
                        int vi = orig[oi];
                        if (vertexOwner[vi] == ci && !vertexPinned[vi] && vertexCantilever[vi] > heaviest) heaviest = vertexCantilever[vi];
                    }
                }
                float scale = 1f, limit = 1f;
                for (int fi = 0; fi < c.Free.Count; fi++)
                {
                    int u = c.Free[fi];
                    if (heaviest <= 1e-6f) break;
                    Vector3 p = wPos[u];
                    for (int di = 0; di < cards.Count; di++)
                    {
                        if (di == ci) continue;
                        var d = cards[di];
                        if (!d.Hanging) continue;
                        for (int ri = 0; ri < d.TopRoots.Count; ri++)
                        {
                            Vector3 q = wPos[d.TopRoots[ri]];
                            if (!StackLedge(q.y - p.y, q.x - p.x, q.z - p.z)) continue;
                            float allow = StackAllow(q.y - p.y);
                            if (allow < limit) limit = allow;
                            float s = allow / heaviest;
                            if (s < scale) scale = s;
                        }
                    }
                }
                if (scale >= 1f - 1e-4f) continue;
                scaled++;
                c.Scale = scale;
                c.Limit = limit;
                for (int vi = 0; vi < c.Comp.Count; vi++)
                {
                    int u = c.Comp[vi];
                    if (c.Roots.Contains(u)) continue;
                    var orig = w2v[u];
                    for (int oi = 0; oi < orig.Count; oi++)
                    {
                        int v = orig[oi];
                        if (vertexPinned[v] || vertexOwner[v] != ci) continue;
                        vertexCantilever[v] *= scale;
                        c.Driven.Add(v);
                    }
                }
            }
            return scaled;
        }

        /// <summary>
        /// Whether a point lies on a ledge under a card's free end: it is the rooted top of another hanging card,
        /// <paramref name="drop"/> below the free end (bind +y is down: 0.15..0.50) and within <see cref="StackReach"/>
        /// of it across. Nearer than that the two cards slide over each other (a fringe over the temple hairline) and
        /// no strip of scalp opens between them.
        /// </summary>
        internal static bool StackLedge(float drop, float dx, float dz) =>
            drop >= StackGapMin && drop <= StackGapMax && dx * dx + dz * dz <= StackReach * StackReach + 1e-6f;

        /// <summary>
        /// The weight a card's free end may keep over a ledge <paramref name="drop"/> below it: that of hair of the
        /// gap's length growing from the lower card's root, the same law as the strands' own (squared over
        /// <see cref="RefStrandGeoLen"/>), never above 1.
        /// </summary>
        internal static float StackAllow(float drop)
        {
            float t = Mathf.Clamp01(drop / RefStrandGeoLen);
            return t * t;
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
            var verts = source.vertices;
            int vCount = verts.Length;
            var factors = new float[vCount];
            for (int i = 0; i < vCount; i++) factors[i] = 1f;
            if (vCount == 0 || headBone < 0 || targetSubmeshes.Count == 0) return factors;

            var weights = source.boneWeights;
            var binds = source.bindposes;
            if (weights.Length != vCount || headBone >= binds.Length) return factors;

            Matrix4x4 headInv = binds[headBone].inverse;
            Vector3 headPosBind = new Vector3(headInv.m03, headInv.m13, headInv.m23);

            // Collect opaque head/scalp reference vertices from non-target submeshes near the head.
            var opGrid = new Dictionary<long, List<Vector3>>(256);
            int opaqueCount = 0;
            for (int s = 0; s < source.subMeshCount; s++)
            {
                if (targetSubmeshes.Contains(s)) continue;
                var tris = source.GetTriangles(s);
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
                if ((uint)ts >= (uint)source.subMeshCount) continue;
                var ttris = source.GetTriangles(ts);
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
