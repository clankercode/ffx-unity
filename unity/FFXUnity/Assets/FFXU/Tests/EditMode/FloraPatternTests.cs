// Lane B394 (seagrass-pattern): statistical and invariant tests catching regular stripes, grid alignment,
// axis-biased patch noise, missing blade-local UVs, and yaw/sway-phase correlation across every grass and flora kind.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraPatternTests
    {
        // ---- 2D spatial Fourier & directional autocorrelation statistics -----------------------------------------

        /// <summary>
        /// Computes the peak-to-RMS ratio of the 2D DFT magnitude of an N x N real field (DC and very low frequencies
        /// r &lt;= 2 excluded) after subtracting the mean and applying a 2D Hann window. A periodic plane wave or
        /// regular lattice produces a sharp spectral spike (&gt; 12); unpatterned noise stays near ~3-5.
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

        // ---- tests -----------------------------------------------------------------------------------------------

        [Test]
        public void SpectralDetectorCatchesDiagonalStripeWaveAndRegularGrid()
        {
            const int n = 48;
            // 1. Legacy FloraUnderwater diagonal wave: 0.88 + 0.18 * sin(2.2 * y + 1.4 * x)
            var wave = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float wx = x * (40f / n), wy = y * (40f / n);
                    wave[y * n + x] = 0.88f + 0.18f * Mathf.Sin(wy * 2.2f + wx * 1.4f);
                }
            Assert.That(DftPeakToRms(wave, n), Is.GreaterThan(15f), "diagonal plane wave must trigger a strong DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(wave, n, 12), Is.GreaterThan(0.50f), "diagonal plane wave must trigger strong directional autocorrelation");

            // 2. Regular grid of placements (4-unit spacing)
            var regularPts = new List<Vector3>();
            for (int z = 0; z < 40; z++)
                for (int x = 0; x < 40; x++)
                    regularPts.Add(new Vector3(x * 4f + 0.2f, 0f, z * 4f + 0.2f));
            var regGrid = BinPoints(regularPts, 160f, n);
            Assert.That(DftPeakToRms(regGrid, n), Is.GreaterThan(8.5f), "regular grid placements must trigger a strong DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(regGrid, n, 12), Is.GreaterThan(0.35f), "regular grid placements must trigger high directional autocorrelation");
        }

        [Test]
        public void PerBladeYawSwayPhaseAndTintAreDecorrelatedAcrossEveryKind()
        {
            // Control: legacy raw seed shared by yaw (seed * 2pi) and sway phase (seed * 2pi) gives circular correlation 1.0.
            BuildRegularGridMesh(12, 10f, 0f, out var verts, out var norms, out var uvs, out var cols, out var tris);
            var blades = new List<FoliageGrass.Blade>();
            FoliageGrass.Scatter(verts, uvs, cols, norms, tris, Matrix4x4.identity, 30f, 0u, blades);
            Assert.That(blades.Count, Is.GreaterThan(3000));

            double rawCos = 0, rawSin = 0;
            double yawFlutCos = 0, yawFlutSin = 0;
            double yawCurrCos = 0, yawCurrSin = 0;
            double yawTintCos = 0, yawTintSin = 0;
            double flutCurrCos = 0, flutCurrSin = 0;
            const double twoPi = Math.PI * 2.0;

            for (int i = 0; i < blades.Count; i++)
            {
                float s = blades[i].Seed;
                double rawYaw = s * twoPi;
                double rawPhase = s * twoPi;
                rawCos += Math.Cos(rawYaw - rawPhase);
                rawSin += Math.Sin(rawYaw - rawPhase);

                double yaw = FloraRng.HashChannel(s, 1f) * twoPi;
                double flut = FloraRng.HashChannel(s, 11f) * twoPi;
                double curr = FloraRng.HashChannel(s, 31f) * twoPi;
                double tint = FloraRng.HashChannel(s, 53f) * twoPi;

                yawFlutCos += Math.Cos(yaw - flut); yawFlutSin += Math.Sin(yaw - flut);
                yawCurrCos += Math.Cos(yaw - curr); yawCurrSin += Math.Sin(yaw - curr);
                yawTintCos += Math.Cos(yaw - tint); yawTintSin += Math.Sin(yaw - tint);
                flutCurrCos += Math.Cos(flut - curr); flutCurrSin += Math.Sin(flut - curr);
            }

            int n = blades.Count;
            double rawCorr = Math.Sqrt(rawCos * rawCos + rawSin * rawSin) / n;
            double yawFlutCorr = Math.Sqrt(yawFlutCos * yawFlutCos + yawFlutSin * yawFlutSin) / n;
            double yawCurrCorr = Math.Sqrt(yawCurrCos * yawCurrCos + yawCurrSin * yawCurrSin) / n;
            double yawTintCorr = Math.Sqrt(yawTintCos * yawTintCos + yawTintSin * yawTintSin) / n;
            double flutCurrCorr = Math.Sqrt(flutCurrCos * flutCurrCos + flutCurrSin * flutCurrSin) / n;

            Assert.That(rawCorr, Is.GreaterThan(0.99), "legacy raw-seed coupling has correlation ~1.0");
            Assert.That(yawFlutCorr, Is.LessThan(0.06), "hashed yaw and wind flutter phase must be decorrelated");
            Assert.That(yawCurrCorr, Is.LessThan(0.06), "hashed yaw and underwater current phase must be decorrelated");
            Assert.That(yawTintCorr, Is.LessThan(0.06), "hashed yaw and colour tint must be decorrelated");
            Assert.That(flutCurrCorr, Is.LessThan(0.06), "wind flutter and current swell phases must be decorrelated");

            // Also verify FoliageRules.Weights produces spatially uncorrelated seeds for identical plant islands on a regular 8x8 grid.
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
        public void SeaGrassAndKelpMeshesHaveBladeLocalUvs()
        {
            var meshes = new[] { FloraUnderwater.SeaGrassMesh(), FloraUnderwater.KelpRibbonMesh() };
            try
            {
                foreach (var m in meshes)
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
                }
            }
            finally
            {
                foreach (var m in meshes) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        [Test]
        public void FloraShadersHaveNoWorldSpaceStripeOrLinearPhaseAlignment()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look");
            string hlsl = File.ReadAllText(Path.Combine(root, "Foliage", "Foliage.hlsl"));

            StringAssert.Contains("float FoliageHash2(", hlsl, "Foliage.hlsl must provide domain-separated channel hashing");
            StringAssert.DoesNotContain("dot(world.xz, float2(.071, .053))", hlsl,
                "FoliageWindOffsetEx must not add a linear diagonal world ramp to fast flutter phase");
            StringAssert.DoesNotContain("dot(world.xz, float2(.018, .013))", hlsl,
                "FoliageCurrentOffset must not add a linear diagonal world ramp to current sway phase");
            StringAssert.DoesNotContain("sin(n * 12.9898)", hlsl,
                "FoliageHash should use a GPU-independent arithmetic hash instead of sin()");

            string[] instancedShaders =
            {
                Path.Combine("Foliage", "Resources", "FoliageGrass.shader"),
                Path.Combine("Flora", "Resources", "FloraUnderwater.shader"),
                Path.Combine("Flora", "Resources", "FloraCover.shader"),
                Path.Combine("Flora", "Resources", "FloraBush.shader"),
                Path.Combine("Flora", "Resources", "FloraDetail.shader"),
                Path.Combine("Flora", "Resources", "FloraJointPlant.shader"),
            };

            foreach (string rel in instancedShaders)
            {
                string src = File.ReadAllText(Path.Combine(root, rel));
                StringAssert.DoesNotContain("sin(i.world.", src, $"{rel}: no world-space sine stripes in fragment shading");
                StringAssert.DoesNotContain("cos(i.world.", src, $"{rel}: no world-space cosine stripes in fragment shading");
                StringAssert.DoesNotContain("= b.seed * 6.2831853", src,
                    $"{rel}: yaw must use a domain-separated FoliageHash2 channel rather than raw b.seed");
                StringAssert.Contains("FoliageHash2(", src, $"{rel}: must derive per-attribute randomness through FoliageHash2");
            }

            string underwater = File.ReadAllText(Path.Combine(root, "Flora", "Resources", "FloraUnderwater.shader"));
            StringAssert.DoesNotContain("float3(wave, 0, wave * .6)", underwater,
                "sea grass secondary wave must use a per-blade hashed heading, not a fixed world direction");
            StringAssert.DoesNotContain("float3(undulate, 0, -undulate * .7)", underwater,
                "kelp undulation must use a per-blade hashed heading, not a fixed world direction");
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
            Assert.That(DftPeakToRms(landGrid, bins), Is.LessThan(6.5f), "land grass placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(landGrid, bins, 10), Is.LessThan(0.20f), "land grass placements have no directional stripe autocorrelation");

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
            Assert.That(DftPeakToRms(seaGrid, bins), Is.LessThan(6.5f), "underwater sea grass placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(seaGrid, bins, 10), Is.LessThan(0.22f), "underwater sea grass placements have no directional stripe autocorrelation");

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
            Assert.That(DftPeakToRms(coverGrid, bins), Is.LessThan(6.5f), "ground cover placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(coverGrid, bins, 10), Is.LessThan(0.20f), "ground cover placements have no directional autocorrelation");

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
            Assert.That(DftPeakToRms(detailGrid, bins), Is.LessThan(6.5f), "detail flora placements have no periodic DFT peak");
            Assert.That(MaxDirectionalAutocorrelation(detailGrid, bins, 10), Is.LessThan(0.20f), "detail flora placements have no directional autocorrelation");
        }

        [Test]
        public void PatchNoiseIsIsotropicAcrossWorldAxesAndDiagonals()
        {
            // Two-octave underwater bed/detail patch mask averaged over 4 disjoint 400 x 400 world tiles (64 x 64 each)
            // so single-realization variance cancels out.
            const int n = 64;
            var win = new double[n];
            for (int i = 0; i < n; i++) win[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (n - 1)));
            double twoPiOverN = 2.0 * Math.PI / n;
            var cosT = new double[n * n];
            var sinT = new double[n * n];
            for (int k = 0; k < n; k++)
                for (int j = 0; j < n; j++)
                {
                    double a = twoPiOverN * k * j;
                    cosT[k * n + j] = Math.Cos(a);
                    sinT[k * n + j] = Math.Sin(a);
                }

            var img = new float[n * n];
            var reRow = new double[n * n];
            var imRow = new double[n * n];
            double axisSum = 0, diagSum = 0;
            int axisCnt = 0, diagCnt = 0;
            int half = n / 2;

            for (int tile = 0; tile < 4; tile++)
            {
                float ox = tile * 500f, oz = tile * 317f;
                double mean = 0;
                for (int y = 0; y < n; y++)
                {
                    float z = oz + y * (400f / n);
                    for (int x = 0; x < n; x++)
                    {
                        float wx = ox + x * (400f / n);
                        float v = FloraRng.PatchNoise(wx, z, .016f, 23) * .7f
                                + FloraRng.PatchNoise(wx, z, .055f, 71) * .3f;
                        img[y * n + x] = v;
                        mean += v;
                    }
                }
                mean /= n * n;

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
                            double v = (img[row + x] - mean) * wy * win[x];
                            sr += v * cosT[trig + x];
                            si -= v * sinT[trig + x];
                        }
                        reRow[row + kx] = sr;
                        imRow[row + kx] = si;
                    }
                }

                for (int ky = 0; ky < n; ky++)
                {
                    int sy = ky <= half ? ky : ky - n;
                    for (int kx = 0; kx < n; kx++)
                    {
                        int sx = kx <= half ? kx : kx - n;
                        double r = Math.Sqrt(sx * sx + sy * sy);
                        if (r < 6.0 || r > 22.0) continue;
                        bool onAxis = Math.Abs(sx) <= 1 || Math.Abs(sy) <= 1;
                        bool onDiag = Math.Abs(Math.Abs(sx) - Math.Abs(sy)) <= 1;
                        if (!onAxis && !onDiag) continue;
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
                        if (onAxis) { axisSum += mag; axisCnt++; }
                        if (onDiag) { diagSum += mag; diagCnt++; }
                    }
                }
            }

            double axisMean = axisSum / Math.Max(1, axisCnt);
            double diagMean = diagSum / Math.Max(1, diagCnt);
            double ratio = axisMean / Math.Max(diagMean, 1e-9);
            Assert.That(ratio, Is.InRange(0.80, 1.25),
                $"PatchNoise mid-frequency axis/diagonal ratio ({ratio:F2}) must be isotropic");
        }

        [Test]
        public void UnderwaterCurrentAndLandWindMoveAsCoherentFieldsWithoutLockstepOrStripes()
        {
            // Sample 1600 blades across a 40x40 world patch over multiple timestamps: both land wind and underwater
            // current must move predominantly as a shared field (|mean|/rms > 0.50) while preserving organic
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
            Assert.That(DftPeakToRms(field, n), Is.LessThan(6.5f), "underwater current sway over an 80x80 meadow must not form stripes");

            // Ensure Foliage.hlsl does not cancel the macro swell with a full [0, 2pi) random phase on the primary swell
            string hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage", "Foliage.hlsl"));
            StringAssert.DoesNotContain("sin(t * (150 * FOLIAGE_W) + phX + macroSwell)", hlsl,
                "FoliageCurrentOffset must not add a uniform [0,2pi) per-blade phase to the primary macro swell");
        }
    }
}
