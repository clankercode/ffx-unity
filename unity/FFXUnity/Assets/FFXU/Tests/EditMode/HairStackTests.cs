// FFXU (lane B227, hair-sway-seam): the field on synthetic cards and on the real party models, and hair cards
// that stop casting. The stack rule the file is named for is gone (the field replaced it); the class keeps
// its name so that test filters keep matching.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HairAsset = FFXU.Runtime.ClassicLibrary.Asset;

namespace FFXU.Tests.EditMode
{
    public class HairStackTests
    {
        private static Vector3 CapAt(int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, -15.90f + 0.15f * row, 0.45f + 0.10f * row);

        private static Vector3 LowerAt(float napeY, int row, int col) =>
            new Vector3(-0.2f + 0.2f * col, napeY + 0.27f * row, 0.65f + 0.05f * row);

        private static Vector3 FringeAt(int row, int col) =>
            new Vector3(-0.4f + 0.2f * col, -15.95f + 0.30f * row, -0.50f - 0.10f * row);

        /// <summary>A card standing on the crown and leaning back over the cap's top rows (lane B227 review: an upright card).</summary>
        private static Vector3 SpikeAt(int row, int col) =>
            new Vector3(-0.1f + 0.1f * col, -16.05f - 0.15f * row, 0.60f + 0.10f * row);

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

        /// <summary>Lane B246: a hair variant is prepared on a worker; this polls until what was asked for is applied.</summary>
        private static IEnumerator Until(Func<bool> ready)
        {
            for (int guard = 0; !ready(); guard++)
            {
                if (guard > 20000) Assert.Fail("hair never ready");
                yield return null;
            }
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
            public int[] Spike = Array.Empty<int>();
            public int[] CapLeft = Array.Empty<int>();
            public int[] CapRight = Array.Empty<int>();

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
        private static StackMesh Build(bool withCap, float? napeY, bool withSpike = false, bool splitCap = false)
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

            if (withCap && splitCap)
            {
                ScalpPatch(c => CapAt(0, c), 3);
                // the same cap cut down its middle column, as a UV seam or a card drawn from both sides splits a real
                // one: two mesh vertices at every place of that column
                sm.CapLeft = Card((r, c) => CapAt(r, c), 4, 2, out _);
                sm.CapRight = Card((r, c) => CapAt(r, c + 1), 4, 2, out _);
                sm.Cap = new int[sm.CapLeft.Length + sm.CapRight.Length];
                sm.CapLeft.CopyTo(sm.Cap, 0);
                sm.CapRight.CopyTo(sm.Cap, sm.CapLeft.Length);
                sm.CapRoots = new[] { sm.CapLeft[0], sm.CapLeft[1], sm.CapRight[0], sm.CapRight[1] };
            }
            else if (withCap)
            {
                ScalpPatch(c => CapAt(0, c), 3);
                sm.Cap = Card(CapAt, 4, 3, out sm.CapRoots);
            }
            if (withSpike)
            {
                // its top quarter is farther from the skull than its root row, so the analysis takes it for an upright
                // card (a spike, a fringe standing up from the crown)
                ScalpPatch(c => SpikeAt(0, c), 3);
                sm.Spike = Card(SpikeAt, 4, 3, out _);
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
                sm.Info.HairSubmeshes, profile!, out _, out _, out _);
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
            PartyHairMeshPrep.FieldForced = null;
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
        public void HairMaterialSharedWithAnotherRendererIsGuardedPerAsset()
        {
            // Lane B230 (b): a hair material also drawn by a non-hair submesh on another renderer of the same model
            // is not hair-only per asset. The hair renderer gets HairCopy (no cast), the other renderer keeps casting,
            // and future MaterialFor calls keep the base material casting.
            Assert.That(ShadowSettings.CastsCard(true, true), Is.False, "the test runs with hair not casting");
            Assert.That(HairAsset.HairOnlyMaterialsOf(new[]
            {
                (new[] { 0, 1 }, new[] { 3, 4 }),
                (Array.Empty<int>(), new[] { 3, 5 }),
            }), Is.EqualTo(new[] { 4 }), "material 3 is drawn by the other renderer's non-hair submesh; only 4 is hair-only");

            var a = Casting("A"); var b = Casting("B"); var c = Casting("C"); var copy = Casting("hair copy of A");
            try
            {
                var part0 = new UnityEngine.Material[] { a, b };
                var part1 = new UnityEngine.Material[] { a, c };
                var replacedParts = new bool[2];
                bool anyReplaced = HairAsset.StopHairCasting(
                    new[]
                    {
                        (part0, new[] { 0, 1 }, new[] { 3, 4 }),
                        (part1, Array.Empty<int>(), new[] { 3, 5 }),
                    },
                    index => { Assert.That(index, Is.EqualTo(3)); return copy; },
                    replacedParts,
                    out int casting);
                Assert.That(anyReplaced, Is.True);
                Assert.That(replacedParts, Is.EqualTo(new[] { true, false }));
                Assert.That(casting, Is.Zero);
                Assert.That(part0[0], Is.SameAs(copy), "hair slot sharing material with another renderer takes a copy");
                Assert.That(copy.GetShaderPassEnabled("ShadowCaster"), Is.False, "the hair copy stops casting");
                Assert.That(part0[1], Is.SameAs(b), "hair-only material stops casting without a copy");
                Assert.That(b.GetShaderPassEnabled("ShadowCaster"), Is.False);
                Assert.That(part1[0], Is.SameAs(a), "other renderer keeps the shared material");
                Assert.That(a.GetShaderPassEnabled("ShadowCaster"), Is.True, "other renderer's non-hair submesh keeps casting");
                Assert.That(c.GetShaderPassEnabled("ShadowCaster"), Is.True);
            }
            finally { Destroy(a, b, c, copy); }

            // End-to-end on ClassicLibrary.Asset with two renderers sharing glTF material 0 (and glTF material 1 hair-only).
            var extras = GltfExtras.Parse(
                "{\"materials\":[" +
                "{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\"," +
                "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":true,\"depth_write\":true,\"ps_reads\":[\"MaterialColour\"]}]}}," +
                "{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\"," +
                "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":true,\"depth_write\":true,\"ps_reads\":[\"MaterialColour\"]}]}}]}");
            var go0 = new GameObject("HairPart");
            var go1 = new GameObject("BodyPart");
            var mesh0 = new Mesh { name = "m0" };
            var mesh1 = new Mesh { name = "m1" };
            using var asset = new HairAsset(extras, "chr", "test_b230");
            try
            {
                var r0 = go0.AddComponent<MeshRenderer>();
                var r1 = go1.AddComponent<MeshRenderer>();
                var m0 = asset.MaterialFor(0, 0);
                var m1 = asset.MaterialFor(1, 0);
                r0.sharedMaterials = new[] { m0, m1 };
                r1.sharedMaterials = new[] { m0 };
                Assert.That(m0.GetShaderPassEnabled("ShadowCaster"), Is.True);
                Assert.That(m1.GetShaderPassEnabled("ShadowCaster"), Is.True);

                var parts = new List<ClassicLibrary.Part>
                {
                    new ClassicLibrary.Part(r0, mesh0, default, 0, 0, materialIndices: new[] { 0, 1 }),
                    new ClassicLibrary.Part(r1, mesh1, default, 0, 1, materialIndices: new[] { 0 }),
                };
                asset.ApplyHairCasting(parts, new int[]?[] { new[] { 0, 1 }, null });

                var copy0 = r0.sharedMaterials[0];
                Assert.That(copy0, Is.Not.SameAs(m0), "hair slot on renderer 0 took HairCopy");
                Assert.That(copy0.GetShaderPassEnabled("ShadowCaster"), Is.False, "HairCopy does not cast");
                Assert.That(r0.sharedMaterials[1], Is.SameAs(m1), "hair-only material 1 stayed in place");
                Assert.That(m1.GetShaderPassEnabled("ShadowCaster"), Is.False, "hair-only material 1 stopped casting");
                Assert.That(r1.sharedMaterials[0], Is.SameAs(m0), "renderer 1 kept the base material");
                Assert.That(m0.GetShaderPassEnabled("ShadowCaster"), Is.True, "shared material 0 still casts on renderer 1");
                Assert.That(asset.MaterialFor(0, 0).GetShaderPassEnabled("ShadowCaster"), Is.True, "MaterialFor(0) stays casting");

                // Re-applying (F7 / detail switch) is idempotent.
                asset.ApplyHairCasting(parts, new int[]?[] { new[] { 0, 1 }, null });
                Assert.That(r0.sharedMaterials[0], Is.SameAs(copy0), "re-apply keeps the same HairCopy");
                Assert.That(m0.GetShaderPassEnabled("ShadowCaster"), Is.True, "re-apply leaves shared material casting");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go0);
                UnityEngine.Object.DestroyImmediate(go1);
                UnityEngine.Object.DestroyImmediate(mesh0);
                UnityEngine.Object.DestroyImmediate(mesh1);
            }
        }

