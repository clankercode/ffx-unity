// FFXU (lane B227, hair-sway-seam): the stack rule on synthetic cards and on the real party models, and hair cards
// that stop casting.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using NUnit.Framework;
using UnityEngine;
using HairAsset = FFXU.Runtime.ClassicLibrary.Asset;

namespace FFXU.Tests.EditMode
{
    public class HairStackTests
    {
        private const float Drop = 0.35f;       // the cap's free end (-15.45) over the nape strand's rooted top (-15.10)

        private static Vector3 CapAt(int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, -15.90f + 0.15f * row, 0.45f + 0.10f * row);

        private static Vector3 LowerAt(float napeY, int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, napeY + 0.27f * row, 0.65f + 0.05f * row);

        private static Vector3 CrossAt(int row, int col) =>
            new Vector3(0.05f, -15.90f + 0.15f * row, 0.45f + 0.20f * col);

        private static Vector3 FringeAt(int row, int col) =>
            new Vector3(-0.4f + 0.2f * col, -15.95f + 0.30f * row, -0.50f - 0.10f * row);

        private static float[] Weights(Mesh prepared)
        {
            var uv4 = new List<Vector2>();
            var uv5 = new List<Vector2>();
            prepared.GetUVs(4, uv4);
            prepared.GetUVs(5, uv5);
            var w = new float[prepared.vertexCount];
            for (int v = 0; v < w.Length; v++) w[v] = uv4[v].x + uv4[v].y + uv5[v].x + uv5[v].y;
            return w;
        }

        private static float MaxOf(float[] w)
        {
            float m = 0f;
            for (int i = 0; i < w.Length; i++) m = Mathf.Max(m, w[i]);
            return m;
        }
        private static float Max(float[] w, IEnumerable<int> verts)
        {
            float m = 0f;
            foreach (int v in verts) if (w[v] > m) m = w[v];
            return m;
        }

        private static HairStrandComponent ComponentOf(List<HairStrandComponent> strands, int[] card)
        {
            HairStrandComponent? best = null;
            int bestCount = 0;
            foreach (var st in strands)
            {
                int count = 0;
                foreach (int v in card)
                {
                    if (Array.IndexOf(st.RootVertices, v) >= 0 || Array.IndexOf(st.TipVertices, v) >= 0) count++;
                }
                if (count > bestCount) { bestCount = count; best = st; }
            }
            Assert.IsNotNull(best, "the card must be analysed");
            Assert.That(bestCount, Is.GreaterThanOrEqualTo(3), "the card is one component (its root row and tip row)");
            return best!;
        }

        private sealed class StackMesh : IDisposable
        {
            public Mesh Mesh = null!;
            public Material[] Mats = null!;
            public Mesh Prepared = null!;
            public PartyHairMeshInfo? Info;
            public List<HairStrandComponent> Strands = null!;
            public float[] W = null!;
            public int[] Cap = Array.Empty<int>();
            public int[] CapRoots = Array.Empty<int>();
            public int[] Lower = Array.Empty<int>();
            public int[] Fringe = Array.Empty<int>();
            public int[] Crossing = Array.Empty<int>();

            public void Dispose()
            {
                if (Prepared != null && !ReferenceEquals(Prepared, Mesh)) UnityEngine.Object.DestroyImmediate(Prepared);
                if (Mesh != null) UnityEngine.Object.DestroyImmediate(Mesh);
                if (Mats != null) foreach (var m in Mats) if (m != null) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        /// <summary>
        /// A skull lattice, a cap card rooted on the crown and hanging down the back of the head, a nape strand rooted
        /// on the skin below it (HD Yuna's cards 15 and 20), and a fringe over the face. Bind space: -y is up.
        /// </summary>
        private static StackMesh Build(bool withCap, float? napeY, bool crossing = false)
        {
            var sm = new StackMesh();
            var verts = new List<Vector3>();
            var bws = new List<BoneWeight>();
            var opaqueTris = new List<int>();
            var hairTris = new List<int>();
            var bwHead = new BoneWeight { boneIndex0 = 0, weight0 = 1f };

            // Submesh 0: a 3 x 3 x 3 lattice box around Y = [-16.05, -14.85], all six faces triangulated.
            var axes = new[] { -0.6f, 0f, 0.6f };
            var faces = new List<int>();
            for (int axis = 0; axis < 3; axis++)
            for (int s = 0; s < 2; s++)
            {
                int start = verts.Count;
                for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++)
                {
                    var p = new Vector3(0f, -15.45f, 0f);
                    int i0 = (axis + 1) % 3, i1 = (axis + 2) % 3;
                    p[axis] = (s == 0 ? -0.6f : 0.6f);
                    p[i0] = axes[a];
                    p[i1] = axes[b];
                    verts.Add(p);
                    bws.Add(bwHead);
                }
                AddGridTriangles(faces, start, 3, 3);
            }
            for (int i = 0; i < faces.Count; i++) opaqueTris.Add(faces[i]);
            void AddPoint(Vector3 p)
            {
                verts.Add(p);
                bws.Add(bwHead);
            }
            void ScalpPatch(Func<int, Vector3> at, int cols)
            {
                int start = verts.Count;
                for (int c = 0; c < cols; c++) AddPoint(at(c));
                for (int c = 0; c + 2 < cols; c++)
                {
                    opaqueTris.Add(start + c);
                    opaqueTris.Add(start + c + 1);
                    opaqueTris.Add(start + c + 2);
                }
            }
            int[] Card(Func<int, int, Vector3> at, int rows, int cols, out int[] roots)
            {
                int start = verts.Count;
                for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++) AddPoint(at(r, c));
                AddGridTriangles(hairTris, start, rows, cols);
                var all = new int[rows * cols];
                for (int i = 0; i < all.Length; i++) all[i] = start + i;
                roots = new int[cols];
                for (int c = 0; c < cols; c++) roots[c] = start + c;
                return all;
            }

            if (withCap)
            {
                ScalpPatch(c => CapAt(0, c), 3);
                sm.Cap = Card(CapAt, 4, 3, out sm.CapRoots);
            }
            if (crossing)
            {
                // a card crossing the cap at a right angle: its plane is x = 0.05, the cap's is nearly z = const
                ScalpPatch(c => CrossAt(0, c), 3);
                sm.Crossing = Card(CrossAt, 4, 3, out _);
            }
            if (napeY.HasValue)
            {
                float y = napeY.Value;
                ScalpPatch(c => LowerAt(y, 0, c), 3);
                sm.Lower = Card((r, c) => LowerAt(y, r, c), 4, 3, out _);
            }
            ScalpPatch(c => FringeAt(0, c), 5);
            sm.Fringe = Card(FringeAt, 4, 5, out _);

