#nullable enable
// FFXU (lane R12, kilika-woods): runtime height, normal and joint-mask extraction from a path texture.
// Raises bright/neutral stone plateaus and sinks dark mortar joints & mossy seams so normal mapping and
// plants-between-the-stones align 1:1 with the game's painted paving stones.
using System;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>
    /// CPU-side height, tangent-space normal and joint mask extracted from a paving texture.
    /// Used both for EditMode verification and for placing plants strictly inside sunk paving joints.
    /// </summary>
    public sealed class PathReliefMap
    {
        public readonly int Size;
        /// <summary>Normalized surface height (0 deep mortar joint .. 1 raised stone top), row-major bottom-to-top.</summary>
        public readonly float[] Height;
        /// <summary>Joint suitability mask (0 bare raised stone top .. 1 deep sunk joint or mossy seam).</summary>
        public readonly float[] JointMask;
        /// <summary>Tangent-space normal XY components (-1..1) aligned with UV u (+X) and v (+Y).</summary>
        public readonly Vector2[] NormalXY;
        /// <summary>Fraction of texels classified as sunk joints (JointMask &gt; 0.35).</summary>
        public readonly float JointShare;
        /// <summary>Mean tangent-space normal tilt magnitude |NormalXY| across the tile (0..1).</summary>
        public readonly float MeanNormalMag;
        /// <summary>95th-percentile tangent-space normal tilt magnitude |NormalXY| (captures joints/embossing on smooth tiles).</summary>
        public readonly float PeakNormalMag;
        /// <summary>Rough-stone indicator (0 = smooth tile / isolated relief, 1 = rough cobblestone/paving).</summary>
        public readonly float RoughStoneFactor;

        internal PathReliefMap(int size, float[] height, float[] jointMask, Vector2[] normalXY, float jointShare,
            float meanNormalMag = 0f, float peakNormalMag = 0f, float roughStoneFactor = 0f)
        {
            Size = size;
            Height = height;
            JointMask = jointMask;
            NormalXY = normalXY;
            JointShare = jointShare;
            MeanNormalMag = meanNormalMag;
            PeakNormalMag = peakNormalMag;
            RoughStoneFactor = roughStoneFactor;
        }

        /// <summary>Bilinear wrapping sample of height (0..1) at UV.</summary>
        public float SampleHeight(Vector2 uv) => SampleBilinear(Height, uv);

        /// <summary>Bilinear wrapping sample of joint mask (0..1) at UV.</summary>
        public float SampleJoint(Vector2 uv) => SampleBilinear(JointMask, uv);

        /// <summary>Nearest wrapping sample of tangent-space normal XY at UV.</summary>
        public Vector2 SampleNormalXY(Vector2 uv)
        {
            float u = uv.x - Mathf.Floor(uv.x);
            float v = uv.y - Mathf.Floor(uv.y);
            int x = Mathf.Clamp((int)(u * Size), 0, Size - 1);
            int y = Mathf.Clamp((int)(v * Size), 0, Size - 1);
            return NormalXY[y * Size + x];
        }

        private float SampleBilinear(float[] data, Vector2 uv)
        {
            float u = uv.x - Mathf.Floor(uv.x);
            float v = uv.y - Mathf.Floor(uv.y);
            float fx = u * Size - .5f;
            float fy = v * Size - .5f;
            int x0 = ((int)Mathf.Floor(fx) % Size + Size) % Size;
            int y0 = ((int)Mathf.Floor(fy) % Size + Size) % Size;
            int x1 = (x0 + 1) % Size;
            int y1 = (y0 + 1) % Size;
            float tx = fx - Mathf.Floor(fx);
            float ty = fy - Mathf.Floor(fy);
            float a = Mathf.Lerp(data[y0 * Size + x0], data[y0 * Size + x1], tx);
            float b = Mathf.Lerp(data[y1 * Size + x0], data[y1 * Size + x1], tx);
            return Mathf.Lerp(a, b, ty);
        }
    }

    /// <summary>Pure-CPU height, normal and joint-mask analyzer matching <c>PathReliefBake.shader</c>.</summary>
    public static class PathRelief
    {
        /// <summary>Noise-floor gradient below which fine stone grain flattens smoothly to zero (matches PathReliefBake.shader).</summary>
        public const float NoiseFloor = 0.028f;
        /// <summary>Coherent gradient at which the soft relief gate reaches full pass-through (matches PathReliefBake.shader).</summary>
        public const float NoiseRampEnd = 0.11f;

        public static PathReliefMap Analyze(Color32[] texels, int size)
        {
            int n = size * size;
            if (texels == null || texels.Length < n || size < 4)
                return new PathReliefMap(1, new[] { .5f }, new[] { 0f }, new[] { Vector2.zero }, 0f);

            var lum = new float[n];
            var moss = new float[n];
            for (int i = 0; i < n; i++)
            {
                var c = texels[i];
                float r = c.r * (1f / 255f), g = c.g * (1f / 255f), b = c.b * (1f / 255f);
                lum[i] = 0.299f * r + 0.587f * g + 0.114f * b;
                float mx = Mathf.Max(r, Mathf.Max(g, b));
                float mn = Mathf.Min(r, Mathf.Min(g, b));
                float sat = (mx - mn) / Mathf.Max(mx, 1e-4f);
                float gDom = Mathf.Clamp01((g - Mathf.Max(r * .92f, b * 1.05f)) * 7f)
                    * Mathf.Clamp01((sat - .14f) * (1f / .18f));
                moss[i] = gDom;
            }

            // Pre-smooth luminance (3x3 Gaussian) to reject high-frequency painted speckle while keeping joints & logos
            var scratch = new float[n];
            var lFine = new float[n];
            SeparableGaussian3(lum, scratch, lFine, size);

            int radLocal = Mathf.Max(2, size / 24);
            int radBroad = Mathf.Max(4, size / 10);
            var meanLocal = new float[n];
            var meanBroad = new float[n];
            SeparableBoxBlur(lFine, scratch, meanLocal, size, radLocal);
            SeparableBoxBlur(lFine, scratch, meanBroad, size, radBroad);

            var hJointRaw = new float[n];
            var hStruct = new float[n];
            for (int i = 0; i < n; i++)
            {
                float dLocal = lFine[i] - meanLocal[i];
                float dBroad = lFine[i] - meanBroad[i];
                // Stone-vs-joint height (compatible with FloraJointPlants)
                hJointRaw[i] = Mathf.Clamp01(.50f + dLocal * 2.2f + dBroad * 1.0f + (lFine[i] - .35f) * .45f - moss[i] * .32f);
                // Band-pass structural height (no raw luminance gradient bias, no fine colour speckle)
                hStruct[i] = Mathf.Clamp01(.50f + dLocal * 1.35f + dBroad * .70f - moss[i] * .16f);
            }

            var height = new float[n];
            SeparableGaussian3(hJointRaw, scratch, height, size);

            var joint = new float[n];
            var normalXY = new Vector2[n];
            var mags = new float[n];
            double magSum = 0;
            int jointCount = 0;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                int ym2 = (y - 2 + size) % size;
                int yp2 = (y + 2) % size;
                int row = y * size, rowM = ym * size, rowP = yp * size;
                int rowM2 = ym2 * size, rowP2 = yp2 * size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    int xm2 = (x - 2 + size) % size;
                    int xp2 = (x + 2) % size;

                    float gx1 = ((hStruct[rowM + xp] + 2f * hStruct[row + xp] + hStruct[rowP + xp])
                               - (hStruct[rowM + xm] + 2f * hStruct[row + xm] + hStruct[rowP + xm])) * .125f;
                    float gy1 = ((hStruct[rowP + xm] + 2f * hStruct[rowP + x] + hStruct[rowP + xp])
                               - (hStruct[rowM + xm] + 2f * hStruct[rowM + x] + hStruct[rowM + xp])) * .125f;
                    float gx2 = (hStruct[row + xp2] - hStruct[row + xm2]) * .5f;
                    float gy2 = (hStruct[rowP2 + x] - hStruct[rowM2 + x]) * .5f;

                    float gx = gx1 * .60f + gx2 * .40f;
                    float gy = gy1 * .60f + gy2 * .40f;
                    float gMag = Mathf.Sqrt(gx * gx + gy * gy);
                    float excess = Mathf.Max(0f, gMag - NoiseFloor);
                    float gateT = Mathf.Clamp01((gMag - NoiseFloor) / (NoiseRampEnd - NoiseFloor));
                    float gate = gateT * gateT * (3f - 2f * gateT);
                    float slopeMag = (excess * 4.8f) * gate;

                    float nx = 0f, ny = 0f;
                    if (gMag > 1e-5f && slopeMag > 0f)
                    {
                        float sc = slopeMag / gMag;
                        float sx = -gx * sc;
                        float sy = -gy * sc;
                        float inv = 1f / Mathf.Sqrt(sx * sx + sy * sy + 1f);
                        nx = sx * inv;
                        ny = sy * inv;
                    }
                    int idx = row + x;
                    normalXY[idx] = new Vector2(nx, ny);
                    float mag = Mathf.Sqrt(nx * nx + ny * ny);
                    mags[idx] = mag;
                    magSum += mag;

                    float hVal = height[idx];
                    float crevice = Mathf.Clamp01((.44f - hVal) * (1f / .24f));
                    float notStoneTop = 1f - Mathf.Clamp01((hVal - .52f) * (1f / .14f));
                    float jm = Mathf.Max(crevice, moss[idx] * .85f) * notStoneTop;
                    joint[idx] = jm;
                    if (jm > .35f) jointCount++;
                }
            }
            FloatSort.Sort(mags, n); // lane B315: the order of Array.Sort, no comparer a call
            float meanMag = (float)(magSum / n);
            float peakMag = mags[Mathf.Clamp((int)(n * .95f), 0, n - 1)];
            float roughStone = Mathf.Clamp01((meanMag - .10f) / .18f);
            return new PathReliefMap(size, height, joint, normalXY, jointCount / (float)n, meanMag, peakMag, roughStone);
        }

        private static void SeparableGaussian3(float[] src, float[] tmp, float[] dst, int size)
        {
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    tmp[row + x] = (src[row + xm] + 2f * src[row + x] + src[row + xp]) * .25f;
                }
            }
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                int rowM = ((y - 1 + size) % size) * size;
                int rowP = ((y + 1) % size) * size;
                for (int x = 0; x < size; x++)
                    dst[row + x] = (tmp[rowM + x] + 2f * tmp[row + x] + tmp[rowP + x]) * .25f;
            }
        }

        private static void SeparableBoxBlur(float[] src, float[] tmp, float[] dst, int size, int rad)
        {
            float invW = 1f / (2 * rad + 1);
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                float sum = 0f;
                for (int k = -rad; k <= rad; k++)
                    sum += src[row + (k + size) % size];
                for (int x = 0; x < size; x++)
                {
                    tmp[row + x] = sum * invW;
                    int outX = (x - rad + size) % size;
                    int inX = (x + rad + 1) % size;
                    sum += src[row + inX] - src[row + outX];
                }
            }
            for (int x = 0; x < size; x++)
            {
                float sum = 0f;
                for (int k = -rad; k <= rad; k++)
                    sum += tmp[((k + size) % size) * size + x];
                for (int y = 0; y < size; y++)
                {
                    dst[y * size + x] = sum * invW;
                    int outY = (y - rad + size) % size;
                    int inY = (y + rad + 1) % size;
                    sum += tmp[inY * size + x] - tmp[outY * size + x];
                }
            }
        }
    }
}