        [Test]
        public void DisplacedClothHairSharingMaterialIndexKeepsClothShaderAndStopsCasting()
        {
            // Review B230: ClothView.BindDisplacement creates a per-instance ClassicCloth clone for displaced hair.
            // If its glTF material index is also used by a non-hair submesh, StopHairCasting must turn off ShadowCaster
            // on the cloth clone in place rather than replacing it with a ClassicCharacter HairCopy.
            var clothShader = Resources.Load<Shader>("ClassicCloth");
            Assert.That(clothShader, Is.Not.Null, "ClassicCloth shader");
            var extras = GltfExtras.Parse(
                "{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\"," +
                "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":true,\"depth_write\":true,\"ps_reads\":[\"MaterialColour\"]}]}}]}");
            var go0 = new GameObject("HairClothPart");
            var go1 = new GameObject("BodyPart");
            var mesh0 = new Mesh { name = "m0" };
            var mesh1 = new Mesh { name = "m1" };
            using var asset = new HairAsset(extras, "chr", "test_b230_disp_shared");
            UnityEngine.Material? clothClone = null;
            try
            {
                var r0 = go0.AddComponent<MeshRenderer>();
                var r1 = go1.AddComponent<MeshRenderer>();
                var baseMat = asset.MaterialFor(0, 0);
                clothClone = new UnityEngine.Material(baseMat) { shader = clothShader };
                clothClone.SetFloat("_ClothUV", 2f);
                r0.sharedMaterials = new[] { clothClone };
                r1.sharedMaterials = new[] { baseMat };
                Assert.That(baseMat.GetShaderPassEnabled("ShadowCaster"), Is.True);
                Assert.That(clothClone.GetShaderPassEnabled("ShadowCaster"), Is.True);

                var parts = new List<ClassicLibrary.Part>
                {
                    new ClassicLibrary.Part(r0, mesh0, default, 0, 0, materialIndices: new[] { 0 }),
                    new ClassicLibrary.Part(r1, mesh1, default, 0, 1, materialIndices: new[] { 0 }),
                };
                asset.ApplyHairCasting(parts, new int[]?[] { new[] { 0 }, null });

                Assert.That(r0.sharedMaterials[0], Is.SameAs(clothClone), "displaced hair keeps its ClassicCloth clone");
                Assert.That(clothClone.shader, Is.SameAs(clothShader), "ClassicCloth shader is preserved");
                Assert.That(clothClone.GetFloat("_ClothUV"), Is.EqualTo(2f), "_ClothUV displacement channel is preserved");
                Assert.That(clothClone.GetShaderPassEnabled("ShadowCaster"), Is.False, "displaced hair clone stops casting");
                Assert.That(r1.sharedMaterials[0], Is.SameAs(baseMat), "other renderer keeps base material");
                Assert.That(baseMat.GetShaderPassEnabled("ShadowCaster"), Is.True, "shared base material still casts");
                Assert.That(asset.MaterialFor(0, 0).GetShaderPassEnabled("ShadowCaster"), Is.True, "future MaterialFor(0) still casts");
            }
            finally
            {
                if (clothClone != null) UnityEngine.Object.DestroyImmediate(clothClone);
                UnityEngine.Object.DestroyImmediate(go0);
                UnityEngine.Object.DestroyImmediate(go1);
                UnityEngine.Object.DestroyImmediate(mesh0);
                UnityEngine.Object.DestroyImmediate(mesh1);
            }
        }

