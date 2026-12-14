#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B231 (report-frames): one display frame's timings for the in-game bug report's rolling window.
    /// Unavailable profiler counters are stored as negative (<c>-1</c>), never as a fake zero.
    /// </summary>
    internal readonly struct FrameTimeSample
    {
        /// <summary>Monotonic clock timestamp when the frame was recorded, in seconds.</summary>
        internal readonly double Time;
        /// <summary>Time between frames (<c>Time.unscaledDeltaTime</c>) in ms; includes waits and sleeps.</summary>
        internal readonly float GapMs;
        /// <summary>Main-thread work minus waits and sleeps in ms, or negative when unavailable.</summary>
        internal readonly float MainWorkMs;
        /// <summary>Render thread frame time in ms, or negative when unavailable.</summary>
        internal readonly float RenderMs;
        /// <summary>GPU frame time in ms, or negative when unavailable.</summary>
        internal readonly float GpuMs;

        internal FrameTimeSample(double time, float gapMs, float mainWorkMs = -1f, float renderMs = -1f, float gpuMs = -1f)
        {
            Time = time;
            GapMs = gapMs;
            MainWorkMs = mainWorkMs;
            RenderMs = renderMs;
            GpuMs = gpuMs;
        }
    }

    /// <summary>
    /// Lane B231: fixed-capacity circular buffer of recent display-frame timings. Allocates its backing array once at
    /// construction and performs zero allocations on <see cref="Add"/> and <see cref="CopyWindow"/>.
    /// </summary>
    internal sealed class FrameTimeRing
    {
        /// <summary>Covers ~10 s at up to 240 fps (~40 s at 60 fps, filtered to <see cref="DefaultWindowSeconds"/> on capture).</summary>
        internal const int DefaultCapacity = 2400;
        /// <summary>Rolling window captured into a bug report, in seconds.</summary>
        internal const double DefaultWindowSeconds = 10.0;

        private readonly FrameTimeSample[] _samples;
        private int _next;
        private int _count;

        internal int Capacity => _samples.Length;
        internal int Count => _count;

        internal FrameTimeRing(int capacity = DefaultCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _samples = new FrameTimeSample[capacity];
        }

        internal void Clear()
        {
            _next = 0;
            _count = 0;
        }

        /// <summary>
        /// Records one frame with zero heap allocation. Drops non-finite or non-positive gaps; negative or non-finite
        /// profiler counters are recorded as <c>-1</c> (unavailable).
        /// </summary>
        internal void Add(double timeSeconds, float gapMs, float mainWorkMs = -1f, float renderMs = -1f, float gpuMs = -1f)
        {
            if (!double.IsFinite(timeSeconds)) return;
            if (!float.IsFinite(gapMs) || gapMs <= 0f) return;
            float work = float.IsFinite(mainWorkMs) && mainWorkMs >= 0f ? mainWorkMs : -1f;
            float render = float.IsFinite(renderMs) && renderMs > 0f ? renderMs : -1f;
            float gpu = float.IsFinite(gpuMs) && gpuMs > 0f ? gpuMs : -1f;
            _samples[_next] = new FrameTimeSample(timeSeconds, gapMs, work, render, gpu);
            _next++;
            if (_next == _samples.Length) _next = 0;
            if (_count < _samples.Length) _count++;
        }

        /// <summary>
        /// Copies the chronological samples within the last <paramref name="windowSeconds"/> up to
        /// <paramref name="nowSeconds"/> into <paramref name="destination"/> with zero heap allocation.
        /// Sets <paramref name="ringCapped"/> when the ring was full and its oldest sample is newer than the full window.
        /// </summary>
        internal int CopyWindow(double nowSeconds, double windowSeconds, FrameTimeSample[] destination, out bool ringCapped)
        {
            ringCapped = false;
            if (destination == null || destination.Length == 0 || _count == 0
                || !double.IsFinite(nowSeconds) || !double.IsFinite(windowSeconds) || windowSeconds <= 0.0) return 0;
            int cap = _samples.Length;
            int oldestIndex = _count == cap ? _next : 0;
            double cutoff = nowSeconds - windowSeconds;

            // Find the first chronological sample inside [cutoff, nowSeconds].
            int startOffset = _count;
            for (int i = 0; i < _count; i++)
            {
                var s = _samples[(oldestIndex + i) % cap];
                if (s.Time >= cutoff - 1e-6)
                {
                    startOffset = i;
                    break;
                }
            }
            if (startOffset >= _count) return 0;

            int available = _count - startOffset;
            if (available > destination.Length)
            {
                startOffset += available - destination.Length;
                available = destination.Length;
            }

            int copied = 0;
            for (int i = startOffset; i < _count; i++)
            {
                var s = _samples[(oldestIndex + i) % cap];
                if (s.Time > nowSeconds + 1e-6) continue;
                destination[copied++] = s;
            }
            if (copied > 0 && _count == cap && startOffset == 0 && nowSeconds - destination[0].Time < windowSeconds - 0.05)
                ringCapped = true;
            return copied;
        }

        /// <summary>Snapshots the last <paramref name="windowSeconds"/> into a new buffer (convenience for tests).</summary>
        internal FrameTimeSnapshot Capture(
            double nowSeconds,
            double windowSeconds = DefaultWindowSeconds,
            string cameraMode = "",
            string look = "",
            string speed = "",
            string graphicsApi = "")
        {
            var buf = new FrameTimeSample[Math.Max(1, _count)];
            int n = CopyWindow(nowSeconds, windowSeconds, buf, out bool capped);
            return new FrameTimeSnapshot(buf, n, nowSeconds, windowSeconds, capped, cameraMode, look, speed, graphicsApi);
        }
    }

    /// <summary>Summary statistics for one per-frame timing series (in ms), including the worst frame and its age.</summary>
    internal readonly struct FrameMetricStats
    {
        internal readonly int Samples;
        internal readonly double Mean;
        internal readonly double P50;
        internal readonly double P95;
        internal readonly double P99;
        internal readonly double Max;
        internal readonly double WorstAgeSeconds;

        internal bool Available => Samples > 0;

        internal FrameMetricStats(int samples, double mean, double p50, double p95, double p99, double max, double worstAgeSeconds)
        {
            Samples = samples;
            Mean = mean;
            P50 = p50;
            P95 = p95;
            P99 = p99;
            Max = max;
            WorstAgeSeconds = worstAgeSeconds;
        }
    }

    /// <summary>Computed summary of a <see cref="FrameTimeSnapshot"/>.</summary>
    internal readonly struct FrameTimeSummary
    {
        internal readonly int Frames;
        internal readonly double SpanSeconds;
        internal readonly double Fps;
        internal readonly bool RingCapped;
        internal readonly FrameMetricStats MainWork;
        internal readonly FrameMetricStats Render;
        internal readonly FrameMetricStats Gpu;
        internal readonly FrameMetricStats Gap;

        internal FrameTimeSummary(
            int frames,
            double spanSeconds,
            double fps,
            bool ringCapped,
            FrameMetricStats mainWork,
            FrameMetricStats render,
            FrameMetricStats gpu,
            FrameMetricStats gap)
        {
            Frames = frames;
            SpanSeconds = spanSeconds;
            Fps = fps;
            RingCapped = ringCapped;
            MainWork = mainWork;
            Render = render;
            Gpu = gpu;
            Gap = gap;
        }
    }

    /// <summary>
    /// Frozen slice of recent frame-time samples copied on the bug-report key frame and formatted off the main thread
    /// when <c>report.md</c> and <c>snapshot.txt</c> are written.
    /// </summary>
    internal sealed class FrameTimeSnapshot
    {
        internal readonly FrameTimeSample[] Samples;
        internal readonly int Count;
        internal readonly double CapturedAt;
        internal readonly double WindowSeconds;
        internal readonly bool RingCapped;
        internal readonly string CameraMode;
        internal readonly string Look;
        internal readonly string Speed;
        internal readonly string GraphicsApi;

        internal FrameTimeSnapshot(
            FrameTimeSample[] samples,
            int count,
            double capturedAt,
            double windowSeconds,
            bool ringCapped,
            string cameraMode,
            string look,
            string speed,
            string graphicsApi = "")
        {
            Samples = samples;
            Count = Math.Clamp(count, 0, samples.Length);
            CapturedAt = capturedAt;
            WindowSeconds = windowSeconds;
            RingCapped = ringCapped;
            CameraMode = cameraMode ?? "";
            Look = look ?? "";
            Speed = speed ?? "";
            GraphicsApi = graphicsApi ?? "";
        }

        /// <summary>
        /// True on Linux, where Unity's Frame Timing Manager gives the OpenGL API no GPU time (the manual's one exception
        /// to GPU frame time). <see cref="GpuUnavailableLabel"/> names it only there.
        /// </summary>
        internal static bool OnLinux => UnityEngine.SystemInfo.operatingSystemFamily == UnityEngine.OperatingSystemFamily.Linux;

        /// <summary>
        /// Lane B237: explains why GPU frame time is unavailable for <paramref name="graphicsApi"/>.
        /// Unity's manual lists one case without GPU time: Linux with the OpenGL API. Measured on 6000.3.29f1 with
        /// <c>enableFrameTimingStats</c> and <c>enableOpenGLProfilerGPURecorders</c> both on: on Linux OpenGLCore neither
        /// <c>FrameTimingManager</c> nor <c>ProfilerRecorder</c> GPU counters report a nonzero value (B237's probe logs).
        /// Everywhere else, OpenGL included, 0 samples is not a known limit, so the label names the API and no reason.
        /// </summary>
        internal static string GpuUnavailableLabel(string? graphicsApi, bool onLinux)
        {
            string api = (graphicsApi ?? "").Trim();
            if (api.Length == 0) return "unavailable";
            if (api.Equals(nameof(GraphicsDeviceType.Null), StringComparison.OrdinalIgnoreCase))
                return "unavailable (null graphics device)";
            if (onLinux && api.Equals(nameof(GraphicsDeviceType.OpenGLCore), StringComparison.OrdinalIgnoreCase))
                return "unavailable (Unity provides no GPU timer on Linux OpenGLCore)";
            return $"unavailable (no GPU timing samples on {api})";
        }

        internal static string GpuUnavailableLabel(GraphicsDeviceType graphicsApi) =>
            GpuUnavailableLabel(graphicsApi.ToString(), OnLinux);

        internal FrameTimeSummary Summarize()
        {
            if (Count == 0) return default;
            double span = Math.Max(CapturedAt - Samples[0].Time, Samples[0].GapMs * 1e-3);
            var scratch = new float[Count];
            var gap = Compute(scratch, 0);
            var work = Compute(scratch, 1);
            var render = Compute(scratch, 2);
            var gpu = Compute(scratch, 3);
            double fps = gap.Available && gap.Mean > 0.0 ? 1000.0 / gap.Mean : 0.0;
            return new FrameTimeSummary(Count, span, fps, RingCapped, work, render, gpu, gap);
        }

        private FrameMetricStats Compute(float[] scratch, int field)
        {
            int n = 0;
            double sum = 0.0;
            float worst = -1f;
            double worstAge = 0.0;
            for (int i = 0; i < Count; i++)
            {
                var s = Samples[i];
                float v = field switch
                {
                    0 => s.GapMs,
                    1 => s.MainWorkMs,
                    2 => s.RenderMs,
                    _ => s.GpuMs,
                };
                if (field == 1 ? v < 0f : v <= 0f) continue;
                scratch[n++] = v;
                sum += v;
                if (v >= worst)
                {
                    worst = v;
                    worstAge = Math.Max(0.0, CapturedAt - s.Time);
                }
            }
            if (n == 0) return default;
            FloatSort.Sort(scratch, n); // lane B315: in place, no comparer for each of the four sums
            double mean = sum / n;
            double p50 = Percentile(scratch, n, 0.50);
            double p95 = Percentile(scratch, n, 0.95);
            double p99 = Percentile(scratch, n, 0.99);
            double max = scratch[n - 1];
            return new FrameMetricStats(n, mean, p50, p95, p99, max, worstAge);
        }

        private static double Percentile(float[] sorted, int n, double rank)
        {
            int idx = (int)Math.Ceiling(rank * n) - 1;
            if (idx < 0) idx = 0;
            else if (idx >= n) idx = n - 1;
            return sorted[idx];
        }

        /// <summary>Short Markdown block for <c>report.md</c> (without the <c>## Frame times</c> heading).</summary>
        internal void AppendMarkdown(StringBuilder b)
        {
            var s = Summarize();
            if (s.Frames == 0)
            {
                b.Append("- No frame-time samples recorded.\n");
                AppendContextBullet(b);
                return;
            }
            b.Append("- Window: last ")
                .Append(s.SpanSeconds.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" s (")
                .Append(s.Frames.ToString(CultureInfo.InvariantCulture))
                .Append(s.Frames == 1 ? " frame" : " frames");
            if (s.Fps > 0.0)
                b.Append(", ").Append(s.Fps.ToString("F1", CultureInfo.InvariantCulture)).Append(" fps");
            if (s.RingCapped) b.Append(", ring cap");
            b.Append(')');
            AppendContextInline(b);
            b.Append('\n');
            AppendMetricBullet(b, "Main-thread work (minus waits/sleeps)", s.MainWork);
            AppendMetricBullet(b, "Render thread", s.Render);
            AppendMetricBullet(b, "GPU", s.Gpu, GpuUnavailableLabel(GraphicsApi, OnLinux));
            AppendMetricBullet(b, "Time between frames (frame gap, includes waits/sleeps)", s.Gap);
        }

        private void AppendContextBullet(StringBuilder b)
        {
            if (Look.Length == 0 && CameraMode.Length == 0 && Speed.Length == 0) return;
            b.Append("- Context:");
            bool first = true;
            if (Look.Length != 0) { b.Append(" look ").Append(Look); first = false; }
            if (CameraMode.Length != 0) { b.Append(first ? " camera " : ", camera ").Append(CameraMode); first = false; }
            if (Speed.Length != 0) b.Append(first ? " speed " : ", speed ").Append(Speed);
            b.Append('\n');
        }

        private void AppendContextInline(StringBuilder b)
        {
            if (Look.Length == 0 && CameraMode.Length == 0 && Speed.Length == 0) return;
            b.Append(';');
            bool first = true;
            if (Look.Length != 0) { b.Append(" look ").Append(Look); first = false; }
            if (CameraMode.Length != 0) { b.Append(first ? " camera " : ", camera ").Append(CameraMode); first = false; }
            if (Speed.Length != 0) b.Append(first ? " speed " : ", speed ").Append(Speed);
        }

        private static void AppendMetricBullet(StringBuilder b, string label, in FrameMetricStats m, string unavailableText = "unavailable")
        {
            b.Append("- ").Append(label).Append(": ");
            if (!m.Available)
            {
                b.Append(unavailableText).Append('\n');
                return;
            }
            b.Append("mean ").Append(m.Mean.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" ms, p95 ").Append(m.P95.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" ms, p99 ").Append(m.P99.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" ms, worst ").Append(m.Max.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" ms (").Append(m.WorstAgeSeconds.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" s ago)\n");
        }

        /// <summary>Full <c>== FrameTimes ==</c> section for <c>snapshot.txt</c>, including every sample in the window.</summary>
        internal void WriteSnapshotSection(TextWriter writer)
        {
            var s = Summarize();
            writer.WriteLine("== FrameTimes ==");
            if (Look.Length != 0) writer.WriteLine("Look: " + Look);
            if (CameraMode.Length != 0) writer.WriteLine("Camera: " + CameraMode);
            if (Speed.Length != 0) writer.WriteLine("GameSpeed: " + Speed);
            if (GraphicsApi.Length != 0) writer.WriteLine("GraphicsApi: " + GraphicsApi);
            if (s.Frames == 0)
            {
                writer.WriteLine("Samples: 0");
                return;
            }
            writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "Window: {0:F2} s ({1} frames, {2:F1} fps{3})",
                s.SpanSeconds, s.Frames, s.Fps, s.RingCapped ? ", ring cap" : ""));
            WriteMetricLine(writer, "MainWork (minus waits/sleeps)", s.MainWork);
            WriteMetricLine(writer, "RenderThread", s.Render);
            WriteMetricLine(writer, "Gpu", s.Gpu, GpuUnavailableLabel(GraphicsApi, OnLinux));
            WriteMetricLine(writer, "FrameGap (time between frames, includes waits/sleeps)", s.Gap);
            writer.WriteLine("# age_s  main_work_ms  render_ms  gpu_ms  frame_gap_ms");
            for (int i = 0; i < Count; i++)
            {
                var f = Samples[i];
                double age = Math.Max(0.0, CapturedAt - f.Time);
                writer.Write(age.ToString("F2", CultureInfo.InvariantCulture));
                writer.Write('\t');
                writer.Write(f.MainWorkMs >= 0f ? f.MainWorkMs.ToString("F2", CultureInfo.InvariantCulture) : "-");
                writer.Write('\t');
                writer.Write(f.RenderMs > 0f ? f.RenderMs.ToString("F2", CultureInfo.InvariantCulture) : "-");
                writer.Write('\t');
                writer.Write(f.GpuMs > 0f ? f.GpuMs.ToString("F2", CultureInfo.InvariantCulture) : "-");
                writer.Write('\t');
                writer.WriteLine(f.GapMs.ToString("F2", CultureInfo.InvariantCulture));
            }
        }

        private static void WriteMetricLine(TextWriter writer, string name, in FrameMetricStats m, string unavailableText = "unavailable")
        {
            if (!m.Available)
            {
                writer.WriteLine(name + ": " + unavailableText);
                return;
            }
            writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0}: mean {1:F2} ms, p50 {2:F2} ms, p95 {3:F2} ms, p99 {4:F2} ms, worst {5:F2} ms ({6:F2} s ago) [{7} samples]",
                name, m.Mean, m.P50, m.P95, m.P99, m.Max, m.WorstAgeSeconds, m.Samples));
        }
    }
}
