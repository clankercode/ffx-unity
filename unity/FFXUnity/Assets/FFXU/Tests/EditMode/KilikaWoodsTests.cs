#nullable enable
// FFXU (lane R12, kilika-woods): EditMode tests for paving rules, height/joint relief extraction,
// vine placement & headroom clearance, and Vines/Path detail settings.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class KilikaWoodsTests
    {
        [TearDown] public void TearDown() => LiveLook.ForgetForTest();

        internal static Color32[] MakeSyntheticPavingTexture(int size = 64, bool withMossyEdges = false)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int rowBlock = y / 16;
                int ly = y % 16;
                for (int x = 0; x < size; x++)
                {
                    int xShift = (x + (rowBlock % 2) * 8) % size;
                    int lx = xShift % 16;
                    bool isJoint = lx <= 1 || lx >= 14 || ly <= 1 || ly >= 14;
                    bool isEdgeMoss = withMossyEdges && (x < 8 || x >= size - 8);
                    if (isEdgeMoss)
                        px[y * size + x] = new Color32(45, 92, 34, 255);
                    else if (isJoint)
                        px[y * size + x] = new Color32(28, 30, 26, 255);
                    else
                        px[y * size + x] = new Color32(148, 146, 138, 255);
                }
            }
            return px;
        }

        internal static Color32[] MakeSyntheticWoodPlanks(int size = 64)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = (x % 8 == 0) ? new Color32(48, 32, 18, 255) : new Color32(142, 102, 58, 255);
            return px;
        }

        private static FFXU.Runtime.RoomMap.WalkGeometry MakeFlatWalkFloor(float size = 200f)
        {
            var walk = new FFXU.Runtime.RoomMap.WalkMesh
            {
                Vertices = new float[] { 0, 0, 0, size, 0, 0, size, 0, size, 0, 0, size },
                Triangles = new[] { 0, 1, 2, -1, -1, 1, 0, 0, 2, 3, 0, -1, -1, 0 },
            };
            return FFXU.Runtime.RoomMap.WalkGeometry.Build(walk, null, 64);
        }

        [Test]
        public void NewR12ShadersCompileWithoutErrors()
        {
            string[] names = { "PathReliefBake", "FloraPathMap", "FloraVine", "FloraJointPlant" };
            foreach (var name in names)
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, $"Resources/{name}.shader");
                foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                    Assert.That(msg.severity, Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                        $"{name}: {msg.message} ({msg.file}:{msg.line})");
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False, name);
            }
        }

        [Test]
        public void PathClassifierPicksStonePavingAndRejectsWallsWoodAndOffPath()
        {
            var pavingTex = MakeSyntheticPavingTexture(64, withMossyEdges: true);
            var woodTex = MakeSyntheticWoodPlanks(64);
            var pavingPm = PathPavingRules.MeasureTexture(pavingTex, 64);
            var woodPm = PathPavingRules.MeasureTexture(woodTex, 64);

            var levelFloor = new FoliageMeasures { Cut = false, Water = false, UprightShare = .08f, Triangles = 240 };
            var steepWall = new FoliageMeasures { Cut = false, Water = false, UprightShare = .78f, Triangles = 240 };

            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 20f, onWalkShare: .8f),
                Is.EqualTo(PathKind.PavedStone), "overgrown stone paving on walk mesh");
            Assert.That(PathPavingRules.Classify(steepWall, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 40f, onWalkShare: .8f),
                Is.EqualTo(PathKind.None), "vertical stone wall rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, woodPm, opaqueDepth: true, emissive: false, heightWorld: 10f, onWalkShare: .9f),
                Is.EqualTo(PathKind.None), "wooden planks/boardwalk rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 20f, onWalkShare: .02f),
                Is.EqualTo(PathKind.None), "off-path ledge/roof rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 600f, onWalkShare: .8f),
                Is.EqualTo(PathKind.None), "huge sky dome rejected");
            // Review: a prop's top (a clay pot in a hut) sits all on the walk mesh but is too small to walk on
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 8f,
                    onWalkShare: 1f, onWalkAreaM2: .6f),
                Is.EqualTo(PathKind.None), "small prop top on the walk mesh rejected");
            Assert.That(PathPavingRules.Classify(levelFloor, pavingPm, opaqueDepth: true, emissive: false, heightWorld: 20f,
                    onWalkShare: .8f, onWalkAreaM2: 60f),
                Is.EqualTo(PathKind.PavedStone), "a real path's area passes");
        }

        [Test]
        public void PathReliefRaisesStonesAndSinksJointsWithAlignedNormals()
        {
            var px = MakeSyntheticPavingTexture(64, withMossyEdges: false);
            var relief = PathRelief.Analyze(px, 64);

            Vector2 stoneCenter = new Vector2(8.5f / 64f, 8.5f / 64f);
            Vector2 mortarJoint = new Vector2(0.5f / 64f, 8.5f / 64f);
            Assert.That(relief.SampleHeight(stoneCenter), Is.GreaterThan(.65f), "stone centre should be raised");
            Assert.That(relief.SampleHeight(mortarJoint), Is.LessThan(.35f), "mortar joint should be sunk");
            Assert.That(relief.SampleJoint(stoneCenter), Is.LessThan(.05f), "stone top must have near-zero joint mask");
            Assert.That(relief.SampleJoint(mortarJoint), Is.GreaterThan(.60f), "mortar joint must have strong joint mask");

            Vector2 leftBevel = relief.SampleNormalXY(new Vector2(2.5f / 64f, 8.5f / 64f));
            Vector2 rightBevel = relief.SampleNormalXY(new Vector2(13.5f / 64f, 8.5f / 64f));
            Assert.That(leftBevel.x, Is.LessThan(-.15f), "left stone edge normal faces -u");
            Assert.That(rightBevel.x, Is.GreaterThan(.15f), "right stone edge normal faces +u");
        }

        // ---- Lane B113 (relief-strength): structure-aware relief & indoor/outdoor scaling ----

        private static Color32[] MakeSmoothSpeckledTile(int size = 64)
        {
            var px = new Color32[size * size];
            uint rng = 0x51a7b3u;
            for (int i = 0; i < px.Length; i++)
            {
                // Deterministic pseudo-Gaussian speckle (sigma ~0.04 on mid-grey smooth stone tile)
                float s = (FloraRng.Next(ref rng) + FloraRng.Next(ref rng) + FloraRng.Next(ref rng) - 1.5f) * 0.08f;
                byte v = (byte)Mathf.Clamp(Mathf.RoundToInt((.50f + s) * 255f), 0, 255);
                px[i] = new Color32(v, v, v, 255);
            }
            return px;
        }

        private static Color32[] MakeSmoothGradientTile(int size = 64)
        {
            var px = new Color32[size * size];
            uint rng = 0x91c34du;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Seamless slow painted shading gradient + slight stone grain
                    float grad = .50f + .16f * Mathf.Sin(x * (Mathf.PI * 2f / size))
                               + .08f * Mathf.Cos(y * (Mathf.PI * 2f / size));
                    float noise = (FloraRng.Next(ref rng) - .5f) * .04f;
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt((grad + noise) * 255f), 0, 255);
                    px[y * size + x] = new Color32(v, v, v, 255);
                }
            }
            return px;
        }

        private static Color32[] MakeEmbossedMotifTile(int size = 64)
        {
            var px = MakeSmoothSpeckledTile(size);
            float half = size * .5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half, dy = y - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    bool raised = Mathf.Abs(r - 15f) < 2.2f
                        || (Mathf.Abs(dx) < 1.8f && r < 15f)
                        || (Mathf.Abs(dy) < 1.8f && r < 15f);
                    bool groove = Mathf.Abs(r - 18f) < 1.3f || Mathf.Abs(r - 12f) < 1.3f;
                    if (raised) px[y * size + x] = new Color32(198, 194, 184, 255);
                    else if (groove) px[y * size + x] = new Color32(48, 46, 44, 255);
                }
            }
            return px;
        }

        [Test]
        public void ReliefStrengthFlattensSmoothSpeckleAndGradientsWhileKeepingJointsAndEmbossing()
        {
            var speckled = PathRelief.Analyze(MakeSmoothSpeckledTile(64), 64);
            var gradient = PathRelief.Analyze(MakeSmoothGradientTile(64), 64);
            var tiled = PathRelief.Analyze(MakeSyntheticPavingTexture(64, withMossyEdges: false), 64);
            var embossed = PathRelief.Analyze(MakeEmbossedMotifTile(64), 64);

            // 1. Smooth speckled tile & smooth gradient tile come out nearly flat
            Assert.That(speckled.MeanNormalMag, Is.LessThan(.02f), "smooth speckled tile must be near-flat");
            Assert.That(speckled.PeakNormalMag, Is.LessThan(.05f), "smooth speckled tile must have no strong noise spikes");
            Assert.That(gradient.MeanNormalMag, Is.LessThan(.02f), "smooth gradient tile must be near-flat");
            Assert.That(gradient.PeakNormalMag, Is.LessThan(.05f), "smooth gradient tile must have no strong gradient tilt");

            // 2. Tiled grid keeps crisp joints while keeping flat stone interiors smooth
            Assert.That(tiled.PeakNormalMag, Is.GreaterThan(.35f), "tiled grid must keep strong joint normals");
            Vector2 stoneCenterN = tiled.SampleNormalXY(new Vector2(8.5f / 64f, 8.5f / 64f));
            Assert.That(stoneCenterN.magnitude, Is.LessThan(.03f), "tiled grid stone interior stays smooth");

            // 3. Embossed motif on a smooth speckled tile keeps crisp motif edges while background stays flat
            Assert.That(embossed.PeakNormalMag, Is.GreaterThan(.30f), "embossed motif must keep strong relief at carved edges");
            Vector2 bgCornerN = embossed.SampleNormalXY(new Vector2(4.5f / 64f, 4.5f / 64f));
            Assert.That(bgCornerN.magnitude, Is.LessThan(.03f), "smooth tile background around embossed logo stays flat");

            // 4. Per-material strength scales well below R12's 1.45, falls on uniform tiles, and attenuates indoors
            Vector4 scaleSpeckOut = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, speckled, indoorFactor: 0f);
            Vector4 scaleSpeckIn = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, speckled, indoorFactor: 1f);
            Vector4 scaleEmbOut = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, embossed, indoorFactor: 0f);
            Vector4 scaleEmbIn = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, embossed, indoorFactor: 1f);
            Vector4 scaleTiledOut = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, tiled, indoorFactor: 0f);
            Vector4 scaleTiledIn = PathPavingRules.ComputeReliefScale(PathKind.PavedStone, tiled, indoorFactor: 1f);

            Assert.That(scaleTiledOut.x, Is.LessThanOrEqualTo(PathPavingRules.MaxPavedNormalScale + 1e-4f));
            Assert.That(scaleTiledOut.x, Is.LessThan(1.0f), "overall strength well below R12's 1.45");
            Assert.That(scaleSpeckOut.x, Is.LessThan(scaleEmbOut.x * .5f), "uniform smooth tile gets much lower scale than embossed");
            Assert.That(scaleSpeckIn.x, Is.LessThan(scaleSpeckOut.x * .7f), "indoor smooth tile gets less relief than outdoor");
            Assert.That(scaleEmbIn.x, Is.LessThan(scaleEmbOut.x), "indoor smooth embossed tile gets gentler scale than outdoor");
            // Rough stonework (high RoughStoneFactor) retains most of its relief even indoors
            Assert.That(scaleTiledIn.x / scaleTiledOut.x, Is.GreaterThan(scaleSpeckIn.x / scaleSpeckOut.x),
                "rough stone retains more relief indoors than smooth uniform tiles");
        }

        [Test]
        public void GeometricIndoorRuleDetectsCeilingOverWalkMeshWithoutRoomLists()
        {
            // Flat 10x10 m walk mesh at y = 0 (world units 0..100)
            var walkVerts = new[]
            {
                new Vector3(10, 0, 10), new Vector3(50, 0, 10), new Vector3(90, 0, 10),
                new Vector3(10, 0, 50), new Vector3(50, 0, 50), new Vector3(90, 0, 50),
                new Vector3(10, 0, 90), new Vector3(50, 0, 90), new Vector3(90, 0, 90),
            };
            var cells = PathPavingRules.BuildWalkCellMap(walkVerts);
            Assert.That(cells.Count, Is.EqualTo(9));

            // No ceiling -> 0 coverage -> outdoor
            var coveredNone = new HashSet<(int, int)>();
            Assert.That(PathPavingRules.ComputeIndoorFactor(hasSky: true, ceilingCoverage: 0f), Is.EqualTo(0f));
            Assert.That(PathPavingRules.ComputeIndoorFactor(hasSky: false, ceilingCoverage: 0f), Is.EqualTo(0f));

            // Solid ceiling slab at y = 60 (6 m above walk mesh) covering all walk cells
            var ceilVerts = new[]
            {
                new Vector3(0, 60, 0), new Vector3(100, 60, 0),
                new Vector3(100, 60, 100), new Vector3(0, 60, 100),
            };
            var ceilTris = new[] { 0, 1, 2, 0, 2, 3 };
            PathPavingRules.MarkCeilingTriangles(ceilVerts, ceilTris, Matrix4x4.identity, cells, coveredNone);
            float cov = coveredNone.Count / (float)cells.Count;
            Assert.That(cov, Is.GreaterThan(.95f), "ceiling slab over walk mesh covers all walk cells");
            Assert.That(PathPavingRules.ComputeIndoorFactor(hasSky: false, ceilingCoverage: cov), Is.GreaterThan(.95f),
                "no sky + full ceiling reads as indoor");

            // Outdoor room with sky and partial canopy/overhang (50% coverage) stays outdoor
            Assert.That(PathPavingRules.ComputeIndoorFactor(hasSky: true, ceilingCoverage: .50f), Is.EqualTo(0f));

            // Cloister with a sky renderer but a fully roofed walk area (95% coverage) reads as indoor
            Assert.That(PathPavingRules.ComputeIndoorFactor(hasSky: true, ceilingCoverage: .95f), Is.GreaterThan(.95f));

            // Wide 80 m x 80 m ceiling slab over an off-center walk corridor is NOT truncated at 16 cells
            var wideWalk = new[] { new Vector3(10, 0, 10), new Vector3(30, 0, 10), new Vector3(770, 0, 770) };
            var wideCells = PathPavingRules.BuildWalkCellMap(wideWalk);
            var wideCeilVerts = new[]
            {
                new Vector3(0, 80, 0), new Vector3(800, 80, 0),
                new Vector3(800, 80, 800), new Vector3(0, 80, 800),
            };
            var wideCovered = new HashSet<(int, int)>();
            PathPavingRules.MarkCeilingTriangles(wideCeilVerts, new[] { 0, 1, 2, 0, 2, 3 }, Matrix4x4.identity, wideCells, wideCovered);
            Assert.That(wideCovered.Count, Is.EqualTo(wideCells.Count), "wide 80 m ceiling covers off-center corridor cells");

            // Sloped roof (|ny| >= 0.50) evaluates height at each cell rather than triangle centroid
            var slopeWalk = new[] { new Vector3(10, 0, 50), new Vector3(90, 0, 50) };
            var slopeCells = PathPavingRules.BuildWalkCellMap(slopeWalk);
            // Roof rises linearly from y=10 at x=0 to y=50 at x=100: at x=10 y=14 (< 22, too low), at x=90 y=46 (>= 22, covered)
            var slopeVerts = new[]
            {
                new Vector3(0, 10, 0), new Vector3(100, 50, 0),
                new Vector3(100, 50, 100), new Vector3(0, 10, 100),
            };
            var slopeCovered = new HashSet<(int, int)>();
            PathPavingRules.MarkCeilingTriangles(slopeVerts, new[] { 0, 1, 2, 0, 2, 3 }, Matrix4x4.identity, slopeCells, slopeCovered);
            Assert.That(slopeCovered.Count, Is.EqualTo(1), "sloped roof covers only the cell where plane height >= 2.2 m");

            // Very tall ceiling (> 45 m above floor) is excluded from ceiling coverage
            var tallCeilVerts = new[]
            {
                new Vector3(0, 500, 0), new Vector3(100, 500, 0),
                new Vector3(100, 500, 100), new Vector3(0, 500, 100),
            };
            var tallCovered = new HashSet<(int, int)>();
            PathPavingRules.MarkCeilingTriangles(tallCeilVerts, new[] { 0, 1, 2, 0, 2, 3 }, Matrix4x4.identity, cells, tallCovered);
            Assert.That(tallCovered.Count, Is.EqualTo(0), "ceiling over 45 m above floor is excluded");
        }

        [Test]
        public void PathDetailSharesSourceWithoutCrossContaminatingScalesAndClearsCleanly()
        {
            var shader = Resources.Load<Shader>("FloraPathMap");
            Assert.That(shader, Is.Not.Null);
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false, true);
            var matPaved = new Material(shader);
            var matOvergrown = new Material(shader);
            FloraPathDetail? detail = null;
            try
            {
                var px = MakeSyntheticPavingTexture(64, withMossyEdges: false);
                tex.SetPixels32(px);
                tex.Apply(false, false);
                matPaved.SetTexture("_Tex", tex);
                matOvergrown.SetTexture("_Tex", tex);
                var relief = PathRelief.Analyze(px, 64);

                detail = new FloraPathDetail();
                var surfPaved = detail.GetOrCreate(matPaved, PathKind.PavedStone, relief, triangles: 120, indoorFactor: 0f);
                var surfOver = detail.GetOrCreate(matOvergrown, PathKind.OvergrownPath, relief, triangles: 120, indoorFactor: 0f);
                Assert.That(surfPaved, Is.Not.Null);
                Assert.That(surfOver, Is.Not.Null);
                Assert.That(surfPaved!.PathMat, Is.Not.SameAs(surfOver!.PathMat));
                Assert.That(surfPaved.PathMat.GetVector("_PathReliefScale").x,
                    Is.GreaterThan(surfOver.PathMat.GetVector("_PathReliefScale").x + .1f),
                    "two materials sharing one source texture keep distinct per-material relief scales");
                Assert.That(detail.MaterialCount, Is.EqualTo(2));

                detail.Clear();
                Assert.That(detail.MaterialCount, Is.EqualTo(0));
                Assert.That(detail.UniqueBakedCount, Is.EqualTo(0));
                Assert.That(detail.MeanNormalScale, Is.EqualTo(0f));
                Assert.That(detail.MaxNormalScale, Is.EqualTo(0f));
            }
            finally
            {
                detail?.Dispose();
                Object.DestroyImmediate(matPaved);
                Object.DestroyImmediate(matOvergrown);
                Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void JointFinderPlacesTuftsOnlyInJointsNeverOnStoneTops()
        {
            var px = MakeSyntheticPavingTexture(64, withMossyEdges: false);
            var relief = PathRelief.Analyze(px, 64);

            // Flat 10x10 m paving quad (100x100 world units) with UV 0..2 so blocks & joints tile cleanly
            var verts = new[]
            {
                new Vector3(0, 0, 0), new Vector3(0, 0, 10),
                new Vector3(10, 0, 0), new Vector3(10, 0, 10),
            };
            var norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            var uvs = new[] { new Vector2(0, 0), new Vector2(0, 2), new Vector2(2, 0), new Vector2(2, 2) };
            var tris = new[] { 0, 1, 2, 2, 1, 3 };
            var root = Matrix4x4.Scale(Vector3.one * 10f);

            var tufts = new List<FloraJointPlants.JointItem>();
            var moss = new List<FloraJointPlants.JointItem>();
            var ferns = new List<FloraJointPlants.JointItem>();
            FloraJointPlants.Scatter(verts, uvs, null, norms, tris, root, relief, PathKind.PavedStone,
                density: 80f, floor: null, waterLevel: null, groundFilter: null, budget: 2000, tufts, moss, ferns);

            int total = tufts.Count + moss.Count + ferns.Count;
            Assert.That(total, Is.GreaterThan(40), "should place tufts/moss/ferns in the synthetic joints");

            void CheckAll(List<FloraJointPlants.JointItem> list, string kindName)
            {
                foreach (var it in list)
                {
                    float h = relief.SampleHeight(it.Uv);
                    float j = relief.SampleJoint(it.Uv);
                    Assert.That(h, Is.LessThanOrEqualTo(FloraJointPlants.MaxStoneTopHeight), $"{kindName} landed on raised stone top");
                    Assert.That(j, Is.GreaterThanOrEqualTo(FloraJointPlants.MinJointMask), $"{kindName} outside joint mask");
                }
            }
            CheckAll(tufts, "tuft");
            CheckAll(moss, "moss");
            CheckAll(ferns, "fern");

            // Walking-line center (edgeFactor=0) produces strictly fewer plants than path edges (edgeFactor=0.9) and no ferns
            uint rngA = 12345u, rngB = 12345u;
            int centerHits = 0, edgeHits = 0;
            Vector2 jointUv = new Vector2(0.5f / 64f, 8.5f / 64f);
            for (int i = 0; i < 400; i++)
            {
                if (FloraJointPlants.EvaluateJointSample(relief, jointUv, edgeFactor: 0f, PathKind.PavedStone, ref rngA, out int k, out _))
                {
                    Assert.That(k, Is.Not.EqualTo(2), "no ferns in the middle of the walking line");
                    centerHits++;
                }
                if (FloraJointPlants.EvaluateJointSample(relief, jointUv, edgeFactor: .9f, PathKind.PavedStone, ref rngB, out _, out _))
                    edgeHits++;
            }
            Assert.That(edgeHits, Is.GreaterThan(centerHits * 2), "path edges should be much denser than walking center");
        }

        // ---- Lane B126 (indoor-tufts): room-level natural + indoor gate for joint plants ----

        [Test]
        public void JointPlantRoomRuleClearsIndoorsAndTownsAndPreservesOpenNaturalRooms()
        {
            // 1. Open natural outdoor room (e.g. Kilika woods, Besaid village, Mi'ihen road): full density (1.0)
            float openNatural = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: 0f);
            Assert.That(openNatural, Is.EqualTo(1f), "open natural outdoor room keeps exact 1.0 density");

            // 2. Enclosed indoor temple/cloister (not natural, indoorFactor = 1): strictly 0
            float indoorTemple = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: false, indoorFactor: 1f);
            Assert.That(indoorTemple, Is.EqualTo(0f), "indoor temple gets zero joint plants");

            // 3. Enclosed indoor room that still passes IsNaturalRoom (e.g. green indoor floor/carpet): strictly 0
            float indoorNatural = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: 1f);
            float nearFullIndoor = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: PathPavingRules.MaxJointPlantIndoorFactor);
            Assert.That(indoorNatural, Is.EqualTo(0f), "enclosed indoor room gets zero even if naturalRoom=true");
            Assert.That(nearFullIndoor, Is.EqualTo(0f), "indoor factor at or above MaxJointPlantIndoorFactor drops to zero");

            // 4. Open town, harbour, ship deck or marble plaza (naturalRoom=false, indoorFactor=0): strictly 0
            float townPlaza = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: false, indoorFactor: 0f);
            Assert.That(townPlaza, Is.EqualTo(0f), "non-natural town/ship/plaza gets zero joint plants");

            // 5. Partly covered natural room (0 < indoorFactor < MaxJointPlantIndoorFactor): smooth taper
            float lowCover = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: .20f);
            float midCover = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: .50f);
            float highCover = PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: .75f);
            Assert.That(lowCover, Is.LessThan(1f).And.GreaterThan(midCover), "more enclosure strictly lowers density");
            Assert.That(midCover, Is.GreaterThan(highCover).And.GreaterThan(0f), "partly covered keeps reduced density");
            Assert.That(highCover, Is.GreaterThan(0f).And.LessThan(.25f), "near-threshold enclosure is sparse");

            // 6. ComputeData end-to-end: scale 0 returns null (0 items, 0 work); scale 1 matches full; partial scale reduces items
            var px = MakeSyntheticPavingTexture(64, withMossyEdges: false);
            var relief = PathRelief.Analyze(px, 64);
            var sources = new List<FloraJointPlants.ExtractedPathSource>
            {
                new FloraJointPlants.ExtractedPathSource
                {
                    MaterialIndex = 0,
                    Verts = new[]
                    {
                        new Vector3(0, 0, 0), new Vector3(0, 0, 10),
                        new Vector3(10, 0, 0), new Vector3(10, 0, 10),
                    },
                    Norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                    Uvs = new[] { new Vector2(0, 0), new Vector2(0, 2), new Vector2(2, 0), new Vector2(2, 2) },
                    Cols = System.Array.Empty<Color>(),
                    Tris = new[] { 0, 1, 2, 2, 1, 3 },
                    ToWorld = Matrix4x4.Scale(Vector3.one * 10f),
                    Kind = PathKind.PavedStone,
                    Relief = relief,
                },
            };

            var indoorData = FloraJointPlants.ComputeData(sources, floor: null, waterLevel: null, highQuality: true,
                densityScale: PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: false, indoorFactor: 1f));
            Assert.That(indoorData, Is.Null, "indoor densityScale=0 short-circuits to null");

            var townData = FloraJointPlants.ComputeData(sources, floor: null, waterLevel: null, highQuality: true,
                densityScale: PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: false, indoorFactor: 0f));
            Assert.That(townData, Is.Null, "town densityScale=0 short-circuits to null");

            var fullData = FloraJointPlants.ComputeData(sources, floor: null, waterLevel: null, highQuality: true,
                densityScale: PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: 0f));
            Assert.That(fullData, Is.Not.Null);
            int fullCount = fullData!.TuftCount + fullData.MossCount + fullData.FernCount;
            Assert.That(fullCount, Is.GreaterThan(40), "open natural room keeps full joint plant scatter");

            var partialData = FloraJointPlants.ComputeData(sources, floor: null, waterLevel: null, highQuality: true,
                densityScale: PathPavingRules.ComputeJointPlantDensityScale(naturalRoom: true, indoorFactor: .425f));
            Assert.That(partialData, Is.Not.Null);
            int partialCount = partialData!.TuftCount + partialData.MossCount + partialData.FernCount;
            Assert.That(partialCount, Is.GreaterThan(0).And.LessThan(fullCount),
                "partly covered natural room produces fewer joint plants than open outdoor room");
        }

        [Test]
        public void VinePlacementHangsFromSurfacesClearsWalkPathHeadroomAndNeverFloats()
        {
            var floor = MakeFlatWalkFloor(200f);
            var walkCentre = FFXU.Runtime.RoomMap.MapData.World(100, 0, 100);
            float floorY = floor.SampleField(walkCentre.x, walkCentre.z).y;

            // 1. Over the walk path: an overhead branch at +60 (6 m) can hang at most 60 - 36 = 24 world units
            Vector3 highBranch = new Vector3(walkCentre.x, floorY + 60f, walkCentre.z);
            float len = FloraVines.SafeHangingLength(highBranch, desiredLength: 50f, floor, waterLevel: null);
            Assert.That(len, Is.GreaterThanOrEqualTo(FloraVines.MinHangingLength));
            Assert.That(highBranch.y - len, Is.GreaterThanOrEqualTo(floorY + FloraVines.WalkPathMinHeadroom - 1e-3f),
                "hanging vine over walk path must preserve full head room");

            // 2. Low branch right over walk path (+40 = 4 m): available headroom (40 - 36 = 4) < MinHangingLength -> rejected
            Vector3 lowBranch = new Vector3(walkCentre.x, floorY + 40f, walkCentre.z);
            Assert.That(FloraVines.SafeHangingLength(lowBranch, desiredLength: 30f, floor, waterLevel: null), Is.EqualTo(0f),
                "low branch over walk path must not drop vines into character head room");

            // 3. Catenary spanning across the walk path clears headroom at its sagging midpoint
            Vector3 catA = new Vector3(walkCentre.x - 25f, floorY + 58f, walkCentre.z);
            Vector3 catB = new Vector3(walkCentre.x + 25f, floorY + 58f, walkCentre.z);
            Assert.IsTrue(FloraVines.TryFitCatenary(catA, catB, floor, waterLevel: null, out float sag));
            Assert.That(58f - sag, Is.GreaterThanOrEqualTo(FloraVines.WalkPathMinHeadroom - 1e-3f),
                "catenary sag midpoint must clear walk path head room");

            // 4. Low catenary directly over the walk path is rejected
            Vector3 lowA = new Vector3(walkCentre.x - 25f, floorY + 38f, walkCentre.z);
            Vector3 lowB = new Vector3(walkCentre.x + 25f, floorY + 38f, walkCentre.z);
            Assert.IsFalse(FloraVines.TryFitCatenary(lowA, lowB, floor, waterLevel: null, out _));

            // 5. Climbing vine hugs a vertical wall and stops cleanly when the wall ends (never floats into empty air)
            var wallTris = new List<FloraVines.SteepTri>();
            for (int row = 0; row < 5; row++)
            {
                float y0 = row * 6f, y1 = y0 + 6f;
                var a = new Vector3(0, y0, 0); var b = new Vector3(10, y0, 0);
                var c = new Vector3(10, y1, 0); var d = new Vector3(0, y1, 0);
                wallTris.Add(new FloraVines.SteepTri { A = a, B = b, C = c, Normal = Vector3.back, Centre = (a + b + c) / 3f, Colour = Color.white, Area = 30f });
                wallTris.Add(new FloraVines.SteepTri { A = a, B = c, C = d, Normal = Vector3.back, Centre = (a + c + d) / 3f, Colour = Color.white, Area = 30f });
            }
            const float cell = 18f;
            var grid = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < wallTris.Count; i++)
            {
                var ctr = wallTris[i].Centre;
                var key = (Mathf.FloorToInt(ctr.x / cell), Mathf.FloorToInt(ctr.y / cell), Mathf.FloorToInt(ctr.z / cell));
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                list.Add(i);
            }
            uint rng = 777u;
            Assert.IsTrue(FloraVines.TryTraceClimbing(wallTris[0], grid, wallTris, cell, ref rng, out var vine));
            Assert.That(vine.Points.Count, Is.GreaterThanOrEqualTo(4));
            foreach (var pt in vine.Points)
            {
                Assert.That(pt.y, Is.LessThanOrEqualTo(30.5f), "climbing vine stops at wall top and never floats above it");
                Assert.That(Mathf.Abs(pt.z - (-.35f)), Is.LessThan(.5f), "climbing vine stays flush against wall surface");
            }

            // 6. Sheltered woods grow vines; open coastal beaches, towns and harbours do not
            Assert.That(FloraVines.ShouldPopulate("/map/klyt/klyt00/", 4000, 12), Is.True);
            Assert.That(FloraVines.ShouldPopulate("/map/mcfr/mcfr00/", 2000, 4), Is.True);
            Assert.That(FloraVines.ShouldPopulate("/map/bsil/bsil00/", 7500, 10), Is.False, "open sandy beach excluded");
            Assert.That(FloraVines.ShouldPopulate("/map/ptkl/ptkl13/", 4000, 12), Is.False, "harbour town excluded");
            Assert.That(FloraVines.ShouldPopulate("/map/luca/luca00/", 4000, 12), Is.False, "city excluded");
        }

        [Test]
        public void VinesAndPathDetailSettingsFollowLiveLookAndGraphicsRows()
        {
            var prefs = UserSettings.Current;
            bool savedLook = prefs.ClassicLook, savedVines = prefs.Vines, savedPath = prefs.PathDetail;
            GameObject? host = null;
            PauseView? view = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                prefs.ClassicLook = false;
                prefs.Vines = true;
                prefs.PathDetail = true;
                Assert.That(FoliageRuntime.VinesEffective(prefs), Is.True);
                Assert.That(FoliageRuntime.PathDetailEffective(prefs), Is.True);

                host = new GameObject("R12 options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Vines", out string vOn), Is.True);
                Assert.That(vOn, Does.Contain("On"));
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Path detail", out string pOn), Is.True);
                Assert.That(pOn, Does.Contain("On"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Vines", 1), Is.True);
                Assert.That(prefs.Vines, Is.False);
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Path detail", 1), Is.True);
                Assert.That(prefs.PathDetail, Is.False);

                prefs.Vines = true;
                prefs.PathDetail = true;
                LiveLook.Toggle("test");
                options.LookChanged(true);
                Assert.That(FoliageRuntime.VinesEffective(prefs), Is.False);
                Assert.That(FoliageRuntime.PathDetailEffective(prefs), Is.False);
                foreach (var row in new[] { "Vines", "Path detail" })
                {
                    Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, row, out bool en, out bool grey), Is.True, row);
                    Assert.That(en, Is.False, $"{row} disabled in Classic");
                    Assert.That(grey, Is.True, $"{row} greyed in Classic");
                }
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Vines", 1), Is.True);
                Assert.That(prefs.Vines, Is.True, "Classic blocks Vines mutation");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Path detail", 1), Is.True);
                Assert.That(prefs.PathDetail, Is.True, "Classic blocks Path detail mutation");
            }
            finally
            {
                prefs.ClassicLook = savedLook;
                prefs.Vines = savedVines;
                prefs.PathDetail = savedPath;
                view?.Dispose();
                if (host != null) Object.DestroyImmediate(host);
            }
        }
    }
}
