// FFXU (lane R6, foliage): the generated grass's CPU scatter, on a tiny generated ground.
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// A 2 m square floor (two up-facing triangles, 2 m² each) and a 2 m wall triangle, in local space under a x10
    /// root like the map's: clumps grow only on the floor, about density x area of them, the same every time.
    /// </summary>
    public sealed class FoliageGrassTests
    {
        private static readonly Matrix4x4 Root = Matrix4x4.Scale(Vector3.one * 10);

        private static readonly Vector3[] Vertices =
        {
            // floor
            new Vector3(0, 0, 0), new Vector3(0, 0, 2), new Vector3(2, 0, 0), new Vector3(2, 0, 2),
            // wall (in the z = 0 plane)
            new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 2, 0),
        };
        private static readonly Vector3[] Normals =
        {
            Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.back, Vector3.back, Vector3.back,
        };
        private static readonly Vector2[] Uvs =
        {
            new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1),
            new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1),
        };
        private static readonly int[] Triangles = { 0, 1, 2, 2, 1, 3, 4, 5, 6 };
        private const float FloorArea = 4; // m²

        private static List<FoliageGrass.Blade> Scatter(float density, Vector3[] normals = null, Color[] colours = null)
        {
            var blades = new List<FoliageGrass.Blade>();
            FoliageGrass.Scatter(Vertices, Uvs, colours, normals ?? Normals, Triangles, Root, density, 3, blades);
            return blades;
        }

        [Test]
        public void OnlyTheUpFacingTrianglesGrow()
        {
            Assert.That(FoliageGrass.UpArea(Vertices, Triangles, Normals, Root), Is.EqualTo(FloorArea).Within(1e-4f));
            foreach (var normals in new[] { Normals, null })
            {
                var blades = Scatter(50, normals);
                Assert.That(blades.Count, Is.GreaterThan(0));
                foreach (var b in blades)
                {
                    Assert.That(b.Position.y, Is.EqualTo(0).Within(1e-4f), "on the floor, never the wall");
                    Assert.That(b.Position.x, Is.InRange(-1e-3f, 20.001f));
                    Assert.That(b.Position.z, Is.InRange(-1e-3f, 20.001f));
                    Assert.That(b.Uv.x, Is.InRange(-1e-4f, 1.0001f));
                    Assert.That(b.Uv.y, Is.InRange(-1e-4f, 1.0001f));
                    Assert.That(b.Seed, Is.InRange(0f, 1f));
                    Assert.That(b.Material, Is.EqualTo(3u));
                }
            }
        }

        [Test]
        public void TheCountFollowsDensityTimesArea()
        {
            foreach (float density in new[] { 3f, 50f, 120f })
            {
                float expected = density * FloorArea;
                int count = Scatter(density).Count;
                Assert.That(count, Is.InRange(expected * .8f, expected * 1.2f), $"density {density}");
            }
            Assert.That(Scatter(50).Count, Is.EqualTo(200), "2 m² a triangle at 50 a m²: whole numbers, no rounding");
        }

        [Test]
        public void TheSameGroundGivesTheSameField()
        {
            var a = Scatter(37);
            var b = Scatter(37);
            Assert.That(b.Count, Is.EqualTo(a.Count));
            for (int i = 0; i < a.Count; i++)
            {
                Assert.That(b[i].Position, Is.EqualTo(a[i].Position));
                Assert.That(b[i].Seed, Is.EqualTo(a[i].Seed));
            }
            // and the clumps are spread, not stacked
            var cells = new HashSet<Vector2Int>();
            foreach (var blade in a) cells.Add(new Vector2Int((int)(blade.Position.x / 5), (int)(blade.Position.z / 5)));
            Assert.That(cells.Count, Is.GreaterThanOrEqualTo(14), "a 4 x 4 grid of 50 cm cells, nearly all used");
        }

        [Test]
        public void NoDensityNoBlades()
        {
            Assert.That(Scatter(0), Is.Empty);
            Assert.That(Scatter(-5), Is.Empty);
        }

        [Test]
        public void TheGroundsVertexColourIsCarried()
        {
            var colours = new Color[Vertices.Length];
            for (int i = 0; i < colours.Length; i++) colours[i] = new Color(.5f, .25f, 1, 1);
            foreach (var b in Scatter(10, colours: colours))
                Assert.That(Vector4.Distance(b.Colour, new Vector4(.5f, .25f, 1, 1)), Is.LessThan(1e-4f));
            foreach (var b in Scatter(10)) Assert.That(b.Colour, Is.EqualTo(Vector4.one), "no colours: white");
        }

        [Test]
        public void OnlyGreenGroundGrows()
        {
            Assert.That(FoliageGrass.GreenMask(new Color(.30f, .55f, .20f)), Is.EqualTo(1).Within(1e-3f), "grass green");
            Assert.That(FoliageGrass.GreenMask(new Color(.55f, .60f, .25f)), Is.GreaterThan(.9f), "yellow-green");
            Assert.That(FoliageGrass.GreenMask(new Color(.50f, .44f, .22f)), Is.LessThan(.05f), "dry brown/tan dirt (hue ~47°)");
            Assert.That(FoliageGrass.GreenMask(new Color(.52f, .43f, .25f)), Is.EqualTo(0), "tan dirt (hue ~40°)");
            // B199 review: Besaid's sunlit grass has many texels at hue 52-58°; a 52-62° ramp thinned bsil00/01 by 15%.
            Assert.That(FoliageGrass.GreenMask(new Color(.55f, .52f, .25f)), Is.GreaterThan(.8f), "sunlit yellow-green grass (hue ~54°)");
            Assert.That(FoliageGrass.GreenMask(new Color(.25f, .62f, .48f)), Is.EqualTo(0), "aqua/cyan marble (hue ~157°)");
            Assert.That(FoliageGrass.GreenMask(new Color(.80f, .68f, .50f)), Is.EqualTo(0), "sand");
            Assert.That(FoliageGrass.GreenMask(new Color(.45f, .30f, .20f)), Is.EqualTo(0), "earth");
            Assert.That(FoliageGrass.GreenMask(new Color(.50f, .52f, .50f)), Is.EqualTo(0), "grey stone");
            Assert.That(FoliageGrass.GreenMask(new Color(.20f, .40f, .60f)), Is.EqualTo(0), "water blue");
            Assert.That(FoliageGrass.GreenMask(new Color(.01f, .03f, .01f)), Is.EqualTo(0), "near black");
        }

        [Test]
        public void TheShaderCompiles()
        {
            var shader = Resources.Load<Shader>("FoliageGrass");
            Assert.That(shader, Is.Not.Null, "Resources/FoliageGrass.shader");
            foreach (var message in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                Assert.That(message.severity, Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                    $"{message.message} ({message.file}:{message.line})");
            Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void BuildGroupsTheFieldAndClears()
        {
            var mesh = new Mesh();
            mesh.SetVertices(Vertices); mesh.SetNormals(Normals); mesh.SetUVs(0, Uvs);
            mesh.SetTriangles(Triangles, 0);
            var go = new GameObject("FoliageGrassTests ground");
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            var grass = new FoliageGrass();
            try
            {
                go.transform.localScale = Vector3.one * 10;
                var renderer = go.AddComponent<MeshRenderer>();
                var ground = new List<FoliageGrass.Ground>
                {
                    new FoliageGrass.Ground { Renderer = renderer, Mesh = mesh, Submesh = 0, Material = material },
                    new FoliageGrass.Ground { Renderer = renderer, Mesh = mesh, Submesh = 0, Material = material, GreenShare = -1 },
                };
                grass.Build(ground, 50);
                Assert.That(grass.Blades, Is.EqualTo(200), "GreenShare 0 (unknown) grows, a negative one is skipped");
                grass.Build(ground, 50);
                Assert.That(grass.Blades, Is.EqualTo(200), "a rebuild replaces the field");
                grass.Build(ground, 0);
                Assert.That(grass.Blades, Is.EqualTo(0));
                grass.Build(ground, 50);
                grass.Clear();
                Assert.That(grass.Blades, Is.EqualTo(0));
            }
            finally
            {
                grass.Dispose();
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
