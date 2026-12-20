// FFXU (lane B320, boss-bars / API 14): pure deterministic real-time animations, geometry, and layout math for HUD elements.
// Adapts the animation curves, palettes, and layout rules of fflocal-boxbars (Unlicense OR CC0-1.0). Zero per-frame heap allocations.
using System;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>Color math and geometry helpers for chamfered blades, clipping, and deterministic PRNG.</summary>
    public static class HudGeom
    {
        public static float Clamp01(double x) => x <= 0.0 ? 0f : x >= 1.0 ? 1f : (float)x;
        public static float Smooth(double p) { float x = Clamp01(p); return x * x * (3f - 2f * x); }
        public static float EaseOutCubic(double p) { float x = Clamp01(p); float u = 1f - x; return 1f - u * u * u; }
        public static float EaseInOutCubic(double p)
        {
            float q = Clamp01(p);
            return q < 0.5f ? 4f * q * q * q : 1f - (float)Math.Pow(-2.0 * q + 2.0, 3.0) * 0.5f;
        }

        public static float Luma(uint rgb) =>
            0.2126f * ((rgb >> 16) & 0xFF) + 0.7152f * ((rgb >> 8) & 0xFF) + 0.0722f * (rgb & 0xFF);

        public static uint MixRgb(uint a, uint b, float t)
        {
            t = Clamp01(t);
            int ar = (int)((a >> 16) & 0xFF), ag = (int)((a >> 8) & 0xFF), ab = (int)(a & 0xFF);
            int br = (int)((b >> 16) & 0xFF), bg = (int)((b >> 8) & 0xFF), bb = (int)(b & 0xFF);
            uint r = (uint)Mathf.Clamp(Mathf.RoundToInt(ar + (br - ar) * t), 0, 255);
            uint g = (uint)Mathf.Clamp(Mathf.RoundToInt(ag + (bg - ag) * t), 0, 255);
            uint bl = (uint)Mathf.Clamp(Mathf.RoundToInt(ab + (bb - ab) * t), 0, 255);
            return (r << 16) | (g << 8) | bl;
        }

        public static Color32 Rgb(uint rgb, float alpha = 1f) =>
            new Color32((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF),
                (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));

        /// <summary>Double-pointed tapered hexagon blade vertices (6 points, clockwise).</summary>
        public static void Blade(Vector2[] dst, float x0, float x1, float y0, float y1, float tip, float grow = 0f)
        {
            float m = (y0 + y1) * 0.5f;
            float g = grow, gt = grow * (4f / 3f);
            float t = Mathf.Min(tip, Mathf.Max(0f, (x1 - x0) * 0.48f));
            dst[0] = new Vector2(x0 - gt, m);
            dst[1] = new Vector2(x0 + t - g / 3f, y0 - g);
            dst[2] = new Vector2(x1 - t + g / 3f, y0 - g);
            dst[3] = new Vector2(x1 + gt, m);
            dst[4] = new Vector2(x1 - t + g / 3f, y1 + g);
            dst[5] = new Vector2(x0 + t - g / 3f, y1 + g);
        }

        /// <summary>Overdrive halo outline with independent top/bottom clamping so it never crosses adjacent bars.</summary>
        public static void HaloBlade(Vector2[] dst, float x0, float x1, float y0, float y1, float tip, float up, float down, float side)
        {
            float m = (y0 + y1) * 0.5f;
            float gt = side * (4f / 3f);
            float t = Mathf.Min(tip, Mathf.Max(0f, (x1 - x0) * 0.48f));
            dst[0] = new Vector2(x0 - gt, m);
            dst[1] = new Vector2(x0 + t - up / 3f, y0 - up);
            dst[2] = new Vector2(x1 - t + up / 3f, y0 - up);
            dst[3] = new Vector2(x1 + gt, m);
            dst[4] = new Vector2(x1 - t + down / 3f, y1 + down);
            dst[5] = new Vector2(x0 + t - down / 3f, y1 + down);
        }

        /// <summary>Slanted parallelogram vertices (4 points, clockwise) for co-boss row plates.</summary>
        public static void Slanted(Vector2[] dst, float x0, float x1, float y0, float y1, float slant)
        {
            dst[0] = new Vector2(x0 + slant, y0);
            dst[1] = new Vector2(x1, y0);
            dst[2] = new Vector2(x1 - slant, y1);
            dst[3] = new Vector2(x0, y1);
        }

        /// <summary>Half-height of a tapered blade at x (narrows to 0 at points x0/x1).</summary>
        public static float HalfHeightAt(float x0, float x1, float x, float tip, float halfH)
        {
            if (x < x0 || x > x1) return 0f;
            if (tip <= 0f) return halfH;
            return halfH * Mathf.Clamp01(Mathf.Min(x - x0, x1 - x) / tip);
        }

        /// <summary>True when <paramref name="pt"/> lies inside the tapered blade polygon (points included).</summary>
        public static bool PointInBlade(Vector2 pt, float x0, float x1, float y0, float y1, float tip, float eps = 0.02f)
        {
            if (pt.x < x0 - eps || pt.x > x1 + eps) return false;
            float cx = Mathf.Clamp(pt.x, x0, x1);
            float ym = (y0 + y1) * 0.5f;
            float hh = HalfHeightAt(x0, x1, cx, tip, (y1 - y0) * 0.5f);
            return Mathf.Abs(pt.y - ym) <= hh + eps;
        }

        /// <summary>
        /// Computes a deterministic ember chip spark clipped strictly inside the blade polygon (including tapered tips),
        /// returning false when the chip slice at that spark's X is too narrow to hold the spark and its halo inside.
        /// </summary>
        public static bool TryClipChipSparkToBlade(int index, double nowSec, float fx, float cx,
            float x0, float x1, float y0, float y1, float tip, float s,
            out float outX, out float outY, out float outR, out float outHaloR, out float outAlpha, out bool outHot)
        {
            outX = outY = outR = outHaloR = outAlpha = 0f;
            outHot = false;
            float lo = Mathf.Max(x0, fx);
            float hi = Mathf.Min(x1, cx);
            if (hi - lo <= 1f) return false;

            var raw = HudSparks.ChipSparkInBlade(index, nowSec, lo, hi, y0, y1, s);
            if (raw.A <= 0.01f) return false;

            float x = Mathf.Clamp(raw.X, lo, hi);
            float ym = (y0 + y1) * 0.5f;
            float halfH = (y1 - y0) * 0.5f;
            float hh = HalfHeightAt(x0, x1, x, tip, halfH);
            if (hh < 1.2f) return false;

            float r = Mathf.Min(Mathf.Max(0.75f, raw.R), hh * 0.55f);
            float haloR = Mathf.Min(raw.R * 2.0f, hh * 0.95f);
            // Ensure horizontal span of the halo also fits inside the tapered slopes at x +/- haloR
            float hhL = HalfHeightAt(x0, x1, x - haloR, tip, halfH);
            float hhR = HalfHeightAt(x0, x1, x + haloR, tip, halfH);
            float safeH = Mathf.Min(hh, Mathf.Min(hhL, hhR));
            if (safeH < 0.8f) return false;
            haloR = Mathf.Min(haloR, safeH);
            r = Mathf.Min(r, haloR);
            float yRange = Mathf.Max(0f, safeH - haloR);
            float y = Mathf.Clamp(raw.Y, ym - yRange, ym + yRange);

            outX = x;
            outY = y;
            outR = r;
            outHaloR = haloR;
            outAlpha = raw.A;
            outHot = raw.Hot;
            return true;
        }

        /// <summary>Clips convex polygon <paramref name="poly"/> (<paramref name="count"/> verts) to vertical band [a, b].</summary>
        public static int ClipBandX(Vector2[] poly, int count, float a, float b, Vector2[] scratch, Vector2[] dst)
        {
            if (b <= a || count < 3) return 0;
            int n = ClipHalfPlane(poly, count, a, true, false, scratch);
            if (n < 3) return 0;
            int m = ClipHalfPlane(scratch, n, b, false, false, dst);
            return m >= 3 ? m : 0;
        }

        /// <summary>Clips convex polygon <paramref name="poly"/> (<paramref name="count"/> verts) to horizontal band [y0, y1].</summary>
        public static int ClipBandY(Vector2[] poly, int count, float y0, float y1, Vector2[] scratch, Vector2[] dst)
        {
            if (y1 <= y0 || count < 3) return 0;
            int n = ClipHalfPlane(poly, count, y0, true, true, scratch);
            if (n < 3) return 0;
            int m = ClipHalfPlane(scratch, n, y1, false, true, dst);
            return m >= 3 ? m : 0;
        }

        private static int ClipHalfPlane(Vector2[] src, int count, float c, bool keepGe, bool axisY, Vector2[] dst)
        {
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 p = src[i];
                Vector2 q = src[(i + 1) % count];
                float pc = axisY ? p.y : p.x;
                float qc = axisY ? q.y : q.x;
                bool pi = keepGe ? pc >= c : pc <= c;
                bool qi = keepGe ? qc >= c : qc <= c;
                if (pi && n < dst.Length) dst[n++] = p;
                if (pi != qi && n < dst.Length)
                {
                    float denom = qc - pc;
                    float t = Math.Abs(denom) > 1e-6f ? (c - pc) / denom : 0f;
                    dst[n++] = axisY
                        ? new Vector2(p.x + t * (q.x - p.x), c)
                        : new Vector2(c, p.y + t * (q.y - p.y));
                }
            }
            return n;
        }

        // Measured Cinzel-Bold A..Z em advances (from bundled Cinzel-Bold.ttf) for accurate layout and shrink-to-fit.
        private static readonly float[] CinzelUpperEm =
        {
            0.72f, 0.67f, 0.78f, 0.83f, 0.63f, 0.60f, 0.84f, 0.86f, 0.39f, 0.39f, 0.76f, 0.62f, 0.95f,
            0.86f, 0.88f, 0.66f, 0.88f, 0.75f, 0.58f, 0.67f, 0.82f, 0.73f, 0.97f, 0.73f, 0.70f, 0.66f,
        };

        /// <summary>
        /// Lane B491: the measured advance (em) of a capital A..Z in the bundled Cinzel-Bold.ttf, or NaN for any other
        /// character. <c>CinzelFontTests</c> reads the font's own <c>hmtx</c> and pins this table to it, so a font swapped
        /// under the same name, or a retyped table, fails loudly.
        /// </summary>
        public static float CinzelMeasuredAdvanceEm(char upper) =>
            upper >= 'A' && upper <= 'Z' ? CinzelUpperEm[upper - 'A'] : float.NaN;

        /// <summary>Cinzel Bold's width of one character in em (measured for A..Z, estimated for the rest).</summary>
        public static float CinzelAdvanceEm(char c)
        {
            if (c >= 'A' && c <= 'Z') return CinzelUpperEm[c - 'A'];
            if (c >= 'a' && c <= 'z') return CinzelUpperEm[c - 'a'] * 0.92f;
            if (c == ' ') return 0.25f;
            if (c == '\'' || c == ',' || c == '.' || c == ':') return 0.22f;
            if (c >= '0' && c <= '9') return 0.56f;
            return 0.66f;
        }

        /// <summary>Approximate pixel width of a HUD text string for layout and suffix alignment (zero alloc).</summary>
        public static float EstimateTextWidth(string text, float size, float ls) =>
            EstimateTextWidth(text, size, ls, false);

        /// <summary>Approximate pixel width of a HUD text string, using measured Cinzel Bold advances when <paramref name="cinzel"/> is true.</summary>
        public static float EstimateTextWidth(string text, float size, float ls, bool cinzel)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float sum = 0f;
            if (cinzel)
            {
                for (int i = 0; i < text.Length; i++)
                    sum += size * CinzelAdvanceEm(text[i]);
            }
            else
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    sum += (c == ' ' || c == ',' || c == '.' || c == ':' || c == '/') ? size * 0.25f
                         : (c >= '0' && c <= '9') ? size * 0.46f
                         : (c == 'I' || c == 'i' || c == 'l') ? size * 0.34f
                         : (c == 'W' || c == 'M') ? size * 0.80f
                         : size * 0.60f;
                }
            }
            return sum + Math.Max(0, text.Length - 1) * ls;
        }

        /// <summary>Anchor X for a float channel linked to <paramref name="tx"/> (clears right-aligned suffix).</summary>
        public static float FloatChannelAnchorX(Rect gr, ModHudText tx, float s)
        {
            float ax = tx.Align == 1 ? gr.x + gr.width * 0.5f + tx.X * s
                     : tx.Align == 2 ? gr.xMax + tx.X * s
                     : gr.x + tx.X * s;
            if (tx.Align == 2 && !string.IsNullOrEmpty(tx.Suffix))
                ax -= EstimateTextWidth(tx.Suffix, Mathf.Max(10f, tx.SuffixSize * s), 0f) + 2f * s;
            return ax;
        }
    }

    /// <summary>One frame of animated bar fractions.</summary>
    public readonly struct HudBarFrame
    {
        public readonly float Fill, Chip, Lead, Target;
        public readonly bool FormRising;
        public HudBarFrame(float fill, float chip, float lead, float target, bool formRising)
        {
            Fill = fill; Chip = chip; Lead = lead; Target = target; FormRising = formRising;
        }
    }

    /// <summary>
    /// Host-driven bar fill, lagging chip, heal preview, smooth Overdrive ease, and form refill climb on real time
    /// (seconds). Zero allocations.
    /// </summary>
    /// <summary>
    /// Lane B429: how a plate's name fits its room. A name is never cut: it squeezes (narrower letters) and, on a plate
    /// that follows a fiend and so has room to grow, the plate widens first. The owner's omeg00 report: ink plates cut
    /// "BLACK ELEMENT…" at 720p because the name was measured with generic letter widths, not Cinzel's.
    /// </summary>
    public static class HudNameFit
    {
        /// <summary>A following plate squeezes its name this far before it widens.</summary>
        public const float PreferredSqueeze = 0.85f;
        /// <summary>No name is squeezed narrower than this against its height; past it, it shrinks whole.</summary>
        public const float FloorSqueeze = 0.6f;
        /// <summary>A following plate widens to at most this many times its own width.</summary>
        public const float MaxGrow = 1.5f;

        /// <summary>The horizontal squeeze for a name of <paramref name="nameW"/> pixels in <paramref name="room"/>.</summary>
        public static float Squeeze(float nameW, float room) =>
            nameW <= room || nameW <= 0f ? 1f : Mathf.Max(FloorSqueeze, room / nameW);

        /// <summary>
        /// The name's scale to fit <paramref name="room"/> whole: width first (down to <see cref="FloorSqueeze"/>), then
        /// both ways, so the name's width x <paramref name="sx"/> never passes the room and it keeps its proportions past
        /// the floor.
        /// </summary>
        public static void Fit(float nameW, float room, out float sx, out float sy)
        {
            sx = 1f; sy = 1f;
            // review B429: a width that is not a number (or none) is not squeezed; `<=` alone lets NaN through
            if (!(nameW > 0f) || nameW <= room) return;
            // A room that is not a positive number is no room: the smallest whole name, never NaN
            if (!(room > 0f)) room = 0f;
            float fit = Mathf.Max(0.05f, room / nameW);
            sx = fit;
            sy = fit >= FloorSqueeze ? 1f : fit / FloorSqueeze;
        }

        /// <summary>
        /// The width a following plate needs so its name fits at <see cref="PreferredSqueeze"/>, between its own width and
        /// <see cref="MaxGrow"/> times it. <paramref name="room"/> is the name's room at <paramref name="width"/>; the room
        /// grows one for one with the plate.
        /// </summary>
        public static float GrownWidth(float width, float nameW, float room)
        {
            float need = nameW * PreferredSqueeze - room;
            if (need <= 0f) return width;
            return Mathf.Min(width + need, width * MaxGrow);
        }
    }

    public sealed class HudBarAnim
    {
        public const double DefaultChipHold = 0.60, DefaultChipDrain = 0.50, DefaultHealDur = 0.45;
        public const double RefillDelay = 0.90, RefillDuration = 1.70;
        public const double FullMixDuration = 0.25;

        private bool _seen;
        private float _target, _fillFrom, _chipFrom;
        private double _holdUntil, _riseStart, _riseDelay, _riseDur;
        private bool _formRise, _formCut;
        private double _fullSince = double.NaN;
        private double _chipHold = DefaultChipHold, _chipDrain = DefaultChipDrain;

        public bool FormRising => _formRise && _riseDur > 0.0;
        public bool FormCut => _formCut;

        public void Reset()
        {
            _seen = false;
            _target = _fillFrom = _chipFrom = 0f;
            _holdUntil = _riseStart = _riseDelay = _riseDur = 0.0;
            _formRise = _formCut = false;
            _fullSince = double.NaN;
        }

        public void Snap(float value)
        {
            float t = Mathf.Clamp01(value);
            _seen = true;
            _target = _fillFrom = _chipFrom = t;
            _riseDur = 0.0;
            _formRise = _formCut = false;
            _holdUntil = 0.0;
        }

        public void StartRefill(float target, double now)
        {
            _seen = true;
            _fillFrom = 0f;
            _target = Mathf.Clamp01(target);
            _chipFrom = 0f;
            _riseStart = now;
            _riseDelay = RefillDelay;
            _riseDur = RefillDuration;
            _formRise = true;
            _formCut = false;
            _holdUntil = now;
        }

        public HudBarFrame Update(float target, double now, bool chipEnabled, double chipHold, double chipDrain,
            double healDur, double smoothRise = 0.0, double smoothFall = 0.0)
        {
            float t = Mathf.Clamp01(target);
            _chipHold = Math.Max(0.0, chipHold);
            _chipDrain = Math.Max(0.01, chipDrain);
            if (!_seen)
            {
                Snap(t);
                return new HudBarFrame(t, t, t, t, false);
            }

            if (!chipEnabled && (smoothRise > 0.0 || smoothFall > 0.0))
            {
                // Smooth gauge mode (Overdrive blade): eases both up and down without a chip.
                if (Math.Abs(t - _target) > 1e-5f)
                {
                    _fillFrom = CurrentFill(now);
                    _riseStart = now;
                    _riseDelay = 0.0;
                    _riseDur = t > _fillFrom ? smoothRise : smoothFall;
                    _formRise = false;
                    _target = t;
                    _chipFrom = t;
                }
                float sf = CurrentFill(now);
                return new HudBarFrame(sf, sf, sf, _target, false);
            }

            if (t < _target - 1e-5f)
            {
                float drawn = CurrentFill(now);
                if (_formRise && _riseDur > 0.0)
                {
                    if (t <= drawn || t <= 0f)
                    {
                        // Hit dropped below climbing bar: abort climb, chip from drawn fill.
                        _riseDur = 0.0;
                        _formRise = false;
                        _formCut = true;
                        _chipFrom = Math.Max(drawn, CurrentChip(now));
                        _target = t;
                        _holdUntil = now + _chipHold;
                    }
                    else
                    {
                        RetargetClimb(t, drawn, now);
                    }
                }
                else if (_riseDur > 0.0 && t > drawn)
                {
                    _fillFrom = drawn;
                    _riseStart = now;
                    _riseDelay = 0.0;
                    _formRise = false;
                    _riseDur = healDur;
                    _target = t;
                    _chipFrom = t;
                    _holdUntil = now;
                }
                else
                {
                    float prevChip = CurrentChip(now);
                    _riseDur = 0.0;
                    _formRise = false;
                    _chipFrom = chipEnabled ? Math.Max(prevChip, drawn) : t;
                    _target = t;
                    _holdUntil = now + _chipHold;
                }
            }
            else if (t > _target + 1e-5f)
            {
                float drawn = CurrentFill(now);
                if (_formRise && _riseDur > 0.0)
                {
                    RetargetClimb(t, drawn, now);
                }
                else
                {
                    _fillFrom = drawn;
                    _riseStart = now;
                    _riseDelay = 0.0;
                    _formRise = false;
                    _riseDur = healDur;
                    _target = t;
                    _chipFrom = t;
                    _holdUntil = now;
                }
            }

            float f = CurrentFill(now);
            bool rising = _riseDur > 0.0;
            float c = rising ? f : (chipEnabled ? Math.Max(f, CurrentChip(now)) : f);
            float lead = rising && !_formRise ? _target : f;
            return new HudBarFrame(f, c, lead, _target, _formRise && rising);
        }

        public float FullMix(bool isFull, double now)
        {
            if (!isFull || !_seen || CurrentFill(now) < 0.999f) { _fullSince = double.NaN; return 0f; }
            if (double.IsNaN(_fullSince)) _fullSince = now;
            return HudGeom.Clamp01((now - _fullSince) / FullMixDuration);
        }

        public static float FullGlowPulse(double now) => (float)((96.0 + 32.0 * Math.Cos(3.0 * now)) / 128.0);
        public static float CriticalPulse(double now, float hz = 1.4285f) => 0.5f + 0.5f * (float)Math.Sin(now * Math.PI * 2.0 * hz);

        public static int CountUpHp(int hp, float fill, float target) =>
            target <= 0f ? hp : Mathf.Clamp(Mathf.RoundToInt(hp * Mathf.Clamp01(fill / target)), 0, hp);

        private void RetargetClimb(float t, float drawn, double now)
        {
            double p = Math.Clamp((now - _riseStart - _riseDelay) / _riseDur, 0.0, 1.0);
            double e = _formRise ? HudGeom.EaseInOutCubic(p) : HudGeom.EaseOutCubic(p);
            _fillFrom = e < 0.9999 ? (float)((drawn - t * e) / (1.0 - e)) : t;
            _target = t;
            _chipFrom = t;
            _holdUntil = now;
        }

        private float CurrentFill(double now)
        {
            if (_riseDur <= 0.0) return _target;
            double p = (now - _riseStart - _riseDelay) / _riseDur;
            if (p >= 1.0) { _riseDur = 0.0; _formRise = false; return _target; }
            if (p <= 0.0) return _fillFrom;
            float e = _formRise ? HudGeom.EaseInOutCubic(p) : HudGeom.EaseOutCubic(p);
            return Mathf.Clamp01(_fillFrom + (_target - _fillFrom) * e);
        }

        private float CurrentChip(double now)
        {
            if (_chipFrom <= _target) return _target;
            if (now < _holdUntil) return _chipFrom;
            double p = (now - _holdUntil) / _chipDrain;
            if (p >= 1.0) { _chipFrom = _target; return _target; }
            return (float)(_chipFrom + (_target - _chipFrom) * p);
        }
    }

    /// <summary>Deterministic seeded spark &amp; shard tables (zero per-frame allocation).</summary>
    public static class HudSparks
    {
        public const int ChipSparkCount = 14;
        public const int ShardCount = 30;
        public const int BurnEmberCount = 34;
        public const int FlareSparkCount = 16;

        public readonly struct Spark
        {
            public readonly float X, Y, R, A;
            public readonly bool Hot;
            public Spark(float x, float y, float r, float a, bool hot) { X = x; Y = y; R = r; A = a; Hot = hot; }
        }

        public readonly struct Shard
        {
            public readonly float X, Y, R, Rot, A;
            public readonly bool Hot;
            public Shard(float x, float y, float r, float rot, float a, bool hot) { X = x; Y = y; R = r; Rot = rot; A = a; Hot = hot; }
        }

        private static readonly float[] CU = new float[ChipSparkCount], CP = new float[ChipSparkCount], CPh = new float[ChipSparkCount],
            CR = new float[ChipSparkCount], CA = new float[ChipSparkCount], CD = new float[ChipSparkCount];
        private static readonly bool[] CH = new bool[ChipSparkCount];

        private static readonly float[] SU = new float[ShardCount], SVx = new float[ShardCount], SVy = new float[ShardCount],
            SSpin = new float[ShardCount], SSz = new float[ShardCount], SLife = new float[ShardCount];
        private static readonly bool[] SH = new bool[ShardCount];

        private static readonly float[] EU = new float[BurnEmberCount], ED0 = new float[BurnEmberCount],
            ELife = new float[BurnEmberCount], ERise = new float[BurnEmberCount], EDr = new float[BurnEmberCount], ER = new float[BurnEmberCount];

        private static readonly float[] FU = new float[FlareSparkCount], FLife = new float[FlareSparkCount],
            FRise = new float[FlareSparkCount], FR = new float[FlareSparkCount];

        static HudSparks()
        {
            long seed = 7;
            float Rnd() { seed = (seed * 16807L) % 2147483647L; return seed / 2147483647f; }
            for (int i = 0; i < ChipSparkCount; i++)
            {
                CU[i] = Rnd(); CP[i] = 0.7f + 0.6f * Rnd(); CPh[i] = Rnd();
                CR[i] = 0.8f + 1.8f * Rnd(); CA[i] = 0.45f + 0.55f * Rnd();
                CD[i] = (Rnd() - 0.5f) * 6f; CH[i] = Rnd() > 0.5f;
            }
            seed = 11;
            for (int i = 0; i < ShardCount; i++)
            {
                SU[i] = Rnd(); SVx[i] = (Rnd() - 0.5f) * 150f; SVy[i] = -60f - 110f * Rnd();
                SSpin[i] = (Rnd() - 0.5f) * 900f; SSz[i] = 4f + 7f * Rnd();
                SLife[i] = 0.6f + 0.5f * Rnd(); SH[i] = Rnd() > 0.4f;
            }
            seed = 23;
            for (int i = 0; i < BurnEmberCount; i++)
            {
                EU[i] = Rnd(); ED0[i] = Rnd() * 0.14f; ELife[i] = 0.6f + 0.5f * Rnd();
                ERise[i] = 22f + 30f * Rnd(); EDr[i] = (Rnd() - 0.5f) * 18f; ER[i] = 1.0f + 2.0f * Rnd();
            }
            seed = 31;
            for (int i = 0; i < FlareSparkCount; i++)
            {
                FU[i] = Rnd(); FLife[i] = 0.38f + 0.32f * Rnd();
                FRise[i] = 8f + 16f * Rnd(); FR[i] = 0.8f + 1.6f * Rnd();
            }
        }

        public static Spark ChipSpark(int i, double nowSec, float x0, float x1, float yTop, float s)
        {
            double t = nowSec / CP[i] + CPh[i];
            float p = (float)(t - Math.Floor(t));
            float fade = Mathf.Min(1f, p * 5f) * (1f - p);
            float x = x0 + CU[i] * (x1 - x0) + CD[i] * p * s;
            float y = yTop - (2f + p * 20f) * s;
            return new Spark(x, y, CR[i] * s, CA[i] * fade, CH[i]);
        }

        /// <summary>Ember spark drifting upward inside the blade's vertical span [y0, y1] (clipped by caller to blade slopes).</summary>
        public static Spark ChipSparkInBlade(int i, double nowSec, float x0, float x1, float y0, float y1, float s)
        {
            double t = nowSec / CP[i] + CPh[i];
            float p = (float)(t - Math.Floor(t));
            float fade = Mathf.Min(1f, p * 5f) * (1f - p);
            float x = x0 + CU[i] * (x1 - x0) + CD[i] * 0.35f * p * s;
            float y = Mathf.Lerp(y1 - 1.5f * s, y0 + 1.5f * s, p);
            return new Spark(x, y, CR[i] * 0.85f * s, CA[i] * fade, CH[i]);
        }

        public static Shard ShatterShard(int i, double tzSec, float x0, float spread, float ym, float s)
        {
            double age = tzSec - SU[i] * 0.09;
            if (age < 0.0 || age > SLife[i]) return default;
            float p = (float)(age / SLife[i]);
            float sec = (float)age;
            float x = x0 + SU[i] * spread + SVx[i] * sec * s;
            float y = ym + (SVy[i] * sec + 300f * sec * sec) * s;
            return new Shard(x, y, SSz[i] * (1f - 0.4f * p) * s, SSpin[i] * sec * Mathf.Deg2Rad, (1f - p) * (1f - p), SH[i]);
        }

        /// <summary>Deterministic burn-away ember rising off the burning epithet or Look D OVERKILL word (seed 23, matching HpPhase.ember).</summary>
        public static Spark BurnEmber(int i, double tSec, float x0, float w, float yBase, float s)
        {
            if (i < 0 || i >= BurnEmberCount) return default;
            double age = tSec - EU[i] * HudPhaseAnim.BurnSpan - ED0[i];
            if (age < 0.0 || age > ELife[i]) return default;
            float p = (float)(age / ELife[i]);
            return new Spark(
                x0 + EU[i] * w + EDr[i] * p * s,
                yBase - (5f + ERise[i] * p) * s,
                ER[i] * s,
                Mathf.Min(1f, p * 6f) * (1f - p),
                EU[i] > 0.5f);
        }

        public static Spark FlareSpark(int i, double tSec, float xa, float xb, float y, float s)
        {
            double born = HudPhaseAnim.FlareAt + FU[i] * HudPhaseAnim.FlareDur * 0.9;
            double age = tSec - born;
            if (age < 0.0 || age > FLife[i]) return default;
            float p = (float)(age / FLife[i]);
            float x = xa + (xb - xa) * HudGeom.EaseOutCubic((born - HudPhaseAnim.FlareAt) / HudPhaseAnim.FlareDur);
            return new Spark(x, y - (2f + FRise[i] * p) * s, FR[i] * s, (1f - p) * 0.9f, true);
        }
    }

    /// <summary>Boss phase transition timeline (3.22 s) and 0-HP shatter clock (seconds).</summary>
    public sealed class HudPhaseAnim
    {
        public const double BurnSpan = 0.42, BurnLen = 0.42;
        public const double BurnTotal = BurnSpan + BurnLen, AshDur = 0.70, IgniteAt = 0.56, IgniteDur = 0.70;
        public const uint BurnHot = 0xFF8A2A, BurnAsh = 0x5A1A08;
        public const float BurnHotAt = 0.45f;
        public const double StrikeAt = 0.82, StrikeTotal = 0.70, WatermarkFadeDur = 0.60, FlareAt = 0.82, FlareDur = 0.90, FlareFade = 0.22;
        public const double SweepFade = 0.20, DeathFlashDur = 0.52, ShatterDur = 1.20;
        public const double SurgeAt = HudBarAnim.RefillDelay + HudBarAnim.RefillDuration; // 2.60 s
        public const double SurgeDur = 0.62, ShakeDur = 0.26, ShakePx = 3.5;
        public const double EndDur = SurgeAt + SurgeDur; // 3.22 s

        private double _start = double.NegativeInfinity, _zero = double.NegativeInfinity;
        private float _zeroFrac = 1f;
        private int _fromStage, _toStage;
        private bool _toFinal;

        public int FromStage => _fromStage;
        public int ToStage => _toStage;
        public bool ToFinal => _toFinal;
        public float ZeroFrac => _zeroFrac;

        public void Reset()
        {
            _start = _zero = double.NegativeInfinity;
            _zeroFrac = 1f;
            _fromStage = _toStage = 0;
            _toFinal = false;
        }

        public void TriggerPhase(int fromStage, int toStage, bool toFinal, float lastFrac, double now)
        {
            _fromStage = fromStage;
            _toStage = toStage;
            _toFinal = toFinal;
            _start = now;
            if (!(now - _zero < ShatterDur)) { _zero = now; _zeroFrac = Mathf.Clamp01(lastFrac); }
        }

        public void TriggerShatter(float lastFrac, double now)
        {
            _zero = now;
            _zeroFrac = Mathf.Clamp01(lastFrac);
        }

        public double Since(double now) => now - _start;
        public double SinceZero(double now) => now - _zero;
        public bool Active(double now) { double t = now - _start; return t >= 0.0 && t < EndDur; }
        public bool Shattering(double now) { double t = now - _zero; return t >= 0.0 && t < ShatterDur; }

        /// <summary>Per-glyph left-to-right burn-away curve (matching HpPhase.burn: stagger BurnSpan, per-glyph BurnLen, rise 3 units).</summary>
        public static void BurnGlyph(int i, int n, double tSec, out float a, out float dy, out float heat)
        {
            double p = (tSec - (n > 0 ? (double)i / n : 0.0) * BurnSpan) / BurnLen;
            float q = HudGeom.Clamp01(p);
            a = 1f - HudGeom.Smooth(p);
            dy = -3f * q;
            heat = q;
        }

        /// <summary>Burning glyph heat colour ramp: rgb -> BurnHot at BurnHotAt -> dark ember BurnAsh (matching HpPhase.burn_rgb).</summary>
        public static uint BurnRgb(uint rgb, float heat) =>
            heat < BurnHotAt
                ? HudGeom.MixRgb(rgb, BurnHot, heat / BurnHotAt)
                : HudGeom.MixRgb(BurnHot, BurnAsh, (heat - BurnHotAt) / (1f - BurnHotAt));

        /// <summary>Final-form watermark fade-in on phase transition (BarRenderer.HpBars.cs: smooth((pt - STRIKE_AT) / 600)).</summary>
        public static float WatermarkFade(double pt) => HudGeom.Smooth((pt - StrikeAt) / WatermarkFadeDur);

        public static float DeathFlash(double tz) => tz < 0.0 || tz >= DeathFlashDur ? 0f : 0.5f * (float)(1.0 - tz / DeathFlashDur);

        public static float SweepGlow(double t)
        {
            if (t < HudBarAnim.RefillDelay) return 0f;
            return t < SurgeAt ? 1f : 1f - HudGeom.Smooth((t - SurgeAt) / SweepFade);
        }

        public static void Flare(double t, out float head, out float alpha)
        {
            double p = (t - FlareAt) / FlareDur;
            if (p < 0.0) { head = 0f; alpha = 0f; return; }
            head = HudGeom.EaseOutCubic(p);
            alpha = 1f - HudGeom.Smooth((t - FlareAt - FlareDur) / FlareFade);
        }

        public static void Ignite(double t, out float progress, out float scale, out float ringR, out float ringA)
        {
            progress = HudGeom.Clamp01((t - IgniteAt) / IgniteDur);
            scale = 1f + 0.55f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, progress * 1.4f)) * (1f - progress);
            ringR = 6f + 34f * HudGeom.EaseOutCubic(progress);
            ringA = progress > 0f ? 1f - progress : 0f;
        }

        public static void Surge(double t, out float shine, out float pulse, out float dx, out float dy)
        {
            double u = t - SurgeAt;
            if (u < 0.0 || u >= SurgeDur) { shine = float.NaN; pulse = 0f; dx = 0f; dy = 0f; return; }
            float p = (float)(u / SurgeDur);
            shine = HudGeom.EaseOutCubic(u / (SurgeDur * 0.7));
            if (shine >= 1f && p > 0.7f) shine = float.NaN;
            pulse = Mathf.Sin(Mathf.PI * p) * (1f - p);
            dx = dy = 0f;
            if (u < ShakeDur)
            {
                float k = (float)(1.0 - u / ShakeDur);
                float w = (float)(u * Math.PI * 2.0 * 22.0);
                dx = (float)ShakePx * k * k * Mathf.Sin(w);
                dy = (float)ShakePx * 0.5f * k * k * Mathf.Cos(w * 1.3f);
            }
        }
    }

    /// <summary>Fade-in / fade-out envelope with end-hold extended for active floats.</summary>
    public sealed class HudFadeAnim
    {
        private double _alpha, _last = double.NaN, _hideAt = double.NaN;

        public void Reset() { _alpha = 0.0; _last = _hideAt = double.NaN; }
        public float Alpha => (float)_alpha;

        /// <summary>True while a group should keep rendering: in its allowed place, either visible or holding while live floats remain.</summary>
        public static bool ShouldHold(bool showPlace, bool visible, bool hidden, bool keepForFloats, double keepSec, bool everShown) =>
            showPlace && (visible || (!hidden && keepForFloats && keepSec > 0.0 && everShown));

        public float Update(bool show, bool ending, double now, double fadeDur, double holdDur, double keepSec = 0.0)
        {
            double dt = double.IsNaN(_last) ? 0.0 : Math.Max(0.0, now - _last);
            _last = now;
            bool want;
            if (!show) { want = false; _hideAt = double.NaN; }
            else if (!ending) { want = true; _hideAt = double.NaN; }
            else
            {
                if (double.IsNaN(_hideAt)) _hideAt = now + Math.Max(0.0, holdDur);
                if (keepSec > 0.0 && now + keepSec > _hideAt) _hideAt = now + keepSec;
                want = now < _hideAt;
            }
            double step = fadeDur > 0.001 ? dt / fadeDur : 1.0;
            _alpha = Math.Clamp(_alpha + (want ? step : -step), 0.0, 1.0);
            return (float)_alpha;
        }
    }

    /// <summary>Four Overkill float styles (0 D Crimson Radiance default, 1 A Gilded Break, 2 B Crimson Shatter, 3 C Radiant).</summary>
    public sealed class HudOverkillStyle
    {
        /// <summary>Cinzel's cap height per em (CSS px): Look D's OVERKILL word is centred on its caps (HpOverkillLayout.WORD_CAP).</summary>
        public const float WordCap = 0.70f;

        public string Key, Label;
        public double DurSec, StampSec, FlashSec, ShakeSec, BurstSec;
        public float FadeOutFrom, Rise, ScalePeak, ScaleRest, BloomR, ShakePx, BurstR, TagPx;
        public uint Top, Bottom, Glow, Hot = 0xFFFFFF, BurstRgb, TagRgb;
        public int BurstCount;
        public bool Rays, Ring, HasWordActor;
        public double WordDurSec, WordTauSec, WordTauPxSec, WordLsAccFrom, WordLsAccTo, WordFadeSec;
        public float WordPxFrom, WordPxTo, WordLsEm, WordLsV0, WordLsV1, WordHaloMax, WordBurnDim, WordBehindA;
        public uint WordRgbFrom, WordRgbTo;

        public double TotalSec => HasWordActor ? Math.Max(DurSec, WordDurSec) : DurSec;
        public double WordFadeFrom => WordDurSec - WordFadeSec;

        public static readonly HudOverkillStyle CrimsonRadiance = new HudOverkillStyle
        {
            Key = "D", Label = "Crimson Radiance", DurSec = 2.10, FadeOutFrom = 0.66f, Rise = 36f,
            StampSec = 0.24, ScalePeak = 1.80f, ScaleRest = 1.52f,
            Top = 0xFFE4DC, Bottom = 0xE0304E, Glow = 0xFF2A3A, Hot = 0xFFFFFF, FlashSec = 0.20, BloomR = 58f,
            ShakePx = 3f, ShakeSec = 0.28, BurstCount = 18, BurstR = 56f, BurstSec = 0.62, Rays = true, BurstRgb = 0xFFB48A,
            Ring = true, TagRgb = 0xFFD98A, TagPx = 15f,
            HasWordActor = true, WordDurSec = 2.58 + HudPhaseAnim.BurnSpan + HudPhaseAnim.BurnLen,
            WordTauSec = 0.42, WordPxFrom = 15f, WordPxTo = 30f, WordTauPxSec = 0.48,
            WordLsEm = 0.213f, WordLsV0 = 0.0333f, WordLsV1 = 0.667f, WordLsAccFrom = 1.50, WordLsAccTo = 2.40,
            WordHaloMax = 4.4f, WordFadeSec = HudPhaseAnim.BurnSpan + HudPhaseAnim.BurnLen, WordBurnDim = 0.35f,
            WordBehindA = 0.78f, WordRgbFrom = 0xFFD98A, WordRgbTo = 0xFF9A2A,
        };

        public static readonly HudOverkillStyle GildedBreak = new HudOverkillStyle
        {
            Key = "A", Label = "Gilded Break", DurSec = 1.70, FadeOutFrom = 0.62f, Rise = 26f,
            StampSec = 0.26, ScalePeak = 1.60f, ScaleRest = 1.38f,
            Top = 0xFFF6D8, Bottom = 0xF3B53A, Glow = 0xFF9A2A, Hot = 0xFFFFFF, FlashSec = 0.18, BloomR = 46f,
            ShakePx = 3f, ShakeSec = 0.26, BurstCount = 18, BurstR = 60f, BurstSec = 0.70, Rays = false, BurstRgb = 0xFFD27A,
            Ring = true, TagRgb = 0xFFDF8A, TagPx = 13f,
        };

        public static readonly HudOverkillStyle CrimsonShatter = new HudOverkillStyle
        {
            Key = "B", Label = "Crimson Shatter", DurSec = 1.70, FadeOutFrom = 0.62f, Rise = 22f,
            StampSec = 0.22, ScalePeak = 1.75f, ScaleRest = 1.42f,
            Top = 0xFFE4DC, Bottom = 0xE0304E, Glow = 0xFF2A3A, Hot = 0xFFFFFF, FlashSec = 0.14, BloomR = 52f,
            ShakePx = 5f, ShakeSec = 0.32, BurstCount = 24, BurstR = 74f, BurstSec = 0.52, Rays = true, BurstRgb = 0xFF8A86,
            Ring = false, TagRgb = 0xFF9C86, TagPx = 13f,
        };

        public static readonly HudOverkillStyle Radiant = new HudOverkillStyle
        {
            Key = "C", Label = "Radiant", DurSec = 1.90, FadeOutFrom = 0.60f, Rise = 32f,
            StampSec = 0.32, ScalePeak = 1.45f, ScaleRest = 1.32f,
            Top = 0xFFFFFF, Bottom = 0xFFDF8A, Glow = 0xFFE7A0, Hot = 0xFFFFFF, FlashSec = 0.24, BloomR = 64f,
            ShakePx = 0f, ShakeSec = 0.0, BurstCount = 10, BurstR = 44f, BurstSec = 0.90, Rays = false, BurstRgb = 0xFFF0C0,
            Ring = true, TagRgb = 0xFFF0C0, TagPx = 13f,
        };

        public static readonly HudOverkillStyle[] All = { CrimsonRadiance, GildedBreak, CrimsonShatter, Radiant };
        public static HudOverkillStyle Of(int index) => index >= 0 && index < All.Length ? All[index] : CrimsonRadiance;

        public float ScaleAt(double kt)
        {
            double up = StampSec * 0.4;
            if (kt < up) return 0.85f + (ScalePeak - 0.85f) * HudGeom.EaseOutCubic(kt / up);
            return ScalePeak + (ScaleRest - ScalePeak) * HudGeom.Smooth((kt - up) / (StampSec - up));
        }

        public float Heat(double kt) => 1f - HudGeom.EaseOutCubic(kt / FlashSec);

        public void Bloom(double kt, out float a, out float r)
        {
            if (kt < 0.0) { a = 0f; r = 0f; return; }
            float up = HudGeom.Smooth(kt / 0.06);
            float down = 1f - HudGeom.Smooth((kt - 0.06) / (FlashSec * 3.0));
            a = up * down;
            r = 0.6f + 0.4f * HudGeom.EaseOutCubic(kt / (FlashSec * 2.0));
        }

        public void Shake(double kt, out float dx, out float dy)
        {
            if (ShakePx <= 0f || kt < 0.0 || kt >= ShakeSec) { dx = 0f; dy = 0f; return; }
            float k = 1f - (float)(kt / ShakeSec);
            float amp = ShakePx * k * k;
            float ms = (float)(kt * 1000.0);
            dx = amp * Mathf.Sin(ms * 0.11f);
            dy = amp * 0.6f * Mathf.Sin(ms * 0.083f + 1.3f);
        }

        public void RingAt(double kt, out float r, out float a)
        {
            if (!Ring || kt < 0.0 || kt >= 0.42) { r = 0f; a = 0f; return; }
            float u = (float)(kt / 0.42);
            r = HudGeom.EaseOutCubic(u);
            a = 0.7f * (1f - u) * (1f - u);
        }

        /// <summary>Classic tag (looks A/B/C): fades in over 120 ms after a 40 ms delay, striking in from 1.6x spacing over 220 ms.</summary>
        public void TagAt(double kt, out float a, out float spread)
        {
            float u = HudGeom.EaseOutCubic((kt - 0.04) / 0.22);
            a = HudGeom.Smooth((kt - 0.04) / 0.12);
            spread = 1f + 0.6f * (1f - u);
        }

        public void BurstParticle(int i, double kt, out float x, out float y, out float r, out float a, out float ang) =>
            BurstParticle(i, kt, out x, out y, out r, out a, out ang, out _);

        public void BurstParticle(int i, double kt, out float x, out float y, out float r, out float a, out float ang, out float dist)
        {
            if (i < 0 || i >= BurstCount || kt < 0.0 || kt >= BurstSec) { x = y = r = a = ang = dist = 0f; return; }
            float u = (float)(kt / BurstSec);
            ang = i * 2.39996f + 0.37f * Mathf.Sin(i * 12.9898f);
            float sf = Mathf.Sin(i * 78.233f) * 43758.547f;
            float sp = 0.55f + 0.45f * (sf - Mathf.Floor(sf));
            dist = BurstR * sp * HudGeom.EaseOutCubic(u);
            x = Mathf.Cos(ang) * dist * 1.6f;
            y = Mathf.Sin(ang) * dist * 0.75f - 6f * u;
            a = (1f - HudGeom.Smooth((u - 0.35f) / 0.65f)) * HudGeom.Smooth(u / 0.06f);
            r = (Rays ? 1.1f : 1.6f + 1.2f * (1f - sp)) * (1f - 0.5f * u);
        }

        /// <summary>Letter spacing added by <paramref name="kt"/> seconds (em): integral of C1 smoothstep speed ramp (HpOverkillWordStyle.widen).</summary>
        public float Widen(double kt)
        {
            if (!HasWordActor || kt <= 0.0) return 0f;
            double w = WordLsAccTo - WordLsAccFrom;
            double x = Math.Clamp((kt - WordLsAccFrom) / w, 0.0, 1.0);
            double extra = w * (x * x * x - x * x * x * x * 0.5) + Math.Max(0.0, kt - WordLsAccTo);
            return (float)(WordLsV0 * kt + (WordLsV1 - WordLsV0) * extra);
        }

        /// <summary>Spacing widening rate (em/s) at <paramref name="kt"/> seconds (HpOverkillWordStyle.widen_speed).</summary>
        public float WidenSpeed(double kt) =>
            !HasWordActor ? 0f : WordLsV0 + (WordLsV1 - WordLsV0) * HudGeom.Smooth((kt - WordLsAccFrom) / (WordLsAccTo - WordLsAccFrom));

        public void WordAt(double kt, out float a, out float travel, out float px, out float lsEm, out uint rgb) =>
            WordAt(kt, out a, out travel, out px, out lsEm, out _, out rgb);

        public void WordAt(double kt, out float a, out float travel, out float px, out float lsEm, out float halo, out uint rgb)
        {
            if (!HasWordActor || kt < 0.0 || kt >= WordDurSec) { a = travel = px = lsEm = halo = 0f; rgb = TagRgb; return; }
            travel = kt <= 0.0 ? 0f : (float)(1.0 - Math.Exp(-kt / WordTauSec));
            float aIn = HudGeom.Smooth((kt - 0.02) / 0.14);
            a = aIn * (1f - WordBurnDim * HudGeom.Smooth((kt - WordFadeFrom) / WordFadeSec)) * (1f + (WordBehindA - 1f) * travel);
            px = WordPxFrom + (WordPxTo - WordPxFrom) * (float)(1.0 - Math.Exp(-kt / WordTauPxSec));
            lsEm = WordLsEm + Widen(kt);
            halo = WordHaloMax * travel * travel;
            float ct = HudGeom.Smooth(kt / (WordDurSec * 0.8));
            rgb = HudGeom.MixRgb(WordRgbFrom, WordRgbTo, ct);
        }

        public float WordAlphaAt(double kt)
        {
            if (!HasWordActor || kt < 0.0 || kt >= WordDurSec) return 0f;
            float travel = kt <= 0.0 ? 0f : (float)(1.0 - Math.Exp(-kt / WordTauSec));
            float aIn = HudGeom.Smooth((kt - 0.02) / 0.14);
            return aIn * (1f - WordBurnDim * HudGeom.Smooth((kt - WordFadeFrom) / WordFadeSec)) * (1f + (WordBehindA - 1f) * travel);
        }

        /// <summary>Glyph <paramref name="i"/> of <paramref name="n"/> at <paramref name="kt"/> seconds: whole before WordFadeFrom, then burns left-to-right.</summary>
        public void WordGlyph(int i, int n, double kt, out float a, out float dy, out float heat) =>
            HudPhaseAnim.BurnGlyph(i, n, kt - WordFadeFrom, out a, out dy, out heat);

        /// <summary>Look D word caps centre Y (pixels, matching HpOverkillLayout.word_centre: spawn 3 units over stamping number -> final number centre).</summary>
        public float WordCentreY(float travel, float restBaselineY, float nsz, float s)
        {
            float px0 = (HasWordActor ? WordPxFrom : TagPx) * s;
            float spawn = restBaselineY - nsz * ScaleAt(0.0) - 3f * s - px0 * WordCap * 0.5f;
            float end = restBaselineY - Rise * s - nsz * ScaleRest * 0.42f;
            return spawn + (end - spawn) * travel;
        }

        /// <summary>Look D word centre X (pixels, fixed at the number's rest centre so stamp scale and shake never move it).</summary>
        public float WordCenterX(float rx, float lw) => rx - lw * ScaleRest * 0.5f;
    }

    /// <summary>One live floating damage/heal/kill/overkill label sample.</summary>
    public readonly struct HudFloatSample
    {
        public readonly int Value;
        public readonly float Dy, Alpha, Scale, Glow, Kt;
        public readonly ModHudFloatKind Kind;
        public readonly int OverkillStyle;
        public readonly float BaseScale;
        public readonly float AnchorX, AnchorY;
        public readonly string Text;

        public HudFloatSample(int value, float dy, float alpha, float scale, float glow, ModHudFloatKind kind,
            float kt, int overkillStyle, float baseScale, float ax, float ay, string text = null)
        {
            Value = value; Dy = dy; Alpha = alpha; Scale = scale; Glow = glow; Kind = kind;
            Kt = kt; OverkillStyle = overkillStyle; BaseScale = baseScale; AnchorX = ax; AnchorY = ay;
            Text = text;
        }
    }

    /// <summary>
    /// Host-driven floating damage/heal/kill/overkill state machine (up to 4 slots, 3 live, 150 ms multi-hit merge,
    /// smooth count crossfade, 4 overkill looks). Zero per-frame allocations.
    /// </summary>
    public sealed class HudFloatChannel
    {
        public const int Slots = 4, MaxLive = 3;
        public const double MergeSec = 0.15, RetireSec = 0.14, DurSec = 1.05, FadeInSec = 0.08, PushSec = 0.24, CountSec = 0.45;
        public const float RisePx = 30f, PushPx = 20f, FadeOutFrom = 0.50f, ScalePeak = 1.06f, CoverH = 24f, RevealFrom = 12f;

        private struct Slot
        {
            public double Born, Last, Retire, KillAt;
            public int Value;
            public ModHudFloatKind Kind;
            public int OverkillStyle;
            public float BaseScale, AnchorX, AnchorY;
            public string CachedText;
            public bool Used;
        }

        private readonly Slot[] _s = new Slot[Slots];
        private int _countFrom, _countTo;
        private double _countStart = double.NegativeInfinity;
        private bool _countSeen;
        public float LastAnchorX, LastAnchorY;
        public bool HasLastAnchor;

        public void Reset()
        {
            Array.Clear(_s, 0, _s.Length);
            _countSeen = false;
            _countStart = double.NegativeInfinity;
            HasLastAnchor = false;
        }

        public void SetCountTarget(int hp, double now, bool snap)
        {
            if (!_countSeen || snap)
            {
                _countSeen = true;
                _countFrom = _countTo = hp;
                _countStart = double.NegativeInfinity;
                return;
            }
            if (hp == _countTo) return;
            _countFrom = CountNow(now);
            _countTo = hp;
            _countStart = now;
        }

        public int CountNow(double now)
        {
            double t = now - _countStart;
            if (double.IsNegativeInfinity(_countStart) || t >= CountSec) return _countTo;
            if (t <= 0.0) return _countFrom;
            return Mathf.RoundToInt(_countFrom + (_countTo - _countFrom) * HudGeom.EaseOutCubic(t / CountSec));
        }

        public void Spawn(int value, ModHudFloatKind kind, int overkillStyle, float baseScale, float ax, float ay, double now, bool promote = false)
        {
            if (value == 0) return;
            int newest = -1;
            for (int i = 0; i < Slots; i++)
            {
                if (Live(i, now) && double.IsPositiveInfinity(_s[i].Retire)
                    && (newest < 0 || _s[i].Born > _s[newest].Born))
                    newest = i;
            }
            // Late overkill promotion or late killing-blow damage refinement (when g_BtlNumbers lands a few ticks after HP hits 0):
            // update the live Kill/Overkill slot in-place without spawning a duplicate float.
            if (newest >= 0
                && (_s[newest].Kind == ModHudFloatKind.Kill || _s[newest].Kind == ModHudFloatKind.Overkill)
                && (kind == ModHudFloatKind.Kill || kind == ModHudFloatKind.Overkill)
                && (promote
                    ? now - _s[newest].Last <= 0.80
                    : (kind == ModHudFloatKind.Overkill && _s[newest].Kind == ModHudFloatKind.Kill
                       && now - _s[newest].Last <= 0.25 && Math.Abs(_s[newest].Value) == Math.Abs(value))))
            {
                if (kind == ModHudFloatKind.Overkill && _s[newest].Kind != ModHudFloatKind.Overkill)
                {
                    _s[newest].Kind = ModHudFloatKind.Overkill;
                    _s[newest].KillAt = now;
                    _s[newest].Last = now;
                    _s[newest].OverkillStyle = overkillStyle;
                }
                if (Math.Abs(value) > Math.Abs(_s[newest].Value))
                {
                    _s[newest].Value = value;
                    _s[newest].CachedText = FormatSlotText(value, _s[newest].Kind);
                }
                return;
            }
            // A promote-only trigger must never spawn a duplicate float when no live kill slot matched.
            if (promote) return;
            if (newest >= 0 && now - _s[newest].Last <= MergeSec)
            {
                bool newestIsHeal = _s[newest].Kind == ModHudFloatKind.Heal;
                bool incomingIsHeal = kind == ModHudFloatKind.Heal;
                bool mergeableKind = (newestIsHeal && incomingIsHeal)
                    || (_s[newest].Kind == ModHudFloatKind.Hit && !incomingIsHeal);
                if (mergeableKind)
                {
                    _s[newest].Value += value;
                    _s[newest].Last = now;
                    if (kind == ModHudFloatKind.Kill || kind == ModHudFloatKind.Overkill)
                    {
                        _s[newest].Kind = kind;
                        _s[newest].KillAt = now;
                        _s[newest].OverkillStyle = overkillStyle;
                    }
                    _s[newest].CachedText = FormatSlotText(_s[newest].Value, _s[newest].Kind);
                    return;
                }
            }

            int flying = 0, oldest = -1;
            for (int i = 0; i < Slots; i++)
            {
                if (!Live(i, now) || !double.IsPositiveInfinity(_s[i].Retire)) continue;
                flying++;
                if (oldest < 0 || _s[i].Born < _s[oldest].Born) oldest = i;
            }
            if (flying >= MaxLive && oldest >= 0) _s[oldest].Retire = now;

            int pick = -1;
            for (int i = 0; i < Slots && pick < 0; i++) if (!Live(i, now)) pick = i;
            if (pick < 0)
            {
                for (int i = 0; i < Slots; i++)
                    if (!double.IsPositiveInfinity(_s[i].Retire) && (pick < 0 || _s[i].Retire < _s[pick].Retire)) pick = i;
            }
            if (pick < 0)
            {
                for (int i = 0; i < Slots; i++)
                    if (pick < 0 || _s[i].Born < _s[pick].Born) pick = i;
            }
            _s[pick] = new Slot
            {
                Born = now,
                Last = now,
                Retire = double.PositiveInfinity,
                KillAt = (kind == ModHudFloatKind.Kill || kind == ModHudFloatKind.Overkill) ? now : double.NaN,
                Value = value,
                Kind = kind,
                OverkillStyle = overkillStyle,
                BaseScale = baseScale > 0f ? baseScale : 1f,
                AnchorX = ax,
                AnchorY = ay,
                CachedText = FormatSlotText(value, kind),
                Used = true,
            };
        }

        private static string FormatSlotText(int value, ModHudFloatKind kind)
        {
            int signedVal = kind == ModHudFloatKind.Heal ? Math.Abs(value) : -Math.Abs(value);
            int dummy = int.MinValue;
            string s = null;
            return HudTextFormat.CachedSignedDelta(signedVal, ref dummy, ref s);
        }

        public double Remaining(double now)
        {
            double r = 0.0;
            for (int i = 0; i < Slots; i++)
            {
                if (!Live(i, now)) continue;
                var s = _s[i];
                double end = s.Last + LifeOf(in s);
                if (!double.IsPositiveInfinity(s.Retire)) end = Math.Min(end, s.Retire + RetireSec);
                r = Math.Max(r, end - now);
            }
            return r;
        }

        public float CountAlpha(double now)
        {
            float cover = 0f;
            for (int i = 0; i < Slots; i++)
            {
                if (!Sample(i, now, out var l)) continue;
                float u = (-l.Dy - RevealFrom) / (CoverH - RevealFrom);
                cover = Mathf.Max(cover, l.Alpha * (1f - HudGeom.Smooth(u)));
            }
            return 1f - cover;
        }

        public bool Sample(int i, double now, out HudFloatSample sample)
        {
            sample = default;
            if (!Live(i, now)) return false;
            var s = _s[i];
            double age = now - s.Born;
            double p = age / DurSec;
            var ov = HudOverkillStyle.Of(s.OverkillStyle);
            double d = s.Kind == ModHudFloatKind.Overkill ? Math.Max(DurSec, ov.DurSec) : DurSec;
            double pf = (now - s.Last) / d;
            float fo = s.Kind == ModHudFloatKind.Overkill ? ov.FadeOutFrom : FadeOutFrom;
            float a = HudGeom.Smooth(age / FadeInSec) * (1f - HudGeom.Smooth(Math.Min(1.0, (pf - fo) / (1.0 - fo))));
            if (pf >= 1.0) a = 0f;
            if (!double.IsPositiveInfinity(s.Retire))
                a *= 1f - HudGeom.Smooth((now - s.Retire) / RetireSec);

            float kt = (s.Kind == ModHudFloatKind.Hit || s.Kind == ModHudFloatKind.Heal || double.IsNaN(s.KillAt))
                ? 0f : (float)Math.Max(0.0, now - s.KillAt);
            float startEase = HudGeom.Smooth(age / (FadeInSec * 1.5));
            float dy = s.Kind == ModHudFloatKind.Overkill
                ? -(ov.Rise * HudGeom.EaseOutCubic((kt - ov.StampSec) / (d - ov.StampSec)) * startEase)
                : -(RisePx * HudGeom.EaseOutCubic(p) * startEase);
            for (int j = 0; j < Slots; j++)
            {
                if (j == i || !Live(j, now) || _s[j].Born <= s.Born) continue;
                dy -= PushPx * HudGeom.EaseOutCubic((now - _s[j].Born) / PushSec);
            }
            float scale = s.Kind == ModHudFloatKind.Overkill
                ? ov.ScaleAt(kt)
                : 1f + (ScalePeak - 1f) * HudGeom.EaseOutCubic(p / 0.35);
            float glow = s.Kind == ModHudFloatKind.Overkill ? a : 0.55f * a;
            sample = new HudFloatSample(s.Value, dy, a, scale, glow, s.Kind, kt, s.OverkillStyle, s.BaseScale, s.AnchorX, s.AnchorY, s.CachedText);
            return a > 0.002f || (s.Kind == ModHudFloatKind.Overkill && ov.HasWordActor && ov.WordAlphaAt(kt) > 0.002f);
        }

        private bool Live(int i, double now)
        {
            var s = _s[i];
            return s.Used && now - s.Last < LifeOf(in s) && now - s.Born >= 0.0 && now - s.Retire < RetireSec;
        }

        private static double LifeOf(in Slot s)
        {
            if (s.Kind != ModHudFloatKind.Overkill) return DurSec;
            var ov = HudOverkillStyle.Of(s.OverkillStyle);
            return Math.Max(DurSec, ov.TotalSec);
        }
    }

    /// <summary>
    /// Fixed-capacity pool of orphaned <see cref="HudFloatChannel"/>s whose owning bar or group was removed while a
    /// float was still in flight, so killing blows and overkill animations always play out in full (zero per-frame alloc).
    /// </summary>
    public sealed class HudDetachedFloatPool
    {
        public const int MaxDetached = 16;

        public struct Entry
        {
            public string ModId, GroupId, ChannelKey;
            public HudFloatChannel Channel;
            public Rect DrawnRect;
            public float Scale, DefAx, DefAy;
            public ModShow Show;
            public int ClearSeq;
            /// <summary>The battler the float's group followed (-1 none): it leaves when that slot's holder changes.</summary>
            public int Follow;
            public bool Active;
        }

        private readonly Entry[] _entries = new Entry[MaxDetached];

        public int Capacity => MaxDetached;
        public ref Entry At(int index) => ref _entries[index];

        public void Detach(string modId, HudFloatChannel channel, Rect drawnRect, float scale, float defAx, float defAy, double now,
            string groupId = "", string channelKey = "", ModShow show = ModShow.Battle, int clearSeq = 0, int follow = -1)
        {
            if (channel == null || channel.Remaining(now) <= 0.0) return;
            int pick = -1;
            double minRem = double.MaxValue;
            for (int i = 0; i < MaxDetached; i++)
            {
                if (!_entries[i].Active || _entries[i].Channel == null || _entries[i].Channel.Remaining(now) <= 0.0)
                {
                    pick = i;
                    break;
                }
                double r = _entries[i].Channel.Remaining(now);
                if (r < minRem) { minRem = r; pick = i; }
            }
            if (pick < 0) pick = 0;
            _entries[pick] = new Entry
            {
                ModId = modId ?? "",
                GroupId = groupId ?? "",
                ChannelKey = channelKey ?? "",
                Channel = channel,
                DrawnRect = drawnRect,
                Scale = scale > 0f ? scale : 1f,
                DefAx = defAx,
                DefAy = defAy,
                Show = show,
                ClearSeq = clearSeq,
                Follow = follow,
                Active = true,
            };
        }

        /// <summary>Lane B472: the detached floats whose group followed this battler (its slot has another holder now).</summary>
        public void ClearFollow(int battler)
        {
            for (int i = 0; i < MaxDetached; i++)
            {
                if (_entries[i].Active && _entries[i].Follow == battler) _entries[i] = default;
            }
        }

        public bool TryPromote(string modId, string groupId, string channelKey, int value, ModHudFloatKind kind,
            int overkillStyle, float baseScale, float ax, float ay, double now)
        {
            for (int i = 0; i < MaxDetached; i++)
            {
                ref var e = ref _entries[i];
                if (!e.Active || e.Channel == null || e.Channel.Remaining(now) <= 0.0) continue;
                if (string.Equals(e.ModId, modId, StringComparison.Ordinal)
                    && string.Equals(e.GroupId, groupId, StringComparison.Ordinal)
                    && string.Equals(e.ChannelKey, channelKey, StringComparison.Ordinal))
                {
                    e.Channel.Spawn(value, kind, overkillStyle, baseScale, ax, ay, now, promote: true);
                    return true;
                }
            }
            return false;
        }

        public void Prune(double now)
        {
            for (int i = 0; i < MaxDetached; i++)
            {
                if (_entries[i].Active && (_entries[i].Channel == null || _entries[i].Channel.Remaining(now) <= 0.0))
                    _entries[i] = default;
            }
        }

        public void ClearMod(string modId)
        {
            for (int i = 0; i < MaxDetached; i++)
            {
                if (_entries[i].Active && string.Equals(_entries[i].ModId, modId, StringComparison.Ordinal))
                    _entries[i] = default;
            }
        }

        public void ClearBattleOnly()
        {
            for (int i = 0; i < MaxDetached; i++)
            {
                if (_entries[i].Active && (_entries[i].Show & ModShow.Field) == 0 && (_entries[i].Show & ModShow.Menus) == 0)
                    _entries[i] = default;
            }
        }

        public void Clear() => Array.Clear(_entries, 0, MaxDetached);

        public int ActiveCount(double now)
        {
            int n = 0;
            for (int i = 0; i < MaxDetached; i++)
                if (_entries[i].Active && _entries[i].Channel != null && _entries[i].Channel.Remaining(now) > 0.0) n++;
            return n;
        }
    }

    /// <summary>Zero-allocation integer formatting helpers for HUD numbers ("32,899", " / 33,000", "-9,999").</summary>
    public static class HudTextFormat
    {
        public static int FormatNumber(int value, char[] dst, int start = 0)
        {
            int n = value < 0 ? 0 : value;
            Span<char> tmp = stackalloc char[16];
            int len = 0, digits = 0;
            do
            {
                if (digits > 0 && digits % 3 == 0) tmp[len++] = ',';
                tmp[len++] = (char)('0' + (n % 10));
                n /= 10;
                digits++;
            } while (n > 0);
            int pos = start;
            for (int i = len - 1; i >= 0 && pos < dst.Length; i--) dst[pos++] = tmp[i];
            return pos - start;
        }

        public static string CachedNumber(int value, ref int cachedVal, ref string cachedStr)
        {
            if (cachedStr != null && cachedVal == value) return cachedStr;
            cachedVal = value;
            Span<char> buf = stackalloc char[16];
            int n = value < 0 ? 0 : value;
            int len = 0, digits = 0;
            do
            {
                if (digits > 0 && digits % 3 == 0) buf[len++] = ',';
                buf[len++] = (char)('0' + (n % 10));
                n /= 10;
                digits++;
            } while (n > 0);
            Span<char> rev = stackalloc char[len];
            for (int i = 0; i < len; i++) rev[i] = buf[len - 1 - i];
            cachedStr = new string(rev);
            return cachedStr;
        }

        public static string CachedSlashMax(int max, ref int cachedVal, ref string cachedStr)
        {
            if (cachedStr != null && cachedVal == max) return cachedStr;
            cachedVal = max;
            string num = "";
            int dummy = int.MinValue;
            num = CachedNumber(max, ref dummy, ref num);
            cachedStr = " / " + num;
            return cachedStr;
        }

        public static string CachedSignedDelta(int delta, ref int cachedVal, ref string cachedStr)
        {
            if (cachedStr != null && cachedVal == delta) return cachedStr;
            cachedVal = delta;
            int abs = delta < 0 ? -delta : delta;
            string num = "";
            int dummy = int.MinValue;
            num = CachedNumber(abs, ref dummy, ref num);
            cachedStr = (delta < 0 ? "-" : "+") + num;
            return cachedStr;
        }
    }

    /// <summary>Pure front-to-back fiend plate placement using the shared smooth <see cref="HudAvoidance"/> rule.</summary>
    public static class HudFollowLayout
    {
        public struct Input
        {
            public int Slot;
            public float HeadX, HeadY, Width, Height, Depth;
            public float PrevOffset;
            public float PrevOffsetX;
            public bool WasPlaced;
            public ModHudAvoidHud AvoidHud;
            public bool HasAvoidHud;
            /// <summary>Lane B375: vertical space reserved directly above the bar for this battler's badge row (0 = none).</summary>
            public float TopReserve;
            /// <summary>Lane B375: minimum combined horizontal width to reserve (e.g. when the badge row is wider than the bar).</summary>
            public float MinSpanWidth;
        }

        public struct Output
        {
            public int Slot;
            public Rect Rect;
            public float Alpha;
            public float Offset;
            public float OffsetX;
            public bool Placed;
        }

        public static float EaseAlpha(double dtSec) => HudAvoidance.EaseAlpha(dtSec);

        public static int Place(Input[] inputs, int count, Rect[] hudRects, int hudCount, bool hasBossBand, Rect bossBand,
            float layerW, float layerH, float gap, float inset, ModHudOverlap overlap, ModHudAvoidHud hudMode, float hudFade,
            float motion, Output[] outputs)
        {
            int hc = hudRects != null ? Math.Min(hudCount, Math.Min(hudRects.Length, 32)) : 0;
            Span<HudKeepOut> hudKeepOuts = stackalloc HudKeepOut[hc];
            for (int i = 0; i < hc; i++)
                hudKeepOuts[i] = new HudKeepOut(hudRects[i], HudAvoidDir.Up, screenEdge: true);
            return Place(inputs, count, hudKeepOuts, hasBossBand, bossBand, layerW, layerH, gap, inset,
                overlap, hudMode, hudFade, motion, outputs);
        }

        public static int Place(Input[] inputs, int count, ReadOnlySpan<HudKeepOut> hudKeepOuts, bool hasBossBand, Rect bossBand,
            float layerW, float layerH, float gap, float inset, ModHudOverlap overlap, ModHudAvoidHud hudMode, float hudFade,
            float motion, Output[] outputs)
        {
            if (count <= 0 || layerW <= 0f || layerH <= 0f) return 0;
            // Lane B533: a followed group with no valid screen point (non-finite head, behind the camera,
            // or off-screen above/below/beside the layer) is not drawn at all; the first valid point then
            // places it with no travel from a fallback. Never clamp an off-screen head's plate to the
            // top inset and let it float down as the head enters. Filter before the sort so a bad depth
            // cannot poison the ordering either.
            int valid = 0;
            for (int k = 0; k < count; k++)
            {
                var inp = inputs[k];
                if (float.IsFinite(inp.HeadX) && float.IsFinite(inp.HeadY) && float.IsFinite(inp.Depth) && inp.Depth > 0f
                    && inp.HeadX >= 0f && inp.HeadX <= layerW && inp.HeadY >= 0f && inp.HeadY <= layerH)
                    inputs[valid++] = inp;
            }
            count = valid;
            if (count <= 0) return 0;
            // Sort front-to-back (smaller camera depth first; small 0.5-unit depth band ties by slot ascending
            // to prevent idle Z-bobbing from flipping adjacent plates' stacking order).
            for (int k = 1; k < count; k++)
            {
                var cur = inputs[k];
                int i = k;
                while (i > 0 && IsFrontOf(cur, inputs[i - 1]))
                {
                    inputs[i] = inputs[i - 1];
                    i--;
                }
                inputs[i] = cur;
            }

            float margin = HudAvoidance.DefaultMargin(gap);
            var viewport = new Rect(inset, inset, Mathf.Max(0f, layerW - 2f * inset), Mathf.Max(0f, layerH - 2f * inset));
            int hudCount = hudKeepOuts.Length;

            // Stack-allocated keep-out list: [0..hudValidCount) are HUD chrome keep-outs, [hudValidCount..staticCount)
            // is bossBand, [staticCount..totalKeepOuts) are previously placed fiend plates (zero heap alloc).
            const int MaxKeepOuts = 64;
            Span<HudKeepOut> keepOuts = stackalloc HudKeepOut[MaxKeepOuts];
            int hudValidCount = 0;
            for (int h = 0; h < hudCount && hudValidCount < MaxKeepOuts; h++)
                if (hudKeepOuts[h].IsValid)
                    keepOuts[hudValidCount++] = hudKeepOuts[h];
            int staticCount = hudValidCount;
            if (hasBossBand && bossBand.width > 0.5f && bossBand.height > 0.5f && staticCount < MaxKeepOuts)
                keepOuts[staticCount++] = new HudKeepOut(bossBand, HudAvoidDir.Vertical, screenEdge: false);

            int n = 0;
            // Track each placed combined rect (bar + TopReserve) so later fiends never intrude on earlier badge rows
            Span<Rect> reservedRects = stackalloc Rect[Math.Min(count, MaxKeepOuts)];
            for (int k = 0; k < count && n < outputs.Length; k++)
            {
                var b = inputs[k];
                float topRes = Mathf.Max(0f, b.TopReserve);
                float totalH = b.Height + topRes;
                float barHalf = Mathf.Min(b.Width * 0.5f, layerW * 0.5f - inset);
                float spanW = Mathf.Max(b.Width, b.MinSpanWidth);
                float spanHalf = Mathf.Min(spanW * 0.5f, layerW * 0.5f - inset);
                if (barHalf <= 0f || layerH < 2f * inset + totalH) continue;
                float cx = Mathf.Clamp(b.HeadX, inset + spanHalf, layerW - inset - spanHalf);
                float baseTop = Mathf.Clamp(b.HeadY - gap - totalH, inset, layerH - inset - totalH);
                var baseCombined = new Rect(cx - spanHalf, baseTop, spanHalf * 2f, totalH);

                var mode = b.HasAvoidHud ? b.AvoidHud : hudMode;
                int totalKeepOuts = staticCount;
                if (overlap == ModHudOverlap.Stack)
                {
                    for (int p = 0; p < n && totalKeepOuts < MaxKeepOuts; p++)
                        keepOuts[totalKeepOuts++] = new HudKeepOut(reservedRects[p], HudAvoidDir.Vertical, screenEdge: false);
                }

                // Stateless target offset from baseCombined -> temporally eased over dt (zero feedback oscillation).
                var activeKeepOuts = mode == ModHudAvoidHud.MoveUp
                    ? keepOuts.Slice(0, totalKeepOuts)
                    : keepOuts.Slice(hudValidCount, totalKeepOuts - hudValidCount);
                Vector2 targetOff = HudAvoidance.Resolve(baseCombined, activeKeepOuts, viewport,
                    gap, margin, b.PrevOffset, b.WasPlaced);
                Vector2 curOff = HudAvoidance.StepOffset(new Vector2(b.PrevOffsetX, b.PrevOffset), targetOff, b.WasPlaced, motion);
                var finalCombined = HudAvoidance.ClampToViewport(
                    new Rect(baseCombined.x + curOff.x, baseCombined.y + curOff.y, baseCombined.width, baseCombined.height), viewport);
                // The bar itself sits at the bottom of the reserved box, centred horizontally within the reserved span.
                var finalRect = new Rect(finalCombined.center.x - barHalf, finalCombined.yMax - b.Height, barHalf * 2f, b.Height);

                float alpha = 1f;
                if (mode == ModHudAvoidHud.Fade || mode == ModHudAvoidHud.Hide)
                {
                    for (int h = 0; h < hudCount; h++)
                    {
                        if (!hudKeepOuts[h].IsValid || !Intersects(finalCombined, hudKeepOuts[h].Bounds)) continue;
                        alpha = mode == ModHudAvoidHud.Hide ? 0f : hudFade;
                        break;
                    }
                }
                if (alpha <= 0.001f) continue;
                if (overlap == ModHudOverlap.Fade)
                {
                    for (int p = 0; p < n; p++)
                        if (Intersects(finalCombined, reservedRects[p])) { alpha *= 0.4f; break; }
                }
                if (n < reservedRects.Length) reservedRects[n] = finalCombined;
                outputs[n++] = new Output
                {
                    Slot = b.Slot,
                    Rect = finalRect,
                    Alpha = alpha,
                    Offset = finalCombined.y - baseCombined.y,
                    OffsetX = finalCombined.x - baseCombined.x,
                    Placed = true,
                };
            }
            return n;
        }

        private static bool IsFrontOf(in Input a, in Input b)
        {
            float dd = a.Depth - b.Depth;
            if (Mathf.Abs(dd) < 0.5f) return a.Slot < b.Slot;
            return dd < 0f;
        }

        public static bool Intersects(Rect a, Rect b) => HudAvoidance.Intersects(a, b);
    }

    /// <summary>
    /// Canonical Herald boss bar &amp; Ink fiend plate typography, colour, gradient, and outline specification
    /// (matching <c>HpHerald.Pure.cs</c>, <c>HpBars.Pure.cs</c>, <c>BarRenderer.HpBars.cs</c>, and
    /// <c>BarRenderer.FiendBars.cs</c> from <c>fflocal-boxbars</c>). Pure and testable in EditMode.
    /// </summary>
    public static class HudHeraldStyle
    {
        // Fonts & design-unit sizes (1080p)
        public const string EpithetFont = "cinzel";
        public const float EpithetSize = 15.6f;
        public const float EpithetReferenceLetterSpacing = 5.0f;
        public const float EpithetLetterSpacing = 7.5f; // 1.5x reference gap so Cinzel subtitle clearly breathes
        public const float EpithetMargin = 40.0f;
        public const float EpithetMinScale = 0.6f;

        public const string NameFont = "cinzel";
        public const float NameSize = 36.0f;
        public const float NameLetterSpacing = 3.6f;

        public const string NumFont = "barlow";
        public const float NumSize = 21.0f;
        public const float NumLetterSpacing = 0.4f;

        public const string MaxFont = "barlow-semibold";
        public const float MaxSize = 15.0f;

        public const string WatermarkFont = "cinzel";
        public const float WatermarkSize = 54.0f;
        public const float WatermarkLetterSpacing = 14.0f;
        // Soft staggered 9-copy SDF blur stack (1 center + 4 inner @ 1.8 + 4 outer @ 3.3, 45-deg staggered) matching
        // reference BarRenderer.HpBars.cs watermark() (17 copies across 2.2 / 4.4 rings) in Unity URP Linear space.
        // Each copy uses faceAlpha = 0.50 * shadowAlpha so UIElements' face-over-underlay SDF composite is C0
        // continuous across every glyph edge (no crisp front fill and no hollow interior punch-out).
        public const int WatermarkRingCopies = 8;
        public const int WatermarkTotalCopies = 1 + WatermarkRingCopies;
        // Lane B429 (dome06, owner: "soft but not blurry ... much blurrier"): B340's 0.09 em blur and 1.8/3.3 px rings
        // left solid letters with soft edges. The blur is now 0.22 em and the rings spread 4.0/7.5 px (54 px text), so
        // the words dissolve into a glow you read by shape, as the reference's watermark does.
        public const float WatermarkInnerRing = 4.0f;
        public const float WatermarkOuterRing = 7.5f;
        public const float WatermarkBlurRatio = 0.22f;
        public const float WatermarkFaceAlphaRatio = 0.50f;
        public const float WatermarkCenterShadowAlpha = 0.46f;
        public const float WatermarkInnerShadowAlpha = 0.28f;
        public const float WatermarkOuterShadowAlpha = 0.05f;
        // Precomputed unit directions for the 8 staggered ring copies (4 cardinal inner + 4 diagonal outer; zero trig/alloc).
        private static readonly float[] WatermarkDirX = { 1f, 0f, -1f, 0f, 0.70710678f, -0.70710678f, -0.70710678f, 0.70710678f };
        private static readonly float[] WatermarkDirY = { 0f, 1f, 0f, -1f, 0.70710678f, 0.70710678f, -0.70710678f, -0.70710678f };

        public const string FiendNameFont = "cinzel";
        public const float FiendNameSize = 12.5f;
        public const float FiendNameLetterSpacing = 0.8f;
        public const string FiendHpFont = "barlow";
        public const float FiendHpSize = 14.5f;

        public const string HelperNameFont = "cinzel";
        public const float HelperNameSize = 14.0f;
        public const string HelperHpFont = "barlow";
        public const float HelperHpSize = 17.0f;

        // Herald palette (0xRRGGBB)
        public const uint Gold = 0xF3B53A;
        public const uint GoldBright = 0xFFDF8A;
        public const uint EpithetGold = 0xD8C28C;
        public const uint Crimson = 0xE0304E;
        public const uint FinalEpithet = 0xFF9C86;
        public const uint Ink = 0xF4F5F9;
        public const uint Mute = 0xBCC0D8;
        public const uint RimSteel = 0x8E93B4;
        public const uint RimFinal = 0x7A1A26;
        public const uint RimDead = 0x6E7186;
        public const uint DeadText = 0x9AA4B4;
        public const uint NameTop = 0xFFFFFF;
        public const uint NameMid = 0xE6E9F6;
        public const uint NameLowBase = 0xC8CDE6;
        public const uint NameBotBase = 0xAEB5D6;
        public const float NameLowMix = 0.22f;
        public const float NameBotMix = 0.42f;

        // Blade & glass design constants (GlassFrostTopAlpha calibrated for Unity Linear-space blending to match sRGB 0.16)
        public const float BladeY0 = 77f, BladeY1 = 93f, BladeHeight = 16f, BladeTip = 16f, BladeRim = 3f;
        public const float GlassWashAlpha = 0.48f, GlassTintMix = 0.42f, GlassTintWashAlpha = 0.52f;
        public const float GlassFrostTopAlpha = 0.06f, GlassShadeBottomAlpha = 0.30f;

        /// <summary>Fill pass outline width is always zero so SDF outlines never eat inward into thin glyph strokes.</summary>
        public const float FillOutlineWidth = 0f;

        /// <summary>Backing stroke width placed behind the full-weight fill label (never on the fill label itself).</summary>
        public static float BackingOutlineWidth(float fontSize, bool outline, bool watermark) =>
            (!outline || watermark) ? 0f : Mathf.Clamp(fontSize * 0.085f, 1.1f, 2.8f);

        /// <summary>Soft SDF shadow blur radius (panel px) for a watermark label of <paramref name="fontSizePx"/>.</summary>
        public static float WatermarkBlurRadius(float fontSizePx) =>
            Mathf.Max(1.5f, fontSizePx * WatermarkBlurRatio);

        /// <summary>
        /// Lane B429: the Gaussian sigma (panel px) of the blur filter over a whole watermark word. The SDF shadows
        /// soften only the glyph edges (the text shader keeps the face crisp); this blurs what is drawn.
        /// Lane B580 (owner, 2026-12-20): "a little bit too blurry ... maybe like 80% of current blur would be good",
        /// so 0.11 became 0.088 (0.11 x 0.8). This one ratio is the word's blur knob: the ring copies' own soft
        /// shadow (<see cref="WatermarkBlurRadius"/>) is the glow and stays as it was.
        /// </summary>
        public const float WatermarkFilterRatio = 0.088f;
        public static float WatermarkFilterSigma(float fontSizePx) => Mathf.Max(1f, fontSizePx * WatermarkFilterRatio);

        /// <summary>Offset (panel px) and shadow alpha for ring copy <paramref name="ringIdx"/> (0..7) of a soft watermark.</summary>
        public static void WatermarkRingCopy(int ringIdx, float fontSizePx, out float ox, out float oy, out float shadowAlpha)
        {
            float scale = fontSizePx / WatermarkSize;
            bool outer = ringIdx >= 4;
            float r = (outer ? WatermarkOuterRing : WatermarkInnerRing) * scale;
            ox = WatermarkDirX[ringIdx] * r;
            oy = WatermarkDirY[ringIdx] * r;
            shadowAlpha = outer ? WatermarkOuterShadowAlpha : WatermarkInnerShadowAlpha;
        }

        /// <summary>
        /// Lane B491: how far (panel px, on every side) a soft watermark word's ink reaches past its own text box: the
        /// outer ring copies' offset plus the SDF shadow's blur, and a pixel for sampling at the edge. The blur filter draws
        /// only what lies inside its element, so that element is the word's box grown by this on every side.
        /// </summary>
        public static float WatermarkBoxPad(float fontSizePx) =>
            Mathf.Ceil(WatermarkOuterRing * fontSizePx / WatermarkSize + WatermarkBlurRadius(fontSizePx)) + 1f;

        /// <summary>
        /// Lane B491: the element that carries a watermark word's blur filter. <paramref name="wordW"/> x
        /// <paramref name="wordH"/> is the word's own box (its width cut at <paramref name="maxW"/> where that is set) and
        /// <paramref name="fontSizePx"/> its font size. The element is that box grown by <see cref="WatermarkBoxPad"/> on
        /// every side: <paramref name="x"/> and <paramref name="y"/> are its top-left against the word's (the pad up and
        /// to the left), <paramref name="width"/> and <paramref name="height"/> its size. The word's copies sit the
        /// <paramref name="pad"/> in from the element's corner, so the word is drawn where it was.
        /// </summary>
        public static void WatermarkBox(float wordW, float wordH, float maxW, float fontSizePx,
            out float pad, out float x, out float y, out float width, out float height)
        {
            float w = Mathf.Ceil(Mathf.Max(1f, maxW > 0f ? Mathf.Min(wordW, maxW) : wordW));
            float h = Mathf.Ceil(Mathf.Max(1f, wordH));
            pad = WatermarkBoxPad(fontSizePx);
            x = -pad;
            y = -pad;
            width = w + 2f * pad;
            height = h + 2f * pad;
        }

        /// <summary>
        /// Lane B491: true when the element <see cref="WatermarkBox"/> gives holds all nine copies of the word: the centre
        /// and the eight ring copies at their offsets, each with its SDF shadow's blur around it. With the word's own box
        /// the outer ring and the shadow were trimmed at the element's edge.
        /// </summary>
        public static bool WatermarkBoxHolds(float wordW, float wordH, float maxW, float fontSizePx)
        {
            WatermarkBox(wordW, wordH, maxW, fontSizePx, out float pad, out float x, out float y, out float width, out float height);
            float w = Mathf.Max(1f, maxW > 0f ? Mathf.Min(wordW, maxW) : wordW);
            float blur = WatermarkBlurRadius(fontSizePx);
            float wordX = x + pad, wordY = y + pad; // the word's own corner: the pad in from the element's
            for (int ri = 0; ri < WatermarkRingCopies; ri++)
            {
                WatermarkRingCopy(ri, fontSizePx, out float ox, out float oy, out _);
                float copyX = wordX + ox, copyY = wordY + oy;
                if (copyX - blur < x || copyX + w + blur > x + width || copyY - blur < y || copyY + wordH + blur > y + height)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Converts desired letter-spacing in UI panel pixels (<paramref name="lsPx"/>) at <paramref name="fontSizePx"/>
        /// into Unity UI Toolkit TextCore's <c>characterSpacing</c> units (1/100 em): <c>UITKTextHandle</c> forwards
        /// <c>style.letterSpacing.value</c> verbatim into <c>characterSpacing</c>, which <c>TextGenerator</c> multiplies
        /// by <c>fontSize * 0.01f</c>.
        /// </summary>
        public static float LetterSpacingToTextCoreUnits(float lsPx, float fontSizePx) =>
            fontSizePx > 0.001f ? lsPx * (100f / fontSizePx) : 0f;

        /// <summary>Actual drawn pixel gap produced by a TextCore <c>style.letterSpacing.value</c> at <paramref name="fontSizePx"/>.</summary>
        public static float DrawnLetterSpacingPx(float styleLetterSpacingValue, float fontSizePx) =>
            styleLetterSpacingValue * (fontSizePx * 0.01f);

        /// <summary>
        /// Shrink-to-fit scale for a centred subtitle inside a plate <paramref name="plateW"/> wide, keeping
        /// <paramref name="margin"/> * <paramref name="s"/> clear at each end, clamped to [<paramref name="minScale"/>, 1].
        /// </summary>
        public static float FitPlateScale(float plateW, float textW, float s, float margin = EpithetMargin, float minScale = EpithetMinScale)
        {
            if (textW <= 0f || plateW <= 0f) return 1f;
            float room = plateW - 2f * margin * s;
            if (room <= 0f) return minScale;
            return Mathf.Clamp(room / textW, minScale, 1f);
        }

        /// <summary>Computes the 4-stop vertical silver-to-theme boss name gradient (HpHerald.name_tint).</summary>
        public static void NameGradient(uint themeTop, uint themeMid, out uint top, out uint mid, out uint low, out uint bottom)
        {
            top = NameTop;
            mid = NameMid;
            low = HudGeom.MixRgb(NameLowBase, themeTop, NameLowMix);
            bottom = HudGeom.MixRgb(NameBotBase, themeMid, NameBotMix);
        }

        /// <summary>Samples a 4-stop vertical gradient at stops (0.0, 0.55, 0.80, 1.0).</summary>
        public static uint SampleFourStop(float t, uint c0, uint c1, uint c2, uint c3)
        {
            t = HudGeom.Clamp01(t);
            if (t <= 0.55f) return HudGeom.MixRgb(c0, c1, t / 0.55f);
            if (t <= 0.80f) return HudGeom.MixRgb(c1, c2, (t - 0.55f) / 0.25f);
            return HudGeom.MixRgb(c2, c3, (t - 0.80f) / 0.20f);
        }
    }
}
