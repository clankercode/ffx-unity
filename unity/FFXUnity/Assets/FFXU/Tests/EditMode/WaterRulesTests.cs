// FFXU (lane R11, water): the Remastered water's rules: clarity by depth, the mirror plane, the setting, and the
// game's water material left exactly as it was.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Water;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class WaterRulesTests
    {
        private static readonly WaterRules.Clarity C = WaterRules.Clarity.Default;

        [Test]
        public void ShallowWaterShowsMoreOfTheFloorThanDeep()
        {
            float shallow = WaterRules.Transmission(5, 1, C), mid = WaterRules.Transmission(30, 1, C),
                deep = WaterRules.Transmission(200, 1, C);
            Assert.That(shallow, Is.GreaterThan(mid));
            Assert.That(mid, Is.GreaterThan(deep));
            Assert.That(shallow, Is.LessThanOrEqualTo(C.Most), "the shallows never vanish entirely");
            Assert.That(deep, Is.LessThan(.01f), "deep water stays deep (the game's colour)");
        }

        [Test]
        public void WithNoFloorTheGamesLookStays()
        {
            Assert.That(WaterRules.Transmission(0, 1, C), Is.EqualTo(0), "the surface in front of nothing nearer");
            Assert.That(WaterRules.Transmission(-3, 1, C), Is.EqualTo(0), "a scene in front of the water");
            Assert.That(WaterRules.Transmission(C.Floor + 1, 1, C), Is.EqualTo(0), "past the floor limit: no floor modelled");
            Assert.That(WaterRules.Transmission(float.PositiveInfinity, 1, C), Is.EqualTo(0), "the sky behind");
            Assert.That(WaterRules.Transmission(float.NaN, 1, C), Is.EqualTo(0));
            Assert.That(WaterRules.Path(10, 50, 1, true), Is.EqualTo(float.PositiveInfinity), "sky is no floor");
            Assert.That(WaterRules.Transmission(WaterRules.Path(10, 50, 1, true), 1, C), Is.EqualTo(0));
        }

        [Test]
        public void TheFloorLimitFadesInWithoutAnEdge()
        {
            float before = WaterRules.Transmission(C.Floor * .79f, 1, WaterRules.Clarity.Clearer);
            float near = WaterRules.Transmission(C.Floor * .999f, 1, WaterRules.Clarity.Clearer);
            Assert.That(near, Is.LessThan(before));
            Assert.That(near, Is.LessThan(1e-3f));
        }

        [Test]
        public void GrazingViewsReflectMoreAndShowLessFloor()
        {
            Assert.That(WaterRules.Fresnel(1), Is.EqualTo(.02f).Within(1e-4f));
            Assert.That(WaterRules.Fresnel(0), Is.EqualTo(1).Within(1e-4f));
            Assert.That(WaterRules.Fresnel(.2f), Is.GreaterThan(WaterRules.Fresnel(.8f)));
            Assert.That(WaterRules.Transmission(10, .1f, C), Is.LessThan(WaterRules.Transmission(10, 1, C)));
        }

        [Test]
        public void TheClearerStepSeesFurther()
        {
            Assert.That(WaterRules.Transmission(40, 1, WaterRules.Clarity.Clearer), Is.GreaterThan(WaterRules.Transmission(40, 1, C)));
            var v = C.ToShader();
            Assert.That(v.x, Is.EqualTo(1f / C.Length).Within(1e-6f));
            Assert.That(v.y, Is.EqualTo(C.Most));
            Assert.That(v.z, Is.EqualTo(C.Floor));
        }

        [Test]
        public void PathFollowsTheViewRay()
        {
            Assert.That(WaterRules.Path(100, 130, 1, false), Is.EqualTo(30).Within(1e-4f));
            Assert.That(WaterRules.Path(100, 130, 2, false), Is.EqualTo(60).Within(1e-4f), "an oblique ray crosses more water");
            Assert.That(WaterRules.Path(100, 130, .5f, false), Is.EqualTo(30).Within(1e-4f), "never shorter than the depth");
        }

        private static WaterRules.Surface Sheet(float x, float z, float w, float d, float top, float thick = 0)
        {
            var b = new Bounds(new Vector3(x + w / 2, top - thick / 2, z + d / 2), new Vector3(w, thick, d));
            return new WaterRules.Surface(b);
        }

        [Test]
        public void ThePlaneIsTheHeightWithTheMostLevelWater()
        {
            var list = new List<WaterRules.Surface>
            {
                Sheet(0, 0, 100, 100, 0),          // the sea, 10 000
                Sheet(100, 0, 50, 100, 2),         // a sibling sheet at nearly the same height, 5 000
                Sheet(-40, -40, 30, 30, 40),       // a pool up the hill, 900
                Sheet(0, 0, 200, 200, -50, 400),   // a dome (not level): never a mirror
            };
            var plane = WaterRules.FindPlane(list);
            Assert.That(plane, Is.Not.Null);
            Assert.That(plane!.Value.Height, Is.EqualTo(2).Within(1e-4f).Or.EqualTo(0).Within(1e-4f));
            Assert.That(plane.Value.Covered, Is.EqualTo(15000).Within(1));
            Assert.That(plane.Value.Area.xMin, Is.EqualTo(0).Within(1e-3f));
            Assert.That(plane.Value.Area.xMax, Is.EqualTo(150).Within(1e-3f));
            Assert.That(plane.Value.Holds(new Bounds(new Vector3(0, 1, 0), Vector3.one)), Is.True);
            Assert.That(plane.Value.Holds(new Bounds(new Vector3(0, 40, 0), Vector3.one)), Is.False);
        }

        [Test]
        public void TiesGoToTheHigherWaterAndNoLevelWaterIsNoPlane()
        {
            var tie = WaterRules.FindPlane(new[] { Sheet(0, 0, 10, 10, -20), Sheet(0, 0, 10, 10, 30) });
            Assert.That(tie!.Value.Height, Is.EqualTo(30).Within(1e-4f));
            Assert.That(WaterRules.FindPlane(new[] { Sheet(0, 0, 100, 100, 0, 300) }), Is.Null);
            Assert.That(WaterRules.FindPlane(new List<WaterRules.Surface>()), Is.Null);
        }

        [Test]
        public void TheMirrorReflectsAboutThePlane()
        {
            var m = WaterRules.Mirror(5);
            Assert.That(Vector3.Distance(m.MultiplyPoint(new Vector3(3, 12, -4)), new Vector3(3, -2, -4)), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(m.MultiplyPoint(new Vector3(1, 5, 1)), new Vector3(1, 5, 1)), Is.LessThan(1e-4f));
            Assert.That(m.determinant, Is.EqualTo(-1).Within(1e-4f), "the handedness flips: cull the other faces");
        }

        [Test]
        public void TheReflectionIsDrawnAtAFractionOfTheView()
        {
            Assert.That(WaterRules.ReflectionSize(2560, 1440, .5f), Is.EqualTo(new Vector2Int(1280, 720)));
            Assert.That(WaterRules.ReflectionSize(2560, 1440, .25f), Is.EqualTo(new Vector2Int(640, 360)));
            Assert.That(WaterRules.ReflectionSize(100, 80, .25f), Is.EqualTo(new Vector2Int(64, 64)));
        }

        [Test]
        public void TheSettingParsesAndCycles()
        {
            Assert.That(WaterRules.Parse("classic"), Is.EqualTo(WaterLook.Classic));
            Assert.That(WaterRules.Parse("Clear"), Is.EqualTo(WaterLook.Clear));
            Assert.That(WaterRules.Parse("reflections"), Is.EqualTo(WaterLook.ClearReflections));
            Assert.That(WaterRules.Parse("x"), Is.Null);
            Assert.That(WaterRules.Parse(null), Is.Null);
            Assert.That(WaterRules.ParseMethod("ssr"), Is.EqualTo(WaterReflectionMethod.ScreenSpace));
            Assert.That(WaterRules.ParseMethod("planar"), Is.EqualTo(WaterReflectionMethod.Planar));
            Assert.That(WaterRules.Next(WaterLook.ClearReflections, 1), Is.EqualTo(WaterLook.Classic));
            Assert.That(WaterRules.Next(WaterLook.Classic, -1), Is.EqualTo(WaterLook.ClearReflections));
            Assert.That(WaterRules.Label(WaterLook.ClearReflections), Is.EqualTo("Clear with reflections"));
            Assert.That(new UserSettings().Water, Is.EqualTo(WaterLook.ClearReflections), "the Remastered default");
        }

        [Test]
        public void TheBlendModeIsReadFromTheGamesState()
        {
            Assert.That(WaterRuntime.BlendMode((int)BlendMode.One, (int)BlendMode.OneMinusSrcAlpha), Is.EqualTo(0));
            Assert.That(WaterRuntime.BlendMode((int)BlendMode.SrcAlpha, (int)BlendMode.OneMinusSrcAlpha), Is.EqualTo(1));
            Assert.That(WaterRuntime.BlendMode((int)BlendMode.One, (int)BlendMode.Zero), Is.EqualTo(2));
            Assert.That(WaterRuntime.BlendMode((int)BlendMode.SrcAlpha, (int)BlendMode.One), Is.EqualTo(2));
        }

        [Test]
        public void TheGamesWaterMaterialIsUnchangedInClassic()
        {
            // the import's water as ClassicMaterials makes it: no Remastered keyword, no clarity, the game's blend
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PhyReWaterShader\","
                + "\"ffx_switches\":{\"REFRACTION_ENABLED\":1,\"TEXTURE_ENABLED\":1},"
                + "\"ffx_passes\":[{\"pass\":\"postTransparent\",\"depth_func\":\"LESS_EQUAL\",\"depth_write\":false}]}}]}");
            var m = ClassicMaterials.Apply(extras.Materials[0], null, 0, false, false);
            try
            {
                Assert.That(m.shader.name, Is.EqualTo("FFXU/Classic/Water"));
                Assert.That(m.IsKeywordEnabled(WaterRuntime.Keyword), Is.False);
                Assert.That(m.GetVector("_WaterClarity"), Is.EqualTo(Vector4.zero));
                Assert.That(m.IsKeywordEnabled("FFX_REFRACTION"), Is.True);
                Assert.That(m.GetFloat("_SrcBlend"), Is.EqualTo((float)BlendMode.One));
                Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));
                var keywords = new List<string>(m.shaderKeywords);
                keywords.Sort();
                Assert.That(string.Join(",", keywords), Does.Not.Contain("FFXU_WATER"));
            }
            finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void TransformBoundsKeepsFlatWaterSubmeshLevel()
        {
            var local = new Bounds(new Vector3(10, -0.5f, 20), new Vector3(100, 0.2f, 150));
            var matrix = Matrix4x4.TRS(new Vector3(5, 10, -5), Quaternion.identity, new Vector3(10, 10, 10));
            var world = WaterRules.TransformBounds(local, matrix);
            Assert.That(world.center.y, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(world.size.y, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(world.size.x, Is.EqualTo(1000f).Within(1e-2f));
            Assert.That(new WaterRules.Surface(world).Level, Is.True);
        }

        [Test]
        public void ScreenCoverageMeasuresVisibleWaterAndSkipsTinyOrOffscreen()
        {
            // camera at (0, 10, 0) looking straight along +Z (right-handed view space: forward is -Z_view)
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(new Vector3(0, 10, 0), Quaternion.identity, Vector3.one).inverse;
            var proj = Matrix4x4.Perspective(90f, 1f, 0.5f, 5000f);
            var vp = proj * view;

            // huge plane extending behind the camera fills the lower half of the viewport (~50%)
            float sea = WaterRules.ScreenCoverage(vp, Rect.MinMaxRect(-5000, -5000, 5000, 5000), 0f);
            Assert.That(sea, Is.EqualTo(0.5f).Within(0.02f));

            // sheet completely behind the camera has zero coverage
            float behind = WaterRules.ScreenCoverage(vp, Rect.MinMaxRect(-100, -500, 100, -10), 0f);
            Assert.That(behind, Is.EqualTo(0f));

            // tiny far puddle is below MinScreenCoverage
            float tiny = WaterRules.ScreenCoverage(vp, Rect.MinMaxRect(-2, 1000, 2, 1004), 0f);
            Assert.That(tiny, Is.LessThan(WaterRules.MinScreenCoverage));

            // camera looking straight up at the sky sees zero coverage of the water below
            var upView = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(new Vector3(0, 10, 0), Quaternion.Euler(-70, 0, 0), Vector3.one).inverse;
            Assert.That(WaterRules.ScreenCoverage(proj * upView, Rect.MinMaxRect(-5000, -5000, 5000, 5000), 0f), Is.EqualTo(0f));
        }

        [Test]
        public void OldSettingsFileGetsWaterDefaultsAndInvalidValuesClamp()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-water-settings-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                // pre-R11 settings.json without Water or WaterQuality fields keeps Remastered defaults
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"Shadows\":2}");
                var old = UserSettings.Load(dir);
                Assert.That(old.Water, Is.EqualTo(WaterLook.ClearReflections));
                Assert.That(old.WaterQuality, Is.EqualTo(1));

                // out-of-range values clamp cleanly
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "settings.json"), "{\"Water\":99,\"WaterQuality\":-5}");
                var bad = UserSettings.Load(dir);
                Assert.That(bad.Water, Is.EqualTo(WaterLook.ClearReflections));
                Assert.That(bad.WaterQuality, Is.EqualTo(0));

                Assert.That(WaterRules.Next((WaterLook)(-2), 1), Is.EqualTo(WaterLook.ClearReflections));
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }
    }
}
