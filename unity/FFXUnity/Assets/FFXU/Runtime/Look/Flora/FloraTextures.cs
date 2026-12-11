#nullable enable
// FFXU (lane R9, flora): original procedural botanical RGBA atlas synthesized once in code (512x512, 4 quadrants).
// Zero external or game files. Provides crisp alpha-cut leaf silhouettes and vein shading for bushes, ferns, clover,
// and branching sea coral so generated flora integrates organically with painted textures.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;

namespace FFXU.Runtime.Looks.Flora
{
    internal static class FloraTextures
    {
        private static Texture2D? _atlas;
        private static Task<Color32[]>? _prebuild;
        private static Texture2D? _vineAtlas;
        private static Task<Color32[]>? _vinePrebuild;
        private static readonly object PrebuildLock = new object();

        public static double PixelBuildMs { get; private set; }
        public static double UploadMs { get; private set; }
        public static bool IsReady
        {
            get
            {
                bool mainReady = _atlas != null;
                bool vineReady = _vineAtlas != null;
                if (mainReady && vineReady) return true;
                lock (PrebuildLock)
                {
                    if (!mainReady) mainReady = _prebuild is { IsCompleted: true };
                    if (!vineReady) vineReady = _vinePrebuild is { IsCompleted: true };
                    return mainReady && vineReady;
                }
            }
        }

        /// <summary>Starts synthesizing procedural botanical atlases on worker threads so the first room load does not hitch.</summary>
        public static void StartPrebuild()
        {
            if (_atlas != null && _vineAtlas != null) return;
            lock (PrebuildLock)
            {
                if (_atlas == null && _prebuild == null) _prebuild = FrameWorkers.Run(BuildPixels);
                if (_vineAtlas == null && _vinePrebuild == null) _vinePrebuild = FrameWorkers.Run(BuildVinePixels);
            }
        }

        /// <summary>
        /// 512x512 RGBA botanical atlas with mipmaps:
        /// (0..0.5, 0..0.5) leafy bush sprig;
        /// (0.5..1, 0..0.5) pinnate fern frond;
        /// (0..0.5, 0.5..1) clover / broad-leaf cluster;
        /// (0.5..1, 0.5..1) branching sea coral / sea fan.
        /// </summary>
        public static Texture2D Atlas
        {
            get
            {
                if (_atlas == null) _atlas = BuildAtlas();
                return _atlas;
            }
        }

        /// <summary>
        /// Lane R12: 256x256 procedural vine foliage atlas with mipmaps:
        /// left half (0..0.5, 0..1) trailing hanging vine sprig; right half (0.5..1, 0..1) climbing ivy cluster.
        /// </summary>
        public static Texture2D VineAtlas
        {
            get
            {
                if (_vineAtlas == null) _vineAtlas = BuildVineAtlas();
                return _vineAtlas;
            }
        }

        public static void Dispose()
        {
            if (_atlas != null) { UnityEngine.Rendering.CoreUtils.Destroy(_atlas); _atlas = null; }
            if (_vineAtlas != null) { UnityEngine.Rendering.CoreUtils.Destroy(_vineAtlas); _vineAtlas = null; }
            lock (PrebuildLock) { _prebuild = null; _vinePrebuild = null; }
        }

        internal static Color32[] BuildPixels()
        {
            var sw = Stopwatch.StartNew();
            const int N = 512, Q = 256;
            var px = new Color32[N * N];
            // clear with mid-green RGB and alpha 0 so bilinear filtering at alpha edges never bleeds black halos
            var clearGreen = new Color32(110, 145, 85, 0);
            var clearCoral = new Color32(180, 140, 130, 0);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                    px[y * N + x] = (x >= Q && y >= Q) ? clearCoral : clearGreen;

            PaintBushSprig(px, N, 0, 0, Q);
            PaintFernFrond(px, N, Q, 0, Q);
            PaintClover(px, N, 0, Q, Q);
            PaintCoralFan(px, N, Q, Q, Q);
            PixelBuildMs = sw.Elapsed.TotalMilliseconds;
            return px;
        }

