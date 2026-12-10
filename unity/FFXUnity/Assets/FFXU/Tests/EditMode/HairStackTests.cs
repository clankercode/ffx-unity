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

namespace FFXU.Tests.EditMode
{
    public class HairStackTests
    {
        private const float Drop = 0.35f;       // the cap's free end (-15.45) over the nape strand's rooted top (-15.10)

        private static Vector3 CapAt(int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, -15.90f + 0.15f * row, 0.45f + 0.10f * row);

        private static Vector3 LowerAt(float napeY, int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, napeY + 0.27f * row, 0.65f + 0.05f * row);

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
        private static StackMesh Build(bool withCap, float? napeY)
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
        public void TearDown() => PartyHairMeshPrep.StackRuleForced = null;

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
            Assert.That(FFXU.Runtime.ClassicLibrary.Asset.HairMaterialsOf(new[] { 0, 1 }, yuna), Is.EqualTo(new[] { 0 }));
            Assert.That(FFXU.Runtime.ClassicLibrary.Asset.HairMaterialsOf(new[] { 3, 5, 2 }, yuna), Is.EqualTo(new[] { 2, 4, 1 }));
            Assert.That(FFXU.Runtime.ClassicLibrary.Asset.HairMaterialsOf(new[] { 3, 7 }, yuna), Is.EqualTo(new[] { 2 }), "a submesh with no slot is skipped");
            Assert.That(FFXU.Runtime.ClassicLibrary.Asset.HairMaterialsOf(new[] { 2 }, new[] { -1, -1, -1 }), Is.Empty, "no material: none");
        }

    }
}
