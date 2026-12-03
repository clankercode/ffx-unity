using System;

namespace FFXU.Runtime
{
    [Serializable]
    public sealed class BenchReport
    {
        public string scene = "", gpu = "", graphics_api = "", level = "";
        public int width, height, frames, over_6_25_ms, over_10_ms, over_16_7_ms;
        public int logical_cpus;
        public double load_1m_start = -1, load_1m_end = -1;
        public BenchCost[] main_thread_costs = Array.Empty<BenchCost>();
        public int gc_gen0, gc_gen1, gc_gen2;
        public float fps, mean_ms, p50_ms, p99_ms, max_ms;
        // Negative means unavailable; a missing profiler counter is not a zero cost.
        public double main_thread_ms = -1, draw_calls = -1, gpu_ms = -1, seconds;
    }

    [Serializable]
    public sealed class BenchCost
    {
        public string marker = "";
        public double ms_per_frame;
        public int sampled_frames;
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