        private static Texture2D BuildAtlas()
        {
            Task<Color32[]>? task;
            lock (PrebuildLock) { task = _prebuild; _prebuild = null; }
            var px = task != null ? task.GetAwaiter().GetResult() : BuildPixels();

            var sw = Stopwatch.StartNew();
            const int N = 512;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true, true)
            {
                name = "FloraProceduralAtlas",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            UploadMs = sw.Elapsed.TotalMilliseconds;
            return tex;
        }

        private static void BlendPixel(Color32[] px, int stride, int x, int y, float r, float g, float b, float a)
        {
            if (a <= .01f) return;
            int idx = y * stride + x;
            var cur = px[idx];
            if (cur.a == 0 || a >= .98f)
            {
                px[idx] = new Color32(ToByte(r), ToByte(g), ToByte(b), ToByte(Mathf.Max(a, cur.a / 255f)));
            }
            else
            {
                float ca = cur.a / 255f;
                float outA = Mathf.Clamp01(a + ca * (1f - a));
                float nr = (r * a + (cur.r / 255f) * ca * (1f - a)) / Mathf.Max(outA, 1e-4f);
                float ng = (g * a + (cur.g / 255f) * ca * (1f - a)) / Mathf.Max(outA, 1e-4f);
                float nb = (b * a + (cur.b / 255f) * ca * (1f - a)) / Mathf.Max(outA, 1e-4f);
                px[idx] = new Color32(ToByte(nr), ToByte(ng), ToByte(nb), ToByte(outA));
            }
        }

        private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

