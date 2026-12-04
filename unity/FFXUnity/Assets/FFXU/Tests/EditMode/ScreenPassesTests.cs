using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using FFXU.Runtime.Looks.ScreenPasses;

namespace FFXU.Tests
{
    /// <summary>Lane B23 (screen-passes): the flashback filter's decoding, placing and look choice.</summary>
    public sealed class ScreenPassesTests
    {
        /// <summary>An encoding as native <c>Frame::encode_into</c> writes it.</summary>
        private static byte[] Encode(uint update, uint phase, float fade, bool paused, uint calls, params (float[] rect, float[] uv, byte[] rgba, byte texture)[] quads)
        {
            var b = new List<byte>();
            b.AddRange(new[] { (byte)'D', (byte)'R', (byte)'M', (byte)'F' });
            void W(uint v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            W(update); W(1); W(phase); F(fade); W(paused ? 1u : 0u); W(0xa5); W(calls); W((uint)quads.Length);
            foreach (var q in quads)
            {
                foreach (var v in q.rect) F(v);
                foreach (var v in q.uv) F(v);
                b.AddRange(q.rgba);
                b.AddRange(new byte[] { q.texture, 0, 0, 0 });
            }
            return b.ToArray();
        }

        private static readonly float[] Full = { 0, 0, 512, 416 };

        /// <summary>What graphicDrawDream draws at fade 0: grain, sepia, vignette (its order), plus one spark.</summary>
        private static byte[] GameFrame(float fade = 0, uint calls = 1) => Encode(77, 5, fade, false, calls,
            (Full, new[] { .3f, .6f, 2.175f, 1.6546875f }, new byte[] { 0xbe, 0xbe, 0xbe, 0x1e }, 4),
            (Full, new[] { 0f, 0f, 1f, 1f }, new byte[] { 0xba, 0x9e, 0x55, 0x5a }, 0),
            (Full, new[] { 0f, 0f, 1f, 1f }, new byte[] { 0x80, 0x80, 0x80, 0xc8 }, 5),
            (new[] { 100f, 200f, 110.5f, 210.5f }, new[] { 0f, 0f, 1f, 1f }, new byte[] { 0x80, 0x80, 0x80, 0x6e }, 2));

        [Test]
        public void DecodesTheGamesQuads()
        {
            var d = new DreamFilter();
            Assert.That(d.Decode(GameFrame()), Is.True);
            Assert.That((d.Update, d.On, d.Phase, d.Fade, d.Map, d.Calls), Is.EqualTo((77u, true, 5u, 0f, 0xa5u, 1u)));
            Assert.That(d.Quads.Count, Is.EqualTo(4));
            Assert.That(d.Quads[0].Texture, Is.EqualTo(DreamFilter.Texture.Noise));
            Assert.That(d.Quads[0].Uv.z, Is.EqualTo(2.175f).Within(1e-6));
            Assert.That(d.Quads[1].Colour, Is.EqualTo(new Color32(0xba, 0x9e, 0x55, 0x5a)));
            Assert.That(d.Quads[1].Vertex.a, Is.EqualTo(0x5a / 255f).Within(1e-6), "bytes / 255, as the menu vertices");
            Assert.That(d.Quads[3].Rect, Is.EqualTo(Rect.MinMaxRect(100, 200, 110.5f, 210.5f)));
            Assert.That(d.Drawn, Is.True);
            Assert.That(d.Strength, Is.EqualTo(1f));
        }

        [Test]
        public void StrengthFollowsTheFadeAndOnlyWhenDrawn()
        {
            var d = new DreamFilter();
            d.Decode(GameFrame(fade: .75f));
            Assert.That(d.Strength, Is.EqualTo(.25f).Within(1e-6));
            d.Decode(GameFrame(calls: 0));
            Assert.That(d.Drawn, Is.False, "graphicDrawDream did not run: nothing drawn");
            Assert.That(d.Strength, Is.EqualTo(0f));
            d.Decode(Encode(78, 5, 0, false, 1));
            Assert.That(d.Drawn, Is.False, "ran but drew no quad (the fade at 1.0 returns early)");
        }

        [Test]
        public void RefusesWhatIsNotAnEncoding()
        {
            var d = new DreamFilter();
            Assert.That(d.Decode(new byte[] { 1, 2, 3 }), Is.False);
            var bad = GameFrame();
            bad[0] = (byte)'X';
            Assert.That(d.Decode(bad), Is.False);
            var cut = GameFrame();
            Assert.That(d.Decode(cut.AsSpan(0, cut.Length - 1)), Is.False, "a truncated quad");
            Assert.That(d.Quads.Count, Is.EqualTo(0));
        }

        [TestCase(16f / 9f)]
        [TestCase(21f / 9f)]
        [TestCase(4f / 3f)]
        [TestCase(1f)]
        public void FullScreenLayersCoverTheWholeWindowAtAnyAspect(float aspect)
        {
            Assert.That(DreamFilter.Place(Rect.MinMaxRect(0, 0, 512, 416), aspect), Is.EqualTo(new Rect(0, 0, 1, 1)));
        }

        [Test]
        public void ASparkKeepsItsPlaceAndItsShape()
        {
            var spark = Rect.MinMaxRect(100, 200, 110.5f, 210.5f);
            var at169 = DreamFilter.Place(spark, 16f / 9f);
            // at 16:9 exactly where the game puts it: x * 3.75 / 1920, y * 2.596 / 1080
            Assert.That(at169.center.x, Is.EqualTo(105.25f / 512).Within(1e-5));
            Assert.That(at169.center.y, Is.EqualTo(205.25f / 416).Within(1e-5));
            Assert.That(at169.width, Is.EqualTo(10.5f / 512).Within(1e-6));
            Assert.That(at169.height, Is.EqualTo(10.5f / 416).Within(1e-6));
            // wider: the same height, narrower in window units, so the same shape in pixels
            var wide = DreamFilter.Place(spark, 32f / 9f);
            Assert.That(wide.height, Is.EqualTo(at169.height).Within(1e-6));
            Assert.That(wide.width, Is.EqualTo(at169.width / 2).Within(1e-6));
            Assert.That(wide.center, Is.EqualTo(at169.center));
        }

        [Test]
        public void TheGamesTexturesComeFromTheInstall()
        {
            Assert.That(DreamFilter.ArchivePath(DreamFilter.Texture.Noise), Does.EndWith("/map/dream/fp/tex/D3D11/Noise.dds.phyre"));
            Assert.That(DreamFilter.ArchivePath(DreamFilter.Texture.Vignette), Does.EndWith("Vignette.dds.phyre"));
            Assert.That(DreamFilter.ArchivePath(DreamFilter.Texture.Dirt3), Does.EndWith("dirt03.dds.phyre"));
            Assert.That(DreamFilter.ArchivePath(DreamFilter.Texture.None), Is.Null);
            Assert.That(DreamFilter.ArchivePath(DreamFilter.Texture.Other), Is.Null);
        }

        [TestCase(null, false, false)]
        [TestCase(null, true, true)]
        [TestCase("classic", false, true)]
        [TestCase("remastered", true, false)]
        public void TheLook(string arg, bool forceClassic, bool classic)
        {
            Assert.That(ScreenPassesRuntime.ClassicLook(arg, forceClassic), Is.EqualTo(classic));
        }

        /// <summary>
        /// The classic composite on the CPU, the shader's arithmetic in gamma: each quad (c = 2 tex v, or v) premultiplied,
        /// clamped, ONE / INV_SRC_ALPHA. The sepia alone over mid grey lands where the game's capture does.
        /// </summary>
        [Test]
        public void TheClassicBlendIsTheMenuShaders()
        {
            // one channel: vertex colour v and alpha va, texel t and ta (textured: c = 2 t v, ca = 2 ta va)
            static float Over(float dst, float v, float va, bool textured, float t = 0, float ta = 0)
            {
                float c = textured ? 2 * t * v : v, ca = textured ? 2 * ta * va : va;
                float o = Mathf.Clamp01(c * ca), oa = Mathf.Clamp01(ca);
                return Mathf.Clamp01(o + dst * (1 - oa));
            }
            // the sepia at alpha 0x5a over grey 0.5
            Assert.That(Over(.5f, 0xba / 255f, 0x5a / 255f, false), Is.EqualTo(0xba / 255f * (0x5a / 255f) + .5f * (1 - 0x5a / 255f)).Within(1e-6));
            // a transparent texel (the vignette's middle) leaves the picture as it is
            Assert.That(Over(.5f, 0x80 / 255f, 0xc8 / 255f, true, 0, 0), Is.EqualTo(.5f));
            // a black opaque texel (the vignette's corner) darkens by 2 x 0xc8/255 alpha, clamped to 1: black
            Assert.That(Over(.5f, 0x80 / 255f, 0xc8 / 255f, true, 0, 1), Is.EqualTo(0f));
        }
    }
}
