using System;

namespace FFXU.Runtime
{
    [Serializable]
    public sealed class BenchReport
    {
        public string scene = "", gpu = "", graphics_api = "", level = "", look = "", args = "";
        public int width, height, frames, over_6_25_ms, over_10_ms, over_16_7_ms;
        public int logical_cpus;
        public double load_1m_start = -1, load_1m_end = -1;
        public BenchCost[] main_thread_costs = Array.Empty<BenchCost>();
        public int gc_gen0, gc_gen1, gc_gen2;
        public double gc_per_second;
        // The time between frames (Time's wall clock): padded by the limiter's sleep, VSync and the present wait.
        public float fps, mean_ms, p50_ms, p99_ms, max_ms;
        // Negative means unavailable; a missing profiler counter is not a zero cost.
        public double main_thread_ms = -1, draw_calls = -1, gpu_ms = -1, seconds;
        // lane B71: the work, not the gap. main_work: the player loop from the end of
        // TimeUpdate.WaitForLastPresentationAndUpdateTime (Unity's frame-limit sleep and its wait for the last present)
        // to the end of PostLateUpdate, timed on the main thread. main_work_minus_present_wait: that less the main
        // thread's Gfx.WaitForPresentOnGfxThread where the marker reports (it sits in FinishFrameRendering when the
        // render thread is behind). render_thread and gpu: Unity's frame timing counters (a few frames behind).
        public BenchDist frame_gap = new(), main_work = new(), main_work_minus_present_wait = new(), main_present_wait = new(),
            render_thread = new(), gpu_frame = new(), unity_main_thread = new();
        // B133: bytes allocated in the window / frames / 1024, from the shared AllocCounter (Boehm's process-wide
        // total in players); -1 when the build has no source, never a fake 0.
        public double gc_alloc_kb_per_frame = -1;
        // lane B71: the work on frames that took a new game update (a snapshot decoded: the game runs 30 updates a
        // second, so these carry the per-update costs) and on the frames between, which only interpolate
        public BenchDist work_update_frames = new(), work_between_frames = new();
        public string[] slowest_frames = Array.Empty<string>();
        // lane B76: the effects capture's size over the window (draws and vertices a frame, means), so runs compare
        public double fx_draws_mean = -1, fx_vertices_mean = -1, fx_indices_mean = -1;
    }

    [Serializable]
    public sealed class BenchCost
    {
        public string marker = "";
        public double ms_per_frame;
        public int sampled_frames;
        // lane B71: the system's own p99 over the frames it ran (ms), -1 when not kept
        public double p99_ms = -1;
        // lane B76: a probe's time on the frames that took a game update and on the frames between (ms, 0 where it
        // did not run; probes only)
        public BenchDist update_frames = new(), between_frames = new();
        // lane B77: p95 and update-frame vs between-frame splits (ms), -1 when not kept
        public double p95_ms = -1;
        public double update_mean_ms = -1, update_p95_ms = -1, update_p99_ms = -1;
        public double between_mean_ms = -1, between_p95_ms = -1, between_p99_ms = -1;
        // lane B202: bytes allocated inside the span a frame (--probe-alloc), -1 when not measured
        public double alloc_bytes_per_frame = -1;
    }

    /// <summary>Lane B71: mean and percentiles of one per-frame series, in ms; samples 0 means unavailable.</summary>
    [Serializable]
    public sealed class BenchDist
    {
        public int samples;
        public double mean = -1, p50 = -1, p95 = -1, p99 = -1, max = -1;
    }

    /// <summary>Lane B71: a fixed-capacity series of per-frame milliseconds with its distribution.</summary>
    public sealed class BenchSeries
    {
        private readonly float[] _values;
        public int Count { get; private set; }
        public BenchSeries(int capacity) => _values = new float[capacity];
        /// <summary>Resets the series without reallocating its backing array.</summary>
        public void Clear() => Count = 0;

