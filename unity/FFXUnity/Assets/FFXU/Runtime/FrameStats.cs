using System;
using FFXU.Runtime.Effects;

namespace FFXU.Runtime
{
    /// <summary>Rolling display-frame timings in milliseconds; no allocations after construction.</summary>
    public sealed class FrameStats
    {
        private readonly float[] _ring, _sorted;
        private int _next;
        private double _sum;
        private bool _dirty;
        public int Count { get; private set; }
        public float Mean => Count == 0 ? 0 : (float)(_sum / Count);
        public float Fps => Mean > 0 ? 1000 / Mean : 0;
        public float P50 => Percentile(.50);
        public float P99 => Percentile(.99);
        public float Max => Percentile(1);
        /// <summary>The newest sample in milliseconds (0 before the first).</summary>
        public float Last { get; private set; }

        public FrameStats(int capacity = 240)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _ring = new float[capacity]; _sorted = new float[capacity];
        }

        /// <summary>Records an unscaled frame delta in seconds.</summary>
        public void Add(float deltaSeconds)
        {
            float ms = deltaSeconds * 1000;
            if (ms <= 0 || float.IsNaN(ms) || float.IsInfinity(ms)) return;
            if (Count == _ring.Length) _sum -= _ring[_next];
            else Count++;
            _sum += ms;
            Last = ms;
            _ring[_next] = ms;
            if (++_next == _ring.Length) _next = 0;
            _dirty = true;
        }

        public void Clear() { Count = 0; _next = 0; _sum = 0; _dirty = false; Last = 0; }

        private float Percentile(double rank)
        {
            if (Count == 0) return 0;
            if (_dirty)
            {
                Array.Copy(_ring, _sorted, Count);
                FloatSort.Sort(_sorted, Count); // lane B315: in place, no comparer a call (as "no allocations" says)
                _dirty = false;
            }
            return _sorted[(int)Math.Ceiling(rank * Count) - 1];
        }
    }
}
