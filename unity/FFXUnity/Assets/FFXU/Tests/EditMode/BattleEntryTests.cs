using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Utils;
using FFXU.Runtime.Looks.ScreenPasses;

namespace FFXU.Tests
{
    /// <summary>Lane B512 (battle-entry-effect): the story battles' entry effect: its decoding, lines, ring and blur.</summary>
    public sealed class BattleEntryTests
    {
        /// <summary>An encoding as native <c>entry::Frame::encode_into</c> writes it (the given lines first).</summary>
        private static byte[] Encode(uint update, uint battle, int part, uint id, uint draws, bool hold, int r, int g, int b,
            float radialR, float radialG, float radialB, float radialA, float far, float near, float cx, float cy, uint readHold,
            float[] blur, bool whole, params float[][] lines)
        {
            var w = new List<uint> { update, battle, (uint)part, id, draws, hold ? 1u : 0u, (uint)r, (uint)g, (uint)b,
                F(radialR), F(radialG), F(radialB), F(radialA), F(far), F(near), F(cx), F(cy), readHold, blur == null ? 0u : 1u };
            for (int i = 0; i < 7; i++) w.Add(blur == null ? 0u : F(blur[i]));
            if (whole)
                for (int k = 0; k < BattleEntry.Lines; k++)
                    for (int i = 0; i < 9; i++)
                        w.Add(k < lines.Length ? F(lines[k][i]) : 0);
            var bytes = new byte[4 + w.Count * 4];
            bytes[0] = (byte)'B'; bytes[1] = (byte)'E'; bytes[2] = (byte)'N'; bytes[3] = (byte)'L';
            for (int i = 0; i < w.Count; i++) BitConverter.GetBytes(w[i]).CopyTo(bytes, 4 + 4 * i);
            return bytes;
        }

        private static uint F(float v) => unchecked((uint)BitConverter.SingleToInt32Bits(v));

        /// <summary>What the first draw of the trace looked like (test-box, 2026-12-17): line 0 from the middle to the corner.</summary>
        private static byte[] GameFrame(uint draws = 1, float near = 1f, float far = 0.125f, uint readHold = 90, float[] blur = null,
            params float[][] lines) =>
            Encode(38, 4, 1, 0xa00, draws, false, -128, -128, -128, 0.5019608f, 0.5019608f, 0.5019608f, 1f, far, near, 0, 0, readHold,
                blur, true, lines);

        private static readonly float[] Line0 = { 0.5f, 0.40625f, 0f, 0f, 0f, 0f, 0.25f, 0.0028f, 64f };

        /// <summary>
        /// The blur as the game's 20th update left it (time 20 x 0.098): its weights are capped at 0.99, its zooms a fifth
        /// (two fifths) of the way up their cycles.
        /// </summary>
        private static readonly float[] Blur20 = { 1.96f, 0.99f, 0.99f, 1.0147f, 1.0147f, 1.0245f, 1.0245f };

        [Test]
        public void DecodesTheGamesSwirl()
        {
            var e = new BattleEntry();
            Assert.That(e.Decode(GameFrame(lines: new[] { Line0 })), Is.True);
            Assert.That((e.Update, e.Battle, e.Part, e.EffectId, e.Draws, e.Hold), Is.EqualTo((38u, 4u, 1, 0xa00u, 1u, false)), "the story entry, part 1, effect 0xa00");
            Assert.That((e.ColourR, e.ColourG, e.ColourB), Is.EqualTo((-128, -128, -128)), "the game's signed 0x80");
            Assert.That(((int)e.Colour.r, (int)e.Colour.g, (int)e.Colour.b, (int)e.Colour.a), Is.EqualTo((255, 255, 255, 255)), "the PS2's fixed point: the game's 0x80 is its 1.0, white");
            Assert.That(new Vector4(e.Radial.r, e.Radial.g, e.Radial.b, e.Radial.a), Is.EqualTo(new Vector4(0.5019608f, 0.5019608f, 0.5019608f, 1f)).Using(Vector4ComparerWithEqualsOperator.Instance));
            Assert.That((e.Far, e.Near), Is.EqualTo((0.125f, 1f)));
            Assert.That(e.Drawn, Is.True);
            Assert.That((e.Sx[0], e.Sy[0], e.Ex[0], e.Ey[0]), Is.EqualTo((0.5f, 0.40625f, 0f, 0f)));
            Assert.That((e.Head[0], e.HeadStep[0], e.Fade[0], e.FadeStep[0], e.FadeByte[0]), Is.EqualTo((0f, 0f, 0.25f, 0.0028f, 64f)));
            Assert.That(e.Fade[1], Is.EqualTo(0f), "the other lines follow");
        }

