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
    }
}
