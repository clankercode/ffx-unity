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
        public double gc_alloc_kb_per_frame = -1;
    }

    [Serializable]
    public sealed class BenchCost
    {
        public string marker = "";
        public double ms_per_frame;
        public int sampled_frames;
        // lane B71: the system's own p99 over the frames it ran (ms), -1 when not kept
        public double p99_ms = -1;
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

        /// <summary>Adds one sample (ms); negatives, NaN and infinities are dropped. False when full.</summary>
        public bool Add(double ms)
        {
            if (Count == _values.Length) return false;
            if (ms < 0 || double.IsNaN(ms) || double.IsInfinity(ms)) return true;
            _values[Count++] = (float)ms;
            return true;
        }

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
