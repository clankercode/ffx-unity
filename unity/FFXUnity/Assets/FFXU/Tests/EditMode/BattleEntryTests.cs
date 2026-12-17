using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Utils;
using FFXU.Runtime.Looks.ScreenPasses;

namespace FFXU.Tests
{
    /// <summary>Lane B512 (battle-entry-effect): the story battles' entry effect: its decoding, lines and ring.</summary>
    public sealed class BattleEntryTests
    {
        /// <summary>An encoding as native <c>entry::Frame::encode_into</c> writes it (the given lines first).</summary>
        private static byte[] Encode(uint update, uint battle, int part, uint id, uint draws, bool hold, int r, int g, int b,
            float radialR, float radialG, float radialB, float radialA, float far, float near, float cx, float cy, bool whole, params float[][] lines)
        {
            var w = new List<uint> { update, battle, (uint)part, id, draws, hold ? 1u : 0u, (uint)r, (uint)g, (uint)b,
                F(radialR), F(radialG), F(radialB), F(radialA), F(far), F(near), F(cx), F(cy), 0 };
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
        private static byte[] GameFrame(uint draws = 1, float near = 128f, float far = 16f, params float[][] lines) =>
            Encode(38, 4, 1, 0xa00, draws, false, -128, -128, -128, 0.5019608f, 0.5019608f, 0.5019608f, 1f, far, near, 0, 0, true, lines);

        private static readonly float[] Line0 = { 0.5f, 0.40625f, 0f, 0f, 0f, 0f, 0.25f, 0.0028f, 64f };

        [Test]
        public void DecodesTheGamesSwirl()
        {
            var e = new BattleEntry();
            Assert.That(e.Decode(GameFrame(lines: new[] { Line0 })), Is.True);
            Assert.That((e.Update, e.Battle, e.Part, e.EffectId, e.Draws, e.Hold), Is.EqualTo((38u, 4u, 1, 0xa00u, 1u, false)), "the story entry, part 1, effect 0xa00");
            Assert.That((e.ColourR, e.ColourG, e.ColourB), Is.EqualTo((-128, -128, -128)), "the game's signed 0x80");
            Assert.That(e.Colour.r, Is.EqualTo(0.5f).Within(1e-6), "the game's 0x80 is its 1.0");
            Assert.That((e.Radial.r, e.Radial.g, e.Radial.b, e.Radial.a), Is.EqualTo((0.5019608f, 0.5019608f, 0.5019608f, 1f)).Using(Vector4ComparerWithEqualsOperator.Instance));
            Assert.That((e.Far, e.Near), Is.EqualTo((0.125f, 1f)));
            Assert.That(e.Drawn, Is.True);
            Assert.That((e.Sx[0], e.Sy[0], e.Ex[0], e.Ey[0]), Is.EqualTo((0.5f, 0.40625f, 0f, 0f)));
            Assert.That((e.Head[0], e.HeadStep[0], e.Fade[0], e.FadeStep[0], e.FadeByte[0]), Is.EqualTo((0f, 0f, 0.25f, 0.0028f, 64f)));
            Assert.That(e.Fade[1], Is.EqualTo(0f), "the other lines follow");
        }

        [Test]
        public void ALineRunsFromItsStartToItsFadedEnd()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame(lines: new[] { Line0, new[] { 0.5f, 0.40625f, 1f, 0.40625f, 0.5f, 0f, 0.75f, 0.002f, 8f } }));
            // line 0: the head is 0, so it starts at the middle; its end (the corner) has come back a quarter of the way
            Assert.That(e.Inner(0), Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.Outer(0).x, Is.EqualTo(0.125f).Within(1e-6));
            Assert.That(e.Outer(0).y, Is.EqualTo(0.1015625f).Within(1e-6));
            // line 1: half way out along its start, and its end three quarters back
            Assert.That(e.Inner(1).x, Is.EqualTo(0.75f).Within(1e-6));
            Assert.That(e.Outer(1).x, Is.EqualTo(0.625f).Within(1e-6));
        }

        [Test]
        public void BrightnessFollowsTheFadeByteAndTheDepths()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame(near: 80.7f, lines: new[] { Line0 }));
            // fade byte 64 is half; the game takes whole numbers from its depths: 80 of 128 at the inner vertex, 16 at the outer
            Assert.That(e.Alpha(0).x, Is.EqualTo(0.3125f).Within(1e-6));
            Assert.That(e.Alpha(0).y, Is.EqualTo(0.0625f).Within(1e-6));
            e.Decode(GameFrame(near: 128f, far: 128f, lines: new[] { Line0 }));
            Assert.That(e.Alpha(0), Is.EqualTo(new Vector2(0.5f, 0.5f)).Using(Vector2ComparerWithEqualsOperator.Instance));
            Assert.That(e.Alpha(1), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance), "a line at fade byte 0 is not seen");
        }

        [Test]
        public void AnUpdateWithoutADrawIsNotDrawn()
        {
            var e = new BattleEntry();
            e.Decode(GameFrame());
            Assert.That(e.Decode(GameFrame(draws: 0)), Is.True, "the game drew nothing in the update (zeros where the lines would be)");
            Assert.That(e.Decode(Encode(39, 22, 255, 0, 0, true, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false)), Is.True);
            Assert.That((e.Update, e.Part, e.Draws, e.Drawn), Is.EqualTo((39u, 255, 0u, false)));
            Assert.That(e.Decode(Encode(40, 22, 255, 0, 0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, true)), Is.True, "zeros where the lines would be");
            Assert.That(e.Drawn, Is.False);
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
            e.Decode(GameFrame(lines: new[] { Line0 }));
            Assert.That(e.Decode(bad), Is.False);
            Assert.That((e.Draws, e.Fade[0]), Is.EqualTo((0u, 0f)), "a refused read leaves nothing of the last");
        }

        [Test]
        public void TheLinesCoverTheWindowAtSixteenNine()
        {
            Assert.That(BattleEntry.Window(0, 0, 1920, 1080, false), Is.EqualTo(Vector2.zero).Using(Vector2ComparerWithEqualsOperator.Instance));
            var corner = BattleEntry.Window(1, BattleEntry.ScreenHeight, 1920, 1080, false);
            Assert.That(corner.x, Is.EqualTo(1920f).Within(1e-3));
            Assert.That(corner.y, Is.EqualTo(1080f).Within(1e-3));
            var middle = BattleEntry.Window(0.5f, BattleEntry.ScreenHeight / 2, 1920, 1080, true);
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
            Ring(928, 1, BattleEntry.ScreenHeight);
            Ring(1439, 0, BattleEntry.ScreenHeight);
            Ring(1440, 0, 0);
            Ring(1441, 0, 414 * step);
            Ring(1855, 0, step);
            Assert.That(BattleEntry.Middle, Is.EqualTo(new Vector2(0.5f, 0.40625f)).Using(Vector2ComparerWithEqualsOperator.Instance));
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
    }
}
