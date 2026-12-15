using System;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The game's ticks per second over short windows, from samples of the tick counter (B408). The HUD samples
    /// <see cref="FfxGame.SnapshotTick"/> every display frame; each window of <see cref="WindowSeconds"/> becomes one
    /// plot bar (at 1× about 7.5 ticks), and the number is the rate over the last half second, counted from the
    /// readings themselves. A counter that goes backwards (a load or a wrap) clears the history instead of showing a
    /// negative rate.
    /// </summary>
    public sealed class TickMeter
    {
        public const int Capacity = FrameHistory.Capacity;
        /// <summary>Each plot bar is the rate over this much real time.</summary>
        public const float WindowSeconds = .25f;

        /// <summary>
        /// One closed window: the readings where it began and ended, its rate, and the ticks/s it was expected to run
        /// at.
        /// </summary>
        private struct Window
        {
            internal long TicksA, TicksB;
            internal double TimeA, TimeB;
            internal float Rate, Expected;
        }

        // A ring of the last 240 closed windows (a minute of them at 1×); _next is where the next one goes.
        private readonly Window[] _windows = new Window[Capacity];
        private int _count, _next;
        // The latest reading, and where the window that is still open began.
        private long _lastTicks, _openTicks;
        private double _lastTime, _openTime;
        private float _openExpected;
        private bool _has;

        public int Count => _count;

        public void Reset()
        {
            _count = _next = 0;
            _has = false;
        }

        /// <summary>
        /// Ends the open window where it is and keeps nothing of it: the next reading starts a fresh one, so no
        /// window spans a pause, a resume, or anything else that changed in between.
        /// </summary>
        public void RestartWindow() => _has = false;

        /// <summary>
        /// One display frame's counter reading at <paramref name="time"/> (any monotonic seconds clock), with the
        /// ticks/s the game was expected to run at while it was taken (0 while paused). Nothing is allocated.
        /// </summary>
        public void Sample(long ticks, double time, float expectedRate)
        {
            if (!_has)
            {
                // The counter can have gone backwards since the last reading (a load) while no window was open.
                if (_count > 0 && ticks < _lastTicks) Reset();
                Open(ticks, time, expectedRate);
                return;
            }
            if (ticks < _lastTicks)
            {
                // A load (or a wrapped counter) restarted the ticks: the old history is another run's.
                Reset();
                Open(ticks, time, expectedRate);
                return;
            }
            _lastTicks = ticks;
            _lastTime = time;
            if (expectedRate < _openExpected) _openExpected = expectedRate;
            if (time - _openTime < WindowSeconds) return;
            ref Window w = ref _windows[_next];
            w.TicksA = _openTicks;
            w.TimeA = _openTime;
            w.TicksB = ticks;
            w.TimeB = time;
            w.Rate = Mathf.Clamp((float)((ticks - _openTicks) / (time - _openTime)), 0f, 999f);
            w.Expected = _openExpected;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
            Open(ticks, time, expectedRate);
        }

        private void Open(long ticks, double time, float expectedRate)
        {
            _openTicks = _lastTicks = ticks;
            _openTime = _lastTime = time;
            _openExpected = expectedRate;
            _has = true;
        }

        /// <summary>Where sample <paramref name="i"/> (oldest first) sits in the ring.</summary>
        private int Slot(int i) => (Capacity + _next - _count + i) % Capacity;

        /// <summary>Sample <paramref name="i"/> ticks/s, oldest first: one window of <see cref="WindowSeconds"/>.</summary>
        public float this[int i] => (uint)i < (uint)_count
            ? _windows[Slot(i)].Rate
            : throw new ArgumentOutOfRangeException(nameof(i));

        /// <summary>
        /// The ticks/s that sample <paramref name="i"/> was expected to run at: 0 while the game was paused, and for
        /// a window with a speed change in it the slower of the two, so that no such window reads as a stall.
        /// </summary>
        public float ExpectedAt(int i) => (uint)i < (uint)_count
            ? _windows[Slot(i)].Expected
            : throw new ArgumentOutOfRangeException(nameof(i));

        /// <summary>
        /// Ticks per second over the <paramref name="seconds"/> before the latest reading, counted from the readings
        /// themselves: a stall shows in it at once, without waiting for a window to close. Less history than asked
        /// for (the card has just been shown) gives the rate over what there is.
        /// </summary>
        public float RateOver(float seconds)
        {
            if (!_has || seconds <= 0) return 0f;
            double from = _lastTime - seconds;
            long ticks = _lastTicks;
            double time = _lastTime;
            double start = _openTime;
            long startTicks = _openTicks;
            for (int i = _count - 1; ; i--)
            {
                if (from >= start)
                {
                    // The span begins inside this window: take the reading there, between its two in proportion.
                    double span = time - start;
                    if (span > 0)
                    {
                        ticks = startTicks + (long)((ticks - startTicks) * (from - start) / span);
                        time = from;
                    }
                    break;
                }
                // The whole window is inside the span: step back to where it began.
                ticks = startTicks;
                time = start;
                if (i < 0) break;
                ref Window w = ref _windows[Slot(i)];
                start = w.TimeA;
                startTicks = w.TicksA;
            }
            return time < _lastTime ? (float)((_lastTicks - ticks) / (_lastTime - time)) : 0f;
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
