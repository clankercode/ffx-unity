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
                meter.Sample(ticks, time);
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
                meter.Sample(stuck, 1.0 + frame / 60.0);
            Assert.That(meter.RateOver(.5f), Is.LessThan(5f), "the frozen counter rates ~0");
            Assert.That(TickMath.BarColor(meter.RateOver(.5f), 30f).r,
                Is.GreaterThan(TickMath.BarColor(meter.RateOver(.5f), 30f).g), "a stall reads red");
        }

        [Test]
        public void ACounterResetOnLoadClearsTheHistory()
        {
            var meter = RunOneSecond(30f);
            int before = meter.Count;
            meter.Sample(5, 1.1); // a load restarted the ticks below the last reading
            Assert.That(meter.Count, Is.EqualTo(0), "the old run's history is gone");
            // And it accumulates the new run cleanly.
            long ticks = 5;
            for (int frame = 1; frame <= 60; frame++)
                meter.Sample(ticks + frame / 2, 1.1 + frame / 60.0);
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
