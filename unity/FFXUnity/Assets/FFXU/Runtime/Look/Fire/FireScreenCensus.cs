// FFXU (lane B136, fire-screen): the census's screen comparison of one fire, Classic against Remastered.
// From the same paused frame and camera the census takes the room with no fire, with the game's (Classic) fire, and
// with the Remastered flames; in a box around each fire it compares what each look adds over the no-fire picture.
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    /// <summary>What one look of one fire shows in its box (<see cref="FireScreenCensus.Measure"/>).</summary>
    internal struct FireBoxStats
    {
        /// <summary>Mean light the fire adds over its lit pixels (seen luminance, as over black).</summary>
        public float Mean;
        /// <summary>95th percentile of that light.</summary>
        public float Peak;
        /// <summary>Share of the box the fire lights or darkens.</summary>
        public float Coverage;
        /// <summary>Hue (degrees) and saturation of the mean light the fire adds.</summary>
        public float Hue, Saturation;
        /// <summary>Mean and 95th percentile of the scene's luminance over the box, as the player sees it.</summary>
        public float BoxMean, BoxPeak;
        public int Pixels, Lit;
    }

    internal static class FireScreenCensus
    {
        /// <summary>A pixel whose light rises at least this much (seen, 0..1) over the no-fire picture is lit.</summary>
        internal const float LitThreshold = 0.03f;
        /// <summary>A pixel whose seen luminance drops at least this much is darkened (smoke).</summary>
        internal const float DarkThreshold = 0.03f;
        /// <summary>A pixel that moves this much between two no-fire pictures (wind, water) is left out.</summary>
        internal const float NoiseThreshold = 0.02f;

        private static readonly int[] Histogram = new int[256];
        private static readonly int[] BoxHistogram = new int[256];

        private static float Lin(byte v) => FireScreenProbe.SrgbToLinear(v);

        private static float Encode(float lin)
        {
            lin = Mathf.Clamp01(lin);
            return lin <= 0.0031308f ? lin * 12.92f : 1.055f * Mathf.Pow(lin, 1f / 2.4f) - 0.055f;
        }

        /// <summary>
        /// Lane B136: the stats of one look in <paramref name="box"/> (pixels, rows bottom first as Unity reads the
        /// screen). <paramref name="look"/> and <paramref name="none"/> are the same frame with and without the fire;
        /// <paramref name="moving"/> marks pixels that move on their own (<see cref="MovingPixels"/>), left out.
        /// The light the fire adds is the linear difference, seen (encoded) as if over black, as the probe measures it.
        /// </summary>
        internal static FireBoxStats Measure(Color32[] look, Color32[] none, bool[]? moving, int width, RectInt box)
        {
            Array.Clear(Histogram, 0, Histogram.Length);
            Array.Clear(BoxHistogram, 0, BoxHistogram.Length);
            var st = new FireBoxStats();
            double sum = 0, boxSum = 0, rSum = 0, gSum = 0, bSum = 0;
            int lit = 0, covered = 0, pixels = 0;
            for (int y = box.yMin; y < box.yMax; y++)
            {
                int row = y * width;
                for (int x = box.xMin; x < box.xMax; x++)
                {
                    int i = row + x;
                    if ((uint)i >= (uint)look.Length || (uint)i >= (uint)none.Length) continue;
                    var n = none[i];
                    if (moving != null && (uint)i < (uint)moving.Length && moving[i]) continue;
                    var l = look[i];
                    pixels++;
                    float seen = FireDetector.Luminance(l.r, l.g, l.b) / 255f;
                    boxSum += seen;
                    BoxHistogram[Mathf.Clamp(Mathf.RoundToInt(seen * 255f), 0, 255)]++;
                    float ar = Mathf.Max(0f, Lin(l.r) - Lin(n.r));
                    float ag = Mathf.Max(0f, Lin(l.g) - Lin(n.g));
                    float ab = Mathf.Max(0f, Lin(l.b) - Lin(n.b));
                    float er = Encode(ar), eg = Encode(ag), eb = Encode(ab);
                    float added = FireDetector.Luminance(er, eg, eb);
                    float drop = FireDetector.Luminance(n.r, n.g, n.b) / 255f - seen;
                    bool isLit = added >= LitThreshold;
                    if (isLit || drop >= DarkThreshold) covered++;
                    if (!isLit) continue;
                    lit++;
                    sum += added;
                    rSum += er; gSum += eg; bSum += eb;
                    Histogram[Mathf.Clamp(Mathf.RoundToInt(added * 255f), 0, 255)]++;
                }
            }
            st.Pixels = pixels;
            st.Lit = lit;
            if (pixels > 0)
            {
                st.Coverage = covered / (float)pixels;
                st.BoxMean = (float)(boxSum / pixels);
                st.BoxPeak = Percentile(BoxHistogram, pixels, 0.95f);
            }
            if (lit > 0)
            {
                st.Mean = (float)(sum / lit);
                st.Peak = Percentile(Histogram, lit, 0.95f);
                HueOf((float)(rSum / lit), (float)(gSum / lit), (float)(bSum / lit), out st.Hue, out st.Saturation);
            }
            return st;
        }

        /// <summary>Lane B136: pixels that differ between two pictures of the same paused room (water, wind).</summary>
        internal static bool[] MovingPixels(Color32[] a, Color32[]? b)
        {
            var moving = new bool[a.Length];
            if (b == null || b.Length != a.Length) return moving;
            for (int i = 0; i < a.Length; i++)
            {
                int d = Math.Max(Math.Abs(a[i].r - b[i].r), Math.Max(Math.Abs(a[i].g - b[i].g), Math.Abs(a[i].b - b[i].b)));
                moving[i] = d > NoiseThreshold * 255f;
            }
            return moving;
        }

        private static float Percentile(int[] histogram, int count, float q)
        {
            int want = Mathf.CeilToInt(count * q), seen = 0;
            for (int b = 0; b < histogram.Length; b++)
            {
                seen += histogram[b];
                if (seen >= want) return b / 255f;
            }
            return 1f;
        }

        /// <summary>Hue in degrees (0 red, 30 orange, 60 yellow, 240 blue, 270 violet) and HSV saturation.</summary>
        internal static void HueOf(float r, float g, float b, out float hue, out float saturation)
        {
            float max = Mathf.Max(r, Mathf.Max(g, b)), min = Mathf.Min(r, Mathf.Min(g, b));
            float d = max - min;
            saturation = max > 1e-5f ? d / max : 0f;
            if (d <= 1e-5f) { hue = 0f; return; }
            float h;
            if (max == r) h = (g - b) / d;
            else if (max == g) h = 2f + (b - r) / d;
            else h = 4f + (r - g) / d;
            hue = h * 60f;
            if (hue < 0f) hue += 360f;
        }
    }
}