        [Test]
        public void FindDisplacedHairSubmeshesMatchesHeadCardsAndSkipsOpaqueClothAndLowerBody()
        {
            // Review B230: pins all four gates of FindDisplacedHairSubmeshes:
            // 1) alpha-masked head-region displacement target -> matched,
            // 2) opaque displacement target (_AlphaThreshold == 0, e.g. Lulu c106 prim 2) -> skipped,
            // 3) native cloth submesh (clothSubmeshes[s] == true, e.g. capes/skirts/belts/sash/coat) -> skipped,
            // 4) lower-body alpha-masked displacement target on a split renderer (using modelMinY) -> skipped.
            var shader = Resources.Load<Shader>("ClassicCloth") ?? Shader.Find("Hidden/InternalErrorShader");
            var alphaMat = new UnityEngine.Material(shader) { name = "alpha" };
            alphaMat.SetFloat("_AlphaThreshold", 0.5f);
            var opaqueMat = new UnityEngine.Material(shader) { name = "opaque" };
            opaqueMat.SetFloat("_AlphaThreshold", 0f);

            static Mesh BuildGridSubmeshes(float[] yTops)
            {
                var verts = new List<Vector3>();
                var subTris = new List<int[]>();
                for (int s = 0; s < yTops.Length; s++)
                {
                    int b = verts.Count;
                    // 6x5 grid = 30 unique vertices spanning 1.0 in X and 1.2 in Y.
                    for (int r = 0; r < 5; r++)
                        for (int c = 0; c < 6; c++)
                            verts.Add(new Vector3(-0.5f + c * 0.2f, yTops[s] + r * 0.3f, 0.2f));
                    var tris = new List<int>();
                    for (int r = 0; r < 4; r++)
                        for (int c = 0; c < 5; c++)
                        {
                            int i0 = b + r * 6 + c;
                            tris.Add(i0); tris.Add(i0 + 6); tris.Add(i0 + 1);
                            tris.Add(i0 + 1); tris.Add(i0 + 6); tris.Add(i0 + 7);
                        }
                    subTris.Add(tris.ToArray());
                }
                var m = new Mesh { name = "disp_test", subMeshCount = yTops.Length };
                m.SetVertices(verts);
                for (int s = 0; s < yTops.Length; s++) m.SetTriangles(subTris[s], s);
                m.RecalculateBounds();
                return m;
            }

            var headMesh = BuildGridSubmeshes(new[] { -16.0f, -16.0f, -16.0f, -16.0f, -8.0f });
            var lowerMesh = BuildGridSubmeshes(new[] { -8.0f });
            try
            {
                var dummy = new ClothRetargetMap.DisplacementGroup(
                    0, 0,
                    Array.Empty<ClothRetargetMap.DisplacementSegment>(),
                    Array.Empty<ClothRetargetMap.DisplacementCluster>());
                var retarget = new ClothRetargetMap("c005", "c105");
                retarget.DisplacementTargets[(0, 10)] = dummy; // head alpha hair card
                retarget.DisplacementTargets[(0, 11)] = dummy; // head opaque bun (Lulu c106 prim 2)
                retarget.DisplacementTargets[(0, 12)] = dummy; // native cloth submesh
                // prim 13 not a displacement target
                retarget.DisplacementTargets[(0, 14)] = dummy; // waist-height displaced skirt/sash

                var mats = new[] { alphaMat, opaqueMat, alphaMat, alphaMat, alphaMat };
                var clothMask = new[] { false, false, true, false, false };
                var prims = new[] { 10, 11, 12, 13, 14 };

                var found = PartyHairMeshPrep.FindDisplacedHairSubmeshes(headMesh, mats, clothMask, 0, prims, retarget, modelMinY: -16.0f);
                Assert.That(found, Is.EqualTo(new[] { 0 }), "only the alpha-masked head displacement target stops casting");

                // Split renderer containing only a waist-height displaced cloth part: modelMinY prevents false match.
                var lowerFound = PartyHairMeshPrep.FindDisplacedHairSubmeshes(
                    lowerMesh, new[] { alphaMat }, new[] { false }, 0, new[] { 14 }, retarget, modelMinY: -16.0f);
                Assert.That(lowerFound, Is.Empty, "model-wide crown Y excludes a lower-body displaced part on a split renderer");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(headMesh);
                UnityEngine.Object.DestroyImmediate(lowerMesh);
                Destroy(alphaMat, opaqueMat);
            }
        }

