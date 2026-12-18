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
            => SampleMesh(points, null, frame, gridN, float.NaN, seaFrac, out heights, out seaLevel);

        private static bool InFrame(Vector3 p, Rect frame)
            => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z)
               && p.x >= frame.xMin && p.x <= frame.xMax && p.z >= frame.yMin && p.z <= frame.yMax;

        /// <summary>
        /// The live read (B463a step H): Spira's land mesh sampled on the board square from its triangles, not only its
        /// vertices. The game's land is 14,595 vertices over 72 × 70 units with large flat triangles between them, so a
        /// vertex-only read left most cells empty and two hole-filling passes could not close them: the land came out in
        /// fragments with the sea between (live run 382, step G). Each cell takes the highest triangle over its centre (and
        /// the highest vertex in it), heights normalized as <see cref="SampleHeightfield(IReadOnlyList{Vector3}, Rect, int, float, out float[], out float)"/>.
        /// <paramref name="seaY"/> is the game's own sea: the flat board plane's height (<see cref="BoardPlaneY"/>), NaN when
        /// there is none (then <paramref name="seaFrac"/>, as before).
        /// </summary>
        public static bool SampleBoardMesh(IReadOnlyList<Vector3> verts, IReadOnlyList<int>? tris, int gridN, float seaY,
            float seaFrac, out float[] heights, out float seaLevel)
            => SampleMesh(verts, tris, AirshipMapMath.BoardFrame, gridN, seaY, seaFrac, out heights, out seaLevel);

        /// <summary>The one sampler behind the reads above: vertices (and triangles when given) over a field frame,
        /// per-cell highest, normalized 0..1 over the in-frame vertices' heights, holes filled, sea from the board plane
        /// (<see cref="SeaFromBoard"/>). False with no land above the sea.</summary>
        internal static bool SampleMesh(IReadOnlyList<Vector3> verts, IReadOnlyList<int>? tris, Rect frame, int gridN,
            float seaY, float seaFrac, out float[] heights, out float seaLevel)
        {
            heights = new float[0];
            seaLevel = seaFrac;
            if (verts == null || verts.Count == 0 || gridN < 4) return false;
            float minX = frame.xMin, minZ = frame.yMin, spanX = frame.width, spanZ = frame.height;
            if (!(spanX >= 1e-3f) || !(spanZ >= 1e-3f)) return false;
            float minY = float.MaxValue, maxY = float.MinValue;
            int usable = 0;
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 p = verts[i];
                if (!InFrame(p, frame)) continue;
                usable++;
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
            }
            float spanY = maxY - minY;
            if (usable < 8 || spanY < 1e-3f) return false;
            var grid = new float[gridN * gridN];
            var seen = new bool[gridN * gridN];
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 p = verts[i];
                if (!InFrame(p, frame)) continue;
                int cx = Mathf.Clamp((int)((p.x - minX) / spanX * gridN), 0, gridN - 1);
                int cy = Mathf.Clamp((int)((p.z - minZ) / spanZ * gridN), 0, gridN - 1);
                Raise(grid, seen, cy * gridN + cx, (p.y - minY) / spanY);
            }
            if (tris != null)
            {
                for (int t = 0; t + 2 < tris.Count; t += 3)
                {
                    int ia = tris[t], ib = tris[t + 1], ic = tris[t + 2];
                    if ((uint)ia >= (uint)verts.Count || (uint)ib >= (uint)verts.Count || (uint)ic >= (uint)verts.Count) continue;
                    RasterTriangle(verts[ia], verts[ib], verts[ic], frame, gridN, minY, spanY, grid, seen);
                }
            }
            FillHoles(grid, seen, gridN, 2);
            seaLevel = SeaFromBoard(seaY, minY, maxY, seaFrac);
            if (!HasLand(grid, seaLevel)) return false;
            heights = grid;
            return true;
        }

        private static void Raise(float[] grid, bool[] seen, int cell, float h)
        {
            h = Mathf.Clamp01(h);
            if (!seen[cell] || h > grid[cell]) { grid[cell] = h; seen[cell] = true; }
        }

        /// <summary>Writes the triangle's height at every cell centre it covers (seen from above, x/z), keeping the
        /// highest. Cells outside the frame are never touched; edge-on (vertical) triangles cover no centre.</summary>
        internal static void RasterTriangle(Vector3 a, Vector3 b, Vector3 c, Rect frame, int n, float minY, float spanY,
            float[] grid, bool[] seen)
        {
            if (!Finite(a) || !Finite(b) || !Finite(c)) return;
            float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(det) < 1e-9f) return;
            float cellX = frame.width / n, cellZ = frame.height / n;
            // Cell i's centre is at frame.xMin + (i + 0.5) * cellX.
            int i0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - frame.xMin) / cellX - 0.5f));
            int i1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - frame.xMin) / cellX - 0.5f));
            int j0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - frame.yMin) / cellZ - 0.5f));
            int j1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - frame.yMin) / cellZ - 0.5f));
            for (int j = j0; j <= j1; j++)
            {
                float z = frame.yMin + (j + 0.5f) * cellZ;
                for (int i = i0; i <= i1; i++)
                {
                    float x = frame.xMin + (i + 0.5f) * cellX;
                    float w1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det;
                    float w2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det;
                    float w3 = 1f - w1 - w2;
                    if (w1 < -1e-4f || w2 < -1e-4f || w3 < -1e-4f) continue;
                    float y = w1 * a.y + w2 * b.y + w3 * c.y;
                    Raise(grid, seen, j * n + i, (y - minY) / spanY);
                }
            }
        }

        private static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);

        /// <summary>How far above the board plane the sea is drawn, as a share of the land's height: coast vertices lie on
        /// the plane itself, and they are shore, not land.</summary>
        public const float SeaLift = 0.02f;

        /// <summary>
        /// The sea level on the normalized 0..1 heights from the game's board plane height <paramref name="planeY"/>
        /// (field units) and the land's own range; <paramref name="fallback"/> when there is no plane or no range.
        /// Under map 382 the plane is at y 0 and the land spans 0..2 (B463a probe), so the sea is at the land's foot; the
        /// fixed 12 % used before drowned every coast under a quarter unit (live: 3 of the 6 Search places in the sea).
        /// </summary>
        public static float SeaFromBoard(float planeY, float minY, float maxY, float fallback)
        {
            if (!float.IsFinite(planeY) || !float.IsFinite(minY) || !float.IsFinite(maxY) || maxY - minY < 1e-3f)
                return fallback;
            return Mathf.Min(0.95f, Mathf.Clamp01((planeY - minY) / (maxY - minY)) + SeaLift);
        }

        /// <summary>The height of the game's flat board plane among the stage parts' bounds: a part that is not terrain
        /// (<see cref="IsTerrainPart"/>) and is the board's size on x and z (within 10 %). NaN when none is.</summary>
        public static float BoardPlaneY(IReadOnlyList<Bounds> parts)
        {
            if (parts == null) return float.NaN;
            float size = AirshipMapMath.BoardSize;
            for (int i = 0; i < parts.Count; i++)
            {
                Bounds b = parts[i];
                if (!Finite(b.center) || !Finite(b.size) || IsTerrainPart(b)) continue;
                if (Mathf.Abs(b.size.x - size) <= 0.1f * size && Mathf.Abs(b.size.z - size) <= 0.1f * size) return b.center.y;
            }
            return float.NaN;
        }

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

        /// <summary>
        /// The greybox stage's occlusion test (stage-local: <see cref="UvToWorld"/>/<see cref="WorldToUv"/> over
        /// <paramref name="mapSize"/>, heights scaled by <paramref name="heightScale"/>): the same test as
        /// <see cref="AnchorOccluded(AirshipMapWorld, Vector3, Vector3, System.Func{Vector3, Vector2}, System.Func{float, float})"/>
        /// without the two per-frame delegates its callers used to allocate (one per label per frame).
        /// </summary>
        public static bool AnchorOccluded(AirshipMapWorld world, Vector3 cameraPos, Vector3 anchor,
            float mapSize, float heightScale)
        {
            if (world == null) return false;
            const int steps = 16;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                Vector3 p = Vector3.Lerp(cameraPos, anchor, t);
                Vector2 uv = WorldToUv(p, mapSize);
                if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) continue;
                if (p.y < world.HeightAt(uv.x, uv.y) * heightScale - 1e-3f) return true;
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
        /// Places the label rects one at a time in rank order (higher priority first, then lower index): each moves down
        /// (screen y down) by the smallest offset that clears every readable label placed before it, at that label's final
        /// place, up to <paramref name="maxShift"/> px. A label still overlapping one of them after the budget is marked
        /// <paramref name="crowded"/> (drawn faint) and is no obstacle for the labels after it. So every overlapping pair
        /// left has a crowded label in it, at any priorities (step J: two Idle labels used to stay drawn over each other,
        /// and a label checked against another's first place could be met by that one's later move). Deterministic; no
        /// allocation (<paramref name="yOffsets"/> holds NaN for "not placed yet" while it runs).
        /// </summary>
        public static void ResolveOverlaps(Rect[] rects, int[] priorities, float[] yOffsets, bool[] crowded, float maxShift)
        {
            int n = rects.Length;
            if (!(maxShift >= 0f)) maxShift = 0f;
            for (int i = 0; i < n; i++) { yOffsets[i] = float.NaN; crowded[i] = false; }
            for (int k = 0; k < n; k++)
            {
                int next = -1;
                for (int i = 0; i < n; i++)
                    if (float.IsNaN(yOffsets[i]) && (next < 0 || Outranks(i, next, priorities))) next = i;
                Place(next, rects, yOffsets, crowded, maxShift);
            }
        }

        /// <summary>Label <paramref name="a"/> is placed before <paramref name="b"/>: higher priority, then lower index.</summary>
        private static bool Outranks(int a, int b, int[] priorities)
            => priorities[a] > priorities[b] || (priorities[a] == priorities[b] && a < b);

        /// <summary>Label <paramref name="j"/> is in the way of <paramref name="i"/>: placed already and readable.</summary>
        private static bool Obstacle(int j, int i, float[] yOffsets, bool[] crowded)
            => j != i && !float.IsNaN(yOffsets[j]) && !crowded[j];

        private static void Place(int i, Rect[] rects, float[] yOffsets, bool[] crowded, float maxShift)
        {
            int n = rects.Length;
            float shift = 0f;
            bool moved = true;
            // Each pass that meets an obstacle moves the label just under it; the shift only grows and takes one of at most
            // n values (an obstacle's bottom), so this ends within n passes or at the budget.
            while (moved && shift <= maxShift)
            {
                moved = false;
                Rect mine = Offset(rects[i], shift);
                for (int j = 0; j < n; j++)
                {
                    if (!Obstacle(j, i, yOffsets, crowded)) continue;
                    Rect other = Offset(rects[j], yOffsets[j]);
                    if (!mine.Overlaps(other)) continue;
                    float needed = other.yMax - rects[i].y;
                    if (needed > shift) { shift = needed; moved = true; break; }
                }
            }
            yOffsets[i] = Mathf.Min(shift, maxShift);
            Rect at = Offset(rects[i], yOffsets[i]);
            for (int j = 0; j < n; j++)
            {
                if (!Obstacle(j, i, yOffsets, crowded)) continue;
                if (at.Overlaps(Offset(rects[j], yOffsets[j]))) { crowded[i] = true; break; }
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
        /// A rect in screen pixels (y down) → the UI panel's units, which are not pixels: FFXU's panel scales with the
        /// screen (reference 1280 × 720, interface scale), so at 1280 × 720 with scale 1.25 one panel unit is 1.25 px.
        /// The view kept every label rect in screen pixels (anchors, overlaps, picking, the census) and wrote them into
        /// panel styles unchanged: the labels drew at 0.8 of their places, away from their pins (B463a live 382).
        /// </summary>
        public static Rect ScreenToPanelRect(Rect screenPx, Vector2 panelSize, Vector2 screenSize)
        {
            if (!(screenSize.x > 0f) || !(screenSize.y > 0f) || !(panelSize.x > 0f) || !(panelSize.y > 0f)) return screenPx;
            float sx = panelSize.x / screenSize.x, sy = panelSize.y / screenSize.y;
            return new Rect(screenPx.x * sx, screenPx.y * sy, screenPx.width * sx, screenPx.height * sy);
        }

        /// <summary>The inverse of <see cref="ScreenToPanelRect"/> (a drawn element's panel rect back in screen px).</summary>
        public static Rect PanelToScreenRect(Rect panel, Vector2 panelSize, Vector2 screenSize)
            => ScreenToPanelRect(panel, screenSize, panelSize);

        /// <summary>The stage camera's offset from the point it looks at: a polar orbit, azimuth 0 = from the south
        /// (−z), elevation above the ground plane (clamped 5°..85°).</summary>
        public static Vector3 OrbitOffset(float azimuthDeg, float elevationDeg, float distance)
        {
            float az = azimuthDeg * Mathf.Deg2Rad, el = Mathf.Clamp(elevationDeg, 5f, 85f) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), -Mathf.Cos(az) * Mathf.Cos(el))
                * Mathf.Max(distance, 5f);
        }

        /// <summary>
        /// The overview: the smallest orbit distance at which every used point and its label lie on screen, for a camera
        /// looking at <paramref name="centre"/> from <see cref="OrbitOffset"/> with a vertical field of view
        /// <paramref name="vFovDeg"/>. A label sits above its point (<paramref name="labelAbovePx"/>: its height and lift)
        /// and spans <paramref name="halfWidthPx"/> each side; it may be pushed down by <paramref name="belowPx"/> to clear
        /// another; <paramref name="edgePx"/> is kept clear on every side. Pixel sizes do not change with distance, so they
        /// are margins in screen terms. Each point gives a lower bound per screen side (depth grows with distance); the
        /// answer is the largest. 0 when no point is used.
        /// </summary>
        public static float FitDistance(Vector3[] points, bool[]? use, float[]? halfWidthPx, float labelAbovePx,
            float belowPx, float edgePx, Vector3 centre, float azimuthDeg, float elevationDeg, float vFovDeg,
            float screenW, float screenH)
        {
            if (points == null || !(screenW > 0f) || !(screenH > 0f)) return 0f;
            Vector3 f = -OrbitOffset(azimuthDeg, elevationDeg, 1f).normalized;
            Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
            Vector3 u = Vector3.Cross(f, r);
            float tanV = Mathf.Tan(Mathf.Clamp(vFovDeg, 1f, 170f) * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * screenW / screenH;
            float halfW = screenW * 0.5f, halfH = screenH * 0.5f;
            float top = tanV * Room(1f - (labelAbovePx + edgePx) / halfH);
            float bottom = tanV * Room(1f - (belowPx + edgePx) / halfH);
            float best = 0f;
            bool any = false;
            for (int i = 0; i < points.Length; i++)
            {
                if (use != null && (i >= use.Length || !use[i])) continue;
                Vector3 q = points[i] - centre;
                if (!float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z)) continue;
                float x = Vector3.Dot(q, r), y = Vector3.Dot(q, u), z = Vector3.Dot(q, f);
                float hw = halfWidthPx != null && i < halfWidthPx.Length ? halfWidthPx[i] : 0f;
                float side = tanH * Room(1f - (hw + edgePx) / halfW);
                float need = Mathf.Abs(x) / side - z;
                need = Mathf.Max(need, y / top - z);
                need = Mathf.Max(need, -y / bottom - z);
                best = any ? Mathf.Max(best, need) : need;
                any = true;
            }
            return any ? best : 0f;
        }

        /// <summary>The share of the half-screen left for points once a margin is taken (never under 5 %).</summary>
        private static float Room(float share) => Mathf.Max(0.05f, share);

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
