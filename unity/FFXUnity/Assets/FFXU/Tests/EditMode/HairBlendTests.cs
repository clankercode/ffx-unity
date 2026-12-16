// FFXU (lane B225, hair-blend): the character card rule: which character materials blend, their pass state, their order.
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class HairBlendTests
    {
        private const string Character = "PS3Data/Shaders/PhyreChrLitShader.fx#00";

        /// <summary>A D3D11 pass of the import's <c>ffx_passes</c> (the character passes all cull FRONT, front_ccw false).</summary>
        private static string Pass(string name, bool atc = false, bool blend = false, bool readsCut = true,
            bool depthWrite = true, string blendSrc = "SRC_ALPHA", string blendDst = "INV_SRC_ALPHA", string blendOp = "ADD") =>
            "{\"pass\":\"" + name + "\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":" + (depthWrite ? "true" : "false")
            + ",\"depth_func\":\"LESS_EQUAL\",\"alpha_to_coverage\":" + (atc ? "true" : "false") + ",\"ps_reads\":[\""
            + (readsCut ? "AlphaThreshold" : "MaterialColour") + "\"]"
            + (blend ? ",\"blend\":{\"src\":\"" + blendSrc + "\",\"dst\":\"" + blendDst + "\",\"op\":\"" + blendOp + "\"}" : "") + "}";

        /// <summary>The Transparent pass of c002 material 4 (Yuna's hair, ALPHA_ENABLED).</summary>
        private static string HairPass() => Pass("Transparent", blend: true);

        /// <summary>The Opaque pass of c102 material 22 (the high-detail Yuna's hair): coverage, no discard.</summary>
        private static string CoveragePass() => Pass("Opaque", atc: true, readsCut: false);

        /// <summary>A MASK material as the import writes it.</summary>
        private static MaterialExtras Extras(string passes, string switches = "", double threshold = .8, string effect = Character) =>
            GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"" + effect + "\","
                + "\"ffx_switches\":{" + switches + "},\"ffx_parameters\":{\"AlphaThreshold\":[" + threshold
                + "]},\"ffx_passes\":[" + passes + "]}}]}").Materials[0];

        private static Material Card(MaterialExtras x, int rank = -1, int count = 0, bool actor = true) =>
            ClassicMaterials.Apply(x, null, 0, actor, false, rank, count);

        private static void Blended(Material m, bool writesDepth = false)
        {
            Assert.That(m.IsKeywordEnabled("FFX_CHAR_GLASS"), Is.True);
            Assert.That(m.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.SrcAlpha));
            Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
            Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(writesDepth ? 1 : 0));
            Assert.That(m.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual));
        }

        private static void TwoPassCard(Material m)
        {
            Blended(m, writesDepth: false);
            Assert.That(m.FindPass("FFXU_CardCore"), Is.GreaterThanOrEqualTo(0), "character shader must provide FFXU_CardCore opaque core pass");
            Assert.That(m.GetShaderPassEnabled("FFXU_CardCore"), Is.True, "ordered character card must enable FFXU_CardCore");
            Assert.That(m.HasProperty("_CardCoreCut"), Is.True, "character shader must declare _CardCoreCut");
            Assert.That(m.GetFloat("_CardCoreCut"), Is.InRange(0.5f, 0.99f));
            Assert.That(ClassicPost.CardCoreEvent, Is.EqualTo(UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingOpaques),
                "FFXU_CardCore runs after the opaque body and before the AfterOpaque SSAO (lane B438) and RenderTransparents");
            Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCoreDepthNormalsPassName), Is.True,
                "lane B438: the core is in the SSAO depth-normals prepass");
        }

        private static void Opaque(Material m)
        {
            Assert.That(m.IsKeywordEnabled("FFX_CHAR_GLASS"), Is.False);
            Assert.That(m.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.One));
            Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.Zero));
            Assert.That(m.renderQueue, Is.EqualTo(2000));
        }

        [Test]
        public void AHairCardIsBlendedWithTheGamesPassStateAndCut()
        {
            var x = Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\"", .35);
            Assert.That(ClassicMaterials.IsCharacterCard(x), Is.True);
            Assert.That(ClassicMaterials.IsCharacterBlended(x), Is.True);
            Assert.That(ClassicMaterials.IsCharacterCoverage(x), Is.False);
            Assert.That(ClassicMaterials.IsCharacterGlass(x), Is.False);
            var m = Card(x);
            try
            {
                TwoPassCard(m);
                Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.35f).Within(1e-5));
                // no rank at hand: the game's blended queue, where the lens drew before (queue 3100 for render order 0)
                Assert.That(m.renderQueue, Is.EqualTo(3100));
            }
            finally { Object.DestroyImmediate(m); }
            m = Card(x, 0, 1);
            try { Assert.That(m.renderQueue, Is.EqualTo(3099), "one card of one: the top of the card band"); }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void ALensKeepsItsState()
        {
            // lane B40 (Rikku's goggle lenses): still blended, the lens subset of the cards
            var x = Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\",\"SPECULAR_SUGIMOTO\":\"1\"", .521);
            Assert.That(ClassicMaterials.IsCharacterGlass(x), Is.True);
            Assert.That(ClassicMaterials.IsCharacterCard(x), Is.True);
            Assert.That(ClassicMaterials.IsOrderedCard(x), Is.False, "B225 review: a lens is no card for the queue or the shadow");
            var m = Card(x, 13, 14);
            try
            {
                Blended(m, writesDepth: true);
                if (m.FindPass("FFXU_CardCore") >= 0) Assert.That(m.GetShaderPassEnabled("FFXU_CardCore"), Is.False, "a lens keeps single-pass B40 state");
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.521f).Within(1e-4));
                Assert.That(m.renderQueue, Is.EqualTo(3100), "the game's blended queue, where the lens drew before lane B225: after every card");
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void ACoverageCardIsBlendedWithoutTheHardCut()
        {
            var x = Extras(CoveragePass());
            Assert.That(ClassicMaterials.IsCharacterCoverage(x), Is.True);
            Assert.That(ClassicMaterials.IsCharacterBlended(x), Is.False);
            Assert.That(ClassicMaterials.IsCharacterCard(x), Is.True);
            var m = Card(x);
            try
            {
                // lane B336: solid core writes depth in FFXU_CardCore; soft coverage fringe blends without writing depth
                TwoPassCard(m);
                Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back), "cull FRONT, front_ccw: Unity's Back");
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(ClassicMaterials.CoverageFloor));
                Assert.That(ClassicMaterials.CharacterCut(x), Is.Not.EqualTo(.8f), "the material's AlphaThreshold is not the cut");
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void APassWhoseProgramCutsStaysOpaqueWithItsCut()
        {
            // a MASK material without ALPHA_ENABLED whose Opaque (or OpaqueNoMSAA) program discards under AlphaThreshold
            foreach (var name in new[] { "Opaque", "OpaqueNoMSAA" })
            {
                var x = Extras(Pass(name, atc: name == "Opaque"), threshold: .5);
                Assert.That(ClassicMaterials.IsCharacterCoverage(x), Is.False, name);
                Assert.That(ClassicMaterials.IsCharacterCard(x), Is.False, name);
                var m = Card(x);
                try
                {
                    Opaque(m);
                    Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.5f).Within(1e-5), name);
                }
                finally { Object.DestroyImmediate(m); }
            }
        }

        [Test]
        public void ACoveragePassWhoseProgramAlsoCutsIsCutNotCovered()
        {
            // 3 character materials (the census): alpha_to_coverage and a program that reads AlphaThreshold: the game cuts
            var x = Extras(Pass("Opaque", atc: true), threshold: .4);
            Assert.That(ClassicMaterials.IsCharacterCoverage(x), Is.False);
            var m = Card(x);
            try { Opaque(m); Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.4f).Within(1e-5)); }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void AMaskMaterialTheGameNeitherCutsNorCoversKeepsTheCut()
        {
            // 55 materials: a threshold, an unblended pass without alpha-to-coverage and a program that does not read it,
            // but transparent texels in their covered area: the pass data cannot be whole there, so the cut stays
            var x = Extras(Pass("Opaque", readsCut: false), threshold: .6);
            Assert.That(ClassicMaterials.IsCharacterCard(x), Is.False);
            var m = Card(x, 3, 5);
            try
            {
                Opaque(m);
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.6f).Within(1e-5));
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void APartWithoutPassesStaysOpaqueWithItsCut()
        {
            var x = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"" + Character + "\","
                + "\"ffx_switches\":{\"ALPHA_ENABLED\":1},\"ffx_parameters\":{\"AlphaThreshold\":[0.3]}}}]}").Materials[0];
            Assert.That(ClassicMaterials.IsCharacterCard(x), Is.False);
            var m = Card(x);
            try { Opaque(m); Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.3f).Within(1e-5)); }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void CardsDrawInModelOrderEachAfterTheLastUnderTheBlendedBand()
        {
            // c102 has 14 cards, c006 17, the most of any model 35: every card a queue of its own, in model order,
            // all under 3100 where the map's blended parts start (Unity sorts blended draws by queue, then by distance)
            Assert.That(ClassicMaterials.CardQueue(0, 14), Is.EqualTo(3086));
            Assert.That(ClassicMaterials.CardQueue(13, 14), Is.EqualTo(3099));
            Assert.That(ClassicMaterials.CardQueue(0, 1), Is.EqualTo(3099));
            Assert.That(ClassicMaterials.CardQueue(0, 35), Is.EqualTo(3065));
            Assert.That(ClassicMaterials.CardQueue(34, 35), Is.EqualTo(3099));
            for (int count = 1; count <= 200; count += 37)
                for (int rank = 0; rank < count + 3; rank++)
                {
                    int q = ClassicMaterials.CardQueue(rank, count);
                    Assert.That(q, Is.GreaterThan((int)RenderQueue.Transparent), "count {0} rank {1}", count, rank);
                    Assert.That(q, Is.LessThan(3100), "count {0} rank {1}", count, rank);
                    Assert.That(q, Is.LessThanOrEqualTo(ClassicMaterials.CardQueue(rank + 1, count)), "count {0} rank {1}", count, rank);
                }
            Assert.That(ClassicMaterials.CardQueue(0, 500), Is.EqualTo(ClassicMaterials.CardQueue(0, ClassicMaterials.CardSlots)), "at most CardSlots");
            Assert.That(ClassicMaterials.CardQueue(99, 3), Is.EqualTo(3099), "no rank past the last card");
            Assert.That(ClassicMaterials.CardQueue(0, 0), Is.EqualTo(3099), "no count: the top");
        }

        [Test]
        public void TheRankDecidesTheQueueAndOpaquesKeepTheirs()
        {
            var hair = Card(Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\"", .35), 5, 14);
            var lens = Card(Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\",\"SPECULAR_SUGIMOTO\":\"1\"", .6), 13, 14);
            var coverage = Card(Extras(CoveragePass()), 0, 14);
            var body = Card(Extras(Pass("Opaque")), 4, 14);
            try
            {
                Assert.That(hair.renderQueue, Is.EqualTo(3091));
                Assert.That(lens.renderQueue, Is.EqualTo(3100), "B225 review: a lens keeps the game's blended queue whatever rank it is given");
                Assert.That(coverage.renderQueue, Is.EqualTo(3086));
                Assert.That(body.renderQueue, Is.EqualTo(2000), "a rank never moves an opaque part");
            }
            finally
            {
                Object.DestroyImmediate(hair); Object.DestroyImmediate(lens);
                Object.DestroyImmediate(coverage); Object.DestroyImmediate(body);
            }
        }

        [Test]
        public void APostTransparentCardKeepsTheGamesPostQueue()
        {
            var m = Card(Extras(Pass("postTransparent", blend: true), "\"ALPHA_ENABLED\":\"1\""), 2, 3);
            try
            {
                Blended(m, writesDepth: true);
                if (m.FindPass("FFXU_CardCore") >= 0) Assert.That(m.GetShaderPassEnabled("FFXU_CardCore"), Is.False, "postTransparent card stays single-pass");
                Assert.That(m.renderQueue, Is.EqualTo(3800), "after the picture as before, not in the card band");
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void TheRuleIsForCharactersOnly()
        {
            // the same passes on a map material (not the character shader family) keep the map's state and cut
            const string map = "PS3Data/Shaders/PhyreMapShader.fx#00";
            var blended = ClassicMaterials.Apply(Extras(HairPass(), effect: map), null, 7, false, false, 0, 1);
            var covered = ClassicMaterials.Apply(Extras(CoveragePass(), effect: map), null, 0, false, false, 0, 1);
            try
            {
                Assert.That(blended.IsKeywordEnabled("FFX_CHAR_GLASS"), Is.False);
                Assert.That(blended.renderQueue, Is.EqualTo(ClassicMaterials.RenderQueue(7, false, false, true)));
                Assert.That(blended.GetFloat("_AlphaThreshold"), Is.EqualTo(.8f).Within(1e-5), "a map keeps its cut at AlphaThreshold");
                Assert.That(covered.GetFloat("_AlphaThreshold"), Is.EqualTo(.8f).Within(1e-5));
                Assert.That(covered.renderQueue, Is.EqualTo(2000));
            }
            finally { Object.DestroyImmediate(blended); Object.DestroyImmediate(covered); }
        }

        [Test]
        public void ACardsCastAndTakeTheRealTimeShadowWithTheirBodyAndALensDoesNeither()
        {
            // B225 review: a card casts as it did while FFXU drew it opaque (142 models are cards only, and their shadow
            // on the ground went with the caster); ClassicLibrary names the cards, for the state cannot tell one from a lens
            var hairX = Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\"", .35);
            var lensX = Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\",\"SPECULAR_SUGIMOTO\":\"1\"", .6);
            var hair = Card(hairX);
            var coverage = Card(Extras(CoveragePass()));
            var lens = Card(lensX);
            var body = Card(Extras(Pass("Opaque")));
            var mapBlend = ClassicMaterials.Apply(Extras(HairPass(), effect: "PS3Data/Shaders/PhyreMapShader.fx#00"), null, 0, false, false);
            try
            {
                ShadowSettings.Material(hair, "chr", ClassicMaterials.IsOrderedCard(hairX));
                Assert.That(hair.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.That(hair.GetShaderPassEnabled("ShadowCaster"), Is.True, "hair casts: its shadow on the face and on the ground");
                ShadowSettings.Material(coverage, "chr", ClassicMaterials.IsOrderedCard(Extras(CoveragePass())));
                Assert.That(coverage.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.That(coverage.GetShaderPassEnabled("ShadowCaster"), Is.True, "a coverage part is a body that casts");
                ShadowSettings.Material(lens, "chr", ClassicMaterials.IsOrderedCard(lensX));
                Assert.That(lens.GetFloat("_ShadowReceive"), Is.EqualTo(0), "a lens: as lane B40 left it");
                Assert.That(lens.GetShaderPassEnabled("ShadowCaster"), Is.False);
                ShadowSettings.Material(body, "chr");
                Assert.That(body.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.That(body.GetShaderPassEnabled("ShadowCaster"), Is.True);
                ShadowSettings.Material(mapBlend, "map");
                // lane B401: a map's blended material with a cut and the depth write is a cut surface (grass tufts): it
                // takes the shadow. Lane B474: it has the caster pass (clipped by its cut), but a part of cut cards alone
                // still never casts whole (ShadowSettings.HasMapShadowMaterial needs a solid material)
                Assert.That(mapBlend.GetFloat("_ShadowReceive"), Is.EqualTo(1), "a map's cut blended surface receives (B401)");
                Assert.That(mapBlend.GetShaderPassEnabled("ShadowCaster"), Is.True, "a cut map surface has the caster pass (B474)");
            }
            finally
            {
                Object.DestroyImmediate(hair); Object.DestroyImmediate(coverage); Object.DestroyImmediate(lens);
                Object.DestroyImmediate(body); Object.DestroyImmediate(mapBlend);
            }
        }

        [Test]
        public void OnlyCardsAreRankedForTheQueue()
        {
            // B225 review: the 86 lenses are not cards for the queue (they keep 3100); hair and coverage parts are.
            // (ClassicLibrary asks only for characters: a map material's passes say nothing about its kind.)
            Assert.That(ClassicMaterials.IsOrderedCard(Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\"")), Is.True);
            Assert.That(ClassicMaterials.IsOrderedCard(Extras(CoveragePass())), Is.True);
            Assert.That(ClassicMaterials.IsOrderedCard(Extras(Pass("Opaque"))), Is.False);
            Assert.That(ClassicMaterials.IsOrderedCard(Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\",\"SPECULAR_SUGIMOTO\":\"1\"")), Is.False);
        }

        [Test]
        public void AClothBoundCardKeepsTheCardState()
        {
            // B225 review (battle): ClassicLibrary swaps a cloth surface's material to ClassicCloth through a copy, after
            // the card rule ran. The copy must still be the card: blend, depth write, its queue, the cut, the cull, the
            // card variant and the caster.
            var hairX = Extras(HairPass(), "\"ALPHA_ENABLED\":\"1\"", .35);
            var hair = Card(hairX, 5, 14);
            var body = Card(Extras(Pass("Opaque")));
            var covered = Card(Extras(CoveragePass()), 0, 14);
            ShadowSettings.Material(hair, "chr", ClassicMaterials.IsOrderedCard(hairX));
            ShadowSettings.Material(covered, "chr", true);
            ShadowSettings.Material(body, "chr");
            var go = new GameObject("cloth test");
            var model = new ClassicLibrary.Instance(go);
            var materials = new Material[] { hair, body, covered };
            Material copy = null, coveredCopy = null;
            try
            {
                // submesh 0: hair over a cloth surface (UV set 2); submesh 1: the body over none; submesh 2: the coverage part
                var surfaces = new[]
                {
                    new ClothView.Surface(0, 1, 0, 12, 2), new ClothView.Surface(0, 0, 0, 0, 0), new ClothView.Surface(0, 2, 0, 12, 2)
                };
                ClothView.Bind(model, go.AddComponent<MeshRenderer>(), default, materials, surfaces, new[] { 0, 1, 2 });
                Assert.That(model.Cloth.Count, Is.EqualTo(2), "the two cloth surfaces bind");
                Assert.That(materials[1], Is.SameAs(body), "a part that is no cloth keeps its material");
                copy = materials[0]; coveredCopy = materials[2];
                Assert.That(copy, Is.Not.SameAs(hair));
                Assert.That(copy.shader.name, Is.EqualTo("FFXU/Classic/Cloth"));
                TwoPassCard(copy);
                Assert.That(copy.renderQueue, Is.EqualTo(hair.renderQueue), "its own queue in model order");
                Assert.That(copy.renderQueue, Is.EqualTo(ClassicMaterials.CardQueue(5, 14)));
                Assert.That(copy.GetFloat("_AlphaThreshold"), Is.EqualTo(.35f).Within(1e-5), "the pass's cut");
                Assert.That(copy.GetFloat("_Cull"), Is.EqualTo(hair.GetFloat("_Cull")));
                Assert.That(copy.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.That(copy.GetShaderPassEnabled("ShadowCaster"), Is.True);
                Assert.That(copy.GetFloat("_ClothUV"), Is.EqualTo(2));
                Assert.That(coveredCopy.shader.name, Is.EqualTo("FFXU/Classic/Cloth"));
                TwoPassCard(coveredCopy);
                Assert.That(coveredCopy.renderQueue, Is.EqualTo(ClassicMaterials.CardQueue(0, 14)));
                Assert.That(coveredCopy.GetFloat("_AlphaThreshold"), Is.EqualTo(ClassicMaterials.CoverageFloor), "no hard cut");
                Assert.That(coveredCopy.GetShaderPassEnabled("ShadowCaster"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(hair); Object.DestroyImmediate(body); Object.DestroyImmediate(covered);
                if (copy != null && copy != hair) Object.DestroyImmediate(copy);
                if (coveredCopy != null && coveredCopy != covered) Object.DestroyImmediate(coveredCopy);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void X2AlphaCardsUseTwoPassDepthCoreAndNonDepthWritingBlendedFringe()
        {
            // Lane B336: FFX-2 Yuna (x2_c001/x2_c201) UATFOPQ hair/cloth coverage cards and Rikku (x2_c026/x2_c202)
            // ALPHA_ENABLED hair/scarf cards must split solid core (FFXU_CardCore, ZWrite On) from soft fringe
            // (UniversalForward, ZWrite Off) so front cards never punch depth holes through back hair or characters.
            var x2YunaHair = Extras(CoveragePass(), "\"ADDITIONAL_ZPREPASS\":\"1\",\"UATFOPQ\":\"1\"", .8);
            var x2YunaCloth = Extras(CoveragePass(), "\"ADDITIONAL_ZPREPASS\":\"1\",\"UATFOPQ\":\"1\",\"ZOIZPP\":\"1\"", .41);
            var x2RikkuHair = Extras(HairPass(), "\"ADDITIONAL_ZPREPASS\":\"1\",\"ALPHA_ENABLED\":\"1\"", .45);
            var opaque = Extras(Pass("Opaque"), "\"ADDITIONAL_ZPREPASS\":\"1\"", 0.0);
            var mHair = Card(x2YunaHair, 1, 13);
            var mCloth = Card(x2YunaCloth, 6, 13);
            var mRikku = Card(x2RikkuHair, 0, 6);
            var mOpaque = Card(opaque, -1, 13);
            var go = new GameObject("fader card test");
            var fader = new ActorFader();
            try
            {
                TwoPassCard(mHair);
                TwoPassCard(mCloth);
                TwoPassCard(mRikku);
                Opaque(mOpaque);
                if (mOpaque.FindPass("FFXU_CardCore") >= 0)
                    Assert.That(mOpaque.GetShaderPassEnabled("FFXU_CardCore"), Is.False, "opaque parts do not draw in FFXU_CardCore");

                // When ActorFader fades a character below 1.0, FFXU_CardCore must turn off so the whole card fades cleanly.
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { mHair, mOpaque };
                fader.Apply(go, 0.5f);
                var faded = r.sharedMaterials;
                Assert.That(faded[0], Is.Not.SameAs(mHair));
                Assert.That(faded[0].GetFloat("_ZWrite"), Is.EqualTo(0f));
                if (faded[0].FindPass("FFXU_CardCore") >= 0)
                    Assert.That(faded[0].GetShaderPassEnabled("FFXU_CardCore"), Is.False, "faded card must disable opaque core pass");
                if (faded[0].HasProperty("_CardCoreCut"))
                    Assert.That(faded[0].GetFloat("_CardCoreCut"), Is.GreaterThan(1.5f), "faded card must not clip core in UniversalForward");
            }
            finally
            {
                fader.Dispose();
                Object.DestroyImmediate(mHair); Object.DestroyImmediate(mCloth);
                Object.DestroyImmediate(mRikku); Object.DestroyImmediate(mOpaque);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void NonDepthWritingOrAdditiveCharacterPassesStaySinglePass()
        {
            // Review (B336): FFXU_CardCore draws opaque (Blend One Zero) with ZWrite On. A character pass that does
            // not write depth or uses a non-alpha-over blend (e.g. additive/subtractive glow) must never be split into
            // an opaque depth-writing core pass or gain a shadow caster.
            var noWriteX = Extras(Pass("Transparent", blend: true, depthWrite: false), "\"ALPHA_ENABLED\":\"1\"", .1);
            var additiveX = Extras(Pass("Transparent", blend: true, depthWrite: true, blendSrc: "SRC_ALPHA", blendDst: "ONE"), "\"ALPHA_ENABLED\":\"1\"", .1);
            var subX = Extras(Pass("Transparent", blend: true, depthWrite: true, blendOp: "REV_SUBTRACT"), "\"ALPHA_ENABLED\":\"1\"", .1);
            var mNoWrite = Card(noWriteX, 0, 3);
            var mAdditive = Card(additiveX, 1, 3);
            var mSub = Card(subX, 2, 3);
            try
            {
                Assert.That(mNoWrite.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False, "depth_write=false must not enable FFXU_CardCore");
                Assert.That(mNoWrite.GetFloat(ClassicMaterials.CardCoreCutId), Is.GreaterThan(1.5f));
                Assert.That(mNoWrite.GetFloat("_ZWrite"), Is.EqualTo(0f));
                ShadowSettings.Material(mNoWrite, "chr", ClassicMaterials.IsOrderedCard(noWriteX));
                Assert.That(mNoWrite.GetShaderPassEnabled("ShadowCaster"), Is.False, "depth_write=false card must not cast shadows");

                Assert.That(mAdditive.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False, "additive blend must not enable FFXU_CardCore");
                Assert.That(mAdditive.GetFloat(ClassicMaterials.CardCoreCutId), Is.GreaterThan(1.5f));
                Assert.That(mAdditive.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.One));

                Assert.That(mSub.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False, "subtractive blend must not enable FFXU_CardCore");
                Assert.That(mSub.GetFloat(ClassicMaterials.CardCoreCutId), Is.GreaterThan(1.5f));
            }
            finally
            {
                Object.DestroyImmediate(mNoWrite);
                Object.DestroyImmediate(mAdditive);
                Object.DestroyImmediate(mSub);
            }
        }

        [Test]
        public void TryGetCardCorePassRejectsUnconfiguredDefaultCharacterMaterials()
        {
            // Review (B336): a fresh Material(ClassicCharacter) (e.g. StandInHumanoid) has FFXU_CardCore enabled by
            // Unity's shader default while _CardCoreCut defaults to 2 (disabled). TryGetCardCorePass must return false
            // so offscreen stages never emit a wasted extra core draw call.
            var shader = Resources.Load<Shader>("ClassicCharacter");
            Assert.That(shader, Is.Not.Null);
            var plain = new Material(shader);
            try
            {
                Assert.That(ClassicMaterials.TryGetCardCorePass(plain, out int pass), Is.False);
                Assert.That(pass, Is.EqualTo(-1));
            }
            finally { Object.DestroyImmediate(plain); }
        }

        [Test]
        public void CharacterAndClothShadersUsePorterDuffAlphaBlendForStackedFringes()
        {
            // Review (B336): with ZWrite Off on ordered card fringes, multiple fringes can blend over the same pixel
            // on transparent offscreen canvases (PartyPickerStage, BattlePortraits). Standard Blend SrcAlpha
            // OneMinusSrcAlpha applies SrcAlpha to the alpha channel too, driving interior coverage from 1.0 down to
            // 0.75 -> 0.625 (< PortraitOutlineMask.InsideDivisor 0.7) and writing a^2 over clear pixels (brightening
            // halos in PartyPickerComposite's unpremultiply). Separate alpha blend `One [_DstBlend]` keeps Porter-Duff
            // Source-Over coverage exact (1.0 over opaque cores, exact alpha over clear canvas) while leaving opaque
            // (`One Zero`) bit-identical.
            foreach (var name in new[] { "ClassicCharacter.shader", "ClassicCloth.shader" })
            {
                string path = System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources", name);
                string src = System.IO.File.ReadAllText(path);
                Assert.That(src, Does.Contain("Blend [_SrcBlend] [_DstBlend], One [_DstBlend]"),
                    $"{name} UniversalForward must use separate Porter-Duff alpha blend for stacked ZWrite Off fringes");
            }
        }
    }
}