        /// <summary>Adds one sample (ms); negatives, NaN and infinities are dropped. False when full.</summary>
        public bool Add(double ms)
        {
            if (Count == _values.Length) return false;
            if (ms < 0 || double.IsNaN(ms) || double.IsInfinity(ms)) return true;
            _values[Count++] = (float)ms;
            return true;
        }

        /// <summary>The newest sample (ms), -1 before the first.</summary>
        public double Last => Count == 0 ? -1 : _values[Count - 1];

        public BenchDist Dist()
        {
            var d = new BenchDist { samples = Count };
            if (Count == 0) return d;
            var sorted = new float[Count];
            Array.Copy(_values, sorted, Count);
            Array.Sort(sorted);
            double sum = 0;
            foreach (var v in sorted) sum += v;
            d.mean = sum / Count;
            d.p50 = At(sorted, .50); d.p95 = At(sorted, .95); d.p99 = At(sorted, .99); d.max = sorted[Count - 1];
            return d;
        }

        private static double At(float[] sorted, double rank) => sorted[Math.Max(0, (int)Math.Ceiling(rank * sorted.Length) - 1)];
    }

    public sealed class BenchSamples
    {
        public const int Capacity = 262144;
        private readonly FrameStats _stats = new FrameStats(Capacity);
        private readonly BenchReport _report = new BenchReport();

        public bool Add(float seconds)
        {
            if (_stats.Count == Capacity) return false;
            float ms = seconds * 1000;
            if (ms <= 0 || float.IsNaN(ms) || float.IsInfinity(ms)) return true;
            _stats.Add(seconds);
            if (ms > 6.25f) _report.over_6_25_ms++;
            if (ms > 10f) _report.over_10_ms++;
            if (ms > 16.7f) _report.over_16_7_ms++;
            return true;
        }

