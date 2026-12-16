// FFXU (lane B459, airship-map-arrow): a blended character card with no texel at or above the B336 core cut keeps the
// game's own pass (one blended draw that writes depth), so later blended draws (the map's sheets, the game's water at
// 3790/3800, FFXU's Remastered water) keep their order against it.
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class AirshipMapArrowTests
    {
        private const string Character = "PS3Data/Shaders/PhyreChrLitShader.fx#00";

        /// <summary>
        /// f176 material 0 as the import writes it (the red route arrow on the airship's destination map): the game's
        /// Transparent pass, SRC_ALPHA / INV_SRC_ALPHA, depth write on, AlphaThreshold 0, ALPHA_ENABLED with a texture
        /// animation.
        /// </summary>
        private static MaterialExtras Arrow(double materialAlpha = 1) =>
            GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"" + Character + "\","
                + "\"ffx_switches\":{\"ALPHA_ENABLED\":\"1\",\"CHR_TEXTURE_ANIMATION\":\"1\",\"TEXTURE_ENABLED\":\"1\"},"
                + "\"ffx_parameters\":{\"AlphaThreshold\":[0],\"MaterialColour\":[1,1,1," + materialAlpha.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]},"
                + "\"ffx_passes\":[{\"pass\":\"Transparent\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,"
                + "\"depth_func\":\"LESS_EQUAL\",\"alpha_to_coverage\":false,\"ps_reads\":[\"AlphaThreshold\"],"
                + "\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\",\"op\":\"ADD\"}}]}}]}").Materials[0];

        /// <summary>A readable 4×4 texture, every texel at <paramref name="alpha"/> (f176's is 192 everywhere), with one
        /// texel at <paramref name="peak"/>.</summary>
        private static Texture2D Texture(byte alpha, byte peak)
        {
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(200, 40, 30, alpha);
            px[5].a = peak;
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }

        [Test]
        public void ACardWithNoCoreWritesDepthInOnePassBeforeTheMapsBlendedPartsAndTheWater()
        {
            var tex = Texture(192, 192);
            var m = ClassicMaterials.Apply(Arrow(), tex, 0, true, false, 0, 1);
            try
            {
                // the game's pass state: blended over what is behind, and its depth written, so a sheet or water drawn
                // after it and behind it is hidden where the arrow is
                Assert.That(m.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.SrcAlpha));
                Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(1f), "a card with no core texel must write depth itself");
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False,
                    "no texel reaches the core cut: the core pass would draw nothing");
                Assert.That(m.GetFloat(ClassicMaterials.CardCoreCutId), Is.GreaterThan(1.5f),
                    "the blended pass must not drop texels a core pass would have drawn");
                Assert.That(ClassicMaterials.TryGetCardCorePass(m, out _), Is.False);
                // and drawn before every blended draw that may lie over it: the map's blended parts and the water
                Assert.That(m.renderQueue, Is.EqualTo(ClassicMaterials.CardQueue(0, 1)));
                Assert.That(m.renderQueue, Is.LessThan(ClassicMaterials.RenderQueue(0, false, false, true)));
                Assert.That(m.renderQueue, Is.LessThan(ClassicMaterials.RenderQueue(0, false, true, true)));
                Assert.That(m.renderQueue, Is.LessThan(ClassicMaterials.RenderQueue(100_000_000L, false, true, true)));
            }
            finally { Object.DestroyImmediate(m); Object.DestroyImmediate(tex); }
        }

        [Test]
        public void TheMaterialColoursAlphaCountsTowardsTheCore()
        {
            // opaque texels, but the game multiplies them by MaterialColour.a = 0.5: no pixel reaches the cut
            var tex = Texture(255, 255);
            var m = ClassicMaterials.Apply(Arrow(.5), tex, 0, true, false, 0, 1);
            try
            {
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(1f));
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False);
            }
            finally { Object.DestroyImmediate(m); Object.DestroyImmediate(tex); }
        }

        /// <summary>A readable 32×32 texture, every texel at <paramref name="alpha"/>, with the first
        /// <paramref name="peaks"/> texels at 255.</summary>
        private static Texture2D Texture32(byte alpha, int peaks)
        {
            var t = new Texture2D(32, 32, TextureFormat.RGBA32, false, true);
            var px = new Color32[32 * 32];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(200, 40, 30, i < peaks ? (byte)255 : alpha);
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }

        [Test]
        public void ACardWhoseCoreIsATokenFewTexelsKeepsTheGamesPassToo()
        {
            // review (B459): w074 has 1 core texel of 9,352 drawn, w092 3 of 35,175, m020 78 of 262,144. Their core pass
            // draws a speck and the rest of the card (over 99.9 %) is fringe with no depth write, the arrow's fault.
            // 1 of 1,024 texels (0.1 %) is such a token core.
            var tex = Texture32(192, 1);
            var m = ClassicMaterials.Apply(Arrow(), tex, 0, true, false, 0, 1);
            try
            {
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(1f), "a token core must not take the card's depth write away");
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.False);
            }
            finally { Object.DestroyImmediate(m); Object.DestroyImmediate(tex); }
        }

        [Test]
        public void ACardWithARealCoreShareKeepsTheTwoPassSplit()
        {
            // the smallest real cores in the census: m016/m232/m241 at 2.3 % of drawn texels, f105/f108 at 3.3 %
            var tex = Texture32(192, 24); // 2.3 %
            var m = ClassicMaterials.Apply(Arrow(), tex, 0, true, false, 0, 1);
            try
            {
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(0f));
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.True);
            }
            finally { Object.DestroyImmediate(m); Object.DestroyImmediate(tex); }
        }

        [Test]
        public void ACardWithACoreKeepsTheTwoPassSplit()
        {
            // lane B336 stays for cards that have a core: one texel at 255 is enough for the core pass to draw
            var tex = Texture(192, 255);
            var m = ClassicMaterials.Apply(Arrow(), tex, 0, true, false, 0, 1);
            try
            {
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(0f));
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.True);
                Assert.That(m.GetFloat(ClassicMaterials.CardCoreCutId), Is.EqualTo(ClassicMaterials.CardCoreCut));
            }
            finally { Object.DestroyImmediate(m); Object.DestroyImmediate(tex); }
        }
    }
}
