// FFXU (lane B217, autosave-chocobo): original procedural chibi running chocobo autosave indicator.
#nullable enable
using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>Settings › Interface › Autosave indicator (lane B217; default Chocobo).</summary>
    public enum AutosaveIndicatorMode
    {
        Chocobo = 0,
        Text = 1,
        Off = 2,
    }

    /// <summary>
    /// Pure real-time clock for the autosave indicator: fade-in/out (~0.2 s) inside the active window
    /// (<c>now &lt; autosaveUntil</c>) and a 10-frame run cycle stepped from real elapsed seconds (never frame count).
    /// Zero allocations.
    /// </summary>
    internal struct AutosaveIndicatorClock
    {
        internal const int FrameCount = 10;
        internal const double FramesPerSecond = 15.0; // 0.6667 s/cycle; exact 4 display frames per anim frame at 60 fps
        internal const double FadeSeconds = 0.2;

        private bool _visible;
        private double _animStart;
        private double _fadeInStart;
        private double _lastUntil;
        private float _alpha;
        private int _frame;

        internal bool Visible => _visible;
        internal float Alpha => _alpha;
        internal int Frame => _frame;

        /// <summary>Run-cycle frame index (0..FrameCount-1) for elapsed real seconds.</summary>
        internal static int FrameAt(double elapsedSeconds)
        {
            if (elapsedSeconds <= 0.0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
                return 0;
            long step = (long)Math.Floor(elapsedSeconds * FramesPerSecond);
            int idx = (int)(step % FrameCount);
            return idx < 0 ? idx + FrameCount : idx;
        }

        private static float SmoothStep01(double t)
        {
            if (t <= 0.0) return 0f;
            if (t >= 1.0) return 1f;
            float x = (float)t;
            return x * x * (3f - 2f * x);
        }

        internal void Reset()
        {
            _visible = false;
            _animStart = 0;
            _fadeInStart = 0;
            _lastUntil = 0;
            _alpha = 0f;
            _frame = 0;
        }

        /// <summary>
        /// Advances the indicator state from the fixed/live real-time clock <paramref name="now"/>.
        /// While hidden and inactive, performs no work beyond two comparisons.
        /// </summary>
        internal void Step(double now, double autosaveUntil, bool enabled, out bool visible, out float alpha, out int frame)
        {
            if (!enabled || now >= autosaveUntil)
            {
                if (_visible) Reset();
                visible = false;
                alpha = 0f;
                frame = 0;
                return;
            }

            if (!_visible)
            {
                _visible = true;
                _animStart = now;
                _fadeInStart = now;
                _lastUntil = autosaveUntil;
            }
            else if (autosaveUntil > _lastUntil + 1e-6)
            {
                // Re-triggered while fading out: ramp back smoothly from current alpha without jumping or restarting stride.
                if (_alpha < 0.999f && now - _fadeInStart >= FadeSeconds)
                    _fadeInStart = now - _alpha * FadeSeconds;
                _lastUntil = autosaveUntil;
            }

            double fadeInElapsed = Math.Max(0.0, now - _fadeInStart);
            double remaining = Math.Max(0.0, autosaveUntil - now);
            float fadeIn = SmoothStep01(fadeInElapsed / FadeSeconds);
            float fadeOut = SmoothStep01(remaining / FadeSeconds);
            _alpha = fadeIn < fadeOut ? fadeIn : fadeOut;
            _frame = FrameAt(now - _animStart);

            visible = true;
            alpha = _alpha;
            frame = _frame;
        }
    }

    /// <summary>
    /// Original code-generated chibi running chocobo sprite sheet (10 frames, 160x128 each, analytic SDF anti-aliasing).
    /// Drawn entirely from math primitives at startup; nothing derived from game files or external art.
    /// </summary>
    internal static class AutosaveChocoboSprite
    {
        internal const int FrameWidth = 160;
        internal const int FrameHeight = 128;
        internal const int FrameCount = AutosaveIndicatorClock.FrameCount;
        internal const int SheetWidth = FrameWidth * FrameCount;
        internal const int SheetHeight = FrameHeight;

        private const float OutlineWidth = 3.2f;

        // Warm golden chibi palette with dark espresso outline for readability on both bright and dark rooms.
        private static readonly Color ColOutline = new Color(0.169f, 0.094f, 0.039f, 1f);     // #2B180A
        private static readonly Color ColGoldTop = new Color(1.000f, 0.906f, 0.392f, 1f);     // #FFE764
        private static readonly Color ColGoldMid = new Color(1.000f, 0.816f, 0.216f, 1f);     // #FFD037
        private static readonly Color ColGoldShade = new Color(0.941f, 0.635f, 0.110f, 1f);   // #F0A21C
        private static readonly Color ColHighlight = new Color(1.000f, 0.973f, 0.745f, 0.72f);// #FFF8BE
        private static readonly Color ColWingTop = new Color(1.000f, 0.867f, 0.310f, 1f);     // #FFDD4F
        private static readonly Color ColWingShade = new Color(0.922f, 0.592f, 0.102f, 1f);   // #EB971A
        private static readonly Color ColCrestTop = new Color(1.000f, 0.914f, 0.431f, 1f);    // #FFE96E
        private static readonly Color ColBeakTop = new Color(0.996f, 0.631f, 0.141f, 1f);     // #FEA124
        private static readonly Color ColBeakShade = new Color(0.878f, 0.455f, 0.075f, 1f);   // #E07413
        private static readonly Color ColMouth = new Color(0.600f, 0.180f, 0.120f, 1f);       // #992E1F
        private static readonly Color ColLegFront = new Color(0.945f, 0.545f, 0.118f, 1f);    // #F18B1E
        private static readonly Color ColLegBack = new Color(0.792f, 0.412f, 0.082f, 1f);     // #CA6915
        private static readonly Color ColEye = new Color(0.125f, 0.071f, 0.039f, 1f);         // #20120A
        private static readonly Color ColCheek = new Color(1.000f, 0.490f, 0.392f, 0.55f);    // #FF7D64
        private static readonly Color ColDustFill = new Color(1.000f, 0.973f, 0.894f, 0.90f); // #FFF8E4
        private static readonly Color ColDustEdge = new Color(0.240f, 0.165f, 0.102f, 0.52f); // #3D2A1A
        private static readonly Color ColShadow = new Color(0.090f, 0.055f, 0.028f, 0.32f);   // #170E07

        /// <summary>
        /// Mip levels: 160x128, 80x64 and 40x32 per frame. The sprite is drawn at 50x40 (720p, 4:3) to 100x80
        /// (3440x1440) physical pixels, a 1.6-3.2x shrink that plain bilinear sampling aliases; each frame stays
        /// whole-texel aligned in every level kept, so no level mixes two frames.
        /// </summary>
        internal const int MipCount = 3;

        /// <summary>
        /// Draws the 10-frame horizontal sheet's pixels (~80 ms). Pure math, no Unity objects: it runs on a worker
        /// thread (review: it took 81-83 ms of the main thread at start-up when it ran in the constructor).
        /// </summary>
        internal static Color32[] BuildPixels()
        {
            var pixels = new Color32[SheetWidth * SheetHeight];
            // Working RGBA float buffer for one frame (avoids 8-bit quantization across layers).
            var frameBuf = new float[FrameWidth * FrameHeight * 4];

            for (int f = 0; f < FrameCount; f++)
            {
                Array.Clear(frameBuf, 0, frameBuf.Length);
                RenderFrame(frameBuf, (float)f / FrameCount);
                BlitFrame(frameBuf, pixels, f);
            }
            return pixels;
        }

        /// <summary>Main thread: uploads <see cref="BuildPixels"/>'s result as the mipmapped, trilinear sheet.</summary>
        internal static Texture2D CreateTexture(Color32[] pixels)
        {
            var tex = new Texture2D(SheetWidth, SheetHeight, TextureFormat.RGBA32, MipCount, false)
            {
                name = "FFXU_AutosaveChocoboSheet",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true); // mips from level 0; the CPU copy is freed
            return tex;
        }

        /// <summary>UV rect for frame <paramref name="frame"/> with half-texel inset to prevent neighbor bleed.</summary>
        internal static Rect FrameUv(int frame)
        {
            int idx = Mathf.Clamp(frame, 0, FrameCount - 1);
            float halfU = 0.5f / SheetWidth;
            float halfV = 0.5f / SheetHeight;
            float u0 = (float)idx / FrameCount + halfU;
            float u1 = (float)(idx + 1) / FrameCount - halfU;
            return Rect.MinMaxRect(u0, halfV, u1, 1f - halfV);
        }

        private static void BlitFrame(float[] src, Color32[] dst, int frameIndex)
        {
            int xOff = frameIndex * FrameWidth;
            for (int y = 0; y < FrameHeight; y++)
            {
                int dstRow = y * SheetWidth + xOff;
                int srcRow = y * FrameWidth;
                for (int x = 0; x < FrameWidth; x++)
                {
                    int si = (srcRow + x) * 4;
                    float a = Mathf.Clamp01(src[si + 3]);
                    if (a <= 0.0005f)
                    {
                        dst[dstRow + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }
                    // Convert premultiplied float buffer back to straight RGBA32.
                    float invA = 1f / a;
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(src[si + 0] * invA * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(src[si + 1] * invA * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(src[si + 2] * invA * 255f), 0, 255);
                    byte ba = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    dst[dstRow + x] = new Color32(r, g, b, ba);
                }
            }
        }

        private static void RenderFrame(float[] buf, float p)
        {
            float twoPi = 2f * Mathf.PI;
            float fourPi = 4f * Mathf.PI;

            // Two bounces per full 2-leg stride cycle.
            float bob = -Mathf.Cos(fourPi * p);
            float bodyBobY = 3.6f * bob;
            float headBobY = 4.3f * (-Mathf.Cos(fourPi * (p - 0.05f)));
            float crestBounce = Mathf.Sin(fourPi * (p - 0.13f));
            float tailWag = Mathf.Sin(fourPi * (p - 0.09f));
            float wingFlap = Mathf.Sin(fourPi * (p - 0.04f));
            float bodyTilt = -0.11f + 0.045f * Mathf.Sin(fourPi * p);

            // 1. Ground shadow (widens slightly at foot contact, narrows at bounce peak).
            DrawSoftShadow(buf, 88f, 12.5f, 25.5f - 2.8f * bob, 4.2f - 0.55f * bob);

            // 2. Trailing dust puffs behind the feet (2 alternating bursts per cycle).
            DrawDustPuff(buf, (p + 0.78f) % 1f, 0f);
            DrawDustPuff(buf, (p + 0.28f) % 1f, 2.5f);

            // 3. Back leg (slightly darker orange, 180 deg out of phase with front leg).
            DrawLeg(buf, (p + 0.5f) % 1f, 87f, 36f + bodyBobY, ColLegBack);

            // 4. Tail feathers (3 plump feathers at the rear, wagging).
            DrawTail(buf, 62f, 52f + bodyBobY, tailWag);

            // 5. Unified chibi Body + Chest + Big Head silhouette (smooth-min SDF with warm gradient & outline).
            Vector2 bodyCenter = new Vector2(84f, 49f + bodyBobY);
            Vector2 chestCenter = new Vector2(99f, 52.5f + bodyBobY);
            Vector2 headCenter = new Vector2(105f, 78f + headBobY);
            DrawBodyAndHead(buf, bodyCenter, bodyTilt, chestCenter, headCenter);

            // 6. Front leg (pumping forward/back, with a small fluffy yellow thigh cuff at the hip).
            DrawLeg(buf, p, 81f, 36.5f + bodyBobY, ColLegFront);
            DrawThighFluff(buf, 81f, 38.5f + bodyBobY);

            // 7. Small cute flapping wing on the near side of the body.
            DrawWing(buf, 79f, 51f + bodyBobY, -0.28f + 0.24f * wingFlap);

            // 8. Bouncing 3-feather crest on top of the big head.
            DrawCrest(buf, 100f, 96.5f + headBobY, crestBounce);

            // 9. Cute beak (slightly open happy running chirp).
            DrawBeak(buf, 124f, 73.5f + headBobY);

            // 10. Big expressive chibi eye + soft rosy cheek blush.
            DrawFace(buf, 114.5f, 79.5f + headBobY);
        }

        // ---- Composite helpers (premultiplied-alpha Porter-Duff "over") -----------------------------------------

        private static void BlendPixel(float[] buf, int x, int y, Color col, float cov)
        {
            float sa = col.a * cov;
            if (sa <= 0.0001f) return;
            int i = (y * FrameWidth + x) * 4;
            float invSa = 1f - sa;
            buf[i + 0] = col.r * sa + buf[i + 0] * invSa;
            buf[i + 1] = col.g * sa + buf[i + 1] * invSa;
            buf[i + 2] = col.b * sa + buf[i + 2] * invSa;
            buf[i + 3] = sa + buf[i + 3] * invSa;
        }

        private static void CompositeOutlinedSdf(float[] buf, int x, int y, float d, Color fill, float outlineW)
        {
            float outerCov = Mathf.Clamp01(0.5f - (d - outlineW));
            if (outerCov <= 0.0001f) return;
            float innerCov = Mathf.Clamp01(0.5f - d);
            // Smoothly transition from outline color to fill color across d = 0.
            float r = Mathf.Lerp(ColOutline.r, fill.r, innerCov);
            float g = Mathf.Lerp(ColOutline.g, fill.g, innerCov);
            float b = Mathf.Lerp(ColOutline.b, fill.b, innerCov);
            BlendPixel(buf, x, y, new Color(r, g, b, 1f), outerCov);
        }

        // ---- SDF primitives -------------------------------------------------------------------------------------

        private static float SdCircle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        private static float SdEllipse(Vector2 p, Vector2 c, float rx, float ry, float cosA, float sinA)
        {
            float dx = p.x - c.x;
            float dy = p.y - c.y;
            float lx = dx * cosA + dy * sinA;
            float ly = -dx * sinA + dy * cosA;
            float qx = lx / rx;
            float qy = ly / ry;
            float k0 = Mathf.Sqrt(qx * qx + qy * qy);
            if (k0 < 1e-5f) return -Mathf.Min(rx, ry);
            float gx = lx / (rx * rx);
            float gy = ly / (ry * ry);
            float k1 = Mathf.Sqrt(gx * gx + gy * gy);
            return k0 * (k0 - 1f) / k1;
        }

        private static float SdTaperedCapsule(Vector2 p, Vector2 a, Vector2 b, float ra, float rb)
        {
            Vector2 ba = b - a;
            float l2 = Vector2.Dot(ba, ba);
            if (l2 < 1e-5f) return (p - a).magnitude - Mathf.Max(ra, rb);
            float h = Mathf.Clamp01(Vector2.Dot(p - a, ba) / l2);
            float r = Mathf.Lerp(ra, rb, h);
            return (p - (a + ba * h)).magnitude - r;
        }

        private static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // ---- Layers ---------------------------------------------------------------------------------------------

        private static void DrawSoftShadow(float[] buf, float cx, float cy, float rx, float ry)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx - 4));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(cx + rx + 4));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry - 4));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(cy + ry + 4));
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y + 0.5f - cy) / ry;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x + 0.5f - cx) / rx;
                    float r2 = dx * dx + dy * dy;
                    if (r2 >= 1.4f) continue;
                    float falloff = SmoothStep(1f - Mathf.Sqrt(r2) * 0.85f);
                    BlendPixel(buf, x, y, ColShadow, falloff);
                }
            }
        }

        private static void DrawDustPuff(float[] buf, float phase, float yOffset)
        {
            if (phase >= 0.72f) return;
            float u = phase / 0.72f;
            float alpha = u < 0.16f ? SmoothStep(u / 0.16f) : 1f - SmoothStep((u - 0.16f) / 0.84f);
            if (alpha <= 0.01f) return;

            float cx = Mathf.Lerp(56f, 15f, u);
            float cy = Mathf.Lerp(17f, 29f, u) + yOffset * u;
            float scale = Mathf.Lerp(0.65f, 1.15f, Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 0.9f)));

            // Asymmetric little speed-dust cloud + small trailing wisp behind it.
            Vector2 p1 = new Vector2(cx, cy);
            Vector2 p2 = new Vector2(cx - 4.6f * scale, cy + 3.2f * scale);
            Vector2 p3 = new Vector2(cx + 4.8f * scale, cy - 0.8f * scale);
            Vector2 p4 = new Vector2(cx - 10.2f * scale, cy - 1.2f * scale);
            float r1 = 5.2f * scale;
            float r2 = 3.7f * scale;
            float r3 = 3.2f * scale;
            float r4 = 2.4f * scale;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - 17f));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(cx + 12f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - 10f));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(cy + 13f));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SmoothMin(SdCircle(pt, p1, r1), SdCircle(pt, p2, r2), 2.0f);
                    d = SmoothMin(d, SdCircle(pt, p3, r3), 1.8f);
                    d = Mathf.Min(d, SdCircle(pt, p4, r4));
                    float outer = Mathf.Clamp01(0.5f - (d - 1.5f));
                    if (outer <= 0.001f) continue;
                    float inner = Mathf.Clamp01(0.5f - d);
                    Color c = Color.Lerp(ColDustEdge, ColDustFill, inner);
                    BlendPixel(buf, x, y, c, outer * alpha);
                }
            }
        }

        private static void DrawLeg(float[] buf, float lp, float hipX, float hipY, Color legColor)
        {
            float footX, footY, footAngle;
            if (lp < 0.45f)
            {
                // Stance push-off along the ground.
                float t = lp / 0.45f;
                footX = Mathf.Lerp(hipX + 17f, hipX - 20f, t);
                footY = 15.5f + 1.6f * Mathf.Sin(Mathf.PI * t);
                footAngle = Mathf.Lerp(0.20f, -0.46f, t);
            }
            else
            {
                // High playful swing forward.
                float t = (lp - 0.45f) / 0.55f;
                footX = Mathf.Lerp(hipX - 20f, hipX + 17f, SmoothStep(t));
                footY = 16f + 15.0f * Mathf.Sin(Mathf.PI * t);
                footAngle = Mathf.Lerp(-0.52f, 0.24f, t);
            }

            Vector2 hip = new Vector2(hipX, hipY);
            Vector2 ankle = new Vector2(footX, footY);
            // Bird-like ankle joint bends slightly backward.
            Vector2 mid = (hip + ankle) * 0.5f;
            Vector2 knee = new Vector2(mid.x - 4.8f, mid.y + 1.5f);

            float ca = Mathf.Cos(footAngle);
            float sa = Mathf.Sin(footAngle);
            Vector2 fwd = new Vector2(ca, sa);
            Vector2 up = new Vector2(-sa, ca);

            Vector2 toe1 = ankle + fwd * 8.5f + up * 0.5f;
            Vector2 toe2 = ankle + fwd * 7.0f - up * 2.4f;
            Vector2 toeBack = ankle - fwd * 5.2f + up * 0.4f;

            float minX = Mathf.Min(Mathf.Min(hip.x, knee.x), Mathf.Min(toeBack.x, toe1.x)) - 10f;
            float maxX = Mathf.Max(Mathf.Max(hip.x, knee.x), Mathf.Max(toe1.x, toe2.x)) + 10f;
            float minY = Mathf.Min(Mathf.Min(ankle.y, toe2.y), toeBack.y) - 9f;
            float maxY = Mathf.Max(hip.y, knee.y) + 9f;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(minX));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(maxX));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(minY));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(maxY));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SdTaperedCapsule(pt, hip, knee, 3.6f, 2.9f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, knee, ankle, 2.9f, 2.7f), 1.8f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, ankle, toe1, 2.5f, 1.9f), 1.4f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, ankle, toe2, 2.2f, 1.7f), 1.4f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, ankle, toeBack, 2.1f, 1.6f), 1.4f);
                    CompositeOutlinedSdf(buf, x, y, d, legColor, OutlineWidth * 0.92f);
                }
            }
        }

        private static void DrawThighFluff(float[] buf, float cx, float cy)
        {
            // Small golden fluff patch over the front hip so the leg joins the round chibi body seamlessly.
            Vector2 c = new Vector2(cx, cy);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - 10));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(cx + 10));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - 8));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(cy + 8));
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SdEllipse(pt, c, 7.2f, 4.8f, 1f, 0f);
                    float cov = Mathf.Clamp01(0.5f - d);
                    if (cov <= 0.001f) continue;
                    Color fill = Color.Lerp(ColGoldShade, ColGoldMid, SmoothStep((pt.y - (cy - 4f)) / 8f));
                    BlendPixel(buf, x, y, fill, cov);
                }
            }
        }

        private static void DrawTail(float[] buf, float bx, float by, float wag)
        {
            float baseAng = wag * 0.14f;
            Vector2 root = new Vector2(bx, by);
            Vector2 tip1 = root + Polar(20f, 2.28f + baseAng);
            Vector2 tip2 = root + Polar(22.5f, 2.66f + baseAng);
            Vector2 tip3 = root + Polar(17.5f, 3.04f + baseAng);

            int x0 = Mathf.Max(0, Mathf.FloorToInt(bx - 32));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(bx + 14));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(by - 14));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(by + 30));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SdTaperedCapsule(pt, root, tip1, 5.4f, 3.6f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, root, tip2, 5.8f, 3.8f), 2.5f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, root, tip3, 5.0f, 3.2f), 2.5f);
                    float grad = SmoothStep((pt.y - (by - 6f)) / 24f);
                    Color fill = Color.Lerp(ColGoldShade, ColGoldTop, grad);
                    CompositeOutlinedSdf(buf, x, y, d, fill, OutlineWidth);
                }
            }
        }

        private static void DrawBodyAndHead(float[] buf, Vector2 bodyC, float bodyTilt, Vector2 chestC, Vector2 headC)
        {
            float cb = Mathf.Cos(bodyTilt);
            float sb = Mathf.Sin(bodyTilt);

            int x0 = Mathf.Max(0, Mathf.FloorToInt(bodyC.x - 32));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(headC.x + 30));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(bodyC.y - 26));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(headC.y + 30));

            Vector2 headHighlight = new Vector2(headC.x - 2f, headC.y + 11.5f);
            Vector2 backHighlight = new Vector2(bodyC.x - 4f, bodyC.y + 10.5f);

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float dBody = SdEllipse(pt, bodyC, 24.5f, 19.5f, cb, sb);
                    float dChest = SdCircle(pt, chestC, 14.5f);
                    float dHead = SdEllipse(pt, headC, 23.0f, 21.5f, 1f, 0f);

                    float d = SmoothMin(dBody, dChest, 7.0f);
                    d = SmoothMin(d, dHead, 8.0f);

                    float outerCov = Mathf.Clamp01(0.5f - (d - OutlineWidth));
                    if (outerCov <= 0.0001f) continue;

                    // Warm sunlit top-to-belly gradient.
                    float vGrad = SmoothStep((pt.y - (bodyC.y - 17f)) / 62f);
                    Color fill = vGrad < 0.45f
                        ? Color.Lerp(ColGoldShade, ColGoldMid, vGrad / 0.45f)
                        : Color.Lerp(ColGoldMid, ColGoldTop, (vGrad - 0.45f) / 0.55f);

                    // Soft rim darkening near the very bottom belly for plush 3D volume.
                    float belly = SmoothStep(1f - (pt.y - (bodyC.y - 19f)) / 13f);
                    fill = Color.Lerp(fill, ColGoldShade, belly * 0.45f);

                    // Soft creamy highlights on top of head and upper back.
                    float dHiHead = SdEllipse(pt, headHighlight, 11.5f, 5.2f, 0.96f, 0.28f);
                    float hiH = SmoothStep(1f - Mathf.Max(0f, dHiHead + 3.5f) / 6.5f) * 0.55f;
                    float dHiBack = SdEllipse(pt, backHighlight, 9.5f, 4.2f, 0.96f, -0.26f);
                    float hiB = SmoothStep(1f - Mathf.Max(0f, dHiBack + 3.0f) / 6.0f) * 0.35f;
                    float hi = Mathf.Clamp01(hiH + hiB);
                    fill = Color.Lerp(fill, ColHighlight, hi * ColHighlight.a);

                    CompositeOutlinedSdf(buf, x, y, d, fill, OutlineWidth);
                }
            }
        }

        private static void DrawWing(float[] buf, float cx, float cy, float angle)
        {
            float ca = Mathf.Cos(angle);
            float sa = Mathf.Sin(angle);
            Vector2 wingC = new Vector2(cx, cy);
            Vector2 root = wingC + new Vector2(8f * ca, 8f * sa);
            Vector2 tip = wingC + new Vector2(-13f * ca, -13f * sa);
            Vector2 featherLow = wingC + new Vector2(-9f * ca + 4f * sa, -9f * sa - 4f * ca);

            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - 24));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(cx + 20));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - 18));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(cy + 18));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SdTaperedCapsule(pt, root, tip, 7.5f, 4.2f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, root, featherLow, 6.2f, 3.6f), 2.5f);
                    float grad = SmoothStep((pt.y - (cy - 8f)) / 16f);
                    Color fill = Color.Lerp(ColWingShade, ColWingTop, grad);
                    CompositeOutlinedSdf(buf, x, y, d, fill, OutlineWidth * 0.88f);
                }
            }
        }

        private static void DrawCrest(float[] buf, float bx, float by, float bounce)
        {
            float tilt = bounce * 0.16f;
            Vector2 root = new Vector2(bx, by);
            // 3 windswept chibi chocobo head feathers sweeping playfully back as it sprints.
            Vector2 rootFront = root + new Vector2(4.5f, -1.5f);
            Vector2 tipFront = rootFront + Polar(17.5f, 1.88f + tilt * 0.75f);
            Vector2 rootMid = root + new Vector2(0.0f, -0.8f);
            Vector2 tipMid = rootMid + Polar(22.5f, 2.26f + tilt);
            Vector2 rootBack = root + new Vector2(-4.5f, -2.5f);
            Vector2 tipBack = rootBack + Polar(17.0f, 2.66f + tilt * 1.15f);

            int x0 = Mathf.Max(0, Mathf.FloorToInt(bx - 28));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(bx + 16));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(by - 10));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(by + 27));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SdTaperedCapsule(pt, rootFront, tipFront, 4.6f, 2.5f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, rootMid, tipMid, 5.4f, 2.8f), 2.4f);
                    d = SmoothMin(d, SdTaperedCapsule(pt, rootBack, tipBack, 4.6f, 2.4f), 2.4f);

                    float outerCov = Mathf.Clamp01(0.5f - (d - OutlineWidth));
                    if (outerCov <= 0.0001f) continue;

                    // Seamless blend at the base of the crest into the head (no hard dark cut inside head).
                    float grad = SmoothStep((pt.y - (by - 2f)) / 20f);
                    Color fill = Color.Lerp(ColGoldMid, ColCrestTop, grad);
                    float innerCov = Mathf.Clamp01(0.5f - d);
                    float baseFade = SmoothStep((pt.y - (by - 2.0f)) / 4.2f);
                    float outlineAmt = (1f - innerCov) * baseFade;
                    Color c = Color.Lerp(fill, ColOutline, outlineAmt);
                    float cov = Mathf.Lerp(innerCov, outerCov, baseFade);
                    BlendPixel(buf, x, y, c, cov);
                }
            }
        }

        private static void DrawBeak(float[] buf, float bx, float by)
        {
            // Short, slightly curved chibi chocobo beak (happy running smile).
            Vector2 upperBase = new Vector2(bx - 0.5f, by + 1.8f);
            Vector2 upperMid = new Vector2(bx + 7.5f, by + 1.4f);
            Vector2 upperTip = new Vector2(bx + 13.0f, by - 1.8f);
            Vector2 lowerBase = new Vector2(bx - 1.0f, by - 3.2f);
            Vector2 lowerTip = new Vector2(bx + 8.5f, by - 5.4f);
            Vector2 mouthC = new Vector2(bx + 3.5f, by - 1.8f);

            int x0 = Mathf.Max(0, Mathf.FloorToInt(bx - 8));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(bx + 20));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(by - 13));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(by + 12));

            // Happy little open mouth inside between upper & lower beak.
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float dMouth = SdEllipse(pt, mouthC, 4.8f, 2.8f, 0.98f, -0.18f);
                    float mCov = Mathf.Clamp01(0.5f - dMouth);
                    if (mCov > 0.001f) BlendPixel(buf, x, y, ColMouth, mCov);
                }
            }

            // Lower beak.
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float dLow = SdTaperedCapsule(pt, lowerBase, lowerTip, 3.0f, 1.6f);
                    CompositeOutlinedSdf(buf, x, y, dLow, ColBeakShade, OutlineWidth * 0.85f);
                }
            }

            // Upper beak (curved two-segment smooth union, drawn over lower beak & mouth).
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float d1 = SdTaperedCapsule(pt, upperBase, upperMid, 5.2f, 3.8f);
                    float d2 = SdTaperedCapsule(pt, upperMid, upperTip, 3.7f, 1.7f);
                    float dUp = SmoothMin(d1, d2, 1.8f);
                    float grad = SmoothStep((pt.y - (by - 3f)) / 8f);
                    Color fill = Color.Lerp(ColBeakShade, ColBeakTop, grad);
                    CompositeOutlinedSdf(buf, x, y, dUp, fill, OutlineWidth * 0.90f);
                }
            }
        }

        private static void DrawFace(float[] buf, float ex, float ey)
        {
            // Soft rosy cheek blush just below & slightly left of the eye.
            Vector2 cheekC = new Vector2(ex - 7.0f, ey - 8.5f);
            int cx0 = Mathf.Max(0, Mathf.FloorToInt(cheekC.x - 9));
            int cx1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(cheekC.x + 9));
            int cy0 = Mathf.Max(0, Mathf.FloorToInt(cheekC.y - 6));
            int cy1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(cheekC.y + 6));
            for (int y = cy0; y <= cy1; y++)
            {
                float dy = (y + 0.5f - cheekC.y) / 3.4f;
                for (int x = cx0; x <= cx1; x++)
                {
                    float dx = (x + 0.5f - cheekC.x) / 5.6f;
                    float r2 = dx * dx + dy * dy;
                    if (r2 >= 1.25f) continue;
                    float falloff = SmoothStep(1f - Mathf.Sqrt(r2) * 0.9f);
                    BlendPixel(buf, x, y, ColCheek, falloff);
                }
            }

            // Big glossy chibi eye with bright white main catchlight and tiny warm secondary glint.
            Vector2 eyeC = new Vector2(ex, ey);
            Vector2 glintMain = new Vector2(ex + 1.8f, ey + 2.3f);
            Vector2 glintSmall = new Vector2(ex - 1.5f, ey - 2.6f);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(ex - 8));
            int x1 = Mathf.Min(FrameWidth - 1, Mathf.CeilToInt(ex + 8));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(ey - 9));
            int y1 = Mathf.Min(FrameHeight - 1, Mathf.CeilToInt(ey + 9));

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 pt = new Vector2(x + 0.5f, y + 0.5f);
                    float dEye = SdEllipse(pt, eyeC, 4.6f, 5.8f, 1f, 0f);
                    float cov = Mathf.Clamp01(0.5f - dEye);
                    if (cov <= 0.001f) continue;
                    BlendPixel(buf, x, y, ColEye, cov);

                    float dG1 = SdCircle(pt, glintMain, 2.05f);
                    float g1 = Mathf.Clamp01(0.5f - dG1);
                    if (g1 > 0.001f) BlendPixel(buf, x, y, Color.white, g1 * cov);

                    float dG2 = SdCircle(pt, glintSmall, 0.95f);
                    float g2 = Mathf.Clamp01(0.5f - dG2);
                    if (g2 > 0.001f) BlendPixel(buf, x, y, new Color(1f, 0.94f, 0.80f, 0.85f), g2 * cov);
                }
            }
        }

        private static Vector2 Polar(float len, float angleRad) =>
            new Vector2(len * Mathf.Cos(angleRad), len * Mathf.Sin(angleRad));
    }


    /// <summary>Lane B526: original code-generated cactuar sheet, same size/cycle/painter as the chocobo.
    /// A green cactus body with side arms, a flower, and scurrying legs; drawn from SDF primitives only.</summary>
    internal static class AutosaveCactuarSprite
    {
        internal const int FrameWidth = AutosaveChocoboSprite.FrameWidth;
        internal const int FrameHeight = AutosaveChocoboSprite.FrameHeight;
        internal const int FrameCount = AutosaveChocoboSprite.FrameCount;
        internal const int SheetWidth = AutosaveChocoboSprite.SheetWidth;
        internal const int SheetHeight = AutosaveChocoboSprite.SheetHeight;
        private static readonly Color ColOutline = new Color(0.10f, 0.16f, 0.07f, 1f);
        private static readonly Color ColGreen = new Color(0.22f, 0.62f, 0.28f, 1f);
        private static readonly Color ColGreenLight = new Color(0.42f, 0.80f, 0.38f, 1f);
        private static readonly Color ColFlower = new Color(1f, 0.55f, 0.65f, 1f);
        private static readonly Color ColShadow = new Color(0.09f, 0.06f, 0.03f, 0.32f);
        internal static Color32[] BuildPixels()
        {
            var pixels = new Color32[SheetWidth * SheetHeight];
            var buf = new float[FrameWidth * FrameHeight * 4];
            for (int f = 0; f < FrameCount; f++)
            {
                Array.Clear(buf, 0, buf.Length);
                Render(buf, (float)f / FrameCount);
                for (int y = 0; y < FrameHeight; y++) for (int x = 0; x < FrameWidth; x++)
                {
                    int si = (y * FrameWidth + x) * 4; float a = Mathf.Clamp01(buf[si + 3]);
                    if (a <= 0.0005f) continue;
                    float inv = 1f / a;
                    pixels[y * SheetWidth + f * FrameWidth + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(buf[si] * inv * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(buf[si + 1] * inv * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(buf[si + 2] * inv * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            return pixels;
        }
        internal static Texture2D CreateTexture(Color32[] pixels)
        {
            var tex = new Texture2D(SheetWidth, SheetHeight, TextureFormat.RGBA32, AutosaveChocoboSprite.MipCount, false)
            { name = "FFXU_AutosaveCactuarSheet", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(pixels); tex.Apply(true, true); return tex;
        }
        private static void Blend(float[] buf, int x, int y, Color c, float cov)
        {
            float sa = c.a * cov; if (sa <= 0.0001f) return; int i = (y * FrameWidth + x) * 4; float inv = 1f - sa;
            buf[i] = c.r * sa + buf[i] * inv; buf[i + 1] = c.g * sa + buf[i + 1] * inv; buf[i + 2] = c.b * sa + buf[i + 2] * inv; buf[i + 3] = sa + buf[i + 3] * inv;
        }
        private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;
        private static float Capsule(Vector2 p, Vector2 a, Vector2 b, float r)
        {
            Vector2 ba = b - a; float l2 = Vector2.Dot(ba, ba);
            float h = l2 < 1e-5f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ba) / l2);
            return (p - (a + ba * h)).magnitude - r;
        }
        private static void Shape(float[] buf, RectInt box, Func<Vector2, float> sdf, Func<Vector2, Color> fill)
        {
            for (int y = box.yMin; y < box.yMax; y++) for (int x = box.xMin; x < box.xMax; x++)
            {
                if (x < 0 || y < 0 || x >= FrameWidth || y >= FrameHeight) continue;
                Vector2 pt = new Vector2(x + 0.5f, y + 0.5f); float d = sdf(pt);
                float outer = Mathf.Clamp01(0.5f - (d - 2.6f)); if (outer <= 0.001f) continue;
                float inner = Mathf.Clamp01(0.5f - d);
                Color c = Color.Lerp(ColOutline, fill(pt), inner); Blend(buf, x, y, c, outer);
            }
        }
        private static void Render(float[] buf, float p)
        {
            float bob = -Mathf.Cos(4f * Mathf.PI * p) * 2f;
            // shadow
            for (int y = 4; y < 22; y++) for (int x = 48; x < 112; x++)
            {
                float dx = (x - 80f) / 26f, dy = (y - 12f) / 5f; float r2 = dx * dx + dy * dy;
                if (r2 < 1.2f) Blend(buf, x, y, ColShadow, Mathf.Clamp01(1f - Mathf.Sqrt(r2)) * 0.8f);
            }
            float legSwing = Mathf.Sin(4f * Mathf.PI * p) * 12f;
            // legs
            Shape(buf, new RectInt(50, 8, 60, 35), pt => Mathf.Min(Capsule(pt, new Vector2(72, 34), new Vector2(66 - legSwing, 13), 4.5f), Capsule(pt, new Vector2(90, 34), new Vector2(96 + legSwing, 13), 4.5f)), _ => ColGreen);
            // body (rounded vertical capsule) + head nub
            Shape(buf, new RectInt(52, 25, 56, 82), pt => Mathf.Min(Capsule(pt, new Vector2(80, 36 + bob), new Vector2(80, 82 + bob), 17f), Circle(pt, new Vector2(80, 94 + bob), 14f)),
                pt => Color.Lerp(ColGreen, ColGreenLight, Mathf.Clamp01((pt.y - 40f) / 55f)));
            // arms: left up, right bent (classic cactuar pose, original drawing)
            Shape(buf, new RectInt(38, 45, 34, 45), pt => Capsule(pt, new Vector2(65, 66 + bob), new Vector2(50, 84 + bob), 6f), _ => ColGreen);
            Shape(buf, new RectInt(90, 45, 34, 45), pt => Capsule(pt, new Vector2(95, 66 + bob), new Vector2(110, 52 + bob), 6f), _ => ColGreen);
            // face: two eyes + small mouth, directly (no outline pass)
            Shape(buf, new RectInt(64, 78, 32, 22), pt => Mathf.Min(Circle(pt, new Vector2(73, 90 + bob), 2.2f), Circle(pt, new Vector2(87, 90 + bob), 2.2f)), _ => ColOutline);
            Shape(buf, new RectInt(72, 68, 16, 12), pt => Capsule(pt, new Vector2(76, 76 + bob), new Vector2(84, 76 + bob), 1.6f), _ => ColOutline);
            // flower on top
            Shape(buf, new RectInt(66, 100, 28, 24), pt =>
            {
                float d = Circle(pt, new Vector2(80, 112 + bob), 3.5f);
                for (int i = 0; i < 5; i++) { float a = i * 1.2566f; d = Mathf.Min(d, Circle(pt, new Vector2(80 + 6.5f * Mathf.Cos(a), 112 + bob + 6.5f * Mathf.Sin(a)), 3.6f)); }
                return d;
            }, _ => ColFlower);
        }
    }

    /// <summary>
    /// Bottom-right autosave indicator: chibi running chocobo (default), plain text ("Autosaving…"), or off.
    /// Shows under the exact same window as the old label (<c>now &lt; FlashScreens.AutosaveUntil</c>), fades smoothly
    /// in/out over ~0.2 s, scales with UI scale, and does zero per-frame work or allocation while hidden or shown.
    /// </summary>
    internal sealed class AutosaveChocobo : IDisposable
    {
        internal static readonly string[] ModeNames = { "Chocobo", "Text", "Off" };

        private static readonly AutosaveIndicatorMode? CliMode = ParseMode(GameSettings.Arg("autosave-indicator"));

        /// <summary>EditMode / self-test override for the indicator mode; reset in RealDataIsolation.</summary>
        internal static AutosaveIndicatorMode? ModeOverrideForTest;

        private readonly VisualElement _host;
        private readonly VisualElement _chocoboRow;
        private readonly ChocoboQuad _quad;
        private readonly VisualElement _textPanel;
        // review: the sheet's pixels are drawn on a worker thread from construction (Ui start-up) and the texture is
        // made on the first frame the chocobo shows, so start-up no longer pays ~80 ms of main-thread drawing
        private Task<Color32[]>? _pixels;
        private double _pixelsMs, _constructMs;
        private Texture2D? _sheet;
        private Texture2D? _desertSheet;
        private bool _desert;
        internal bool DesertForTest => _desert;
        private Task<Color32[]>? _desertPixels;
        private string? _lastLevel;
        internal void SetRoomForTest(string roomKey) => SetDesert(IsDesertRoom(roomKey));
        /// <summary>The room's level path ("/map/bika/bika02/"), fed each tick: the room's code is worked out only when
        /// the path changes (no per-frame string work).</summary>
        internal void SetLevel(string? level)
        {
            if (string.Equals(level, _lastLevel, StringComparison.Ordinal)) return;
            _lastLevel = level;
            SetDesert(IsDesertRoom(FFXU.Runtime.UI.PauseInfo.RoomKey(level)));
        }
        /// <summary>Sanubia desert rooms (<c>bika*</c>) get the cactuar.</summary>
        internal static bool IsDesertRoom(string? roomKey) => roomKey != null && roomKey.StartsWith("bika", StringComparison.Ordinal);
        private void SetDesert(bool desert)
        {
            if (desert == _desert) return;
            _desert = desert;
            _appliedFrame = -1;
            // the cactuar's pixels are drawn on a worker the moment a desert room is entered, as the chocobo's are at
            // start-up, so the first autosave there pays only the texture upload
            if (desert && _desertSheet == null && _desertPixels == null && !_disposed)
                _desertPixels = FrameWorkers.Run(() => AutosaveCactuarSprite.BuildPixels());
            if (_sheet != null || _desertSheet != null) _quad.SetTexture(desert ? _desertSheet : _sheet);
        }
        private AutosaveIndicatorClock _clock;
        private AutosaveIndicatorMode _appliedMode = (AutosaveIndicatorMode)(-1);
        private bool _appliedVisible;
        private float _appliedAlpha = -1f;
        private int _appliedFrame = -1;
        private bool _disposed;

        internal VisualElement Root => _host;
        internal bool Visible => _clock.Visible;
        internal bool FullyVisible => _clock.Visible && _clock.Alpha >= 0.99f;
        internal float Alpha => _clock.Alpha;
        internal int Frame => _clock.Frame;
        internal Rect WorldBound => _quad.worldBound;
        internal Texture2D? SheetForTest => _desert ? _desertSheet : _sheet;

        internal static void ResetForTest() => ModeOverrideForTest = null;

        internal static AutosaveIndicatorMode? ParseMode(string? text) => text?.Trim().ToLowerInvariant() switch
        {
            "chocobo" or "bird" or "default" or "0" => AutosaveIndicatorMode.Chocobo,
            "text" or "label" or "classic" or "1" => AutosaveIndicatorMode.Text,
            "off" or "none" or "hide" or "hidden" or "2" => AutosaveIndicatorMode.Off,
            _ => null,
        };

        internal static bool CliPinned => CliMode.HasValue;

        internal static AutosaveIndicatorMode ClampMode(int raw) =>
            raw >= 0 && raw < ModeNames.Length ? (AutosaveIndicatorMode)raw : AutosaveIndicatorMode.Chocobo;

        internal static AutosaveIndicatorMode EffectiveMode(UserSettings settings)
        {
            if (ModeOverrideForTest.HasValue) return ModeOverrideForTest.Value;
            if (CliMode.HasValue) return CliMode.Value;
            return ClampMode(settings.AutosaveIndicator);
        }

        internal static string ModeName(AutosaveIndicatorMode mode) =>
            ModeNames[(int)ClampMode((int)mode)];

        internal AutosaveChocobo(VisualElement root)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            _pixels = FrameWorkers.Run(() =>
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var built = AutosaveChocoboSprite.BuildPixels();
                _pixelsMs = Ms(t0);
                return built;
            });

            // Placement and size live in ffxu-autosave.uss (bottom-right of the safe area, 50x40 panel units).
            _host = new VisualElement { name = "autosave", pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicColor };
            _host.AddToClassList("autosave-host");
            var sheet = Resources.Load<StyleSheet>("ffxu-autosave");
            if (sheet != null) _host.styleSheets.Add(sheet);
            Ui.Safe(root).Add(_host);

            _chocoboRow = new VisualElement { name = "autosave-chocobo", pickingMode = PickingMode.Ignore };
            _host.Add(_chocoboRow);
            _quad = new ChocoboQuad { name = "autosave-chocobo-sprite" };
            _quad.AddToClassList("autosave-chocobo-sprite");
            _chocoboRow.Add(_quad);

            _textPanel = new VisualElement { name = "autosave-text", pickingMode = PickingMode.Ignore };
            _textPanel.AddToClassList("ui-panel");
            _textPanel.AddToClassList("autosave-text-panel");
            Ui.Label(_textPanel, "ui-copy", "Autosaving…");
            _host.Add(_textPanel);

            Ui.Show(_host, false);
            Ui.Show(_chocoboRow, false);
            Ui.Show(_textPanel, false);
            _constructMs = Ms(started);
        }

        private static double Ms(long since) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        internal void Tick(double now, double autosaveUntil)
        {
            if (_disposed) return;
            var mode = EffectiveMode(UserSettings.Current);
            bool enabled = mode != AutosaveIndicatorMode.Off;

            // Fast zero-work exit while hidden and inactive.
            if ((!enabled || now >= autosaveUntil) && !_appliedVisible)
            {
                if (_clock.Visible) _clock.Reset();
                return;
            }

            _clock.Step(now, autosaveUntil, enabled, out bool visible, out float alpha, out int frame);

            if (!visible)
            {
                if (_appliedVisible)
                {
                    _appliedVisible = false;
                    // review: the element keeps this show's last opacity (1 after Off or an Esc-held end), so the next
                    // show must write its first one (0) or it draws one frame at full opacity before fading in
                    _appliedAlpha = -1f;
                    Ui.Show(_host, false);
                }
                return;
            }

            if (mode != _appliedMode)
            {
                _appliedMode = mode;
                bool isChocobo = mode == AutosaveIndicatorMode.Chocobo;
                Ui.Show(_chocoboRow, isChocobo);
                Ui.Show(_textPanel, !isChocobo);
            }

            if (mode == AutosaveIndicatorMode.Chocobo)
            {
                if (_desert ? _desertSheet == null : _sheet == null) EnsureSheet();
                if (frame != _appliedFrame)
                {
                    _appliedFrame = frame;
                    _quad.SetFrame(frame);
                }
            }

            if (!_appliedVisible)
            {
                _appliedVisible = true;
                Ui.Show(_host, true);
            }

            if (Mathf.Abs(alpha - _appliedAlpha) > 0.0005f)
            {
                _appliedAlpha = alpha;
                _host.style.opacity = alpha;
            }
        }

        /// <summary>
        /// The first chocobo frame: uploads the worker's pixels (about 1 ms). Waits for the worker only when an
        /// autosave comes within its first ~80 ms, which the game never does that early.
        /// </summary>
        internal void EnsureSheet()
        {
            if ((_desert ? _desertSheet : _sheet) != null || _disposed) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool waited = _pixels is { IsCompleted: false };
            if (_desert)
            {
                var drawn = _desertPixels?.Result ?? AutosaveCactuarSprite.BuildPixels();
                _desertPixels = null;
                _desertSheet = AutosaveCactuarSprite.CreateTexture(drawn);
                _quad.SetTexture(_desertSheet);
                return;
            }
            var pixels = _pixels?.Result ?? AutosaveChocoboSprite.BuildPixels();
            _pixels = null;
            _sheet = AutosaveChocoboSprite.CreateTexture(pixels);
            _quad.SetTexture(_sheet);
            // once per run: what start-up no longer pays (pixels, on a worker) and what the first show does
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ffx: autosave chocobo: sheet pixels {0:F1} ms on a worker, indicator built in {1:F2} ms at start-up, " +
                "texture made in {2:F2} ms on its first show{3}", _pixelsMs, _constructMs, Ms(t0),
                waited ? " (waited for the worker)" : ""));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pixels = null; // a still-running worker finishes into nothing
            _desertPixels = null;
            _quad.SetTexture(null);
            if (_sheet != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_sheet);
                else UnityEngine.Object.DestroyImmediate(_sheet);
                _sheet = null;
            }
            if (_desertSheet != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_desertSheet);
                else UnityEngine.Object.DestroyImmediate(_desertSheet);
                _desertSheet = null;
            }
        }

        /// <summary>
        /// Draws one frame of the procedural chocobo sprite sheet as a single textured quad (4 vertices, 6 indices).
        /// Rebuilt only when the frame index changes; zero per-frame allocations.
        /// </summary>
        private sealed class ChocoboQuad : VisualElement
        {
            private static readonly Color32 White = new Color32(255, 255, 255, 255);
            private Texture2D? _texture;
            private int _frame = -1;

            internal ChocoboQuad()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Generate;
            }

            internal void SetFrame(int frame)
            {
                if (frame == _frame) return;
                _frame = frame;
                MarkDirtyRepaint();
            }

            internal void SetTexture(Texture2D? texture)
            {
                _texture = texture;
                MarkDirtyRepaint();
            }

            private void Generate(MeshGenerationContext context)
            {
                if (_texture == null || _frame < 0) return;
                var r = contentRect;
                if (r.width < 1f || r.height < 1f) return;
                var uv = AutosaveChocoboSprite.FrameUv(_frame);
                var mesh = context.Allocate(4, 6, _texture);
                // Element y runs down, Texture2D v runs up.
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = White, uv = new Vector2(uv.xMin, uv.yMax) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = White, uv = new Vector2(uv.xMax, uv.yMax) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = White, uv = new Vector2(uv.xMax, uv.yMin) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = White, uv = new Vector2(uv.xMin, uv.yMin) });
                mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
            }
        }
    }
}
