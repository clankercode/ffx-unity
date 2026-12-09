#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B182 (owner report 2026-12-09 22:35, "framey while it fills and the S.Lv bars rise"): a shown value that
    /// follows a count the game moves once per update. The updates come 30 or 60 a second, and at ×2 often two in one
    /// frame and none in the next. The old ease (<see cref="Legacy"/>) ran toward each new value and slowed down before the
    /// next one came, so the bars and the amounts moved in steps at the update rate however fast the screen drew.
    /// This one moves at the count's own speed, measured over the last <see cref="Window"/> seconds of updates, so every
    /// frame moves by about the same amount. It catches up when it falls behind (never more than about
    /// <see cref="CatchUp"/> late), and a jump (a skipped count) or a drop shows at once, as the game does.
    /// One per bar or amount, made once: nothing here allocates after construction.
    /// </summary>
    internal sealed class CountFollow
    {
        /// <summary>How far back the count's speed is measured, and the least span that gives one.</summary>
        internal const float Window = 0.25f, MinSpan = 0.05f;
        /// <summary>The catch-up time: behind by more than the speed covers in this, it closes the gap faster.</summary>
        internal const float CatchUp = 0.1f;
        /// <summary>A step bigger than this is a skip: shown at once.</summary>
        internal const float SkipStep = 0.35f;
        /// <summary>The old ease's time constant and its longest lag (for <c>--results-legacy</c> measurements).</summary>
        private const float LegacyEase = 0.04f, LegacyMaxLag = 0.15f;
        /// <summary>Ring buffer capacity: 32 samples covers the full 0.25 s window even at ×4 (120 updates/s).</summary>
        private const int Samples = 32;

        /// <summary>
        /// <c>--results-legacy</c>: the ease before lane B182, kept so one build measures both (the fill check's
        /// before/after). Not a setting.
        /// </summary>
        internal static bool Legacy;

        private readonly double[] _at = new double[Samples], _value = new double[Samples];
        private int _head, _count;
        private double _clock, _shown = -1.0, _rate, _catch;
        private float _since;

        internal float Shown => _shown < 0.0 ? -1f : (float)_shown;
        internal float Target { get; private set; }
        internal bool Fresh => _shown < 0.0;

        internal void Reset()
        {
            _shown = -1.0; Target = 0f; _clock = 0.0; _rate = 0.0; _catch = 0.0; _since = 0f; _head = 0; _count = 0;
        }

        /// <summary>The game's newest value (once per update; more than once in a frame is fine).</summary>
        internal void Aim(float target)
        {
            if (_shown < 0.0 || Math.Abs(target - Target) > SkipStep || !Legacy && target < _shown)
            {
                _shown = target; Target = target; _rate = 0.0; _catch = 0.0; _since = 0f; _count = 0;
                Sample(target);
                return;
            }
            if (target == Target) return;
            Target = target;
            _since = 0f;
            Sample(target);
            _rate = Rate();
            // the speed that closes this gap in the catch-up time, held until the next value (an even step, no ease)
            _catch = Math.Abs(Target - _shown) / CatchUp;
        }

        /// <summary>One frame: <paramref name="dt"/> seconds since the last.</summary>
        internal void Step(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            _clock += dt;
            if (_shown < 0.0 || _shown == Target) return;
            double gap = Target - _shown;
            if (Legacy)
            {
                _since += dt;
                double k = 1.0 - Math.Exp(-dt / LegacyEase);
                _shown = _since >= LegacyMaxLag || Math.Abs(gap) < 0.0005 ? Target : _shown + gap * k;
                return;
            }
            if (Math.Abs(gap) < 0.0005) { _shown = Target; return; }
            // the count's speed, or faster when behind by more than it covers in the catch-up time
            double speed = Math.Max(Math.Abs(_rate), _catch);
            double step = speed * dt;
            _shown = step >= Math.Abs(gap) ? Target : _shown + Math.Sign(gap) * step;
        }

        private void Sample(double value)
        {
            _at[_head] = _clock; _value[_head] = value;
            _head = (_head + 1) % Samples;
            if (_count < Samples) _count++;
        }

        /// <summary>Units per second over the samples of the last <see cref="Window"/> (0 when they span too little).</summary>
        private double Rate()
        {
            int newest = (_head + Samples - 1) % Samples, oldest = newest;
            for (int i = 1; i < _count; i++)
            {
                int j = (newest + Samples - i) % Samples;
                if (_clock - _at[j] > Window) break;
                oldest = j;
            }
            double span = _at[newest] - _at[oldest];
            return span < MinSpan ? 0.0 : (_value[newest] - _value[oldest]) / span;
        }
    }
}
