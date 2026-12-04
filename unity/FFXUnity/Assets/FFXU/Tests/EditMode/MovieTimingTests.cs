using System;
using FFXU.Runtime.Media;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>MovieView's timing decisions without a VideoPlayer: when and where the decoder seeks, how it trims, and the
    /// native movie's measured rate.</summary>
    public sealed class MovieTimingTests
    {
        private const double NativeFps = 30000.0 / 1001;

        [Test]
        public void AtOtherSpeedsTheDecoderSeeksToCatchUpFromMoreThanASecondBehind()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-5, 10, follow: true, paused: false, rate: 2), Is.True, "5 s behind after a restart");
            Assert.That(gate.Due(-5, 10.6, follow: true, paused: false, rate: 2), Is.False, "not again while it is in flight");
            gate.Landed(10.7);
            Assert.That(gate.LastTook, Is.EqualTo(.7).Within(1e-9));
            Assert.That(gate.Due(-5, 10.8, follow: true, paused: false, rate: 2), Is.True, "landed and still far: again");
        }

        [Test]
        public void AtOtherSpeedsTheTrimAloneHandlesASecondOrLess()
        {
            var gate = new MovieView.SeekGate();
            for (double t = 0; t < 5; t += .1)
            {
                Assert.That(gate.Due(-MovieView.SeekGate.CatchUp, t, follow: true, paused: false, rate: 2), Is.False);
                Assert.That(gate.Due(.6, t, follow: true, paused: false, rate: 2), Is.False);
                Assert.That(gate.Due(-.3, t, follow: true, paused: true, rate: 2), Is.False);
            }
        }

        [Test]
        public void AtOtherSpeedsAPictureAheadIsHeldUnlessItIsHalfASecondOfPlayAhead()
        {
            Assert.That(new MovieView.SeekGate().Due(3.9, 0, follow: true, paused: false, rate: 8), Is.False, "held: 0.49 s of play");
            Assert.That(new MovieView.SeekGate().Due(4.1, 0, follow: true, paused: false, rate: 8), Is.True);
            Assert.That(new MovieView.SeekGate().Due(1.1, 0, follow: true, paused: false, rate: 1.5), Is.True, "over a second ahead");
        }

        [Test]
        public void AtNormalSpeedTheSeekIsUnchanged()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(.26, 0, follow: false, paused: false, rate: 1), Is.True);
            Assert.That(gate.Ahead(follow: false, paused: false, rate: 1), Is.Zero, "to the game's time itself");
            Assert.That(gate.Due(.26, .4, follow: false, paused: false, rate: 1), Is.False, "once per half second");
            Assert.That(gate.Due(.26, .5, follow: false, paused: false, rate: 1), Is.True, "no in-flight wait at 1×");
            Assert.That(new MovieView.SeekGate().Due(-.24, 0, follow: false, paused: false, rate: 1), Is.False);
            Assert.That(new MovieView.SeekGate().Due(.05, 0, follow: false, paused: true, rate: 1), Is.True);
            Assert.That(new MovieView.SeekGate().Due(-.04, 0, follow: false, paused: true, rate: 1), Is.False);
        }

        [Test]
        public void TheSeekAimsAheadByTheRateTimesTheLongestRecentSeek()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Ahead(true, false, 2), Is.EqualTo(2 * MovieView.SeekGate.FirstSeek).Within(1e-9), "first guess");
            Assert.That(gate.Ahead(true, true, 2), Is.Zero, "not while paused");
            Assert.That(gate.Due(-5, 0, true, false, 2), Is.True);
            gate.Landed(.45);
            Assert.That(gate.Ahead(true, false, 2), Is.EqualTo(.9).Within(1e-9), "a longer seek counts at once");
            Assert.That(gate.Due(-5, 1, true, false, 2), Is.True);
            gate.Landed(1.05);
            Assert.That(gate.Ahead(true, false, 2), Is.EqualTo(.5).Within(1e-9), "a shorter one halves the gap");
            Assert.That(gate.Due(-5, 2, true, false, 2), Is.True);
            gate.Landed(4);
            Assert.That(gate.Ahead(true, false, 2), Is.EqualTo(2 * MovieView.SeekGate.MostAhead).Within(1e-9), "capped");
        }

        [Test]
        public void AfterALandingAPictureStillBehindRefinesOnceButNeverWhilePaused()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-12, 0, true, false, 2), Is.True);
            gate.Landed(.35);
            Assert.That(gate.Due(-.4, .5, true, paused: true, rate: 2), Is.False, "paused: the lead stays, no jump");
            Assert.That(gate.Due(-.2, .5, true, false, 2), Is.False, "within 0.25 s: the trim");
            Assert.That(gate.Due(-.4, .5, true, false, 2), Is.True, "refine");
            gate.Landed(.6);
            Assert.That(gate.Due(-.4, 2.7, true, false, 2), Is.False, "the refine window is over");
        }

        [Test]
        public void ASeekThatNeverLandsStopsBlockingAfterASecond()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-5, 0, true, false, 2), Is.True);
            Assert.That(gate.Due(-5, .9, true, false, 2), Is.False);
            Assert.That(gate.Due(-5, 1.01, true, false, 2), Is.True);
        }

        [Test]
        public void ResetLetsANewDecodeSeekAtOnce()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-3, 1, true, false, 2), Is.True);
            gate.Reset();
            Assert.That(gate.Due(-3, 1.01, true, false, 2), Is.True);
        }

        [Test]
        public void TheTrimIsAtMostEightPercentAndNoneAtNormalSpeed()
        {
            Assert.That(MovieView.DecoderSpeed(false, 2, -5), Is.EqualTo(1f));
            Assert.That(MovieView.DecoderSpeed(true, 2, -5), Is.EqualTo(2.16f).Within(1e-5));
            Assert.That(MovieView.DecoderSpeed(true, 2, 5), Is.EqualTo(1.84f).Within(1e-5));
            Assert.That(MovieView.DecoderSpeed(true, 2, 0), Is.EqualTo(2f));
        }

        /// <summary>The blocking case: the decoder starts again at frame 0 (a refused skip, a replacement appearing or
        /// going) while the game's movie is seconds in. Each seek takes <paramref name="seekTook"/> wall seconds to land,
        /// with the decoder's frame and time frozen meanwhile, and the game moves on. MovieView's rules: the gate, the aim
        /// ahead, the trim, and holding a picture more than 0.32 s ahead. The picture must be within 0.25 s within a second
        /// of the restart, and stay there by the trim (a held overshoot drains at the game's speed). test-box's seeks took
        /// 0.07 to 0.34 s; one of 0.5 s or more, longer than the first guess, needs a second seek and can't fit a second.</summary>
        [Test]
        public void ARestartedDecoderCatchesUpWithinASecond(
            [Values(.5, 1.5, 2.0, 4.0, 8.0)] double speed, [Values(.03, .1, .344, .45)] double seekTook,
            [Values(5.0, 12.0)] double start)
        {
            var gate = new MovieView.SeekGate();
            double game = start, picture = 0, dt = 1.0 / 60, landAt = -1, landTo = 0, caughtAt = -1, worstAfter = 0;
            bool ahead = false;
            int seeks = 0;
            for (double now = 0; now < 8; now += dt)
            {
                if (landAt >= 0 && now >= landAt) { picture = landTo; landAt = -1; gate.Landed(now); }
                double lead = picture - game;
                if (landAt < 0 && gate.Due(lead, now, follow: true, paused: false, rate: speed))
                {
                    landTo = game + gate.Ahead(true, false, speed);
                    landAt = now + seekTook;
                    seeks++;
                }
                bool frozen = landAt >= 0;
                if (caughtAt < 0 && !frozen && Math.Abs(lead) <= .25) caughtAt = now;
                if (caughtAt >= 0 && now > caughtAt + .5) worstAfter = Math.Max(worstAfter, Math.Abs(lead));
                ahead = lead > (ahead ? .12 : .32);
                if (!frozen && !ahead) picture += MovieView.DecoderSpeed(true, speed, lead) * dt;
                game += speed * dt;
            }
            Assert.That(caughtAt, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(1), "within 0.25 s within a second");
            Assert.That(seeks, Is.InRange(1, 2), "one seek, or one more to refine");
            Assert.That(worstAfter, Is.LessThanOrEqualTo(.25), "then follows by the trim");
        }

        /// <summary>Escape at 2×: the game's movie and the decoder both stand still for 3 s, then go on. The lead the trim
        /// left before the pause does not change, so no seek happens at the pause or the resume.</summary>
        [Test]
        public void APauseAtOtherSpeedsNeverSeeks([Values(-.9, -.4, -.1, .3)] double leadBefore)
        {
            var gate = new MovieView.SeekGate();
            double game = 3, picture = 3 + leadBefore, dt = 1.0 / 60;
            int seeks = 0;
            for (double now = 0; now < 8; now += dt)
            {
                bool paused = now >= 2 && now < 5;
                if (!paused) game += 2 * dt;
                double lead = picture - game;
                if (gate.Due(lead, now, follow: true, paused, rate: 2)) { seeks++; picture = game; lead = 0; }
                if (!paused) picture += MovieView.DecoderSpeed(true, 2, lead) * dt;
            }
            Assert.That(seeks, Is.Zero);
        }

        [Test]
        public void ThePausedRateIsKeptSoTheMovieResumesAtItsRate()
        {
            var meter = new MovieView.RateMeter();
            double now = 0, rate = 0;
            long frame = 100;
            for (int i = 0; i < 180; i++, now += 1.0 / 60) // 3 s at 2×
            {
                frame = 100 + (long)(now * 2 * NativeFps);
                rate = meter.Observe(frame, now, paused: false, requested: 2);
            }
            Assert.That(rate, Is.EqualTo(2).Within(.05));
            for (int i = 0; i < 60; i++, now += 1.0 / 60)
                Assert.That(meter.Observe(frame, now, paused: true, requested: 2), Is.EqualTo(rate), "held while paused");
            Assert.That(meter.Observe(frame, now, paused: false, requested: 2), Is.EqualTo(rate), "resumes at its rate");
        }

        [Test]
        public void ADecoderRestartKeepsTheRateAndANewMovieStartsAgain()
        {
            var meter = new MovieView.RateMeter();
            double now = 0, rate = 0;
            for (int i = 0; i < 120; i++, now += 1.0 / 60)
                rate = meter.Observe((long)(now * 4 * NativeFps), now, paused: false, requested: 4);
            Assert.That(rate, Is.GreaterThan(3));
            meter.Restart();
            Assert.That(meter.Observe((long)(now * 4 * NativeFps), now, paused: false, requested: 4), Is.EqualTo(rate));
            meter.Reset();
            Assert.That(meter.Observe(0, now, paused: false, requested: 4), Is.EqualTo(1));
            meter.Reset();
            Assert.That(meter.Observe(0, now, paused: false, requested: .5), Is.EqualTo(.5));
        }

        [Test]
        public void AtNormalSpeedTheRateIsOne()
        {
            var meter = new MovieView.RateMeter();
            double now = 0;
            for (int i = 0; i < 60; i++, now += 1.0 / 60)
                Assert.That(meter.Observe((long)(now * 3 * NativeFps), now, paused: false, requested: 1), Is.EqualTo(1));
        }
    }
}
