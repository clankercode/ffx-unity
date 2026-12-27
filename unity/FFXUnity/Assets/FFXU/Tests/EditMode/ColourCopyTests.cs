// FFXU (lane grass-cull): the camera's opaque colour copy is made only where a material can read it.
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rule <c>StateView3D.SyncColourCopy</c> stands on: one shader reads the copy, one place makes its materials,
    /// and that place notes them.
    /// </summary>
    public sealed class ColourCopyTests
    {
        private const string Water = "{\"materials\":[{\"extras\":{\"ffx_effect\":\"PhyreWaterShader\"}},"
            + "{\"extras\":{\"ffx_effect\":\"PhyreDefaultLitShader\"}}]}";

        [TearDown] public void TearDown() => ClassicLibrary.WaterOffMap = false;

        [Test]
        public void AMapIsNotedWhenItMakesItsWater()
        {
            ClassicLibrary.WaterOffMap = false;
            var asset = new ClassicLibrary.Asset(GltfExtras.Parse(Water), "map", "test");
            var dry = asset.MaterialFor(1, 0);
            Assert.That(asset.HasWater, Is.False, dry.shader.name);
            var water = asset.MaterialFor(0, 0);
            try
            {
                Assert.That(water.shader.name, Is.EqualTo("FFXU/Classic/Water"));
                Assert.That(asset.HasWater, Is.True);
                Assert.That(ClassicLibrary.WaterOffMap, Is.False, "a map's water counts only while that map is shown");
            }
            finally { Object.DestroyImmediate(dry); Object.DestroyImmediate(water); }
        }

        [Test]
        public void WaterOnAnyOtherModelIsNotedForGood()
        {
            ClassicLibrary.WaterOffMap = false;
            var asset = new ClassicLibrary.Asset(GltfExtras.Parse(Water), "chr", "test");
            var m = asset.MaterialFor(0, 0);
            try { Assert.That(ClassicLibrary.WaterOffMap, Is.EqualTo(m.shader.name == "FFXU/Classic/Water")); }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void OnlyTheWaterShaderReadsTheCopyAndOnlyTheLibraryMakesIt()
        {
            // what a player can hold (the editor's level import makes the same materials, for the editor alone)
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            var reads = new Regex(@"SampleSceneColor|LoadSceneColor|_CameraOpaqueTexture");
            string Names(string pattern, Regex has) => string.Join(",", Directory.GetFiles(root, pattern, SearchOption.AllDirectories)
                .Where(f => has.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).OrderBy(n => n, System.StringComparer.Ordinal));
            Assert.That(Names("*.shader", reads), Is.Empty);
            Assert.That(Names("*.shadergraph", new Regex("SceneColor")), Is.Empty);
            Assert.That(Names("*.hlsl", reads), Is.EqualTo("ClassicSurface.hlsl,Water.hlsl"));

            // in ClassicSurface.hlsl every read, and the call into Water.hlsl, stands in the water's branch
            string surface = File.ReadAllText(Path.Combine(root, "Shaders", "ClassicSurface.hlsl"));
            int from = surface.IndexOf("#elif FFX_WATER && FFXU_WATER_CLEAR", System.StringComparison.Ordinal);
            int to = surface.IndexOf("#else\n    c*=i.colour*_MaterialColour;", System.StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            Assert.That(to, Is.GreaterThan(from));
            foreach (Match m in Regex.Matches(surface, @"SampleSceneColor\(|FfxuWater\("))
                Assert.That(m.Index, Is.InRange(from, to));
            Assert.That(Names("*.shader", new Regex(@"#define FFX_WATER\b")), Is.EqualTo("ClassicWater.shader"));

            // the shader is loaded in one place, and that place is called from one
            Assert.That(Names("*.cs", new Regex(@"Shader\.Find\(""FFXU/Classic/Water""\)|Load<Shader>\(""ClassicWater""\)")), Is.Empty);
            Assert.That(Names("*.cs", new Regex(@"Load<Shader>\(""Classic"" \+")), Is.EqualTo("ClassicMaterials.cs"));
            Assert.That(Names("*.cs", new Regex(@"ClassicMaterials\.Apply\(")), Is.EqualTo("ClassicLibrary.cs"));
        }
    }
}
