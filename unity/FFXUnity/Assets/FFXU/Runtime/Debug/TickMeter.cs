using System;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The game's ticks per second over short windows, from samples of the tick counter (B408). The HUD samples
    /// <see cref="FfxGame.SnapshotTick"/> every display frame; a window of <see cref="WindowSeconds"/> smooths the
    /// 30 Hz counter into one plot bar (at 1× a bar covers ~7.5 ticks). A counter that goes backwards (a load or a
    /// wrap) clears the history instead of showing a negative rate.
    /// </summary>
    public sealed class TickMeter
    {
        public const int Capacity = FrameHistory.Capacity;
        /// <summary>Each plot bar is the rate over this much real time.</summary>
        public const float WindowSeconds = .25f;
        // A ring of the last 240 closed windows; _next is where the next one goes.
        private readonly float[] _samples = new float[Capacity]; // ticks per second
        private readonly float[] _expecteds = new float[Capacity]; // the ticks/s each window was expected to run at
        private float _expected; // the expected ticks/s of the latest reading
        private int _count, _next;
        private long _lastTicks;
        private double _lastTime;
        private bool _has;

        public int Count => _count;

        public void Reset()
        {
            _count = _next = 0;
            _has = false;
            _lastTicks = 0;
        }

        /// <summary>One display frame's counter reading at <paramref name="time"/> (any monotonic seconds clock).</summary>
        public void Sample(long ticks, double time)
        {
            if (!_has)
            {
                _lastTicks = ticks;
                _lastTime = time;
                _has = true;
                return;
            }
            if (ticks < _lastTicks)
            {
                // A load (or a wrapped counter) restarted the ticks: the old history is another run's.
                Reset();
                _lastTicks = ticks;
                _lastTime = time;
                _has = true;
                return;
            }
            double dt = time - _lastTime;
            if (dt < WindowSeconds) return;
            float rate = dt > 0 ? (float)((ticks - _lastTicks) / dt) : 0f;
            if (rate < 0 || float.IsNaN(rate) || float.IsInfinity(rate)) rate = 0f;
            _samples[_next] = Mathf.Clamp(rate, 0f, 999f);
            _expecteds[_next] = _expected;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
            _lastTicks = ticks;
            _lastTime = time;
        }

        /// <summary>
        /// One display frame's counter reading with the ticks/s the game was expected to run at while it was taken
        /// (0 while paused). Review seam (FpsTicksTests) for the expected rate each window is judged against.
        /// </summary>
        public void Sample(long ticks, double time, float expectedRate)
        {
            _expected = expectedRate;
            Sample(ticks, time);
        }

        /// <summary>Ends the open window where it is: the next reading starts a fresh one.</summary>
        public void RestartWindow() => _has = false;

        /// <summary>Where sample <paramref name="i"/> (oldest first) sits in the ring.</summary>
        private int Slot(int i) => (Capacity + _next - _count + i) % Capacity;

        /// <summary>The ticks/s that sample <paramref name="i"/> was expected to run at.</summary>
        public float ExpectedAt(int i) => (uint)i < (uint)_count
            ? _expecteds[Slot(i)]
            : throw new ArgumentOutOfRangeException(nameof(i));

        /// <summary>Sample <paramref name="i"/> ticks/s, oldest first.</summary>
        public float this[int i] => (uint)i < (uint)_count
            ? _samples[Slot(i)]
            : throw new ArgumentOutOfRangeException(nameof(i));

        /// <summary>Mean ticks/s over the last <paramref name="seconds"/> (the HUD's ~0.5 s, like FPS).</summary>
        public float RateOver(float seconds)
        {
            int want = Mathf.Max(1, Mathf.CeilToInt(seconds / WindowSeconds));
            int n = Math.Min(want, _count);
            if (n == 0) return 0f;
            double sum = 0;
            for (int i = _count - n; i < _count; i++) sum += _samples[Slot(i)];
            return (float)(sum / n);
        }
    }

    /// <summary>What the ticks/s tab needs besides the samples: the expected rate and the stall colour.</summary>
    public static class TickMath
    {
        /// <summary>The game's ticks per second at the given running speed (30 at ×1, ~60 at ×2, ~120 at ×4).</summary>
        public static float ExpectedRate(float runningSpeed) => 30f * Mathf.Max(0f, runningSpeed);

        /// <summary>
        /// Bar colour against the expected rate: green at the expected rate and above, amber under ~80%,
        /// red under ~50% (a stall). A stopped or unknown speed draws green — nothing is implied by a pause.
        /// </summary>
        public static Color32 BarColor(float rate, float expectedRate)
        {
            if (expectedRate < 1f) return TickColorFast;
            float f = rate / expectedRate;
            return f >= .8f ? TickColorFast : f >= .5f ? TickColorGood : TickColorSlow;
        }

        internal static readonly Color32 TickColorFast = new Color32(112, 223, 161, 255);
        internal static readonly Color32 TickColorGood = new Color32(255, 208, 103, 255);
        internal static readonly Color32 TickColorSlow = new Color32(255, 113, 108, 255);
    }
}