            sm.Mesh = new Mesh { name = "SyntheticHairStack" };
            sm.Mesh.SetVertices(verts);
            sm.Mesh.boneWeights = bws.ToArray();
            sm.Mesh.bindposes = new[] { Matrix4x4.Translate(new Vector3(0f, 15.30f, 0f)) };
            sm.Mesh.subMeshCount = 2;
            sm.Mesh.SetTriangles(opaqueTris.ToArray(), 0);
            sm.Mesh.SetTriangles(hairTris.ToArray(), 1);

            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.IsNotNull(shader, "ClassicCharacter shader must load");
            sm.Mats = new[] { new Material(shader!), new Material(shader!) };
            sm.Mats[1].SetFloat("_AlphaThreshold", 0.5f);

            var profile = PartyHairProfile.ForModel("c102");
            Assert.IsNotNull(profile, "Yuna's hair profile");
            sm.Prepared = PartyHairMeshPrep.Prepare(sm.Mesh, sm.Mats, null, profile!, mutateInPlace: false, out sm.Info);
            Assert.IsNotNull(sm.Info, "expected PartyHairMeshInfo");
            Matrix4x4 inv = sm.Prepared.bindposes[sm.Info!.HeadUnityBone].inverse;
            sm.Strands = PartyHairMeshPrep.AnalyzeStrands(
                sm.Prepared, sm.Mats, null, sm.Info.HeadUnityBone, new Vector3(inv.m03, inv.m13, inv.m23),
                sm.Info.HairSubmeshes, profile!, out _, out _, out _, out _);
            sm.W = Weights(sm.Prepared);
            return sm;
        }

        private static void AddGridTriangles(List<int> tris, int start, int rows, int cols)
        {
            for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < cols - 1; c++)
            {
                int i0 = start + r * cols + c;
                int i1 = i0 + 1;
                int i2 = i0 + cols;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
        }

        [TearDown]
        public void TearDown()
        {
            PartyHairMeshPrep.StackRuleForced = null;
            PartyHairMeshPrep.FieldForced = null;
            PartyHairMeshPrep.FieldParallelReach = float.PositiveInfinity;
            PartyHairMeshPrep.FieldAverageForced = null;
            PartyHairMeshPrep.FieldBandForced = null;
        }

        [Test]
        public void StackLedgeAndItsAllowanceFollowTheGap()
        {
            Assert.That(PartyHairMeshPrep.StackLedge(0.15f, 0f, 0f), Is.True, "the nearest ledge");
            Assert.That(PartyHairMeshPrep.StackLedge(0.50f, 0f, 0f), Is.True, "the farthest ledge");
            Assert.That(PartyHairMeshPrep.StackLedge(0.149f, 0f, 0f), Is.False, "nearer: the cards slide over each other");
            Assert.That(PartyHairMeshPrep.StackLedge(0.501f, 0f, 0f), Is.False, "farther: nothing is stacked");
            Assert.That(PartyHairMeshPrep.StackLedge(-0.35f, 0f, 0f), Is.False, "a root above the free end is no ledge");
            Assert.That(PartyHairMeshPrep.StackLedge(0.30f, 0.30f, 0f), Is.True, "across: at the reach");
            Assert.That(PartyHairMeshPrep.StackLedge(0.30f, 0.31f, 0f), Is.False, "across: past the reach");
            Assert.That(PartyHairMeshPrep.StackLedge(0.30f, 0.22f, 0.22f), Is.False, "across: x and z together");
            float t = Drop / 0.75f;
            Assert.That(PartyHairMeshPrep.StackAllow(Drop), Is.EqualTo(t * t).Within(1e-5f), "squared over the reference length");
            Assert.That(PartyHairMeshPrep.StackAllow(0f), Is.EqualTo(0f));
            Assert.That(PartyHairMeshPrep.StackAllow(0.75f), Is.EqualTo(1f));
            Assert.That(PartyHairMeshPrep.StackAllow(2f), Is.EqualTo(1f), "never above 1");
        }

        [Test]
        public void PartyHairStackRuleDampsACapOverAnotherCardsRootedTopAndLeavesTheRest()
        {
            PartyHairMeshPrep.StackRuleForced = true;
            PartyHairMeshPrep.FieldForced = 0f;      // the stack rule is measured on the weights before the field
            // Lane B227: HD Yuna's cap cards swing from the crown while the nape strands under them are rooted 0.26-0.44
            // lower; the cap's free end left them and opened a seam. The cap over such a rooted top now swings as a whole
            // no more than hair of the gap's length; the card under it, a fringe and every root are untouched; a rooted
            // top level with the free end or far below it is no ledge.
            using var bound = Build(withCap: true, napeY: -15.10f);
            using var near = Build(withCap: true, napeY: -15.40f);
            using var far = Build(withCap: true, napeY: -14.80f);
            using var alone = Build(withCap: true, napeY: null);
            using var noCap = Build(withCap: false, napeY: -15.10f);

            var cap = ComponentOf(bound.Strands, bound.Cap);
            float allow = PartyHairMeshPrep.StackAllow(Drop);
            float capFree = Max(alone.W, alone.Cap);
            float boundFree = Max(bound.W, bound.Cap);
            float lowerTip = Max(bound.W, bound.Lower);
            TestContext.WriteLine(
                $"cap free end {capFree:F3} alone, {boundFree:F3} over the nape strand (scale {cap.StackScale:F3}, limit {cap.StackLimit:F3}, " +
                $"allow {allow:F3}); nape tip {lowerTip:F3} (without the cap {Max(noCap.W, noCap.Lower):F3}); " +
                $"fringe tip {Max(bound.W, bound.Fringe):F3}; stacked {bound.Info!.StackedCards}/{near.Info!.StackedCards}/{far.Info!.StackedCards}/{alone.Info!.StackedCards}");

            Assert.That(capFree, Is.GreaterThan(allow), "the cap's free end swings more than the gap allows on its own");
            Assert.That(bound.Info.StackedCards, Is.EqualTo(1), "only the cap is on a ledge");
            Assert.That(cap.StackScale, Is.LessThan(1f));
            Assert.That(cap.StackLimit, Is.EqualTo(allow).Within(1e-4f));
            Assert.That(boundFree, Is.EqualTo(allow).Within(1e-3f), "the free end keeps exactly the allowance");
            for (int i = 0; i < bound.Cap.Length; i++)
            {
                int v = bound.Cap[i];
                Assert.That(bound.W[v], Is.EqualTo(cap.StackScale * alone.W[v]).Within(1e-4f), $"cap vertex {i}: scaled as a whole");
            }
            Assert.That(Max(bound.W, bound.CapRoots), Is.EqualTo(0f), "the cap's roots stay pinned");

            Assert.That(lowerTip, Is.GreaterThan(0.30f), "the card under the cap still sways");
            for (int i = 0; i < bound.Lower.Length; i++)
                Assert.That(bound.W[bound.Lower[i]], Is.EqualTo(noCap.W[noCap.Lower[i]]).Within(1e-5f), $"nape vertex {i}: untouched");
            Assert.That(Max(bound.W, bound.Fringe), Is.GreaterThan(0.30f), "the fringe still sways");
            for (int i = 0; i < bound.Fringe.Length; i++)
                Assert.That(bound.W[bound.Fringe[i]], Is.EqualTo(alone.W[alone.Fringe[i]]).Within(1e-5f), $"fringe vertex {i}: untouched");

            foreach (var (name, m) in new[] { ("level", near), ("far", far), ("alone", alone) })
            {
                Assert.That(m.Info!.StackedCards, Is.EqualTo(0), $"{name}: no ledge");
                Assert.That(ComponentOf(m.Strands, m.Cap).StackScale, Is.EqualTo(1f), $"{name}: the cap keeps its sway");
                for (int i = 0; i < m.Cap.Length; i++)
                    Assert.That(m.W[m.Cap[i]], Is.EqualTo(alone.W[alone.Cap[i]]).Within(1e-5f), $"{name}: cap vertex {i} unchanged");
            }
        }

