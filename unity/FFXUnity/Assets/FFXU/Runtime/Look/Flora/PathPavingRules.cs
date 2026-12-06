#nullable enable
// FFXU (lane R12, kilika-woods): generative classifier for paved and overgrown pathways.
// Picks stone paving and overgrown woodland paths from their geometry (level, opaque, touching the walk mesh)
// and texture statistics (isotropic block/crevice structure, non-wood, non-sand, non-wall) — never from
// hardcoded game texture IDs or paths.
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
