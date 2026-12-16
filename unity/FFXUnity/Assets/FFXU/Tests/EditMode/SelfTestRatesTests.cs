// FFXU (lane B467, selftest-rates): the rates line of a failing check, and when it is written.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class SelfTestRatesTests
    {
        private const string Prefix = "ffx selftest rates: ";

        // The meter is the process's one shared static here: every test starts without readings and leaves none.
        [SetUp]
        public void Clean() => SelfTestRates.ResetForTests();

        [TearDown]
        public void Restore() => SelfTestRates.ResetForTests();

        // ---- the line for given readings ----

        [Test]
        public void TheLineNamesTheRecentRatesAndTheWholeRun()
        {
            var meter = new RateMeter();
            long frames = 3;
            long updates = 0;
            meter.Start(100.0, frames, updates); // the player's clock began before the check did
            for (int second = 1; second <= 20; second++)
            {
                frames += 60;
                updates += 30;
                meter.Sample(100.0 + second, frames, updates);
            }
            // Then the box gets busy: 13 frames and 14 updates in ten seconds (the B456 review's ~1.3 fps).
            int[] slowFrames = { 1, 1, 2, 1, 1, 2, 1, 1, 2, 1 };
            int[] slowUpdates = { 1, 2, 1, 1, 2, 1, 2, 1, 2, 1 };
            for (int second = 0; second < slowFrames.Length; second++)
            {
                frames += slowFrames[second];
                updates += slowUpdates[second];
                meter.Sample(120.0 + second + 1, frames, updates);
            }

            string line = meter.Line(130.0, frames, updates);

            Assert.That(line, Is.EqualTo(Prefix
                + "updates/s 1.4, fps 1.3, over the last 10.0 s (and since start: updates/s 20.5, fps 40.4 over 30.0 s)"));
        }

        [Test]
        public void AShortRunMeasuresWhatItHas()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 0);
            meter.Sample(1.0, 40, 20);
            meter.Sample(2.0, 80, 40);

            Assert.That(meter.Line(2.5, 95, 47), Is.EqualTo(Prefix
                + "updates/s 18.8, fps 38.0, over the last 2.5 s (and since start: updates/s 18.8, fps 38.0 over 2.5 s)"),
                "under ten seconds old, the recent window is the whole run, and the line says how long that is");
        }

        [Test]
        public void ARunThatEndsInItsFirstSecondNamesThatSecond()
        {
            var meter = new RateMeter();
            meter.Start(5.25, 10, 0);

            Assert.That(meter.Line(5.75, 28, 3), Is.EqualTo(Prefix
                + "updates/s 6.0, fps 36.0, over the last 0.5 s (and since start: updates/s 6.0, fps 36.0 over 0.5 s)"),
                "no reading but the first: the line still says over how long it measured");
        }

        [Test]
        public void WithoutReadingsTheLineSaysSo()
        {
            Assert.That(SelfTestRates.FailingLine(12.0, 300, 150),
                Is.EqualTo(Prefix + "not measured (this run kept no readings)"));
        }

        [Test]
        public void TheLineKeepsItsDecimalPointWhateverTheCulture()
        {
            CultureInfo culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");

                Assert.That(SelfTestRates.Text(new RateMeter.Rates(10.2, 1.466, 1.3), new RateMeter.Rates(30.0, 20.466, 40.433)),
                    Is.EqualTo("updates/s 1.5, fps 1.3, over the last 10.2 s (and since start: updates/s 20.5, fps 40.4 over 30.0 s)"));
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
        }

        // ---- the readings ----

        [Test]
        public void ReadingsAreTakenOnceASecondAtMost()
        {
            var meter = new RateMeter();
            Assert.That(meter.Sample(0.5, 1, 0), Is.False, "nothing runs before the meter starts");

            meter.Start(10.0, 0, 0);
            Assert.That(meter.Count, Is.EqualTo(1), "the start is the first reading");
            Assert.That(meter.Sample(10.5, 30, 15), Is.False);
            Assert.That(meter.Sample(10.999, 59, 29), Is.False);
            Assert.That(meter.Count, Is.EqualTo(1));
            Assert.That(meter.Sample(11.0, 60, 30), Is.True);
            Assert.That(meter.Count, Is.EqualTo(2));
        }

        [Test]
        public void TenSecondsOfReadingsStayWithinReach()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 0);
            long frames = 0, updates = 0;
            double now = 0;
            for (int step = 0; step < 960; step++) // four minutes at 60 fps, a reading whenever the meter takes one
            {
                now += 0.25;
                frames += 15;
                updates += 7;
                meter.Sample(now, frames, updates);
                if (now < 10.0) continue;

                RateMeter.Rates recent = meter.Recent(now, frames, updates);

                Assert.That(recent.Seconds, Is.GreaterThanOrEqualTo(RateMeter.Window).And.LessThan(RateMeter.Window + 1.0), $"at {now}");
                Assert.That(recent.FramesPerSecond, Is.EqualTo(60.0).Within(1e-6), $"at {now}");
                Assert.That(recent.UpdatesPerSecond, Is.EqualTo(28.0).Within(1e-6), $"at {now}");
            }
        }

        [Test]
        public void AGameUpdateNumberThatBeginsAgainIsNoNegativeRate()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 900); // the check began when the game had run 900 updates
            meter.Sample(1.0, 60, 930);
            meter.Sample(2.0, 120, 5); // a load: the game's update number began again

            RateMeter.Rates whole = meter.SinceStart(3.0, 180, 20);

            Assert.That(whole.UpdatesPerSecond, Is.EqualTo(50.0 / 3.0).Within(1e-9), "30 before the load, 20 after it");
            Assert.That(meter.Recent(3.0, 180, 20).UpdatesPerSecond, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void ALoadBetweenTwoReadingsIsNoNegativeRateEither()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 900);
            meter.Sample(1.0, 60, 930);

            RateMeter.Rates whole = meter.SinceStart(2.0, 120, 25); // the number began again inside the last second

            Assert.That(whole.UpdatesPerSecond, Is.EqualTo(27.5).Within(1e-9), "what the counters did: 30, then 25");
        }

        // ---- when the line is written ----

        [Test]
        public void AFailingRunLogsOneLineThatIsNoVerdict()
        {
            SelfTestRates.Start(0, 0, 0);
            SelfTestRates.Sample(1.0, 40, 20);
            SelfTestRates.Sample(2.0, 80, 40);
            var lines = new List<string>();
            Application.LogCallback onLog = (message, stack, type) => lines.Add(message);
            Application.logMessageReceived += onLog;
            try
            {
                SelfTestRates.LogFailingRun(2.5, 95, 47);
                SelfTestRates.LogFailingRun(3.0, 110, 55); // a second failing quit (a fallback's) does not repeat it
            }
            finally { Application.logMessageReceived -= onLog; }

            string[] ours = lines.FindAll(line => line.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
            Assert.That(ours, Has.Length.EqualTo(1));
            Assert.That(ours[0], Is.EqualTo(Prefix
                + "updates/s 18.8, fps 38.0, over the last 2.5 s (and since start: updates/s 18.8, fps 38.0 over 2.5 s)"));
            Assert.That(ours[0].StartsWith("ffx selftest: ", StringComparison.Ordinal), Is.False,
                "the release and sweep tools grep `ffx selftest: ` for PASS and FAIL verdicts");
            Assert.That(MovieView.IsFailVerdict(ours[0]), Is.False, "the line is information, not a verdict");
        }

        [Test]
        public void OnlyACheckKeepsReadings()
        {
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest-cutscene-skip", "--devsave=72" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest-firstrun" }), Is.True,
                "the one self-test that drives the real setup flow");
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--bench-log=bench.log" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--shot=shot.png" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(Array.Empty<string>()), Is.False, "a player's own launch measures nothing");
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--look=classic", "--language=en" }), Is.False);
        }
    }
}
