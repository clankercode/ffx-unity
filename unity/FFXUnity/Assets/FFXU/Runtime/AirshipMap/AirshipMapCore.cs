// FFXU (lane B463a, airship-world-map): pure mechanics for the 3D world-map destination screen.
// Places, the world heightfield, label state/fade/scale/overlap, directional picking, easing,
// and the style seam the design lane (Runtime/AirshipMap/Look) builds on. No game data here:
// names and terrain come from the player's own install at run time (see METHOD.md).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>One destination on the world map. <see cref="Uv"/> is in the unit square (u east, v north).</summary>
    public sealed class AirshipMapPlace
    {
        public string Id = "";
        public string Name = "";
        public Vector2 Uv;
        /// <summary>True when the game offers this place now (story row shown, or discoverable bit set).</summary>
        public bool Found;
        /// <summary>Row index in the game's own destination list, or -1 when not (yet) mapped to a row.</summary>
        public int Row = -1;
        /// <summary>Discoverable bit in <c>SaveData+0xc81</c>, or -1 for story places.</summary>
        public int Bit = -1;
        public int Map;
        /// <summary>The game's destination id for this place (1..26, <c>NavMapDestinations</c>), 0 when it has none:
        /// the id the board hands the lock-step when the player picks the place.</summary>
        public int DestId;
    }

    /// <summary>The world handed to a look at open: Spira's heights read from the game at run time
    /// (<see cref="FromGame"/> true) or the procedural fallback, plus every place.</summary>
    public sealed class AirshipMapWorld
    {
        public int GridN = 64;
        /// <summary>Row-major heights, index = row * GridN + col; col = u (west→east), row = v (south→north).</summary>
        public float[] Heights = new float[0];
        public float SeaLevel;
        public bool FromGame;
        public AirshipMapPlace[] Places = new AirshipMapPlace[0];

        /// <summary>Bilinear height at a unit-square point (u,v), v north.</summary>
        public float HeightAt(float u, float v)
        {
            int n = GridN;
            if (n < 2 || Heights.Length < n * n) return SeaLevel;
            float gx = Mathf.Clamp01(u) * (n - 1), gy = Mathf.Clamp01(v) * (n - 1);
            int x0 = Mathf.Min((int)gx, n - 2), y0 = Mathf.Min((int)gy, n - 2);
            float fx = gx - x0, fy = gy - y0;
            float a = Heights[y0 * n + x0], b = Heights[y0 * n + x0 + 1];
            float c = Heights[(y0 + 1) * n + x0], d = Heights[(y0 + 1) * n + x0 + 1];
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        /// <summary>True when the grid holds any land above <paramref name="sea"/>.</summary>
        public static bool HasLand(float[] heights, float sea)
        {
            if (heights == null) return false;
            for (int i = 0; i < heights.Length; i++) if (heights[i] > sea + 1e-4f) return true;
            return false;
        }

        /// <summary>
        /// Samples world-space points into a unit-square heightfield: x → u over the points' x range,
        /// z → v over the z range (larger z = north in Unity field space, minus-field-z convention),
        /// per-cell maximum y. Heights are normalized so the lowest point is 0 and the highest is 1.
        /// Returns false (and an empty grid) when there are no usable points or no land above the sea.
        /// </summary>
        public static bool SampleHeightfield(IReadOnlyList<Vector3> points, int gridN, float seaFrac,
            out float[] heights, out float seaLevel)
        {
            heights = new float[0];
            seaLevel = seaFrac;
            if (!PointsRange(points, out Rect range)) return false;
            return SampleHeightfield(points, range, gridN, seaFrac, out heights, out seaLevel);
        }

        /// <summary>
        /// The live read: Spira's land sampled on the game's 80-square board, the frame the places are laid out in
        /// (<see cref="AirshipMapMath.SearchToUv"/>). Framing on the points' own range instead put the land in one corner
        /// and the labels over the sea (B463a live run 382, before this fix).
        /// </summary>
        public static bool SampleBoard(IReadOnlyList<Vector3> points, int gridN, float seaFrac,
            out float[] heights, out float seaLevel)
            => SampleHeightfield(points, AirshipMapMath.BoardFrame, gridN, seaFrac, out heights, out seaLevel);

        /// <summary>The x/z range of the finite points (Rect x = field x, Rect y = field z); false with none.</summary>
        public static bool PointsRange(IReadOnlyList<Vector3>? points, out Rect range)
        {
            range = default;
            if (points == null) return false;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 p = points[i];
                if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) continue;
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            if (minX > maxX) return false;
            range = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
            return true;
        }

        /// <summary>
        /// As above, over a fixed field-space frame (x → u from <c>frame.xMin</c>, z → v from <c>frame.yMin</c>) instead
        /// of the points' own range, so the heights share the frame the places are laid out in (the game's 80-square
        /// board, <see cref="AirshipMapMath.FieldToUv"/>). Points outside the frame are left out.
        /// </summary>
        public static bool SampleHeightfield(IReadOnlyList<Vector3> points, Rect frame, int gridN, float seaFrac,
            out float[] heights, out float seaLevel)
        {
            heights = new float[0];
            seaLevel = seaFrac;
            if (points == null || points.Count == 0 || gridN < 4) return false;
            float minX = frame.xMin, minZ = frame.yMin, spanX = frame.width, spanZ = frame.height;
            if (!(spanX >= 1e-3f) || !(spanZ >= 1e-3f)) return false;
            float minY = float.MaxValue, maxY = float.MinValue;
            int usable = 0;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 p = points[i];
                if (!InFrame(p, frame)) continue;
                usable++;
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
            }
            float spanY = maxY - minY;
            if (usable < 8 || spanY < 1e-3f) return false;
            var grid = new float[gridN * gridN];
            var seen = new bool[gridN * gridN];
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 p = points[i];
                if (!InFrame(p, frame)) continue;
                int cx = Mathf.Clamp((int)((p.x - minX) / spanX * gridN), 0, gridN - 1);
                int cy = Mathf.Clamp((int)((p.z - minZ) / spanZ * gridN), 0, gridN - 1);
                int cell = cy * gridN + cx;
                float h = (p.y - minY) / spanY;
                if (!seen[cell] || h > grid[cell]) { grid[cell] = h; seen[cell] = true; }
            }
            FillHoles(grid, seen, gridN, 2);
            seaLevel = seaFrac;
            if (!HasLand(grid, seaLevel)) return false;
            heights = grid;
            return true;
        }

        private static bool InFrame(Vector3 p, Rect frame)
            => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z)
               && p.x >= frame.xMin && p.x <= frame.xMax && p.z >= frame.yMin && p.z <= frame.yMax;

        /// <summary>
        /// True for a part with relief (Spira's land), false for a flat plane: under map 382 the game draws the land
        /// over two planes, the 80-square board and a wider sea at y = -2 (B463a probe: y extent 2 / 0 / 0). A plane
        /// sampled as terrain would read as land at a fixed height, and the wider one would stretch the frame.
        /// </summary>
        public static bool IsTerrainPart(Bounds b)
        {
            Vector3 s = b.size;
            if (!float.IsFinite(s.x) || !float.IsFinite(s.y) || !float.IsFinite(s.z)) return false;
            float wide = Mathf.Max(s.x, s.z);
            return wide > 0f && s.y >= FlatFrac * wide;
        }

        /// <summary>A part whose height is under this share of its width is a plane, not terrain.</summary>
        public const float FlatFrac = 0.01f;

        /// <summary>
        /// Sparse vertices leave empty cells inside the land (a pit at every gap). Each pass fills an empty cell
        /// with the mean of its filled 8-neighbours when it has at least two; cells far from every part stay 0
        /// (open sea). Passes read only the previous pass, so the result does not depend on scan order.
        /// </summary>
        internal static void FillHoles(float[] grid, bool[] seen, int n, int passes)
        {
            var next = new float[grid.Length];
            var nextSeen = new bool[seen.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                bool changed = false;
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int c = y * n + x;
                    next[c] = grid[c];
                    nextSeen[c] = seen[c];
                    if (seen[c]) continue;
                    float sum = 0f;
                    int count = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if ((dx == 0 && dy == 0) || xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                        int o = yy * n + xx;
                        if (!seen[o]) continue;
                        sum += grid[o];
                        count++;
                    }
                    if (count >= 2) { next[c] = sum / count; nextSeen[c] = true; changed = true; }
                }
                Array.Copy(next, grid, grid.Length);
                Array.Copy(nextSeen, seen, seen.Length);
                if (!changed) break;
            }
        }

        /// <summary>The procedural fallback relief (used only when the run-time game read fails; logged):
        /// an elongated island spine south→north with a northern massif, in the same normalized 0..1 heights.</summary>
        public static float[] ProceduralHeights(int gridN)
        {
            var h = new float[gridN * gridN];
            for (int y = 0; y < gridN; y++)
            for (int x = 0; x < gridN; x++)
            {
                float u = (float)x / (gridN - 1), v = (float)y / (gridN - 1);
                float spine = 0.42f + 0.16f * Mathf.Sin(v * 5.1f);
                float d = Mathf.Abs(u - spine);
                float ridge = Mathf.Clamp01(1f - d * 4.2f) * (0.25f + 0.55f * v);
                float island = 0f;
                island += 0.55f * Mathf.Exp(-Sqr((u - 0.30f) * 4.5f) - Sqr((v - 0.18f) * 5.5f));
                island += 0.45f * Mathf.Exp(-Sqr((u - 0.78f) * 5.0f) - Sqr((v - 0.42f) * 5.0f));
                h[y * gridN + x] = Mathf.Clamp01(ridge + island);
            }
            return h;
        }

        private static float Sqr(float x) => x * x;
    }

    /// <summary>Label states. Priority order for overlap crowding: Selected &gt; Active &gt; Hover &gt; Idle.</summary>
    public enum AirshipLabelState : byte { Idle = 0, Hover = 1, Active = 2, Selected = 3 }

    /// <summary>Per-state label look values (design lane owns the numbers; the core owns the mechanics).</summary>
    public struct AirshipLabelStyle
    {
        public float SizePx;
        public Color TextColor;
        public Color BackColor;
        public float Alpha;

        public AirshipLabelStyle(float sizePx, Color text, Color back, float alpha)
        {
            SizePx = sizePx; TextColor = text; BackColor = back; Alpha = alpha;
        }
    }

    /// <summary>Terrain builder seam: turns the world heights into meshes under <c>parent</c> (layer applied by the core).</summary>
    public interface IAirshipMapTerrain
    {
        void Build(AirshipMapWorld world, Transform parent, int layer);
    }

    /// <summary>Pin/marker builder seam: one transform per place, tintable by state via <c>SetState</c>.</summary>
    public interface IAirshipMapPins
    {
        void Build(AirshipMapWorld world, Transform parent, int layer);
        void SetState(int placeIndex, AirshipLabelState state, bool found);
        Vector3 Anchor(int placeIndex);
    }

    /// <summary>Route-line seam from the airship's current point to the active place (unit-square uv's, heights from the world).</summary>
    public interface IAirshipMapRoutes
    {
        void Build(AirshipMapWorld world, Transform parent, int layer);
        void SetRoute(Vector2 fromUv, Vector2 toUv);
    }

    /// <summary>
    /// The style seam. The core renders acceptably with <see cref="Greybox"/> alone; the design lane
    /// (<c>Runtime/AirshipMap/Look/</c>) supplies its own instances without touching core files.
    /// </summary>
    public sealed class AirshipMapLook
    {
        public string Id = "greybox";
        public IAirshipMapTerrain? Terrain;
        public IAirshipMapPins? Pins;
        public IAirshipMapRoutes? Routes;
        public AirshipLabelStyle Idle = new AirshipLabelStyle(14f, new Color(0.75f, 0.75f, 0.75f, 1f), new Color(0.08f, 0.08f, 0.10f, 0.55f), 0.65f);
        public AirshipLabelStyle Hover = new AirshipLabelStyle(16f, new Color(0.9f, 0.9f, 0.9f, 1f), new Color(0.10f, 0.10f, 0.12f, 0.7f), 0.85f);
        public AirshipLabelStyle Active = new AirshipLabelStyle(19f, new Color(1f, 1f, 1f, 1f), new Color(0.12f, 0.12f, 0.14f, 0.8f), 1f);
        public AirshipLabelStyle Selected = new AirshipLabelStyle(20f, new Color(1f, 0.95f, 0.8f, 1f), new Color(0.14f, 0.12f, 0.10f, 0.85f), 1f);
        public AirshipLabelStyle Locked = new AirshipLabelStyle(13f, new Color(0.45f, 0.45f, 0.48f, 1f), new Color(0.06f, 0.06f, 0.07f, 0.5f), 0.45f);
        public float LabelEaseRate = 10f;
        public float CameraEaseRate = 4f;
        public float OccludedAlpha = 0.25f;
        public float CrowdedAlpha = 0.12f;
        public Color Sky = new Color(0.05f, 0.09f, 0.13f, 1f);
        public float ReferenceDistance = 100f;
        public float MinScale = 0.7f;
        public float MaxScale = 1.8f;

        public AirshipLabelStyle StyleFor(AirshipLabelState state, bool found)
        {
            if (!found) return Locked;
            switch (state)
            {
                case AirshipLabelState.Selected: return Selected;
                case AirshipLabelState.Active: return Active;
                case AirshipLabelState.Hover: return Hover;
                default: return Idle;
            }
        }

        public static AirshipMapLook Greybox() => new AirshipMapLook();
    }

    /// <summary>Pure label/camera mechanics: easing, distance scale, fades, overlap, directional picking.</summary>
    public static class AirshipMapMath
    {
        /// <summary>Critically-damped exponential approach; never overshoots, frame-rate independent.</summary>
        public static float Ease(float current, float target, float rate, float dt)
        {
            if (dt <= 0f) return current;
            if (rate <= 0f) return target;
            float k = 1f - Mathf.Exp(-rate * dt);
            return current + (target - current) * k;
        }

        public static Color EaseColor(Color current, Color target, float rate, float dt) => new Color(
            Ease(current.r, target.r, rate, dt), Ease(current.g, target.g, rate, dt),
            Ease(current.b, target.b, rate, dt), Ease(current.a, target.a, rate, dt));

        /// <summary>Label scale from camera distance: grows coming in, shrinks going out, clamped.</summary>
        public static float DistanceScale(float cameraDistance, float referenceDistance, float minScale, float maxScale)
        {
            if (cameraDistance <= 1e-3f || referenceDistance <= 1e-3f) return 1f;
            return Mathf.Clamp(referenceDistance / cameraDistance, minScale, maxScale);
        }

        /// <summary>Fade for a screen point (pixels, y down) near the viewport edge: 0 outside by <paramref name="margin"/>, 1 well inside.</summary>
        public static float EdgeFade(Vector2 pointPx, float width, float height, float margin)
        {
            if (width <= 0f || height <= 0f) return 0f;
            if (margin <= 0f) margin = 1f;
            float dx = Mathf.Min(pointPx.x, width - pointPx.x);
            float dy = Mathf.Min(pointPx.y, height - pointPx.y);
            return Mathf.Clamp01(Mathf.Min(dx, dy) / margin);
        }

        /// <summary>
        /// True when terrain hides an anchor: samples the heightfield along the camera→anchor ray in map space
        /// (positions are stage-local: x east, y up, z north-out-of-screen mapped to v by <paramref name="worldToUv"/>).
        /// </summary>
        public static bool AnchorOccluded(AirshipMapWorld world, Vector3 cameraPos, Vector3 anchor,
            System.Func<Vector3, Vector2> worldToUv, System.Func<float, float> heightToWorldY)
        {
            if (world == null || worldToUv == null || heightToWorldY == null) return false;
            const int steps = 16;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                Vector3 p = Vector3.Lerp(cameraPos, anchor, t);
                Vector2 uv = worldToUv(p);
                if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) continue;
                float groundY = heightToWorldY(world.HeightAt(uv.x, uv.y));
                if (p.y < groundY - 1e-3f) return true;
            }
            return false;
        }

        /// <summary>Priority for overlap crowding; higher wins. Locked (not found) labels always yield.</summary>
        public static int Priority(AirshipLabelState state, bool found)
        {
            if (!found) return -1;
            switch (state)
            {
                case AirshipLabelState.Selected: return 3;
                case AirshipLabelState.Active: return 2;
                case AirshipLabelState.Hover: return 1;
                default: return 0;
            }
        }

        /// <summary>
        /// Moves lower-priority label rects down (screen y down) by the smallest offset that clears every
        /// higher-priority rect, up to <paramref name="maxShift"/> px. Writes the chosen offsets into
        /// <paramref name="yOffsets"/> and marks <paramref name="crowded"/> for labels still overlapping after
        /// the shift budget. Deterministic; no allocation.
        /// </summary>
        public static void ResolveOverlaps(Rect[] rects, int[] priorities, float[] yOffsets, bool[] crowded, float maxShift)
        {
            int n = rects.Length;
            for (int i = 0; i < n; i++) { yOffsets[i] = 0f; crowded[i] = false; }
            for (int i = 0; i < n; i++)
            {
                float shift = 0f;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || priorities[j] <= priorities[i]) continue;
                    Rect other = Offset(rects[j], yOffsets[j]);
                    Rect mine = Offset(rects[i], shift);
                    if (!mine.Overlaps(other)) continue;
                    float needed = other.yMax - mine.yMin;
                    if (needed > 0f) shift += needed;
                }
                yOffsets[i] = Mathf.Min(shift, maxShift);
                Rect moved = Offset(rects[i], yOffsets[i]);
                for (int j = 0; j < n; j++)
                {
                    if (j == i || priorities[j] <= priorities[i]) continue;
                    if (moved.Overlaps(Offset(rects[j], yOffsets[j]))) { crowded[i] = true; break; }
                }
            }
        }

        private static Rect Offset(Rect r, float dy) => new Rect(r.x, r.y + dy, r.width, r.height);

        /// <summary>
        /// Directional pick: the nearest place (screen points, y down) from <paramref name="from"/> within a
        /// ±45° cone of <paramref name="screenDir"/>. Ties: closer angle, then lower index. -1 when none.
        /// </summary>
        public static int PickInDirection(Vector2 from, Vector2 screenDir, Vector2[] points, bool[] selectable)
        {
            if (points == null || screenDir.sqrMagnitude < 1e-6f) return -1;
            Vector2 dir = screenDir.normalized;
            float minCos = Mathf.Cos(45f * Mathf.Deg2Rad) - 1e-4f;
            int best = -1;
            float bestDist = float.MaxValue, bestCos = -2f;
            for (int i = 0; i < points.Length; i++)
            {
                if (selectable != null && i < selectable.Length && !selectable[i]) continue;
                Vector2 delta = points[i] - from;
                float distSq = delta.sqrMagnitude;
                if (distSq < 1e-6f) continue;
                float dist = Mathf.Sqrt(distSq);
                float cos = Vector2.Dot(delta, dir) / dist;
                if (cos < minCos) continue;
                bool better = best < 0
                    || dist < bestDist - 1e-3f
                    || (Mathf.Abs(dist - bestDist) <= 1e-3f && cos > bestCos + 1e-4f);
                if (better) { best = i; bestDist = dist; bestCos = cos; }
            }
            return best;
        }

        /// <summary>Nearest selectable place to a pointer point within <paramref name="maxDistPx"/>; -1 when none.</summary>
        public static int PickNearest(Vector2 pointer, Vector2[] points, bool[]? selectable, float maxDistPx)
        {
            if (points == null) return -1;
            int best = -1;
            float bestSq = maxDistPx * maxDistPx;
            for (int i = 0; i < points.Length; i++)
            {
                if (selectable != null && i < selectable.Length && !selectable[i]) continue;
                float sq = (points[i] - pointer).sqrMagnitude;
                if (sq <= bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }

        /// <summary>Unit-square uv → stage-local position: x east, z so north (v=1) is away from a south camera.</summary>
        public static Vector3 UvToWorld(Vector2 uv, float height, float mapSize)
            => new Vector3((uv.x - 0.5f) * mapSize, height, (uv.y - 0.5f) * mapSize);

        /// <summary>Stage-local position → unit-square uv (inverse of <see cref="UvToWorld"/> on x/z).</summary>
        public static Vector2 WorldToUv(Vector3 p, float mapSize)
            => new Vector2(p.x / mapSize + 0.5f, p.z / mapSize + 0.5f);

        /// <summary>Side of the game's world-map board under map 382, in field units: x 0..80, z -80..0
        /// (B463a probe: the board plane's bounds; the Search display shows X = |x|, Y = |z|).</summary>
        public const float BoardSize = 80f;

        /// <summary>The board square in field x/z (Rect x = field x, Rect y = field z), the frame of every uv.</summary>
        public static Rect BoardFrame => new Rect(0f, -BoardSize, BoardSize, BoardSize);

        /// <summary>Field x/z on the board → unit-square uv: u east with x, v north with z (the heightfield's frame).</summary>
        public static Vector2 FieldToUv(float x, float z)
            => new Vector2(Mathf.Clamp01(x / BoardSize), Mathf.Clamp01((z + BoardSize) / BoardSize));

        /// <summary>Search display coordinate → unit-square uv, in the same frame as the terrain: the display
        /// shows X = |x| and Y = |z| of a board point (z is negative on the board), so Y grows southwards.</summary>
        public static Vector2 SearchToUv(int x, int y) => FieldToUv(x, -y);

        /// <summary>
        /// Mouse hover: the place under the pointer, but only when the pointer has moved since the last frame. A
        /// resting pointer keeps the hover the keys, the pad or a test gave, instead of snapping it back every frame.
        /// </summary>
        public static int PointerHover(Vector2 pointer, Vector2? lastPointer, int current, int underPointer)
        {
            if (lastPointer.HasValue && (pointer - lastPointer.Value).sqrMagnitude < 0.25f) return current;
            return underPointer;
        }
    }

    /// <summary>One label's eased runtime state (values approach their per-state targets, never pop).</summary>
    public sealed class AirshipLabelRuntime
    {
        public AirshipLabelState State = AirshipLabelState.Idle;
        public float Scale = 1f;
        public float Alpha;
        public Color TextColor = Color.white;
        public Color BackColor = new Color(0f, 0f, 0f, 0.5f);
        public Rect ScreenRect;
        public bool Crowded;

        /// <summary>Advances toward the look's targets. <paramref name="extraAlpha"/> folds in edge/occlusion/crowd fades.</summary>
        public void Step(AirshipMapLook look, bool found, float distanceScale, float extraAlpha, float dt)
        {
            AirshipLabelStyle s = look.StyleFor(State, found);
            float rate = look.LabelEaseRate;
            Scale = AirshipMapMath.Ease(Scale, (s.SizePx / look.Idle.SizePx) * distanceScale, rate, dt);
            Alpha = AirshipMapMath.Ease(Alpha, Mathf.Clamp01(s.Alpha * extraAlpha), rate, dt);
            TextColor = AirshipMapMath.EaseColor(TextColor, s.TextColor, rate, dt);
            BackColor = AirshipMapMath.EaseColor(BackColor, s.BackColor, rate, dt);
        }
    }
}
