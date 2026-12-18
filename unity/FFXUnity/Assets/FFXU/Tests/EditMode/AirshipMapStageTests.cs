// FFXU (lane B463a, airship-world-map): the world-map stage must draw in a player, not only in the editor.
// URP's Lit/Unlit are stripped from players unless a scene uses them, so a bare Shader.Find returns null there;
// the first live run threw ArgumentNullException("shader") in new Material(null) and never opened. The editor
// always finds them, so these tests check the class of fault directly: every stage material uses the shader the
// lane ships in Resources/, and no AirshipMap source (core or looks) asks Shader.Find for a URP shader on its own.
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipMapStageTests
    {
        private const string ShippedShader = "FFXU/AirshipMap/Greybox";

        [Test]
        public void TheStageShaderShipsInResourcesAndCompiles()
        {
            var shader = Resources.Load<Shader>("AirshipMapGreybox");
            Assert.That(shader, Is.Not.Null, "Runtime/AirshipMap/Resources/AirshipMapGreybox.shader");
            Assert.That(shader.name, Is.EqualTo(ShippedShader));
            foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(shader))
                Assert.That(msg.severity, Is.Not.EqualTo(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                    $"{msg.message} ({msg.file}:{msg.line})");
            Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False);
        }

        [Test]
        public void EveryGreyboxMaterialUsesTheShippedShader()
        {
            var root = new GameObject("AirshipMapStageTests");
            var made = new List<Material>();
            try
            {
                var world = AirshipMapData.TestWorld();
                new GreyboxTerrain().Build(world, root.transform, 29);
                new GreyboxPins().Build(world, root.transform, 29);
                new GreyboxRoutes().Build(world, root.transform, 29);
                var renderers = root.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(world.Places.Length), "land, sea, a pin per place, the route");
                foreach (var r in renderers)
                {
                    var m = r.sharedMaterial;
                    Assert.That(m, Is.Not.Null, r.name + " has no material");
                    made.Add(m);
                    Assert.That(m.shader.name, Is.EqualTo(ShippedShader),
                        r.name + " draws with a shader the player may strip");
                }
            }
            finally
            {
                foreach (var m in made) if (m != null) Object.DestroyImmediate(m);
                foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
                    if (f.sharedMesh != null && f.sharedMesh.name.StartsWith("AirshipMap")) Object.DestroyImmediate(f.sharedMesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NoAirshipMapSourceFindsAUrpShaderOnItsOwn()
        {
            // Covers the design lane's Look/ too: a look that needs its own shader ships it in a Resources/ folder.
            string dir = Path.Combine(Application.dataPath, "FFXU", "Runtime", "AirshipMap");
            var bare = new Regex(@"Shader\.Find\(\s*""Universal Render Pipeline/");
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!bare.IsMatch(lines[i])) continue;
                    // The one allowed use: the fallback after the shipped shader failed to load.
                    if (lines[i].Contains("if (shader == null)")) continue;
                    offenders.Add(Path.GetFileName(file) + ":" + (i + 1) + ": " + lines[i].Trim());
                }
            }
            Assert.That(offenders, Is.Empty, "bare URP Shader.Find (null in players):\n" + string.Join("\n", offenders));
        }
    }
}
