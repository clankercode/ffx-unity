// FFXU (lane B463b, airship-map-design): the looks' motion and colour arithmetic: eased tweens (never linear) and
// WCAG contrast, kept pure so the EditMode tests pin them.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal enum LookCurve
    {
        OutCubic,
        InOutCubic,
        InOutQuad,
        OutBack,
    }

    internal static class LookEase
    {
        public static float Apply(LookCurve curve, float t)
        {
            t = Mathf.Clamp01(t);
            switch (curve)
            {
                case LookCurve.OutCubic:
                {
                    float u = 1f - t;
                    return 1f - u * u * u;
                }
                case LookCurve.InOutCubic:
                    return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;
                case LookCurve.InOutQuad:
                    return t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) * 0.5f;
                default:
                {
                    // A small overshoot (about 4 %) for things that land: a pin set down, a flag raised.
                    const float s = 1.2f;
                    float u = t - 1f;
                    return 1f + (s + 1f) * u * u * u + s * u * u;
                }
            }
        }
    }

    /// <summary>A value eased from where it is to a target over a duration on the look's own clock. Retargeting
    /// mid-way starts from the current value, so a state change never jumps.</summary>
    internal struct LookTween
    {
        private float _from, _to, _start, _end, _duration;
        private LookCurve _curve;

        public float Target => _to;

        public void Snap(float value)
        {
            _from = _to = value;
            _duration = 0f;
        }

        public void To(float target, float now, float duration, LookCurve curve)
        {
            if (Mathf.Approximately(target, _to)) return;
            _from = Value(now);
            _to = target;
            _start = now;
            _duration = Mathf.Max(0f, duration);
            _end = now + _duration;
            _curve = curve;
        }

        // Both ask "has the clock reached the end time?" against one stored end, never "now - start >= duration": on
        // a float clock 0.7f - 0.2f is 0.49999997, so a tween from 0.2 s for 0.5 s was not settled at 0.7 s (the
        // EditMode test), and the stage kept drawing a frame longer than its labels moved.
        public float Value(float now)
        {
            if (_duration <= 0f || now >= _end) return _to;
            float t = (now - _start) / _duration;
            return Mathf.LerpUnclamped(_from, _to, LookEase.Apply(_curve, t));
        }

        public bool Settled(float now) => _duration <= 0f || now >= _end;
    }

    internal static class LookColour
    {
        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        public static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        /// <summary>WCAG relative luminance of an sRGB colour.</summary>
        public static float Luminance(Color c) => 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);

        /// <summary>WCAG contrast ratio of two opaque sRGB colours (1..21).</summary>
        public static float Contrast(Color a, Color b)
        {
            float la = Luminance(a), lb = Luminance(b);
            return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
        }

        /// <summary>A colour drawn at <paramref name="alpha"/> over an opaque ground, as the eye sees it (sRGB blend, as
        /// UI Toolkit blends).</summary>
        public static Color Over(Color top, float alpha, Color ground) => new Color(
            Mathf.Lerp(ground.r, top.r, alpha), Mathf.Lerp(ground.g, top.g, alpha), Mathf.Lerp(ground.b, top.b, alpha), 1f);

        private static float Linear(float v) => v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
    }
}