        [Test]
        public void HairCardsStopCastingWhileOtherCardsStillCast()
        {
            // Lane B227: the cards of a submesh that is all hair do not cast (a hair card's shadow fell on the hair
            // under it); a body card still casts (B225 review); a non-card never does.
            Assert.That(ShadowSettings.CastsCard(card: false, hair: false), Is.False);
            Assert.That(ShadowSettings.CastsCard(card: false, hair: true), Is.False);
            Assert.That(ShadowSettings.CastsCard(card: true, hair: false), Is.True, "a body card casts");
            Assert.That(ShadowSettings.CastsCard(card: true, hair: true), Is.False, "a hair card does not cast");

            var shader = Shader.Find("FFXU/Classic/Character");
            Assert.IsNotNull(shader, "ClassicCharacter shader must load");
            var mat = new Material(shader!);
            try
            {
                // a hair card: drawn blended with the depth write (the B225 state)
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 1f);
                ShadowSettings.Material(mat, "chr", ShadowSettings.CastsCard(card: true, hair: true));
                Assert.That(mat.GetShaderPassEnabled("ShadowCaster"), Is.False, "a hair card has no ShadowCaster pass");
                ShadowSettings.Material(mat, "chr", ShadowSettings.CastsCard(card: true, hair: false));
                Assert.That(mat.GetShaderPassEnabled("ShadowCaster"), Is.True, "a body card keeps its ShadowCaster pass");
                // the receive flag is the shader's own float: the editor's copy of the shader does not declare it
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void StackRuleCensusOnTheRealPartyModelsBindsOnlyFreeEndsOverARootedTop()
        {
            PartyHairMeshPrep.StackRuleForced = true;
            PartyHairMeshPrep.FieldForced = 0f;      // the stack rule is measured on the weights before the field
            // Lane B227: every HD and standard party model from the import cache (game data, never into git). The
            // census: which cards the rule binds, that each bound free end keeps no more than its allowance, and B198's
            // invariants (roots 0, tips and Rikku's fringe still sway).
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");

            string[] models =
            {
                "c001", "c002", "c003", "c004", "c005", "c006", "c007",
                "c101", "c102", "c103", "c104", "c105", "c106", "c107",
            };
            var stackedById = new Dictionary<string, int>();
            int cards = 0, stacked = 0;
            foreach (string id in models)
            {
                string path = Path.Combine(dir!, id + ".glb");
                Assert.IsTrue(File.Exists(path), $"missing {path}");
                var profile = PartyHairProfile.ForModel(id);
                Assert.IsNotNull(profile, $"profile for {id}");
                var mesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var mats, out var clothMask);
                try
                {
                    var prepared = PartyHairMeshPrep.Prepare(mesh, mats, clothMask, profile!, mutateInPlace: false, out var info);
                    try
                    {
                        Assert.IsNotNull(info, $"{id}: expected PartyHairMeshInfo");
                        var w = Weights(prepared);
                        Matrix4x4 inv = prepared.bindposes[info!.HeadUnityBone].inverse;
                        var strands = PartyHairMeshPrep.AnalyzeStrands(
                            prepared, mats, clothMask, info.HeadUnityBone, new Vector3(inv.m03, inv.m13, inv.m23),
                            info.HairSubmeshes, profile!, out _, out _, out _, out _);
                        Assert.That(strands.Count, Is.GreaterThan(0), $"{id}: expected hair cards");

                        int bound = 0, sharedTips = 0;
                        float leastScale = 1f, maxRootW = 0f, maxTipW = 0f, frontTipW = 0f;
                        foreach (var st in strands)
                        {
                            bool isBound = st.StackScale < 1f - 1e-4f;
                            Assert.That(st.StackScale, Is.GreaterThan(0f).And.LessThanOrEqualTo(1f), $"{id}: a factor, nothing grows");
                            Assert.That(st.StackLimit, Is.GreaterThanOrEqualTo(0f).And.LessThanOrEqualTo(1f));
                            if (isBound)
                            {
                                bound++;
                                if (st.StackScale < leastScale) leastScale = st.StackScale;
                                Assert.That(st.StackLimit, Is.LessThan(1f), $"{id}: a bound card has a limit");
                                Assert.That(st.DrivenVertices.Length, Is.GreaterThan(0), $"{id}: a bound card still sways a little");
                                foreach (int v in st.DrivenVertices)
                                    Assert.That(w[v], Is.LessThanOrEqualTo(st.StackLimit + 1e-3f),
                                        $"{id}: the card's own weights swing no more than the gap allows");
                                var driven = new HashSet<int>(st.DrivenVertices);
                                foreach (int ti in st.TipVertices)
                                    if (!driven.Contains(ti) && w[ti] > st.StackLimit + 1e-3f) sharedTips++;
                            }
                            else
                            {
                                Assert.That(st.StackLimit, Is.EqualTo(1f), $"{id}: an unbound card has no limit");
                            }
                            float limit = isBound ? st.StackLimit : 1f;
                            foreach (int ri in st.RootVertices)
                            {
                                if (w[ri] > maxRootW) maxRootW = w[ri];
                                Assert.That(w[ri], Is.EqualTo(0f), $"{id}: every root stays pinned");
                            }
                            foreach (int ti in st.TipVertices)
                            {
                                Assert.That(w[ti], Is.LessThanOrEqualTo(limit + 1e-3f), $"{id}: a free end over a ledge swings no more than the gap allows");
                                if (w[ti] > maxTipW) maxTipW = w[ti];
                                if (st.IsFront && w[ti] > frontTipW) frontTipW = w[ti];
                            }
                        }
                        Assert.That(bound, Is.EqualTo(info.StackedCards), $"{id}: the log line's count is the census");
                        Assert.That(maxTipW, Is.GreaterThanOrEqualTo(0.45f), $"{id}: hair tips must still sway");
                        if (id == "c007" || id == "c107")
                            Assert.That(frontTipW, Is.GreaterThan(0.50f), $"{id}: Rikku fringe tips must still move");
                        stackedById[id] = bound;
                        cards += strands.Count;
                        stacked += bound;
                        TestContext.WriteLine(
                            $"stack census {id} ({profile!.Key}): cards={strands.Count} stacked={bound} leastScale={leastScale:F3} " +
                            $"maxRootW={maxRootW:F4} maxTipW={maxTipW:F3} frontTipW={frontTipW:F3} " +
                            $"tipVertsBeyondTheLimitDrivenByAnotherCard={sharedTips}");
                    }
                    finally
                    {
                        if (!ReferenceEquals(prepared, mesh)) UnityEngine.Object.DestroyImmediate(prepared);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                    if (mats != null) foreach (var m in mats) if (m != null) UnityEngine.Object.DestroyImmediate(m);
                }
            }
            TestContext.WriteLine($"stack census: {stacked} of {cards} cards bound");
            Assert.That(stacked, Is.GreaterThan(0), "the census sees stacked cards");
            Assert.That(stackedById["c102"], Is.GreaterThan(0), "HD Yuna, the reported model, has cards on a ledge");
        }
        [Test]
        public void HairMaterialsAreFoundBySubmeshNotByIndex()
        {
            // Lane B227: hair is known per submesh, materials are cached per glTF material index, and on HD Yuna submesh i
            // draws material i - 1 from submesh 1 on (submeshes 0 and 1 share material 0): a submesh index read as a
            // material index turned casting off on the wrong submeshes.
            int[] yuna = { 0, 0, 1, 2, 3, 4, 5 };
            Assert.That(HairAsset.HairMaterialsOf(new[] { 0, 1 }, yuna), Is.EqualTo(new[] { 0 }));
            Assert.That(HairAsset.HairMaterialsOf(new[] { 3, 5, 2 }, yuna), Is.EqualTo(new[] { 2, 4, 1 }));
            Assert.That(HairAsset.HairMaterialsOf(new[] { 3, 7 }, yuna), Is.EqualTo(new[] { 2 }), "a submesh with no slot is skipped");
            Assert.That(HairAsset.HairMaterialsOf(new[] { 2 }, new[] { -1, -1, -1 }), Is.Empty, "no material: none");
        }

        [Test]
        public void AMaterialThatAnotherSubmeshDrawsWithIsNotHairSAlone()
        {
            // Lane B227: standard Tidus's submesh 4 draws with the material of his hair submeshes 0-3 (the census prints
            // the real lists): switching that material would have stopped the other submesh's shadow with the hair's.
            Assert.That(HairAsset.HairOnlyMaterialsOf(new[] { 0, 1, 2, 3 }, new[] { 0, 0, 0, 0, 0, 1 }), Is.Empty,
                "every hair material is drawn by submesh 4 too");
            Assert.That(HairAsset.HairOnlyMaterialsOf(new[] { 0, 1 }, new[] { 3, 4, 3, 5 }), Is.EqualTo(new[] { 4 }),
                "material 3 is submesh 2's as well; only material 4 is hair's alone");
            Assert.That(HairAsset.HairOnlyMaterialsOf(new[] { 0, 1, 2 }, new[] { 3, 3, 4, 5 }), Is.EqualTo(new[] { 3, 4 }),
                "two hair submeshes on one material, once");
            Assert.That(HairAsset.HairOnlyMaterialsOf(new[] { 2, 7 }, new[] { 3, 4, -1 }), Is.Empty, "no material, or no slot: none");
        }

        private static UnityEngine.Material Casting(string name)
        {
            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null, "the test needs a shader with a ShadowCaster pass");
            var m = new UnityEngine.Material(shader) { name = name };
            Assert.That(m.GetShaderPassEnabled("ShadowCaster"), Is.True, "a new material casts");
            return m;
        }

