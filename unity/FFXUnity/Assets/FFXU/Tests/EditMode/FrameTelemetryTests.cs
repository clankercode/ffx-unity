// FFXU (lane B433, frame-telemetry): EditMode tests for rings, percentiles, missed-deadline rules, CSV export,
// zero-allocation telemetry-off path, native struct layout, and bug-report game-thread summary.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class FrameTelemetryTests
    {
        private string _root = "";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-frame-telemetry-" + Guid.NewGuid().ToString("N"));
            TelemetryProbe.Active = false;
            TelemetryProbe.ResetFrame();
        }

        [TearDown]
        public void TearDown()
        {
            TelemetryProbe.Active = false;
            TelemetryProbe.ResetFrame();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void NativeRowLayoutMatches80Bytes()
        {
            Assert.That(Marshal.SizeOf<HostTelemetryRow>(), Is.EqualTo(80));
        }

        [Test]
        public void DisplayRingWrapsAt600AndCopiesChronologicalWindow()
        {
            var ring = new DisplayFrameRing(DisplayFrameRing.DefaultCapacity);
            Assert.That(ring.Capacity, Is.EqualTo(600));
            // Push 750 frames spaced 10 ms apart (t = 0.01 .. 7.50 s), wrapping past 600.
            for (int i = 1; i <= 750; i++)
            {
                ring.Add(new DisplayFrameSample(
                    time: i * 0.01,
                    frameNumber: i,
                    gapMs: 10f,
                    mainWorkMs: 2f + (i % 5),
                    renderThreadMs: 0.8f,
                    gpuMs: 1.5f,
                    gameHostMs: 0.2f,
                    worldMs: 0.7f,
                    effectsMs: 0.4f,
                    poseClothMs: 0.3f,
                    camerasMs: 0.05f,
                    uiMs: 0.15f,
                    modsMs: 0.05f,
                    renderRecordMs: 0.1f,
                    otherMs: 0.05f,
                    waitsMs: 7.5f));
            }
            Assert.That(ring.Count, Is.EqualTo(600));
            Assert.That(ring[0].FrameNumber, Is.EqualTo(151));
            Assert.That(ring[599].FrameNumber, Is.EqualTo(750));

            var dst = new DisplayFrameSample[600];
            int n = ring.CopyWindow(nowSeconds: 7.50, windowSeconds: 2.0, dst);
            // [5.50, 7.50] at 0.01 s step => 201 samples (frames 550..750).
            Assert.That(n, Is.EqualTo(201));
            Assert.That(dst[0].FrameNumber, Is.EqualTo(550));
            Assert.That(dst[n - 1].FrameNumber, Is.EqualTo(750));
        }

        [Test]
        public void GameUpdateRingWrapsAndFiltersWindow()
        {
            var ring = new GameUpdateRing(capacity: 32);
            for (ulong i = 1; i <= 50; i++)
            {
                ring.Add(new GameUpdateSample(
                    seq: i,
                    time: i * 0.033,
                    wallNs: i * 33_000_000,
                    frameMs: 20f + (i % 20),
                    boundaryMs: 0.3f,
                    updateMs: 12f,
                    gameRenderMs: 7f,
                    flipMs: 0.02f,
                    sleepMs: 10f,
                    ticks: 1,
                    speed: 1f,
                    speedUpYes: 1,
                    speedUpNo: 0,
                    paused: false,
                    speedUpRefused: false));
            }
            Assert.That(ring.Count, Is.EqualTo(32));
            Assert.That(ring[0].Seq, Is.EqualTo(19UL));
            Assert.That(ring[31].Seq, Is.EqualTo(50UL));

            var dst = new GameUpdateSample[32];
            int n = ring.CopyWindow(nowSeconds: 50 * 0.033, windowSeconds: 0.5, dst);
            Assert.That(n, Is.GreaterThanOrEqualTo(15));
            Assert.That(dst[n - 1].Seq, Is.EqualTo(50UL));
            Assert.That(dst[0].Time, Is.GreaterThanOrEqualTo(50 * 0.033 - 0.5 - 1e-4));
        }

        [Test]
        public void PercentilesComputeExactMeanP50P95P99Max()
        {
            var scratch = new float[100];
            for (int i = 0; i < 100; i++) scratch[i] = 100 - i; // unsorted 100..1
            var stats = TelemetryMath.ComputeStats(scratch, 100, last: 42f);
            Assert.That(stats.Available, Is.True);
            Assert.That(stats.Samples, Is.EqualTo(100));
            Assert.That(stats.Last, Is.EqualTo(42f));
            Assert.That(stats.Mean, Is.EqualTo(50.5f).Within(1e-3f));
            Assert.That(stats.P50, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(stats.P95, Is.EqualTo(95f).Within(1e-3f));
            Assert.That(stats.P99, Is.EqualTo(99f).Within(1e-3f));
            Assert.That(stats.Max, Is.EqualTo(100f).Within(1e-3f));

            Assert.That(TelemetryMath.ComputeStats(scratch, 0, 0f).Available, Is.False);
        }

        [TestCase(1f, 33.3333f)]
        [TestCase(2f, 16.6667f)]
        [TestCase(4f, 8.3333f)]
        public void MissedDeadlineRuleScalesWithGameSpeed(float speed, float expectedDeadline)
        {
            Assert.That(TelemetryMath.DeadlineMs(speed), Is.EqualTo(expectedDeadline).Within(0.01f));
            Assert.That(TelemetryMath.IsMissedDeadline(expectedDeadline - 0.5f, speed, paused: false), Is.False,
                "under deadline is not missed");
            Assert.That(TelemetryMath.IsMissedDeadline(expectedDeadline + 0.5f, speed, paused: false), Is.True,
                "over deadline is missed");
            Assert.That(TelemetryMath.IsMissedDeadline(expectedDeadline + 20f, speed, paused: true), Is.False,
                "paused frames never count as missed deadlines");
        }

        [Test]
        public void VerdictFormatsExpectedSummaryLine()
        {
            var display = new[]
            {
                new DisplayFrameSample(1.0, 1, gapMs: 6.944f, mainWorkMs: 4.0f, renderThreadMs: 0.7f, gpuMs: 1.8f,
                    0.2f, 1.0f, 0.5f, 0.6f, 0.1f, 0.3f, 0.1f, 1.0f, 0.2f, 2.944f),
                new DisplayFrameSample(1.5, 2, gapMs: 6.944f, mainWorkMs: 4.2f, renderThreadMs: 0.8f, gpuMs: 1.9f,
                    0.2f, 1.1f, 0.5f, 0.6f, 0.1f, 0.3f, 0.1f, 1.1f, 0.2f, 2.744f),
            };
            var game = new[]
            {
                new GameUpdateSample(1, 0.5, 500_000_000, frameMs: 25f, boundaryMs: 0.3f, updateMs: 14f, gameRenderMs: 10f, flipMs: 0.01f, sleepMs: 8.3f, ticks: 1, speed: 1f, 1, 0, false, false),
                new GameUpdateSample(2, 1.0, 1_000_000_000, frameMs: 36f, boundaryMs: 0.3f, updateMs: 20f, gameRenderMs: 15f, flipMs: 0.01f, sleepMs: 0f, ticks: 1, speed: 1f, 0, 1, false, true),
                new GameUpdateSample(3, 1.5, 1_500_000_000, frameMs: 26f, boundaryMs: 0.3f, updateMs: 15f, gameRenderMs: 10f, flipMs: 0.01f, sleepMs: 7.3f, ticks: 1, speed: 1f, 1, 0, false, false),
            };
            var verdict = TelemetryMath.SummarizeVerdict(tickMeterRate: 29.8f, runningSpeed: 1f, display, display.Length, game, game.Length);
            Assert.That(verdict.HasNativeGameData, Is.True);
            Assert.That(verdict.TicksPerSecond, Is.EqualTo(29.8f).Within(0.01f));
            Assert.That(verdict.ExpectedTicksPerSecond, Is.EqualTo(30f).Within(0.01f));
            Assert.That(verdict.GameThreadBusyPercent, Is.GreaterThan(80f).And.LessThan(90f));
            Assert.That(verdict.MissedDeadlinesPerSecond, Is.GreaterThan(0.5f));
            Assert.That(verdict.DisplayFps, Is.EqualTo(144f).Within(1f));
            Assert.That(verdict.MainWorkMeanMs, Is.EqualTo(4.1f).Within(0.01f));
            string line = verdict.FormatLine();
            Assert.That(line, Does.Contain("game ticks/s 29.8 (expected 30 at ×1)"));
            Assert.That(line, Does.Contain("game-thread busy"));
            Assert.That(line, Does.Contain("missed deadlines"));
            Assert.That(line, Does.Contain("display 144 fps"));
            Assert.That(line, Does.Contain("main work 4.10 ms"));
        }

        [Test]
        public void CsvExportWritesDisplayGameAndModRowsWithConsistentColumns()
        {
            var display = new[]
            {
                new DisplayFrameSample(1.25, 10, gapMs: 16.67f, mainWorkMs: 3.5f, renderThreadMs: 0.9f, gpuMs: 1.7f,
                    0.2f, 0.8f, 0.4f, 0.5f, 0.1f, 0.3f, 0.2f, 0.9f, 0.1f, 13.17f),
            };
            var game = new[]
            {
                new GameUpdateSample(7, 1.24, 1_240_000_000, frameMs: 35.5f, boundaryMs: 0.4f, updateMs: 18.0f, gameRenderMs: 17.0f, flipMs: 0.02f, sleepMs: 0.1f, ticks: 2, speed: 1f, 1, 0, false, false),
            };
            var mods = new[]
            {
                new ModCsvRow(1.25, 10, "encounters", 0.18f),
            };
            Directory.CreateDirectory(_root);
            string path = Path.Combine(_root, "telemetry.csv");
            int written = TelemetryCsv.WriteFile(path, display, display.Length, game, game.Length, mods, mods.Length);
            Assert.That(written, Is.EqualTo(3));
            string[] lines = File.ReadAllLines(path);
            Assert.That(lines.Length, Is.EqualTo(4), "header + 3 rows");
            int headerCols = lines[0].Split(',').Length;
            for (int i = 1; i < lines.Length; i++)
                Assert.That(lines[i].Split(',').Length, Is.EqualTo(headerCols), $"row {i} column count matches header");
            Assert.That(lines[1], Does.StartWith("display,1.2500,10,"));
            Assert.That(lines[2], Does.StartWith("game,1.2400,7,"));
            Assert.That(lines[2], Does.Contain(",1,")); // missed_deadline = 1 for 35.5 ms at x1
            Assert.That(lines[3], Does.StartWith("mod,1.2500,10,"));
            Assert.That(lines[3], Does.EndWith(",encounters,0.180"));
        }

        [Test]
        public void TelemetryOffRecordsNothingAndAllocatesZeroBytes()
        {
            TelemetryProbe.Active = false;
            TelemetryProbe.ResetFrame();
            // Warm up once before measuring.
            long s0 = TelemetryProbe.Begin();
            TelemetryProbe.End(TelemetryPart.World, s0);
            TelemetryProbe.AddTicks(TelemetryPart.Effects, 5000);
            TelemetryProbe.ReportMod("encounters", "Encounters", 5000);

            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 200; i++)
                {
                    long s = TelemetryProbe.Begin();
                    TelemetryProbe.End(TelemetryPart.GameHost, s);
                    TelemetryProbe.AddTicks(TelemetryPart.Mods, 1234);
                    TelemetryProbe.ReportMod("encounters", "Encounters", 1234);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0L), "telemetry off must allocate 0 B/frame");
            Assert.That(TelemetryProbe.ReadPartMs(TelemetryPart.GameHost), Is.EqualTo(0f));
            Assert.That(TelemetryProbe.ReadPartMs(TelemetryPart.Mods), Is.EqualTo(0f));
            Assert.That(TelemetryProbe.ModCount, Is.EqualTo(0));
        }

        [Test]
        public void BugReportIncludesGameThreadBlockBesideFrameTimes()
        {
            var game = new[]
            {
                new GameUpdateSample(1, 0.5, 500_000_000, frameMs: 22.0f, boundaryMs: 0.3f, updateMs: 13.0f, gameRenderMs: 8.5f, flipMs: 0.01f, sleepMs: 11.3f, ticks: 1, speed: 1f, 1, 0, false, false),
                new GameUpdateSample(2, 1.0, 1_000_000_000, frameMs: 36.0f, boundaryMs: 0.4f, updateMs: 21.0f, gameRenderMs: 14.5f, flipMs: 0.02f, sleepMs: 0.0f, ticks: 2, speed: 1f, 1, 0, false, false),
            };
            var gt = GameThreadSnapshot.FromWindow(spanSeconds: 1.0, tickMeterRate: 29.9f, runningSpeed: 1f, game, game.Length);
            var sb = new StringBuilder();
            gt.AppendMarkdown(sb);
            string md = sb.ToString();
            Assert.That(md, Does.Contain("29.9 ticks/s"));
            Assert.That(md, Does.Contain("expected 30"));
            Assert.That(md, Does.Contain("Game frame"));
            Assert.That(md, Does.Contain("updateFFX"));
            Assert.That(md, Does.Contain("Game render"));
            Assert.That(md, Does.Contain("Missed deadlines: 1"));

            using var sw = new StringWriter(CultureInfo.InvariantCulture);
            gt.WriteSnapshotSection(sw);
            Assert.That(sw.ToString(), Does.Contain("== GameThread =="));

            // Full BugReportFiles.Write places ## Game thread right beside ## Frame times.
            var frameRing = new FrameTimeRing(16);
            frameRing.Add(1.0, gapMs: 16.67f, mainWorkMs: 3.1f, renderMs: 0.7f, gpuMs: 1.5f);
            var d = new BugReportData
            {
                Time = new DateTime(2026, 12, 16, 10, 0, 0),
                Text = "Feels slightly slow at 1x.",
                Build = "test",
                Look = "Remastered",
                Level = "/map/bsil/bsil00/",
                FrameTimes = frameRing.Capture(1.0),
                GameThread = gt,
            };
            string folder = BugReportFiles.NewFolder(_root, d.Time, d.Level);
            Assert.That(BugReportFiles.Write(folder, d, new List<(string, string)>(), null, null, null), Is.Null);
            string reportMd = File.ReadAllText(Path.Combine(folder, BugReportFiles.MarkdownFile));
            int ftIdx = reportMd.IndexOf("## Frame times", StringComparison.Ordinal);
            int gtIdx = reportMd.IndexOf("## Game thread", StringComparison.Ordinal);
            Assert.That(ftIdx, Is.GreaterThan(0));
            Assert.That(gtIdx, Is.GreaterThan(ftIdx), "## Game thread follows ## Frame times");
            string snapTxt = File.ReadAllText(Path.Combine(folder, BugReportFiles.SnapshotFile));
            Assert.That(snapTxt, Does.Contain("== FrameTimes =="));
            Assert.That(snapTxt, Does.Contain("== GameThread =="));
        }

        [Test]
        public void ModTimingRingTracksPerModStatsWithZeroAllocationsAfterWarmup()
        {
            var ring = new ModTimingRing();
            var scratch = new float[ModTimingRing.Capacity];
            ring.Record("encounters", "Encounters", 1.0, 1, 0.25f);
            ring.Record("boss-bars", "Boss Bars", 1.0, 1, 0.50f);
            for (int i = 2; i <= 20; i++)
            {
                ring.Record("encounters", "Encounters", 1.0 + i * 0.01, i, 0.1f * i);
                ring.Record("boss-bars", "Boss Bars", 1.0 + i * 0.01, i, 0.05f * i);
            }
            Assert.That(ring.ModCount, Is.EqualTo(2));
            var s0 = ring.ComputeStats(0, 1.25, 2.0, scratch);
            var s1 = ring.ComputeStats(1, 1.25, 2.0, scratch);
            Assert.That(s0.Samples, Is.EqualTo(20));
            Assert.That(s0.Max, Is.EqualTo(2.0f).Within(1e-3f));
            Assert.That(s1.Max, Is.EqualTo(1.0f).Within(1e-3f));

            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++)
                {
                    ring.Record("encounters", "Encounters", 2.0 + i * 0.01, 100 + i, 0.3f);
                    ring.ComputeStats(0, 2.6, 2.0, scratch);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0L));
        }

        [Test]
        public void BarPickingMapsPointerCoordinatesAndClampsEdges()
        {
            Assert.That(FrameTelemetryView.PickBarIndex(0f, 600f, 0), Is.EqualTo(-1));
            Assert.That(FrameTelemetryView.PickBarIndex(0f, 0f, 10), Is.EqualTo(-1));
            Assert.That(FrameTelemetryView.PickBarIndex(float.NaN, 600f, 10), Is.EqualTo(-1));
            Assert.That(FrameTelemetryView.PickBarIndex(0f, 600f, 100), Is.EqualTo(0));
            Assert.That(FrameTelemetryView.PickBarIndex(300f, 600f, 100), Is.EqualTo(50));
            Assert.That(FrameTelemetryView.PickBarIndex(599.9f, 600f, 100), Is.EqualTo(99));
            Assert.That(FrameTelemetryView.PickBarIndex(-20f, 600f, 100), Is.EqualTo(0));
            Assert.That(FrameTelemetryView.PickBarIndex(800f, 600f, 100), Is.EqualTo(99));
        }

        [Test]
        public void WindowOptionsAndUserSettingsPositionPersistRoundTrip()
        {
            Assert.That(FrameTelemetryView.WindowOptions, Is.EqualTo(new[] { 0.5, 2.0, 10.0 }));
            Directory.CreateDirectory(_root);
            var saved = new UserSettings { TelemetryPanelX = 240f, TelemetryPanelY = 96f };
            saved.Save(_root);
            var loaded = UserSettings.Load(_root);
            Assert.That(loaded.TelemetryPanelX, Is.EqualTo(240f).Within(1e-3f));
            Assert.That(loaded.TelemetryPanelY, Is.EqualTo(96f).Within(1e-3f));
        }

        [Test]
        public void FrameTelemetryViewTogglePauseWindowAndBothLooksWork()
        {
            var go = new UnityEngine.GameObject("TelemetryViewTest");
            try
            {
                var view = go.AddComponent<FrameTelemetryView>();
                Assert.That(view.IsShowing, Is.False);
                Assert.That(view.WindowIndex, Is.EqualTo(1));
                Assert.That(view.WindowSeconds, Is.EqualTo(2.0));

                view.SetVisible(true);
                Assert.That(view.IsShowing, Is.True);
                Assert.That(view.CardRoot, Is.Not.Null);

                view.SetWindowIndex(0);
                Assert.That(view.WindowSeconds, Is.EqualTo(0.5));
                view.SetWindowIndex(2);
                Assert.That(view.WindowSeconds, Is.EqualTo(10.0));

                view.SetPaused(true);
                Assert.That(view.IsPaused, Is.True);
                view.SetPaused(false);
                Assert.That(view.IsPaused, Is.False);

                view.ApplyLook(classic: true);
                view.ApplyLook(classic: false);

                view.SetVisible(false);
                Assert.That(view.IsShowing, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ModalSuppressionHidesCardAndDropsFocusWithoutClosingPanel()
        {
            Assert.That(FrameTelemetryView.ShouldSuppressForModal(bugReportsActive: true, pauseBlocking: false), Is.True);
            Assert.That(FrameTelemetryView.ShouldSuppressForModal(bugReportsActive: false, pauseBlocking: true), Is.True);
            Assert.That(FrameTelemetryView.ShouldSuppressForModal(bugReportsActive: false, pauseBlocking: false), Is.False);

            var go = new UnityEngine.GameObject("TelemetryModalTest");
            FrameTelemetryView? view = null;
            try
            {
                view = go.AddComponent<FrameTelemetryView>();
                view.SetVisible(true);
                Assert.That(view.CardRoot!.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));

                view.SyncModalSuppression(true);
                Assert.That(view.IsShowing, Is.True, "panel stays logically open while modal is up");
                Assert.That(view.IsSuppressedByModal, Is.True);
                Assert.That(view.CardRoot.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                    "card must hide so it never paints over or intercepts clicks on Bug Report / Esc menus");

                view.SyncModalSuppression(false);
                Assert.That(view.IsSuppressedByModal, Is.False);
                Assert.That(view.CardRoot.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
            }
            finally
            {
                if (view != null) view.SetVisible(false);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ShowingPanelBeforeCollectorInstallStillAcquiresCollector()
        {
            var go = new UnityEngine.GameObject("TelemetryOrderTest");
            FrameTelemetryView? view = null;
            try
            {
                view = go.AddComponent<FrameTelemetryView>();
                // Simulate FrameTelemetryView.Install running before FrameTelemetryCollector.Install.
                view.SetVisible(true);
                var collector = go.AddComponent<FrameTelemetryCollector>();
                view.EnsureCollectorAcquired();
                Assert.That(collector.IsActive, Is.True, "collector must be acquired even if created after SetVisible(true)");
                view.SetVisible(false);
                Assert.That(collector.IsActive, Is.False);
            }
            finally
            {
                if (view != null) view.SetVisible(false);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void InactiveBugReportGameThreadDoesNotClaimZeroTicksPerSecond()
        {
            var gt = GameThreadSnapshot.FromWindow(
                spanSeconds: 10.0, tickMeterRate: 0f, runningSpeed: 1f,
                Array.Empty<GameUpdateSample>(), 0);
            var sb = new StringBuilder();
            gt.AppendMarkdown(sb);
            string md = sb.ToString();
            Assert.That(md, Does.Not.Contain("0.0 ticks/s"), "inactive telemetry must not report a fake 0.0 ticks/s");
            Assert.That(md, Does.Contain("not sampled"));
            Assert.That(md, Does.Contain("expected 30"));

            using var sw = new StringWriter(CultureInfo.InvariantCulture);
            gt.WriteSnapshotSection(sw);
            string snap = sw.ToString();
            Assert.That(snap, Does.Not.Contain("0.0 ticks/s"));
            Assert.That(snap, Does.Contain("not sampled"));
        }

        [Test]
        public void CsvPathResolutionSandboxesRelativeAndPanelPaths()
        {
            string baseDir = Path.Combine(_root, "telemetry");
            Assert.That(TelemetryCsv.TryResolveCsvPath("telemetry_ok.csv", baseDir, allowAbsolute: false, out string ok), Is.True);
            Assert.That(Paths.IsInside(ok, baseDir), Is.True);

            Assert.That(TelemetryCsv.TryResolveCsvPath("../escape.csv", baseDir, allowAbsolute: false, out _), Is.False,
                "parent traversal must be refused");
            Assert.That(TelemetryCsv.TryResolveCsvPath("../../escape.csv", baseDir, allowAbsolute: true, out _), Is.False,
                "relative parent traversal must be refused even when absolute CLI paths are allowed");
            Assert.That(TelemetryCsv.TryResolveCsvPath("/tmp/outside.csv", baseDir, allowAbsolute: false, out _), Is.False,
                "absolute paths must be refused for UI/panel exports");
            Assert.That(TelemetryCsv.TryResolveCsvPath("/tmp/cli-explicit.csv", baseDir, allowAbsolute: true, out string cli), Is.True);
            Assert.That(cli, Is.EqualTo(Path.GetFullPath("/tmp/cli-explicit.csv")));
        }

        [Test]
        public void PlayerLoopHasNoTelemetryHooksWhenClosedAndCleansUpOnRelease()
        {
            var go = new UnityEngine.GameObject("TelemetryLoopTest");
            var owner = new object();
            FrameTelemetryCollector? collector = null;
            try
            {
                Assert.That(FrameTelemetryCollector.HasLoopHooks(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()), Is.False,
                    "no FrameTelemetryLoop hooks before activation");
                collector = go.AddComponent<FrameTelemetryCollector>();
                Assert.That(FrameTelemetryCollector.HasLoopHooks(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()), Is.False,
                    "adding inactive collector must not splice PlayerLoop");

                collector.Acquire(owner);
                Assert.That(collector.IsActive, Is.True);
                Assert.That(FrameTelemetryCollector.HasLoopHooks(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()), Is.True,
                    "active collector splices PlayerLoop brackets");

                collector.Release(owner);
                Assert.That(collector.IsActive, Is.False);
                Assert.That(FrameTelemetryCollector.HasLoopHooks(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()), Is.False,
                    "releasing collector strips every FrameTelemetryLoop entry");
            }
            finally
            {
                collector?.Release(owner);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
