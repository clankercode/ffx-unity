// FFXU (lane B124, ssao-normals): EditMode tests for shader DepthNormals rule, AO setting, URP feature toggle, and Classic gating.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AmbientOcclusion;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Tests.EditMode
{
    public sealed class AmbientOcclusionTests
    {
        private bool _hadFeature;
        private bool _savedFeatureActive;
        private ScreenSpaceAmbientOcclusion _feature;

        [SetUp]
        public void SetUp()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            AmbientOcclusionRuntime.ResetForTest();
            _feature = LoadShippedSsaoFeature();
            _hadFeature = _feature != null;
            if (_hadFeature) _savedFeatureActive = _feature.isActive;
        }

        [TearDown]
        public void TearDown()
        {
            if (_hadFeature && _feature != null && _feature.isActive != _savedFeatureActive)
                _feature.SetActive(_savedFeatureActive);
            AmbientOcclusionRuntime.ResetForTest();
            LiveLook.ForgetForTest();
        }

        private static ScreenSpaceAmbientOcclusion LoadShippedSsaoFeature()
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/FFXU/Settings/PC_RPAsset.asset");
            return AmbientOcclusionRuntime.FindFeature(urp);
        }

        [Test]
        public void EveryFfxuShaderWithDepthOnlyAlsoHasDepthNormals()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU"));
            string[] shaders = Directory.GetFiles(root, "*.shader", SearchOption.AllDirectories);
            Assert.That(shaders.Length, Is.GreaterThan(20), "expected FFXU shaders under Assets/FFXU");

            var lightModeRx = new Regex("\"LightMode\"\\s*=\\s*\"([^\"]+)\"", RegexOptions.CultureInvariant);
            var depthOnlyShaders = new List<string>();
            var missingDepthNormals = new List<string>();

            foreach (string path in shaders)
            {
                string text = File.ReadAllText(path);
                bool hasDepthOnly = false, hasDepthNormals = false;
                foreach (Match m in lightModeRx.Matches(text))
                {
                    string mode = m.Groups[1].Value;
                    if (mode == "DepthOnly") hasDepthOnly = true;
                    else if (mode == "DepthNormals") hasDepthNormals = true;
                }
                if (hasDepthOnly)
                {
                    string rel = path.Replace(root, "Assets/FFXU");
                    depthOnlyShaders.Add(rel);
                    if (!hasDepthNormals) missingDepthNormals.Add(rel);
                }
            }

            Assert.That(depthOnlyShaders.Count, Is.GreaterThanOrEqualTo(16),
                "expected at least the 16 Classic, Foliage, and Flora DepthOnly shaders");
            Assert.That(missingDepthNormals, Is.Empty,
                "every FFXU shader with a DepthOnly pass must also implement DepthNormals");
        }

        [Test]
        public void LayerDepthNormalFacesTheCamera()
        {
            // URP's GetViewForwardDir() is -UNITY_MATRIX_V[2] (into the scene), so a 2D layer's camera-facing normal is
            // +UNITY_MATRIX_V[2]; the negated row points away from the camera and SSAO (DepthNormals) would darken it.
            string path = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders", "ClassicSurface.hlsl");
            string text = File.ReadAllText(path);
            int start = text.IndexOf("float4 FfxuEncodeDepthNormal", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), "FfxuEncodeDepthNormal must exist in ClassicSurface.hlsl");
            int layer = text.IndexOf("#if FFX_LAYER", start, StringComparison.Ordinal);
            int end = text.IndexOf("#else", layer, StringComparison.Ordinal);
            string branch = text.Substring(layer, end - layer);
            Assert.That(branch, Does.Contain("normalize(UNITY_MATRIX_V[2].xyz)"));
            Assert.That(branch, Does.Not.Contain("-UNITY_MATRIX_V[2]"));
        }

        [Test]
        public void SilhouetteNormalIsNotTurnedIntoTheBody()
        {
            // lane B165 (shadows-outlines): a smooth normal on a character's silhouette leans away from the camera on the
            // side that is seen; turning it round by the view (dot(n, viewDir) < 0 -> -n) pointed it into the body and
            // SSAO drew a dark outline round every character. Only a normal on the far side of the drawn triangle turns.
            string path = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders", "ClassicSurface.hlsl");
            string text = File.ReadAllText(path);
            int start = text.IndexOf("float4 FfxuEncodeDepthNormal", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), "FfxuEncodeDepthNormal must exist in ClassicSurface.hlsl");
            int open = text.IndexOf("#else", text.IndexOf("#if FFX_LAYER", start, StringComparison.Ordinal),
                StringComparison.Ordinal);
            int close = text.IndexOf("#endif", open, StringComparison.Ordinal);
            string body = Regex.Replace(text.Substring(open, close - open), @"//[^\n]*", "");
            Assert.That(Regex.IsMatch(body, @"if\s*\(\s*dot\(\s*n\s*,\s*viewDir\s*\)\s*<\s*0\s*\)\s*n\s*=\s*-\s*n"), Is.False,
                "a normal must not be negated only because it leans away from the view");
            // B165 review: the back of a sheet is on the far side of the drawn triangle AND faces away from the camera.
            // The plane test alone flipped the GPU grass's fixed up normal to down on every blade leaning towards the
            // camera (its plane normal then points down), so SSAO read half the grass upside down.
            Assert.That(Regex.IsMatch(body,
                    @"if\s*\(\s*dot\(\s*n\s*,\s*gn\s*\)\s*<\s*0\s*&&\s*dot\(\s*n\s*,\s*viewDir\s*\)\s*<\s*0\s*\)\s*n\s*=\s*-\s*n"),
                Is.True, "a normal turns only when it is behind the drawn triangle (gn) and faces away from the view");
            Assert.That(body, Does.Contain("cross(ddy(world), ddx(world))"), "gn is the drawn triangle's plane");
        }

        [Test]
        public void ClassicAndRemasteredShadersHaveDepthNormalsPassLoaded()
        {
            string[] required =
            {
                "FFXU/Classic/Map",
                "FFXU/Classic/Character",
                "FFXU/Classic/Cloth",
                "FFXU/Classic/Layer",
                "FFXU/Classic/ProjectedLayer",
                "FFXU/Classic/Water",
                "FFXU/Foliage/Map",
                "FFXU/Flora/MossMap",
                "FFXU/Flora/PathMap",
                "FFXU/Flora/LakeMap",
                "Hidden/FFXU/Look/FoliageGrass",
                "Hidden/FFXU/Look/FloraBush",
                "Hidden/FFXU/Look/FloraCover",
                "Hidden/FFXU/Look/FloraDetail",
                "Hidden/FFXU/Look/FloraJointPlant",
                "Hidden/FFXU/Look/FloraUnderwater",
                "Hidden/FFXU/Look/FloraVine",
            };
            foreach (string name in required)
            {
                var shader = Shader.Find(name);
                Assert.That(shader, Is.Not.Null, $"shader not found: {name}");
                var mat = new Material(shader);
                try
                {
                    int idx = mat.FindPass("DepthNormals");
                    Assert.That(idx, Is.GreaterThanOrEqualTo(0), $"shader {name} is missing a named DepthNormals pass");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(mat);
                }
            }
        }

        [Test]
        public void ParsesCommandLineTokensAndFallsBackOnUnknown()
        {
            Assert.That(AmbientOcclusionSettings.TryParse("on", out bool v) && v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("1", out v) && v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("TRUE", out v) && v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("off", out v) && !v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("0", out v) && !v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("none", out v) && !v, Is.True);
            Assert.That(AmbientOcclusionSettings.TryParse("false", out v) && !v, Is.True);

            Assert.That(AmbientOcclusionSettings.TryParse(null, out _), Is.False);
            Assert.That(AmbientOcclusionSettings.TryParse("", out _), Is.False);
            Assert.That(AmbientOcclusionSettings.TryParse("bogus", out _), Is.False);
            // lane B130: no quality levels; low/high are unknown, not On
            Assert.That(AmbientOcclusionSettings.TryParse("low", out _), Is.False);
            Assert.That(AmbientOcclusionSettings.TryParse("high", out _), Is.False);

            AmbientOcclusionSettings.ResetWarningForTest();
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("--ao=unknown is not on or off"));
            Assert.That(AmbientOcclusionSettings.Parse("unknown", true), Is.True);
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("--ao=unknown is not on or off"));
            Assert.That(AmbientOcclusionSettings.Parse("unknown", false), Is.False);
            // repeated calls with the same unknown token and fallback warn only once (WithOverrides runs many times a session)
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("--ao=low is not on or off"));
            Assert.That(AmbientOcclusionSettings.Parse("low", true), Is.True);
            Assert.That(AmbientOcclusionSettings.Parse("low", true), Is.True);
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
            AmbientOcclusionSettings.ResetWarningForTest();
            Assert.That(AmbientOcclusionSettings.Parse("off", true), Is.False);
            Assert.That(AmbientOcclusionSettings.Parse("on", false), Is.True);
        }

        [Test]
        public void ClassicAlwaysForcesOffAndLabelsReason()
        {
            Assert.That(AmbientOcclusionSettings.Effective(true, classic: true), Is.False);
            Assert.That(AmbientOcclusionSettings.Effective(false, classic: true), Is.False);
            Assert.That(AmbientOcclusionSettings.Effective(true, classic: false), Is.True);
            Assert.That(AmbientOcclusionSettings.Effective(false, classic: false), Is.False);

            Assert.That(AmbientOcclusionSettings.Label(true, classic: true, commandLine: false), Is.EqualTo("Off (Classic look)"));
            Assert.That(AmbientOcclusionSettings.Label(true, classic: true, commandLine: true), Is.EqualTo("Off (Classic look)"));
            Assert.That(AmbientOcclusionSettings.Label(false, classic: true, commandLine: false), Is.EqualTo("Off (Classic look)"));
            Assert.That(AmbientOcclusionSettings.Label(true, classic: false, commandLine: false), Is.EqualTo("On"));
            Assert.That(AmbientOcclusionSettings.Label(false, classic: false, commandLine: false), Is.EqualTo("Off"));
            Assert.That(AmbientOcclusionSettings.Label(true, classic: false, commandLine: true), Is.EqualTo("On (this run)"));
            Assert.That(AmbientOcclusionSettings.Label(false, classic: false, commandLine: true), Is.EqualTo("Off (this run)"));
        }

        [Test]
        public void RuntimeApplyTogglesRendererFeatureAndClassicForcesItOff()
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/FFXU/Settings/PC_RPAsset.asset");
            Assert.That(urp, Is.Not.Null, "PC_RPAsset must exist");
            var feature = AmbientOcclusionRuntime.FindFeature(urp);
            Assert.That(feature, Is.Not.Null, "PC_Renderer must include ScreenSpaceAmbientOcclusion");
            Assert.That(feature.isActive, Is.True,
                "PC_Renderer keeps SSAO active at build time so URP does not strip SSAO shader resources");

            var s = new UserSettings { AmbientOcclusion = true };

            // Remastered + On -> feature active
            LiveLook.ResetForTest(classic: false, pinned: false);
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.True);
            Assert.That(AmbientOcclusionRuntime.Active, Is.True);
            Assert.That(feature.isActive, Is.True);

            // Remastered + Off -> feature inactive
            s.AmbientOcclusion = false;
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.False);
            Assert.That(AmbientOcclusionRuntime.Active, Is.False);
            Assert.That(feature.isActive, Is.False);

            // Remastered + On again -> feature active
            s.AmbientOcclusion = true;
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.True);
            Assert.That(feature.isActive, Is.True);

            // Classic always forces feature off even when setting is On
            LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.False);
            Assert.That(AmbientOcclusionRuntime.Active, Is.False);
            Assert.That(feature.isActive, Is.False);

            // Even a runtime override cannot turn SSAO on in Classic
            AmbientOcclusionRuntime.SetOverride(true, urp);
            Assert.That(AmbientOcclusionRuntime.Active, Is.False);
            Assert.That(feature.isActive, Is.False);

            // Switching back to Remastered re-enables SSAO
            AmbientOcclusionRuntime.SetOverride(null, urp);
            LiveLook.ResetForTest(classic: false, pinned: false);
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.True);
            Assert.That(feature.isActive, Is.True);

            // Lane B149: room suppression turns SSAO off cleanly (even under SetOverride/Apply) and restores it when cleared
            AmbientOcclusionRuntime.SetRoomSuppressed(true, urp);
            Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.True);
            Assert.That(AmbientOcclusionRuntime.Active, Is.False);
            Assert.That(feature.isActive, Is.False);
            AmbientOcclusionRuntime.SetOverride(true, urp);
            Assert.That(AmbientOcclusionRuntime.Active, Is.False);
            Assert.That(feature.isActive, Is.False);
            Assert.That(AmbientOcclusionRuntime.Apply(s, urp), Is.False);
            Assert.That(feature.isActive, Is.False);
            AmbientOcclusionRuntime.SetOverride(null, urp);
            AmbientOcclusionRuntime.SetRoomSuppressed(false, urp);
            Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);
            Assert.That(AmbientOcclusionRuntime.Active, Is.True);
            Assert.That(feature.isActive, Is.True);
        }

        [Test]
        public void UserSettingsPersistsAndOverridesAmbientOcclusion()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                // Fresh load gets default (On)
                var fresh = UserSettings.Load(dir);
                Assert.That(fresh.AmbientOcclusion, Is.EqualTo(AmbientOcclusionSettings.DefaultEnabled));

                // Existing settings.json without AmbientOcclusion keeps default
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60}");
                Assert.That(UserSettings.Load(dir).AmbientOcclusion, Is.EqualTo(AmbientOcclusionSettings.DefaultEnabled));

                // Saving Off survives reload
                fresh.AmbientOcclusion = false;
                fresh.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.AmbientOcclusion, Is.False);

                // --ao and --ssao CLI overrides win without mutating saved preferences
                Assert.That(reloaded.WithOverrides(k => k == "ao" ? "on" : null, _ => false).AmbientOcclusion, Is.True);
                Assert.That(reloaded.WithOverrides(k => k == "ssao" ? "on" : null, _ => false).AmbientOcclusion, Is.True);
                Assert.That(reloaded.AmbientOcclusion, Is.False);

                reloaded.AmbientOcclusion = true;
                Assert.That(reloaded.WithOverrides(k => k == "ao" ? "off" : null, _ => false).AmbientOcclusion, Is.False);
                Assert.That(reloaded.WithOverrides(k => k == "ao" ? "bogus" : null, _ => false).AmbientOcclusion, Is.True);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TuneGridFindsUrpsSsaoSettingsAndLinkXmlKeepsThem()
        {
            // lane B130: the self-test's tune grid reaches URP's private SSAO settings by reflection; a URP update that
            // renames them must fail here, not skip the grid quietly. IL2CPP keeps them through Assets/link.xml.
            var ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            try
            {
                Assert.That(SsaoSelfTest.TuneSettings(ssao, out string why), Is.Not.Null, why);
                Assert.That(SsaoSelfTest.TuneSettings(null, out why), Is.Null);
                Assert.That(why, Is.EqualTo("no SSAO feature"));
            }
            finally { UnityEngine.Object.DestroyImmediate(ssao); }
            string link = File.ReadAllText(Path.Combine(Application.dataPath, "link.xml"));
            Assert.That(link, Does.Contain("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion\""));
            Assert.That(link, Does.Contain("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionSettings\""));
        }

        [Test]
        public void ShippedSsaoDoesNotProjectAnInterleavedGridOntoFaces()
        {
            // B513: the interleaved gradient's 9.69 px diagonal survives even the bilateral filter.
            // Keep this kernel's radius/distribution, not URP's frame-randomised BlueNoise path.
            var settings = SsaoSelfTest.TuneSettings(_feature, out string why);
            Assert.That(settings, Is.Not.Null, why);
            var method = settings!.GetType().GetField("AOMethod",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Instance);
            Assert.That(method, Is.Not.Null);
            Assert.That(method!.GetValue(settings).ToString(), Is.EqualTo("InterleavedGradient"));

            // Use a fresh instance: the feature caches its material on first draw. The old m_Shader
            // field still in PC_Renderer.asset is ignored; the shader comes from GraphicsSettings.
            var feature = UnityEngine.Object.Instantiate(_feature);
            try
            {
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic;
                var type = typeof(ScreenSpaceAmbientOcclusion);
                Assert.That(type.GetMethod("TryPrepareResources", flags)!.Invoke(feature, null), Is.True);
                var material = (Material)type.GetField("m_Material", flags)!.GetValue(feature);
                Assert.That(material.shader.name, Is.EqualTo("Hidden/FFXU/Look/StableSSAO"));
                Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False);
                // URP selects passes by index, not name. Upgrade both sides together.
                var stock = Shader.Find("Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion");
                Assert.That(stock, Is.Not.Null);
                var reference = new Material(stock);
                try
                {
                    Assert.That(material.passCount, Is.EqualTo(reference.passCount));
                    for (int i = 0; i < reference.passCount; i++)
                        Assert.That(material.GetPassName(i), Is.EqualTo(reference.GetPassName(i)), $"pass {i}");
                }
                finally { UnityEngine.Object.DestroyImmediate(reference); }
            }
            finally
            {
                feature.Dispose();
                UnityEngine.Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void ShippedSsaoReadsTheMeshNormalsNotDepth()
        {
            // lane B143: with Source: Depth SSAO rebuilt each pixel's normal from the depth buffer, one flat normal per
            // triangle, and the occlusion drew every model's facets. DepthNormals reads the meshes' smooth normals.
            var ssao = LoadShippedSsaoFeature();
            Assert.That(ssao, Is.Not.Null);
            var settings = SsaoSelfTest.TuneSettings(ssao, out string why);
            Assert.That(settings, Is.Not.Null, why);
            var f = settings!.GetType().GetField("Source",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Instance);
            Assert.That(f, Is.Not.Null, "URP's SSAO settings have no Source field");
            Assert.That(f!.GetValue(settings).ToString(), Is.EqualTo("DepthNormals"));
        }

        [Test]
        public void FloraAndGrassJoinTheDepthNormalsPrepassOnlyWhileSsaoIsOn()
        {
            // lane B143: the GPU flora and grass draw themselves, so they redraw into URP's depth-normals prepass
            // (else they would be missing from SSAO's normals and from the camera depth the water reads).
            AmbientOcclusionRuntime.SetOverride(false);
            Assert.That(DepthNormalsPrepassPass.Wanted, Is.False);
            AmbientOcclusionRuntime.SetOverride(true);
            Assert.That(DepthNormalsPrepassPass.Wanted, Is.EqualTo(AmbientOcclusionRuntime.Active));
            foreach (var t in new[] { typeof(FFXU.Runtime.Looks.Flora.FloraDrawPass), typeof(FFXU.Runtime.Looks.Foliage.FoliageGrass) })
            {
                var nested = t.GetNestedType("Prepass", System.Reflection.BindingFlags.NonPublic);
                Assert.That(nested, Is.Not.Null, t.Name);
                Assert.That(typeof(DepthNormalsPrepassPass).IsAssignableFrom(nested), Is.True, t.Name);
            }
        }
    }
}