        private static void DrawLeaf(Color32[] px, int stride, int ox, int oy, int q,
            float cx, float cy, float angle, float len, float wid, float shade, float warmth)
        {
            float ca = Mathf.Cos(angle), sa = Mathf.Sin(angle);
            int pad = Mathf.CeilToInt(Mathf.Max(len, wid) * q) + 2;
            int icx = Mathf.RoundToInt(cx * q), icy = Mathf.RoundToInt(cy * q);
            int x0 = Mathf.Max(0, icx - pad), x1 = Mathf.Min(q - 1, icx + pad);
            int y0 = Mathf.Max(0, icy - pad), y1 = Mathf.Min(q - 1, icy + pad);
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y + .5f) / q - cy;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x + .5f) / q - cx;
                    // u along leaf (0 base .. 1 tip), v across (-1 .. 1)
                    float u = (dx * ca + dy * sa) / len;
                    if (u < -.04f || u > 1.04f) continue;
                    float v = (-dx * sa + dy * ca) / wid;
                    // ovate-pointed botanical leaf envelope with subtle serration
                    float uClamped = u < 0f ? 0f : (u > 1f ? 1f : u);
                    float uPow = uClamped * 0.44f + MathF.Sqrt(uClamped) * 0.56f;
                    float profile = MathF.Sin(uPow * MathF.PI);
                    float serrate = 1f + .06f * MathF.Sin(uClamped * 34f);
                    float edge = profile * serrate;
                    float av = MathF.Abs(v);
                    if (av > edge + .08f) continue;
                    float alpha = (edge - av) * (1f / .11f);
                    if (alpha < 0f) alpha = 0f; else if (alpha > 1f) alpha = 1f;
                    // midrib + angled lateral veins
                    float midrib = MathF.Exp(-av * av * 90f) * (1f - uClamped * .6f);
                    float sv = MathF.Sin((uClamped * 9f - av * 2.4f) * MathF.PI);
                    float sv2 = sv * sv; float sv4 = sv2 * sv2;
                    float veins = (sv4 * sv4 * sv2) * .12f;
                    float cup = .86f + .16f * (1f - av / (edge > .1f ? edge : .1f)) + .12f * uClamped;
                    float lum = shade * (cup - veins * .5f + midrib * .14f);
                    float r = lum * (.86f + warmth * .16f);
                    float g = lum * (1.04f + warmth * .04f);
                    float b = lum * (.72f - warmth * .08f);
                    BlendPixel(px, stride, ox + x, oy + y, r, g, b, alpha);
                }
            }
        }

        private static void DrawStem(Color32[] px, int stride, int ox, int oy, int q,
            float x0, float y0, float x1, float y1, float thick, float r, float g, float b)
        {
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) * q) - 4);
            int maxX = Mathf.Min(q - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) * q) + 4);
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) * q) - 4);
            int maxY = Mathf.Min(q - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) * q) + 4);
            float dx = x1 - x0, dy = y1 - y0;
            float l2 = Mathf.Max(dx * dx + dy * dy, 1e-6f);
            for (int y = minY; y <= maxY; y++)
            {
                float py = (y + .5f) / q;
                for (int x = minX; x <= maxX; x++)
                {
                    float pxn = (x + .5f) / q;
                    float t = Mathf.Clamp01(((pxn - x0) * dx + (py - y0) * dy) / l2);
                    float w = thick * Mathf.Lerp(1.25f, .45f, t);
                    float rx = pxn - (x0 + dx * t), ry = py - (y0 + dy * t);
                    float d2 = rx * rx + ry * ry;
                    float maxD = w + .01f;
                    if (d2 > maxD * maxD) continue;
                    float dist = MathF.Sqrt(d2);
                    float a = Mathf.Clamp01((w - dist) / .012f);
                    BlendPixel(px, stride, ox + x, oy + y, r, g, b, a);
                }
            }
        }

        /// <summary>Quadrant 0: dense tropical leafy bush sprig (15 overlapping leaves on a forked stem).</summary>
        private static void PaintBushSprig(Color32[] px, int stride, int ox, int oy, int q)
        {
            DrawStem(px, stride, ox, oy, q, .50f, .04f, .50f, .86f, .016f, .42f, .48f, .24f);
            DrawStem(px, stride, ox, oy, q, .50f, .30f, .26f, .56f, .011f, .44f, .50f, .26f);
            DrawStem(px, stride, ox, oy, q, .50f, .34f, .74f, .60f, .011f, .44f, .50f, .26f);
            // back darker leaves first, then brighter top leaves for natural depth
            (float x, float y, float deg, float len, float wid, float sh, float w)[] leaves =
            {
                (.48f, .18f, 145f, .30f, .13f, .62f, -.1f),
                (.52f, .20f,  35f, .30f, .13f, .64f, -.1f),
                (.42f, .36f, 160f, .34f, .14f, .72f, .0f),
                (.58f, .38f,  20f, .34f, .14f, .74f, .05f),
                (.32f, .48f, 132f, .30f, .13f, .80f, .1f),
                (.68f, .50f,  48f, .30f, .13f, .82f, .1f),
                (.46f, .52f, 118f, .32f, .14f, .86f, .15f),
                (.54f, .54f,  62f, .32f, .14f, .88f, .15f),
                (.30f, .58f, 102f, .28f, .12f, .92f, .2f),
                (.70f, .60f,  78f, .28f, .12f, .92f, .2f),
                (.45f, .66f, 125f, .28f, .12f, .95f, .25f),
                (.55f, .68f,  55f, .28f, .12f, .96f, .25f),
                (.48f, .74f, 104f, .25f, .11f, 1.00f, .3f),
                (.52f, .75f,  76f, .25f, .11f, 1.00f, .3f),
                (.50f, .72f,  90f, .26f, .11f, 1.04f, .35f),
            };
            foreach (var l in leaves)
                DrawLeaf(px, stride, ox, oy, q, l.x, l.y, l.deg * Mathf.Deg2Rad, l.len, l.wid, l.sh, l.w);
        }

        /// <summary>Quadrant 1: pinnate tropical fern frond (central rachis + 15 pairs of tapering pinnae).</summary>
        private static void PaintFernFrond(Color32[] px, int stride, int ox, int oy, int q)
        {
            DrawStem(px, stride, ox, oy, q, .50f, .02f, .50f, .95f, .013f, .55f, .68f, .32f);
            const int pairs = 15;
            for (int i = 0; i < pairs; i++)
            {
                float t = (i + .6f) / pairs;
                float y = Mathf.Lerp(.08f, .91f, t);
                // wider in the lower-middle, tapering gracefully to the tip
                float env = Mathf.Sin(Mathf.Pow(t, .68f) * Mathf.PI);
                float len = Mathf.Lerp(.10f, .44f, env);
                float wid = Mathf.Lerp(.032f, .062f, env);
                float tilt = Mathf.Lerp(18f, 44f, t);
                float shade = Mathf.Lerp(.68f, 1.04f, t);
                float warm = Mathf.Lerp(-.05f, .28f, t);
                DrawLeaf(px, stride, ox, oy, q, .50f, y, tilt * Mathf.Deg2Rad, len, wid, shade, warm);
                DrawLeaf(px, stride, ox, oy, q, .50f, y + .012f, (180f - tilt) * Mathf.Deg2Rad, len, wid, shade * .96f, warm);
            }
            // terminal leaflet
            DrawLeaf(px, stride, ox, oy, q, .50f, .86f, 90f * Mathf.Deg2Rad, .13f, .04f, 1.05f, .3f);
        }

        /// <summary>Quadrant 2: lush 3-lobed clover &amp; broad-leaf ground rosette.</summary>
        private static void PaintClover(Color32[] px, int stride, int ox, int oy, int q)
        {
            // 3 plump heart-rounded clover leaflets around the centre + 2 smaller under-leaves
            (float ang, float dist, float rad, float sh)[] lobes =
            {
                (30f, .16f, .19f, .74f),
                (150f, .16f, .19f, .76f),
                (270f, .16f, .19f, .72f),
                (90f, .22f, .24f, .96f),
                (210f, .22f, .24f, .92f),
                (330f, .22f, .24f, .94f),
            };
            foreach (var lb in lobes)
            {
                float a = lb.ang * Mathf.Deg2Rad;
                float cx = .5f + Mathf.Cos(a) * lb.dist;
                float cy = .5f + Mathf.Sin(a) * lb.dist;
                DrawLeaf(px, stride, ox, oy, q, cx - Mathf.Cos(a) * lb.rad * .65f, cy - Mathf.Sin(a) * lb.rad * .65f,
                    a, lb.rad * 1.45f, lb.rad * 1.02f, lb.sh, .12f);
            }
        }

        /// <summary>Quadrant 3: delicate branching reef coral / lacy sea fan silhouette (neutral warm white for tinting).</summary>
        private static void PaintCoralFan(Color32[] px, int stride, int ox, int oy, int q)
        {
            void Branch(float x0, float y0, float angle, float len, float thick, int depth)
            {
                float x1 = x0 + Mathf.Cos(angle) * len;
                float y1 = y0 + Mathf.Sin(angle) * len;
                float sh = Mathf.Lerp(.68f, 1.05f, (3 - depth) / 3f);
                DrawStem(px, stride, ox, oy, q, x0, y0, x1, y1, thick, sh, sh * .96f, sh * .94f);
                if (depth <= 0)
                {
                    // rounded polyp bud at each branch tip
                    DrawStem(px, stride, ox, oy, q, x1, y1, x1 + Mathf.Cos(angle) * .02f, y1 + Mathf.Sin(angle) * .02f,
                        thick * 1.55f, 1.05f, 1.0f, .98f);
                    return;
                }
                float spread = .42f + (3 - depth) * .08f;
                Branch(x1, y1, angle + spread, len * .72f, thick * .70f, depth - 1);
                Branch(x1, y1, angle - spread * .92f, len * .74f, thick * .70f, depth - 1);
                if (depth == 2)
                    Branch(x1, y1, angle + .06f, len * .66f, thick * .65f, depth - 1);
            }
            Branch(.50f, .05f, Mathf.PI * .5f, .24f, .032f, 3);
            Branch(.50f, .12f, Mathf.PI * .5f + .55f, .20f, .024f, 2);
            Branch(.50f, .12f, Mathf.PI * .5f - .55f, .20f, .024f, 2);
        }

        // ---- Lane R12 (kilika-woods): 256x256 trailing hanging vine + climbing ivy procedural atlas ----------------

        internal static Color32[] BuildVinePixels()
        {
            const int N = 256, H = 128;
            var px = new Color32[N * N];
            // Mid-dark tropical green clear with alpha 0 so bilinear filtering at leaf edges never bleeds halos
            var clear = new Color32(46, 76, 30, 0);
            for (int i = 0; i < px.Length; i++) px[i] = clear;

            // Left half [0..128): trailing hanging vine sprig with alternating curved ovate-acuminate tropical leaves
            var pts = new Vector2[11];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = new Vector2(.50f + .07f * MathF.Sin(i * 1.15f), .04f + .92f * (i / 10f));
            for (int i = 0; i < pts.Length - 1; i++)
                DrawVineStemPx(px, N, 0, H, N, pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, 1.6f, .24f, .34f, .14f);
            for (int i = 1; i < 10; i++)
            {
                float t = i / 10f;
                float side = (i % 2 == 0) ? 1f : -1f;
                float ang = (90f - side * 56f) * Mathf.Deg2Rad;
                float len = 30f + 10f * MathF.Sin(t * MathF.PI);
                float wid = len * .41f;
                float sh = .76f + .30f * t;
                DrawVineLeafPx(px, N, 0, H, N, pts[i].x, pts[i].y, ang, len, wid, sh, .05f + .15f * t, side * .15f);
                if (i % 3 == 1)
                {
                    float ang2 = (90f + side * 44f) * Mathf.Deg2Rad;
                    DrawVineLeafPx(px, N, 0, H, N, pts[i].x, pts[i].y - .02f, ang2, len * .68f, wid * .70f, sh * .86f, 0f, -side * .11f);
                }
            }
            DrawVineLeafPx(px, N, 0, H, N, pts[10].x, pts[10].y - .02f, 90f * Mathf.Deg2Rad, 22f, 9.5f, 1.04f, .20f, .04f);

            // Right half [128..256): lush climbing ivy cluster for tree trunks & rock faces
            DrawVineStemPx(px, N, H, H, N, .50f, .03f, .48f, .94f, 2.0f, .22f, .30f, .12f);
            DrawVineStemPx(px, N, H, H, N, .49f, .28f, .26f, .58f, 1.3f, .24f, .33f, .13f);
            DrawVineStemPx(px, N, H, H, N, .49f, .44f, .74f, .74f, 1.3f, .24f, .33f, .13f);
            (float x, float y, float deg, float l, float w, float sh, float wm, float cv)[] ivy =
            {
                (.47f, .12f, 142f, 34f, 14.5f, .66f, -.06f, -.14f),
                (.53f, .16f,  38f, 34f, 14.5f, .68f, -.04f,  .14f),
                (.40f, .30f, 150f, 36f, 15.5f, .74f,  .00f, -.16f),
                (.58f, .34f,  30f, 36f, 15.5f, .76f,  .02f,  .16f),
                (.32f, .46f, 128f, 34f, 14.5f, .84f,  .06f, -.12f),
                (.66f, .50f,  52f, 34f, 14.5f, .86f,  .08f,  .12f),
                (.47f, .44f, 112f, 38f, 16.5f, .90f,  .10f, -.08f),
                (.53f, .56f,  68f, 38f, 16.5f, .94f,  .12f,  .08f),
                (.40f, .68f, 122f, 32f, 13.5f, .98f,  .14f, -.10f),
                (.59f, .72f,  58f, 32f, 13.5f, 1.00f, .16f,  .10f),
                (.49f, .76f,  92f, 32f, 13.5f, 1.06f, .20f,  .04f),
            };
            foreach (var lf in ivy)
                DrawVineLeafPx(px, N, H, H, N, lf.x, lf.y, lf.deg * Mathf.Deg2Rad, lf.l, lf.w, lf.sh, lf.wm, lf.cv);
            return px;
        }

        private static Texture2D BuildVineAtlas()
        {
            Task<Color32[]>? task;
            lock (PrebuildLock) { task = _vinePrebuild; _vinePrebuild = null; }
            var px = task != null ? task.GetAwaiter().GetResult() : BuildVinePixels();

            const int N = 256;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true, true)
            {
                name = "FloraVineAtlas",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private static void DrawVineStemPx(Color32[] px, int stride, int ox, int halfW, int height,
            float nx0, float ny0, float nx1, float ny1, float radiusPx, float r, float g, float b)
        {
            float x0 = nx0 * halfW, y0 = ny0 * height;
            float x1 = nx1 * halfW, y1 = ny1 * height;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) - radiusPx - 2f));
            int maxX = Mathf.Min(halfW - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) + radiusPx + 2f));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) - radiusPx - 2f));
            int maxY = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) + radiusPx + 2f));
            float dx = x1 - x0, dy = y1 - y0;
            float l2 = MathF.Max(dx * dx + dy * dy, 1e-4f);
            for (int y = minY; y <= maxY; y++)
            {
                float py = y + .5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float pxn = x + .5f;
                    float t = Mathf.Clamp01(((pxn - x0) * dx + (py - y0) * dy) / l2);
                    float w = radiusPx * Mathf.Lerp(1.15f, .65f, t);
                    float rx = pxn - (x0 + dx * t), ry = py - (y0 + dy * t);
                    float dist = MathF.Sqrt(rx * rx + ry * ry);
                    float a = Mathf.Clamp01((w - dist) / 1.15f);
                    if (a > .01f) BlendPixel(px, stride, ox + x, y, r, g, b, a);
                }
            }
        }

        private static void DrawVineLeafPx(Color32[] px, int stride, int ox, int halfW, int height,
            float nx, float ny, float angle, float lenPx, float widPx, float shade, float warmth, float curve)
        {
            float cx = nx * halfW, cy = ny * height;
            float ca = MathF.Cos(angle), sa = MathF.Sin(angle);
            int pad = Mathf.CeilToInt(MathF.Max(lenPx, widPx) * 1.18f) + 3;
            int icx = Mathf.RoundToInt(cx), icy = Mathf.RoundToInt(cy);
            int x0 = Mathf.Max(0, icx - pad), x1 = Mathf.Min(halfW - 1, icx + pad);
            int y0 = Mathf.Max(0, icy - pad), y1 = Mathf.Min(height - 1, icy + pad);
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y + .5f) - cy;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x + .5f) - cx;
                    float u = (dx * ca + dy * sa) / lenPx;
                    if (u < -.03f || u > 1.03f) continue;
                    float v = (-dx * sa + dy * ca) / widPx - curve * u * u;
                    // Smooth ovate-acuminate tropical leaf silhouette with subtle organic edge waviness
                    float uc = u < 0f ? 0f : (u > 1f ? 1f : u);
                    float serrate = 1f + .05f * MathF.Sin(uc * 26f);
                    float edge = MathF.Sin(MathF.Pow(uc, .64f) * MathF.PI) * (1f - .10f * uc) * serrate;
                    float av = MathF.Abs(v);
                    if (av > edge + .10f) continue;
                    float alpha = (edge - av) * (1f / .12f);
                    if (alpha <= 0f) continue;
                    if (alpha > 1f) alpha = 1f;

                    float midrib = MathF.Exp(-av * av * 70f) * (1f - uc * .55f);
                    float sv = MathF.Sin((uc * 7.5f - av * 2.2f) * MathF.PI);
                    float sv2 = sv * sv;
                    float veins = (sv2 * sv2 * sv2) * .11f;
                    float cup = .82f + .20f * (1f - av / (edge > .1f ? edge : .1f)) + .16f * uc;
                    float lum = shade * (cup - veins * .45f + midrib * .14f);
                    float r = lum * (.34f + warmth * .14f);
                    float g = lum * (.56f + warmth * .08f);
                    float b = lum * (.20f - warmth * .04f);
                    BlendPixel(px, stride, ox + x, y, r, g, b, alpha);
                }
            }
        }
    }
}