        [Test]
        public void HairCopyIsReturnedByMaterialsOfAndDrivenByTextureAnimations()
        {
            // Lane B230 (c): Asset.MaterialsOf returns HairCopy alongside the base material so texture animations drive both.
            var extras = GltfExtras.Parse(
                "{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\"," +
                "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":true,\"depth_write\":true,\"ps_reads\":[\"MaterialColour\"]}]}}]}");
            var own = new Texture2D(2, 2) { name = "own" };
            var f0 = new Texture2D(2, 2) { name = "f0" };
            var f1 = new Texture2D(2, 2) { name = "f1" };
            int texId = Shader.PropertyToID("_Tex");
            using var asset = new HairAsset(extras, "chr", "test_texanim");
            try
            {
                var baseMat = asset.MaterialFor(0, 0);
                baseMat.SetTexture(texId, own);
                var hairCopy = asset.HairCopy(0);
                Assert.That(hairCopy, Is.Not.SameAs(baseMat));

                var made = new List<UnityEngine.Material>();
                asset.MaterialsOf(0, made);
                Assert.That(made, Has.Count.EqualTo(2));
                Assert.That(made, Does.Contain(baseMat));
                Assert.That(made, Does.Contain(hairCopy));

                var rows = TextureAnimations.Parse(
                    "{\"format\":1,\"animations\":[{\"name\":\"hair_anim\",\"frames\":[\"a/f0.dds\",\"a/f1.dds\"],\"materials\":[0]}]}");
                foreach (var m in made) rows[0].Materials.Add((m, m.GetTexture(texId)));
                using var anims = new TextureAnimations(rows, "/chr/test/");
                anims.Set(anims.Animations[0], 0, f0);
                anims.Set(anims.Animations[0], 1, f1);

                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
                {
                    w.Write(Encoding.ASCII.GetBytes("TXAN")); w.Write(10u); w.Write(1u);
                    w.Write(1u); w.Write(2u); w.Write((byte)0);
                    var nameBytes = Encoding.ASCII.GetBytes("hair_anim");
                    w.Write((byte)nameBytes.Length); w.Write(nameBytes);
                }
                var state = ms.ToArray();
                anims.Apply(state, state.Length);
                anims.Show();
                Assert.That(baseMat.GetTexture(texId), Is.SameAs(f1), "base material updated by texture animation");
                Assert.That(hairCopy.GetTexture(texId), Is.SameAs(f1), "HairCopy updated by texture animation");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(own);
                UnityEngine.Object.DestroyImmediate(f0);
                UnityEngine.Object.DestroyImmediate(f1);
            }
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
            foreach (int root in ComponentOf(fieldNear.Strands, fieldNear.Lower).RootVertices)
            {
                Assert.That(plainNear.W[root], Is.EqualTo(0f), "the pinned card's roots are 0 without the field");
                Assert.That(fieldNear.W[root], Is.EqualTo(0f), "and stay 0 with it");
            }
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
        public void AnUprightCardNeitherHoldsNorIsHeld()
        {
            // Lane B227 review: upright cards (a fringe standing up from the crown, a spike) are not in the field. With a
            // hanging card within reach they neither come down nor hold it. The radius is 0.30 (reach 0.75) so the spike's
            // root row lies within reach of the cap's; the fringe is too far from both to count.
            PartyHairMeshPrep.FieldForced = 0f;
            using var plain = Build(withCap: true, napeY: null, withSpike: true);
            PartyHairMeshPrep.FieldForced = 0.30f;
            using var field = Build(withCap: true, napeY: null, withSpike: true);
            PartyHairMeshPrep.FieldForced = 0f;
            Assert.That(ComponentOf(field.Strands, field.Spike).IsUpright, Is.True, "the spike is an upright card");
            Assert.That(ComponentOf(field.Strands, field.Cap).IsUpright, Is.False, "the cap hangs");
            float apart = Vector3.Distance(plain.Prepared.vertices[plain.Spike[0]], plain.Prepared.vertices[plain.Cap[0]]);
            Assert.That(apart, Is.LessThan(2.5f * 0.30f), "the two cards are within reach of each other");
            TestContext.WriteLine($"upright card beside a hanging one: {apart:F2} apart (reach 0.75); spike tip {Max(field.W, field.Spike):F3}, cap free end {Max(field.W, field.Cap):F3}");
            Assert.That(ComponentOf(field.Strands, field.Spike).FieldVertices, Is.Zero, "the upright card is not in the field");
            Assert.That(ComponentOf(field.Strands, field.Cap).FieldVertices, Is.Zero, "nothing holds the cap: the card within reach is upright");
            Assert.That(field.W.Length, Is.EqualTo(plain.W.Length));
            for (int v = 0; v < field.W.Length; v++)
                Assert.That(field.W[v], Is.EqualTo(plain.W[v]).Within(1e-6f), $"vertex {v}: an upright card beside a hanging one changes nothing");
        }

        [Test]
        public void ASplitVertexSCopiesGetOneWeight()
        {
            // Lane B227 review: a real hair card is split in its mesh (UV seams, a card drawn from both sides), so one
            // place on it has several mesh vertices. The analysis welds them and the field is computed and written per
            // welded vertex (ApplyField ends with w2v[...]): the copies get one weight, or a seam would open where the
            // cards sway. The cap is cut down its middle column and lies over the nape strand.
            PartyHairMeshPrep.FieldForced = PartyHairMeshPrep.FieldDefaultRadius;
            using var whole = Build(withCap: true, napeY: -15.40f);
            using var split = Build(withCap: true, napeY: -15.40f, splitCap: true);
            PartyHairMeshPrep.FieldForced = 0f;
            Assert.That(split.Strands.Count, Is.EqualTo(whole.Strands.Count), "the two halves weld into one card: none is added");
            Assert.That(ComponentOf(split.Strands, split.Cap).FieldVertices, Is.GreaterThan(0), "the field acts on the split cap");
            for (int r = 0; r < 4; r++)
            {
                int left = split.CapLeft[r * 2 + 1], right = split.CapRight[r * 2];
                Assert.That(split.Prepared.vertices[left], Is.EqualTo(split.Prepared.vertices[right]), $"row {r}: two mesh vertices at one place");
                Assert.That(split.W[left], Is.EqualTo(split.W[right]).Within(1e-6f), $"row {r}: the copies of a split vertex get one weight");
                Assert.That(split.W[left], Is.EqualTo(whole.W[whole.Cap[r * 3 + 1]]).Within(1e-6f), $"row {r}: the split cap swings like the whole one");
            }
            Assert.That(Max(split.W, split.Cap), Is.EqualTo(Max(whole.W, whole.Cap)).Within(1e-6f), "the same free end");
            TestContext.WriteLine($"split cap over the nape strand: seam weights {split.W[split.CapLeft[3]]:F3}, {split.W[split.CapLeft[5]]:F3}, " +
                $"{split.W[split.CapLeft[7]]:F3} on both sides of the cut; free end {Max(split.W, split.Cap):F3}");
        }

        [Test]
        public void AnalyzeStrandsOnlyBuildsVerticesAndNormalsWhenAsked()
        {
            // Lane B230 (d): Prepare and default AnalyzeStrands skip Vertices/Normals (only tests/self-tests ask for them).
            PartyHairMeshPrep.FieldForced = PartyHairMeshPrep.FieldDefaultRadius;
            using var sm = Build(withCap: true, napeY: -15.40f);
            PartyHairMeshPrep.FieldForced = 0f;

            Assert.That(sm.Strands, Is.Not.Empty);
            foreach (var st in sm.Strands)
            {
                Assert.That(st.Vertices, Is.Empty, "default AnalyzeStrands skips Vertices");
                Assert.That(st.Normals, Is.Empty, "default AnalyzeStrands skips Normals");
                Assert.That(st.RootVertices, Is.Not.Empty, "roots still built");
                Assert.That(st.TipVertices, Is.Not.Empty, "tips still built");
            }

            Matrix4x4 inv = sm.Prepared.bindposes[sm.Info!.HeadUnityBone].inverse;
            var head = new Vector3(inv.m03, inv.m13, inv.m23);
            var profile = PartyHairProfile.ForModel("c102")!;
            PartyHairMeshPrep.FieldForced = PartyHairMeshPrep.FieldDefaultRadius;
            var withGeo = PartyHairMeshPrep.AnalyzeStrands(
                sm.Prepared, sm.Mats, null, sm.Info.HeadUnityBone, head, sm.Info.HairSubmeshes, profile,
                out var cantWithGeo, out _, out _, includeGeometry: true);
            var withoutGeo = PartyHairMeshPrep.AnalyzeStrands(
                sm.Prepared, sm.Mats, null, sm.Info.HeadUnityBone, head, sm.Info.HairSubmeshes, profile,
                out var cantWithoutGeo, out _, out _, includeGeometry: false);
            PartyHairMeshPrep.FieldForced = 0f;

            Assert.That(withGeo.Count, Is.EqualTo(withoutGeo.Count));
            Assert.That(cantWithoutGeo, Is.EqualTo(cantWithGeo), "weights are identical without geometry");
            foreach (var st in withGeo)
            {
                Assert.That(st.Vertices, Is.Not.Empty, "includeGeometry populates Vertices");
                Assert.That(st.Normals.Length, Is.EqualTo(st.Vertices.Length), "Normals match Vertices");
                foreach (var n in st.Normals)
                    Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f), "bind-pose normal is unit length");
            }
        }