        public BenchReport Report
        {
            get
            {
                _report.frames = _stats.Count;
                _report.fps = _stats.Fps;
                _report.mean_ms = _stats.Mean;
                _report.p50_ms = _stats.P50;
                _report.p99_ms = _stats.P99;
                _report.max_ms = _stats.Max;
                return _report;
            }
        }
    }
}

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B71: named spans of main-thread work the bench reports per frame (a release player has no per-script
    /// profiler markers). <c>long t = BenchProbe.Begin(); ... BenchProbe.End("name", t);</c> costs one branch while no
    /// bench runs. For diagnosis: a probe left in a feature's file should be removed once its cost is known.
    /// </summary>
    public static class BenchProbe
    {
        internal static bool On;
        // lane B202 (--probe-alloc): each span also adds the bytes the shared AllocCounter saw between its Begin and
        // End (Boehm's process-wide total: worker threads count too, and small allocations show when a thread's free
        // list refills, so read it as a mean over many frames). Off by default: a timed run pays nothing for it.
        internal static bool Allocs = GameSettings.Flag("probe-alloc") && Allocation.AllocCounter.Available;
        private static readonly long[] AllocStack = new long[32];
        private static int _allocDepth;
        private static readonly System.Collections.Generic.Dictionary<string, Span> Spans = new(System.StringComparer.Ordinal);
        private static int _frames, _updateFrames, _betweenFrames;
        internal static void Reset() { Spans.Clear(); _frames = 0; _updateFrames = 0; _betweenFrames = 0; }

        /// <summary>Clears recorded samples while keeping already-allocated span buffers (warmed during settle).</summary>
        internal static void ClearSamples()
        {
            _frames = 0; _updateFrames = 0; _betweenFrames = 0;
            _allocDepth = 0;
            foreach (var span in Spans.Values)
            {
                span.Ticks = 0;
                span.Bytes = 0;
                span.ThisFrame = 0;
                span.Seen = false;
                span.Series.Clear();
                span.Update.Clear();
                span.Between.Clear();
            }
        }

        internal sealed class Span
        {
            internal long Ticks, ThisFrame, Bytes;
            internal bool Seen;
            internal BenchSeries Series = new(BenchSamples.Capacity);
            // lane B76: the same samples split by the frame's kind (a 10 s window at up to 6500 fps)
            internal BenchSeries Update = new(SplitCapacity), Between = new(SplitCapacity);
        }
        private const int SplitCapacity = 65536;

        private static Span GetOrAdd(string name)
        {
            if (!Spans.TryGetValue(name, out var span))
            {
                span = new Span();
                for (int i = 0; i < _frames; i++) span.Series.Add(0);
                for (int i = 0; i < _updateFrames; i++) span.Update.Add(0);
                for (int i = 0; i < _betweenFrames; i++) span.Between.Add(0);
                Spans.Add(name, span);
            }
            span.Seen = true;
            return span;
        }

        public static long Begin()
        {
            if (!On) return 0;
            if (Allocs && _allocDepth < AllocStack.Length) AllocStack[_allocDepth++] = Allocation.AllocCounter.TotalBytes();
            return System.Diagnostics.Stopwatch.GetTimestamp();
        }

        public static void End(string name, long start)
        {
            if (!On || start == 0) return;
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            var span = GetOrAdd(name);
            span.ThisFrame += ticks;
            if (Allocs && _allocDepth > 0)
            {
                long bytes = Allocation.AllocCounter.Since(AllocStack[--_allocDepth]);
                if (bytes > 0) span.Bytes += bytes;
            }
        }

        /// <summary>Lane B77: adds accumulated Stopwatch ticks for <paramref name="name"/> (avoids per-item lookup in inner loops).</summary>
        public static void AddTicks(string name, long ticks)
        {
            if (!On || ticks <= 0) return;
            GetOrAdd(name).ThisFrame += ticks;
        }

        /// <summary>Appends this frame's spans of at least <paramref name="minMs"/> (before <see cref="EndFrame(bool?)"/>).</summary>
        internal static void Describe(System.Text.StringBuilder into, double minMs)
        {
            foreach (var kv in Spans)
            {
                double ms = kv.Value.ThisFrame * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms >= minMs) into.Append(" probe/").Append(kv.Key).Append(' ').Append(ms.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Closes a frame: every span's time this frame becomes one sample (0 where it did not run).</summary>
        /// <remarks>Lane B76/B77: with <paramref name="update"/>, the sample also counts as an update frame's (true) or a
        /// frame between's (false).</remarks>
        internal static void EndFrame(bool? update = null)
        {
            _allocDepth = 0;
            _frames++;
            if (update == true) _updateFrames++;
            else if (update == false) _betweenFrames++;
            foreach (var span in Spans.Values)
            {
                double ms = span.ThisFrame * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                span.Series.Add(ms);
                if (update == true) span.Update.Add(ms);
                else if (update == false) span.Between.Add(ms);
                span.Ticks += span.ThisFrame;
                span.ThisFrame = 0;
            }
        }

        internal static void Report(System.Collections.Generic.List<BenchCost> into, int frames)
        {
            foreach (var kv in Spans)
            {
                if (!kv.Value.Seen) continue;
                var all = kv.Value.Series.Dist();
                var upd = kv.Value.Update.Dist();
                var btw = kv.Value.Between.Dist();
                into.Add(new BenchCost
                {
                    marker = "probe/" + kv.Key,
                    alloc_bytes_per_frame = Allocs ? kv.Value.Bytes / (double)System.Math.Max(frames, 1) : -1,
                    ms_per_frame = kv.Value.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / System.Math.Max(frames, 1),
                    sampled_frames = kv.Value.Series.Count,
                    p95_ms = all.p95,
                    p99_ms = all.p99,
                    update_frames = upd,
                    between_frames = btw,
                    update_mean_ms = upd.mean,
                    update_p95_ms = upd.p95,
                    update_p99_ms = upd.p99,
                    between_mean_ms = btw.mean,
                    between_p95_ms = btw.p95,
                    between_p99_ms = btw.p99,
                });
            }
        }
    }
}