        [Test]
        public void ALineRunsFromTheMiddleToItsEndAndItsFadeMovesOnlyItsTexture()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame(lines: new[] { Line0, new[] { 0.5f, 0.40625f, 1f, 0.40625f, 0.5f, 0f, 0.75f, 0.002f, 8f } }));
            // line 0: its vertices where the game writes them, the middle and the corner, a quarter into its fade
            Assert.That(e.Inner(0), Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.Outer(0), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance), "the fade pulls no vertex back");
            // their texture coordinates: the corner's moved a quarter of the way back towards the middle's
            Assert.That(e.TexInner(0), Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.TexOuter(0).x, Is.EqualTo(0.375f).Within(1e-6));
            Assert.That(e.TexOuter(0).y, Is.EqualTo(0.3046875f).Within(1e-6));
            // line 1: a head of 0.5 and a fade of 0.75 move its texture coordinates, never its vertices
            Assert.That(e.TexInner(1).x, Is.EqualTo(0.75f).Within(1e-6));
            Assert.That(e.TexOuter(1).x, Is.EqualTo(0.875f).Within(1e-6));
            Assert.That(e.Inner(1), Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.Outer(1), Is.EqualTo(new Vector2(1f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
        }

        [Test]
        public void BrightnessFollowsTheFadeByteAndTheDepths()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame(near: 80f / 128f, lines: new[] { Line0 }));
            // fade byte 64 is half; the game takes whole numbers from its depths: 80 of 128 at the inner vertex, 16 at the outer
            Assert.That(e.Alpha(0).x, Is.EqualTo(0.3125f).Within(1e-6));
            Assert.That(e.Alpha(0).y, Is.EqualTo(0.0625f).Within(1e-6));
            e.Decode(GameFrame(near: 1f, far: 1f, lines: new[] { Line0 }));
            Assert.That(e.Alpha(0), Is.EqualTo(new Vector2(0.5f, 0.5f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.Alpha(1), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance), "a line at fade byte 0 is not seen");
        }

        [Test]
        public void AnUpdateWithoutADrawIsNotDrawn()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame());
            Assert.That(e.Decode(GameFrame(draws: 0)), Is.True, "the game drew nothing in the update (zeros where the lines would be)");
            Assert.That(e.Decode(Encode(39, 22, 255, 0, 0, true, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 90, Blur20, false)), Is.True);
            Assert.That((e.Update, e.Part, e.Draws, e.Drawn), Is.EqualTo((39u, 255, 0u, false)));
            Assert.That((e.ReadHold, e.BlurActive, e.BlurTime), Is.EqualTo((90u, true, Blur20[0])), "the read hold and the blur are kept without a swirl");
            Assert.That(e.Decode(Encode(40, 22, 255, 0, 0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, true)), Is.True, "zeros where the lines would be");
            Assert.That((e.Drawn, e.BlurActive, e.ReadHold), Is.EqualTo((false, false, 0u)));
        }

        [Test]
        public void RefusesWhatIsNotAnEncoding()
        {
            var e = new BattleEntry();
            Assert.That(e.Decode(new byte[] { 1, 2, 3 }), Is.False);
            var bad = GameFrame();
            bad[1] = (byte)'X';
            Assert.That(e.Decode(bad), Is.False);
            Assert.That(e.Decode(GameFrame()[..100]), Is.False, "between the head and the whole");
            e.Decode(GameFrame(readHold: 90, blur: Blur20, lines: new[] { Line0 }));
            Assert.That(e.Decode(bad), Is.False);
            Assert.That((e.Draws, e.Fade[0], e.Sx[0], e.ReadHold, e.BlurActive), Is.EqualTo((0u, 0f, 0f, 0u, false)), "a refused read leaves nothing of the last");
        }

        [Test]
        public void ReadsTheReadHoldAndTheBlur()
        {
            var e = new BattleEntry();
            Assert.That(e.Decode(GameFrame(readHold: 0x5a, blur: Blur20, lines: new[] { Line0 })), Is.True);
            Assert.That((e.ReadHold, e.BlurActive, e.BlurTime, e.WeightA, e.WeightB), Is.EqualTo((90u, true, Blur20[0], 0.99f, 0.99f)));
            Assert.That(e.ZoomA, Is.EqualTo(new Vector2(1.0147f, 1.0147f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.ZoomB, Is.EqualTo(new Vector2(1.0245f, 1.0245f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.BlurAlpha, Is.EqualTo(1f), "the game's blur covers the picture until its time passes 5");
            Assert.That(BattleEntry.BlurStrength(5f), Is.EqualTo(1f));
            Assert.That(BattleEntry.BlurStrength(7f), Is.EqualTo(0.5f).Within(1e-6), "then gives the picture back, gone at 9");
            Assert.That(BattleEntry.BlurStrength(9f), Is.EqualTo(0f));
            Assert.That(BattleEntry.BlurStrength(12f), Is.EqualTo(0f), "and stays off");
            Assert.That(e.Decode(GameFrame(draws: 0, blur: Blur20)), Is.True, "no lines: the blur is still on");
            Assert.That((e.Drawn, e.BlurActive, e.Fade[0]), Is.EqualTo((false, true, 0f)));
            Assert.That(e.Decode(GameFrame(lines: new[] { Line0 })), Is.True, "the blur off");
            Assert.That((e.BlurActive, e.BlurAlpha), Is.EqualTo((false, 0f)));
        }

        [Test]
        public void TheTrailMovesOnceAGameUpdate()
        {
            // 30 updates a second: half an update a frame at 60 fps, one at 30, two a frame at 60 fps and x4
            var even = new Vector2(1f, 1f);
            Assert.That(BattleEntry.StepsPerFrame(0.5f), Is.EqualTo(new Vector2(1f, 0.5f)).Using(Vector2ComparerWithEqualsOperator.Instance), "half an update a frame: half the way");
            Assert.That(BattleEntry.StepsPerFrame(1f), Is.EqualTo(even).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(BattleEntry.StepsPerFrame(2f), Is.EqualTo(new Vector2(2f, 1f)).Using(Vector2ComparerWithEqualsOperator.Instance), "two updates a frame: two steps");
            Assert.That(BattleEntry.StepsPerFrame(0.1f), Is.EqualTo(new Vector2(1f, 0.1f)).Using(Vector2ComparerWithEqualsOperator.Instance), "a slow frame rate still moves");
            Assert.That(BattleEntry.StepsPerFrame(100f), Is.EqualTo(new Vector2(8f, 1f)).Using(Vector2ComparerWithEqualsOperator.Instance), "capped at eight steps");
            Assert.That(BattleEntry.StepsPerFrame(float.NaN), Is.EqualTo(even).Using(Vector2ComparerWithEqualsOperator.Instance), "unknown: the game's own step");
            Assert.That(BattleEntry.StepsPerFrame(0f), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance), "a paused game holds the trail");
        }

        [Test]
        public void TheLinesCoverTheWindowAtSixteenNine()
        {
            Assert.That(BattleEntry.Window(0, 0, 1920, 1080, false), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance));
            var corner = BattleEntry.Window(1, BattleEntry.ScreenHeight, 1920, 1080, false);
            Assert.That(corner.x, Is.EqualTo(1920f).Within(1e-3));
            Assert.That(corner.y, Is.EqualTo(1080f).Within(1e-3));
            var middle = BattleEntry.Window(BattleEntry.Middle.x, BattleEntry.Middle.y, 1920, 1080, true);
            Assert.That(middle, Is.EqualTo(new Vector2(960, 540)).Using(Vector2ComparerWithEqualsOperator.Instance), "the screen's middle is the window's");
            // at 21:9 Classic keeps the game's 16:9 picture about the middle; Remastered stretches it over the window
            var classic = BattleEntry.Window(1, BattleEntry.ScreenHeight, 2520, 1080, false);
            Assert.That(classic.x, Is.EqualTo(2520f - 300f).Within(1e-3), "300 pixels short of the window's right edge");
            Assert.That(BattleEntry.Window(1, BattleEntry.ScreenHeight, 2520, 1080, true).x, Is.EqualTo(2520f).Within(1e-3));
            Assert.That(BattleEntry.Window(0, 0, 2520, 1080, false).x, Is.EqualTo(300f).Within(1e-3));
        }

        [Test]
        public void TheRingIsTheGames()
        {
            const float step = 1f / 512f;
            void Ring(int k, float ex, float ey)
            {
                BattleEntry.Ring(k, out var s, out var end);
                Assert.That(s, Is.EqualTo(BattleEntry.Middle).Using(Vector2ComparerWithEqualsOperator.Instance), $"line {k}");
                Assert.That(end.x, Is.EqualTo(ex).Within(1e-6), $"line {k}");
                Assert.That(end.y, Is.EqualTo(ey).Within(1e-6), $"line {k}");
            }
            Ring(0, 0, 0);
            Ring(511, 511 * step, 0);
            Ring(512, 1, 0);
            Ring(927, 1, 415 * step);
            Ring(928, 511 * step, BattleEntry.ScreenHeight);
            Ring(1439, 0, BattleEntry.ScreenHeight);
            Ring(1440, 0, 0);
            Ring(1441, 0, 415 * step);
            Ring(1855, 0, step);
            Assert.That(BattleEntry.Middle, Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
        }

        private static Vector2 Mid(List<Vector3> pos, int at) => new Vector2((pos[at].x + pos[at + 1].x) * 0.5f, (pos[at].y + pos[at + 1].y) * 0.5f);

        [Test]
        public void TheLinesAreQuadsFromTheMiddleToTheirEndOnTheRing()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame(lines: new[] { Line0 }));
            var pos = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>();
            Assert.That(BattleEntry.LineQuads(e, 1920, 1080, false, pos, uv, col), Is.EqualTo(1), "one line has a fade byte");
            Assert.That((pos.Count, uv.Count, col.Count), Is.EqualTo((4, 4, 4)));
            // the inner end at the window's middle, the outer at its corner: a quarter into its fade, and no shorter for
            // it (the game moves no vertex by the fade), so the white leaves no border of the picture round it
            Assert.That(Mid(pos, 0), Is.EqualTo(new Vector2(960f, 540f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(Mid(pos, 2), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance));
            // Classic: one of the game's pixels thick (1920 / 512), square to the line
            Assert.That(Vector3.Distance(pos[0], pos[1]), Is.EqualTo(3.75f).Within(1e-3));
            Assert.That(Vector2.Dot((pos[1] - pos[0]).normalized, (pos[3] - pos[0]).normalized), Is.EqualTo(0f).Within(1e-4));
            // the game's grey, as bright as its two vertices: fade byte 64 of 128, times the depths 128 and 16 of 128
            Assert.That(((int)col[0].r, (int)col[0].g, (int)col[0].b, (int)col[0].a), Is.EqualTo((255, 255, 255, 128)));
            Assert.That(((int)col[1].r, (int)col[1].g, (int)col[1].b, (int)col[1].a), Is.EqualTo((255, 255, 255, 128)));
            Assert.That(((int)col[2].r, (int)col[2].g, (int)col[2].b, (int)col[2].a), Is.EqualTo((255, 255, 255, 16)));
            Assert.That(uv[0], Is.EqualTo(new Vector2(-1f, 0f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(uv[2], Is.EqualTo(new Vector2(1f, 1f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            // Remastered: a thin line, stretched over a wide window
            pos.Clear(); uv.Clear(); col.Clear();
            e.Decode(Encode(38, 4, 1, 0xa00, 1, false, -128, -128, -128, 0.5f, 0.5f, 0.5f, 1f, 1f, 1f, 0, 0, 90, null, true,
                new[] { new[] { 0.5f, 0.40625f, 1f, BattleEntry.ScreenHeight, 0f, 0f, 0f, 0f, 128f } }));
            Assert.That(BattleEntry.LineQuads(e, 2520, 1080, true, pos, uv, col), Is.EqualTo(1));
            Assert.That(Mid(pos, 2), Is.EqualTo(new Vector2(2520f, 1080f)).Using(Vector2ComparerWithEqualsOperator.Instance), "the corner of the window");
            Assert.That(Vector3.Distance(pos[0], pos[1]), Is.EqualTo(5f).Within(1e-3), "a soft line 5 pixels wide at 1080");
            Assert.That(Vector3.Distance(pos[0], pos[1]), Is.EqualTo(BattleEntry.Thickness(2520, 1080, true) * 2f).Within(1e-3), "the quad carries its glow's width");
        }

        [Test]
        public void DarkAndLengthlessLinesTakeNoQuad()
        {
            var e = new BattleEntry();
            var pos = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>();
            e.Decode(GameFrame(far: 0, near: 0, lines: new[] { Line0 }));
            Assert.That(BattleEntry.LineQuads(e, 1920, 1080, false, pos, uv, col), Is.EqualTo(0), "the depths start at 0: dark lines are not drawn");
            pos.Clear(); uv.Clear(); col.Clear();
            e.Decode(GameFrame(near: 1f, far: 1f, lines: new[] { Line0,
                new[] { 0.5f, 0.40625f, 0.5f, 0.40625f, 0f, 0f, 0f, 0f, 128f }, new[] { 0.5f, 0.40625f, 1f, 0f, 0f, 0f, 1f, 0f, 128f } }));
            Assert.That(BattleEntry.LineQuads(e, 1920, 1080, false, pos, uv, col), Is.EqualTo(2), "a line with no length is skipped; one at the end of its fade is as long as any");
            Assert.That(pos.Count, Is.EqualTo(8));
        }

        [Test]
        public void NonFiniteLinesTakeNoQuad()
        {
            // a line whose end is NaN, infinite or absurd sits at the window's middle: no length, no quad.
            // An infinite or absurd end passed the length check and was handed to the mesh as an enormous quad.
            var e = new BattleEntry();
            var pos = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>();
            e.Decode(Encode(38, 4, 1, 0xa00, 1, false, -128, -128, -128, 0.5f, 0.5f, 0.5f, 1f, 1f, 1f, 0, 0, 90, null, true,
                new[] { new[] { 0.5f, 0.40625f, float.NaN, 0f, 0f, 0f, 0f, 0f, 128f },
                        new[] { 0.5f, 0.40625f, float.PositiveInfinity, 0f, 0f, 0f, 0f, 0f, 128f },
                        new[] { 0.5f, 0.40625f, 1e6f, 0f, 0f, 0f, 0f, 0f, 128f },
                        new[] { 0.5f, 0.40625f, -1e6f, 0f, 0f, 0f, 0f, 0f, 128f } }));
            Assert.That(BattleEntry.LineQuads(e, 1920, 1080, false, pos, uv, col), Is.EqualTo(0), "a non-finite or absurd end takes no quad");
            Assert.That(pos.All(v => float.IsFinite(v.x) && float.IsFinite(v.y)), Is.True, "nothing non-finite reaches the mesh");
        }

        [Test]
        public void StrengthIsTheBrightnessTheLinesHaveReached()
        {
            var e = new BattleEntry();
            Assert.That(e.Strength(), Is.EqualTo(0f), "nothing drawn");
            e.Decode(GameFrame(lines: new[] { Line0 }));
            Assert.That(e.Strength(), Is.EqualTo(0.5f).Within(1e-6));
            e.Decode(GameFrame(far: 0, near: 0, lines: new[] { Line0 }));
            Assert.That(e.Strength(), Is.EqualTo(0f), "the depths start at 0: the first updates' lines are dark");
        }

        [Test]
        public void ThePaceSettlesAtTheGameSUpdatesAFrame()
        {
            // nothing is known at the first call
            float rate = BattleEntry.Rate(0f, 1, 0, out int frames);
            Assert.That(rate, Is.EqualTo(0f), "the first call leaves the pace");
            // 30 updates a second drawn at 60 frames: an update every two frames
            for (int u = 0; u < 48; u++) rate = BattleEntry.Rate(rate, 1, 2, out frames);
            Assert.That(rate, Is.EqualTo(0.5f).Within(0.01f), "two frames an update is half an update a frame");
            Assert.That(frames, Is.EqualTo(1), "the count starts again for the next update");
            for (int u = 0; u < 48; u++) rate = BattleEntry.Rate(rate, 1, 1, out _);
            Assert.That(rate, Is.EqualTo(1f).Within(0.01f), "an update a frame is one");
            for (int u = 0; u < 48; u++) rate = BattleEntry.Rate(rate, 1, 3, out _);
            Assert.That(rate, Is.EqualTo(1f / 3f).Within(0.01f), "three frames an update is a third");
            Vector2 steps = BattleEntry.StepsPerFrame(rate);
            Assert.That(steps.x, Is.EqualTo(1f));
            Assert.That(steps.y, Is.EqualTo(1f / 3f).Within(0.01f), "the trail takes a third of a step a frame");
        }

        [Test]
        public void AHitchLeavesThePaceAlone()
        {
            // the game stalls for 40 frames while the battle loads: that is not a pace, and the trail keeps its memory
            Assert.That(BattleEntry.Rate(0.5f, 1, 40, out int frames), Is.EqualTo(0.5f));
            Assert.That(frames, Is.EqualTo(1), "the count starts again for the next update");
            // four frames an update is still a pace: a quarter, an eighth of the way there
            Assert.That(BattleEntry.Rate(0.5f, 1, BattleEntry.HitchFrames, out _), Is.EqualTo(0.46875f).Within(1e-4f));
        }

        [Test]
        public void TheBattleIsAskedForOnceTheFieldIsInItsPicture()
        {
            // a room just come into is under its cover, and the game's swirl starts on the field's picture: the
            // self-test waits for one, and at most its limit (the verdict tells when none came)
            Assert.That(EntrySelfTest.FieldReady(-1f, 0), Is.False, "no picture read back yet");
            Assert.That(EntrySelfTest.FieldReady(0f, EntrySelfTest.FieldSeconds * 0.5), Is.False, "a black cover");
            Assert.That(EntrySelfTest.FieldReady(EntrySelfTest.PictureMean, 0.25), Is.True, "a picture: asked for now");
            Assert.That(EntrySelfTest.FieldReady(0f, EntrySelfTest.FieldSeconds), Is.True, "the wait's limit");
        }

        [Test]
        public void TheVerdictNamesWhatWasMissing()
        {
            var whole = new EntrySelfTest.Result
                { FirstMean = 30f, GameUpdates = 125, FfxuFrames = 250, BlurUpdates = 100, MaxStrength = 1f, GlassFresh = true };
            Assert.That(EntrySelfTest.Problem(whole, true), Is.Null, "a whole run with pictures passes");
            Assert.That(EntrySelfTest.Problem(whole, false), Is.Null, "a whole run without pictures passes");
            // the pass threw while recording: the game drew the entry, FFXU drew none of it
            var none = whole; none.FfxuFrames = 0;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("FFXU drew none"));
            none = whole; none.FirstMean = 0f;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("black"), "the field was under its cover");
            Assert.That(EntrySelfTest.Problem(none, false), Is.Null, "no pictures were taken: nothing to judge");
            none.FirstMean = -1f;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("never read back"));
            none = whole; none.GameUpdates = 0;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("no story entry"));
            none = whole; none.MaxStrength = 0f;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("never lit"));
            none = whole; none.BlurUpdates = 0;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("blur was never on"));
            none = whole; none.GlassFresh = false;
            Assert.That(EntrySelfTest.Problem(none, true), Does.Contain("field's last copy"));
        }

        [Test]
        public void TheTrailIsTheFieldsPictureWhileItCoversTheScreen()
        {
            // the trail starts on the field's picture and keeps 99 of it 100 an update: read back while it covers the
            // picture it is a picture like the copy under it. A flat dark colour is a pass whose draws did not get their
            // textures (the probe found one: mean 4.0 beside the copy's 63.2)
            Assert.That(EntrySelfTest.TrailFollows(53.5f, 58.6f), Is.True, "the field's copy, zoomed a little");
            Assert.That(EntrySelfTest.TrailFollows(30f, 63.2f), Is.True, "zoomed into a darker middle");
            Assert.That(EntrySelfTest.TrailFollows(4f, 63.2f), Is.False, "the flat colour the broken pass drew");
            Assert.That(EntrySelfTest.TrailFollows(0f, 0f), Is.True, "nothing under it: nothing to be like");
            var probed = new EntrySelfTest.Result
                { FirstMean = -1f, GameUpdates = 125, FfxuFrames = 250, BlurUpdates = 100, MaxStrength = 1f, GlassFresh = true, Probed = true };
            Assert.That(EntrySelfTest.Problem(probed, false), Is.Null, "without pictures the probe alone judges");
            probed.TrailMean = 4f; probed.LiveMean = 63.2f;
            Assert.That(EntrySelfTest.Problem(probed, false), Does.Contain("not the field's picture"));
            probed.TrailMean = 53.5f;
            Assert.That(EntrySelfTest.Problem(probed, false), Is.Null);
        }

        [Test]
        public void TheProbeSamplesEveryColumnOfAHalfSizePicture()
        {
            // a stride that shares a factor with the width lands on a few columns, and the grid stops being the picture
            Assert.That(EntrySelfTest.ReadStep(6, 930), Is.EqualTo(7), "6 shares 2 and 3 with 930");
            Assert.That(EntrySelfTest.ReadStep(3, 465), Is.EqualTo(4), "3 shares 3 with 465");
            Assert.That(EntrySelfTest.ReadStep(7, 930), Is.EqualTo(7), "7 already shares nothing with 930");
            Assert.That(EntrySelfTest.ReadStep(0, 465), Is.EqualTo(1), "nothing asked for: every pixel");
        }

    }
}
