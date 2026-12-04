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

        /// <summary>The stock movie's picture follows the heard sound: the movie seconds of it heard out of the native
        /// queue and the stretch (from where its reads fell in the mix, not the game's frame), less Unity's buffer at the
        /// stretch's rate, played at that rate. However the game's speed or its picture decoder jumps, the picture is
        /// where the sound is.</summary>
        [Test]
        public void TheStockPictureIsWhereTheHeardSoundIs()
        {
            var (time, rate) = MovieView.SoundClock(10, false, 9.7, .085, 1.5, 1.15);
            Assert.That(time, Is.EqualTo(9.7 - .085 * 1.5).Within(1e-9));
            Assert.That(rate, Is.EqualTo(1.5), "the picture plays at the heard sound's rate, not the game's measured one");
            (time, _) = MovieView.SoundClock(10, false, 10.3, .085, 1, 1);
            Assert.That(time, Is.EqualTo(10.3 - .085).Within(1e-9), "the game's frame does not bound it: the sound leads");
            Assert.That(MovieView.SoundClock(1, false, .05, .085, 2, 2).time, Is.EqualTo(0), "never before the start");
        }

        /// <summary>A capped movie's lip figures are in wall ms at the speed the movie ran (the median of the running
        /// speed sampled while it played), not the speed asked: asked ×8, capped at ×2, 100 movie ms are 50 wall ms
        /// (dividing by 8 showed 12.5). With no samples the figures are unscored (NaN, and the run fails), never the
        /// speed asked.</summary>
        [Test]
        public void ACappedMoviesLipFiguresDivideByTheSpeedItRan()
        {
            Assert.That(FFXU.Runtime.MediaSelfTest.LipPace(2), Is.EqualTo(2));
            Assert.That(100 / FFXU.Runtime.MediaSelfTest.LipPace(2), Is.EqualTo(50));
            Assert.That(FFXU.Runtime.MediaSelfTest.LipPace(0.5), Is.EqualTo(1), "below ×1 the movie keeps its own pace");
            Assert.That(double.IsNaN(FFXU.Runtime.MediaSelfTest.LipPace(0)), "no samples: unscored, not the speed asked");
            var none = new System.Collections.Generic.List<double>();
            Assert.That(double.IsNaN(FFXU.Runtime.MediaSelfTest.LipPace(FFXU.Runtime.MediaSelfTest.MedianOf(none))));
            // the picture's last second comes after the game's movie ended, at the request again: the median holds
            var ran = new System.Collections.Generic.List<double>();
            for (int i = 0; i < 1900; i++) ran.Add(2);
            for (int i = 0; i < 120; i++) ran.Add(8);
            Assert.That(FFXU.Runtime.MediaSelfTest.LipPace(FFXU.Runtime.MediaSelfTest.MedianOf(ran)), Is.EqualTo(2),
                "a capped movie's tail at ×8 must not set its pace");
        }

        /// <summary>Before the movie's sound starts the first frame waits for it, at most half a second behind the game; a
        /// movie with no sound track keeps the game's time and measured rate.</summary>
        [Test]
        public void ASilentMovieKeepsTheGamesTimeAndASoundWaitsAtMostHalfASecond()
        {
            var (time, rate) = MovieView.SoundClock(.3, false, -2, .085, 2, 1.9);
            Assert.That(time, Is.EqualTo(0));
            Assert.That(rate, Is.EqualTo(2));
            Assert.That(MovieView.SoundClock(3, false, -2, .085, 2, 1.9).time, Is.EqualTo(2.5).Within(1e-9));
            (time, rate) = MovieView.SoundClock(3, false, -1, .085, 2, 1.9);
            Assert.That(time, Is.EqualTo(3));
            Assert.That(rate, Is.EqualTo(1.9));
        }

        /// <summary>On the heard sound's clock the decoder runs at the sound's measured rate, closing its lead over a fifth
        /// of a second (at most half the rate either way), and holds once a frame ahead.</summary>
        [Test]
        public void ThePictureFollowsTheHeardRateAndClosesItsLeadFast()
        {
            Assert.That(MovieView.FollowSpeed(1.5, 0), Is.EqualTo(1.5f).Within(1e-6));
            Assert.That(MovieView.FollowSpeed(1.5, -.03), Is.EqualTo(1.65f).Within(1e-5), "30 ms behind: 10% faster");
            Assert.That(MovieView.FollowSpeed(1.5, -.5), Is.EqualTo(2.25f).Within(1e-5), "at most half the rate faster");
            Assert.That(MovieView.FollowSpeed(1, .5), Is.EqualTo(.5f).Within(1e-5), "at most half slower");
            Assert.That(MovieView.FollowSpeed(double.NaN, double.NaN), Is.EqualTo(1f));
            Assert.That(MovieView.HoldOnSound(false, .02, 30), Is.False);
            Assert.That(MovieView.HoldOnSound(false, .04, 30), Is.True, "over a frame ahead: hold");
            Assert.That(MovieView.HoldOnSound(true, .02, 30), Is.True, "held until half a frame");
            Assert.That(MovieView.HoldOnSound(true, .01, 30), Is.False);
            Assert.That(MovieView.HoldOnSound(false, 2, 30), Is.False, "two seconds ahead at 1×: a seek's, not a hold's");
            Assert.That(MovieView.HoldOnSound(false, 2, 30, 8), Is.True, "at ×8 the seek waits until 8 s: the hold covers below");
            Assert.That(MovieView.HoldOnSound(false, 8.5, 30, 8), Is.False);
        }

        /// <summary>The heard pace is the heard movie seconds over a third of a second; a pause, no sound or a restart
        /// starts it again.</summary>
        [Test]
        public void TheHeardPaceIsTheSoundsRateOverAThirdOfASecond()
        {
            var pace = new MovieView.HeardPace();
            double rate = 0;
            for (int i = 0; i <= 30; i++) rate = pace.Observe(1.5 * i / 60.0, i / 60.0, false);
            Assert.That(rate, Is.EqualTo(1.5).Within(1e-9));
            Assert.That(pace.Observe(.5, .52, true), Is.Zero, "paused");
            Assert.That(pace.Observe(.6, .55, false), Is.Zero, "too little since the pause");
            Assert.That(pace.Observe(-1, .6, false), Is.Zero, "no sound track");
        }

        /// <summary>A replacement with its own soundtrack is Unity's sound: the game's movie time and measured rate as
        /// they are. A missing or bad rate from the native side falls back to 1×.</summary>
        [Test]
        public void AReplacementsOwnSoundtrackKeepsTheGamesTime()
        {
            var (time, rate) = MovieView.SoundClock(10, true, 9.7, .085, 1.5, 1.15);
            Assert.That(time, Is.EqualTo(10));
            Assert.That(rate, Is.EqualTo(1.15));
            (time, rate) = MovieView.SoundClock(10, false, 9.7, .085, double.NaN, 2);
            Assert.That(rate, Is.EqualTo(1));
            Assert.That(time, Is.EqualTo(9.7 - .085).Within(1e-9));
            Assert.That(MovieView.SoundClock(10, false, double.NaN, .085, 1, 1.2).time, Is.EqualTo(10), "a bad clock: the game's");
        }

        /// <summary>A movie the game ended plays its last frames out with their queued sound: what was behind, in wall
        /// seconds at the movie's rate, at most half a second.</summary>
        [Test]
        public void AnEndedMoviePlaysOutWhatWasBehindAtMostHalfASecond()
        {
            Assert.That(MovieView.EndTail(.2, 2), Is.EqualTo(.1).Within(1e-9));
            Assert.That(MovieView.EndTail(.15, 1), Is.EqualTo(.15).Within(1e-9));
            Assert.That(MovieView.EndTail(3, 1), Is.EqualTo(.5));
            Assert.That(MovieView.EndTail(double.NaN, 1), Is.EqualTo(0));
            Assert.That(MovieView.EndTail(.2, 0), Is.EqualTo(.5), "a stopped rate counts as a quarter: still bounded");
        }

        /// <summary>The game's fade is shown at the picture's moment: a fade-out the game starts at movie time 10 s does not
        /// darken a picture still showing 9.8 s.</summary>
        [Test]
        public void TheFadeMeetsThePictureNotTheGamesFrame()
        {
            var ring = new MovieView.FadeRing();
            var clear = new UnityEngine.Color(0, 0, 0, 0);
            var dark = new UnityEngine.Color(0, 0, 0, .5f);
            for (double t = 9; t < 10; t += 1 / 30.0) Assert.That(ring.At(t, t - .2, clear), Is.EqualTo(clear));
            Assert.That(ring.At(10, 9.8, dark), Is.EqualTo(clear), "the picture is 0.2 s behind: not dark yet");
            Assert.That(ring.At(10.2, 10.0, dark), Is.EqualTo(dark), "the picture reached the fade");
            Assert.That(ring.At(1, .8, clear), Is.EqualTo(clear), "a restart starts the ring again");
        }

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
        public void AtOtherSpeedsAPictureAheadIsHeldUnlessItIsASecondOfPlayAhead()
        {
            Assert.That(new MovieView.SeekGate().Due(7.9, 0, follow: true, paused: false, rate: 8), Is.False, "held: 0.99 s of play");
            Assert.That(new MovieView.SeekGate().Due(8.1, 0, follow: true, paused: false, rate: 8), Is.True);
            Assert.That(new MovieView.SeekGate().Due(.9, 0, follow: true, paused: false, rate: .5), Is.False, "held: under a second");
            Assert.That(new MovieView.SeekGate().Due(1.1, 0, follow: true, paused: false, rate: .5), Is.True, "over a second ahead");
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
            Assert.That(gate.Due(-5, 3, true, false, 2), Is.True);
            gate.Landed(6);
            Assert.That(gate.Ahead(true, false, 2), Is.EqualTo(2 * MovieView.SeekGate.MostAhead).Within(1e-9), "capped at a second");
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
            gate.Landed(.9);
            Assert.That(gate.Due(-.4, 1.4, true, false, 2), Is.False, "no second refine: the trim takes the rest");
            Assert.That(gate.Due(-1.5, 1.4, true, false, 2), Is.True, "a real catch-up still seeks");
            gate.Landed(1.7);
            Assert.That(gate.Due(-.4, 2.2, true, false, 2), Is.True, "and gets its own refine");
            gate.Landed(2.4);
            Assert.That(gate.Due(-.4, 2.8, true, false, 2), Is.False, "the refine's landing opens no window");
            Assert.That(gate.Due(-.4, 6, true, false, 2), Is.False, "outside any window");
        }

        [Test]
        public void ARefineThatNeverLandsStartsNoOther()
        {
            var gate = new MovieView.SeekGate();
            Assert.That(gate.Due(-12, 0, true, false, 2), Is.True);
            gate.Landed(.35);
            Assert.That(gate.Due(-.4, .5, true, false, 2), Is.True, "refine");
            // no seekCompleted: after the in-flight second, still inside the 2 s window of the catch-up's landing
            Assert.That(gate.Due(-.4, 1.6, true, false, 2), Is.False, "no second refine");
            Assert.That(gate.Due(-1.5, 1.6, true, false, 2), Is.True, "a real catch-up still seeks");
        }

        /// <summary>The original bug: the call site skipped every seek at speeds other than 1×. Decide is that call site's
        /// whole decision, guards included.</summary>
        [Test]
        public void TheCallSiteSeeksAtOtherSpeedsButNeverBeforeTheFirstFrame()
        {
            double? to = new MovieView.SeekGate().Decide(started: true, canSeek: true, time: 12, lead: -12, now: 0,
                follow: true, paused: false, rate: 2, looping: false, length: 33, last: 32.9);
            Assert.That(to, Is.EqualTo(12 + 2 * MovieView.SeekGate.FirstSeek).Within(1e-9), "aims ahead");
            Assert.That(new MovieView.SeekGate().Decide(false, true, 12, -12, 0, true, false, 2, false, 33, 32.9), Is.Null, "no frame yet");
            Assert.That(new MovieView.SeekGate().Decide(true, false, 12, -12, 0, true, false, 2, false, 33, 32.9), Is.Null, "can't seek");
            Assert.That(new MovieView.SeekGate().Decide(true, true, 32.5, -30, 0, true, false, 2, false, 33, 32.9),
                Is.EqualTo(32.9).Within(1e-9), "clamped at the last frame");
            Assert.That(new MovieView.SeekGate().Decide(true, true, 32.5, -30, 0, true, false, 2, true, 33, 32.9),
                Is.EqualTo((32.5 + 2 * MovieView.SeekGate.FirstSeek) % 33).Within(1e-9), "a loop wraps");
            Assert.That(new MovieView.SeekGate().Decide(true, true, 12, -12, 0, false, false, 1, false, 33, 32.9),
                Is.EqualTo(12), "1×: to the game's time itself");
            Assert.That(new MovieView.SeekGate().Decide(true, true, 12, -12, 0, true, true, 2, false, 33, 32.9),
                Is.EqualTo(12), "paused: no aim ahead");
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

        /// <summary>One decoder restart from frame 0 while the game's movie is <paramref name="start"/> s in, through
        /// MovieView's own rules (Decide, DecoderSpeed, HoldAhead); each seek takes <paramref name="seekTook"/> wall seconds
        /// to land with the decoder's frame frozen meanwhile, and the game moves on at <paramref name="speed"/>. Returns
        /// when the picture was first within 0.25 s, the seeks, and the worst lead from half a second after that.</summary>
        private static (double CaughtAt, int Seeks, double WorstAfter) Restart(double speed, double seekTook, double start, double seconds)
        {
            var gate = new MovieView.SeekGate();
            double game = start, picture = 0, dt = 1.0 / 60, landAt = -1, landTo = 0, caughtAt = -1, worstAfter = 0;
            bool held = false;
            int seeks = 0;
            for (double now = 0; now < seconds; now += dt)
            {
                if (landAt >= 0 && now >= landAt) { picture = landTo; landAt = -1; gate.Landed(now); }
                double lead = picture - game;
                if (landAt < 0 && gate.Decide(true, true, game, lead, now, true, false, speed, false, 1000, 999) is double to)
                {
                    landTo = to;
                    landAt = now + seekTook;
                    seeks++;
                }
                bool frozen = landAt >= 0;
                if (caughtAt < 0 && !frozen && Math.Abs(lead) <= .25) caughtAt = now;
                if (caughtAt >= 0 && now > caughtAt + .5) worstAfter = Math.Max(worstAfter, Math.Abs(lead));
                held = MovieView.HoldAhead(true, held, lead);
                if (!frozen && !held) picture += MovieView.DecoderSpeed(true, speed, lead) * dt;
                game += speed * dt;
            }
            return (caughtAt, seeks, worstAfter);
        }

        /// <summary>The blocking case (a refused skip, a replacement appearing or going): within 0.25 s within a second, by
        /// one seek or one more to refine, then the trim alone. test-box's seeks took 0.07 to 0.36 s.</summary>
        [Test]
        public void ARestartedDecoderCatchesUpWithinASecond(
            [Values(.5, 1.5, 2.0, 4.0, 8.0)] double speed, [Values(.03, .1, .344, .45)] double seekTook,
            [Values(5.0, 12.0)] double start)
        {
            var (caughtAt, seeks, worstAfter) = Restart(speed, seekTook, start, 8);
            Assert.That(caughtAt, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(1), "within 0.25 s within a second");
            Assert.That(seeks, Is.InRange(1, 2), "one seek, or one more to refine");
            Assert.That(worstAfter, Is.LessThanOrEqualTo(.25), "then follows by the trim");
        }

        /// <summary>Seeks slower than the first guess, up to the in-flight limit: two seeks at most (no chain of refines,
        /// each landing behind), caught up within two seconds, and then the trim alone.</summary>
        [Test]
        public void ASlowDecoderStillCatchesUpWithTwoSeeksAtMost(
            [Values(.5, 1.6, 4.0, 8.0)] double speed, [Values(.55, .7, .9)] double seekTook)
        {
            var (caughtAt, seeks, worstAfter) = Restart(speed, seekTook, 12, 10);
            Assert.That(caughtAt, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(2));
            Assert.That(seeks, Is.InRange(1, 2));
            Assert.That(worstAfter, Is.LessThanOrEqualTo(.25));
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