        /// <summary>
        /// Lane B227: whether hair at <paramref name="offset"/> from a vertex of one card lies on that card; the census
        /// tells lying pairs from crossing ones by it (parallel within 45 degrees, or in front of or behind it along a
        /// normal). The field itself counts every card within reach: at the default radius the two differed by one point
        /// of sway kept.
        /// </summary>
        private static bool LyingOn(Vector3 a, Vector3 b, Vector3 offset)
        {
            float distance = offset.magnitude;
            if (Mathf.Abs(Vector3.Dot(a, b)) >= 0.7071f) return true;
            if (distance < 1e-5f) return true;
            Vector3 dir = offset / distance;
            return Mathf.Abs(Vector3.Dot(a, dir)) >= 0.7071f || Mathf.Abs(Vector3.Dot(b, dir)) >= 0.7071f;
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
            float[] radii = { 0.07f, 0.10f, 0.12f, 0.15f, 0.20f };   // 0.10 is the default; the others show the trade
            float use = PartyHairMeshPrep.FieldDefaultRadius;
            var problems = new List<string>();
            var sharedHairMaterials = new Dictionary<string, string>
            {
                ["c001"] = "material 0 on submeshes 4",      // standard Tidus: submesh 4 draws with the material of his hair submesh 0
                ["c003"] = "material 1 on submeshes 1,16",   // standard Auron
                ["c006"] = "material 1 on submeshes 1",      // standard Lulu
            };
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
                    plain, plainMats, plainCloth, plainInfo.HeadUnityBone, head, plainInfo.HairSubmeshes, profile!,
                    out _, out _, out _, includeGeometry: true);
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
                    if (LyingOn(normalOf[a], normalOf[b], pts[b] - pts[a])) { overlapping[k] = true; overlaps++; }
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
                        prepared, mats, clothMask, info.HeadUnityBone, head2, info.HairSubmeshes, profile!, out _, out _, out _);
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
                        int rose = 0;
                        for (int v = 0; v < w.Length; v++) if (w[v] > w0[v] + 1e-5f) rose++;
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
                        Assert.That(materialIndices.Length, Is.EqualTo(plain.subMeshCount), $"{id}: every primitive's material was read");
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
                        // the standard models whose hair shares a material with a submesh that is not hair: the fact that
                        // made the lane's first form (by material index) wrong. HairOnlyMaterialsOf leaves those materials
                        // alone, and the hair slots take a copy without the caster (ClassicLibrary.StopHairCasting).
                        if (radius == use && sharedHairMaterials.TryGetValue(id, out string? known)
                            && string.Join("; ", sharedMaterials) != known)
                            problems.Add($"{id}: the hair materials shared with other submeshes are [{string.Join("; ", sharedMaterials)}], expected [{known}]");
                        TestContext.WriteLine(
                            $"field census {id} radius {radius:F2}: hanging cards {cards}, {taking} take the field; free vertices lowered " +
                            $"{lowered} of {free.Count}; sway kept {100f * sway / Mathf.Max(1e-6f, sway0):F0} %; close pairs {pairs.Count}: " +
                            $"{overlaps} on two cards lying on each other, {crossings} crossing; the lying pairs more than 0.30 apart " +
                            $"{wideOver0} without the field, {wideOver} with ({notHeld} with the freer vertex not held down); crossing pairs " +
                            $"{wideCross0} without, {wideCross} with; on one card {wideSame} with; greatest weight gap {gap0:F3} without the field, " +
                            $"{gap:F3} with; vertices above their weight without the field {rose}; " +
                            $"maxRootW={maxRootW:F4} maxTipW={maxTipW:F3} frontTipW={frontTipW:F3} maxW={maxW:F3}; " +
                            $"prepare {plainClock.Elapsed.TotalMilliseconds:F0} ms without the field, {clock.Elapsed.TotalMilliseconds:F0} ms with" +
                            (radius == use
                                ? $"; hair submeshes [{string.Join(",", info.HairSubmeshes)}] on materials [{string.Join(",", hairMaterials)}]; " +
                                  (sharedMaterials.Count == 0
                                      ? "no other submesh draws with them"
                                      : "other submeshes draw with them too: " + string.Join("; ", sharedMaterials)) +
                                  "; this is the default radius"
                                : ""));
                        foreach (string e in examples) TestContext.WriteLine("   lying on each other: " + e);
                        if (rose > 0) problems.Add($"{id} radius {radius:F2}: {rose} vertices swing more than without the field");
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

        [UnityTest]
        public IEnumerator PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips()
        {
            // Lane B230 (a): loads every party model (c001..c007, c101..c107) through the player's own glTFast
            // Asset + Instantiate path (two renderers, ClassicMaterials.Apply pass states, ShadowSettings, ClothView.Bind,
            // ApplyInstanceMeshes, MarkHairMaterials, StopHairCasting) and compares it against the single-mesh GLB census.
            // Also checks swapped high-detail field models (c005->c105, c006->c106, c007->c107) with HighDetailClothRetarget.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");

            string[] models =
            {
                "c001", "c002", "c003", "c004", "c005", "c006", "c007",
                "c101", "c102", "c103", "c104", "c105", "c106", "c107",
            };
            var root = new GameObject("PlayerLayoutCensus");
            var problems = new List<string>();
            var expectedHairPrimsByModel = new Dictionary<string, string>();
            PartyHairMeshPrep.FieldForced = PartyHairMeshPrep.FieldDefaultRadius;
            try
            {
                foreach (string id in models)
                {
                    string path = Path.Combine(dir!, id + ".glb");
                    Assert.IsTrue(File.Exists(path), $"missing {path}");
                    var profile = PartyHairProfile.ForModel(id);
                    Assert.IsNotNull(profile, $"profile for {id}");

                    // 1. Single-mesh census layout
                    var singleMesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var singleMats, out var singleCloth);
                    int[] singleHairSubs;
                    int singleWeighted;
                    try
                    {
                        var singlePrep = PartyHairMeshPrep.Prepare(singleMesh, singleMats, singleCloth, profile!, mutateInPlace: false, out var singleInfo);
                        try
                        {
                            Assert.IsNotNull(singleInfo, $"{id}: single-mesh PartyHairMeshInfo");
                            singleHairSubs = singleInfo!.HairSubmeshes;
                            singleWeighted = singleInfo.WeightedVertices;
                        }
                        finally
                        {
                            if (!ReferenceEquals(singlePrep, singleMesh)) UnityEngine.Object.DestroyImmediate(singlePrep);
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(singleMesh);
                        for (int i = 0; i < singleMats.Length; i++) if (singleMats[i] != null) UnityEngine.Object.DestroyImmediate(singleMats[i]);
                    }

                    // 2. Player layout (ClassicLibrary.Asset + glTFast split + ClassicMaterials.Apply + ClothView.Bind)
                    var loadTask = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
                    while (!loadTask.IsCompleted) yield return null;
                    Assert.IsNull(loadTask.Exception, $"{id}: load failed: {loadTask.Exception}");
                    using var asset = loadTask.Result;
                    Assert.IsNotNull(asset, $"{id}: loaded ClassicLibrary.Asset");

                    var instTask = asset!.Instantiate(root.transform, CancellationToken.None);
                    while (!instTask.IsCompleted) yield return null;
                    Assert.IsNull(instTask.Exception, $"{id}: instantiate failed: {instTask.Exception}");
                    var inst = instTask.Result;
                    Assert.IsNotNull(inst, $"{id}: instantiated ClassicLibrary.Instance");
                    try
                    {
                        Assert.IsNotNull(inst!.HairInfo, $"{id}: player layout PartyHairMeshInfo");
                        Assert.IsNotNull(inst.HairRenderer, $"{id}: player layout HairRenderer");
                        var hairInfo = inst.HairInfo!;
                        var playerHairPrims = new List<int>();
                        var playerHairMats = new List<int>();
                        int hairStillCasting = 0;
                        int nonHairSharedStopped = 0;
                        var nonHairSharedList = new List<string>();

                        for (int pi = 0; pi < inst.Parts.Count; pi++)
                        {
                            var part = inst.Parts[pi];
                            bool isHairPart = ReferenceEquals(part.Renderer, inst.HairRenderer);
                            var mats = part.Renderer.sharedMaterials;
                            bool rendererCasts = part.Renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On;
                            for (int s = 0; s < mats.Length; s++)
                            {
                                bool isHairSub = isHairPart && Array.IndexOf(hairInfo.HairSubmeshes, s) >= 0;
                                bool casts = rendererCasts && mats[s] != null && mats[s].GetShaderPassEnabled("ShadowCaster");
                                int mi = (uint)s < (uint)part.MaterialIndices.Length ? part.MaterialIndices[s] : -1;
                                int prim = part.PrimitiveIndices != null && (uint)s < (uint)part.PrimitiveIndices.Length ? part.PrimitiveIndices[s] : s;
                                if (isHairSub)
                                {
                                    playerHairPrims.Add(prim);
                                    playerHairMats.Add(mi);
                                    if (casts) hairStillCasting++;
                                }
                            }
                        }
                        for (int pi = 0; pi < inst.Parts.Count; pi++)
                        {
                            var part = inst.Parts[pi];
                            bool isHairPart = ReferenceEquals(part.Renderer, inst.HairRenderer);
                            var mats = part.Renderer.sharedMaterials;
                            for (int s = 0; s < mats.Length; s++)
                            {
                                bool isHairSub = isHairPart && Array.IndexOf(hairInfo.HairSubmeshes, s) >= 0;
                                if (isHairSub) continue;
                                int mi = (uint)s < (uint)part.MaterialIndices.Length ? part.MaterialIndices[s] : -1;
                                if (mi < 0 || !playerHairMats.Contains(mi)) continue;
                                int prim = part.PrimitiveIndices != null && (uint)s < (uint)part.PrimitiveIndices.Length ? part.PrimitiveIndices[s] : s;
                                bool casts = mats[s] != null && mats[s].GetShaderPassEnabled("ShadowCaster");
                                nonHairSharedList.Add($"part{pi}.sub{s}(prim{prim},mat{mi},casts={casts})");
                                if (!casts) nonHairSharedStopped++;
                            }
                        }

                        playerHairPrims.Sort();
                        var singleSorted = new List<int>(singleHairSubs);
                        singleSorted.Sort();
                        string primDiff = string.Join(",", singleSorted) == string.Join(",", playerHairPrims) ? "MATCH" : "DIFF";

                        TestContext.WriteLine(
                            $"player census {id}: renderers={inst.Parts.Count}; " +
                            $"single hair prims=[{string.Join(",", singleSorted)}] (count={singleSorted.Count}, wVerts={singleWeighted}); " +
                            $"player hair subs=[{string.Join(",", hairInfo.HairSubmeshes)}] prims=[{string.Join(",", playerHairPrims)}] " +
                            $"(count={hairInfo.HairSubmeshes.Length}, mats=[{string.Join(",", playerHairMats)}], wVerts={hairInfo.WeightedVertices}); " +
                            $"primMatch={primDiff}; hairStillCasting={hairStillCasting}; sharedNonHair=[{string.Join("; ", nonHairSharedList)}]");

                        if (hairStillCasting > 0) problems.Add($"{id}: {hairStillCasting} hair submesh(es) still cast shadows");
                        if (nonHairSharedStopped > 0) problems.Add($"{id}: {nonHairSharedStopped} non-hair submesh(es) sharing a hair material stopped casting");
                        if (primDiff != "MATCH")
                            problems.Add($"{id}: hair primitives differ: single=[{string.Join(",", singleSorted)}] vs player=[{string.Join(",", playerHairPrims)}]");
                        if (hairInfo.WeightedVertices != singleWeighted)
                            problems.Add($"{id}: weighted vertex count differs: single={singleWeighted} vs player={hairInfo.WeightedVertices}");
                        expectedHairPrimsByModel[id] = string.Join(",", playerHairPrims);

                        // Verify B198 root pin & tip sway invariants and B230 (d) lazy-geometry weight identity on the
                        // player's actual prepared mesh.
                        var preparedMesh = inst.HairRenderer!.sharedMesh;
                        var w = Weights(preparedMesh);
                        Matrix4x4 inv = preparedMesh.bindposes[hairInfo.HeadUnityBone].inverse;
                        var headPos = new Vector3(inv.m03, inv.m13, inv.m23);
                        var hairPart = inst.Parts.Find(p => ReferenceEquals(p.Renderer, inst.HairRenderer));
                        var strands = PartyHairMeshPrep.AnalyzeStrands(
                            preparedMesh, inst.HairRenderer.sharedMaterials, hairPart.ClothSubmeshes,
                            hairInfo.HeadUnityBone, headPos, hairInfo.HairSubmeshes, profile!, out var cantLazy, out _, out _, includeGeometry: false);
                        PartyHairMeshPrep.AnalyzeStrands(
                            preparedMesh, inst.HairRenderer.sharedMaterials, hairPart.ClothSubmeshes,
                            hairInfo.HeadUnityBone, headPos, hairInfo.HairSubmeshes, profile!, out var cantGeo, out _, out _, includeGeometry: true);
                        int lazyDiffs = 0;
                        if (cantLazy.Length != cantGeo.Length) lazyDiffs = Math.Max(cantLazy.Length, cantGeo.Length);
                        else
                            for (int vi = 0; vi < cantLazy.Length; vi++)
                                if (cantLazy[vi] != cantGeo[vi]) lazyDiffs++;
                        if (lazyDiffs > 0) problems.Add($"{id} (player): lazy geometry changed {lazyDiffs} cantilever weight(s)");
                        float maxRootW = 0f, maxTipW = 0f;
                        foreach (var st in strands)
                        {
                            foreach (int rv in st.RootVertices) maxRootW = Mathf.Max(maxRootW, w[rv]);
                            maxTipW = Mathf.Max(maxTipW, Max(w, st.TipVertices));
                        }
                        if (maxRootW > 1e-5f) problems.Add($"{id} (player): roots pinned failed ({maxRootW:F4})");
                        if (maxTipW < 0.45f) problems.Add($"{id} (player): tips sway failed ({maxTipW:F3})");

                        bool rebuilt = id[3] is '2' or '4' or '7';
                        Assert.AreEqual(rebuilt, inst.HairDraws != null, $"{id} surface selection");
                        if (!rebuilt) continue;
                        int acquired = 0, hung = 0;
                        foreach (var binding in inst.Cloth)
                        {
                            if (!binding.HairSurface) continue;
                            acquired++;
                            Assert.IsTrue(Array.Exists(inst.HairDraws!, draw => draw.Skin == binding.Renderer &&
                                Array.IndexOf(draw.Slots, binding.Submesh) >= 0), $"{id} missing draw");
                            var sheet = ((SkinnedMeshRenderer)binding.Renderer).sharedMesh;
                            var weights = Weights(sheet);
                            var colors = sheet.colors32;
                            int pins = 0;
                            foreach (int vertex in sheet.GetTriangles(binding.Submesh))
                                if (colors[vertex].r <= 76)
                                {
                                    Assert.AreEqual(0f, weights[vertex], $"{id} unpinned sheet {binding.Submesh}");
                                    pins++;
                                }
                            // A card without its own fixed row is only taken as hung from a taken sheet (B251).
                            if (pins == 0) hung++;
                        }
                        Assert.Greater(acquired, 0, $"{id} no native sheets");
                        if (id == "c007") Assert.AreEqual(6, acquired, "include the forward fringe");
                        TestContext.WriteLine($"hair surface census {id}: acquired={acquired} hung={hung}");
                        // c107's four braid feathers hang pin-free from the braid tips; nothing else is pin-free.
                        Assert.AreEqual(id == "c107" ? 4 : 0, hung, $"{id} hung cards");
                        bool smooth = inst.AppliedSmooth;
                        try
                        {
                            // Lane B246: a variant is prepared on a worker. Until it is ready the actor keeps what it draws.
                            PartyHairSettings.SetTestOverride(false);
                            Assert.IsFalse(inst.SyncDetailMeshes(smooth), $"{id}: sheets off is not ready at once");
                            Assert.AreSame(preparedMesh, inst.HairRenderer!.sharedMesh, $"{id} keeps its hair until the new variant is ready");
                            yield return Until(() => inst.SyncDetailMeshes(smooth));
                            var original = inst.HairRenderer!.sharedMesh;
                            Assert.AreNotSame(preparedMesh, original);
                            LiveLook.Set(true, "test");
                            PartyHairSettings.SetTestOverride(true);
                            Assert.AreSame(original, inst.HairRenderer!.sharedMesh, $"{id} keeps its meshes in Classic until ready");
                            yield return Until(() => inst.SyncDetailMeshes(smooth));
                            var classic = inst.HairRenderer!.sharedMesh;
                            Assert.AreNotSame(preparedMesh, classic, $"{id} Classic mesh");
                            Assert.AreEqual(original.name, classic.name, $"{id} Classic mesh");
                            Assert.AreEqual(original.vertexCount, classic.vertexCount, $"{id} Classic mesh");
                            Assert.IsNull(inst.HairDraws);
                            foreach (var binding in inst.Cloth) Assert.IsFalse(binding.HairSurface);
                            LiveLook.Set(false, "test");
                            yield return Until(() => StateView3D.SyncReattachedDetailMesh(inst, smooth));
                            Assert.AreSame(preparedMesh, inst.HairRenderer!.sharedMesh, $"{id} reattached in Remastered");
                            LiveLook.Set(true, "test");
                            yield return Until(() => StateView3D.SyncReattachedDetailMesh(inst, smooth));
                            Assert.AreSame(classic, inst.HairRenderer!.sharedMesh, $"{id} reattached in Classic");
                            Assert.IsNull(inst.HairDraws);
                        }
                        finally { LiveLook.Set(false, "test"); PartyHairSettings.ResetForTest(); }
                    }
                    finally
                    {
                        inst!.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }

                // 3. Swapped high-detail field models (c001->c101 .. c007->c107) with HighDetailClothRetarget.
                foreach (var pair in new[] { ("c001", "c101"), ("c002", "c102"), ("c003", "c103"), ("c004", "c104"), ("c005", "c105"), ("c006", "c106"), ("c007", "c107") })
                {
                    string lowPath = Path.Combine(dir!, pair.Item1 + ".glb");
                    string highPath = Path.Combine(dir!, pair.Item2 + ".glb");
                    var skel = ModelRetarget.Build(pair.Item1, lowPath, pair.Item2, highPath, true, true);
                    var clothRetarget = HighDetailClothRetarget.GetOrBuild(pair.Item1, lowPath, pair.Item2, highPath, skel);
                    var loadTask = ClassicLibrary.LoadForTestAsync(highPath, "chr", pair.Item2, CancellationToken.None);
                    while (!loadTask.IsCompleted) yield return null;
                    using var asset = loadTask.Result;
                    Assert.IsNotNull(asset);
                    var instTask = asset!.Instantiate(root.transform, CancellationToken.None, drapeCloth: true, clothRetarget: clothRetarget);
                    while (!instTask.IsCompleted) yield return null;
                    var inst = instTask.Result!;
                    try
                    {
                        var hairSubs = inst.HairInfo != null ? inst.HairInfo.HairSubmeshes : Array.Empty<int>();
                        int dispCount = 0;
                        int dispHairCards = 0;
                        int dispHairCasting = 0;
                        int dispOpaqueCasting = 0;
                        int dispOpaqueStopped = 0;
                        int nativeClothTotal = 0;
                        int nativeClothStopped = 0;
                        var dispPrims = new List<int>();
                        var allNonCastHairPrims = new List<int>();
                        for (int pi = 0; pi < inst.Parts.Count; pi++)
                        {
                            var part = inst.Parts[pi];
                            var mats = part.Renderer.sharedMaterials;
                            int[]? partNonCastHair = null;
                            inst.HairSubmeshesByRenderer?.TryGetValue(part.Renderer, out partNonCastHair);
                            for (int s = 0; s < mats.Length; s++)
                            {
                                int prim = part.PrimitiveIndices != null && (uint)s < (uint)part.PrimitiveIndices.Length ? part.PrimitiveIndices[s] : s;
                                bool casts = mats[s] != null && mats[s].GetShaderPassEnabled("ShadowCaster");
                                bool isNonCastHair = partNonCastHair != null && Array.IndexOf(partNonCastHair, s) >= 0;
                                bool isNativeCloth = part.ClothSubmeshes != null && s < part.ClothSubmeshes.Length && part.ClothSubmeshes[s];
                                if (isNonCastHair)
                                {
                                    allNonCastHairPrims.Add(prim);
                                    if (casts) problems.Add($"{pair.Item1}->{pair.Item2}: hair submesh {s} (prim {prim}) still casts");
                                }
                                if (isNativeCloth)
                                {
                                    nativeClothTotal++;
                                    if (isNonCastHair) problems.Add($"{pair.Item1}->{pair.Item2}: native cloth submesh {s} (prim {prim}) classified as hair");
                                    if (!casts) nativeClothStopped++;
                                }
                                if (clothRetarget != null && clothRetarget.TryGetDisplacementTarget(part.MeshIndex, prim, out _))
                                {
                                    dispCount++;
                                    dispPrims.Add(prim);
                                    bool alphaMasked = mats[s] != null && mats[s].HasProperty("_AlphaThreshold") && mats[s].GetFloat("_AlphaThreshold") > 0.05f;
                                    if (alphaMasked)
                                    {
                                        dispHairCards++;
                                        if (casts) dispHairCasting++;
                                    }
                                    else if (casts)
                                    {
                                        dispOpaqueCasting++;
                                    }
                                    else
                                    {
                                        dispOpaqueStopped++;
                                    }
                                }
                            }
                        }
                        foreach (var binding in inst.Cloth)
                        {
                            if (!binding.HairSurface || binding.DisplacementGroup == null) continue;
                            var sheet = ((SkinnedMeshRenderer)binding.Renderer).sharedMesh;
                            var weights = Weights(sheet);
                            var mask = sheet.uv3;
                            int originalCount = inst.Parts.Find(p => p.Renderer == binding.Renderer).Mesh.vertexCount;
                            int looseSource = 0, looseMid = 0;
                            foreach (int vertex in new HashSet<int>(sheet.GetTriangles(binding.Submesh)))
                                if (mask[vertex].y <= .001f && weights[vertex] > 1e-5f)
                                {
                                    if (vertex < originalCount) looseSource++;
                                    else looseMid++;
                                }
                            Assert.AreEqual(0, looseSource + looseMid,
                                $"{pair.Item2} transfer pins: {looseSource} loose original, {looseMid} loose refined");
                        }
                        allNonCastHairPrims.Sort();
                        string actualHairPrims = string.Join(",", allNonCastHairPrims);
                        if (expectedHairPrimsByModel.TryGetValue(pair.Item2, out string? expectedHairPrims) && actualHairPrims != expectedHairPrims)
                            problems.Add($"{pair.Item1}->{pair.Item2}: swapped non-cast hair prims [{actualHairPrims}] differ from unswapped [{expectedHairPrims}]");
                        if (dispHairCasting > 0)
                            problems.Add($"{pair.Item1}->{pair.Item2}: {dispHairCasting} displaced hair card(s) still cast shadows");
                        if (dispOpaqueStopped > 0)
                            problems.Add($"{pair.Item1}->{pair.Item2}: {dispOpaqueStopped} opaque displaced part(s) stopped casting shadows");
                        if (nativeClothStopped > 0)
                            problems.Add($"{pair.Item1}->{pair.Item2}: {nativeClothStopped} native cloth part(s) stopped casting shadows");
                        TestContext.WriteLine(
                            $"player swapped {pair.Item1}->{pair.Item2}: swaySubs=[{string.Join(",", hairSubs)}] wVerts={inst.HairInfo?.WeightedVertices ?? 0}; " +
                            $"nonCastHairPrims=[{actualHairPrims}]; nativeCloth={nativeClothTotal} (stopped={nativeClothStopped}); " +
                            $"dispTargets={dispCount} prims=[{string.Join(",", dispPrims)}] dispHairCards={dispHairCards} dispHairCasting={dispHairCasting} dispOpaqueCasting={dispOpaqueCasting} dispOpaqueStopped={dispOpaqueStopped}");
                    }
                    finally
                    {
                        inst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }

                // 4. Warmed-up c101 Prepare benchmark (for B230 item d before/after measurement).
                string c101Path = Path.Combine(dir!, "c101.glb");
                var c101Profile = PartyHairProfile.ForModel("c101")!;
                var c101Mesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(c101Path, out var c101Mats, out var c101Cloth);
                try
                {
                    foreach (float r in new[] { 0f, PartyHairMeshPrep.FieldDefaultRadius })
                    {
                        PartyHairMeshPrep.FieldForced = r;
                        // Warmup
                        var warm = PartyHairMeshPrep.Prepare(c101Mesh, c101Mats, c101Cloth, c101Profile, mutateInPlace: false, out _);
                        if (!ReferenceEquals(warm, c101Mesh)) UnityEngine.Object.DestroyImmediate(warm);
                        var samples = new List<double>();
                        for (int k = 0; k < 5; k++)
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var p = PartyHairMeshPrep.Prepare(c101Mesh, c101Mats, c101Cloth, c101Profile, mutateInPlace: false, out _);
                            sw.Stop();
                            samples.Add(sw.Elapsed.TotalMilliseconds);
                            if (!ReferenceEquals(p, c101Mesh)) UnityEngine.Object.DestroyImmediate(p);
                        }
                        samples.Sort();
                        double mean = 0;
                        foreach (double s in samples) mean += s;
                        mean /= samples.Count;
                        TestContext.WriteLine(
                            $"c101 prepare bench radius={r:F2}: median={samples[samples.Count / 2]:F2} ms, mean={mean:F2} ms, samples=[{string.Join(", ", samples.ConvertAll(x => x.ToString("F2")))}]");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(c101Mesh);
                    for (int i = 0; i < c101Mats.Length; i++) if (c101Mats[i] != null) UnityEngine.Object.DestroyImmediate(c101Mats[i]);
                }
            }
            finally
            {
                PartyHairMeshPrep.FieldForced = null;
                UnityEngine.Object.DestroyImmediate(root);
            }
            Assert.That(problems, Is.Empty, "player-layout census on the real party models");
        }

        /// <summary>
        /// The glTF material index of each primitive of a model's first mesh (submesh i is primitive i), -1 when a
        /// primitive has none. The test assembly has no JSON library, so the GLB's JSON chunk is walked by hand, outside
        /// strings and with every bracket of a nested value counted. (The lane's first walker stopped at the first
        /// bracket inside a primitive's extras, so 12 of the 14 models read as having no material on their hair, and the
        /// census's rule about hair materials shared with other submeshes held on nothing.)
        /// </summary>
        private static int[] MaterialIndicesOf(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            int jsonLen = BitConverter.ToInt32(data, 12);
            var json = System.Text.Encoding.UTF8.GetString(data, 20, jsonLen);
            int array = -1;
            for (int at = json.IndexOf("\"meshes\"", StringComparison.Ordinal); at >= 0; at = json.IndexOf("\"meshes\"", at + 1, StringComparison.Ordinal))
            {
                int v = at + 8;
                while (v < json.Length && (json[v] == ' ' || json[v] == ':')) v++;
                if (v < json.Length && json[v] == '[') { array = v; break; }
            }
            Assert.That(array, Is.GreaterThanOrEqualTo(0), $"{Path.GetFileName(path)}: a meshes array");
            int prim = json.IndexOf("\"primitives\"", array + 1, StringComparison.Ordinal);
            int open = prim + 12;
            while (open < json.Length && (json[open] == ' ' || json[open] == ':')) open++;
            Assert.That(prim >= 0 && open < json.Length && json[open] == '[',
                $"{Path.GetFileName(path)}: the first mesh's primitives");
            var result = new List<int>();
            int depth = 0, material = -1;
            for (int i = open + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"')
                {
                    bool key = string.CompareOrdinal(json, i, "\"material\"", 0, 10) == 0;
                    for (i++; i < json.Length && json[i] != '"'; i++)
                        if (json[i] == '\\') i++;                       // an escaped quote is part of the string
                    if (key && depth == 1)                                // the primitive's own material
                    {
                        int v = i + 1;
                        while (v < json.Length && (json[v] == ' ' || json[v] == ':')) v++;
                        int end = v;
                        while (end < json.Length && json[end] >= '0' && json[end] <= '9') end++;
                        material = end > v ? int.Parse(json.Substring(v, end - v), System.Globalization.CultureInfo.InvariantCulture) : -1;
                    }
                    continue;
                }
                if (c == '{' || c == '[') { if (depth == 0 && c == '{') material = -1; depth++; }
                else if (c == '}' || c == ']')
                {
                    if (depth == 0) break;                              // the primitives array has closed
                    depth--;
                    if (depth == 0 && c == '}') result.Add(material);   // a primitive has closed
                }
            }
            return result.ToArray();
        }
    }
}
