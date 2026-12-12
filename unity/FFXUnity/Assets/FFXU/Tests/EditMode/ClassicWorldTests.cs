using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class ClassicWorldTests
    {
        [Test]
        public void ExtraValuesKeepMeshOrderAndMaterialSwitchKeys()
        {
            var extras = GltfExtras.Parse("{\"meshes\":[{}, {\"extras\":{\"ffx_obj_id\":42}}], \"materials\":[{\"extras\":{\"ffx_switches\":{\"UV_SCROLL\":0}}}]}");
            Assert.That(extras.Meshes.Length, Is.EqualTo(2));
            Assert.That(extras.Meshes[1].ObjId, Is.EqualTo(42L));
            Assert.That(extras.Materials[0].Switches, Does.Contain("UV_SCROLL"));
        }

        [Test]
        public void ReversedFrontCullAndPremultipliedBlendUsePassState()
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":false,\"blend\":{\"src\":\"ONE\",\"dst\":\"INV_SRC_ALPHA\"}}]}}]}");
            var state = ClassicMaterials.StateOf(extras.Materials[0], false);
            Assert.That(state.Cull, Is.EqualTo(CullMode.Back));
            Assert.That(state.Dst, Is.EqualTo(BlendMode.OneMinusSrcAlpha));
            Assert.That(state.Write, Is.False);
        }

        [Test]
        public void FrameStatisticsDropTheOldestSampleAndUseNearestRank()
        {
            var stats = new FrameStats(3);
            stats.Add(.090f); stats.Add(.010f); stats.Add(.020f); stats.Add(.030f);
            Assert.That(stats.Count, Is.EqualTo(3));
            Assert.That(stats.Mean, Is.EqualTo(20).Within(.001));
            Assert.That(stats.P50, Is.EqualTo(20).Within(.001));
            Assert.That(stats.P99, Is.EqualTo(30).Within(.001));
            Assert.That(stats.Max, Is.EqualTo(30).Within(.001));
            Assert.That(stats.Fps, Is.EqualTo(50).Within(.001));
        }

        [Test]
        public void RefractionRetainsTheMapDepthTest()
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PhyReWaterShader\",\"ffx_switches\":{\"REFRACTION_ENABLED\":1},\"ffx_passes\":[{\"pass\":\"postTransparent\",\"depth_func\":\"LESS_EQUAL\",\"depth_write\":false}]}}]}");
            var material = ClassicMaterials.Apply(extras.Materials[0], null, 0, false, false);
            try
            {
                Assert.That(material.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual));
                Assert.That(material.GetFloat("_ZWrite"), Is.EqualTo(0));
                Assert.That(material.renderQueue, Is.GreaterThan((int)RenderQueue.Transparent));
            }
            finally { Object.DestroyImmediate(material); }
        }

        /// <summary>A character material as the import writes it: the Transparent pass blended, switches as given.</summary>
        private static Material CharacterMaterial(string switches)
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\","
                + "\"ffx_switches\":{" + switches + "},\"ffx_parameters\":{\"AlphaThreshold\":[0.521]},"
                + "\"ffx_passes\":[{\"pass\":\"Transparent\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,"
                + "\"depth_func\":\"LESS_EQUAL\",\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"}}]}}]}");
            return ClassicMaterials.Apply(extras.Materials[0], null, 0, true, false);
        }

        [Test]
        public void ACharacterLensIsBlendedAsTheGameDrawsIt()
        {
            // lane B40: Rikku's goggle lens (c041 material 1): ALPHA_ENABLED + SPECULAR_SUGIMOTO, the Transparent pass
            var lens = CharacterMaterial("\"ALPHA_ENABLED\":\"1\",\"SPECULAR_SUGIMOTO\":\"1\"");
            try
            {
                Assert.That(lens.IsKeywordEnabled("FFX_CHAR_GLASS"), Is.True);
                // the alpha test: FFX_CHARACTER always cuts at _AlphaThreshold (checked below)
                Assert.That(lens.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.SrcAlpha));
                Assert.That(lens.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
                Assert.That(lens.GetFloat("_ZWrite"), Is.EqualTo(1));
                Assert.That(lens.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                Assert.That(lens.GetFloat("_AlphaThreshold"), Is.EqualTo(.521f).Within(1e-4));
                Assert.That(lens.renderQueue, Is.GreaterThan((int)RenderQueue.GeometryLast));
            }
            finally { Object.DestroyImmediate(lens); }
        }

        [Test]
        public void ASpecularCharacterMaterialStaysOpaqueWithItsCut()
        {
            // a plain specular part keeps the opaque state (a hair card, ALPHA_ENABLED without SPECULAR_SUGIMOTO, is
            // blended since lane B225: HairBlendTests), here on an unblended pass whose program cuts
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\","
                + "\"ffx_switches\":{\"SPECULAR_SUGIMOTO\":\"1\"},\"ffx_parameters\":{\"AlphaThreshold\":[0.521]},"
                + "\"ffx_passes\":[{\"pass\":\"OpaqueNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,"
                + "\"depth_func\":\"LESS_EQUAL\",\"ps_reads\":[\"AlphaThreshold\"]}]}}]}");
            var m = ClassicMaterials.Apply(extras.Materials[0], null, 0, true, false);
            try
            {
                Assert.That(m.IsKeywordEnabled("FFX_CHAR_GLASS"), Is.False);
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(.521f).Within(1e-4));
                Assert.That(m.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.One));
                Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.Zero));
                Assert.That(m.renderQueue, Is.EqualTo(2000));
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void LayerVariantSwitchesSetBlendAndTheCutFollowsDepthWrite()
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyrePrerenderedShader.fx#00\"}}]}");
            var material = ClassicMaterials.Apply(extras.Materials[0], null, 0, false, true);
            try
            {
                // no switches known (no game): source alpha over the picture, depth written
                ClassicMaterials.LayerVariant(material, material.name, null);
                Assert.That(material.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
                Assert.That(material.GetFloat("_ZWrite"), Is.EqualTo(1));
                ClassicMaterials.LayerPass(material, true, 2501);
                Assert.That(material.GetFloat("_AlphaThreshold"), Is.EqualTo(.5f));
                // a blended map's pass cuts nothing and keeps the variant's depth write
                ClassicMaterials.LayerPass(material, false, 2501);
                Assert.That(material.GetFloat("_AlphaThreshold"), Is.EqualTo(0));
                Assert.That(material.GetFloat("_ZWrite"), Is.EqualTo(1));
                // MASK_DEPTH layers never cut
                ClassicMaterials.LayerVariant(material, additive: false, maskDepth: true);
                ClassicMaterials.LayerPass(material, true, 2502);
                Assert.That(material.GetFloat("_AlphaThreshold"), Is.EqualTo(0));
                Assert.That(material.renderQueue, Is.EqualTo(2502));
            }
            finally { Object.DestroyImmediate(material); }
        }

        [Test]
        public void ABlendedMapsLayerDiscardsTexelsBelowItsOwnThreshold()
        {
            // review (B249): the game's preTransparent fragment program (ForwardRenderFP of every phyreprerenderedshader
            // variant) discards tex.a < AlphaThreshold and still writes depth; the ATC program has no discard. ikai01
            // (0x16c, a preTransparent map) cut nothing, so its clear texels' depth hid Jyscal and the Farplane's light.
            var half = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyrePrerenderedShader.fx#00\","
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]}}}]}");
            var none = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyrePrerenderedShader.fx#00\","
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0.0]}}}]}");
            var cut = ClassicMaterials.Apply(half.Materials[0], null, 0, false, true);
            var clear = ClassicMaterials.Apply(none.Materials[0], null, 0, false, true);
            try
            {
                ClassicMaterials.LayerVariant(cut, additive: false, maskDepth: false);
                ClassicMaterials.LayerPass(cut, atc: false, queue: 2501);
                Assert.That(cut.GetFloat("_TexCut"), Is.EqualTo(.5f), "preTransparent: the layer's own threshold");
                Assert.That(cut.GetFloat("_ZWrite"), Is.EqualTo(1f), "and the pass still writes depth");
                ClassicMaterials.LayerPass(cut, atc: true, queue: 2501);
                Assert.That(cut.GetFloat("_TexCut"), Is.EqualTo(0f), "preTransparentATC: no discard (coverage instead)");
                ClassicMaterials.LayerPass(cut, atc: false, queue: 3900, uiOverlay: true);
                Assert.That(cut.GetFloat("_TexCut"), Is.EqualTo(.5f), "the UI prerender pass is preTransparent too");
                ClassicMaterials.LayerPass(clear, atc: false, queue: 2502);
                Assert.That(clear.GetFloat("_TexCut"), Is.EqualTo(0f), "a threshold of 0 cuts nothing");
            }
            finally { Object.DestroyImmediate(cut); Object.DestroyImmediate(clear); }
        }

        [Test]
        public void TransparentNoMsaaAlphaCutMaterialEnablesAlphaTestEvenWhenBlended()
        {
            // lane B100: Kilika wood splinters (ptkl13 #27/#58), distant picture cards (ptkl01 #75..#79), thatch,
            // banners, and Kilika woods foliage walls (klyt00 #50) use TransparentNoMSAA with blend + depth_write +
            // ps_reads:["AlphaThreshold"] + AlphaThreshold 0.5. Dropping FFX_ALPHA_TEST because of s.Blend made
            // transparent pixels write depth and punch holes through water and objects behind them.
            var cutBlended = GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{"
                + "\"ffx_effect\":\"PS3Data/Shaders/PhyreDefaultLitShader.fx#00\","
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},"
                + "\"ffx_passes\":["
                + "{\"pass\":\"Transparent\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"},\"ps_reads\":[\"MaterialColour\"]},"
                + "{\"pass\":\"TransparentNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"},\"ps_reads\":[\"AlphaThreshold\",\"MaterialColour\"]}"
                + "]}}]}");
            var ignoreClip = GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{"
                + "\"ffx_effect\":\"PS3Data/Shaders/PhyreDefaultLitShader.fx#00\","
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},"
                + "\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"},\"ps_reads\":[\"MaterialColour\"]}]}}]}");
            var zeroThreshold = GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"OPAQUE\",\"extras\":{"
                + "\"ffx_effect\":\"PS3Data/Shaders/PhyreDefaultLitShader.fx#00\","
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0.0]},"
                + "\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"},\"ps_reads\":[\"AlphaThreshold\",\"MaterialColour\"]}]}}]}");

            var mCut = ClassicMaterials.Apply(cutBlended.Materials[0], null, 20, false, false);
            var mIgnore = ClassicMaterials.Apply(ignoreClip.Materials[0], null, 20, false, false);
            var mZero = ClassicMaterials.Apply(zeroThreshold.Materials[0], null, 0, false, false);
            try
            {
                Assert.That(mCut.IsKeywordEnabled("FFX_ALPHA_TEST"), Is.True, "blended TransparentNoMSAA reading AlphaThreshold > 0 must cut");
                Assert.That(mCut.GetFloat("_AlphaThreshold"), Is.EqualTo(.5f).Within(1e-4f));
                Assert.That(mCut.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
                Assert.That(mCut.GetFloat("_ZWrite"), Is.EqualTo(1f));
                Assert.That(mIgnore.IsKeywordEnabled("FFX_ALPHA_TEST"), Is.False, "IGNORE_CLIP blended pass must not cut");
                Assert.That(mZero.IsKeywordEnabled("FFX_ALPHA_TEST"), Is.False, "AlphaThreshold == 0 sky cloud must not cut");
            }
            finally
            {
                Object.DestroyImmediate(mCut);
                Object.DestroyImmediate(mIgnore);
                Object.DestroyImmediate(mZero);
            }
        }

        [Test]
        public void SplittingBonePoseRemovesParentRotationAndTranslation()
        {
            var parent = Matrix4x4.TRS(new Vector3(8, 1, 0), Quaternion.Euler(0, 0, 90), Vector3.one);
            var global = Matrix4x4.Translate(new Vector3(8, 3, 0));
            var local = StateView3D.SplitPose(parent, global);
            Assert.That(Vector3.Distance(local.GetColumn(3), new Vector3(2, 0, 0)), Is.LessThan(1e-5f));
        }

        [Test]
        public void UncoloredAlphaToCoverageMapMeshIsDetectedAsInvisible()
        {
            // lane B110: klyt03's stray Maya pConeShape1 (and mcyt00/sins06/slik02 pCircle1Shape) has no COLOR_0
            // vertex stream, no TEXTURE_ENABLED, reads COLOR0, and sets alpha_to_coverage=true on Opaque.
            var extras = GltfExtras.Parse(
                "{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreDefaultLitShader.fx#904A77BCF1E430E3640539623A0B2DA5\","
                + "\"ffx_colors\":{\"COLOR0\":0},\"ffx_switches\":{\"CASTS_SHADOWS\":\"1\",\"RECEIVE_SHADOWS\":\"1\"},"
                + "\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":true,\"depth_write\":true},{\"pass\":\"OpaqueNoMSAA\",\"alpha_to_coverage\":false,\"depth_write\":true}]}},"
                + "{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreDefaultLitShader.fx#92118EA3040D5A2282BCACBA0446A5A4\","
                + "\"ffx_colors\":{\"COLOR0\":0},\"ffx_switches\":{\"TEXTURE_ENABLED\":\"1\",\"VERTEX_COLOR_ENABLED\":\"1\"},"
                + "\"ffx_passes\":[{\"pass\":\"Opaque\",\"alpha_to_coverage\":false,\"depth_write\":true}]}}]}");
            Assert.That(extras.Materials[0].Passes[0].AlphaToCoverage, Is.True);
            Assert.That(ClassicMaterials.IsUncoloredAlphaToCoverage(false, extras.Materials[0]), Is.True);
            Assert.That(ClassicMaterials.IsUncoloredAlphaToCoverage(true, extras.Materials[0]), Is.False, "meshes with COLOR_0 still draw");
            Assert.That(ClassicMaterials.IsUncoloredAlphaToCoverage(false, extras.Materials[1]), Is.False, "textured map meshes still draw");
        }
    }
}
