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
        public void TheMirrorClearsToTheCamerasBackgroundAsUrpWould()
        {
            // lane B201 review: the in-graph mirror clears its own texture; URP turned the old mirror camera's sRGB
            // background to linear first (CoreUtils.ConvertSRGBToActiveColorSpace), so the pass must match it
            var look = new Color(.2f, .4f, .6f, 1).gamma;
            var linear = WaterRuntime.MirrorClear(look, ColorSpace.Linear);
            Assert.That(linear.r, Is.EqualTo(look.linear.r).Within(1e-6f));
            Assert.That(linear.g, Is.EqualTo(.4f).Within(1e-3f));
            Assert.That(linear.b, Is.EqualTo(.6f).Within(1e-3f));
            Assert.That(linear.a, Is.EqualTo(1f));
            Assert.That(WaterRuntime.MirrorClear(look, ColorSpace.Gamma), Is.EqualTo(look));
            Assert.That(WaterRuntime.MirrorClear(Color.black, ColorSpace.Linear), Is.EqualTo(Color.black));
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
                // pre-R11 settings.json without a Water field keeps the Remastered default
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"Shadows\":2}");
                var old = UserSettings.Load(dir);
                Assert.That(old.Water, Is.EqualTo(WaterLook.ClearReflections));

                // out-of-range values clamp cleanly; R11's old WaterQuality field (row removed by lane B127) is ignored
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "settings.json"), "{\"Water\":99,\"WaterQuality\":0}");
                var bad = UserSettings.Load(dir);
                Assert.That(bad.Water, Is.EqualTo(WaterLook.ClearReflections));

                Assert.That(WaterRules.Next((WaterLook)(-2), 1), Is.EqualTo(WaterLook.ClearReflections));
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        // ---- lane B127: the mirror only where the water shows ---------------------------------------------------------

        private static WaterRules.Visibility Run(WaterRules.Visibility v, float share, int times)
        {
            for (int i = 0; i < times; i++) v = WaterRules.NextVisibility(v, share);
            return v;
        }

        [Test]
        public void HiddenWaterStopsTheMirrorAfterARunOfResults()
        {
            var v = WaterRules.Visibility.Unknown;
            Assert.That(v.Shown, Is.True, "with no result yet the mirror draws (never a missing one)");
            v = Run(v, 0, WaterRules.HideAfter - 1);
            Assert.That(v.Shown, Is.True, "one result short of the run: still drawn (no flicker from a single frame)");
            v = WaterRules.NextVisibility(v, 0);
            Assert.That(v.Shown, Is.False, "a run of hidden results stops it");
            v = Run(v, 0, 100);
            Assert.That(v.Shown, Is.False);
        }

        [Test]
        public void WaterThatReappearsBringsTheMirrorBackAtOnce()
        {
            var v = Run(WaterRules.Visibility.Unknown, 0, WaterRules.HideAfter * 2);
            Assert.That(v.Shown, Is.False);
            v = WaterRules.NextVisibility(v, WaterRules.MinScreenCoverage);
            Assert.That(v.Shown, Is.True, "one result that sees the water is enough");
            Assert.That(v.HiddenRun, Is.EqualTo(0));
            var hidden = Run(WaterRules.Visibility.Unknown, 0, WaterRules.HideAfter);
            Assert.That(hidden.Shown, Is.False);
            Assert.That(WaterRules.NextVisibility(hidden, float.NaN).Shown, Is.True, "readback error while hidden fails safe to drawn");
        }

        [Test]
        public void PartlyHiddenWaterKeepsTheMirrorAndASliverKeepsTheState()
        {
            // a deck over most of the water, the rest still in view: drawn
            var v = Run(WaterRules.Visibility.Unknown, .05f, 50);
            Assert.That(v.Shown, Is.True);
            // a sliver between the two thresholds keeps whatever the state was: no switching on a deck's edge
            float sliver = WaterRules.MinScreenCoverage * .75f;
            Assert.That(Run(v, sliver, 50).Shown, Is.True, "shown stays shown");
            var hidden = Run(WaterRules.Visibility.Unknown, 0, WaterRules.HideAfter);
            Assert.That(hidden.Shown, Is.False);
            Assert.That(Run(hidden, sliver, 50).Shown, Is.False, "hidden stays hidden");
            // alternating hidden and sliver results never complete a hidden run
            var flicker = WaterRules.Visibility.Unknown;
            for (int i = 0; i < 50; i++) flicker = WaterRules.NextVisibility(flicker, i % 2 == 0 ? 0 : sliver);
            Assert.That(flicker.Shown, Is.True);
        }

        [Test]
        public void ACameraCutStartsOverAndTheMirrorFadesIn()
        {
            Assert.That(WaterRules.CameraCut(Vector3.zero, Vector3.forward, new Vector3(0, 0, 1), Vector3.forward), Is.False,
                "walking: no cut");
            Assert.That(WaterRules.CameraCut(Vector3.zero, Vector3.forward, new Vector3(100, 0, 0), Vector3.forward), Is.True,
                "a jump of 10 m");
            Assert.That(WaterRules.CameraCut(Vector3.zero, Vector3.forward, Vector3.zero, Vector3.right), Is.True, "a 90° turn");
            Assert.That(WaterRules.CameraCut(Vector3.zero, Vector3.forward, Vector3.zero,
                Quaternion.Euler(0, 5, 0) * Vector3.forward), Is.False, "a slow pan");
            Assert.That(WaterRules.Fade(0), Is.EqualTo(0));
            Assert.That(WaterRules.Fade(WaterRules.FadeIn * .5f), Is.EqualTo(.5f).Within(1e-4f));
            Assert.That(WaterRules.Fade(WaterRules.FadeIn), Is.EqualTo(1));
            Assert.That(WaterRules.Fade(float.PositiveInfinity), Is.EqualTo(1), "first frame in a room: full at once");
            float last = 0;
            for (float t = 0; t <= WaterRules.FadeIn; t += .01f)
            {
                Assert.That(WaterRules.Fade(t), Is.GreaterThanOrEqualTo(last));
                last = WaterRules.Fade(t);
            }
            // room entry / camera cut: frame 1 and frame 2 both stay at full strength (NegativeInfinity must not re-arm fade)
            float s1 = WaterRules.ShownSince(float.NaN, false, 10f);
            Assert.That(WaterRules.Fade(10f - s1), Is.EqualTo(1f));
            float s2 = WaterRules.ShownSince(s1, true, 10.016f);
            Assert.That(WaterRules.Fade(10.016f - s2), Is.EqualTo(1f), "frame 2 after room load or cut must not drop to 0");
            // hidden -> reappearing: fades in from 0 over FadeIn
            float s3 = WaterRules.ShownSince(float.NaN, true, 20f);
            Assert.That(WaterRules.Fade(20f - s3), Is.EqualTo(0f));
            Assert.That(WaterRules.Fade(20f + WaterRules.FadeIn - s3), Is.EqualTo(1f));
        }

        [Test]
        public void WaterIsSeenOnlyWhereTheRayMeetsItBeforeTheScene()
        {
            var areas = new List<Rect> { Rect.MinMaxRect(-100, -100, 100, 100) };
            var eye = new Vector3(0, 50, -150);
            // the floor under the water, beyond the surface: water seen
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, -20, 50), false, 0, areas), Is.True);
            // a deck above the water in front of it (Luca's Number 5 Dock): hidden
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, 10, -50), false, 0, areas), Is.False);
            // the water's own surface counts as water
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, .5f, 50), false, 0, areas), Is.True);
            // the sky beyond, looking down past the sheet: hit outside every sheet
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, -20, 5000), true, 0, areas), Is.False);
            // the sky beyond a sheet the ray crosses: seen
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, -1, 100), true, 0, areas), Is.True);
            // looking up, or the eye under the plane: never
            Assert.That(WaterRules.WaterSeen(eye, new Vector3(0, 80, 50), true, 0, areas), Is.False);
            Assert.That(WaterRules.WaterSeen(new Vector3(0, -5, 0), new Vector3(0, -20, 50), false, 0, areas), Is.False);
        }

        [Test]
        public void TheMirrorIsCulledToTheWatersPartOfTheView()
        {
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(new Vector3(0, 10, 0), Quaternion.identity, Vector3.one).inverse;
            var proj = Matrix4x4.Perspective(90f, 1f, 0.5f, 5000f);
            var vp = proj * view;
            var rect = WaterRules.EmptyRect;
            Assert.That(WaterRules.ScreenRect(vp, Rect.MinMaxRect(-5000, -5000, 5000, 5000), 0, ref rect), Is.True);
            Assert.That(rect.x, Is.EqualTo(-1).Within(1e-3f));
            Assert.That(rect.z, Is.EqualTo(1).Within(1e-3f));
            Assert.That(rect.y, Is.EqualTo(-1).Within(1e-3f), "the sea fills the lower half");
            Assert.That(rect.w, Is.EqualTo(0).Within(.01f), "up to the horizon");
            // the culling keeps the lower half (with the ripple's margin): a point high in the sky is out of it
            var cull = WaterRules.CullingFor(rect, proj) * view;
            var sky = cull * new Vector4(0, 900, 1000, 1);
            Assert.That(sky.y / sky.w, Is.GreaterThan(1), "the sky above the water's rectangle is culled");
            var sea = cull * new Vector4(0, 0, 100, 1);
            Assert.That(Mathf.Abs(sea.y / sea.w), Is.LessThanOrEqualTo(1), "what lies over the water stays");
            // no water in view: no rectangle
            var none = WaterRules.EmptyRect;
            Assert.That(WaterRules.ScreenRect(vp, Rect.MinMaxRect(-100, -500, 100, -10), 0, ref none), Is.False);
            // an empty rectangle leaves the projection as it is
            Assert.That(WaterRules.CullingFor(WaterRules.EmptyRect, proj), Is.EqualTo(proj));
        }

        [Test]
        public void LowLeavesSmallAndSunkenPartsOutOfTheMirror()
        {
            var eye = new Vector3(0, 30, 0);
            float ppu = 270 / (2 * Mathf.Tan(30 * Mathf.Deg2Rad)); // a quarter-size mirror of 1080p, 60° view
            Assert.That(WaterRules.MirrorSkips(new Vector3(0, -20, 50), 5, eye, 0, ppu, 0), Is.True,
                "wholly under the water: never in the mirror (both qualities)");
            Assert.That(WaterRules.MirrorSkips(new Vector3(0, -2, 50), 5, eye, 0, ppu, 0), Is.False, "breaks the surface: kept");
            Assert.That(WaterRules.MirrorSkips(new Vector3(0, 5, 3000), 1, eye, 0, ppu, 4), Is.True, "a far pebble: left out");
            Assert.That(WaterRules.MirrorSkips(new Vector3(0, 20, 100), 30, eye, 0, ppu, 4), Is.False, "a near hut: kept");
            Assert.That(WaterRules.MirrorSkips(new Vector3(0, 5, 3000), 1, eye, 0, ppu, 0), Is.False, "High keeps everything above");
        }

        // ---- lane B142 (water-3): open-sea reflection rules -----------------------------------------------------------

        [Test]
        public void RoughFresnelStaysBoundedAndMatchesAtNormalIncidence()
        {
            Assert.That(WaterRules.RoughFresnel(1, .04f, .56f), Is.EqualTo(.04f).Within(1e-5f));
            Assert.That(WaterRules.RoughFresnel(0, .04f, .56f), Is.EqualTo(.56f).Within(1e-5f), "grazing reflection caps below 1");
            Assert.That(WaterRules.RoughFresnel(.1f, .04f, .56f), Is.LessThan(WaterRules.Fresnel(.1f)), "rough sea reflects less than flat glass");
            Assert.That(WaterRules.RoughFresnel(.1f, .04f, .56f), Is.GreaterThan(WaterRules.RoughFresnel(.6f, .04f, .56f)));
        }

        [Test]
        public void FogFactorAttenuatesReflectionsIntoRoomFog()
        {
            Assert.That(WaterRules.FogFactor(100, 500, 2000, 1, 1, 1), Is.EqualTo(0).Within(1e-5f), "before fog starts");
            Assert.That(WaterRules.FogFactor(1250, 500, 2000, 1, 1, 1), Is.EqualTo(.5f).Within(1e-4f), "halfway through fog");
            Assert.That(WaterRules.FogFactor(3000, 500, 2000, 1, 1, 1), Is.EqualTo(1).Within(1e-5f), "fully fogged");
            Assert.That(WaterRules.FogFactor(3000, 500, 2000, 1, .8f, .5f), Is.EqualTo(.4f).Within(1e-4f), "respects limit and _FogEffect");
            Assert.That(WaterRules.FogFactor(3000, 500, 2000, 1, 1, 0), Is.EqualTo(0), "fog disabled on surface");
        }

        [Test]
        public void DistanceAndSheetEdgeFadeEliminateOpenSeaHorizonSeams()
        {
            Assert.That(WaterRules.DistanceFade(200, 450, 1800, .16f), Is.EqualTo(1f).Within(1e-5f), "near docks stay full strength");
            Assert.That(WaterRules.DistanceFade(2000, 450, 1800, .16f), Is.EqualTo(.16f).Within(1e-5f), "far horizon settles at farFloor");
            Assert.That(WaterRules.DistanceFade(1000, 450, 1800, .16f), Is.InRange(.16f, 1f));

            // Besaid beach geometry: level lagoon surrounded by a wider non-level open-sea cylinder
            var lagoon = Sheet(-1600, -1400, 3200, 3000, -2.5f, 1f);
            var cylinder = Sheet(-3000, -3000, 6000, 6000, 46f, 880f);
            var plane = WaterRules.FindPlane(new[] { lagoon, cylinder });
            Assert.That(plane, Is.Not.Null);
            var bounds = WaterRules.FeatheredBounds(plane!.Value.Area, new[] { lagoon, cylinder });
            Assert.That(bounds.x, Is.EqualTo(-1600f).Within(1f));
            Assert.That(bounds.w, Is.EqualTo(1600f).Within(1f));
            Assert.That(WaterRules.SheetEdgeFade(new Vector2(0, 0), bounds, 450f), Is.EqualTo(1f).Within(1e-5f), "lagoon interior stays full");
            Assert.That(WaterRules.SheetEdgeFade(new Vector2(0, 1599f), bounds, 450f), Is.LessThan(.01f), "outer edge meets open sea seamlessly");
            Assert.That(WaterRules.SheetEdgeFade(new Vector2(0, 1375f), bounds, 450f), Is.EqualTo(.5f).Within(.05f));

            // Room with only level sheets (e.g. bsil05 / lchb05): no sides feathered
            var openBounds = WaterRules.FeatheredBounds(plane.Value.Area, new[] { lagoon });
            Assert.That(WaterRules.SheetEdgeFade(new Vector2(-1599f, 1599f), openBounds, 450f), Is.EqualTo(1f));
        }

        [Test]
        public void SeaStyleFlagParsesAndHasDistinctPresets()
        {
            Assert.That(WaterRules.ParseSea("balanced"), Is.EqualTo(WaterSeaStyle.Balanced));
            Assert.That(WaterRules.ParseSea("Deep"), Is.EqualTo(WaterSeaStyle.Deep));
            Assert.That(WaterRules.ParseSea("bright"), Is.EqualTo(WaterSeaStyle.Bright));
            Assert.That(WaterRules.ParseSea("unknown"), Is.Null);
            var deep = WaterRules.SeaTuning.For(WaterSeaStyle.Deep);
            var bal = WaterRules.SeaTuning.For(WaterSeaStyle.Balanced);
            var bright = WaterRules.SeaTuning.For(WaterSeaStyle.Bright);
            Assert.That(deep.MaxReflect, Is.LessThan(bal.MaxReflect));
            Assert.That(bal.MaxReflect, Is.LessThan(bright.MaxReflect));
        }

        // ---- lane B159 (missing-geometry): baked reflection classification --------------------------------------------

        [Test]
        public void BakedReflectionNeverHidesAboveWaterBuildingsOrShips()
        {
            // ptkl02 hut (y=[-9.2, 85.3], water=5.3): extends 80 units above water with 1 mirrored seabed tri
            var hut = new Bounds();
            hut.SetMinMax(new Vector3(-104, -9.2f, -246), new Vector3(23, 85.3f, -124));
            Assert.That(WaterRules.IsBakedReflection(hut, 5.3f, 1, 1), Is.False, "above-water building must never be hidden");

            // ptkl02 ship (y=[-34.3, 146.8], water=5.7): 34 seabed tris total across submeshes, only 2 mirrored
            var ship = new Bounds();
            ship.SetMinMax(new Vector3(-487, -34.3f, -289), new Vector3(-73, 146.8f, 0));
            Assert.That(WaterRules.IsBakedReflection(ship, 5.7f, 34, 2), Is.False, "above-water ship must never be hidden");

            // znkd03 combined bridge + reflection (y=[-87, 86.8], water=0): 100% mirrored below water, but above-water half is real scenery
            var bridge = new Bounds();
            bridge.SetMinMax(new Vector3(-100, -87f, -100), new Vector3(100, 86.8f, 100));
            Assert.That(WaterRules.IsBakedReflection(bridge, 0f, 76, 76), Is.False, "combined above/below mesh must never hide its above-water geometry");

            // tiny underwater coincidence (bika00: 3 seabed tris total)
            var tiny = new Bounds();
            tiny.SetMinMax(new Vector3(-10, -20f, -10), new Vector3(10, -6f, 10));
            Assert.That(WaterRules.IsBakedReflection(tiny, -3.2f, 3, 3), Is.False, "below minimum triangle count");

            // triangle-weighted share below threshold (even if one submesh was 100%)
            var mixedUnderwater = new Bounds();
            mixedUnderwater.SetMinMax(new Vector3(-100, -50f, -100), new Vector3(100, 0f, 100));
            Assert.That(WaterRules.IsBakedReflection(mixedUnderwater, 5f, 34, 2), Is.False, "low overall mirrored ratio");

            // klyt00 genuine upside-down reflection (y=[-199.8, 11.2], water=11.5, 196/200 mirrored)
            var klytReflection = new Bounds();
            klytReflection.SetMinMax(new Vector3(-200, -199.8f, -200), new Vector3(200, 11.2f, 200));
            Assert.That(WaterRules.IsBakedReflection(klytReflection, 11.5f, 200, 196), Is.True, "genuine klyt00 baked reflection stays hidden");

            // znkd10 genuine upside-down reflection (y=[-448.4, 0.0], water=0.0, 21/21 mirrored)
            var znkdReflection = new Bounds();
            znkdReflection.SetMinMax(new Vector3(-300, -448.4f, -300), new Vector3(300, 0f, 300));
            Assert.That(WaterRules.IsBakedReflection(znkdReflection, 0f, 21, 21), Is.True, "genuine znkd10 baked reflection stays hidden");
        }

        // ---- lane B296 (water-looks): the game's baked reflection stays drawn under the mirror -------------------------

        [Test]
        public void BakedReflectionStaysDrawnUnderThePlanarMirror()
        {
            // bika00: the planar mirror cannot see the palms behind the ledge, and from the game's camera it is only F0
            // strong, so hiding the game's upside-down palms left the oasis without them (owner report 2026-12-13)
            Assert.That(WaterRules.HidesBakedReflection(planarMirror: true, legacyHide: false), Is.False);
            Assert.That(WaterRules.HidesBakedReflection(planarMirror: false, legacyHide: false), Is.False);
            Assert.That(WaterRules.HidesBakedReflection(planarMirror: false, legacyHide: true), Is.False, "nothing hides it without the mirror");
            Assert.That(WaterRules.HidesBakedReflection(planarMirror: true, legacyHide: true), Is.True, "--water-hide-baked: the old rule, for A/B");
        }

        [Test]
        public void WaterRuntimeHidesTheBakedReflectionOnlyByTheRule()
        {
            // the class: every room's baked reflection goes through one switch in WaterRuntime.Sync
            string file = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Water", "WaterRuntime.cs");
            string text = System.IO.File.ReadAllText(file);
            Assert.That(text, Does.Contain("WaterRules.HidesBakedReflection(planar, HideBaked)"));
            Assert.That(text, Does.Not.Contain("if (planar) HideMirrored()"), "the mirror alone must not hide the game's reflection");
            Assert.That(System.Text.RegularExpressions.Regex.Matches(text, @"\bHideMirrored\(\)").Count, Is.EqualTo(2),
                "HideMirrored: its definition and the one call behind the rule");
        }

        // ---- lane B164 (water-edges): outer sea surrounds & seamless horizon blend ------------------------------------

        [Test]
        public void OuterSeaSurroundClassificationMatchesOpenSeaRoomsAndExcludesPoolsAndDomes()
        {
            // S.S. Winno (swin02): level disk y=0 R=1258 + outer cylinder R=2010 y=-590..+40
            var swinDisk = Sheet(-1258, -1258, 2516, 2516, 0f, 0f);
            var swinCyl = Sheet(-2010, -2010, 4020, 4020, 40.4f, 631f);
            var swinPlane = WaterRules.FindPlane(new[] { swinDisk, swinCyl })!.Value;
            Assert.That(WaterRules.IsOuterSea(swinDisk, swinPlane), Is.False, "inner level disk is not an outer surround");
            Assert.That(WaterRules.IsOuterSea(swinCyl, swinPlane), Is.True, "swin02 outer sea cylinder is recognized");

            // FeatheredBounds with plane leaves all sides open when the only non-level water is an outer sea surround
            var swinBounds = WaterRules.FeatheredBounds(swinPlane, new[] { swinDisk, swinCyl });
            Assert.That(WaterRules.SheetEdgeFade(new Vector2(1257f, 0f), swinBounds, 450f), Is.EqualTo(1f),
                "no artificial fade ring around the boat once the outer cylinder carries continuous reflections");

            // cdsp02: wide outer bowl horizontally inside the huge inner sheet's AABB
            var cdspDisk = Sheet(-4439, -4439, 8878, 8878, -56.1f, 0f);
            var cdspBowl = Sheet(-3080, -3080, 6160, 6160, -60.4f, 439f);
            var cdspPlane = WaterRules.FindPlane(new[] { cdspDisk, cdspBowl })!.Value;
            Assert.That(WaterRules.IsOuterSea(cdspBowl, cdspPlane), Is.True, "wide outer sea bowl inside sheet AABB");

            // Counterexamples: elevated pool, tall waterfall, sky dome
            var upperPool = Sheet(-100, -100, 200, 200, 42.8f, 0f);
            var waterfall = Sheet(-50, -50, 100, 100, 300f, 300f);
            var skyDome = Sheet(-4000, -4000, 8000, 8000, 2000f, 2500f);
            Assert.That(WaterRules.IsOuterSea(upperPool, swinPlane), Is.False, "elevated level pool is excluded");
            Assert.That(WaterRules.IsOuterSea(waterfall, swinPlane), Is.False, "tall waterfall is excluded");
            Assert.That(WaterRules.IsOuterSea(skyDome, swinPlane), Is.False, "sky dome is excluded");
        }

        [Test]
        public void OuterSeaPlaneDepthAndAlphaBlendAreContinuousAcrossInnerDiskAndOuterCylinder()
        {
            // Ray from swin02 Shot 1 eye (65.9, 65.8, 89.6) hitting inner disk at (862, 0, 394)
            var eye = new Vector3(65.9f, 65.8f, 89.6f);
            var hitDisk = new Vector3(862f, 0f, 394f);
            var viewDir = (hitDisk - eye).normalized;
            var camFwd = new Vector3(5.7f, -0.6f, 2.2f).normalized;
            float diskEyeDepth = Vector3.Dot(hitDisk - eye, camFwd);
            float outerEyeDepth = WaterRules.OuterSeaPlaneDepth(eye.y, 0f, viewDir, camFwd);
            Assert.That(outerEyeDepth, Is.EqualTo(diskEyeDepth).Within(1e-2f),
                "virtual plane depth on the outer cylinder matches the inner disk on the same view ray");

            // Horizon fade is 1 below the horizon and 0 at/above eye level
            Assert.That(WaterRules.OuterSeaHorizonFade(eye.y, 0f, viewDir.y), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(WaterRules.OuterSeaHorizonFade(eye.y, 0f, 0f), Is.EqualTo(0f));
            Assert.That(WaterRules.OuterSeaHorizonFade(eye.y, 0f, 0.05f), Is.EqualTo(0f));
            Assert.That(WaterRules.OuterSeaHorizonFade(-5f, 0f, -0.2f), Is.EqualTo(0f), "eye below water plane");

            // Mode 1 (SrcAlpha/OneMinusSrcAlpha) overlapping inner disk over identical outer sea: zero seam at any alpha
            const float classicRgb = 0.42f, mirrorRgb = 0.08f, baseR = 0.45f;
            float outerOut = WaterRules.BlendAlphaWater(classicRgb, mirrorRgb, baseR, 1f, 0f);
            foreach (float alpha in new[] { 0f, 0.1f, 0.25f, 0.5f, 0.75f, 1f })
            {
                float blended = WaterRules.BlendAlphaWater(classicRgb, mirrorRgb, baseR, alpha, outerOut);
                Assert.That(blended, Is.EqualTo(outerOut).Within(1e-5f), $"alpha={alpha} must leave no seam or halo");
            }
        }

        [Test]
        public void MirrorCameraGlobalsUseMirrorTargetSizeAndInvertObliqueProjection()
        {
            // lane B204: mirror pass runs at RenderPassEvent.BeforeRendering before URP camera setup, so it must set
            // its own per-camera globals for the mirror target across 16:9, 21:9, 4:3 and scaled main cameras.
            var mainEye = new Vector3(12f, 25f, -40f);
            const float planeY = 4f;
            var mirrorEye = new Vector3(mainEye.x, 2f * planeY - mainEye.y, mainEye.z);
            var mainView = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
                * Matrix4x4.TRS(mainEye, Quaternion.Euler(18f, 20f, 0f), Vector3.one).inverse;
            var mirrorView = mainView * WaterRules.Mirror(planeY);

            foreach (var (w, h) in new[] { (1280, 720), (1720, 720), (960, 720) })
            {
                var mirrorSize = WaterRules.ReflectionSize(w, h, 0.5f);
                var proj = Matrix4x4.Perspective(60f, (float)w / h, 0.5f, 5000f);
                // Apply an actual oblique water clip plane (matching WaterRuntime.EnqueueMirror)
                var cpos = mirrorView.MultiplyPoint(new Vector3(0f, planeY, 0f));
                var cnormal = mirrorView.MultiplyVector(Vector3.up).normalized;
                var clipPlane = new Vector4(cnormal.x, cnormal.y, cnormal.z, -Vector3.Dot(cpos, cnormal));
                var q = proj.inverse * new Vector4(Mathf.Sign(clipPlane.x), Mathf.Sign(clipPlane.y), 1f, 1f);
                var c = clipPlane * (2f / Vector4.Dot(clipPlane, q));
                var oblique = proj;
                oblique[2] = c.x - oblique[3];
                oblique[6] = c.y - oblique[7];
                oblique[10] = c.z - oblique[11];
                oblique[14] = c.w - oblique[15];

                var p = new OffscreenCameraGlobals.Params(mirrorView, oblique, mirrorEye, 0.5f, 5000f,
                    mirrorSize.x, mirrorSize.y, msaaSamples: 1, time: 42f, deltaTime: 1f / 60f, smoothDeltaTime: 1f / 60f);
                var r = new OffscreenCameraGlobals.Resolved(in p, yFlipped: true, reversedZ: true);

                Assert.That(r.ScreenParams.x, Is.EqualTo(mirrorSize.x), $"mirror width for {w}x{h}");
                Assert.That(r.ScreenParams.y, Is.EqualTo(mirrorSize.y), $"mirror height for {w}x{h}");
                Assert.That(r.ProjectionParams.x, Is.EqualTo(-1f), "y-flipped RT projection sign");
                Assert.That(r.OrthoParams, Is.EqualTo(Vector4.zero), "mirror is perspective, never stale ortho");
                Assert.That(r.WorldSpaceCameraPos, Is.EqualTo(new Vector4(mirrorEye.x, mirrorEye.y, mirrorEye.z, 0f)));
                var pInv = r.GpuProjection * r.InverseProjection;
                var vpInv = r.GpuProjection * r.View * r.InverseViewProjection;
                for (int row = 0; row < 4; row++)
                    for (int col = 0; col < 4; col++)
                    {
                        Assert.That(pInv[row, col], Is.EqualTo(row == col ? 1f : 0f).Within(1e-3f),
                            $"Oblique GpuP*InvP[{row},{col}] at {w}x{h}");
                        Assert.That(vpInv[row, col], Is.EqualTo(row == col ? 1f : 0f).Within(1e-3f),
                            $"Oblique VP*InvVP[{row},{col}] at {w}x{h}");
                    }
            }
        }

        // ---- lane B352 (sin-water): rebuilt 2D room floors must never write active depth over FXDR water/floor effects ----

        [Test]
        public void RebuiltTwoDRoomFloorNeverWritesDepthOverFxdrWaterEffects()
        {
            // sins00 (Sin - Near Airship), znkd12, znkd13, bvyt03, guad03, bsvr06: 2D painted rooms whose water, clouds,
            // caustics or floor glow are 3D FXDR effects at/below y=0. Writing walk-mesh depth in UniversalForward or
            // DepthOnly into activeDepthTexture clips those effects to the sharp walk-mesh polygon.
            string shaderPath = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Rooms3D", "Resources", "FfxuRoomFloor.shader");
            string text = System.IO.File.ReadAllText(shaderPath);
            Assert.That(text, Does.Contain("Name \"FloorShadow\""), "real-time shadow receiver pass stays");
            Assert.That(text, Does.Not.Contain("Name \"FloorDepth\""), "walk-mesh floor must not write active depth in UniversalForward");
            Assert.That(text, Does.Not.Contain("\"LightMode\"=\"UniversalForward\""), "no UniversalForward depth write on walk-mesh floor");
            Assert.That(text, Does.Not.Contain("\"LightMode\"=\"DepthOnly\""), "no DepthOnly prepass depth write on walk-mesh floor");
        }
    }
}
