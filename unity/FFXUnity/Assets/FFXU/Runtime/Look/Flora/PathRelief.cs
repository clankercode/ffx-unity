#nullable enable
// FFXU (lane R12, kilika-woods): runtime height, normal and joint-mask extraction from a path texture.
// Raises bright/neutral stone plateaus and sinks dark mortar joints & mossy seams so normal mapping and
// plants-between-the-stones align 1:1 with the game's painted paving stones.
using System;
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

        internal PathReliefMap(int size, float[] height, float[] jointMask, Vector2[] normalXY, float jointShare)
        {
            Size = size;
            Height = height;
            JointMask = jointMask;
            NormalXY = normalXY;
            JointShare = jointShare;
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

            int radLocal = Mathf.Max(2, size / 24);
            int radBroad = Mathf.Max(4, size / 10);
            var scratch = new float[n];
            var meanLocal = new float[n];
            var meanBroad = new float[n];
            SeparableBoxBlur(lum, scratch, meanLocal, size, radLocal);
            SeparableBoxBlur(lum, scratch, meanBroad, size, radBroad);

            var hRaw = new float[n];
            for (int i = 0; i < n; i++)
            {
                float rel = (lum[i] - meanLocal[i]) * 2.4f + (lum[i] - meanBroad[i]) * 1.1f;
                float h = .50f + rel + (lum[i] - .35f) * .55f - moss[i] * .32f;
                hRaw[i] = Mathf.Clamp01(h);
            }

            var height = new float[n];
            SeparableBoxBlur(hRaw, scratch, height, size, 1);

            var joint = new float[n];
            var normalXY = new Vector2[n];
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

                    float gx1 = (height[rowM + xp] + 2f * height[row + xp] + height[rowP + xp])
                              - (height[rowM + xm] + 2f * height[row + xm] + height[rowP + xm]);
                    float gy1 = (height[rowP + xm] + 2f * height[rowP + x] + height[rowP + xp])
                              - (height[rowM + xm] + 2f * height[rowM + x] + height[rowM + xp]);
                    float gx2 = height[row + xp2] - height[row + xm2];
                    float gy2 = height[rowP2 + x] - height[rowM2 + x];
                    float nx = -(gx1 * 1.4f + gx2 * 1.6f);
                    float ny = -(gy1 * 1.4f + gy2 * 1.6f);
                    float inv = 1f / Mathf.Sqrt(nx * nx + ny * ny + 1f);
                    int idx = row + x;
                    normalXY[idx] = new Vector2(nx * inv, ny * inv);

                    float hVal = height[idx];
                    float crevice = Mathf.Clamp01((.44f - hVal) * (1f / .24f));
                    float notStoneTop = 1f - Mathf.Clamp01((hVal - .52f) * (1f / .14f));
                    float jm = Mathf.Max(crevice, moss[idx] * .85f) * notStoneTop;
                    joint[idx] = jm;
                    if (jm > .35f) jointCount++;
                }
            }
            return new PathReliefMap(size, height, joint, normalXY, jointCount / (float)n);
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
