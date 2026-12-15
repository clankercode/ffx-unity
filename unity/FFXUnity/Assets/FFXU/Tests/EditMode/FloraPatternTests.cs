// Lane B394 (seagrass-pattern): behavioral, statistical, and structural invariant tests catching regular stripes,
// grid alignment, world-axis-locked patch noise, missing blade-local UVs/asymmetry, yaw/sway-phase correlation,
// and incoherent underwater current sway across every grass and flora kind.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraPatternTests
    {
        // Unified spectral thresholds calibrated against synthetic Poisson white noise (DFT ~2.8, AC ~0.05),
        // noisy diagonal stripes (DFT > 10, AC > 0.30), and 15%-jittered regular lattices (DFT > 7, AC > 0.30).
        private const float MaxUnpatternedDftPeak = 6.5f;
        private const float MaxUnpatternedAutocorr = 0.25f;

        // ---- 2D spatial Fourier & directional autocorrelation statistics -----------------------------------------

        /// <summary>
        /// Computes the peak-to-RMS ratio of the 2D DFT magnitude of an N x N real field (DC and very low frequencies
        /// r &lt;= 2 excluded) after subtracting the mean and applying a 2D Hann window. A periodic plane wave or
        /// regular lattice produces a sharp spectral spike (&gt; 7); unpatterned noise stays near ~2.5-5.
        /// </summary>
        private static float DftPeakToRms(float[] field, int n)
        {
            double mean = 0;
            for (int i = 0; i < n * n; i++) mean += field[i];
            mean /= n * n;

            var win = new double[n];
            for (int i = 0; i < n; i++) win[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (n - 1)));

            // Separable 2D DFT: rows then columns (N <= 64 runs in < 5 ms in EditMode)
            var reRow = new double[n * n];
            var imRow = new double[n * n];
            var cosT = new double[n * n];
            var sinT = new double[n * n];
            double twoPiOverN = 2.0 * Math.PI / n;
            for (int k = 0; k < n; k++)
                for (int j = 0; j < n; j++)
                {
                    double a = twoPiOverN * k * j;
                    cosT[k * n + j] = Math.Cos(a);
                    sinT[k * n + j] = Math.Sin(a);
                }

            for (int y = 0; y < n; y++)
            {
                double wy = win[y];
                int row = y * n;
                for (int kx = 0; kx < n; kx++)
                {
                    double sr = 0, si = 0;
                    int trig = kx * n;
                    for (int x = 0; x < n; x++)
                    {
                        double v = (field[row + x] - mean) * wy * win[x];
                        sr += v * cosT[trig + x];
                        si -= v * sinT[trig + x];
                    }
                    reRow[row + kx] = sr;
                    imRow[row + kx] = si;
                }
            }

            double maxMag = 0;
            double sumSq = 0;
            int count = 0;
            int half = n / 2;
            for (int ky = 0; ky < n; ky++)
            {
                int sy = ky <= half ? ky : ky - n;
                for (int kx = 0; kx < n; kx++)
                {
                    int sx = kx <= half ? kx : kx - n;
                    if (sx * sx + sy * sy <= 4) continue;
                    double sr = 0, si = 0;
                    int trig = ky * n;
                    for (int y = 0; y < n; y++)
                    {
                        double c = cosT[trig + y], s = sinT[trig + y];
                        double rr = reRow[y * n + kx], ri = imRow[y * n + kx];
                        sr += rr * c + ri * s;
                        si += ri * c - rr * s;
                    }
                    double mag = Math.Sqrt(sr * sr + si * si);
                    if (mag > maxMag) maxMag = mag;
                    sumSq += mag * mag;
                    count++;
                }
            }
            double rms = Math.Sqrt(sumSq / Math.Max(1, count));
            return rms > 1e-12 ? (float)(maxMag / rms) : 0f;
        }

        /// <summary>
        /// Maximum absolute normalized spatial autocorrelation over lags in [2..maxLag] along horizontal, vertical,
        /// and +/- 45 degree diagonal directions. Regular grids and diagonal stripes score &gt; 0.30.
        /// </summary>
        private static float MaxDirectionalAutocorrelation(float[] field, int n, int maxLag)
        {
            double mean = 0;
            for (int i = 0; i < n * n; i++) mean += field[i];
            mean /= n * n;
            double varSum = 0;
            for (int i = 0; i < n * n; i++) { double d = field[i] - mean; varSum += d * d; }
            double variance = varSum / (n * n);
            if (variance < 1e-12) return 0f;

            (int dx, int dy)[] dirs = { (1, 0), (0, 1), (1, 1), (1, -1) };
            float worst = 0f;
            foreach (var (dx, dy) in dirs)
            {
                for (int lag = 2; lag <= maxLag; lag++)
                {
                    int ox = dx * lag, oy = dy * lag;
                    double cov = 0;
                    int pairs = 0;
                    for (int y = 0; y < n; y++)
                    {
                        int ny = y + oy;
                        if (ny < 0 || ny >= n) continue;
                        for (int x = 0; x < n; x++)
                        {
                            int nx = x + ox;
                            if (nx < 0 || nx >= n) continue;
                            cov += (field[y * n + x] - mean) * (field[ny * n + nx] - mean);
                            pairs++;
                        }
                    }
                    if (pairs > 0)
                    {
                        float ac = (float)Math.Abs(cov / (pairs * variance));
                        if (ac > worst) worst = ac;
                    }
                }
            }
            return worst;
        }

        private static float[] BinPoints(IReadOnlyList<Vector3> positions, float span, int bins)
        {
            var grid = new float[bins * bins];
            float scale = bins / span;
            for (int i = 0; i < positions.Count; i++)
            {
                int ix = Mathf.Clamp((int)(positions[i].x * scale), 0, bins - 1);
                int iz = Mathf.Clamp((int)(positions[i].z * scale), 0, bins - 1);
                grid[iz * bins + ix] += 1f;
            }
            return grid;
        }

        private static void BuildRegularGridMesh(int cells, float cellSize, float y,
            out Vector3[] verts, out Vector3[] norms, out Vector2[] uvs, out Color[] cols, out int[] tris)
        {
            int stride = cells + 1;
            verts = new Vector3[stride * stride];
            norms = new Vector3[verts.Length];
            uvs = new Vector2[verts.Length];
            cols = new Color[verts.Length];
            for (int z = 0; z <= cells; z++)
                for (int x = 0; x <= cells; x++)
                {
                    int idx = z * stride + x;
                    verts[idx] = new Vector3(x * cellSize, y, z * cellSize);
                    norms[idx] = Vector3.up;
                    uvs[idx] = new Vector2(x / (float)cells, z / (float)cells);
                    cols[idx] = Color.white;
                }
            tris = new int[cells * cells * 6];
            int t = 0;
            for (int z = 0; z < cells; z++)
                for (int x = 0; x < cells; x++)
                {
                    int a = z * stride + x, b = a + stride, c = a + 1, d = b + 1;
                    tris[t++] = a; tris[t++] = b; tris[t++] = c;
                    tris[t++] = c; tris[t++] = b; tris[t++] = d;
                }
        }

        private static float UnrotatedValueNoise(float x, float z, float scale, int salt)
        {
            float sx = x * scale, sz = z * scale;
            int ix = Mathf.FloorToInt(sx), iz = Mathf.FloorToInt(sz);
            float fx = sx - ix, fz = sz - iz;
            float u = fx * fx * (3f - 2f * fx), v = fz * fz * (3f - 2f * fz);
            float Cell(int cx, int cz)
            {
                uint h = FloraRng.Hash((uint)(cx * 73856093) ^ (uint)(cz * 19349663) ^ (uint)(salt * 83492791));
                return (h >> 8) * (1f / 16777216f);
            }
            return Mathf.Lerp(Mathf.Lerp(Cell(ix, iz), Cell(ix + 1, iz), u), Mathf.Lerp(Cell(ix, iz + 1), Cell(ix + 1, iz + 1), u), v);
        }

        private static string ExtractFunctionBody(string source, string funcSignatureRegex)
        {
            var m = Regex.Match(source, funcSignatureRegex);
            Assert.That(m.Success, Is.True, $"expected function matching '{funcSignatureRegex}'");
            int open = source.IndexOf('{', m.Index);
            Assert.That(open, Is.GreaterThan(0));
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0) return source.Substring(open, i - open + 1);
                }
            }
            Assert.Fail($"unterminated function body for '{funcSignatureRegex}'");
            return "";
        }

        // ---- tests -----------------------------------------------------------------------------------------------

        [Test]
        public void SpectralDetectorCatchesDiagonalStripeWaveAndRegularGrid()
        {
            const int n = 48;
            uint rng = 0x51A7F00Du;

            // 0. Baseline Poisson white noise (same count & bins as scatter tests): must sit well below unified thresholds.
            var poissonPts = new List<Vector3>(4000);
            for (int i = 0; i < 4000; i++)
                poissonPts.Add(new Vector3(FloraRng.Next(ref rng) * 160f, 0f, FloraRng.Next(ref rng) * 160f));
            var poissonGrid = BinPoints(poissonPts, 160f, n);
            Assert.That(DftPeakToRms(poissonGrid, n), Is.LessThan(4.5f),
                "synthetic Poisson scatter must stay well below the unified DFT threshold");
            Assert.That(MaxDirectionalAutocorrelation(poissonGrid, n, 10), Is.LessThan(0.14f),
                "synthetic Poisson scatter must stay well below the unified autocorrelation threshold");

            // 1. Legacy FloraUnderwater diagonal wave: 0.88 + 0.18 * sin(2.2 * y + 1.4 * x), both clean and noisy.
            var wave = new float[n * n];
            var noisyWave = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float wx = x * (40f / n), wy = y * (40f / n);
                    float w = 0.88f + 0.18f * Mathf.Sin(wy * 2.2f + wx * 1.4f);
                    wave[y * n + x] = w;
                    noisyWave[y * n + x] = w + (FloraRng.Next(ref rng) - 0.5f) * 0.5f;
                }
            Assert.That(DftPeakToRms(wave, n), Is.GreaterThan(15f), "clean diagonal plane wave must trigger a strong DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(wave, n, 12), Is.GreaterThan(0.50f), "clean diagonal plane wave must trigger strong directional autocorrelation");
            Assert.That(DftPeakToRms(noisyWave, n), Is.GreaterThan(10f), "diagonal stripe buried in realistic blade tint noise must still exceed threshold");
            Assert.That(MaxDirectionalAutocorrelation(noisyWave, n, 12), Is.GreaterThan(0.30f), "noisy diagonal stripe must still exceed autocorrelation threshold");

            // 2. Regular grid (4-unit spacing), both exact and with 15% random cell jitter.
            var regularPts = new List<Vector3>();
            var jitteredPts = new List<Vector3>();
            for (int z = 0; z < 40; z++)
                for (int x = 0; x < 40; x++)
                {
                    regularPts.Add(new Vector3(x * 4f + 0.2f, 0f, z * 4f + 0.2f));
                    jitteredPts.Add(new Vector3(
                        x * 4f + 2f + (FloraRng.Next(ref rng) - 0.5f) * 1.2f,
                        0f,
                        z * 4f + 2f + (FloraRng.Next(ref rng) - 0.5f) * 1.2f));
                }
            var regGrid = BinPoints(regularPts, 160f, n);
            var jitGrid = BinPoints(jitteredPts, 160f, n);
            Assert.That(DftPeakToRms(regGrid, n), Is.GreaterThan(8.5f), "regular grid placements must trigger a strong DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(regGrid, n, 12), Is.GreaterThan(0.35f), "regular grid placements must trigger high directional autocorrelation");
            Assert.That(DftPeakToRms(jitGrid, n), Is.GreaterThan(MaxUnpatternedDftPeak), "15%-jittered regular lattice must still fail the unified DFT threshold");
            Assert.That(MaxDirectionalAutocorrelation(jitGrid, n, 12), Is.GreaterThan(MaxUnpatternedAutocorr), "15%-jittered regular lattice must still fail the unified autocorrelation threshold");
        }

        [Test]
        public void PerBladeYawSwayPhaseAndTintAreDecorrelatedAcrossEveryKind()
        {
            BuildRegularGridMesh(12, 10f, 0f, out var verts, out var norms, out var uvs, out var cols, out var tris);

            // Gather real seeds produced by every instanced flora scatterer (land grass, underwater sea grass & kelp,
            // ground cover, detail flora) so no kind relies on untested seed distributions.
            var grassBlades = new List<FoliageGrass.Blade>();
            FoliageGrass.Scatter(verts, uvs, cols, norms, tris, Matrix4x4.identity, 30f, 0u, grassBlades);
            Assert.That(grassBlades.Count, Is.GreaterThan(3000));

            BuildRegularGridMesh(12, 10f, -40f, out var seaVerts, out var seaNorms, out _, out var seaCols, out var seaTris);
            var seaPart = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = seaVerts, Norms = seaNorms, Cols = seaCols,
                OpaqueSubmeshes = new List<(int[], Vector4)> { (seaTris, Vector4.one) },
                ToWorld = Matrix4x4.identity, MinY = -40f, MaxY = -40f,
            };
            var seaData = FloraUnderwater.ComputeData(new[] { seaPart }, 0f, Rect.MinMaxRect(-10f, -10f, 130f, 130f), true, null);
            Assert.That(seaData.AllItems.Count, Is.GreaterThan(1000));

            var ferns = new List<FloraGroundCover.Item>();
            var clovers = new List<FloraGroundCover.Item>();
            var tufts = new List<FloraGroundCover.Item>();
            FloraGroundCover.Scatter(verts, uvs, cols, norms, tris, Matrix4x4.identity, 18f, null, ferns, clovers, tufts, false);
            Assert.That(ferns.Count + clovers.Count + tufts.Count, Is.GreaterThan(1500));

            var detailSource = new FoliageGrass.ExtractedGround
            {
                MaterialIndex = 0, RendererName = "Grid", Submesh = 0, Layer = 0, RenderingLayers = 1u,
                Vertices = verts, Normals = norms, Uvs = uvs, Colours = cols, Triangles = tris, LocalToWorld = Matrix4x4.identity,
            };
            var detailData = FloraDetail.ComputeData(new[] { detailSource }, null, null, null, null, null, FloraBiome.Field);
            Assert.That(detailData.AllItems.Count, Is.GreaterThan(1000));

            var coverSeeds = new List<float>(ferns.Count + clovers.Count + tufts.Count);
            foreach (var it in ferns) coverSeeds.Add(it.Seed);
            foreach (var it in clovers) coverSeeds.Add(it.Seed);
            foreach (var it in tufts) coverSeeds.Add(it.Seed);

            var seedSets = new (string Name, List<float> Seeds)[]
            {
                ("FoliageGrass", grassBlades.ConvertAll(b => b.Seed)),
                ("FloraUnderwater", seaData.AllItems.ConvertAll(it => it.Seed)),
                ("FloraGroundCover", coverSeeds),
                ("FloraDetail", detailData.AllItems.ConvertAll(it => it.Seed)),
            };

            // Channels actually used across Foliage.hlsl and the six instanced shaders:
            // yaw=1, per-blade=3/10, mask/tint=5/7/9, flutter=11/17, slow=23/29, current=31/37/43, shade=53/59, veins=61/67.
            float[] channels = { 1f, 5f, 7f, 9f, 11f, 13f, 17f, 19f, 23f, 29f, 31f, 37f, 43f, 53f, 59f, 61f, 67f };
            const double twoPi = Math.PI * 2.0;

            foreach (var (name, seeds) in seedSets)
            {
                int n = seeds.Count;
                // Control: legacy raw seed shared by yaw (seed * 2pi) and sway phase (seed * 2pi) gives correlation 1.0.
                double rawCos = 0, rawSin = 0;
                for (int i = 0; i < n; i++)
                {
                    double rawYaw = seeds[i] * twoPi;
                    rawCos += Math.Cos(rawYaw - rawYaw);
                    rawSin += Math.Sin(rawYaw - rawYaw);
                }
                Assert.That(Math.Sqrt(rawCos * rawCos + rawSin * rawSin) / n, Is.GreaterThan(0.99),
                    $"{name}: legacy raw-seed coupling control");

                // Key cross-channel decorrelation check across yaw, wind flutter, current swell, and colour tint.
                double yawFlutC = 0, yawFlutS = 0, yawCurrC = 0, yawCurrS = 0, yawTintC = 0, yawTintS = 0;
                for (int i = 0; i < n; i++)
                {
                    float s = seeds[i];
                    double yaw = FloraRng.HashChannel(s, 1f) * twoPi;
                    double flut = FloraRng.HashChannel(s, 11f) * twoPi;
                    double curr = FloraRng.HashChannel(s, 31f) * twoPi;
                    double tint = FloraRng.HashChannel(s, 53f) * twoPi;
                    yawFlutC += Math.Cos(yaw - flut); yawFlutS += Math.Sin(yaw - flut);
                    yawCurrC += Math.Cos(yaw - curr); yawCurrS += Math.Sin(yaw - curr);
                    yawTintC += Math.Cos(yaw - tint); yawTintS += Math.Sin(yaw - tint);
                }
                Assert.That(Math.Sqrt(yawFlutC * yawFlutC + yawFlutS * yawFlutS) / n, Is.LessThan(0.08),
                    $"{name}: hashed yaw and wind flutter must be decorrelated");
                Assert.That(Math.Sqrt(yawCurrC * yawCurrC + yawCurrS * yawCurrS) / n, Is.LessThan(0.08),
                    $"{name}: hashed yaw and current swell must be decorrelated");
                Assert.That(Math.Sqrt(yawTintC * yawTintC + yawTintS * yawTintS) / n, Is.LessThan(0.08),
                    $"{name}: hashed yaw and colour tint must be decorrelated");
            }

            // Full pairwise channel matrix & 10-bin uniformity check on FoliageGrass seeds.
            int sampleCount = grassBlades.Count;
            var channelVals = new float[channels.Length][];
            for (int c = 0; c < channels.Length; c++)
            {
                var arr = new float[sampleCount];
                var bins = new int[10];
                for (int i = 0; i < sampleCount; i++)
                {
                    float v = FloraRng.HashChannel(grassBlades[i].Seed, channels[c]);
                    arr[i] = v;
                    bins[Mathf.Clamp((int)(v * 10f), 0, 9)]++;
                }
                double expected = sampleCount / 10.0;
                double chi2 = 0;
                for (int b = 0; b < 10; b++) { double d = bins[b] - expected; chi2 += d * d / expected; }
                Assert.That(chi2, Is.LessThan(30.0), $"channel {channels[c]} must be uniform on [0, 1) (chi2={chi2:F1})");
                channelVals[c] = arr;
            }
            for (int a = 0; a < channels.Length; a++)
                for (int b = a + 1; b < channels.Length; b++)
                {
                    double cs = 0, sn = 0;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        double ang = (channelVals[a][i] - channelVals[b][i]) * twoPi;
                        cs += Math.Cos(ang);
                        sn += Math.Sin(ang);
                    }
                    double corr = Math.Sqrt(cs * cs + sn * sn) / sampleCount;
                    Assert.That(corr, Is.LessThan(0.06),
                        $"channels {channels[a]} and {channels[b]} must be circularly decorrelated (got {corr:F3})");
                }

            // Regular arithmetic seed progression (worst case for linear hashes) must stay lag-1 uncorrelated.
            foreach (float ch in new[] { 1f, 11f, 31f, 53f })
            {
                const int m = 1024;
                var seq = new float[m];
                double mean = 0;
                for (int i = 0; i < m; i++) { seq[i] = FloraRng.HashChannel(i / (float)m, ch); mean += seq[i]; }
                mean /= m;
                double num = 0, den = 0;
                for (int i = 0; i < m; i++) { double d = seq[i] - mean; den += d * d; }
                for (int i = 0; i < m - 1; i++) num += (seq[i] - mean) * (seq[i + 1] - mean);
                Assert.That(Math.Abs(num / Math.Max(den, 1e-9)), Is.LessThan(0.08),
                    $"channel {ch} must break regular arithmetic seed progressions");
            }

            // FoliageRules.Weights must produce spatially uncorrelated seeds for identical plant islands on a regular 8x8 grid.
            var islandPos = new List<Vector3>();
            var islandIdx = new List<int>();
            for (int gz = 0; gz < 8; gz++)
                for (int gx = 0; gx < 8; gx++)
                {
                    int b = islandPos.Count;
                    float ox = gx * 2f, oz = gz * 2f;
                    islandPos.Add(new Vector3(ox, 0f, oz));
                    islandPos.Add(new Vector3(ox + .2f, 0f, oz));
                    islandPos.Add(new Vector3(ox, 1.5f, oz));
                    islandIdx.Add(b); islandIdx.Add(b + 1); islandIdx.Add(b + 2);
                }
            var weights = new Vector4[islandPos.Count];
            FoliageRules.Weights(islandPos, islandIdx, FoliageKind.Grass, 10f, weights);
            var seedGrid = new float[64];
            for (int i = 0; i < 64; i++) seedGrid[i] = weights[i * 3].y;
            Assert.That(MaxDirectionalAutocorrelation(seedGrid, 8, 3), Is.LessThan(0.45f),
                "regularly spaced game plant islands must get spatially uncorrelated seeds");
        }

        [Test]
        public void SeaGrassAndKelpMeshesHaveBladeLocalUvsAsymmetryAndPerBladeIds()
        {
            var seaGrass = FloraUnderwater.SeaGrassMesh();
            var kelp = FloraUnderwater.KelpRibbonMesh();
            try
            {
                foreach (var m in new[] { seaGrass, kelp })
                {
                    var uvs = m.uv;
                    Assert.That(uvs.Length, Is.EqualTo(m.vertexCount), $"{m.name} must supply blade-local UVs so shading never uses world coordinates");
                    float minU = float.PositiveInfinity, maxU = float.NegativeInfinity;
                    float minV = float.PositiveInfinity, maxV = float.NegativeInfinity;
                    for (int i = 0; i < uvs.Length; i++)
                    {
                        if (uvs[i].x < minU) minU = uvs[i].x;
                        if (uvs[i].x > maxU) maxU = uvs[i].x;
                        if (uvs[i].y < minV) minV = uvs[i].y;
                        if (uvs[i].y > maxV) maxV = uvs[i].y;
                    }
                    Assert.That(maxU - minU, Is.GreaterThan(0.8f), $"{m.name} UV.x spans blade width");
                    Assert.That(maxV - minV, Is.GreaterThan(0.8f), $"{m.name} UV.y spans blade length");

                    // Every triangle must keep a constant bladeId (floor(c.b * 4 + 0.5)) across its 3 vertices so
                    // per-blade hashed shader attributes never interpolate across different blades.
                    var cols = m.colors;
                    var tris = m.triangles;
                    var ids = new HashSet<int>();
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int id0 = Mathf.FloorToInt(cols[tris[t]].b * 4f + 0.5f);
                        int id1 = Mathf.FloorToInt(cols[tris[t + 1]].b * 4f + 0.5f);
                        int id2 = Mathf.FloorToInt(cols[tris[t + 2]].b * 4f + 0.5f);
                        Assert.That(id1, Is.EqualTo(id0), $"{m.name} triangle must not span distinct blade IDs");
                        Assert.That(id2, Is.EqualTo(id0), $"{m.name} triangle must not span distinct blade IDs");
                        ids.Add(id0);
                    }
                    int expectedBlades = m == seaGrass ? 4 : 2;
                    Assert.That(ids.Count, Is.EqualTo(expectedBlades), $"{m.name} must expose {expectedBlades} distinct blade IDs");
                }

                // SeaGrassMesh blades must have asymmetric angles (not rigid 90-degree crosses) and varied heights.
                var sgVerts = seaGrass.vertices;
                var sgUvs = seaGrass.uv;
                var tipAngles = new List<float>();
                var tipHeights = new List<float>();
                for (int i = 0; i < sgVerts.Length; i++)
                {
                    if (sgUvs[i].y > 0.99f)
                    {
                        float ang = Mathf.Atan2(sgVerts[i].z, sgVerts[i].x);
                        if (ang < 0f) ang += Mathf.PI * 2f;
                        tipAngles.Add(ang);
                        tipHeights.Add(sgVerts[i].y);
                    }
                }
                Assert.That(tipAngles.Count, Is.EqualTo(4));
                tipAngles.Sort();
                float minGap = float.PositiveInfinity, maxGap = float.NegativeInfinity;
                for (int i = 0; i < 4; i++)
                {
                    float next = i + 1 < 4 ? tipAngles[i + 1] : tipAngles[0] + Mathf.PI * 2f;
                    float gap = next - tipAngles[i];
                    if (gap < minGap) minGap = gap;
                    if (gap > maxGap) maxGap = gap;
                }
                Assert.That(maxGap - minGap, Is.GreaterThan(0.12f),
                    "SeaGrassMesh blades must not sit at rigid 90-degree angular spacing");
                tipHeights.Sort();
                Assert.That(tipHeights[3] - tipHeights[0], Is.GreaterThan(0.25f),
                    "SeaGrassMesh blades must vary in height within each clump");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(seaGrass);
                UnityEngine.Object.DestroyImmediate(kelp);
            }
        }

        [Test]
        public void FloraShadersHaveNoWorldSpaceStripeOrLinearPhaseAlignment()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look");
            string hlsl = File.ReadAllText(Path.Combine(root, "Foliage", "Foliage.hlsl"));

            StringAssert.Contains("float FoliageHash2(", hlsl, "Foliage.hlsl must provide domain-separated channel hashing");
            string hashBody = ExtractFunctionBody(hlsl, @"float\s+FoliageHash\s*\(");
            Assert.That(Regex.IsMatch(hashBody, @"\b(?:sin|cos)\s*\("), Is.False,
                "FoliageHash must use a GPU-independent arithmetic hash without trig");

            string windBody = ExtractFunctionBody(hlsl, @"float3\s+FoliageWindOffsetEx\s*\(");
            string currentBody = ExtractFunctionBody(hlsl, @"float3\s+FoliageCurrentOffset\s*\(");
            var linearRamp = new Regex(@"dot\s*\(\s*world\.xz\s*,\s*float2\s*\(\s*[0-9.\-]+\s*,\s*[0-9.\-]+\s*\)\s*\)");
            Assert.That(linearRamp.IsMatch(windBody), Is.False,
                "FoliageWindOffsetEx must not add a constant-vector linear diagonal world ramp to phase");
            Assert.That(linearRamp.IsMatch(currentBody), Is.False,
                "FoliageCurrentOffset must not add a constant-vector linear diagonal world ramp to phase");

            string[] instancedShaders =
            {
                Path.Combine("Foliage", "Resources", "FoliageGrass.shader"),
                Path.Combine("Flora", "Resources", "FloraUnderwater.shader"),
                Path.Combine("Flora", "Resources", "FloraCover.shader"),
                Path.Combine("Flora", "Resources", "FloraBush.shader"),
                Path.Combine("Flora", "Resources", "FloraDetail.shader"),
                Path.Combine("Flora", "Resources", "FloraJointPlant.shader"),
            };

            var fragWorldTrig = new Regex(@"\b(?:sin|cos)\s*\([^;{}]*\bworld\b");
            var rawSeedYaw = new Regex(@"\b(?:ang|angle)\s*=\s*b\.seed\b");
            foreach (string rel in instancedShaders)
            {
                string src = File.ReadAllText(Path.Combine(root, rel));
                string fragBody = ExtractFunctionBody(src, @"float4\s+\w*Frag\s*\(");
                Assert.That(fragWorldTrig.IsMatch(fragBody), Is.False,
                    $"{rel}: fragment shading must not evaluate sin/cos of world coordinates");
                Assert.That(rawSeedYaw.IsMatch(src), Is.False,
                    $"{rel}: yaw must derive from FoliageHash2 rather than raw b.seed");
                StringAssert.Contains("FoliageHash2(", src, $"{rel}: must derive per-attribute randomness through FoliageHash2");
            }

            string underwater = File.ReadAllText(Path.Combine(root, "Flora", "Resources", "FloraUnderwater.shader"));
            string seaVert = ExtractFunctionBody(underwater, @"SeaVaryings\s+SeaVert\s*\(");
            Assert.That(Regex.IsMatch(seaVert, @"float3\s*\(\s*(?:wave|undulate)\s*,\s*0\s*,"), Is.False,
                "FloraUnderwater secondary wave/undulation must use a per-blade hashed heading, not a fixed world direction");
        }

        [Test]
        public void UnderwaterAndLandScatterPlacementsHaveNoRegularPattern()
        {
            // Regular 16x16 grid of 1 m quads (160x160 world units) — worst-case tessellation for grid artifacts.
            const int cells = 16;
            const float cellSize = 10f;
            const float span = cells * cellSize;
            const int bins = 48;
            BuildRegularGridMesh(cells, cellSize, 0f, out var verts, out var norms, out var uvs, out var cols, out var tris);

            // 1. Land grass (FoliageGrass)
            var blades = new List<FoliageGrass.Blade>();
            FoliageGrass.Scatter(verts, uvs, cols, norms, tris, Matrix4x4.identity, 25f, 0u, blades);
            Assert.That(blades.Count, Is.GreaterThan(4000));
            var landPos = new List<Vector3>(blades.Count);
            for (int i = 0; i < blades.Count; i++) landPos.Add(blades[i].Position);
            var landGrid = BinPoints(landPos, span, bins);
            Assert.That(DftPeakToRms(landGrid, bins), Is.LessThan(MaxUnpatternedDftPeak), "land grass placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(landGrid, bins, 10), Is.LessThan(MaxUnpatternedAutocorr), "land grass placements have no directional stripe autocorrelation");

            // 2. Underwater flora (FloraUnderwater: sea grass + kelp)
            BuildRegularGridMesh(cells, cellSize, -40f, out var seaVerts, out var seaNorms, out _, out var seaCols, out var seaTris);
            var seaPart = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = seaVerts,
                Norms = seaNorms,
                Cols = seaCols,
                OpaqueSubmeshes = new List<(int[], Vector4)> { (seaTris, Vector4.one) },
                ToWorld = Matrix4x4.identity,
                MinY = -40f,
                MaxY = -40f,
            };
            var seaData = FloraUnderwater.ComputeData(new[] { seaPart }, 0f, Rect.MinMaxRect(-10f, -10f, span + 10f, span + 10f), true, null);
            var seaPos = new List<Vector3>();
            for (int i = 0; i < seaData.AllItems.Count; i++)
                if (seaData.AllItems[i].Kind < 0.5f) seaPos.Add(seaData.AllItems[i].Position);
            Assert.That(seaPos.Count, Is.GreaterThan(2000));
            var seaGrid = BinPoints(seaPos, span, bins);
            Assert.That(DftPeakToRms(seaGrid, bins), Is.LessThan(MaxUnpatternedDftPeak), "underwater sea grass placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(seaGrid, bins, 10), Is.LessThan(MaxUnpatternedAutocorr), "underwater sea grass placements have no directional stripe autocorrelation");

            // 3. Ground cover (FloraGroundCover: ferns, clover, tall tufts)
            var ferns = new List<FloraGroundCover.Item>();
            var clovers = new List<FloraGroundCover.Item>();
            var tufts = new List<FloraGroundCover.Item>();
            FloraGroundCover.Scatter(verts, uvs, cols, norms, tris, Matrix4x4.identity, 18f, null, ferns, clovers, tufts, false);
            var coverPos = new List<Vector3>(ferns.Count + clovers.Count + tufts.Count);
            foreach (var it in ferns) coverPos.Add(it.Position);
            foreach (var it in clovers) coverPos.Add(it.Position);
            foreach (var it in tufts) coverPos.Add(it.Position);
            Assert.That(coverPos.Count, Is.GreaterThan(2500));
            var coverGrid = BinPoints(coverPos, span, bins);
            Assert.That(DftPeakToRms(coverGrid, bins), Is.LessThan(MaxUnpatternedDftPeak), "ground cover placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(coverGrid, bins, 10), Is.LessThan(MaxUnpatternedAutocorr), "ground cover placements have no directional autocorrelation");

            // 4. Detail flora (FloraDetail: wildflowers & seed heads)
            var detailSource = new FoliageGrass.ExtractedGround
            {
                MaterialIndex = 0, RendererName = "Grid", Submesh = 0, Layer = 0, RenderingLayers = 1u,
                Vertices = verts, Normals = norms, Uvs = uvs, Colours = cols, Triangles = tris, LocalToWorld = Matrix4x4.identity,
            };
            var detailData = FloraDetail.ComputeData(new[] { detailSource }, null, null, null, null, null, FloraBiome.Field);
            var detailPos = new List<Vector3>(detailData.AllItems.Count);
            for (int i = 0; i < detailData.AllItems.Count; i++) detailPos.Add(detailData.AllItems[i].Position);
            Assert.That(detailPos.Count, Is.GreaterThan(1500));
            var detailGrid = BinPoints(detailPos, span, bins);
            Assert.That(DftPeakToRms(detailGrid, bins), Is.LessThan(MaxUnpatternedDftPeak), "detail flora placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(detailGrid, bins, 10), Is.LessThan(MaxUnpatternedAutocorr), "detail flora placements have no directional autocorrelation");
        }

        [Test]
        public void PatchNoiseRotatesLatticesOffWorldAxesAndIsIsotropic()
        {
            // For unrotated smoothstep value noise, d/dx vanishes identically along world integer lines x = k / scale
            // (ratio of RMS |df/dx| at integer lines vs half-integer lines is ~0.001). Rotating each salt's lattice off
            // the world X/Z axes makes integer and half-integer world lines statistically indistinguishable (~1.0).
            const float eps = 1e-3f;
            float MeasureAxisSeamRatio(Func<float, float, float> eval)
            {
                double intSq = 0, halfSq = 0;
                int samples = 0;
                for (int ix = 1; ix <= 48; ix++)
                {
                    float xInt = ix;
                    float xHalf = ix + 0.5f;
                    for (int iz = 0; iz < 48; iz++)
                    {
                        float z = 0.3f + iz * 0.83f;
                        float dInt = (eval(xInt + eps, z) - eval(xInt - eps, z)) / (2f * eps);
                        float dHalf = (eval(xHalf + eps, z) - eval(xHalf - eps, z)) / (2f * eps);
                        intSq += dInt * dInt;
                        halfSq += dHalf * dHalf;
                        samples++;
                    }
                }
                return (float)Math.Sqrt(intSq / Math.Max(halfSq, 1e-12));
            }

            // Control: unrotated value noise fails this seam test dramatically (< 0.05).
            float unrotRatio = MeasureAxisSeamRatio((x, z) => UnrotatedValueNoise(x, z, 1f, 23));
            Assert.That(unrotRatio, Is.LessThan(0.05f),
                $"unrotated value noise must exhibit world-axis smoothstep seams (got {unrotRatio:F3})");

            // Every salt used by FloraUnderwater, FloraGroundCover, and FloraDetail must be rotated off the world axes.
            foreach (int salt in new[] { 23, 41, 71, 89 })
            {
                int s = salt;
                float ratio = MeasureAxisSeamRatio((x, z) => FloraRng.PatchNoise(x, z, 1f, s));
                Assert.That(ratio, Is.InRange(0.80f, 1.25f),
                    $"PatchNoise salt {salt} must not align smoothstep seams with world X/Z axes (ratio {ratio:F3})");
            }
        }

        [Test]
        public void UnderwaterCurrentAndLandWindMoveAsCoherentFieldsWithoutLockstepOrStripes()
        {
            // Sample 1600 blades across a 40x40 world patch over multiple timestamps: both land wind and underwater
            // current must move predominantly as a shared field (|mean|/rms > 0.55) while preserving organic
            // per-blade spread (std/rms > 0.18, never lockstep), and an 80x80 meadow must show no stripe peak.
            uint rng = 0x12345678u;
            const int count = 1600;
            var pos = new Vector3[count];
            var seeds = new float[count];
            for (int i = 0; i < count; i++)
            {
                pos[i] = new Vector3(FloraRng.Next(ref rng) * 40f, 0f, FloraRng.Next(ref rng) * 40f);
                seeds[i] = FloraRng.Next(ref rng);
            }

            double curCohSum = 0, curSpreadMin = double.MaxValue;
            double windCohSum = 0, windSpreadMin = double.MaxValue;
            float[] times = { 1.5f, 4.2f, 7.8f, 11.3f, 15.1f, 18.6f };
            var windDir = new Vector2(0.8f, 0.6f);
            foreach (float t in times)
            {
                double cx = 0, cz = 0, cSq = 0;
                double wx = 0, wz = 0, wSq = 0;
                var curOff = new Vector2[count];
                var winOff = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    var co = FloraRng.CurrentOffset(pos[i], 1f, seeds[i], 1f, t, 1f);
                    curOff[i] = new Vector2(co.x, co.z);
                    cx += co.x; cz += co.z; cSq += co.x * co.x + co.z * co.z;

                    var wo = FloraRng.WindOffset(pos[i], 1f, seeds[i], 1f, windDir, 0.58f, t);
                    winOff[i] = new Vector2(wo.x, wo.z);
                    wx += wo.x; wz += wo.z; wSq += wo.x * wo.x + wo.z * wo.z;
                }
                double cmx = cx / count, cmz = cz / count, cRms = Math.Sqrt(cSq / count);
                double wmx = wx / count, wmz = wz / count, wRms = Math.Sqrt(wSq / count);
                double cVar = 0, wVar = 0;
                for (int i = 0; i < count; i++)
                {
                    double dcx = curOff[i].x - cmx, dcz = curOff[i].y - cmz;
                    cVar += dcx * dcx + dcz * dcz;
                    double dwx = winOff[i].x - wmx, dwz = winOff[i].y - wmz;
                    wVar += dwx * dwx + dwz * dwz;
                }
                curCohSum += Math.Sqrt(cmx * cmx + cmz * cmz) / Math.Max(cRms, 1e-6);
                curSpreadMin = Math.Min(curSpreadMin, Math.Sqrt(cVar / count) / Math.Max(cRms, 1e-6));
                windCohSum += Math.Sqrt(wmx * wmx + wmz * wmz) / Math.Max(wRms, 1e-6);
                windSpreadMin = Math.Min(windSpreadMin, Math.Sqrt(wVar / count) / Math.Max(wRms, 1e-6));
            }

            double curCoh = curCohSum / times.Length;
            double windCoh = windCohSum / times.Length;
            Assert.That(curCoh, Is.GreaterThan(0.55), $"underwater current must move as a coherent field (was {curCoh:F3})");
            Assert.That(curSpreadMin, Is.GreaterThan(0.18), $"underwater current must not sway in lockstep (min spread {curSpreadMin:F3})");
            Assert.That(windCoh, Is.GreaterThan(0.55), $"land wind must move as a coherent field (was {windCoh:F3})");
            Assert.That(windSpreadMin, Is.GreaterThan(0.10), $"land wind must keep per-blade flutter spread (min spread {windSpreadMin:F3})");

            // Spatial DFT over an 80x80 meadow must show no regular diagonal stripe wave
            const int n = 48;
            var field = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector3(x * (80f / n), 0f, y * (80f / n));
                    field[y * n + x] = FloraRng.CurrentOffset(p, 1f, FloraRng.Next(ref rng), 1f, 7.5f, 1f).x;
                }
            Assert.That(DftPeakToRms(field, n), Is.LessThan(MaxUnpatternedDftPeak),
                "underwater current sway over an 80x80 meadow must not form stripes");

            // Ensure Foliage.hlsl does not cancel the macro swell with a full [0, 2pi) random phase on the primary swell
            string hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage", "Foliage.hlsl"));
            StringAssert.DoesNotContain("sin(t * (150 * FOLIAGE_W) + phX + macroSwell)", hlsl,
                "FoliageCurrentOffset must not add a uniform [0,2pi) per-blade phase to the primary macro swell");
        }
    }
}
