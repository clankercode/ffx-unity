#nullable enable
// FFXU (lane R12, kilika-woods): generative classifier for paved and overgrown pathways.
// Picks stone paving and overgrown woodland paths from their geometry (level, opaque, touching the walk mesh)
// and texture statistics (isotropic block/crevice structure, non-wood, non-sand, non-wall) — never from
// hardcoded game texture IDs or paths.
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>What the path detail rules make of an opaque floor material.</summary>
    public enum PathKind
    {
        None = 0,
        /// <summary>Stone paving, cobblestones, temple flagstones, or overgrown stone pathways.</summary>
        PavedStone = 1,
        /// <summary>Overgrown woodland trails with roots/soil and mossy borders.</summary>
        OvergrownPath = 2,
    }

    /// <summary>Texture statistics extracted from the 64x64 probe used to distinguish stone paths from wood, walls, sand and uniform grass.</summary>
    public struct PathTextureMeasures
    {
        /// <summary>Mean luminance gradient magnitude (|dx| + |dy|) / 2.</summary>
        public float EdgeEnergy;
        /// <summary>Ratio max(Gx, Gy) / min(Gx, Gy): parallel wood planks and boardwalks score >= 1.75; stone paving scores ~1.0-1.4.</summary>
        public float Anisotropy;
        /// <summary>Share of texels significantly darker than their 5x5 local mean (mortar joints &amp; cracks).</summary>
        public float ValleyShare;
        /// <summary>Share of texels significantly brighter than their 5x5 local mean (raised stone tops).</summary>
        public float RidgeShare;
        /// <summary>Share of texels with low-to-moderate saturation stone tones (excluding warm wood/sand).</summary>
        public float StoneNeutralShare;
        /// <summary>Share of texels with warm brown/tan wood, thatch or beach-sand hues.</summary>
        public float WarmWoodShare;
        /// <summary>Share of texels with green/moss hues.</summary>
        public float GreenShare;
        /// <summary>Share of texels with sky/water blue hues.</summary>
        public float BlueShare;
        /// <summary>Mean luminance (0..1).</summary>
        public float MeanLum;
    }

    /// <summary>
    /// Generative path and paving classifier. Shared by <see cref="FloraPathDetail"/> and EditMode tests.
    /// </summary>
    public static class PathPavingRules
    {
        public const float MaxUpright = .44f;
        public const float MaxHeightWorld = 350f;
        public const float MinWalkShare = .20f;
        /// <summary>
        /// Level area (m²) that must lie on the walk mesh: a share alone let small props through (review: the top of a
        /// clay pot in Besaid's hut bsvr02 was "paving", a few level triangles all within reach of the floor).
        /// </summary>
        public const float MinWalkAreaM2 = 4f;
        public const float MaxAnisotropy = 1.55f;
        public const float MaxWarmWood = .45f;
        public const float MaxBlue = .25f;

        /// <summary>Lane B113: ceiling height window above the walk mesh (world units; 10 units = 1 m).</summary>
        public const float MinCeilingAboveFloor = 22f;
        public const float MaxCeilingAboveFloor = 450f;
        public const float CeilingCellSize = 20f;
        public const float MinCeilingNormalY = .50f;

        /// <summary>
        /// Lane B113: base normal-map scale ceilings well below R12's 1.45 / 0.95. Per-material scales drop further
        /// with texture uniformity and indoor ceiling coverage.
        /// </summary>
        public const float MaxPavedNormalScale = .85f;
        public const float MaxOvergrownNormalScale = .62f;

        /// <summary>
        /// Lane B126: <see cref="ComputeIndoorFactor"/> threshold at or above which joint plants drop to zero.
        /// Rooms below this threshold taper linearly from 1 (open outdoors) down to 0.
        /// </summary>
        public const float MaxJointPlantIndoorFactor = .85f;

        /// <summary>
        /// Computes how enclosed/indoor a room is (0 = open outdoors, 1 = enclosed indoors) purely from geometry:
        /// whether the room has sky meshes (<see cref="SkyToggle"/>) and the fraction of its walk-mesh cells covered
        /// by opaque overhead ceilings (<paramref name="ceilingCoverage"/> in 0..1). No room lists.
        /// </summary>
        public static float ComputeIndoorFactor(bool hasSky, float ceilingCoverage)
        {
            float c = Mathf.Clamp01(ceilingCoverage);
            return hasSky ? SmoothStep(.75f, .92f, c) : SmoothStep(.25f, .65f, c);
        }

        /// <summary>
        /// Lane B126: room-level density multiplier (0..1) for <see cref="FloraJointPlants"/> (tufts, moss cushions
        /// and crevice ferns in paving joints), derived purely from facts the foliage worker already computes:
        /// non-natural rooms (towns, boardwalks, ships, lobbies, temples: <paramref name="naturalRoom"/> == false)
        /// and enclosed indoor rooms (<paramref name="indoorFactor"/> &gt;= <see cref="MaxJointPlantIndoorFactor"/>)
        /// get 0; open natural rooms (<paramref name="indoorFactor"/> == 0) stay at 1.0 unchanged; partly enclosed
        /// natural rooms taper smoothly down toward 0. No room lists.
        /// </summary>
        public static float ComputeJointPlantDensityScale(bool naturalRoom, float indoorFactor)
        {
            if (!naturalRoom) return 0f;
            float ind = Mathf.Clamp01(indoorFactor);
            if (ind >= MaxJointPlantIndoorFactor) return 0f;
            return Mathf.Clamp01(1f - ind / MaxJointPlantIndoorFactor);
        }

        /// <summary>
        /// Computes the per-material <c>_PathReliefScale</c> vector (normal scale, parallax UV scale, crevice AO,
        /// specular sheen) from the texture's real structural relief (<see cref="PathReliefMap"/>) and the room's
        /// geometric <paramref name="indoorFactor"/> (0..1).
        /// Smooth uniform tiles drop smoothly toward near-flat; tiled grids and embossed logos keep crisp relief at
        /// their edges; indoors gets attenuated unless the surface is genuinely rough stone.
        /// </summary>
        public static Vector4 ComputeReliefScale(PathKind kind, PathReliefMap? relief, float indoorFactor)
        {
            if (kind == PathKind.None) return Vector4.zero;
            float ind = Mathf.Clamp01(indoorFactor);
            float meanMag = relief != null ? relief.MeanNormalMag : .08f;
            float peakMag = relief != null ? relief.PeakNormalMag : .20f;
            float roughStone = relief != null ? relief.RoughStoneFactor : 0f;

            // Structural relief energy: captures both broad rough stonework (meanMag) and isolated joints/embossed
            // motifs on otherwise smooth tiles (peakMag), falling smoothly toward 0.20 on featureless smooth tiles.
            float structSignal = Mathf.Max(peakMag * .75f, meanMag * 2.2f);
            float structFactor = Mathf.Clamp(.20f + .80f * Mathf.Clamp01((structSignal - .05f) / .35f), .20f, 1f);

            // Indoors (no sky, ceiling over the walk mesh) reduces relief on made/smooth floors while preserving
            // rough stone surfaces (caverns, rough masonry).
            float indoorMult = 1f - ind * (1f - roughStone) * .42f;
            float indoorAoMult = 1f - ind * (1f - roughStone) * .30f;
            float indoorSpecMult = 1f - ind * (1f - roughStone) * .50f;

            if (kind == PathKind.PavedStone)
            {
                return new Vector4(
                    MaxPavedNormalScale * structFactor * indoorMult,
                    .0055f * structFactor * indoorMult,
                    .16f * structFactor * indoorAoMult,
                    .05f * structFactor * indoorSpecMult);
            }
            return new Vector4(
                MaxOvergrownNormalScale * structFactor * indoorMult,
                .0038f * structFactor * indoorMult,
                .12f * structFactor * indoorAoMult,
                .02f * structFactor * indoorSpecMult);
        }

        /// <summary>
        /// Accumulates opaque overhead ceiling triangles onto a 2 m walk-mesh XZ grid to measure what fraction of
        /// walkable cells lie beneath a solid ceiling (between 2.2 m and 45 m above the floor). Pure geometry.
        /// </summary>
        internal static Dictionary<(int, int), float> BuildWalkCellMap(Vector3[] walkFloorVertices)
        {
            var cells = new Dictionary<(int, int), float>();
            if (walkFloorVertices == null || walkFloorVertices.Length == 0) return cells;
            float invCell = 1f / CeilingCellSize;
            for (int i = 0; i < walkFloorVertices.Length; i++)
            {
                var p = walkFloorVertices[i];
                var key = (Mathf.FloorToInt(p.x * invCell), Mathf.FloorToInt(p.z * invCell));
                if (!cells.TryGetValue(key, out float prev) || p.y < prev)
                    cells[key] = p.y;
            }
            return cells;
        }

        /// <summary>
        /// Marks walk-mesh cells in <paramref name="walkCells"/> that lie directly underneath horizontal opaque
        /// triangles of a non-sky room submesh, adding covered keys into <paramref name="covered"/>.
        /// </summary>
        internal static void MarkCeilingTriangles(Vector3[] vertices, int[] triangles, Matrix4x4 toWorld,
            Dictionary<(int, int), float> walkCells, HashSet<(int, int)> covered)
        {
            if (walkCells.Count == 0 || covered.Count >= walkCells.Count || vertices == null || triangles == null) return;
            float invCell = 1f / CeilingCellSize;
            float edgeMargin = CeilingCellSize * .10f; // 2 world units (0.2 m) scale-invariant hairline tolerance
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (covered.Count >= walkCells.Count) return;
                var va = toWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                var vb = toWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                var vc = toWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);
                var cross = Vector3.Cross(vb - va, vc - va);
                float mag = cross.magnitude;
                if (mag < 1e-4f || Mathf.Abs(cross.y) / mag < MinCeilingNormalY) continue;

                float minY = Mathf.Min(va.y, Mathf.Min(vb.y, vc.y));
                float maxY = Mathf.Max(va.y, Mathf.Max(vb.y, vc.y));
                float minX = Mathf.Min(va.x, Mathf.Min(vb.x, vc.x));
                float maxX = Mathf.Max(va.x, Mathf.Max(vb.x, vc.x));
                float minZ = Mathf.Min(va.z, Mathf.Min(vb.z, vc.z));
                float maxZ = Mathf.Max(va.z, Mathf.Max(vb.z, vc.z));
                int x0 = Mathf.FloorToInt(minX * invCell);
                int x1 = Mathf.FloorToInt(maxX * invCell);
                int z0 = Mathf.FloorToInt(minZ * invCell);
                int z1 = Mathf.FloorToInt(maxZ * invCell);

                // Small triangle: test centroid cell directly (fast path)
                if (x0 == x1 && z0 == z1)
                {
                    var key = (x0, z0);
                    float avgY = (va.y + vb.y + vc.y) * (1f / 3f);
                    if (!covered.Contains(key) && walkCells.TryGetValue(key, out float fy)
                        && avgY >= fy + MinCeilingAboveFloor && avgY <= fy + MaxCeilingAboveFloor)
                        covered.Add(key);
                    continue;
                }

                // Exact 2D XZ point-in-triangle check with edge-length-scaled tolerance and plane height Y(px, pz)
                float e0x = vb.x - va.x, e0z = vb.z - va.z;
                float e1x = vc.x - vb.x, e1z = vc.z - vb.z;
                float e2x = va.x - vc.x, e2z = va.z - vc.z;
                float area2 = e0x * (vc.z - va.z) - e0z * (vc.x - va.x);
                if (Mathf.Abs(area2) < 1e-3f) continue;
                float sign = area2 > 0f ? 1f : -1f;
                float tol0 = -Mathf.Sqrt(e0x * e0x + e0z * e0z) * edgeMargin;
                float tol1 = -Mathf.Sqrt(e1x * e1x + e1z * e1z) * edgeMargin;
                float tol2 = -Mathf.Sqrt(e2x * e2x + e2z * e2z) * edgeMargin;
                float invCy = 1f / cross.y;

                long bboxCells = (long)(x1 - x0 + 1) * (z1 - z0 + 1);
                if (bboxCells <= walkCells.Count)
                {
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        float px = (cx + .5f) * CeilingCellSize;
                        for (int cz = z0; cz <= z1; cz++)
                        {
                            var key = (cx, cz);
                            if (covered.Contains(key) || !walkCells.TryGetValue(key, out float fy)) continue;
                            float pz = (cz + .5f) * CeilingCellSize;
                            if ((e0x * (pz - va.z) - e0z * (px - va.x)) * sign < tol0) continue;
                            if ((e1x * (pz - vb.z) - e1z * (px - vb.x)) * sign < tol1) continue;
                            if ((e2x * (pz - vc.z) - e2z * (px - vc.x)) * sign < tol2) continue;
                            float triY = Mathf.Clamp(va.y - (cross.x * (px - va.x) + cross.z * (pz - va.z)) * invCy, minY, maxY);
                            if (triY >= fy + MinCeilingAboveFloor && triY <= fy + MaxCeilingAboveFloor)
                                covered.Add(key);
                        }
                    }
                }
                else
                {
                    // Large ceiling slab: iterate walk cells directly so wide/off-center roofs never truncate coverage
                    foreach (var kv in walkCells)
                    {
                        var key = kv.Key;
                        int cx = key.Item1, cz = key.Item2;
                        if (cx < x0 || cx > x1 || cz < z0 || cz > z1 || covered.Contains(key)) continue;
                        float px = (cx + .5f) * CeilingCellSize;
                        float pz = (cz + .5f) * CeilingCellSize;
                        if ((e0x * (pz - va.z) - e0z * (px - va.x)) * sign < tol0) continue;
                        if ((e1x * (pz - vb.z) - e1z * (px - vb.x)) * sign < tol1) continue;
                        if ((e2x * (pz - vc.z) - e2z * (px - vc.x)) * sign < tol2) continue;
                        float triY = Mathf.Clamp(va.y - (cross.x * (px - va.x) + cross.z * (pz - va.z)) * invCy, minY, maxY);
                        float fy = kv.Value;
                        if (triY >= fy + MinCeilingAboveFloor && triY <= fy + MaxCeilingAboveFloor)
                            covered.Add(key);
                    }
                }
            }
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(e1 - e0, 1e-6f));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Measures stone/joint/wood/moss texture properties from a square RGBA32 probe.</summary>
        public static PathTextureMeasures MeasureTexture(Color32[] texels, int size)
        {
            var m = new PathTextureMeasures();
            int n = size * size;
            if (texels == null || texels.Length < n || size < 8) return m;

            var lum = new float[n];
            double lumSum = 0;
            for (int i = 0; i < n; i++)
            {
                var c = texels[i];
                float l = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) * (1f / 255f);
                lum[i] = l;
                lumSum += l;
            }
            m.MeanLum = (float)(lumSum / n);

            double gxSum = 0, gySum = 0;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                int row = y * size;
                int rowM = ym * size;
                int rowP = yp * size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    gxSum += Mathf.Abs(lum[row + xp] - lum[row + xm]);
                    gySum += Mathf.Abs(lum[rowP + x] - lum[rowM + x]);
                }
            }
            double gMax = gxSum > gySum ? gxSum : gySum;
            double gMin = gxSum < gySum ? gxSum : gySum;
            m.Anisotropy = (float)(gMax / System.Math.Max(gMin, 1e-5));
            m.EdgeEnergy = (float)((gxSum + gySum) / (2.0 * n));

            // Separable 5x5 local mean for crevice/stone contrast
            var tmp = new float[n];
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float s = 0f;
                    for (int k = -2; k <= 2; k++)
                        s += lum[row + (x + k + size) % size];
                    tmp[row + x] = s * .2f;
                }
            }
            int valleys = 0, ridges = 0, stone = 0, warmWood = 0, green = 0, blue = 0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float mean5 = 0f;
                    for (int k = -2; k <= 2; k++)
                        mean5 += tmp[((y + k + size) % size) * size + x];
                    mean5 *= .2f;
                    int idx = y * size + x;
                    float diff = lum[idx] - mean5;
                    if (diff < -.055f) valleys++;
                    else if (diff > .045f) ridges++;

                    Color.RGBToHSV(texels[idx], out float h, out float s, out float v);
                    float hue = h * 360f;
                    if (s > .18f && v > .08f && hue >= 60f && hue < 170f) green++;
                    if (s > .25f && hue >= 180f && hue <= 260f) blue++;
                    bool isWarm = s > .25f && hue >= 16f && hue <= 48f && v > .18f;
                    if (isWarm) warmWood++;
                    else if (s < .32f && v > .16f && v < .85f) stone++;
                }
            }
            float invN = 1f / n;
            m.ValleyShare = valleys * invN;
            m.RidgeShare = ridges * invN;
            m.StoneNeutralShare = stone * invN;
            m.WarmWoodShare = warmWood * invN;
            m.GreenShare = green * invN;
            m.BlueShare = blue * invN;
            return m;
        }

        /// <summary>
        /// Classifies a material as <see cref="PathKind.PavedStone"/>, <see cref="PathKind.OvergrownPath"/>, or
        /// <see cref="PathKind.None"/>. Pass <paramref name="onWalkShare"/> in 0..1 when walk-mesh contact has been
        /// measured, or a negative value when no walk mesh exists in the room; <paramref name="onWalkAreaM2"/> is the level
        /// area on the walk mesh in m² (negative when not measured).
        /// </summary>
        public static PathKind Classify(in FoliageMeasures fm, in PathTextureMeasures pm, bool opaqueDepth, bool emissive,
            float heightWorld, float onWalkShare = 1f, float onWalkAreaM2 = -1f)
        {
            if (fm.Water || fm.Cut || fm.Triangles < 10) return PathKind.None;
            if (!opaqueDepth || emissive) return PathKind.None;
            if (heightWorld > MaxHeightWorld) return PathKind.None;
            // Exclude walls, cliffs, tree trunks and steep vertical trim
            if (fm.UprightShare >= MaxUpright) return PathKind.None;
            // Require contact with the walkable floor when walk geometry is known: a share of the level faces and enough
            // area to walk on (a prop's top is never a path)
            if (onWalkShare >= 0f && onWalkShare < MinWalkShare) return PathKind.None;
            if (onWalkShare >= 0f && onWalkAreaM2 >= 0f && onWalkAreaM2 < MinWalkAreaM2) return PathKind.None;
            // Exclude wooden bridges/boardwalks/planks (high directional anisotropy or dominant warm wood/sand) and sky/water
            if (pm.Anisotropy >= MaxAnisotropy || pm.WarmWoodShare > MaxWarmWood || pm.BlueShare >= MaxBlue)
                return PathKind.None;

            // 1. Stone paving / flagstones / overgrown stone walkways
            if (pm.StoneNeutralShare >= .22f && pm.GreenShare < .82f && pm.EdgeEnergy >= .028f)
            {
                bool strongBlocks = pm.ValleyShare >= .04f && pm.RidgeShare >= .06f;
                bool crackedDarkStone = pm.StoneNeutralShare >= .80f && pm.MeanLum < .48f && pm.RidgeShare >= .03f;
                if (strongBlocks || crackedDarkStone) return PathKind.PavedStone;
            }

            // 2. Overgrown root/earth woodland trails (level, textured, mixed earth & moss/grass, never wood or flat grass)
            if (fm.UprightShare < .25f && pm.Anisotropy < 1.30f && pm.EdgeEnergy >= .048f
                && pm.ValleyShare >= .09f && pm.RidgeShare >= .12f
                && pm.GreenShare >= .20f && pm.GreenShare <= .78f && pm.WarmWoodShare < .22f)
            {
                return PathKind.OvergrownPath;
            }

            return PathKind.None;
        }
    }
}
