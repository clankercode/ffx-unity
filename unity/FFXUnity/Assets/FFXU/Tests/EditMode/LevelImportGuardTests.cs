using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane R6: the level import's build guard rule and census reader. They live in the editor-only assembly
    /// <c>FFXU.Editor.LevelImport</c>, which this test assembly doesn't reference, so the tests call them by name.
    /// </summary>
    public sealed class LevelImportGuardTests
    {
        private const string Assembly = "FFXU.Editor.LevelImport";

        private static MethodInfo Method(string type, string name)
        {
            var t = Type.GetType($"FFXU.Editor.{type}, {Assembly}", true);
            return t.GetMethod(name, BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(type, name);
        }

        private static bool Forbidden(string path) => (bool)Method("LevelImportGuard", "Forbidden").Invoke(null, new object[] { path });

        [TestCase("Assets/Foliage/bsil03.glb")]
        [TestCase("Assets/X/room.GLTF")]
        [TestCase("Assets/FFXU/tex/13568_20_128_000_4_64_64.dds")]
        [TestCase("Assets/a.ktx2")]
        [TestCase("Assets/Scenes/level-import.unity")]
        [TestCase(".scratch/level-import/map/bsil03.glb")]
        [TestCase("../../.scratch/foliage/census/bsil03.json")]
        [TestCase(".scratch/x.unity")]
        [TestCase("C:\\repo\\.scratch\\scene.unity")]
        public void ForbidsImportedData(string path) => Assert.That(Forbidden(path), Is.True, path);

        [TestCase("Assets/Scenes/Boot.unity")]
        [TestCase("Assets/FFXU/Runtime/Shaders/Resources/ClassicMap.shader")]
        [TestCase("Assets/FFXU/Runtime/Setup/Resources/sea.png")]
        [TestCase("Packages/com.unity.cloud.gltfast/Runtime/Scripts/GltfImport.cs")]
        [TestCase("Assets/FFXU/Editor/LevelImport/LevelImport.cs")]
        [TestCase("Assets/notscratch/a.unity")]
        [TestCase("")]
        [TestCase(null)]
        public void AllowsProjectFiles(string path) => Assert.That(Forbidden(path), Is.False, path);

        [Test]
        public void ViolationsListsAssetsScenesAndSceneDependencies()
        {
            var assets = new[] { "Assets/Scenes/Boot.unity", "Assets/a.glb", "Assets/b.png" };
            var scenes = new[] { "Assets/Scenes/Boot.unity", "Assets/Scenes/Look.unity" };
            Func<string, string[]> deps = s => s.EndsWith("Look.unity")
                ? new[] { s, "Assets/a.glb", "Assets/c.mat" } : new[] { s };
            var found = (List<string>)Method("LevelImportGuard", "Violations").Invoke(null, new object[] { assets, scenes, deps });
            Assert.That(found, Is.EqualTo(new[] { "asset: Assets/a.glb", "scene Assets/Scenes/Look.unity uses: Assets/a.glb" }));
        }

        [Test]
        public void TheProjectHasNoImportedLevel()
        {
            var found = (List<string>)Method("LevelImportGuard", "CheckProject").Invoke(null, null);
            Assert.That(found, Is.Empty);
        }

        [Test]
        public void CensusReaderKeepsEachMaterialsClass()
        {
            const string json = "[{\"material\": 0, \"class\": \"leaf-card\", \"texture\": {\"green_share\": 0.9}}," +
                " {\"material\": 3, \"class\": \"other\"}, {\"material\": \"x\", \"class\": \"frond\"}," +
                " {\"class\": \"bark\"}, {\"material\": 5, \"class\": null}, 7, {\"material\": 9, \"class\": \"ground-grass\"}]";
            var classes = (Dictionary<int, string>)Method("LevelImportCensus", "Parse").Invoke(null, new object[] { json });
            Assert.That(classes, Is.EquivalentTo(new Dictionary<int, string> { [0] = "leaf-card", [3] = "other", [9] = "ground-grass" }));
            var isFoliage = Method("LevelImportCensus", "IsFoliage");
            Assert.That((bool)isFoliage.Invoke(null, new object[] { "leaf-card" }), Is.True);
            Assert.That((bool)isFoliage.Invoke(null, new object[] { "ground-grass" }), Is.True);
            Assert.That((bool)isFoliage.Invoke(null, new object[] { "bark" }), Is.False);
            Assert.That((bool)isFoliage.Invoke(null, new object[] { null }), Is.False);
        }

        [Test]
        public void CensusReaderAcceptsAnEmptyOrNonListCensus()
        {
            var parse = Method("LevelImportCensus", "Parse");
            Assert.That((ICollection)parse.Invoke(null, new object[] { "[]" }), Is.Empty);
            Assert.That((ICollection)parse.Invoke(null, new object[] { "{\"material\": 1}" }), Is.Empty);
        }
    }
}
