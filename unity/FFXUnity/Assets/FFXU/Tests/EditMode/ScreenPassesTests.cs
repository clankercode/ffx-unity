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

        /// <summary>An encoding as native <c>shatter::Frame::encode_into</c> writes it: one piece of six vertices.</summary>
        private static byte[] ShatterFrame(uint update, float opacity, int pieces, uint setups = 0)
        {
            var b = new List<byte>();
            b.AddRange(new[] { (byte)'B', (byte)'R', (byte)'K', (byte)'S' });
            void W(uint v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            W(update); W(1); W(1); W(setups); W(1); W(0); F(opacity); W(1); W(0); W(1280); W(720); W((uint)pieces);
            for (int p = 0; p < pieces; p++)
                for (int half = 0; half < 2; half++)
                {
                    W(6); W(1); F(1); F(1); F(1); F(half == 0 ? 0.4f : 0.6f);
                    for (int k = 0; k < 16; k++) F(k % 5 == 0 ? 1 : 0);
                    for (int j = 0; j < 8; j++) { F(j < 6 ? -0.5f + 0.1f * j : 0); F(0.25f); F(0.5f); }
                    for (int j = 0; j < 8; j++) { F(j < 6 ? 0.1f * j : 0); F(0.75f); }
                    for (int j = 0; j < 8; j++) { F(half == 0 ? 1 : 0.25f); F(0.5f); F(0.5f); F(1); }
                }
            return b.ToArray();
        }

        [Test]
        public void DecodesTheShatter()
        {
            var s = new BattleShatter();
            Assert.That(s.Decode(ShatterFrame(90, 0.5f, 2, setups: 1)), Is.True);
            Assert.That((s.Update, s.Renders, s.Captures, s.Setups, s.Armed, s.Once, s.Opacity, s.BattleStatus), Is.EqualTo((90u, 1u, 1u, 1u, true, false, 0.5f, 1u)));
            Assert.That(s.Paused, Is.False);
            Assert.That((s.TargetWidth, s.TargetHeight), Is.EqualTo((1280, 720)));
            Assert.That(s.Pieces.Count, Is.EqualTo(2));
            Assert.That(s.Drawn, Is.True);
            var first = s.Pieces[1].First;
            Assert.That(first.Count, Is.EqualTo(6));
            Assert.That(first.Position[5].x, Is.EqualTo(0f).Within(1e-6));
            Assert.That(first.Position[0], Is.EqualTo(new Vector3(-0.5f, 0.25f, 0.5f)));
            Assert.That(first.Uv[3], Is.EqualTo(new Vector2(0.3f, 0.75f)));
            Assert.That(first.Matrix[0, 0], Is.EqualTo(1f));
            Assert.That((first.Mode, first.Draw.a, s.Pieces[1].Second.Draw.a), Is.EqualTo((1u, 0.4f, 0.6f)));
            Assert.That(s.Pieces[0].Second.Colour[0].r, Is.EqualTo(0.25f));
            // not one, or cut short
            Assert.That(s.Decode(new byte[] { 1, 2, 3 }), Is.False);
            var cut = ShatterFrame(91, 1, 1);
            Assert.That(s.Decode(cut.AsSpan(0, cut.Length - 1)), Is.False);
            Assert.That(s.Drawn, Is.False);
            Assert.That(s.Decode(ShatterFrame(92, 1, 0)), Is.True);
            Assert.That(s.Drawn, Is.False, "a render with no pieces draws nothing");
        }

        /// <summary>One six-vertex piece whose first half's UVs follow its places as <c>0.5 + k p</c>.</summary>
        private static byte[] RestingGlass(Vector2 k, params Vector2[] places)
        {
            var b = new List<byte>();
            b.AddRange(new[] { (byte)'B', (byte)'R', (byte)'K', (byte)'S' });
            void W(uint v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            W(73); W(1); W(1); W(106); W(1); W(0); F(1); W(4); W(0); W(1280); W(720); W(1);
            for (int half = 0; half < 2; half++)
            {
                W(6); W(1); F(1); F(1); F(1); F(1);
                for (int i = 0; i < 16; i++) F(i % 5 == 0 ? 1 : 0);
                for (int j = 0; j < 8; j++) { var p = j < places.Length ? places[j] : Vector2.zero; F(p.x); F(p.y); F(0.25f); }
                for (int j = 0; j < 8; j++) { var p = j < places.Length ? places[j] : Vector2.zero; F(half == 0 ? 0.5f + k.x * p.x : 0); F(half == 0 ? 0.5f + k.y * p.y : 0); }
                for (int j = 0; j < 8; j++) { F(1); F(1); F(1); F(1); }
            }
            return b.ToArray();
        }

        [Test]
        public void TheRestingGlassSlopeIsTheGames()
        {
            var s = new BattleShatter();
            var places = new[] { new Vector2(-1, 1), new Vector2(-0.9f, 0.4f), new Vector2(0.2f, -0.3f), new Vector2(0.95f, -1), new Vector2(0.5f, 0.6f), new Vector2(-0.2f, -0.8f) };
            Assert.That(s.Decode(RestingGlass(new Vector2(0.566f, 0.424f), places)), Is.True);
            var k = BattleShatter.UvSlope(s);
            Assert.That(k.x, Is.EqualTo(0.566f).Within(1e-4));
            Assert.That(k.y, Is.EqualTo(0.424f).Within(1e-4));
            // the left edge (x = -1) scaled by 0.5 / k samples the copy's own edge, not past it
            float leftU = 0.5f - 0.566f;
            Assert.That(0.5f + (leftU - 0.5f) * (0.5f / k.x), Is.EqualTo(0f).Within(1e-4));
            // no pieces, or a slope far from the game's: the plain 0.5
            s.Clear();
            Assert.That(BattleShatter.UvSlope(s), Is.EqualTo(new Vector2(0.5f, 0.5f)));
            Assert.That(s.Decode(RestingGlass(new Vector2(2, -1), places)), Is.True);
            Assert.That(BattleShatter.UvSlope(s), Is.EqualTo(new Vector2(0.5f, 0.5f)));
        }

        [Test]
        public void TheGlassIsCopiedEveryFieldFrame()
        {
            var c = new ShatterCopy();
            Assert.That(c.Current, Is.EqualTo(ShatterCopy.Mode.Glass));
            Assert.That(c.Frame(true), Is.True);
            Assert.That(c.Frame(false), Is.False, "the battle drawn: never");
            c.Current = ShatterCopy.Mode.Off;
            Assert.That(c.Frame(true), Is.False);
        }

        [TestCase(3840, 2160, 1280, 720)]
        [TestCase(1920, 1080, 1280, 720)]
        [TestCase(1861, 1024, 1280, 704)]
        [TestCase(2560, 1080, 1280, 540)]
        [TestCase(1280, 720, 1280, 720)]
        [TestCase(800, 600, 800, 600)]
        public void TheCopyIsTheGamesGlassSize(int w, int h, int cw, int ch)
        {
            Assert.That(new ShatterCopy().Size(w, h), Is.EqualTo(new Vector2Int(cw, ch)));
            Assert.That(new ShatterCopy { Current = ShatterCopy.Mode.Full }.Size(w, h), Is.EqualTo(new Vector2Int(w, h)));
        }

        [TestCase("full", ShatterCopy.Mode.Full)]
        [TestCase("off", ShatterCopy.Mode.Off)]
        [TestCase(null, ShatterCopy.Mode.Glass)]
        [TestCase("glass", ShatterCopy.Mode.Glass)]
        public void TheCopyModes(string arg, ShatterCopy.Mode mode)
        {
            Assert.That(ShatterCopy.Parse(arg), Is.EqualTo(mode));
        }

        [Test]
        public void TheStandInDreamDecodes()
        {
            var full = new Rect(0, 0, DreamFilter.ScreenWidth, DreamFilter.ScreenHeight);
            var d = new DreamFilter();
            Assert.That(d.Decode(DreamFilter.Encode(974, 0.25f, 165, (full, new Color32(0xba, 0x9e, 0x55, 0x5a), DreamFilter.Texture.None), (full, new Color32(0x80, 0x80, 0x80, 0xc8), DreamFilter.Texture.Vignette))), Is.True);
            Assert.That((d.Update, d.Phase, d.Fade, d.Map, d.Calls, d.Quads.Count), Is.EqualTo((974u, 5u, 0.25f, 165u, 1u, 2)));
            Assert.That(d.Strength, Is.EqualTo(0.75f));
            Assert.That(d.Quads[1].Texture, Is.EqualTo(DreamFilter.Texture.Vignette));
            Assert.That(DreamFilter.IsFullScreen(d.Quads[0].Rect), Is.True);
        }

        /// <summary>
        /// A piece's colour is the game's vertex colour times the colour the game drew the half with (its pixel shaders'
        /// product). A finished piece (vertex alpha 0, measured from update 109 of a battle start) is not seen however
        /// far it has flown, even with setColour's 0.25 at opacity 0; a whole one at full opacity is opaque.
        /// </summary>
        [Test]
        public void AFinishedPieceIsNotSeen()
        {
            static BattleShatter.Half Piece(float vertexAlpha, float drawAlpha, float x)
            {
                var h = new BattleShatter.Half { Count = 6, Mode = 1, Draw = new Color(1, 1, 1, drawAlpha), Position = new Vector3[8], Uv = new Vector2[8], Colour = new Color[8] };
                for (int j = 0; j < 6; j++) { h.Position[j] = new Vector3(x + j, 0, 0.11f); h.Colour[j] = new Color(0.6f, 0.6f, 0.6f, vertexAlpha); }
                return h;
            }
            var gone = Piece(0, 0.25f, 7);
            for (int j = 0; j < gone.Count; j++) Assert.That(BattleShatter.Shade(gone, j).a, Is.EqualTo(0f), $"vertex {j}");
            var whole = Piece(1, 1, 0);
            Assert.That(BattleShatter.Shade(whole, 0), Is.EqualTo(new Color(0.6f, 0.6f, 0.6f, 1f)));
            var falling = Piece(1, 0.25f, 0.5f);
            Assert.That(BattleShatter.Shade(falling, 2).a, Is.EqualTo(0.25f), "setColour's alpha at opacity 0, on a live piece");
        }

        [Test]
        public void TheShardsAreTheGamesTriangles()
        {
            Assert.That(BattleShatter.IndicesFor(6)!.Length, Is.EqualTo(24));
            Assert.That(BattleShatter.IndicesFor(8)!.Length, Is.EqualTo(36));
            Assert.That(BattleShatter.IndicesFor(7), Is.Null);
            foreach (int k in BattleShatter.Indices6) Assert.That(k, Is.InRange(0, 5));
            foreach (int k in BattleShatter.Indices8) Assert.That(k, Is.InRange(0, 7));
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
