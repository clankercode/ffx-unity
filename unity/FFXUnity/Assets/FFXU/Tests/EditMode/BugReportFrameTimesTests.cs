// FFXU (lane B231, report-frames): EditMode tests for the rolling frame-time ring and bug-report output
// in report.md (short block) and snapshot.txt (full).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class BugReportFrameTimesTests
    {
        private string _root = "";

        [SetUp]
        public void SetUp() => _root = Path.Combine(Path.GetTempPath(), "ffxu-report-frames-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void RingFiltersToLastTenSecondsAndWrapsCleanly()
        {
            var ring = new FrameTimeRing(capacity: 30);
            // Push 50 samples spaced 0.5 s apart from t = 0.5 to t = 25.0 (wraps capacity 30).
            for (int i = 1; i <= 50; i++)
                ring.Add(timeSeconds: i * 0.5, gapMs: 16.0f + i * 0.1f, mainWorkMs: 3.0f, renderMs: 0.8f, gpuMs: 1.5f);

            var dest = new FrameTimeSample[30];
            int count = ring.CopyWindow(nowSeconds: 25.0, windowSeconds: 10.0, dest, out bool capped);
            // Window [15.0, 25.0] inclusive at 0.5 s step => 21 samples (t = 15.0 .. 25.0).
            Assert.That(count, Is.EqualTo(21));
            Assert.That(capped, Is.False, "oldest retained sample is t=10.5 (< cutoff 15.0), so ring was not capped");
            Assert.That(dest[0].Time, Is.EqualTo(15.0).Within(1e-6));
            Assert.That(dest[count - 1].Time, Is.EqualTo(25.0).Within(1e-6));

            // Small ring that fills in less than 10 s sets ringCapped = true.
            var small = new FrameTimeRing(capacity: 10);
            for (int i = 1; i <= 20; i++)
                small.Add(timeSeconds: i * 0.1, gapMs: 16.6f, mainWorkMs: 2.0f, renderMs: 0.5f, gpuMs: 1.2f);
            var smallBuf = new FrameTimeSample[10];
            int nSmall = small.CopyWindow(nowSeconds: 2.0, windowSeconds: 10.0, smallBuf, out bool smallCapped);
            Assert.That(nSmall, Is.EqualTo(10));
            Assert.That(smallCapped, Is.True, "10 samples over 0.9 s hit ring capacity before 10 s");
            Assert.That(smallBuf[0].Time, Is.EqualTo(1.1).Within(1e-6));
            Assert.That(smallBuf[9].Time, Is.EqualTo(2.0).Within(1e-6));
        }

        [Test]
        public void ReportBlockAndSnapshotMatchKnownFakeSampleRingNumbers()
        {
            var ring = new FrameTimeRing(capacity: 256);
            // 100 samples over 10.0 s (t = 0.1 .. 10.0, step 0.1 s), captured at t = 10.0.
            // Baseline frames: gap = 16.00 ms, mainWork = 2.00 ms, render = 0.50 ms, gpu = 1.50 ms.
            // Inject known high values for p95/p99/worst verification:
            //   95 baseline frames (indices 0..94, except spikes below)
            //   5 elevated frames so sorted ranks 95..99 (1-based 96..100) are exact:
            //     i=20 (t=2.1, age 7.9 s): gap=20, work=4, render=1, gpu=3
            //     i=40 (t=4.1, age 5.9 s): gap=22, work=5, render=1.5, gpu=3.5
            //     i=60 (t=6.1, age 3.9 s): gap=25, work=6, render=2, gpu=4
            //     i=80 (t=8.1, age 1.9 s): gap=30, work=8, render=3, gpu=5
            //     i=65 (t=6.6, age 3.4 s): gap=50, work=18.5, render=6.25, gpu=9.75  <-- worst!
            for (int i = 0; i < 100; i++)
            {
                double t = (i + 1) * 0.1;
                float gap = 16f, work = 2f, render = 0.5f, gpu = 1.5f;
                if (i == 20) { gap = 20f; work = 4f; render = 1.0f; gpu = 3.0f; }
                else if (i == 40) { gap = 22f; work = 5f; render = 1.5f; gpu = 3.5f; }
                else if (i == 60) { gap = 25f; work = 6f; render = 2.0f; gpu = 4.0f; }
                else if (i == 80) { gap = 30f; work = 8f; render = 3.0f; gpu = 5.0f; }
                else if (i == 65) { gap = 50f; work = 18.5f; render = 6.25f; gpu = 9.75f; }
                ring.Add(t, gap, work, render, gpu);
            }

            var snap = ring.Capture(nowSeconds: 10.0, windowSeconds: 10.0,
                cameraMode: "First (drawing Game)", look: "Remastered", speed: "2×");
            var summary = snap.Summarize();

            Assert.That(summary.Frames, Is.EqualTo(100));
            Assert.That(summary.SpanSeconds, Is.EqualTo(9.9).Within(1e-4));
            // MainWork: 95*2 + 4 + 5 + 6 + 8 + 18.5 = 231.5 => mean 2.315; sorted[94]=2.0, sorted[98]=8.0, sorted[99]=18.5
            Assert.That(summary.MainWork.Mean, Is.EqualTo(2.315).Within(1e-3));
            Assert.That(summary.MainWork.P95, Is.EqualTo(2.0).Within(1e-3));
            Assert.That(summary.MainWork.P99, Is.EqualTo(8.0).Within(1e-3));
            Assert.That(summary.MainWork.Max, Is.EqualTo(18.5).Within(1e-3));
            Assert.That(summary.MainWork.WorstAgeSeconds, Is.EqualTo(3.4).Within(1e-3));
            // Render: 95*0.5 + 1 + 1.5 + 2 + 3 + 6.25 = 61.25 => mean 0.6125; max 6.25 at age 3.4 s
            Assert.That(summary.Render.Mean, Is.EqualTo(0.6125).Within(1e-3));
            Assert.That(summary.Render.P99, Is.EqualTo(3.0).Within(1e-3));
            Assert.That(summary.Render.Max, Is.EqualTo(6.25).Within(1e-3));
            Assert.That(summary.Render.WorstAgeSeconds, Is.EqualTo(3.4).Within(1e-3));
            // GPU: 95*1.5 + 3 + 3.5 + 4 + 5 + 9.75 = 167.75 => mean 1.6775; max 9.75 at age 3.4 s
            Assert.That(summary.Gpu.Mean, Is.EqualTo(1.6775).Within(1e-3));
            Assert.That(summary.Gpu.P99, Is.EqualTo(5.0).Within(1e-3));
            Assert.That(summary.Gpu.Max, Is.EqualTo(9.75).Within(1e-3));
            Assert.That(summary.Gpu.WorstAgeSeconds, Is.EqualTo(3.4).Within(1e-3));
            // Gap: 95*16 + 20 + 22 + 25 + 30 + 50 = 1667 => mean 16.67; max 50.0 at age 3.4 s
            Assert.That(summary.Gap.Mean, Is.EqualTo(16.67).Within(1e-3));
            Assert.That(summary.Gap.P99, Is.EqualTo(30.0).Within(1e-3));
            Assert.That(summary.Gap.Max, Is.EqualTo(50.0).Within(1e-3));
            Assert.That(summary.Gap.WorstAgeSeconds, Is.EqualTo(3.4).Within(1e-3));

            var d = new BugReportData
            {
                Time = new DateTime(2026, 12, 11, 18, 0, 0),
                Text = "Cutscene lagged briefly.",
                Build = "132 (`a38bf3da`, dev)",
                Look = "Remastered",
                Mode = "a cutscene or an event (the game has control)",
                PlaceName = "Guadosalam · Great Hall · map 141 `guad06`",
                Level = "/map/guad/guad06/",
                Camera = "mode First (drawing Game)",
                Battle = "none",
                Speed = "2×",
                Snapshot = "== World ==\nMap: 141\n",
                FrameTimes = snap,
            };

            string folder = BugReportFiles.NewFolder(_root, d.Time, d.Level);
            Assert.That(BugReportFiles.Write(folder, d, new List<(string, string)>(), null, null, null), Is.Null);

            string md = File.ReadAllText(Path.Combine(folder, BugReportFiles.MarkdownFile));
            Assert.That(md, Does.Contain("## Frame times\n\n"));
            Assert.That(md, Does.Contain("last 9.9 s (100 frames, 60.0 fps); look Remastered, camera First (drawing Game), speed 2×"));
            Assert.That(md, Does.Contain("- Main-thread work (minus waits/sleeps): mean 2.32 ms, p95 2.00 ms, p99 8.00 ms, worst 18.50 ms (3.4 s ago)"));
            Assert.That(md, Does.Contain("- Render thread: mean 0.61 ms, p95 0.50 ms, p99 3.00 ms, worst 6.25 ms (3.4 s ago)"));
            Assert.That(md, Does.Contain("- GPU: mean 1.68 ms, p95 1.50 ms, p99 5.00 ms, worst 9.75 ms (3.4 s ago)"));
            Assert.That(md, Does.Contain("- Time between frames (frame gap, includes waits/sleeps): mean 16.67 ms, p95 16.00 ms, p99 30.00 ms, worst 50.00 ms (3.4 s ago)"));

            // Header listing still stops before Where / Frame times.
            string head = BugReportFiles.Header(md);
            Assert.That(head, Does.Contain("Cutscene lagged briefly."));
            Assert.That(head, Does.Not.Contain("## Frame times"));

            string snapTxt = File.ReadAllText(Path.Combine(folder, BugReportFiles.SnapshotFile));
            Assert.That(snapTxt, Does.StartWith("== World ==\nMap: 141\n"));
            Assert.That(snapTxt, Does.Contain("== FrameTimes =="));
            Assert.That(snapTxt, Does.Contain("Look: Remastered"));
            Assert.That(snapTxt, Does.Contain("Camera: First (drawing Game)"));
            Assert.That(snapTxt, Does.Contain("GameSpeed: 2×"));
            Assert.That(snapTxt, Does.Contain("MainWork (minus waits/sleeps): mean 2.32 ms, p50 2.00 ms, p95 2.00 ms, p99 8.00 ms, worst 18.50 ms (3.40 s ago) [100 samples]"));
            Assert.That(snapTxt, Does.Contain("FrameGap (time between frames, includes waits/sleeps): mean 16.67 ms, p50 16.00 ms, p95 16.00 ms, p99 30.00 ms, worst 50.00 ms (3.40 s ago) [100 samples]"));
            Assert.That(snapTxt, Does.Contain("3.40\t18.50\t6.25\t9.75\t50.00"));
        }

        [Test]
        public void UnavailableCountersAreLabelledUnavailableAndEmptyRingFormatsCleanly()
        {
            var ring = new FrameTimeRing(capacity: 16);
            ring.Add(1.0, gapMs: 16.5f, mainWorkMs: 3.2f, renderMs: -1f, gpuMs: 0f);
            ring.Add(2.0, gapMs: 17.5f, mainWorkMs: 4.8f, renderMs: float.NaN, gpuMs: -1f);
            var snap = ring.Capture(nowSeconds: 2.5, windowSeconds: 10.0, cameraMode: "Game", look: "Classic", speed: "1×");

            var md = new StringBuilder();
            snap.AppendMarkdown(md);
            string text = md.ToString();
            Assert.That(text, Does.Contain("look Classic, camera Game, speed 1×"));
            Assert.That(text, Does.Contain("- Main-thread work (minus waits/sleeps): mean 4.00 ms, p95 4.80 ms, p99 4.80 ms, worst 4.80 ms (0.5 s ago)"));
            Assert.That(text, Does.Contain("- Render thread: unavailable"));
            Assert.That(text, Does.Contain("- GPU: unavailable"));
            Assert.That(text, Does.Contain("- Time between frames (frame gap, includes waits/sleeps): mean 17.00 ms"));

            using var sw = new StringWriter();
            snap.WriteSnapshotSection(sw);
            string full = sw.ToString();
            Assert.That(full, Does.Contain("RenderThread: unavailable"));
            Assert.That(full, Does.Contain("Gpu: unavailable"));
            Assert.That(full, Does.Contain("0.50\t4.80\t-\t-\t17.50"));

            // Empty ring formats without NaN or exceptions.
            var empty = new FrameTimeRing(8).Capture(nowSeconds: 5.0, windowSeconds: 10.0, cameraMode: "Third", look: "Classic", speed: "1×");
            var emptyMd = new StringBuilder();
            empty.AppendMarkdown(emptyMd);
            Assert.That(emptyMd.ToString(), Does.Contain("No frame-time samples recorded."));
            Assert.That(emptyMd.ToString(), Does.Contain("look Classic, camera Third, speed 1×"));
        }

        [Test]
        public void LongPauseExcludesStaleFramesAndInvalidSamplesAreDropped()
        {
            var ring = new FrameTimeRing(capacity: 32);
            // Record 20 frames at t = 1..20 s, intermixed with zero/NaN/negative/Infinity samples that must be dropped.
            for (int i = 1; i <= 20; i++)
            {
                ring.Add(i, gapMs: 16.67f, mainWorkMs: 2.5f, renderMs: 0.4f, gpuMs: 1.1f);
                ring.Add(i + 0.1, gapMs: 0f, mainWorkMs: 1f);
                ring.Add(i + 0.2, gapMs: float.NaN, mainWorkMs: 1f);
                ring.Add(i + 0.3, gapMs: float.PositiveInfinity, mainWorkMs: 1f);
                ring.Add(i + 0.4, gapMs: -5f, mainWorkMs: 1f);
                ring.Add(double.NaN, gapMs: 16.67f, mainWorkMs: 1f);
            }
            Assert.That(ring.Count, Is.EqualTo(20), "invalid gap/timestamp samples do not enter the ring");

            // After a 30 s pause (now = 50 s) with no new frames yet, no stale pre-pause frames appear.
            var dest = new FrameTimeSample[32];
            int staleCount = ring.CopyWindow(nowSeconds: 50.0, windowSeconds: 10.0, dest, out bool staleCapped);
            Assert.That(staleCount, Is.EqualTo(0), "frames older than 10 s before a long pause are excluded");
            Assert.That(staleCapped, Is.False);

            // Once 3 fresh frames arrive after the pause (t = 50.1, 50.2, 50.3), only those 3 appear.
            ring.Add(50.1, gapMs: 16.5f, mainWorkMs: 2.0f);
            ring.Add(50.2, gapMs: 16.5f, mainWorkMs: 2.1f);
            ring.Add(50.3, gapMs: 16.5f, mainWorkMs: 2.2f);
            int freshCount = ring.CopyWindow(nowSeconds: 50.3, windowSeconds: 10.0, dest, out _);
            Assert.That(freshCount, Is.EqualTo(3));
            Assert.That(dest[0].Time, Is.EqualTo(50.1).Within(1e-6));
            Assert.That(dest[2].Time, Is.EqualTo(50.3).Within(1e-6));

            // Non-finite query bounds return 0 cleanly.
            Assert.That(ring.CopyWindow(double.NaN, 10.0, dest, out _), Is.EqualTo(0));
            Assert.That(ring.CopyWindow(50.3, double.NaN, dest, out _), Is.EqualTo(0));
        }

        [Test]
        public void WindowHandlesFpsChangesAcrossRingWrapAround()
        {
            // Capacity 200: 150 slow frames (10 fps, 15 s) followed by 100 fast frames (100 fps, 1 s) -> wraps capacity.
            var ring = new FrameTimeRing(capacity: 200);
            double t = 0.0;
            for (int i = 0; i < 150; i++)
            {
                t += 0.1;
                ring.Add(t, gapMs: 100f, mainWorkMs: 5f);
            }
            for (int i = 0; i < 100; i++)
            {
                t += 0.01;
                ring.Add(t, gapMs: 10f, mainWorkMs: 2f);
            }
            // t = 16.0 s; last 10 s is [6.0, 16.0]:
            //   91 slow frames (t = 6.0 .. 15.0) + 100 fast frames (t = 15.01 .. 16.00) = 191 frames (< capacity 200).
            var dest = new FrameTimeSample[200];
            int count = ring.CopyWindow(nowSeconds: t, windowSeconds: 10.0, dest, out bool capped);
            Assert.That(count, Is.EqualTo(191));
            Assert.That(capped, Is.False);
            Assert.That(dest[0].Time, Is.EqualTo(6.0).Within(1e-5));
            Assert.That(dest[count - 1].Time, Is.EqualTo(16.0).Within(1e-5));
        }

        [TestCase(GraphicsDeviceType.OpenGLCore, "unavailable (Unity provides no GPU timer on OpenGLCore)")]
        [TestCase(GraphicsDeviceType.OpenGLES3, "unavailable (Unity provides no GPU timer on OpenGLES3)")]
        [TestCase(GraphicsDeviceType.Null, "unavailable (null graphics device)")]
        [TestCase(GraphicsDeviceType.Vulkan, "unavailable (no GPU timing samples on Vulkan)")]
        [TestCase(GraphicsDeviceType.Direct3D11, "unavailable (no GPU timing samples on Direct3D11)")]
        public void GpuUnavailableLabelExplainsWhyPerGraphicsApi(GraphicsDeviceType api, string expected)
        {
            Assert.That(FrameTimeSnapshot.GpuUnavailableLabel(api), Is.EqualTo(expected));
        }

        [Test]
        public void OpenGlReportAndSnapshotExplainMissingGpuTimerWhileVulkanNumbersStayUnchanged()
        {
            Assert.That(FrameTimeSnapshot.GpuUnavailableLabel(""), Is.EqualTo("unavailable"));
            Assert.That(FrameTimeSnapshot.GpuUnavailableLabel((string?)null), Is.EqualTo("unavailable"));

            var glRing = new FrameTimeRing(capacity: 16);
            glRing.Add(1.0, gapMs: 16.0f, mainWorkMs: 3.5f, renderMs: 2.1f, gpuMs: -1f);
            glRing.Add(2.0, gapMs: 16.0f, mainWorkMs: 3.9f, renderMs: 2.3f, gpuMs: 0f);
            var glSnap = glRing.Capture(nowSeconds: 2.5, windowSeconds: 10.0, cameraMode: "Game", look: "Remastered", speed: "1×",
                graphicsApi: nameof(GraphicsDeviceType.OpenGLCore));

            var glMd = new StringBuilder();
            glSnap.AppendMarkdown(glMd);
            Assert.That(glMd.ToString(), Does.Contain("- GPU: unavailable (Unity provides no GPU timer on OpenGLCore)\n"));

            using var glSw = new StringWriter();
            glSnap.WriteSnapshotSection(glSw);
            string glFull = glSw.ToString();
            Assert.That(glFull, Does.Contain("GraphicsApi: OpenGLCore"));
            Assert.That(glFull, Does.Contain("Gpu: unavailable (Unity provides no GPU timer on OpenGLCore)"));

            var vkRing = new FrameTimeRing(capacity: 16);
            vkRing.Add(1.0, gapMs: 16.0f, mainWorkMs: 3.5f, renderMs: 1.1f, gpuMs: 2.8f);
            var vkSnap = vkRing.Capture(nowSeconds: 1.5, windowSeconds: 10.0, cameraMode: "Game", look: "Remastered", speed: "1×",
                graphicsApi: nameof(GraphicsDeviceType.Vulkan));
            var vkMd = new StringBuilder();
            vkSnap.AppendMarkdown(vkMd);
            Assert.That(vkMd.ToString(), Does.Contain("- GPU: mean 2.80 ms, p95 2.80 ms, p99 2.80 ms, worst 2.80 ms"));
            Assert.That(vkMd.ToString(), Does.Not.Contain("unavailable"));
        }
    }
}
