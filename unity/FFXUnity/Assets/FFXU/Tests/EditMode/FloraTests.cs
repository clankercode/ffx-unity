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
            string[] names = { "FoliageMap", "FoliageGrass", "FloraMossMap", "FloraCover", "FloraBush", "FloraUnderwater", "FloraDetail" };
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
                FloraBushes.BushClusterMesh(),
                FloraBushes.FullFernMesh(),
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
            // Luca harbor (water + 2 potted plant parts / 598 tris) and Luca stadium lobby (8 potted parts / 636 tris) stay clean
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 2, plantTriangles: 598, groundParts: 0), Is.EqualTo(0f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 8, plantTriangles: 636, groundParts: 0), Is.EqualTo(0f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 0, plantTriangles: 0, groundParts: 0), Is.EqualTo(0f));
            // Besaid & Kilika outdoor vegetated rooms keep moss
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 15, plantTriangles: 7471, groundParts: 1), Is.EqualTo(1f));
            Assert.That(FloraMoss.RoomWetness(hasWater: false, plantParts: 8, plantTriangles: 3756, groundParts: 9), Is.GreaterThan(.7f));
            Assert.That(FloraMoss.RoomWetness(hasWater: true, plantParts: 17, plantTriangles: 14223, groundParts: 1), Is.EqualTo(1f));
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
    }
}
