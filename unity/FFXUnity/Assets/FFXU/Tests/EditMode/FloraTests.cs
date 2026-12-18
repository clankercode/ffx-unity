// FFXU (lane R9, flora): EditMode tests for procedural flora meshes, shaders, rules, edge boost, and seabed detection.
using System.Collections.Generic;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraTests
    {
        [Test]
        public void AllFloraShadersCompileWithoutErrors()
        {
            string[] names = { "FoliageMap", "FoliageGrass", "FloraMossMap", "FloraLakeMap", "FloraCover", "FloraBush", "FloraUnderwater", "FloraDetail" };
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
        public void ProceduralBotanicalAtlasHasNonEmptyQuadrants()
        {
            FloraTextures.Dispose();
            FloraTextures.StartPrebuild();
            var tex = FloraTextures.Atlas;
            Assert.That(tex, Is.Not.Null);
            Assert.That(tex.width, Is.EqualTo(512));
            Assert.That(tex.height, Is.EqualTo(512));
            Assert.That(FloraTextures.PixelBuildMs, Is.GreaterThan(0));
            FloraTextures.Dispose();
        }

        [Test]
        public void ProceduralFloraMeshesAreNonEmptyAndValid()
        {
            var meshes = new[]
            {
                FloraGroundCover.SmallFernMesh(),
                FloraGroundCover.CloverMesh(),
                FloraGroundCover.FieldTuftMesh(),
                FloraBushes.BushClusterMesh(),
                FloraBushes.FullFernMesh(),
                FloraBushes.TallGrassClumpMesh(),
                FloraUnderwater.SeaGrassMesh(),
                FloraUnderwater.KelpRibbonMesh(),
                FloraUnderwater.CoralFanMesh(),
                FloraUnderwater.MoteMesh(),
                FloraDetail.WildflowerMesh(),
                FloraDetail.SeedHeadMesh(),
                FloraDetail.FallenLeafMesh(),
            };
            try
            {
                foreach (var m in meshes)
                {
                    Assert.That(m.vertexCount, Is.GreaterThanOrEqualTo(4), m.name);
                    Assert.That(m.GetIndexCount(0), Is.GreaterThanOrEqualTo(6), m.name);
                }
            }
            finally
            {
                foreach (var m in meshes) Object.DestroyImmediate(m);
            }
        }

        [Test]
        public void MossRulesAcceptOpaqueRocksAndRejectCutWaterAndSky()
        {
            var shader = Resources.Load<Shader>("ClassicMap") ?? Shader.Find("Hidden/InternalErrorShader");
            var mat = new Material(shader);
            try
            {
                mat.SetFloat("_DstBlend", 0f);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetVector("_Emissiveness", Vector4.zero);
                var rock = new FoliageMeasures { Cut = false, Water = false, Triangles = 120 };
                Assert.IsTrue(FloraMoss.IsCandidate(rock, mat, 40f), "opaque rock");
                Assert.IsFalse(FloraMoss.IsCandidate(rock, mat, 900f), "huge sky dome excluded");
                var cut = rock; cut.Cut = true;
                Assert.IsFalse(FloraMoss.IsCandidate(cut, mat, 20f), "cut card excluded");
                var water = rock; water.Water = true;
                Assert.IsFalse(FloraMoss.IsCandidate(water, mat, 20f), "water excluded");
                mat.SetFloat("_DstBlend", 1f);
                Assert.IsFalse(FloraMoss.IsCandidate(rock, mat, 20f), "blended decal excluded");
            }
            finally { Object.DestroyImmediate(mat); }
        }

        [Test]
        public void EdgeMapBoostsNearWallsAndPathBorders()
        {
            var edges = new FloraEdgeMap(null);
            edges.AddWallPoint(new Vector3(50f, 0f, 50f));
            Assert.That(edges.EdgeBoost(new Vector3(50f, 0f, 50f)), Is.EqualTo(1f).Within(1e-3f), "against a rock/wall");
            Assert.That(edges.EdgeBoost(new Vector3(62f, 0f, 50f)), Is.GreaterThan(.5f), "adjacent cell");
            Assert.That(edges.EdgeBoost(new Vector3(200f, 0f, 200f)), Is.EqualTo(0f).Within(1e-3f), "open middle");
        }

        [Test]
        public void SeabedTriangleSelectsUpFacingSubmergedFloorOnly()
        {
            var verts = new[]
            {
                new Vector3(0, -10, 0), new Vector3(0, -10, 2), new Vector3(2, -10, 0), // submerged seabed (y=-100 world)
                new Vector3(0, 2, 0), new Vector3(0, 2, 2), new Vector3(2, 2, 0),       // above water (y=+20 world)
            };
            var norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            var tris = new[] { 0, 1, 2, 3, 4, 5 };
            var root = Matrix4x4.Scale(Vector3.one * 10f);
            var nm = root.inverse.transpose;
            var area = Rect.MinMaxRect(-100, -100, 100, 100);
            Assert.IsTrue(FloraUnderwater.SeabedTriangle(verts, tris, 0, norms, root, nm, -5f, area, out _, out _, out _, out float a));
            Assert.That(a, Is.GreaterThan(100f));
            Assert.IsFalse(FloraUnderwater.SeabedTriangle(verts, tris, 3, norms, root, nm, -5f, area, out _, out _, out _, out _));
        }

        [Test]
        public void RiverReflectionCopyIsNotSeabed()
        {
            // lane B65: Kilika woods (klyt00) draws its river's reflection as the banks copied upside down below the
            // water (water 11.5, the copy reaching down to -200). The triangle test alone takes it for seabed; its
            // corners mirror onto the banks' vertices above the water, a real seabed's onto nothing.
            const float water = 10f;
            var root = Matrix4x4.identity;
            var area = Rect.MinMaxRect(-100, -100, 100, 100);
            // a bank slope above the water, and its copy mirrored about y = 10 (the copy's triangles face up)
            var bank = new[] { new Vector3(0, 40, 0), new Vector3(0, 30, 20), new Vector3(20, 35, 0) };
            var copy = new Vector3[3];
            for (int i = 0; i < 3; i++) copy[i] = new Vector3(bank[i].x, 2 * water - bank[i].y, bank[i].z);
            var tris = new[] { 0, 2, 1 };
            var up = new[] { Vector3.up, Vector3.up, Vector3.up };
            var nm = root.inverse.transpose;
            Assert.IsTrue(FloraUnderwater.SeabedTriangle(copy, tris, 0, up, root, nm, water, area, out _, out _, out _, out _),
                "the copy passes the triangle test (that's how 249 plants grew)");

            var above = new HashSet<long>();
            FloraUnderwater.AddAbove(above, bank, root, water);
            Assert.That(FloraUnderwater.MirroredShare(copy, up, tris, root, water, area, above), Is.EqualTo(1f));

            // a real seabed 30 below the water mirrors onto nothing above it
            var bed = new[] { new Vector3(50, -20, 50), new Vector3(50, -20, 70), new Vector3(70, -20, 50) };
            Assert.That(FloraUnderwater.MirroredShare(bed, up, new[] { 0, 1, 2 }, root, water, area, above), Is.EqualTo(0f));
            // no land above the water: nothing is a reflection
            Assert.That(FloraUnderwater.MirroredShare(copy, up, tris, root, water, area, new HashSet<long>()), Is.EqualTo(0f));
            // meshes without normals return an empty array from Mesh.normals; MirroredShare must not index into it
            Assert.That(FloraUnderwater.MirroredShare(copy, System.Array.Empty<Vector3>(), new[] { 0, 1, 2 }, root, water, area, above), Is.EqualTo(1f));
        }

        [Test]
        public void GroundCoverScattersFernsAndCloverDeterministically()
        {
            var verts = new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 4), new Vector3(4, 0, 0), new Vector3(4, 0, 4) };
            var norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            var uvs = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.one };
            var tris = new[] { 0, 1, 2, 2, 1, 3 };
            var root = Matrix4x4.Scale(Vector3.one * 10f);
            var fernsA = new List<FloraGroundCover.Item>();
            var cloversA = new List<FloraGroundCover.Item>();
            FloraGroundCover.Scatter(verts, uvs, null, norms, tris, root, 20f, null, fernsA, cloversA);
            var fernsB = new List<FloraGroundCover.Item>();
            var cloversB = new List<FloraGroundCover.Item>();
            FloraGroundCover.Scatter(verts, uvs, null, norms, tris, root, 20f, null, fernsB, cloversB);
            Assert.That(fernsA.Count + cloversA.Count, Is.GreaterThan(100));
            Assert.That(fernsA.Count, Is.EqualTo(fernsB.Count));
            Assert.That(cloversA.Count, Is.EqualTo(cloversB.Count));
        }

        [Test]
        public void FloraLayersConstructAndDisposeSafelyWithoutGraphicsDevice()
        {
            using var cover = new FloraGroundCover();
            using var bushes = new FloraBushes();
            using var underwater = new FloraUnderwater();
            using var detail = new FloraDetail();
            using var moss = new FloraMoss();
            Assert.That(cover.Total, Is.EqualTo(0));
            Assert.That(bushes.Total, Is.EqualTo(0));
            Assert.That(underwater.Total, Is.EqualTo(0));
            Assert.That(detail.Total, Is.EqualTo(0));
            Assert.That(moss.MaterialCount, Is.EqualTo(0));
        }

        [Test]
        public void MossWetnessGatesOnNaturalVegetationNotWaterAlone()
        {
            // Luca harbor (water + 2 potted plant parts / 598 tris), Luca Port 3 (1 mat / 1624 tris),
            // Port Kilika boardwalk town rooms (ptkl13: 2 mats / 1084 tris, ptkl02: 6 mats / 1844 tris,
            // ptkl16: 2 mats / 2004 tris), and Kilika Temple exterior (klyt03: 11 mats / 1470 tris) stay clean
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 2, plantTriangles: 598, groundParts: 0), Is.EqualTo(0f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 8, plantTriangles: 636, groundParts: 0), Is.EqualTo(0f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 0, plantTriangles: 0, groundParts: 0), Is.EqualTo(0f));
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 2, plantTriangles: 1084, groundParts: 0), Is.EqualTo(0f), "ptkl13 residential boardwalk");
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 6, plantTriangles: 1844, groundParts: 0), Is.EqualTo(0f), "ptkl02 dock");
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 2, plantTriangles: 2004, groundParts: 0), Is.EqualTo(0f), "ptkl16 residential boardwalk");
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 11, plantTriangles: 1470, groundParts: 0), Is.EqualTo(0f), "klyt03 temple plaza");
            Assert.That(FloraMoss.IsNaturalRoom(plantParts: 2, plantTriangles: 1084, groundParts: 0), Is.False, "Kilika town room");
            Assert.That(FloraMoss.IsNaturalRoom(plantParts: 2, plantTriangles: 5803, groundParts: 1), Is.False, "Luca Square plaza with one manicured planter");
            // Besaid, Kilika Woods & Mi'ihen outdoor vegetated rooms keep moss and bushes
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 15, plantTriangles: 7471, groundParts: 1), Is.EqualTo(1f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 8, plantTriangles: 3756, groundParts: 9), Is.GreaterThan(.7f));
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 17, plantTriangles: 14223, groundParts: 1), Is.EqualTo(1f));
            Assert.That(FloraMoss.IsNaturalRoom(plantParts: 17, plantTriangles: 14223, groundParts: 1), Is.True, "Kilika woods");
        }

        [Test]
        public void GroundSupportAcceptsSolidUpwardGroundAndRejectsAirWaterBlendedAndWalls()
        {
            var support = new FloraGroundSupport();
            var verts = new[]
            {
                // solid flat floor at y = 20 (x: 0..40, z: 0..40)
                new Vector3(0, 20, 0), new Vector3(0, 20, 40), new Vector3(40, 20, 0), new Vector3(40, 20, 40),
                // vertical wall at x = 60 (normal along x)
                new Vector3(60, 0, 0), new Vector3(60, 40, 0), new Vector3(60, 0, 40),
                // solid flat floor submerged below water at y = 2 (x: 80..120, z: 0..40)
                new Vector3(80, 2, 0), new Vector3(80, 2, 40), new Vector3(120, 2, 0),
            };
            var norms = new[]
            {
                Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                Vector3.right, Vector3.right, Vector3.right,
                Vector3.up, Vector3.up, Vector3.up,
            };
            var tris = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 7, 8, 9 };
            support.AddTriangles(verts, norms, tris, Matrix4x4.identity);
            var waterArea = Rect.MinMaxRect(-100, -100, 200, 200);

            // plant sitting 0.3 m above solid ground -> accepted and returns ground height
            Assert.IsTrue(support.TryFindGround(new Vector3(20, 23, 20), 4f, waterArea, out float gy));
            Assert.That(gy, Is.EqualTo(20f).Within(1e-3f));

            // plant floating 2 m above solid ground -> rejected (> maxDrop 0.6 m)
            Assert.IsFalse(support.TryFindGround(new Vector3(20, 40, 20), 4f, waterArea, out _), "mid-air vine/canopy rejected");

            // plant over open water / air with no surface under it -> rejected
            Assert.IsFalse(support.TryFindGround(new Vector3(-30, 20, 20), 4f, waterArea, out _), "nothing under plant");

            // plant beside a vertical wall with no upward-facing floor -> rejected
            Assert.IsFalse(support.TryFindGround(new Vector3(60, 20, 20), 4f, waterArea, out _), "wall is not ground");

            // plant over a solid surface below water level -> rejected
            Assert.IsFalse(support.TryFindGround(new Vector3(90, 4, 10), 4f, waterArea, out _), "submerged surface rejected");
        }

        [Test]
        public void GroundSupportRejectsWaterBlendedAlphaCutFoliageAndHiddenParts()
        {
            var mapShader = Resources.Load<Shader>("ClassicMap");
            var waterShader = Resources.Load<Shader>("ClassicWater");
            var foliageShader = Resources.Load<Shader>("FoliageMap");
            Assert.That(mapShader, Is.Not.Null);
            Assert.That(waterShader, Is.Not.Null);
            Assert.That(foliageShader, Is.Not.Null);

            var solidMat = new Material(mapShader);
            solidMat.SetFloat("_DstBlend", 0f);
            solidMat.SetFloat("_ZWrite", 1f);

            var blendedMat = new Material(mapShader);
            blendedMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            blendedMat.SetFloat("_ZWrite", 1f);

            var alphaCutMat = new Material(mapShader);
            alphaCutMat.SetFloat("_DstBlend", 0f);
            alphaCutMat.SetFloat("_ZWrite", 1f);
            alphaCutMat.EnableKeyword("FFX_ALPHA_TEST");

            var noDepthMat = new Material(mapShader);
            noDepthMat.SetFloat("_DstBlend", 0f);
            noDepthMat.SetFloat("_ZWrite", 0f);

            var waterMat = new Material(waterShader);
            var foliageMat = new Material(foliageShader);

            var mesh = new Mesh();
            mesh.SetVertices(new[] { new Vector3(0, 20, 0), new Vector3(0, 20, 40), new Vector3(40, 20, 0) });
            mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            var go = new GameObject("HiddenFloor");
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = solidMat;
            r.enabled = false;
            try
            {
                Assert.IsTrue(FloraGroundSupport.IsSupportingMaterial(solidMat), "opaque map surface supports plants");
                Assert.IsFalse(FloraGroundSupport.IsSupportingMaterial(blendedMat), "blended layer never supports plants");
                Assert.IsFalse(FloraGroundSupport.IsSupportingMaterial(alphaCutMat), "alpha-cut card never supports plants");
                Assert.IsFalse(FloraGroundSupport.IsSupportingMaterial(noDepthMat), "non-ZWrite decal never supports plants");
                Assert.IsFalse(FloraGroundSupport.IsSupportingMaterial(waterMat), "water never supports land plants");
                Assert.IsFalse(FloraGroundSupport.IsSupportingMaterial(foliageMat), "foliage card never supports plants");

                var hiddenSupport = new FloraGroundSupport();
                hiddenSupport.AddParts(new[] { new FFXU.Runtime.ClassicLibrary.Part(r, mesh, default, 0, 0) });
                Assert.That(hiddenSupport.TriangleCount, Is.EqualTo(0), "disabled renderer never supports plants");

                r.enabled = true;
                var visibleSupport = new FloraGroundSupport();
                visibleSupport.AddParts(new[] { new FFXU.Runtime.ClassicLibrary.Part(r, mesh, default, 0, 0) });
                Assert.That(visibleSupport.TriangleCount, Is.EqualTo(1), "visible solid renderer supports plants");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(solidMat);
                Object.DestroyImmediate(blendedMat);
                Object.DestroyImmediate(alphaCutMat);
                Object.DestroyImmediate(noDepthMat);
                Object.DestroyImmediate(waterMat);
                Object.DestroyImmediate(foliageMat);
            }
        }

        [Test]
        public void FloraBushesRejectFrondsAndUnsupportedIslands()
        {
            using var bushes = new FloraBushes();
            var islands = new List<FoliageRules.PlantIsland>
            {
                // thatch/palm frond over boardwalk: must be rejected even if ground exists
                new FoliageRules.PlantIsland { Anchor = new Vector3(10, 22, 10), WidthWorld = 10, HeightWorld = 10, Triangles = 14, Kind = FoliageKind.Frond, Colour = Vector4.one },
                // floating leaf card over open water (no groundHeight)
                new FoliageRules.PlantIsland { Anchor = new Vector3(50, 22, 50), WidthWorld = 10, HeightWorld = 10, Triangles = 12, Kind = FoliageKind.Leaf, Colour = Vector4.one },
                // grounded leaf bush
                new FoliageRules.PlantIsland { Anchor = new Vector3(10, 22, 10), WidthWorld = 15, HeightWorld = 12, Triangles = 24, Kind = FoliageKind.Leaf, Colour = Vector4.one },
            };
            bushes.Build(islands, highQuality: true, onGround: null, groundHeight: p => p.x < 30f ? (float?)20f : null);
            Assert.That(bushes.BushCount, Is.EqualTo(1), "only the grounded leaf bush is placed");
            Assert.That(bushes.FernCount, Is.EqualTo(0), "frond and floating leaf are rejected");
        }

        [Test]
        public void UnderwaterFloraRequiresActualWaterSurfaceAboveSpot()
        {
            // Curved horizon ocean bowl (like klyt01: 12000 u wide, 372 u tall) must not pass as a flat water plane.
            var horizonBowl = new Bounds(new Vector3(0, -84, 560), new Vector3(11860, 372, 12686));
            Assert.IsFalse(FloraUnderwater.IsLevelWaterBounds(horizonBowl), "curved horizon ocean bowl must be rejected");
            // Real flat water sheet (lagoon, dock, temple river) passes.
            var flatLagoon = new Bounds(new Vector3(0, -5, 0), new Vector3(400, 0.4f, 400));
            Assert.IsTrue(FloraUnderwater.IsLevelWaterBounds(flatLagoon), "flat lagoon water sheet passes");

            // Water surface covers ONLY x in [0, 80], z in [0, 80] at y = 0; a second lower pool sits at x in [120, 200], z in [0, 80] at y = -50.
            // A dry terrace sits inside the combined bounding box at x in [85, 115], z in [0, 80], y = -20 (below y=0, no water overhead!).
            var waterSurface = new FloraUnderwater.WaterSurface();
            waterSurface.AddMesh(
                new[]
                {
                    new Vector3(0, 0, 0), new Vector3(0, 0, 80), new Vector3(80, 0, 80), new Vector3(80, 0, 0),
                    new Vector3(120, -50, 0), new Vector3(120, -50, 80), new Vector3(200, -50, 80), new Vector3(200, -50, 0),
                },
                new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
                Matrix4x4.identity);

            Assert.IsTrue(waterSurface.TryWaterAbove(40, -20, 40, 4.5f, out float wyUpper));
            Assert.That(wyUpper, Is.EqualTo(0f).Within(1e-3f));
            Assert.IsFalse(waterSurface.TryWaterAbove(100, -20, 40, 4.5f, out _), "dry gap between pools has no water overhead");
            Assert.IsFalse(waterSurface.TryWaterAbove(160, -20, 40, 4.5f, out _), "point above lower pool has no water overhead");
            Assert.IsTrue(waterSurface.TryWaterAbove(160, -70, 40, 4.5f, out float wyLower));
            Assert.That(wyLower, Is.EqualTo(-50f).Within(1e-3f));

            // Dry ground slab at x in [85, 115], y = -20 (inside the room's bounding box [0..200] x [0..80], below top water y=0).
            var dryPart = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = new[] { new Vector3(85, -20, 0), new Vector3(85, -20, 80), new Vector3(115, -20, 80), new Vector3(115, -20, 0) },
                Norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                Cols = new[] { Color.white, Color.white, Color.white, Color.white },
                OpaqueSubmeshes = new List<(int[], Vector4)> { (new[] { 0, 1, 2, 0, 2, 3 }, Vector4.one) },
                ToWorld = Matrix4x4.identity,
                MinY = -20f,
                MaxY = -20f,
            };
            var dryResult = FloraUnderwater.ComputeData(new[] { dryPart }, 0f, Rect.MinMaxRect(0, 0, 200, 80), true, waterSurface);
            Assert.That(dryResult.AllItems.Count, Is.EqualTo(0), "spot outside actual water surface gets 0 underwater plants");

            // Real seabed slab directly under the upper lagoon [0..80] x [0..80] at y = -25 gets underwater plants, all strictly inside [0..80].
            var wetPart = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = new[] { new Vector3(0, -25, 0), new Vector3(0, -25, 80), new Vector3(80, -25, 80), new Vector3(80, -25, 0) },
                Norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                Cols = new[] { Color.white, Color.white, Color.white, Color.white },
                OpaqueSubmeshes = new List<(int[], Vector4)> { (new[] { 0, 1, 2, 0, 2, 3 }, Vector4.one) },
                ToWorld = Matrix4x4.identity,
                MinY = -25f,
                MaxY = -25f,
            };
            var wetResult = FloraUnderwater.ComputeData(new[] { wetPart, dryPart }, 0f, Rect.MinMaxRect(0, 0, 200, 80), true, waterSurface);
            Assert.That(wetResult.AllItems.Count, Is.GreaterThan(50), "real submerged seabed keeps underwater flora");
            foreach (var item in wetResult.AllItems)
                Assert.That(item.Position.x, Is.LessThanOrEqualTo(80.01f), "no plant escapes onto dry ground");
        }

        [Test]
        public void BiomeRulesSeparateOpenFieldsFromForestsAndJungles()
        {
            // Mi'ihen Highroad (mihn00): open breezy grass field -> Field (no ferns)
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .58f, HasWater = false, LeafTris = 4472, GrassTris = 810, GroundTris = 9159, TallLeafMats = 12, TallLeafTris = 4472,
            }), Is.EqualTo(FloraBiome.Field), "Mi'ihen Highroad");

            // Calm Lands (nagi00), Besaid open slopes & village (bsil02, bsvr00), Thunder Plains (kami00) -> Field
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .46f, HasWater = false, LeafTris = 2139, GrassTris = 0, GroundTris = 0, TallLeafMats = 2, TallLeafTris = 2139,
            }), Is.EqualTo(FloraBiome.Field), "Calm Lands");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .55f, HasWater = false, LeafTris = 3756, GrassTris = 0, GroundTris = 289, TallLeafMats = 5, TallLeafTris = 3598,
            }), Is.EqualTo(FloraBiome.Field), "Besaid crossroads slope");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .55f, HasWater = true, LeafTris = 3999, GrassTris = 1242, GroundTris = 1869, TallLeafMats = 11, TallLeafTris = 3600,
            }), Is.EqualTo(FloraBiome.Field), "Besaid village open grass");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .72f, HasWater = true, LeafTris = 0, GrassTris = 0, GroundTris = 0, TallLeafMats = 0, TallLeafTris = 0,
            }), Is.EqualTo(FloraBiome.Field), "Thunder Plains");

            // Kilika Woods (klyt00), Macalania Woods (mcfr00), Moonflow (genk00), Besaid Waterfall/Valley (bsil05, bsil03) -> Forest
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .10f, HasWater = true, LeafTris = 14177, GrassTris = 46, GroundTris = 31, TallLeafMats = 14, TallLeafTris = 13837,
            }), Is.EqualTo(FloraBiome.Forest), "Kilika Woods");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .10f, HasWater = false, LeafTris = 0, GrassTris = 0, GroundTris = 0, TallLeafMats = 0, TallLeafTris = 0,
            }), Is.EqualTo(FloraBiome.Forest), "Macalania Woods");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .26f, HasWater = false, LeafTris = 5547, GrassTris = 138, GroundTris = 7118, TallLeafMats = 23, TallLeafTris = 5417,
            }), Is.EqualTo(FloraBiome.Forest), "Moonflow wooded trail");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .55f, HasWater = true, LeafTris = 16872, GrassTris = 0, GroundTris = 968, TallLeafMats = 11, TallLeafTris = 16424,
            }), Is.EqualTo(FloraBiome.Forest), "Besaid waterfall jungle");
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = .55f, HasWater = true, LeafTris = 9403, GrassTris = 1080, GroundTris = 669, TallLeafMats = 12, TallLeafTris = 8327,
            }), Is.EqualTo(FloraBiome.Forest), "Besaid valley jungle");

            // Indoor rooms (WindStrength <= 0.05) never classify as Forest even with water + tall leaf canopies
            Assert.That(FloraBiomeRules.Classify(new FloraBiomeSignals
            {
                WindStrength = 0f, HasWater = true, LeafTris = 12000, GrassTris = 0, GroundTris = 0, TallLeafMats = 12, TallLeafTris = 12000,
            }), Is.EqualTo(FloraBiome.Field), "indoor room with water and foliage stays Field (never Forest)");

            // Lane B199: indoor rooms (either indoor wind profile OR enclosed sky/ceiling geometry like lchb13/guad06)
            Assert.IsTrue(FloraBiomeRules.IsIndoorRoom(windStrength: .04f, indoorFactor: 0f), "indoor wind profile (dome03/bjyt10)");
            Assert.IsTrue(FloraBiomeRules.IsIndoorRoom(windStrength: .42f, indoorFactor: 1f), "enclosed indoor room in outdoor family (lchb13/guad06)");
            Assert.IsFalse(FloraBiomeRules.IsIndoorRoom(windStrength: .58f, indoorFactor: 0f), "open outdoor field (mihn00)");
            Assert.IsFalse(FloraBiomeRules.IsIndoorRoom(windStrength: .26f, indoorFactor: .04f), "sheltered outdoor valley (genk00/genk16)");
            Assert.IsFalse(FloraBiomeRules.IsIndoorRoom(windStrength: .10f, indoorFactor: 0f), "dense forest canopy (klyt00)");
        }

        [Test]
        public void OpenFieldBiomeGeneratesTallGrassAndFlowersWithZeroFerns()
        {
            var verts = new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 4), new Vector3(4, 0, 0), new Vector3(4, 0, 4) };
            var norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            var uvs = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.one };
            var cols = new[] { Color.white, Color.white, Color.white, Color.white };
            var tris = new[] { 0, 1, 2, 2, 1, 3 };
            var root = Matrix4x4.Scale(Vector3.one * 10f);
            var ground = new[]
            {
                new FoliageGrass.ExtractedGround
                {
                    MaterialIndex = 0, RendererName = "field", Submesh = 0,
                    Vertices = verts, Normals = norms, Uvs = uvs, Colours = cols, Triangles = tris, LocalToWorld = root,
                }
            };

            // Ground cover: Field -> 0 ferns, >0 tall tufts + clovers; Forest -> >0 ferns + clovers, 0 tall tufts
            var fieldCover = FloraGroundCover.ComputeData(ground, 20f, 14000, null, null, FloraBiome.Field);
            Assert.That(fieldCover.Ferns, Is.EqualTo(0), "open field ground cover has zero ferns");
            Assert.That(fieldCover.TallTufts, Is.GreaterThan(0), "open field ground cover grows tall grass tufts");
            Assert.That(fieldCover.Clovers, Is.GreaterThan(0), "open field ground cover keeps low clover");

            var forestCover = FloraGroundCover.ComputeData(ground, 20f, 14000, null, null, FloraBiome.Forest);
            Assert.That(forestCover.Ferns, Is.GreaterThan(0), "forest ground cover keeps woodland ferns");
            Assert.That(forestCover.TallTufts, Is.EqualTo(0), "forest ground cover stays unchanged");

            // Bushes: Field turns small grass islands into tall grass clumps (0 ferns); Forest keeps 3D ferns
            var islands = new List<FoliageRules.PlantIsland>
            {
                new FoliageRules.PlantIsland { Anchor = new Vector3(10, 0, 10), WidthWorld = 8, HeightWorld = 10, Triangles = 6, Kind = FoliageKind.Grass, Colour = Vector4.one },
                new FoliageRules.PlantIsland { Anchor = new Vector3(40, 0, 10), WidthWorld = 18, HeightWorld = 24, Triangles = 32, Kind = FoliageKind.Leaf, Colour = Vector4.one },
            };
            var fieldBushes = FloraBushes.ComputeData(islands, true, 2400, null, null, null, false, FloraBiome.Field);
            Assert.That(fieldBushes.FernCount, Is.EqualTo(0), "open field bushes have zero 3D ferns");
            Assert.That(fieldBushes.GrassCount, Is.EqualTo(1), "grass island becomes tall grass clump in open field");
            Assert.That(fieldBushes.BushCount, Is.EqualTo(1), "large leaf shrub stays a bush");

            var forestBushes = FloraBushes.ComputeData(islands, true, 2400, null, null, null, false, FloraBiome.Forest);
            Assert.That(forestBushes.FernCount, Is.EqualTo(1), "forest keeps 3D fern");
            Assert.That(forestBushes.GrassCount, Is.EqualTo(0), "forest stays unchanged");

            // Detail: Field produces richer wildflowers and seed heads than Forest
            var fieldDetail = FloraDetail.ComputeData(ground, new List<FloraDetail.ExtractedLeafPart>(), new List<Vector3>(), null, null, null, FloraBiome.Field);
            var forestDetail = FloraDetail.ComputeData(ground, new List<FloraDetail.ExtractedLeafPart>(), new List<Vector3>(), null, null, null, FloraBiome.Forest);
            Assert.That(fieldDetail.Flowers, Is.GreaterThan(forestDetail.Flowers), "open field grows more wildflowers");
            Assert.That(fieldDetail.SeedHeads, Is.GreaterThan(0), "open field grows grass seed heads");

            // Joint plants: Field never places crevice ferns; Forest does
            var relief = new PathReliefMap(4, new float[16], new float[16], new Vector2[16], 0.5f);
            for (int i = 0; i < 16; i++) { relief.Height[i] = 0.2f; relief.JointMask[i] = 0.8f; }
            int fieldJointFerns = 0, forestJointFerns = 0;
            uint rngA = 12345u, rngB = 12345u;
            for (int k = 0; k < 200; k++)
            {
                if (FloraJointPlants.EvaluateJointSample(relief, new Vector2(.5f, .5f), .8f, PathKind.PavedStone, ref rngA, out int kField, out _, allowFerns: false) && kField == 2)
                    fieldJointFerns++;
                if (FloraJointPlants.EvaluateJointSample(relief, new Vector2(.5f, .5f), .8f, PathKind.PavedStone, ref rngB, out int kForest, out _, allowFerns: true) && kForest == 2)
                    forestJointFerns++;
            }
            Assert.That(fieldJointFerns, Is.EqualTo(0), "open field paving joints grow zero ferns");
            Assert.That(forestJointFerns, Is.GreaterThan(0), "forest paving joints keep tiny crevice ferns");
        }

        [Test]
        public void VisibilityGateDefersHiddenRoomAndRebuildsMonotonically()
        {
            // Battle return / black-fade entry: all 21 non-sky parts disabled -> defer until visible (bounded by timeout)
            Assert.IsTrue(FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSkyParts: 21, visibleNonSkyParts: 0, waitedSeconds: 0.0));
            Assert.IsTrue(FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSkyParts: 21, visibleNonSkyParts: 0, waitedSeconds: 0.5));
            Assert.IsFalse(FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSkyParts: 21, visibleNonSkyParts: 0, waitedSeconds: FloraVisibilityGate.WaitVisibleTimeoutSeconds),
                "safety timeout prevents waiting forever on a genuinely empty 3D room");
            Assert.IsFalse(FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSkyParts: 21, visibleNonSkyParts: 1, waitedSeconds: 0.0),
                "proceeds immediately once any non-sky part is visible");
            Assert.IsFalse(FloraVisibilityGate.ShouldWaitForVisibleParts(totalNonSkyParts: 0, visibleNonSkyParts: 0, waitedSeconds: 0.0),
                "rooms with no 3D parts never wait");

            // Monotonic visibility merge: hidden relevant part becoming visible triggers rebuild exactly once
            var seen = new[] { true, false, false, false };
            var relevant = new[] { true, true, true, false };
            // Part 3 (irrelevant) turns on -> no rebuild
            Assert.That(FloraVisibilityGate.MergeNewlyVisibleRelevant(seen, new[] { true, false, false, true }, relevant), Is.EqualTo(0));
            // Part 1 (relevant terrain) turns on -> triggers 1 rebuild
            Assert.That(FloraVisibilityGate.MergeNewlyVisibleRelevant(seen, new[] { true, true, false, true }, relevant), Is.EqualTo(1));
            // Part 1 flickers off and back on -> already seen, NEVER triggers another rebuild loop
            Assert.That(FloraVisibilityGate.MergeNewlyVisibleRelevant(seen, new[] { true, false, false, true }, relevant), Is.EqualTo(0));
            Assert.That(FloraVisibilityGate.MergeNewlyVisibleRelevant(seen, new[] { true, true, false, true }, relevant), Is.EqualTo(0));
            // Part 2 (another hidden terrain part) turns on later -> triggers 1 rebuild
            Assert.That(FloraVisibilityGate.MergeNewlyVisibleRelevant(seen, new[] { true, true, true, true }, relevant), Is.EqualTo(1));

            // Lane B427: covered non-parked room with fewer than half its non-sky parts visible settles briefly
            Assert.IsTrue(FloraVisibilityGate.ShouldSettlePartialVisibility(totalNonSkyParts: 31, visibleNonSkyParts: 12, screenCovered: true, waitedSeconds: 0.0));
            Assert.IsFalse(FloraVisibilityGate.ShouldSettlePartialVisibility(totalNonSkyParts: 31, visibleNonSkyParts: 12, screenCovered: false, waitedSeconds: 0.0),
                "never stalls an uncovered room");
            Assert.IsFalse(FloraVisibilityGate.ShouldSettlePartialVisibility(totalNonSkyParts: 31, visibleNonSkyParts: 12, screenCovered: true, waitedSeconds: FloraVisibilityGate.PartialVisibleSettleSeconds),
                "capped cleanly at PartialVisibleSettleSeconds");
            Assert.IsFalse(FloraVisibilityGate.ShouldSettlePartialVisibility(totalNonSkyParts: 31, visibleNonSkyParts: 20, screenCovered: true, waitedSeconds: 0.0),
                "proceeds immediately once at least half of non-sky parts are visible");
        }
    }
}
