#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>What the rules make of one of a room's materials (lane R6).</summary>
    public enum FoliageKind
    {
        None = 0,
        /// <summary>A cut card of leaves: a bush, a creeper, a broad leaf, a coral-like water plant.</summary>
        Leaf = 1,
        /// <summary>A cut, upright card of blades: a grass tuft, reeds.</summary>
        Grass = 2,
        /// <summary>A cut, two-sided, dry or brown palm leaf.</summary>
        Frond = 3,
        /// <summary>A level, uncut ground surface whose texture is mostly green: where generated grass may grow.</summary>
        Ground = 4,
        /// <summary>A cut, ragged, coloured underwater plant card (coral, anemone, kelp, sea fan).</summary>
        SeaPlant = 5,
    }

    /// <summary>What a material does and what its texture looks like: the rules' input.</summary>
    public struct FoliageMeasures
    {
        /// <summary>Alpha-tested, or blended with depth written (a surface that blends only to soften its edge).</summary>
        public bool Cut;
        public bool TwoSided, Water, UnderWater;
        /// <summary>The share of the texture the cut removes.</summary>
        public float CutShare;
        /// <summary>Kept texels next to a cut one, over the square root of the kept area: long broken edges score high.</summary>
        public float Ragged;
        /// <summary>The share of kept texels that are green (hue 70-170°), and green or yellow-green (45-170°).</summary>
        public float GreenShare, YellowGreenShare;
        /// <summary>
        /// Lane B199: ground vegetation colour shares over kept texels (s &gt; 0.18, v &gt; 0.08):
        /// <see cref="VegGreenShare"/> is true vegetation hue (56-120°, excluding 45-56° tan dirt/bronze and
        /// 120-180° cyan/aqua marble/crystal); <see cref="CyanShare"/> is aqua/cyan hue (120-180°).
        /// </summary>
        public float VegGreenShare, CyanShare;
        /// <summary>
        /// Lane B199: cracked-rock/flagstone and smooth-painted-surface discrimination from the 64x64 probe:
        /// <see cref="DarkCreviceShare"/> is kept texels sunk &gt; 0.055 below their local mean and &lt; 0.65 * meanLum;
        /// <see cref="DeepDarkShare"/> is kept texels below 0.50 * meanLum;
        /// <see cref="DarkTailRatio"/> is p10 / p50 of kept luminance;
        /// <see cref="FineGrain"/> is RMS(lum - blur3x3) over kept texels.
        /// </summary>
        public float DarkCreviceShare, DeepDarkShare, DarkTailRatio, FineGrain;
        /// <summary>
        /// Lane B295: the share of kept texels with a sand/desert colour (hue 25-56°, saturation 0.12-0.75, value
        /// &gt; 0.30): dune sand, beach sand, sun-baked sandstone. Read from the texture, so lighting and shade can't move it.
        /// </summary>
        public float SandShare;
        /// <summary>Lane B295: the kept texels' mean luminance (0..1) as stored in the texture.</summary>
        public float MeanLum;
        /// <summary>Lane B295: the area of the material's level, floor-like faces (|normal.y| &gt; 0.7), in mesh units.</summary>
        public float LevelArea;
        /// <summary>True once <see cref="FoliageRules.MeasureTexture"/> populated texture statistics.</summary>
        public bool TextureMeasured;
        /// <summary>The kept texels' mean colour's saturation (0..1) and mean sRGB channels (0..1).</summary>
        public float Saturation, MeanR, MeanG, MeanB;
        /// <summary>
        /// Share of texture luminance variance explained by horizontal rows or vertical columns (0..1).
        /// Organic soil/grass noise is low (&lt;= 0.35); made rugs, mats, striped awnings, and planks score high (&gt;= 0.45).
        /// </summary>
        public float AxisStructure;
        /// <summary>
        /// Maximum horizontal or vertical bilateral mirror correlation (0..1) of kept-texel luminance once each row's and
        /// column's mean is taken out (so a gradient or a set of stripes along one axis is not "symmetric" about the other).
        /// Organic soil/grass stays low (&lt;= 0.40); painted chevron carpets and other drawn motifs score high (&gt;= 0.54).
        /// </summary>
        public float MirrorSymmetry;
        /// <summary>
        /// Share of texture luminance variance in sharp row/column bands: the row or column profile minus its own running
        /// mean (a window of a sixteenth of the texture each side). A smooth grass-to-dirt edge or gradient has almost none
        /// (&lt;= 0.03); woven stripes, rug borders, trim and awning bands have plenty (&gt;= 0.10). Review fix (lane B100).
        /// </summary>
        public float BandShare;
        /// <summary>The area-weighted share of the material's faces that stand upright (a level normal).</summary>
        public float UprightShare;
        /// <summary>The height of the material's geometry, metres (the game's map units).</summary>
        public float Height;
        public int Triangles;
        /// <summary>The faces' area so far (twice the area, in mesh units squared): weights the upright share.</summary>
        public float Area;
    }

    /// <summary>
    /// The rules that recognise foliage in any room, from what a material does and what its texture looks like, never
    /// from a list of the game's files. <c>tools/foliage-census.py</c> applies the same thresholds offline; keep them
    /// in step.
    /// </summary>
    public static class FoliageRules
    {
        public const float MinCutShare = .15f, MinRagged = 3, MinGreenish = .35f, GrassUpright = .6f, GrassGreenish = .6f,
            GrassMaxHeight = 4.5f, FrondSaturation = .25f, SeaPlantSaturation = .18f, SeaPlantGreenish = .25f,
            GroundGreenish = .45f, GroundGreen = .15f, GroundSaturation = .35f, GroundMaxUpright = .35f,
            GroundMaxAxisStructure = .42f, GroundMaxMirrorSymmetry = .50f, GroundMinBandShare = .10f,
            GroundVegGreen = .45f, GroundMaxCyan = .25f, GroundMaxDarkCrevice = .082f,
            GroundMinDarkTailRatio = .60f, GroundMaxDeepDark = .045f, GroundMinFineGrain = .018f;

        /// <summary>Lane B295: the sand/desert colour window (hue in degrees) counted into <see cref="FoliageMeasures.SandShare"/>.</summary>
        public const float SandHueMin = 25f, SandHueMax = 56f;

        /// <summary>
        /// Lane B295: a sand surface is almost all sand-coloured (<see cref="SandMinShare"/>), bright enough to be sun-lit
        /// sand rather than dark earth or wet mud (<see cref="SandMinLum"/>), warm (<see cref="SandMinSaturation"/>), and
        /// smooth: no sunk crevices between plates (<see cref="SandMaxCrevice"/>) and no deep dark tail
        /// (<see cref="SandMinDarkTail"/>), which keeps cracked rock, flagstones and packed dirt roads out.
        /// </summary>
        public const float SandMinShare = .85f, SandMinLum = .44f, SandMinSaturation = .22f, SandMaxCrevice = .03f,
            SandMinDarkTail = .75f;

        /// <summary>
        /// Lane B100: a made floor (rug, mat, awning, carpet, marble trim) rather than grass: straight sharp bands along
        /// one axis (<see cref="FoliageMeasures.AxisStructure"/> and <see cref="FoliageMeasures.BandShare"/>), or a drawn
        /// mirror-symmetric motif (<see cref="FoliageMeasures.MirrorSymmetry"/>). A natural grass edge that only fades
        /// along one axis (Mi'ihen, the Moonflow) has a high axis share but no sharp bands, so it stays ground.
        /// </summary>
        public static bool IsMadeFloor(in FoliageMeasures m) =>
            (m.AxisStructure >= GroundMaxAxisStructure && m.BandShare >= GroundMinBandShare)
            || m.MirrorSymmetry >= GroundMaxMirrorSymmetry;

        /// <summary>
        /// Lane B199: cracked stone, mossy boulders, green flagstones, carved/ornate floor tiles, or smooth painted
        /// surfaces rather than organic grassy ground. Real grass has fine blade grain (&gt;= 0.018) and a continuous
        /// luminance distribution without a network of sunk dark crevices between brighter stone plates.
        /// </summary>
        public static bool IsCrackedOrSmoothNonGrass(in FoliageMeasures m) =>
            m.DarkCreviceShare >= GroundMaxDarkCrevice
            || (m.TextureMeasured && m.DarkTailRatio < GroundMinDarkTailRatio && m.DeepDarkShare >= GroundMaxDeepDark)
            || (m.TextureMeasured && m.FineGrain < GroundMinFineGrain);

        /// <summary>
        /// Lane B295: dune sand, beach sand and sand paths (the Oasis dunes, Besaid's beach, the Moonflow's banks), read
        /// from the texture alone, so a shaded dune slope is still sand. Moss and lichen never grow on it, and a room whose
        /// level ground is mostly sand is a desert (<see cref="Flora.FloraBiomeRules.IsDesertRoom"/>).
        /// </summary>
        public static bool IsSandSurface(in FoliageMeasures m) =>
            m.TextureMeasured && !m.Cut && !m.Water
            && m.SandShare >= SandMinShare && m.MeanLum >= SandMinLum && m.Saturation >= SandMinSaturation
            && m.DarkCreviceShare < SandMaxCrevice && m.DarkTailRatio >= SandMinDarkTail;

        public static FoliageKind Classify(in FoliageMeasures m)
        {
            if (m.Water || m.Triangles == 0) return FoliageKind.None;
            if (m.Cut && m.CutShare > MinCutShare && m.Ragged > MinRagged && m.YellowGreenShare > MinGreenish)
                return m.UprightShare > GrassUpright && m.Height < GrassMaxHeight && m.YellowGreenShare > GrassGreenish ? FoliageKind.Grass : FoliageKind.Leaf;
            if (m.Cut && m.CutShare > MinCutShare && m.Ragged > MinRagged && m.TwoSided && m.Saturation > FrondSaturation)
                return FoliageKind.Frond;
            // underwater coral, sea fans, anemones and kelp are often one-sided and pink/red/purple/cyan rather than green
            if (m.UnderWater && m.Cut && m.CutShare > MinCutShare && m.Ragged > MinRagged
                && (m.Saturation > SeaPlantSaturation || m.YellowGreenShare > SeaPlantGreenish))
                return FoliageKind.SeaPlant;
            bool vegOk = m.TextureMeasured
                ? (m.VegGreenShare >= GroundVegGreen && m.CyanShare < GroundMaxCyan)
                : (m.YellowGreenShare > GroundGreenish && m.CyanShare < GroundMaxCyan);
            if (!m.Cut && vegOk && m.GreenShare > GroundGreen
                && m.Saturation > GroundSaturation && m.UprightShare < GroundMaxUpright
                && !IsMadeFloor(m) && !IsCrackedOrSmoothNonGrass(m))
                return FoliageKind.Ground;
            return FoliageKind.None;
        }

        /// <summary>
        /// The texture's measures from a small copy of it (<paramref name="size"/> x <paramref name="size"/> texels,
        /// row by row, as stored: the game's textures are not sRGB-decoded). <paramref name="cutoff"/> is the alpha
        /// the cut keeps (0..1).
        /// </summary>
        public static void MeasureTexture(Color32[] texels, int size, float cutoff, ref FoliageMeasures m)
        {
            int n = size * size;
            if (texels.Length < n || n == 0) return;
            byte cut = (byte)Mathf.Clamp(Mathf.RoundToInt(cutoff * 255), 1, 255);
            int kept = 0, edge = 0, green = 0, yellow = 0, vegGreen = 0, cyan = 0, sand = 0;
            float r = 0, g = 0, b = 0;
            var rowSum = new float[size];
            var colSum = new float[size];
            var rowCnt = new int[size];
            var colCnt = new int[size];
            var lumMap = new float[n];
            var keptMask = new bool[n];
            float lumSum = 0f, lumSqSum = 0f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int idx = y * size + x;
                    var c = texels[idx];
                    if (c.a < cut) continue;
                    kept++;
                    float lum = .299f * c.r + .587f * c.g + .114f * c.b;
                    lumMap[idx] = lum;
                    keptMask[idx] = true;
                    lumSum += lum;
                    lumSqSum += lum * lum;
                    rowSum[y] += lum; rowCnt[y]++;
                    colSum[x] += lum; colCnt[x]++;
                    if (x + 1 < size && texels[idx + 1].a < cut || x > 0 && texels[idx - 1].a < cut
                        || y + 1 < size && texels[idx + size].a < cut || y > 0 && texels[idx - size].a < cut) edge++;
                    Color.RGBToHSV(c, out float h, out float s, out float v);
                    float hue = h * 360;
                    if (s > .18f && v > .08f)
                    {
                        if (hue >= 70 && hue < 170) green++;
                        else if (hue >= 45 && hue < 70) yellow++;
                        if (hue >= 56 && hue < 120) vegGreen++;
                        else if (hue >= 120 && hue < 180) cyan++;
                    }
                    if (hue >= SandHueMin && hue < SandHueMax && s > .12f && s < .75f && v > .30f) sand++;
                    r += c.r; g += c.g; b += c.b;
                }
            m.CutShare = 1 - kept / (float)n;
            m.Ragged = edge / Mathf.Sqrt(Mathf.Max(1, kept));
            int k = Mathf.Max(1, kept);
            m.GreenShare = green / (float)k;
            m.YellowGreenShare = (green + yellow) / (float)k;
            m.VegGreenShare = vegGreen / (float)k;
            m.CyanShare = cyan / (float)k;
            m.SandShare = sand / (float)k;
            m.TextureMeasured = true;
            m.MeanR = r / k / 255f; m.MeanG = g / k / 255f; m.MeanB = b / k / 255f;
            Color.RGBToHSV(new Color(m.MeanR, m.MeanG, m.MeanB), out _, out float sat, out _);
            m.Saturation = sat;
            float meanLum = lumSum / k;
            m.MeanLum = meanLum / 255f;
            // Lane B199: normalized luminance stats (dark crevices, dark tail ratio, fine blade grain) on the probe tile
            if (kept > 0)
            {
                float meanNorm = meanLum * (1f / 255f);
                var normLum = new float[n];
                var keptLum = new float[kept];
                int ki = 0;
                int deepDark = 0;
                float halfMean = meanNorm * .50f;
                for (int i = 0; i < n; i++)
                {
                    if (keptMask[i])
                    {
                        float nl = lumMap[i] * (1f / 255f);
                        normLum[i] = nl;
                        keptLum[ki++] = nl;
                        if (nl < halfMean) deepDark++;
                    }
                    else
                    {
                        normLum[i] = meanNorm;
                    }
                }
                FloatSort.Sort(keptLum, kept); // lane B315: the order of Array.Sort, no comparer a call
                float p10 = keptLum[Mathf.Clamp((int)(kept * .10f), 0, kept - 1)];
                float p50 = keptLum[kept / 2];
                m.DarkTailRatio = p50 > 1e-4f ? p10 / p50 : 1f;
                m.DeepDarkShare = deepDark / (float)kept;
                var blurTmp = new float[n];
                var blurFine = new float[n];
                var blurBroad = new float[n];
                int broadRad = Math.Max(1, Math.Min(3, size / 16));
                BoxBlurWrap(normLum, blurTmp, blurFine, size, 1);
                BoxBlurWrap(normLum, blurTmp, blurBroad, size, broadRad);
                double fineSq = 0;
                int crevices = 0;
                float darkCut = meanNorm * .65f;
                for (int i = 0; i < n; i++)
                {
                    if (!keptMask[i]) continue;
                    float df = normLum[i] - blurFine[i];
                    fineSq += df * df;
                    if (normLum[i] < blurBroad[i] - .055f && normLum[i] < darkCut) crevices++;
                }
                m.FineGrain = (float)Math.Sqrt(fineSq / kept);
                m.DarkCreviceShare = crevices / (float)kept;
            }
            else
            {
                m.DarkTailRatio = 1f; m.DeepDarkShare = 0f; m.FineGrain = 0f; m.DarkCreviceShare = 0f;
            }
            float totVar = lumSqSum / k - meanLum * meanLum;
            if (totVar > 1e-3f)
            {
                float rowVar = 0f, colVar = 0f;
                for (int i = 0; i < size; i++)
                {
                    if (rowCnt[i] > 0) { float d = rowSum[i] / rowCnt[i] - meanLum; rowVar += d * d * rowCnt[i]; }
                    if (colCnt[i] > 0) { float d = colSum[i] / colCnt[i] - meanLum; colVar += d * d * colCnt[i]; }
                }
                m.AxisStructure = Mathf.Clamp01(Mathf.Max(rowVar, colVar) / (k * totVar));
                // row and column profiles (a row or column with no kept texel takes the mean)
                var rowMean = new float[size];
                var colMean = new float[size];
                for (int i = 0; i < size; i++)
                {
                    rowMean[i] = rowCnt[i] > 0 ? rowSum[i] / rowCnt[i] : meanLum;
                    colMean[i] = colCnt[i] > 0 ? colSum[i] / colCnt[i] : meanLum;
                }
                int rad = Mathf.Max(1, size / 16);
                m.BandShare = Mathf.Clamp01(Mathf.Max(BandEnergy(rowMean, rowCnt, rad), BandEnergy(colMean, colCnt, rad)) / (k * totVar));
                // the mirror test on what is left once each row's and column's mean is taken out
                float resVar = 0f;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int idx = y * size + x;
                        if (!keptMask[idx]) continue;
                        float res = lumMap[idx] - rowMean[y] - colMean[x] + meanLum;
                        lumMap[idx] = res;
                        resVar += res * res;
                    }
                resVar /= k;
                m.MirrorSymmetry = 0f;
                if (resVar > .02f * totVar)
                {
                    float hCov = 0f, vCov = 0f;
                    int hN = 0, vN = 0;
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            int idx = y * size + x;
                            if (!keptMask[idx]) continue;
                            float d = lumMap[idx];
                            int hx = y * size + (size - 1 - x);
                            if (keptMask[hx]) { hCov += d * lumMap[hx]; hN++; }
                            int vy = (size - 1 - y) * size + x;
                            if (keptMask[vy]) { vCov += d * lumMap[vy]; vN++; }
                        }
                    float hCorr = hN > 0 ? hCov / (hN * resVar) : 0f;
                    float vCorr = vN > 0 ? vCov / (vN * resVar) : 0f;
                    m.MirrorSymmetry = Mathf.Clamp01(Mathf.Max(hCorr, vCorr));
                }
            }
            else { m.AxisStructure = 0f; m.MirrorSymmetry = 0f; m.BandShare = 0f; }
        }

        /// <summary>Weighted energy of a profile minus its running mean over ±<paramref name="rad"/> entries.</summary>
        private static float BandEnergy(float[] profile, int[] weight, int rad)
        {
            int n = profile.Length;
            float e = 0f;
            for (int i = 0; i < n; i++)
            {
                if (weight[i] == 0) continue;
                int a = Math.Max(0, i - rad), b = Math.Min(n - 1, i + rad);
                float s = 0f;
                for (int j = a; j <= b; j++) s += profile[j];
                float d = profile[i] - s / (b - a + 1);
                e += d * d * weight[i];
            }
            return e;
        }

        /// <summary>Separable wrapping box blur over ±<paramref name="rad"/> texels (for dark-crevice and grain measures).</summary>
        private static void BoxBlurWrap(float[] src, float[] tmp, float[] dst, int size, int rad)
        {
            float invW = 1f / (2 * rad + 1);
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float s = 0f;
                    for (int k = -rad; k <= rad; k++) s += src[row + (x + k + size) % size];
                    tmp[row + x] = s * invW;
                }
            }
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float s = 0f;
                    for (int k = -rad; k <= rad; k++) s += tmp[((y + k + size) % size) * size + x];
                    dst[row + x] = s * invW;
                }
            }
        }

        /// <summary>The upright share, the height and the triangle count of a set of triangles (any space; y is up).</summary>
        public static void MeasureShape(IReadOnlyList<Vector3> positions, IReadOnlyList<int> indices, float scale, ref FoliageMeasures m)
        {
            double upright = 0, area = 0;
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                var a = positions[indices[t]]; var b = positions[indices[t + 1]]; var c = positions[indices[t + 2]];
                var n = Vector3.Cross(b - a, c - a);
                float s = n.magnitude;
                if (s <= 0) continue;
                m.Triangles++;
                area += s;
                upright += s * (1 - Mathf.Abs(n.y) / s);
                if (Mathf.Abs(n.y) > .7f * s) m.LevelArea += s * .5f;
                lo = Mathf.Min(lo, Mathf.Min(a.y, Mathf.Min(b.y, c.y)));
                hi = Mathf.Max(hi, Mathf.Max(a.y, Mathf.Max(b.y, c.y)));
            }
            if (area > 0)
            {
                // a material over several meshes: the shares are area-weighted over all of them
                float before = m.UprightShare * m.Area;
                m.Area += (float)area;
                m.UprightShare = (before + (float)upright) / m.Area;
                m.Height = Mathf.Max(m.Height, (hi - lo) * scale);
            }
        }

        // ---- motion weights -----------------------------------------------------------------------------------------

        /// <summary>Extracts the <see cref="FoliageKind"/> packed in <c>TEXCOORD7.w</c>.</summary>
        public static FoliageKind KindOf(Vector4 weight) => (FoliageKind)Mathf.FloorToInt(weight.w + 1e-4f);

        /// <summary>Extracts the plant stiffness (0 small grass .. 0.98 tall tree) packed in <c>TEXCOORD7.w</c>.</summary>
        public static float StiffnessOf(Vector4 weight) => Mathf.Clamp01(weight.w - Mathf.Floor(weight.w));

        /// <summary>
        /// Per vertex: x the bend weight (0 at the plant's anchor .. 1 at its free end), y a seed per plant (0..1), z the
        /// sway amplitude at weight 1 in world units, w packed <c>(int)kind + stiffness</c> (stiffness 0.01 for small
        /// fast-fluttering grass up to 0.96 for tall slow-swaying trees). A plant is a welded island of triangles. An
        /// island taller than 0.3 of its width is anchored at its lowest point (a tuft, a bush, a tree); a flat one
        /// (a palm frond, a lily pad) at its middle. <paramref name="scale"/> is world units per mesh unit.
        /// </summary>
        /// <summary>One welded plant island in world space, used by lane R9's fuller bushes and fallen leaves.</summary>
        public struct PlantIsland
        {
            public Vector3 Anchor, Middle;
            public float WidthWorld, HeightWorld, Seed;
            public int Triangles;
            public FoliageKind Kind;
            public bool UnderWater;
            public Vector4 Colour;
        }

        public static int Weights(IReadOnlyList<Vector3> positions, IReadOnlyList<int> indices, FoliageKind kind, float scale, Vector4[] into)
            => Weights(positions, indices, kind, scale, into, null, Matrix4x4.identity, null, Vector4.one, null, default);

        public static int Weights(IReadOnlyList<Vector3> positions, IReadOnlyList<int> indices, FoliageKind kind, float scale, Vector4[] into,
            List<PlantIsland>? outIslands, Matrix4x4 localToWorld, IReadOnlyList<Color>? vertexColours, Vector4 texMeanColour,
            float? waterLevel, Rect waterArea)
        {
            int count = positions.Count;
            var parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            // the game splits a plant's vertices at UV seams: weld by position (a millimetre)
            var welded = new Dictionary<(int, int, int), int>();
            var used = new bool[count];
            for (int t = 0; t < indices.Count; t++) used[indices[t]] = true;
            for (int i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                var p = positions[i];
                var key = (Mathf.RoundToInt(p.x * 1000), Mathf.RoundToInt(p.y * 1000), Mathf.RoundToInt(p.z * 1000));
                if (welded.TryGetValue(key, out int other)) Join(i, other); else welded.Add(key, i);
            }
            for (int t = 0; t + 2 < indices.Count; t += 3) { Join(indices[t], indices[t + 1]); Join(indices[t + 1], indices[t + 2]); }
            var islands = new Dictionary<int, Island>();
            bool hasVc = vertexColours != null && vertexColours.Count == count;
            for (int i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                int root = Find(i);
                islands.TryGetValue(root, out var s);
                s.Add(positions[i], hasVc ? vertexColours![i] : Color.white);
                islands[root] = s;
            }
            if (outIslands != null)
            {
                var triCounts = new Dictionary<int, int>();
                for (int t = 0; t + 2 < indices.Count; t += 3)
                {
                    int root = Find(indices[t]);
                    triCounts[root] = triCounts.TryGetValue(root, out int n) ? n + 1 : 1;
                }
                foreach (var kv in islands)
                {
                    var s = kv.Value;
                    var mid = s.Middle;
                    var anchorLocal = new Vector3(mid.x, s.Min.y, mid.z);
                    var anchorWorld = localToWorld.MultiplyPoint3x4(anchorLocal);
                    var midWorld = localToWorld.MultiplyPoint3x4(mid);
                    float hW = (s.Max.y - s.Min.y) * scale;
                    float wW = Mathf.Max(s.Max.x - s.Min.x, s.Max.z - s.Min.z) * scale;
                    float seed = IslandSeed(mid);
                    var vc = s.MeanColour;
                    var col = new Vector4(vc.r * texMeanColour.x, vc.g * texMeanColour.y, vc.b * texMeanColour.z, 1f);
                    bool uw = waterLevel is { } wl && midWorld.y < wl - 2f && waterArea.Contains(new Vector2(midWorld.x, midWorld.z));
                    outIslands.Add(new PlantIsland
                    {
                        Anchor = anchorWorld, Middle = midWorld, WidthWorld = wW, HeightWorld = hW, Seed = seed,
                        Triangles = triCounts.TryGetValue(kv.Key, out int tc) ? tc : 0,
                        Kind = kind, UnderWater = uw, Colour = col,
                    });
                }
            }
            // lane B578: a sea plant keeps the current; only plants at the surface take the still-water profile
            var still = kind != FoliageKind.SeaPlant && waterLevel.HasValue && waterArea.width > 0f && waterArea.height > 0f
                ? new Dictionary<int, bool>() : null;
            int stillIslands = 0;
            for (int i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                var s = islands[Find(i)];
                var p = positions[i];
                float height = s.Max.y - s.Min.y;
                float width = Mathf.Max(s.Max.x - s.Min.x, s.Max.z - s.Min.z);
                float w;
                if (height >= .3f * width && height > 1e-4f)
                    w = Mathf.Clamp01((p.y - s.Min.y) / height);
                else
                {
                    var mid = s.Middle;
                    w = Mathf.Clamp01(new Vector2(p.x - mid.x, p.z - mid.z).magnitude / Mathf.Max(width * .5f, 1e-4f));
                }
                // a bent end moves further than the middle of a stem
                w = Mathf.Pow(w, 1.5f);
                float sizeWorld = Mathf.Max(height, width) * scale;
                float sizeMetres = sizeWorld * .1f;
                // Step 2: wind matches plant size and class — small grass flutters briskly with lively bend;
                // medium bushes sway gently; tall trees and palms sway slowly with small crown amplitude.
                float amplitude, stiffness;
                switch (kind)
                {
                    case FoliageKind.Grass:
                        stiffness = Mathf.Clamp(sizeMetres * .06f, .02f, .24f);
                        amplitude = Mathf.Clamp(sizeWorld * .13f, .35f, 1.85f);
                        break;
                    case FoliageKind.Frond:
                        stiffness = Mathf.Clamp(.58f + sizeMetres * .035f, .58f, .92f);
                        amplitude = Mathf.Clamp(.40f + Mathf.Sqrt(Mathf.Max(0, sizeMetres)) * .22f, .40f, 1.25f);
                        break;
                    case FoliageKind.SeaPlant:
                        stiffness = Mathf.Clamp(.12f + sizeMetres * .08f, .12f, .60f);
                        amplitude = Mathf.Clamp(sizeWorld * .085f, .30f, 2.20f);
                        break;
                    default: // Leaf: ranges from small ferns/bushes (< 3.5 m) to tall trees (5..25 m)
                        if (sizeMetres < 3.5f)
                        {
                            stiffness = Mathf.Lerp(.14f, .48f, sizeMetres / 3.5f);
                            amplitude = Mathf.Clamp(sizeWorld * .055f, .25f, 1.25f);
                        }
                        else
                        {
                            float tall = Mathf.Clamp01((sizeMetres - 3.5f) / 11.5f);
                            stiffness = Mathf.Lerp(.52f, .96f, tall);
                            amplitude = Mathf.Clamp(.55f + Mathf.Sqrt(sizeMetres - 3.5f) * .18f, .55f, 1.15f);
                        }
                        break;
                }
                // lane B578: a plant floating on or standing in still water (lilies, reeds) sways slowly and little
                if (still != null)
                {
                    int root = Find(i);
                    if (!still.TryGetValue(root, out bool calm))
                    {
                        var mid = s.Middle;
                        var lowWorld = localToWorld.MultiplyPoint3x4(new Vector3(mid.x, s.Min.y, mid.z));
                        var highWorld = localToWorld.MultiplyPoint3x4(new Vector3(mid.x, s.Max.y, mid.z));
                        calm = IsStillWaterPlant(lowWorld.y, highWorld.y, new Vector2(lowWorld.x, lowWorld.z), waterLevel, waterArea);
                        still[root] = calm;
                        if (calm) stillIslands++;
                    }
                    if (calm) StillWaterProfile(ref stiffness, ref amplitude);
                }
                var c = s.Middle;
                float seed = IslandSeed(c);
                into[i] = new Vector4(w, seed, amplitude, (float)(int)kind + Mathf.Clamp(stiffness, .01f, .98f));
            }
            return stillIslands;
        }

        /// <summary>
        /// Lane B578: how far (world units) below the water's level a plant's foot may be and still stand in the water (a
        /// reed in the shallows, a blossom on its stem); a plant whose top stays deeper than <see cref="StillWaterDepth"/>
        /// under the surface is a seabed plant and keeps the current's sway.
        /// </summary>
        public const float StillWaterBand = 15f;

        /// <summary>
        /// Lane B578 (review): the most a still-water plant's foot may sit above the water's level (world units, 0.5 m): a
        /// lily pad lies in the surface; a tuft on the shore above the water is not a still-water plant.
        /// </summary>
        public const float StillWaterReach = 5f;

        /// <summary>
        /// Lane B578 (re-review): the most a still-water plant's top may stay under the water's level (world units, 1 m). The
        /// Moonflow's pads lie in a sunken surface sheet 0.1-0.7 m under the drawn level (genk01: pads to -2.9 m under a
        /// -2.2 m level); a plant whose top stays deeper is a seabed plant and keeps the current's sway.
        /// </summary>
        public const float StillWaterDepth = 10f;

        /// <summary>Lane B578: the stiffness a still-water plant takes at least (slow, tree-like sway, no grass flutter).</summary>
        public const float StillWaterStiffness = .82f;

        /// <summary>Lane B578: the share of its sway a still-water plant keeps (both the air's and the current's).</summary>
        public const float StillWaterAmplitude = .35f;

        /// <summary>
        /// Lane B578: the tallest plant (world units, 2.5 m) the still-water profile takes: lilies, reeds and water
        /// flowers; a palm or a tree on a bank inside the water's extent keeps the wind.
        /// </summary>
        public const float StillWaterMaxHeight = 25f;

        /// <summary>
        /// Lane B578: whether a plant floats on or stands in a room's level water: its foot at most
        /// <see cref="StillWaterReach"/> above the water's level and at most three <see cref="StillWaterBand"/>s below it,
        /// its top at most <see cref="StillWaterDepth"/> under the surface or above it (not a seabed plant), its foot inside the
        /// water's extent and no taller than <see cref="StillWaterMaxHeight"/>. Every room with
        /// level water, not only the Moonflow.
        /// </summary>
        public static bool IsStillWaterPlant(float footY, float topY, Vector2 xz, float? waterLevel, Rect waterArea)
        {
            if (waterLevel is not { } wl || waterArea.width <= 0f || waterArea.height <= 0f) return false;
            if (!waterArea.Contains(xz) || topY - footY > StillWaterMaxHeight) return false;
            return footY <= wl + StillWaterReach && footY >= wl - 3f * StillWaterBand && topY >= wl - StillWaterDepth;
        }

        /// <summary>
        /// Lane B578: a still-water plant's sway: stiff enough for the slow tree-like sway (no fast grass flutter in the
        /// wind) and a third of the amplitude, which calms the current's swell under the surface as much as the wind above.
        /// </summary>
        public static void StillWaterProfile(ref float stiffness, ref float amplitude)
        {
            stiffness = Mathf.Max(stiffness, StillWaterStiffness);
            amplitude *= StillWaterAmplitude;
        }

        private static float IslandSeed(Vector3 p)
        {
            unchecked
            {
                uint h = Mix32((uint)Mathf.RoundToInt(p.x * 16f));
                h = Mix32(h + (uint)Mathf.RoundToInt(p.y * 16f) * 0x9E3779B9u);
                h = Mix32(h + (uint)Mathf.RoundToInt(p.z * 16f) * 0x85EBCA6Bu);
                return (h >> 8) * (1f / 16777216f);
            }
        }

        private static uint Mix32(uint x)
        {
            unchecked
            {
                x ^= x >> 16; x *= 0x7feb352du;
                x ^= x >> 15; x *= 0x846ca68bu;
                x ^= x >> 16;
                return x;
            }
        }

        private struct Island
        {
            public Vector3 Min, Max, Sum;
            public Vector3 ColSum;
            public int Count;
            public Vector3 Middle => Count > 0 ? Sum / Count : Vector3.zero;
            public Color MeanColour => Count > 0 ? new Color(ColSum.x / Count, ColSum.y / Count, ColSum.z / Count, 1f) : Color.white;
            public void Add(Vector3 p, Color c)
            {
                if (Count == 0) { Min = Max = p; }
                else { Min = Vector3.Min(Min, p); Max = Vector3.Max(Max, p); }
                Sum += p; ColSum += new Vector3(c.r, c.g, c.b); Count++;
            }
        }
    }
}
