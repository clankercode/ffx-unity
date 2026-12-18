// FFXU (lane B463b, airship-map-design): the looks' run-time field of Spira.
// Every look draws the same island from this: the land read from the game's own world-map mesh while the player is
// on the NavMap room (map 382), on a fine grid, in memory only (nothing of it is ever written to disk or to git).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>
    /// Spira's land on an N×N grid over the board's unit square (u east, v north: the seam's frame,
    /// <see cref="AirshipMapMath.BoardFrame"/>). Cell (i, j) is centred on uv ((i + 0.5) / N, (j + 0.5) / N), the same
    /// place a bilinear sample of a texture made from it reads, so meshes and shaders agree on every edge.
    /// </summary>
    internal sealed class LookField
    {
        /// <summary>The board's side in stage units (the seam's greybox map size).</summary>
        public const float StageSize = 100f;

        public readonly int N;
        /// <summary>Display height 0..1: the square root of the height above the sea (half the land lies under 15 % of
        /// the peak, so a linear scale would flatten it), lightly smoothed.</summary>
        public readonly float[] Height;
        /// <summary>Signed distance to the coast in stage units: positive out at sea, negative inland. Its zero line is
        /// the coast every look draws (meshes cut there, shaders ink it there).</summary>
        public readonly float[] Signed;
        public readonly bool FromGame;
        /// <summary>The land's bounds in uv (x = u, y = v).</summary>
        public readonly Rect LandUv;
        /// <summary>Share of the board that is land.</summary>
        public readonly float LandShare;

        public float Cell => StageSize / N;

        private LookField(int n, float[] height, float[] signed, bool fromGame)
        {
            N = n;
            Height = height;
            Signed = signed;
            FromGame = fromGame;
            float minU = 1f, minV = 1f, maxU = 0f, maxV = 0f;
            int land = 0;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                if (signed[j * n + i] >= 0f) continue;
                land++;
                float u = (i + 0.5f) / n, v = (j + 0.5f) / n;
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }
            LandUv = land > 0 ? Rect.MinMaxRect(minU, minV, maxU, maxV) : new Rect(0f, 0f, 1f, 1f);
            LandShare = land / (float)(n * n);
        }

        /// <summary>
        /// Reads the land the game draws on the NavMap room right now (its relief part, the same parts the seam's
        /// <see cref="AirshipMapData.BuildWorldLive"/> reads) onto an <paramref name="n"/>-cell grid. Null with a reason
        /// when the player is not on the NavMap room or the parts are not loaded.
        /// </summary>
        public static LookField? FromLive(int n, out string detail)
        {
            int room = GameHost.Instance is { Started: true } host && host.View.Current is { } s ? s.World.Map : -1;
            var parts = room == AirshipMapData.NavMapRoom ? StateView3D.Instance?.MapParts : null;
            if (parts == null || parts.Count == 0)
            {
                detail = "no NavMap parts (room " + room + ")";
                return null;
            }
            var verts = new List<Vector3>(16384);
            var tris = new List<int>(65536);
            int used = AirshipMapData.CollectPartMesh(parts, verts, tris, out float boardY);
            if (!AirshipMapWorld.SampleMesh(verts, tris, AirshipMapMath.BoardFrame, n, boardY, 0.12f,
                    out float[] heights, out float sea))
            {
                detail = "the NavMap land could not be sampled (terrain parts " + used + ", points " + verts.Count + ")";
                return null;
            }
            var field = FromHeights(heights, n, sea, true);
            detail = string.Format(CultureInfo.InvariantCulture,
                "room={0} parts={1} terrain-parts={2} points={3} triangles={4} board-y={5:F2} sea={6:F3} grid={7} land={8:F3} "
                + "land-uv=({9:F3},{10:F3})-({11:F3},{12:F3})",
                room, parts.Count, used, verts.Count, tris.Count / 3, boardY, sea, n, field.LandShare,
                field.LandUv.xMin, field.LandUv.yMin, field.LandUv.xMax, field.LandUv.yMax);
            return field;
        }

        /// <summary>
        /// The field from normalized heights (0 lowest .. 1 highest, row-major, row = v from the south) with the sea at
        /// <paramref name="sea"/>, as <see cref="AirshipMapWorld.SampleMesh"/> gives them. Smoothing widths are in cells
        /// of a 512 grid and scale with <paramref name="n"/>, so a coarser test grid looks the same.
        /// </summary>
        public static LookField FromHeights(float[] heights, int n, float sea, bool fromGame)
        {
            if (heights == null || heights.Length < n * n) throw new ArgumentException("heights must hold n*n values");
            int count = n * n;
            var land = new bool[count];
            var display = new float[count];
            float span = Mathf.Max(1e-3f, 1f - sea);
            for (int i = 0; i < count; i++)
            {
                float rel = (heights[i] - sea) / span;
                if (rel > 0f)
                {
                    land[i] = true;
                    display[i] = Mathf.Sqrt(Mathf.Min(rel, 1f));
                }
            }
            // Signed distance from the cell grid: a sea cell's distance to the nearest land cell less half a cell (the
            // coast runs between cell centres), and the same inland, negative. Then a light blur takes the stair steps out.
            var offshore = DistanceCells(land, n, true);
            var inland = DistanceCells(land, n, false);
            float cell = StageSize / n;
            var signed = new float[count];
            for (int i = 0; i < count; i++)
                signed[i] = land[i] ? -(inland[i] - 0.5f) * cell : (offshore[i] - 0.5f) * cell;
            float k = n / 512f;
            signed = Blur(signed, n, 1.25f * k);
            var height = Blur(display, n, 0.9f * k);
            return new LookField(n, height, signed, fromGame);
        }

        /// <summary>Bilinear sample of one of the field's grids at a board point (texel-centre convention).</summary>
        public float Sample(float[] grid, float u, float v) => SampleGrid(grid, N, u * N - 0.5f, v * N - 0.5f);

        /// <summary>Bilinear sample at grid coordinates (cell centres at integers), clamped to the grid.</summary>
        internal static float SampleGrid(float[] grid, int n, float gx, float gy)
        {
            gx = Mathf.Clamp(gx, 0f, n - 1.0001f);
            gy = Mathf.Clamp(gy, 0f, n - 1.0001f);
            int x0 = (int)gx, y0 = (int)gy;
            int x1 = Math.Min(x0 + 1, n - 1), y1 = Math.Min(y0 + 1, n - 1);
            float fx = gx - x0, fy = gy - y0;
            float a = grid[y0 * n + x0], b = grid[y0 * n + x1];
            float c = grid[y1 * n + x0], d = grid[y1 * n + x1];
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        public bool IsLand(Vector2 uv) => Sample(Signed, uv.x, uv.y) < 0f;

        /// <summary>A board point in stage space (x east, z north), at height <paramref name="y"/>.</summary>
        public static Vector3 Stage(float u, float v, float y) => new Vector3((u - 0.5f) * StageSize, y, (v - 0.5f) * StageSize);

        /// <summary>The field as an RGBA half-float texture for the looks' shaders: R display height, G signed coast
        /// distance (stage units), B the look's baked sun (1 lit, 0 in shadow), A the look's own extra grid (or 1).
        /// The caller owns it (destroy it with the look).</summary>
        public Texture2D ToTexture(float[]? sun, float[]? extra)
        {
            bool half = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf);
            var tex = new Texture2D(N, N, half ? TextureFormat.RGBAHalf : TextureFormat.RGBAFloat, false, true)
            {
                name = "FFXU airship look field",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave,
            };
            int count = N * N;
            if (half)
            {
                var data = new ushort[count * 4];
                for (int i = 0; i < count; i++)
                {
                    data[i * 4] = Mathf.FloatToHalf(Height[i]);
                    data[i * 4 + 1] = Mathf.FloatToHalf(Signed[i]);
                    data[i * 4 + 2] = Mathf.FloatToHalf(sun != null ? sun[i] : 1f);
                    data[i * 4 + 3] = Mathf.FloatToHalf(extra != null ? extra[i] : 1f);
                }
                tex.SetPixelData(data, 0);
            }
            else
            {
                var data = new float[count * 4];
                for (int i = 0; i < count; i++)
                {
                    data[i * 4] = Height[i];
                    data[i * 4 + 1] = Signed[i];
                    data[i * 4 + 2] = sun != null ? sun[i] : 1f;
                    data[i * 4 + 3] = extra != null ? extra[i] : 1f;
                }
                tex.SetPixelData(data, 0);
            }
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Separable Gaussian blur (edges clamped). Sigma in cells; under 0.3 it returns a copy.</summary>
        internal static float[] Blur(float[] src, int n, float sigma)
        {
            if (sigma < 0.3f) return (float[])src.Clone();
            int r = Mathf.CeilToInt(sigma * 3f);
            var kernel = new float[2 * r + 1];
            float sum = 0f;
            for (int i = -r; i <= r; i++)
            {
                kernel[i + r] = Mathf.Exp(-0.5f * i * i / (sigma * sigma));
                sum += kernel[i + r];
            }
            for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;
            var tmp = new float[n * n];
            var dst = new float[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float a = 0f;
                for (int i = -r; i <= r; i++)
                {
                    int xx = x + i < 0 ? 0 : x + i >= n ? n - 1 : x + i;
                    a += src[y * n + xx] * kernel[i + r];
                }
                tmp[y * n + x] = a;
            }
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float a = 0f;
                for (int i = -r; i <= r; i++)
                {
                    int yy = y + i < 0 ? 0 : y + i >= n ? n - 1 : y + i;
                    a += tmp[yy * n + x] * kernel[i + r];
                }
                dst[y * n + x] = a;
            }
            return dst;
        }

        /// <summary>Euclidean distance in cells from each cell to the nearest cell whose land flag equals
        /// <paramref name="toLand"/>; 0 on those cells. With no such cell at all every distance is the grid's diagonal.</summary>
        internal static float[] DistanceCells(bool[] land, int n, bool toLand)
        {
            var f = new double[n * n];
            bool any = false;
            for (int i = 0; i < f.Length; i++)
            {
                bool site = land[i] == toLand;
                any |= site;
                f[i] = site ? 0.0 : 1e12;
            }
            var d = new float[n * n];
            if (!any)
            {
                for (int i = 0; i < d.Length; i++) d[i] = n * 1.4143f;
                return d;
            }
            Edt2D(f, n);
            for (int i = 0; i < d.Length; i++) d[i] = (float)Math.Sqrt(f[i]);
            return d;
        }

        /// <summary>Squared Euclidean distance transform in place (Felzenszwalb and Huttenlocher's two 1-D passes):
        /// 0 at sites, a huge value elsewhere on input.</summary>
        internal static void Edt2D(double[] f, int n)
        {
            var line = new double[n];
            var result = new double[n];
            var v = new int[n];
            var z = new double[n + 1];
            for (int x = 0; x < n; x++)
            {
                for (int y = 0; y < n; y++) line[y] = f[y * n + x];
                Edt1D(line, n, result, v, z);
                for (int y = 0; y < n; y++) f[y * n + x] = result[y];
            }
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++) line[x] = f[y * n + x];
                Edt1D(line, n, result, v, z);
                for (int x = 0; x < n; x++) f[y * n + x] = result[x];
            }
        }

        private static void Edt1D(double[] f, int n, double[] d, int[] v, double[] z)
        {
            int k = 0;
            v[0] = 0;
            z[0] = double.NegativeInfinity;
            z[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = (f[q] + (double)q * q - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = (f[q] + (double)q * q - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                double dq = q - v[k];
                d[q] = dq * dq + f[v[k]];
            }
        }

        /// <summary>A small synthetic island for tests: two hills and an islet, nothing of the game's.</summary>
        internal static LookField Synthetic(int n)
        {
            var h = new float[n * n];
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float u = (i + 0.5f) / n, v = (j + 0.5f) / n;
                float a = Mathf.Exp(-(Sq((u - 0.42f) * 3.4f) + Sq((v - 0.55f) * 2.6f)));
                float b = 0.7f * Mathf.Exp(-(Sq((u - 0.62f) * 5f) + Sq((v - 0.38f) * 5f)));
                float c = 0.35f * Mathf.Exp(-(Sq((u - 0.85f) * 14f) + Sq((v - 0.7f) * 14f)));
                h[j * n + i] = Mathf.Clamp01(Mathf.Max(a, Mathf.Max(b, c)) * 1.05f - 0.25f);
            }
            return FromHeights(h, n, 0.02f, false);
        }

        private static float Sq(float x) => x * x;
    }
}