        private static void Destroy(params UnityEngine.Material[] materials)
        {
            foreach (var m in materials) UnityEngine.Object.DestroyImmediate(m);
        }

        [Test]
        public void HairOnASharedMaterialStopsCastingAndTheBodyKeepsCasting()
        {
            // Lane B227: slots 0 (hair) and 2 (body) draw with A. The hair slot gets its own copy; A still casts for the
            // body; slot 1 (body) is not touched.
            Assert.That(ShadowSettings.CastsCard(true, true), Is.False, "the test runs with hair not casting");
            var a = Casting("A"); var b = Casting("B"); var copy = Casting("hair copy of A");
            try
            {
                var slots = new UnityEngine.Material[] { a, b, a };
                bool replaced = HairAsset.StopHairCasting(
                    slots, new[] { 0 }, new[] { 5, 6, 5 }, index => { Assert.That(index, Is.EqualTo(5)); return copy; }, out int casting);
                Assert.That(replaced, Is.True, "slot 0 was replaced");
                Assert.That(slots, Is.EqualTo(new UnityEngine.Material[] { copy, b, a }));
                Assert.That(casting, Is.Zero);
                Assert.That(copy.GetShaderPassEnabled("ShadowCaster"), Is.False, "the hair copy does not cast");
                Assert.That(a.GetShaderPassEnabled("ShadowCaster"), Is.True, "the body on A still casts");
                Assert.That(b.GetShaderPassEnabled("ShadowCaster"), Is.True, "a slot that is not hair is left alone");
            }
            finally { Destroy(a, b, copy); }
        }

        [Test]
        public void HairOnItsOwnMaterialStopsCastingWithoutACopy()
        {
            Assert.That(ShadowSettings.CastsCard(true, true), Is.False, "the test runs with hair not casting");
            var a = Casting("A"); var b = Casting("B");
            try
            {
                var slots = new UnityEngine.Material[] { a, b };
                bool replaced = HairAsset.StopHairCasting(slots, new[] { 1, 7 }, new[] { 5, 6 },
                    _ => { Assert.Fail("no copy for a material only hair draws with"); return null; }, out int casting);
                Assert.That(replaced, Is.False);
                Assert.That(casting, Is.Zero);
                Assert.That(slots[1], Is.SameAs(b));
                Assert.That(b.GetShaderPassEnabled("ShadowCaster"), Is.False, "hair submesh 1; submesh 7 has no slot");
                Assert.That(a.GetShaderPassEnabled("ShadowCaster"), Is.True);
            }
            finally { Destroy(a, b); }
        }

        [Test]
        public void HairOnASharedMaterialWithNoCopyIsCountedAndTheBodyKeepsCasting()
        {
            Assert.That(ShadowSettings.CastsCard(true, true), Is.False, "the test runs with hair not casting");
            var a = Casting("A"); var b = Casting("B");
            try
            {
                var slots = new UnityEngine.Material[] { a, b, a };
                bool replaced = HairAsset.StopHairCasting(slots, new[] { 0 }, new[] { 5, 6, 5 }, _ => null, out int casting);
                Assert.That(replaced, Is.False);
                Assert.That(casting, Is.EqualTo(1), "the hair slot still casts, and is counted");
                Assert.That(slots, Is.EqualTo(new UnityEngine.Material[] { a, b, a }));
                Assert.That(a.GetShaderPassEnabled("ShadowCaster"), Is.True, "the body's shadow is never traded for the hair's");
            }
            finally { Destroy(a, b); }
        }

