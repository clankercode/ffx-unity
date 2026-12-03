using System;

namespace FFXU.Runtime
{
    /// <summary>Chronological samples for the graph alongside B2's rolling statistics.</summary>
    public sealed class FrameHistory
    {
        public const int Capacity = 240;
        private readonly float[] _samples = new float[Capacity];
        private int _next;
        public FrameStats Stats { get; } = new FrameStats(Capacity);

        public void Add(float seconds)
        {
            float ms = seconds * 1000;
            if (ms <= 0 || float.IsNaN(ms) || float.IsInfinity(ms)) return;
            Stats.Add(seconds);
            _samples[_next] = ms;
            _next = (_next + 1) % Capacity;
        }

        public float this[int i] => (uint)i < (uint)Stats.Count
            ? _samples[(Capacity + _next - Stats.Count + i) % Capacity]
            : throw new ArgumentOutOfRangeException(nameof(i));
    }
}
