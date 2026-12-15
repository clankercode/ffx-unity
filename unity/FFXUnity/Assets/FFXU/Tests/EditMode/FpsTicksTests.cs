using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class FpsTicksTests
    {
        [SetUp]
        public void ResetChoices() => FpsHud.ResetChoices();

        [TearDown]
        public void RestoreChoices() => FpsHud.ResetChoices();

        // ---- TickMeter: rate maths at the game's speeds ----

        /// <summary>Samples one second of 60 fps display frames with the tick counter advancing
        /// <paramref name="ticksPerSecond"/>, as the real counter does (whole ticks per frame).</summary>
        private static TickMeter RunOneSecond(float ticksPerSecond)
        {
            var meter = new TickMeter();
            long ticks = 0;
            float carry = 0f;
            for (int frame = 0; frame <= 60; frame++)
            {
                double time = frame / 60.0;
                if (frame > 0)
                {
                    carry += ticksPerSecond / 60f;
                    int whole = (int)carry;
                    ticks += whole;
                    carry -= whole;
                }
                meter.Sample(ticks, time, ticksPerSecond);
            }
            return meter;
        }

        [TestCase(30f)]
        [TestCase(60f)]
        [TestCase(120f)]
        public void RatesFollowTheGameSpeed(float ticksPerSecond)
        {
            var meter = RunOneSecond(ticksPerSecond);
            Assert.That(meter.Count, Is.GreaterThanOrEqualTo(2), "one second fills 0.25 s windows");
            Assert.That(meter.RateOver(.5f), Is.EqualTo(ticksPerSecond).Within(ticksPerSecond * .1f + 1f));
        }

        [Test]
        public void NoSamplesRateZero()
        {
            Assert.That(new TickMeter().RateOver(.5f), Is.EqualTo(0f));
        }

        [Test]
        public void AStallReadsZeroAndRed()
        {
            var meter = RunOneSecond(30f);
            long stuck = 30;
            for (int frame = 1; frame <= 120; frame++) // two more seconds, no ticks
                meter.Sample(stuck, 1.0 + frame / 60.0, 30f);
            Assert.That(meter.RateOver(.5f), Is.LessThan(5f), "the frozen counter rates ~0");
            Assert.That(TickMath.BarColor(meter.RateOver(.5f), 30f).r,
                Is.GreaterThan(TickMath.BarColor(meter.RateOver(.5f), 30f).g), "a stall reads red");
        }

        [Test]
        public void ACounterResetOnLoadClearsTheHistory()
        {
            var meter = RunOneSecond(30f);
            int before = meter.Count;
            meter.Sample(5, 1.1, 30f); // a load restarted the ticks below the last reading
            Assert.That(meter.Count, Is.EqualTo(0), "the old run's history is gone");
            // And it accumulates the new run cleanly.
            long ticks = 5;
            for (int frame = 1; frame <= 60; frame++)
                meter.Sample(ticks + frame / 2, 1.1 + frame / 60.0, 30f);
            Assert.That(meter.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(meter.RateOver(.5f), Is.EqualTo(30f).Within(4f));
            Assert.That(before, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void ResetStartsFromNothing()
        {
            var meter = RunOneSecond(30f);
            meter.Reset();
            Assert.That(meter.Count, Is.EqualTo(0));
            Assert.That(meter.RateOver(.5f), Is.EqualTo(0f));
        }

        // ---- Review (B408): the history's order, the live number, pauses and speed changes ----

        /// <summary>Display frames of exactly 1/64 s (exact in binary): every 0.25 s window is exactly 16 frames, and
        /// the windows end on the quarter seconds, where the runs below change speed or pause.</summary>
        private const double Frame = 1 / 64.0;

        /// <summary>A run of display frames as the HUD reads them: the counter, the clock and the pause state.</summary>
        private sealed class FeedRun
        {
            internal readonly TickMeter Meter = new();
            private long _ticks;
            private double _time, _carry;
            private bool _wasPaused;

            /// <summary>The reading at t = 0, where the first window opens; every later one comes on a frame.</summary>
            internal FeedRun() => FpsHud.Feed(Meter, 0, 0, false, TickMath.ExpectedRate(1f), ref _wasPaused);

            /// <summary>Feeds <paramref name="seconds"/> of frames with the counter advancing
            /// <paramref name="ticksPerSecond"/> (whole ticks per frame, as the real counter does) at the game's
            /// <paramref name="speed"/>, through the HUD's own reading path.</summary>
            internal void Run(double seconds, double ticksPerSecond, float speed = 1f, bool paused = false)
            {
                int frames = (int)Math.Round(seconds / Frame);
                float expected = TickMath.ExpectedRate(speed);
                for (int f = 0; f < frames; f++)
                {
                    _time += Frame;
                    _carry += ticksPerSecond * Frame;
                    long whole = (long)_carry;
                    _ticks += whole;
                    _carry -= whole;
                    FpsHud.Feed(Meter, _ticks, _time, paused, expected, ref _wasPaused);
                }
            }
        }

        private static bool IsGreen(Color32 c) => c.g > c.r;
        private static bool IsAmber(Color32 c) => c.r >= c.g && c.g > 180;
        private static bool IsRed(Color32 c) => c.r - c.g > 75;

        /// <summary>The plot's colours, oldest bar first, as the HUD draws them.</summary>
        private static Color32[] Colours(TickMeter meter) =>
            Enumerable.Range(0, meter.Count).Select(i => FpsHud.BarColorFor(meter, i)).ToArray();

        /// <summary>Windows <paramref name="from"/>..<paramref name="from"/>+<paramref name="count"/> of the plot all in
        /// the colour <paramref name="band"/> names (the message lists the ones that are not).</summary>
        private static void AssertColours(TickMeter meter, int from, int count, Func<Color32, bool> band, string because)
        {
            Color32[] colours = Colours(meter);
            Assert.That(colours.Length, Is.GreaterThanOrEqualTo(from + count), because + ": windows");
            Assert.That(string.Join(",", Enumerable.Range(from, count).Where(i => !band(colours[i]))), Is.Empty, because);
        }

        [Test]
        public void HistoryKeepsItsOrderPastTheWrap()
        {
            // 70 s of readings is 280 windows: by the end the 240-slot history has wrapped once. What is left is
            // the last 60 s: 80 windows at 30, 140 at 120, then 20 at 60 ticks/s.
            var run = new FeedRun();
            run.Run(30, 30);
            run.Run(35, 120);
            run.Run(5, 60);
            TickMeter meter = run.Meter;
            Assert.That(meter.Count, Is.EqualTo(TickMeter.Capacity));
            Assert.That(meter[0], Is.EqualTo(30f).Within(3f), "the oldest bar left is 30 ticks/s");
            Assert.That(meter[79], Is.EqualTo(30f).Within(3f));
            Assert.That(meter[80], Is.EqualTo(120f).Within(4f));
            Assert.That(meter[219], Is.EqualTo(120f).Within(4f));
            Assert.That(meter[220], Is.EqualTo(60f).Within(3f));
            Assert.That(meter[239], Is.EqualTo(60f).Within(3f), "the newest bar is 60 ticks/s");
            Assert.That(meter.RateOver(.5f), Is.EqualTo(60f).Within(3f), "the number reads the newest windows");
        }

        [Test]
        public void AStallShowsInTheNumberAtOnce()
        {
            // The number is the rate over the last half second, counted from the readings themselves: a frozen
            // counter shows in it at once, not a quarter second later when the open window closes.
            var run = new FeedRun();
            run.Run(1, 30);
            Assert.That(run.Meter.RateOver(.5f), Is.EqualTo(30f).Within(3f));
            run.Run(.125, 0); // the counter freezes for an eighth of a second
            Assert.That(run.Meter.RateOver(.5f), Is.InRange(19f, 26f), "the last 0.5 s holds 0.375 s of ticks");
            run.Run(.375, 0); // frozen for half a second in all
            Assert.That(run.Meter.RateOver(.5f), Is.LessThan(3f));
            run.Run(.125, 30); // and it picks up again
            Assert.That(run.Meter.RateOver(.5f), Is.InRange(4f, 11f));
            run.Run(.5, 30);
            Assert.That(run.Meter.RateOver(.5f), Is.EqualTo(30f).Within(3f));
        }

        [Test]
        public void APausedGameNeverReadsRed()
        {
            // FfxGame.RunningSpeed keeps the clock's speed while the game is paused, so the HUD itself tells the
            // meter that a paused game expects no ticks, and starts a fresh window at each pause and resume.
            var run = new FeedRun();
            run.Run(1, 30);
            AssertColours(run.Meter, 0, run.Meter.Count, IsGreen, "running at ×1");
            run.Run(1, 0, paused: true);
            AssertColours(run.Meter, 0, run.Meter.Count, IsGreen, "a pause is not a stall");
            Assert.That(run.Meter[run.Meter.Count - 1], Is.LessThan(3f), "and the paused bars are flat");
            run.Run(1, 30);
            AssertColours(run.Meter, 0, run.Meter.Count, IsGreen, "nor is a resume");
            Assert.That(run.Meter.RateOver(.5f), Is.EqualTo(30f).Within(3f));
        }

        [Test]
        public void AStallWhileRunningReadsRed()
        {
            // The game not paused but its counter frozen is a stall, which the pause rule must not hide.
            var run = new FeedRun();
            run.Run(1, 30);
            run.Run(.6, 0);
            AssertColours(run.Meter, run.Meter.Count - 1, 1, IsRed, "the newest bar is a stalled one");
            AssertColours(run.Meter, 0, 1, IsGreen, "the older ones keep their colour");
            Assert.That(run.Meter.RateOver(.5f), Is.LessThan(3f));
        }

        [Test]
        public void ASpeedChangeKeepsTheOldBarsColour()
        {
            // Each window is judged against the speed it ran at: speeding up to ×2 must not turn the ×1 bars
            // (30 ticks/s) amber, and a ×2 that only manages 60% of its rate must read amber.
            var run = new FeedRun();
            run.Run(1, 30);
            run.Run(.5, 60, speed: 2f);
            run.Run(.5, 36, speed: 2f);
            Assert.That(run.Meter.Count, Is.EqualTo(8));
            AssertColours(run.Meter, 0, 4, IsGreen, "the ×1 windows");
            AssertColours(run.Meter, 4, 2, IsGreen, "×2 on the rate");
            AssertColours(run.Meter, 6, 2, IsAmber, "×2 at 36 ticks/s");
        }

        [Test]
        public void ASpeedChangeInsideAWindowIsNotAStall()
        {
            // ×1 to ×2 in the middle of a window: that one window averages 44 ticks/s. Against the faster speed
            // it would read amber for a quarter second, though nothing stalled.
            var run = new FeedRun();
            run.Run(.875, 30);
            run.Run(.125, 60, speed: 2f);
            Assert.That(run.Meter.Count, Is.EqualTo(4));
            Assert.That(run.Meter[3], Is.EqualTo(44f).Within(2f));
            AssertColours(run.Meter, 0, 4, IsGreen, "no window stalled");
        }

        // ---- TickMath ----

        [TestCase(1f, 30f)]
        [TestCase(2f, 60f)]
        [TestCase(4f, 120f)]
        [TestCase(0f, 0f)]
        public void ExpectedRateIsThirtyPerSpeed(float runningSpeed, float expected)
        {
            Assert.That(TickMath.ExpectedRate(runningSpeed), Is.EqualTo(expected).Within(.01f));
        }

        [TestCase(30f, 30f, 'g')]
        [TestCase(60f, 30f, 'g')] // above expected is fine too
        [TestCase(22f, 30f, 'a')] // ~73%: amber
        [TestCase(10f, 30f, 'r')] // ~33%: red
        public void TickBarsColourAgainstTheExpectedRate(float rate, float expected, char band)
        {
            Color32 color = TickMath.BarColor(rate, expected);
            if (band == 'g') Assert.That(color.g, Is.GreaterThan(color.r));
            else if (band == 'a') Assert.That(color.r, Is.GreaterThanOrEqualTo(color.g).And.GreaterThan(180));
            else Assert.That(color.r - color.g, Is.GreaterThan(75));
        }

        [Test]
        public void AStoppedSpeedNeverReadsRed()
        {
            Color32 color = TickMath.BarColor(0f, 0f);
            Assert.That(color.g, Is.GreaterThan(color.r), "a pause implies no stall");
        }

        // ---- The card's choices ----

        [Test]
        public void TabsSwitchAndRemember()
        {
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Fps));
            FpsHud.SelectTab(FpsHud.HudTab.Ticks);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Ticks));
            FpsHud.SelectTab(FpsHud.HudTab.Ticks); // same tab: no change
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Ticks));
        }

        [Test]
        public void PlotClickSwapsTheActiveTabsView()
        {
            FpsHud.SwapView();
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Time));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Rate), "only the active tab swaps");
            FpsHud.SelectTab(FpsHud.HudTab.Ticks);
            FpsHud.SwapView();
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Time));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Time), "the other tab keeps its own choice");
            FpsHud.SwapView();
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Rate));
        }

        // ---- Cached text ----

        [TestCase(69, "6.9")]
        [TestCase(333, "33.3")]
        [TestCase(0, "0.0")]
        [TestCase(-5, "0.0")]
        [TestCase(1000, "99.9")]
        public void MsTextIsClampedAndReusesTheSameString(int tenths, string expected)
        {
            string text = FpsHud.MsText(tenths);
            Assert.That(text, Is.EqualTo(expected));
            Assert.That(FpsHud.MsText(tenths), Is.SameAs(text));
        }

        [TestCase(30f, 33)]
        [TestCase(60f, 17)]
        [TestCase(120f, 8)]
        [TestCase(0f, 99)]
        [TestCase(.02f, 99)]
        public void TickTimeIsWholeMsPerTick(float ticksPerSecond, int expected)
        {
            Assert.That(FpsHud.TickMsKey(ticksPerSecond), Is.EqualTo(expected));
        }

        [Test]
        public void UnitLabelsFollowTheFourViews()
        {
            Assert.AreEqual("FPS", FpsHud.UnitFps);
            Assert.AreEqual("MS", FpsHud.UnitMs);
            Assert.AreEqual("TK/S", FpsHud.UnitTicks);
            Assert.AreEqual("MS/TK", FpsHud.UnitMsPerTick);
        }

        // ---- The card's clicks never reach the game or click-to-move ----

        [Test]
        public void HiddenCardClaimsNoPress()
        {
            Assert.That(FpsHud.IsShowing, Is.False);
            Assert.That(FpsHud.ClaimsPress(new Vector2(20, 700)), Is.False);
        }
    }
}