        [Test]
        public void PartyHairFieldDampsACapOverAnotherCardAndLeavesHairAlone()
        {
            // Lane B227: the field. A card over another card's rooted top swings less there (roots count in that card's
            // average); nothing swings more than before; hair with no other hanging card near it keeps its own weights to
            // the digit; roots stay 0.
            PartyHairMeshPrep.FieldForced = 0f;
            using var plainNear = Build(withCap: true, napeY: -15.40f);
            using var plainFar = Build(withCap: true, napeY: -15.10f);
            using var plainAlone = Build(withCap: true, napeY: null);
            PartyHairMeshPrep.FieldForced = PartyHairMeshPrep.FieldDefaultRadius;
            using var fieldNear = Build(withCap: true, napeY: -15.40f);
            using var fieldFar = Build(withCap: true, napeY: -15.10f);
            using var fieldAlone = Build(withCap: true, napeY: null);
            PartyHairMeshPrep.FieldForced = 0f;

            float plainFree = Max(plainNear.W, plainNear.Cap), fieldFree = Max(fieldNear.W, fieldNear.Cap);
            TestContext.WriteLine(
                $"cap free end {plainFree:F3} without the field, {fieldFree:F3} with it (radius {PartyHairMeshPrep.FieldDefaultRadius:F2}); " +
                $"{Max(plainFar.W, plainFar.Cap):F3} against {Max(fieldFar.W, fieldFar.Cap):F3} one ledge lower; " +
                $"nape tip {Max(fieldNear.W, fieldNear.Lower):F3}; fringe tip {Max(fieldNear.W, fieldNear.Fringe):F3}");
            Assert.That(fieldFree, Is.InRange(0f, plainFree - 0.05f), "the cap over the nape strand swings less");
            Assert.That(Max(fieldFar.W, fieldFar.Cap), Is.LessThanOrEqualTo(Max(plainFar.W, plainFar.Cap)), "a ledge lower: no more");
            Assert.That(Max(fieldNear.W, fieldNear.Lower), Is.EqualTo(Max(plainNear.W, plainNear.Lower)).Within(1e-5f), "the card under it keeps its sway");
            Assert.That(Max(fieldNear.W, fieldNear.CapRoots), Is.EqualTo(0f), "roots stay pinned");
            Assert.That(ComponentOf(fieldNear.Strands, fieldNear.Cap).FieldVertices, Is.GreaterThan(0), "the cap's component reports the field");
            Assert.That(ComponentOf(plainNear.Strands, plainNear.Cap).FieldVertices, Is.EqualTo(0));
            Assert.That(fieldNear.W.Length, Is.EqualTo(plainNear.W.Length));
            for (int v = 0; v < fieldNear.W.Length; v++)
                Assert.That(fieldNear.W[v], Is.LessThanOrEqualTo(plainNear.W[v] + 1e-5f), $"vertex {v}: never swings more than without the field");
            for (int i = 0; i < fieldAlone.Cap.Length; i++)
                Assert.That(fieldAlone.W[fieldAlone.Cap[i]], Is.EqualTo(plainAlone.W[plainAlone.Cap[i]]).Within(1e-6f), $"cap vertex {i} alone, unchanged");
            for (int i = 0; i < fieldAlone.Fringe.Length; i++)
                Assert.That(fieldAlone.W[fieldAlone.Fringe[i]], Is.EqualTo(plainAlone.W[plainAlone.Fringe[i]]).Within(1e-6f), $"fringe vertex {i} never touched");
            for (int i = 0; i < fieldNear.Fringe.Length; i++)
                Assert.That(fieldNear.W[fieldNear.Fringe[i]], Is.EqualTo(plainNear.W[plainNear.Fringe[i]]).Within(1e-6f), $"fringe vertex {i} never touched");
        }

