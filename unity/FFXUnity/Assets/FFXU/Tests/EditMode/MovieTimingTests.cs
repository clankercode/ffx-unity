using System;
using FFXU.Runtime.Media;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>MovieView's timing decisions without a VideoPlayer: when the decoder seeks, how it trims, and the native
    /// movie's measured rate.</summary>
    public sealed class MovieTimingTests
    {
        private const double NativeFps = 30000.0 / 1001;

        [Test]
        public void AtOtherSpeedsTheDecoderSeeksOnceToCatchUpFromMoreThanASecond()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-5, 10, follow: true, paused: false), Is.True, "5 s behind after a restart");
            Assert.That(gate.Due(-5, 10.1, follow: true, paused: false), Is.False, "at most one seek per half second");
            Assert.That(gate.Due(-5, 10.5, follow: true, paused: false), Is.True, "the next half second may seek again");
            Assert.That(gate.Due(+1.5, 11, follow: true, paused: false), Is.True, "ahead by more than a second too");
        }

        [Test]
        public void AtOtherSpeedsTheTrimAloneHandlesASecondOrLess()
        {
            var gate = new MovieView.SeekGate();
            for (double t = 0; t < 5; t += .1)
            {
                Assert.That(gate.Due(-MovieView.SeekGate.CatchUp, t, follow: true, paused: false), Is.False);
                Assert.That(gate.Due(.6, t, follow: true, paused: false), Is.False);
                Assert.That(gate.Due(-.3, t, follow: true, paused: true), Is.False);
            }
        }

        [Test]
        public void AtNormalSpeedTheSeekThresholdsAreUnchanged()
        {
            Assert.That(new MovieView.SeekGate().Due(.26, 0, follow: false, paused: false), Is.True);
            Assert.That(new MovieView.SeekGate().Due(-.24, 0, follow: false, paused: false), Is.False);
            Assert.That(new MovieView.SeekGate().Due(.05, 0, follow: false, paused: true), Is.True);
            Assert.That(new MovieView.SeekGate().Due(-.04, 0, follow: false, paused: true), Is.False);
        }

        [Test]
        public void ResetLetsANewDecodeSeekAtOnce()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-3, 1, follow: true, paused: false), Is.True);
            gate.Reset();
            Assert.That(gate.Due(-3, 1.01, follow: true, paused: false), Is.True);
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
        /// going) while the game's movie is 5 s in at 2×. Picture and game move at 60 updates a second; the picture
        /// must be within 0.25 s within a second, with one seek, and then follow by trimming alone.</summary>
        [TestCase(2.0)]
        [TestCase(4.0)]
        [TestCase(8.0)]
        [TestCase(.5)]
        public void ARestartedDecoderCatchesUpWithinASecondAndOnlyOnce(double speed)
        {
            var gate = new MovieView.SeekGate();
            double game = 5, picture = 0, dt = 1.0 / 60, caughtAt = -1, worstAfter = 0;
            int seeks = 0;
            for (double now = 0; now < 10; now += dt)
            {
                double lead = picture - game;
                if (gate.Due(lead, now, follow: true, paused: false)) { picture = game; seeks++; lead = 0; }
                if (caughtAt < 0 && Math.Abs(lead) <= .25) caughtAt = now;
                if (caughtAt >= 0) worstAfter = Math.Max(worstAfter, Math.Abs(lead));
                game += speed * dt;
                picture += MovieView.DecoderSpeed(true, speed, lead) * dt;
            }
            Assert.That(caughtAt, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(1), "caught up within a second");
            Assert.That(seeks, Is.EqualTo(1));
            Assert.That(worstAfter, Is.LessThan(.05), "then follows by the trim alone");
        }

        /// <summary>Escape at 2×: the game's movie and the decoder both stand still for 3 s, then go on. The lead the trim
        /// left before the pause does not change, so no seek happens at the pause or the resume.</summary>
        [Test]
        public void APauseAtOtherSpeedsNeverSeeks()
        {
            var gate = new MovieView.SeekGate();
            double game = 3, picture = 3 - .4, dt = 1.0 / 60;
            int seeks = 0;
            for (double now = 0; now < 8; now += dt)
            {
                bool paused = now >= 2 && now < 5;
                if (!paused) game += 2 * dt;
                double lead = picture - game;
                if (gate.Due(lead, now, follow: true, paused)) { seeks++; picture = game; lead = 0; }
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
