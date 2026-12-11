// FFXU (lane B227, hair-sway-seam): the field on synthetic cards and on the real party models, and hair cards
// that stop casting. The stack rule the file is named for is gone (the field replaced it); the class keeps
// its name so that test filters keep matching.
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
                    plain, plainMats, plainCloth, plainInfo.HeadUnityBone, head, plainInfo.HairSubmeshes, profile!, out _, out _, out _);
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
