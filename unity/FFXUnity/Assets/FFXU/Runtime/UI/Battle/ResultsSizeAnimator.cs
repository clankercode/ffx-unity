#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B314: one-curve retargetable size/value animator for the battle results screen.
    /// Uses one cubic Hermite ease-in-out curve (<c>3t^2 - 2t^3</c> from rest) throughout. Retargeting mid-way keeps
    /// exact position continuity (no jump), preserves same-direction velocity up to <see cref="MaxNormSlope"/> (so it
    /// stays strictly monotonic with zero overshoot), clamps each real-time step to <see cref="MaxStepDt"/> so a
    /// frame-rate drop never leaps across the curve, settles exactly on <see cref="Target"/>, and allocates nothing.
    /// </summary>
    internal struct ResultsSizeAnimator
    {
        /// <summary>Shared duration (seconds, real time) used across the results screen's size and layout transitions.</summary>
        internal const float DefaultDuration = 0.30f;
        /// <summary>Maximum real-time step per frame (1/45 s) so a frame-rate drop never leaps across the curve.</summary>
        internal const float MaxStepDt = 1f / 45f;
        /// <summary>Tolerance within which a target or remaining distance is treated as settled.</summary>
        internal const float Epsilon = 0.01f;
        /// <summary>Upper bound on the normalised derivative h'(t) across [0, 1] for all k in [0, 1.5].</summary>
        internal const float MaxNormSlope = 1.5f;

        private float _from, _target, _value, _elapsed, _duration, _k;
        private bool _active, _initialized;

        internal float Value => _value;
        internal float Target => _target;
        internal bool Active => _active;
        internal bool Initialized => _initialized;
        internal float Duration => _duration > 0f ? _duration : DefaultDuration;

        /// <summary>Current velocity in units per second (0 when settled).</summary>
        internal float Velocity
        {
            get
            {
                if (!_active || _duration <= 0f) return 0f;
                float t = _elapsed / _duration;
                if (t <= 0f) return (_target - _from) * _k / _duration;
                if (t >= 1f) return 0f;
                float dh = 3f * (_k - 2f) * t * t + 2f * (3f - 2f * _k) * t + _k;
                return (_target - _from) * dh / _duration;
            }
        }

        /// <summary>
        /// Upper bound on the distance this animator's curve can move in a single step of <paramref name="dt"/> seconds.
        /// Returns 0 once settled.
        /// </summary>
        internal float MaxCurveStep(float dt)
        {
            if (!_active) return 0f;
            float clamped = ClampDt(dt);
            return Math.Abs(_target - _from) * MaxNormSlope * (clamped / Duration);
        }

        /// <summary>Clears state so the next <see cref="Snap"/> or <see cref="SetTarget"/> establishes the starting value.</summary>
        internal void Reset()
        {
            _from = _target = _value = _elapsed = _k = 0f;
            _duration = DefaultDuration;
            _active = false;
            _initialized = false;
        }

        /// <summary>Sets value and target immediately with no active animation (for initial layout before visible).</summary>
        internal void Snap(float value, float duration = DefaultDuration)
        {
            _from = _target = _value = value;
            _elapsed = 0f;
            _k = 0f;
            _duration = duration > 0f ? duration : DefaultDuration;
            _active = false;
            _initialized = true;
        }

        /// <summary>
        /// Aims smoothly toward <paramref name="target"/> over <paramref name="duration"/> seconds of real time.
        /// If uninitialized, snaps to <paramref name="target"/>. If already aiming at <paramref name="target"/> within
        /// <see cref="Epsilon"/>, leaves the running curve undisturbed.
        /// </summary>
        internal void SetTarget(float target, float duration = DefaultDuration)
        {
            float dur = duration > 0f ? duration : DefaultDuration;
            if (!_initialized)
            {
                Snap(target, dur);
                return;
            }
            if (Math.Abs(target - _target) <= Epsilon)
                return;

            float span = target - _value;
            if (Math.Abs(span) <= Epsilon)
            {
                _from = _target = _value = target;
                _elapsed = 0f;
                _k = 0f;
                _duration = dur;
                _active = false;
                return;
            }

            float vel = Velocity;
            float k = 0f;
            if ((vel > 0f && span > 0f) || (vel < 0f && span < 0f))
            {
                k = vel * dur / span;
                if (k < 0f) k = 0f;
                else if (k > MaxNormSlope) k = MaxNormSlope;
            }

            _from = _value;
            _target = target;
            _elapsed = 0f;
            _duration = dur;
            _k = k;
            _active = true;
        }

        /// <summary>
        /// Steps forward by real-time <paramref name="dt"/> seconds (clamped to <see cref="MaxStepDt"/>).
        /// Returns true when <see cref="Value"/> changed; false once settled (so callers skip layout/style writes).
        /// </summary>
        internal bool Step(float dt)
        {
            if (!_active) return false;
            float step = ClampDt(dt);
            if (step <= 0f) return false;

            _elapsed += step;
            if (_elapsed >= _duration)
            {
                _value = _target;
                _from = _target;
                _elapsed = _duration;
                _k = 0f;
                _active = false;
                return true;
            }

            float t = _elapsed / _duration;
            _value = _from + (_target - _from) * EvalCurve(t, _k);
            return true;
        }

        /// <summary>Cubic Hermite ease-in-out: h(0)=0, h(1)=1, h'(0)=k, h'(1)=0 (k=0 is 3t^2 - 2t^3).</summary>
        internal static float EvalCurve(float t, float k = 0f)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float t2 = t * t;
            float t3 = t2 * t;
            return (k - 2f) * t3 + (3f - 2f * k) * t2 + k * t;
        }

        internal static float ClampDt(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return 0f;
            return dt > MaxStepDt ? MaxStepDt : dt;
        }

        /// <summary>
        /// Opacity gate for a growing/shrinking row's inner body: stays 0 while the clip slot is too narrow to hold
        /// the text cleanly (preventing clipped glyphs), eases along the shared Hermite curve across
        /// [<paramref name="fadeStart"/>, <paramref name="fadeEnd"/>], and stays 1 at or above <paramref name="fadeEnd"/>
        /// (so dense &lt;-&gt; normal height changes never dip opacity).
        /// </summary>
        internal static float RowContentOpacity(float height, float fadeStart, float fadeEnd)
        {
            if (height <= fadeStart) return 0f;
            if (height >= fadeEnd || fadeEnd <= fadeStart) return 1f;
            return EvalCurve((height - fadeStart) / (fadeEnd - fadeStart));
        }
    }
}