        [Test]
        public void FieldCensusOnTheRealPartyModelsKeepsB198AndHoldsHairOverHair()
        {
            // Lane B227: every HD and standard party model from the import cache (game data, never into git), without the
            // field and with it at several radii: B198's invariants, how many free vertices take it and how much of their
            // sway they keep, and whether hair that lies on hair in the bind pose swings more alike. Pairs of free vertices
            // of two cards within 0.10 of each other that lie on each other (parallel, or one in front of the other along a
            // normal) and whose weights lie more than 0.30 apart: how many without the field and with it. Pairs that merely
            // cross are counted apart and left alone. The default radius is asserted on every model; the other radii are
            // printed to choose it by.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");
            string[] models =
            {
                "c001", "c002", "c003", "c004", "c005", "c006", "c007",
                "c101", "c102", "c103", "c104", "c105", "c106", "c107",
            };
            float[] radii = { 0.10f, 0.12f, 0.15f, 0.20f };
            float use = PartyHairMeshPrep.FieldDefaultRadius;
            var problems = new List<string>();
            static long Key(int x, int y, int z) => ((long)(x + 4096) << 26) | ((long)(y + 4096) << 13) | (long)(z + 4097);
            foreach (string id in models)
            {
                string path = Path.Combine(dir!, id + ".glb");
                Assert.IsTrue(File.Exists(path), $"missing {path}");
                var profile = PartyHairProfile.ForModel(id);
                Assert.IsNotNull(profile, $"profile for {id}");
                PartyHairMeshPrep.FieldForced = 0f;
                var plainMesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var plainMats, out var plainCloth);
                var plainClock = System.Diagnostics.Stopwatch.StartNew();
                var plain = PartyHairMeshPrep.Prepare(plainMesh, plainMats, plainCloth, profile!, mutateInPlace: false, out var plainInfo);
                plainClock.Stop();
                Assert.IsNotNull(plainInfo, $"{id}: expected PartyHairMeshInfo without the field");
                Matrix4x4 plainInv = plain.bindposes[plainInfo!.HeadUnityBone].inverse;
                Vector3 head = new Vector3(plainInv.m03, plainInv.m13, plainInv.m23);
                var plainStrands = PartyHairMeshPrep.AnalyzeStrands(
                    plain, plainMats, plainCloth, plainInfo.HeadUnityBone, head, plainInfo.HairSubmeshes, profile!, out _, out _, out _, out _);
                var w0 = Weights(plain);
                float maxPlain = MaxOf(w0);
                var pts = plain.vertices;

                // Which card, with which normal, each vertex is on; the free vertices; the close pairs, found once on the
                // mesh without the field (the field only lowers weights).
                var cardOf = new int[w0.Length];
                var normalOf = new Vector3[w0.Length];
                for (int v = 0; v < w0.Length; v++) cardOf[v] = -1;
                int cards = 0;
                foreach (var st in plainStrands)
                {
                    if (st.IsUpright) continue;
                    int ci = cards++;
                    for (int k = 0; k < st.Vertices.Length; k++) { cardOf[st.Vertices[k]] = ci; normalOf[st.Vertices[k]] = st.Normals[k]; }
                }
                var free = new List<int>();
                float sway0 = 0f;
                for (int v = 0; v < w0.Length; v++)
                {
                    if (w0[v] <= 0.01f) continue;
                    free.Add(v);
                    sway0 += w0[v];
                }
                var grid = new Dictionary<long, List<int>>();
                foreach (int v in free)
                {
                    long key = Key(
                        (int)Math.Floor(pts[v].x / 0.1), (int)Math.Floor(pts[v].y / 0.1), (int)Math.Floor(pts[v].z / 0.1));
                    if (!grid.TryGetValue(key, out var inCell)) grid.Add(key, inCell = new List<int>(8));
                    inCell.Add(v);
                }
                var pairs = new List<(int a, int b)>();
                foreach (var kv in grid)
                {
                    Vector3 c = pts[kv.Value[0]];
                    int cx = (int)Math.Floor(c.x / 0.1), cy = (int)Math.Floor(c.y / 0.1), cz = (int)Math.Floor(c.z / 0.1);
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var around)) continue;
                        foreach (int a in kv.Value)
                        foreach (int b in around)
                        {
                            if (b <= a || (pts[a] - pts[b]).sqrMagnitude > 0.01f) continue;
                            pairs.Add((a, b));
                        }
                    }
                }
                var overlapping = new bool[pairs.Count];
                int overlaps = 0, crossings = 0;
                for (int k = 0; k < pairs.Count; k++)
                {
                    (int a, int b) = pairs[k];
                    if (cardOf[a] == cardOf[b]) continue;
                    if (PartyHairMeshPrep.Overlaps(normalOf[a], normalOf[b], pts[b] - pts[a])) { overlapping[k] = true; overlaps++; }
                    else crossings++;
                }

                foreach (float radius in radii)
                {
                    PartyHairMeshPrep.FieldForced = radius;
                    var mesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var mats, out var clothMask);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var prepared = PartyHairMeshPrep.Prepare(mesh, mats, clothMask, profile!, mutateInPlace: false, out var info);
                    clock.Stop();
                    Assert.IsNotNull(info, $"{id}: expected PartyHairMeshInfo");
                    Matrix4x4 inv = prepared.bindposes[info!.HeadUnityBone].inverse;
                    Vector3 head2 = new Vector3(inv.m03, inv.m13, inv.m23);
                    var strands = PartyHairMeshPrep.AnalyzeStrands(
                        prepared, mats, clothMask, info.HeadUnityBone, head2, info.HairSubmeshes, profile!, out _, out _, out _, out _);
                    PartyHairMeshPrep.FieldForced = 0f;
                    try
                    {
                        var w = Weights(prepared);
                        float maxRootW = 0f, maxTipW = 0f, frontTipW = 0f, maxW = 0f, sway = 0f;
                        int taking = 0, lowered = 0;
                        foreach (var st in strands)
                        {
                            if (!st.IsUpright && st.FieldVertices > 0) taking++;
                            foreach (int v in st.RootVertices) maxRootW = Mathf.Max(maxRootW, w[v]);
                            float tip = Max(w, st.TipVertices);
                            maxTipW = Mathf.Max(maxTipW, tip);
                            if (st.IsFront) frontTipW = Mathf.Max(frontTipW, tip);
                        }
                        foreach (int v in free)
                        {
                            sway += w[v];
                            if (w[v] < w0[v] - 1e-4f) lowered++;
                        }
                        for (int v = 0; v < w.Length; v++) maxW = Mathf.Max(maxW, w[v]);
                        int wideOver = 0, wideOver0 = 0, wideCross = 0, wideCross0 = 0, wideSame = 0, notHeld = 0;
                        float gap = 0f, gap0 = 0f;
                        var examples = new List<string>(6);
                        for (int k = 0; k < pairs.Count; k++)
                        {
                            (int a, int b) = pairs[k];
                            float g1 = Mathf.Abs(w[a] - w[b]), g0 = Mathf.Abs(w0[a] - w0[b]);
                            gap = Mathf.Max(gap, g1);
                            gap0 = Mathf.Max(gap0, g0);
                            bool two = cardOf[a] != cardOf[b];
                            if (two && g0 > 0.30f) { if (overlapping[k]) wideOver0++; else wideCross0++; }
                            if (g1 <= 0.30f) continue;
                            wideSame += two ? 0 : 1;
                            if (!two) continue;
                            if (!overlapping[k]) { wideCross++; continue; }
                            wideOver++;
                            int hi = w[a] >= w[b] ? a : b, lo = hi == a ? b : a;
                            if (w[hi] >= w0[hi] - 1e-4f) notHeld++;
                            if (radius == use && examples.Count < 6)
                            {
                                examples.Add(
                                    $"{w[hi]:F2} over {w[lo]:F2} (own {w0[hi]:F2} and {w0[lo]:F2}), {(pts[a] - pts[b]).magnitude:F2} apart; " +
                                    $"the freer one {pts[hi].y - head.y:F2} below the head bone, side {pts[hi].x - head.x:F2}, " +
                                    $"back {pts[hi].z - head.z:F2}");
                            }
                        }
                        int[] materialIndices = MaterialIndicesOf(path);
                        var hairMaterials = new List<int>(info.HairSubmeshes.Length);
                        var sharedMaterials = new List<string>(info.HairSubmeshes.Length);
                        foreach (int submesh in info.HairSubmeshes)
                        {
                            int material = (uint)submesh < (uint)materialIndices.Length ? materialIndices[submesh] : -1;
                            hairMaterials.Add(material);
                            var others = new List<int>();
                            for (int i = 0; i < materialIndices.Length; i++)
                                if (Array.IndexOf(info.HairSubmeshes, i) < 0 && materialIndices[i] == material) others.Add(i);
                            if (others.Count > 0) sharedMaterials.Add($"material {material} on submeshes {string.Join(",", others)}");
                        }
                        if (radius == use && sharedMaterials.Count > 0 && id.StartsWith("c1", StringComparison.Ordinal))
                            problems.Add($"{id}: an HD model's hair material is drawn by another submesh too ({sharedMaterials[0]})");
                        TestContext.WriteLine(
                            $"field census {id} radius {radius:F2}: hanging cards {cards}, {taking} take the field; free vertices lowered " +
                            $"{lowered} of {free.Count}; sway kept {100f * sway / Mathf.Max(1e-6f, sway0):F0} %; close pairs {pairs.Count}: " +
                            $"{overlaps} on two cards lying on each other, {crossings} crossing; the lying pairs more than 0.30 apart " +
                            $"{wideOver0} without the field, {wideOver} with ({notHeld} with the freer vertex not held down); crossing pairs " +
                            $"{wideCross0} without, {wideCross} with; on one card {wideSame} with; greatest weight gap {gap0:F3} without the field, " +
                            $"{gap:F3} with; maxRootW={maxRootW:F4} maxTipW={maxTipW:F3} frontTipW={frontTipW:F3} maxW={maxW:F3}; " +
                            $"prepare {plainClock.Elapsed.TotalMilliseconds:F0} ms without the field, {clock.Elapsed.TotalMilliseconds:F0} ms with" +
                            (radius == use
                                ? $"; hair submeshes [{string.Join(",", info.HairSubmeshes)}] on materials [{string.Join(",", hairMaterials)}]; " +
                                  (sharedMaterials.Count == 0
                                      ? "no other submesh draws with them"
                                      : "other submeshes draw with them too: " + string.Join("; ", sharedMaterials)) +
                                  "; this is the default radius"
                                : ""));
                        foreach (string e in examples) TestContext.WriteLine("   lying on each other: " + e);
                        if (radius != use) continue;
                        if (maxRootW > 1e-5f) problems.Add($"{id}: roots pinned (greatest root weight {maxRootW:F4})");
                        if (maxTipW < 0.45f) problems.Add($"{id}: the tips still sway (greatest tip weight {maxTipW:F3})");
                        if (maxW > 1.0001f || maxW > maxPlain + 1e-4f)
                            problems.Add($"{id}: nothing swings more than before (greatest weight {maxW:F3}, {maxPlain:F3} without the field)");
                        if (sway < 0.20f * sway0) problems.Add($"{id}: most of the hair's sway is kept ({100f * sway / sway0:F0} %)");
                        if ((id == "c007" || id == "c107") && frontTipW <= 0.50f)
                            problems.Add($"{id}: Rikku's fringe (front tip weight {frontTipW:F3})");
                        if (wideOver0 >= 20 && wideOver > wideOver0 / 4 + 1)
                            problems.Add($"{id}: far fewer lying pairs of close vertices swing apart ({wideOver0} without the field, {wideOver} with)");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(prepared);
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                }
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(plainMesh);
            }
            Assert.That(problems, Is.Empty, "the field on the real party models");
        }

        /// <summary>The glTF material index of each submesh of a model's first mesh (submesh i is primitive i).</summary>
        private static int[] MaterialIndicesOf(string path)
        {
            // the test assembly has no JSON library: the GLB's JSON chunk is walked for the first mesh's primitives
            byte[] data = File.ReadAllBytes(path);
            int jsonLen = BitConverter.ToInt32(data, 12);
            var json = System.Text.Encoding.UTF8.GetString(data, 20, jsonLen);
            static int After(string text, int from, char c) => text.IndexOf(c, Math.Max(0, from));
            int first = After(json, After(json, json.IndexOf("\"meshes\"", StringComparison.Ordinal), '[') + 1, '{');
            int primitives = After(json, json.IndexOf("\"primitives\"", first, StringComparison.Ordinal), '[');
            var result = new List<int>();
            int depth = 0, start = -1;
            for (int i = primitives + 1; i < json.Length && depth >= 0; i++)
            {
                char c = json[i];
                if (c == '{') { if (depth++ == 0) start = i; }
                else if (c == '}')
                {
                    if (--depth > 0) continue;
                    int at = json.Substring(start, i - start).IndexOf("\"material\":", StringComparison.Ordinal);
                    int value = -1;
                    for (int d = start + at + 11; at >= 0 && d < i && char.IsDigit(json[d]); d++)
                        value = value < 0 ? json[d] - '0' : value * 10 + (json[d] - '0');
                    result.Add(value);
                }
                else if (c == ']') break;
            }
            return result.ToArray();
        }

        [Test]
        public void FieldRuleExperiment()
        {
            // TEMPORARY (lane B227): what the radius and the reach of the parallel case do on the real models.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (Environment.GetEnvironmentVariable("FFXU_HAIR_FIELD_VARIANTS") != "1" || string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HAIR_FIELD_VARIANTS=1 and FFXU_HD_CENSUS_DIR");
            string[] models =
            {
                "c001", "c002", "c003", "c004", "c005", "c006", "c007",
                "c101", "c102", "c103", "c104", "c105", "c106", "c107",
            };
            float inf = float.PositiveInfinity;
            var rules = new (string name, float radius, float parallel, bool average, int band)[]
            {
                ("least r 0.12", 0.12f, inf, false, 0),
                ("least r 0.10", 0.10f, inf, false, 0),
                ("least r 0.08", 0.08f, inf, false, 0),
                ("least r 0.07", 0.07f, inf, false, 0),
                ("least r 0.06", 0.06f, inf, false, 0),
                ("least r 0.05", 0.05f, inf, false, 0),
                ("least r 0.04", 0.04f, inf, false, 0),
                ("least r 0.03", 0.03f, inf, false, 0),
                ("least r 0.12 parallel within 0.05", 0.12f, 0.05f, false, 0),
                ("least r 0.12 parallel within 0.03", 0.12f, 0.03f, false, 0),
                ("least r 0.08 parallel within 0.03", 0.08f, 0.03f, false, 0),
                ("average r 0.12", 0.12f, inf, true, 0),
                ("average r 0.10", 0.10f, inf, true, 0),
                ("average r 0.07", 0.07f, inf, true, 0),
                ("average r 0.05", 0.05f, inf, true, 0),
                ("average r 0.12 beyond band", 0.12f, inf, true, 1),
                ("average r 0.10 beyond band", 0.10f, inf, true, 1),
                ("average r 0.07 beyond band", 0.07f, inf, true, 1),
                ("average r 0.12 root band", 0.12f, inf, true, 2),
                ("average r 0.10 root band", 0.10f, inf, true, 2),
                ("average r 0.07 root band", 0.07f, inf, true, 2),
            };
            static long Key(int x, int y, int z) => ((long)(x + 4096) << 26) | ((long)(y + 4096) << 13) | (long)(z + 4097);
            foreach (string id in models)
            {
                string path = Path.Combine(dir!, id + ".glb");
                var profile = PartyHairProfile.ForModel(id);
                PartyHairMeshPrep.FieldForced = 0f;
                PartyHairMeshPrep.FieldParallelReach = inf;
                PartyHairMeshPrep.FieldAverageForced = false;
                PartyHairMeshPrep.FieldBandForced = 0;
                var plainMesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var plainMats, out var plainCloth);
                var plain = PartyHairMeshPrep.Prepare(plainMesh, plainMats, plainCloth, profile!, mutateInPlace: false, out var plainInfo);
                Matrix4x4 plainInv = plain.bindposes[plainInfo!.HeadUnityBone].inverse;
                var plainStrands = PartyHairMeshPrep.AnalyzeStrands(
                    plain, plainMats, plainCloth, plainInfo.HeadUnityBone, new Vector3(plainInv.m03, plainInv.m13, plainInv.m23),
                    plainInfo.HairSubmeshes, profile!, out _, out _, out _, out _);
                var w0 = Weights(plain);
                var pts = plain.vertices;
                var cardOf = new int[w0.Length];
                var normalOf = new Vector3[w0.Length];
                var geoOf = new float[w0.Length];
                var bandOf = new float[w0.Length];
                for (int v = 0; v < w0.Length; v++) cardOf[v] = -1;
                int cards = 0;
                float bandMin = float.MaxValue, bandMax = 0f;
                foreach (var st in plainStrands)
                {
                    if (st.IsUpright) continue;
                    int ci = cards++;
                    bandMin = Mathf.Min(bandMin, st.RootBand); bandMax = Mathf.Max(bandMax, st.RootBand);
                    for (int k = 0; k < st.Vertices.Length; k++)
                    {
                        int v = st.Vertices[k];
                        cardOf[v] = ci; normalOf[v] = st.Normals[k];
                        if (geoOf[v] == 0f || st.Geo[k] < geoOf[v]) { geoOf[v] = st.Geo[k]; bandOf[v] = st.RootBand; }
                    }
                }
                var free = new List<int>();
                float sway0 = 0f;
                for (int v = 0; v < w0.Length; v++)
                    if (w0[v] > 0.01f) { free.Add(v); sway0 += w0[v]; }
                var grid = new Dictionary<long, List<int>>();
                foreach (int v in free)
                {
                    long key = Key((int)Math.Floor(pts[v].x / 0.1), (int)Math.Floor(pts[v].y / 0.1), (int)Math.Floor(pts[v].z / 0.1));
                    if (!grid.TryGetValue(key, out var inCell)) grid.Add(key, inCell = new List<int>(8));
                    inCell.Add(v);
                }
                var all = new List<(int a, int b)>();
                foreach (var kv in grid)
                {
                    Vector3 c = pts[kv.Value[0]];
                    int cx = (int)Math.Floor(c.x / 0.1), cy = (int)Math.Floor(c.y / 0.1), cz = (int)Math.Floor(c.z / 0.1);
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var around)) continue;
                        foreach (int a in kv.Value)
                        foreach (int b in around)
                            if (b > a && (pts[a] - pts[b]).sqrMagnitude <= 0.01f && cardOf[a] != cardOf[b]) all.Add((a, b));
                    }
                }
                int parOnly = 0, frontOnly = 0, both = 0;
                var apart = new int[4];
                var lower = new int[5];
                foreach (var (a, b) in all)
                {
                    if (Mathf.Abs(w0[a] - w0[b]) <= 0.30f) continue;
                    Vector3 off = pts[b] - pts[a];
                    float d = off.magnitude;
                    bool parallel = Mathf.Abs(Vector3.Dot(normalOf[a], normalOf[b])) >= 0.7071f;
                    Vector3 toward = d > 1e-5f ? off / d : Vector3.up;
                    bool front = d <= 1e-5f || Mathf.Abs(Vector3.Dot(normalOf[a], toward)) >= 0.7071f
                        || Mathf.Abs(Vector3.Dot(normalOf[b], toward)) >= 0.7071f;
                    if (!parallel && !front) continue;
                    if (parallel && front) both++; else if (parallel) parOnly++; else frontOnly++;
                    apart[d < 0.015f ? 0 : d < 0.03f ? 1 : d < 0.05f ? 2 : 3]++;
                    float low = Mathf.Min(w0[a], w0[b]);
                    lower[low < 0.05f ? 0 : low < 0.15f ? 1 : low < 0.30f ? 2 : low < 0.50f ? 3 : 4]++;
                }
                TestContext.WriteLine(
                    $"field pairs {id}: {cards} hanging cards, {free.Count} free vertices; pairs of two cards within 0.10: {all.Count}; " +
                    $"wide and lying on each other {parOnly + frontOnly + both} ({parOnly} parallel only, {frontOnly} in front only, {both} both); " +
                    $"apart under 1.5 / 3 / 5 / 10 cm {apart[0]} / {apart[1]} / {apart[2]} / {apart[3]}; " +
                    $"the lower weight under 0.05 / 0.15 / 0.30 / 0.50 / more {lower[0]} / {lower[1]} / {lower[2]} / {lower[3]} / {lower[4]}");
                foreach (var rule in rules)
                {
                    PartyHairMeshPrep.FieldParallelReach = rule.parallel;
                    PartyHairMeshPrep.FieldAverageForced = rule.average;
                    PartyHairMeshPrep.FieldBandForced = rule.band;
                    PartyHairMeshPrep.FieldForced = rule.radius;
                    var mesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var mats, out var clothMask);
                    var prepared = PartyHairMeshPrep.Prepare(mesh, mats, clothMask, profile!, mutateInPlace: false, out _);
                    var w = Weights(prepared);
                    float sway = 0f, top = 0f;
                    int lowered = 0, raised = 0, lying = 0, wide0 = 0, wide = 0;
                    foreach (int v in free) { sway += w[v]; if (w[v] < w0[v] - 1e-4f) lowered++; if (w[v] > w0[v] + 1e-4f) raised++; top = Mathf.Max(top, w[v]); }
                    // B198's root band against the first band beyond it: what the field gives the hair nearest the scalp
                    int roots = 0, rootsMoved = 0, half = 0, halfAbove = 0, one = 0, oneAbove = 0;
                    float halfMax = 0f, halfMax0 = 0f, oneMax = 0f, oneMax0 = 0f, most = 1f;
                    foreach (var st in plainStrands)
                    {
                        if (st.IsUpright) continue;
                        foreach (int v in st.RootVertices) { roots++; if (w[v] > 1e-6f) rootsMoved++; }
                    }
                    for (int v = 0; v < w.Length; v++)
                    {
                        if (w0[v] <= 0f || cardOf[v] < 0 || geoOf[v] > bandOf[v]) continue;   // hanging cards only
                        if (geoOf[v] <= 0.5f * bandOf[v])
                        {
                            half++; halfMax = Mathf.Max(halfMax, w[v]); halfMax0 = Mathf.Max(halfMax0, w0[v]);
                            if (w[v] > w0[v] + 1e-4f) halfAbove++;
                        }
                        one++; oneMax = Mathf.Max(oneMax, w[v]); oneMax0 = Mathf.Max(oneMax0, w0[v]);
                        if (w[v] > w0[v] + 1e-4f) { oneAbove++; most = Mathf.Max(most, w[v] / w0[v]); }
                    }
                    foreach (var (a, b) in all)
                    {
                        if (!PartyHairMeshPrep.Overlaps(normalOf[a], normalOf[b], pts[b] - pts[a])) continue;
                        lying++;
                        if (Mathf.Abs(w0[a] - w0[b]) > 0.30f) wide0++;
                        if (Mathf.Abs(w[a] - w[b]) > 0.30f) wide++;
                    }
                    TestContext.WriteLine(
                        $"field rule {id} [{rule.name}]: lowered {lowered} of {free.Count}, raised {raised}; sway kept {100f * sway / Mathf.Max(1e-6f, sway0):F0} %; " +
                        $"greatest weight {top:F2}; lying pairs {lying}: {wide0} wide without the field, {wide} with");
                    TestContext.WriteLine(
                        $"field band {id} [{rule.name}]: B198's band {bandMin:0.000}-{bandMax:0.000} long; {roots} roots, {rootsMoved} with a weight; " +
                        $"within half a band of the roots {half} free vertices: greatest weight {halfMax:0.000} (B198 {halfMax0:0.000}), {halfAbove} raised; " +
                        $"within one band {one}: greatest {oneMax:0.000} (B198 {oneMax0:0.000}), {oneAbove} raised, most x{most:0.0}");
                    UnityEngine.Object.DestroyImmediate(prepared);
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(plainMesh);
            }
            PartyHairMeshPrep.FieldParallelReach = inf;
            PartyHairMeshPrep.FieldAverageForced = false;
            PartyHairMeshPrep.FieldBandForced = null;
            PartyHairMeshPrep.FieldForced = 0f;
        }
    }
}
