using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>Lane B11 (viewport): the aspect policy's projection maths at every window shape.</summary>
    public sealed class ViewportTests
    {
        private static readonly (string Name, float Aspect)[] Shapes =
        {
            ("1:2", 0.5f), ("9:16", 9f / 16f), ("1:1", 1f), ("4:3", 4f / 3f), ("16:10", 1.6f), ("16:9", 16f / 9f),
            ("21:9", 21f / 9f), ("2.23:1", 2989f / 1343f), ("32:9", 32f / 9f),
        };
        private const float Fov = 0.76f, Near = 0.5f, Far = 65536f;

        /// <summary>Before lane B11: StateView3D's projection (and MapLayers.Projection3D's).</summary>
        private static Matrix4x4 Before(float fovY, float squeeze, Vector2 shift, float offsetY, float aspect)
        {
            float h = Near * Mathf.Tan(fovY / 2) / squeeze, w = h * aspect;
            float dx = -shift.x * w, dy = -(shift.y * squeeze + offsetY) * h;
            return Matrix4x4.Frustum(-w + dx, w + dx, -h + dy, h + dy, Near, Far);
        }

        private static Vector2 Ndc(Matrix4x4 p, Vector3 v)
        {
            var c = p * new Vector4(v.x, v.y, v.z, 1);
            return new Vector2(c.x / c.w, c.y / c.w);
        }

        /// <summary>Half the horizontal and vertical field of view the projection shows, as tangents.</summary>
        private static Vector2 HalfTangents(Matrix4x4 p) => new Vector2(1f / p.m00, 1f / p.m11);

        [Test]
        public void FromFourThreeUpTheProjectionIsExactlyTheGamesHorPlus()
        {
            var shift = new Vector2(0.03f, -0.02f);
            foreach (var (name, aspect) in Shapes)
            {
                if (aspect < Viewport.BoxAspect - 1e-6f) continue;
                var f = Viewport.For(aspect);
                Assert.That(f.ScaleY, Is.EqualTo(1f), name);
                foreach (bool squeezed in new[] { false, true })
                {
                    float squeeze = squeezed ? 4f / 3f : 1f, offset = squeezed ? -0.2567f : 0f;
                    var now = Viewport.Projection(f, Fov, squeeze, shift, offset, Near, Far);
                    var before = Before(Fov, squeeze, shift, offset, aspect);
                    for (int i = 0; i < 16; i++) Assert.That(now[i], Is.EqualTo(before[i]).Within(1e-6f), $"{name} squeezed={squeezed} m[{i}]");
                }
            }
        }

        [Test]
        public void SixteenNineIsUnchangedAndNotCapped()
        {
            var f = Viewport.For(16f / 9f, Viewport.MaxAspect(true, CutsceneWidth.Sixteen9));
            Assert.That(f.ScaleY, Is.EqualTo(1f));
            Assert.That(f.CapWidth, Is.EqualTo(1f));
            Assert.That(f.Capped, Is.False);
            Assert.That(Viewport.LayerScaleX(f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(Viewport.LayerScaleY(f), Is.EqualTo(1f));
        }

        [Test]
        public void TheFourThreeBoxIsAlwaysOnScreen()
        {
            // the box: the game's vertical half angle, and 4/3 of it across
            float ty = Mathf.Tan(Fov / 2), tx = ty * Viewport.BoxAspect;
            foreach (var (name, aspect) in Shapes)
            {
                var p = Viewport.Projection(Viewport.For(aspect), Fov, 1, Vector2.zero, 0, Near, Far);
                var t = HalfTangents(p);
                Assert.That(t.x, Is.GreaterThanOrEqualTo(tx - 1e-5f), $"{name}: the box's width");
                Assert.That(t.y, Is.GreaterThanOrEqualTo(ty - 1e-5f), $"{name}: the box's height");
                // the box's corners project inside the window
                foreach (var corner in new[] { new Vector3(tx, ty, -1), new Vector3(-tx, -ty, -1) })
                {
                    var n = Ndc(p, corner);
                    Assert.That(Mathf.Abs(n.x), Is.LessThanOrEqualTo(1f + 1e-4f), $"{name} corner x");
                    Assert.That(Mathf.Abs(n.y), Is.LessThanOrEqualTo(1f + 1e-4f), $"{name} corner y");
                }
            }
        }

        [Test]
        public void BelowFourThreeTheBoxWidthIsKeptAndTheHeightGrows()
        {
            float ty = Mathf.Tan(Fov / 2), tx = ty * Viewport.BoxAspect;
            foreach (var aspect in new[] { 0.5f, 9f / 16f, 1f, 1.2f })
            {
                var f = Viewport.For(aspect);
                Assert.That(f.VertMinus, Is.True);
                Assert.That(f.ScaleY, Is.EqualTo(Viewport.BoxAspect / aspect).Within(1e-5f));
                var t = HalfTangents(Viewport.Projection(f, Fov, 1, Vector2.zero, 0, Near, Far));
                Assert.That(t.x, Is.EqualTo(tx).Within(1e-5f), $"{aspect}: the horizontal view is the box's");
                Assert.That(t.y / t.x, Is.EqualTo(1f / aspect).Within(1e-4f), $"{aspect}: the window's shape");
            }
        }

        [Test]
        public void ShiftAndOffsetStayAtTheirPlaceInTheBoxUnderVertMinus()
        {
            // a point the game puts at the box's centre, with a shift: same horizontal place, same place in the box
            var shift = new Vector2(0.1f, 0.05f);
            var at43 = Viewport.Projection(Viewport.For(4f / 3f), Fov, 1, shift, 0, Near, Far);
            var at12 = Viewport.Projection(Viewport.For(0.5f), Fov, 1, shift, 0, Near, Far);
            var v = new Vector3(0.2f, 0.1f, -3f);
            var a = Ndc(at43, v);
            var b = Ndc(at12, v);
            Assert.That(b.x, Is.EqualTo(a.x).Within(1e-4f));
            // vertically the box is 1/ScaleY of the window: the place within it is the same
            Assert.That(b.y, Is.EqualTo(a.y / Viewport.For(0.5f).ScaleY).Within(1e-4f));
        }

        [Test]
        public void LayersFollowTheThreeDAtEveryShape()
        {
            // a painted pixel and the 3D point the 16:9 game draws on it land on the same place in any window
            var shift = new Vector2(0.04f, 0f);
            foreach (var (name, aspect) in Shapes)
            {
                var f = Viewport.For(aspect);
                var p = Viewport.Projection(f, Fov, 1, shift, 0, Near, Far);
                float sx = Viewport.LayerScaleX(f), sy = Viewport.LayerScaleY(f);
                foreach (var (gx, gy) in new[] { (-1f, -1f), (0.5f, 0.25f), (1f, 1f), (0f, 0f) })
                {
                    // the game's 16:9 clip position (gx, gy) with zero shift: the view point on it at depth d
                    float d = 7f, ty = Mathf.Tan(Fov / 2);
                    var view = new Vector3(gx * d * ty * Viewport.GameAspect, gy * d * ty, -d);
                    var threeD = Ndc(p, view);
                    // the layer shader: x = gx * scaleX + shift.x, y = gy * scaleY (window.y 1, offset 0, shift.y 0)
                    var layer = new Vector2(gx * sx + shift.x, gy * sy);
                    Assert.That(layer.x, Is.EqualTo(threeD.x).Within(1e-4f), $"{name} x at ({gx},{gy})");
                    Assert.That(layer.y, Is.EqualTo(threeD.y).Within(1e-4f), $"{name} y at ({gx},{gy})");
                }
            }
        }

        [Test]
        public void TheCutsceneCapCoversOnlyWhatIsPastIt()
        {
            Assert.That(Viewport.MaxAspect(false, CutsceneWidth.Sixteen9), Is.EqualTo(float.PositiveInfinity));
            Assert.That(Viewport.MaxAspect(true, CutsceneWidth.Full), Is.EqualTo(float.PositiveInfinity));
            var f = Viewport.For(32f / 9f, Viewport.MaxAspect(true, CutsceneWidth.Sixteen9));
            Assert.That(f.CapWidth, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(f.ScaleY, Is.EqualTo(1f), "the projection itself is not changed by the cap");
            var u = Viewport.For(32f / 9f, Viewport.MaxAspect(true, CutsceneWidth.TwentyOne9));
            Assert.That(u.CapWidth, Is.EqualTo(21f / 32f).Within(1e-6f));
            Assert.That(Viewport.For(21f / 9f, Viewport.MaxAspect(true, CutsceneWidth.TwentyOne9)).Capped, Is.False);
            Assert.That(Viewport.For(4f / 3f, Viewport.MaxAspect(true, CutsceneWidth.Sixteen9)).Capped, Is.False);
        }

        [Test]
        public void ACutsceneIsAFieldSceneThePlayerDoesNotControl()
        {
            Assert.That(Viewport.IsCutscene(playerControl: false, battle: false, mapChange: false, loading: false), Is.True);
            Assert.That(Viewport.IsCutscene(true, false, false, false), Is.False);
            Assert.That(Viewport.IsCutscene(false, true, false, false), Is.False, "battles have their own cameras");
            Assert.That(Viewport.IsCutscene(false, false, true, false), Is.False);
            Assert.That(Viewport.IsCutscene(false, false, false, true), Is.False);
        }

        [Test]
        public void BadAspectsFallBackToTheGamesFrame()
        {
            foreach (var bad in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            {
                var f = Viewport.For(bad);
                Assert.That(f.WindowAspect, Is.EqualTo(16f / 9f), bad.ToString());
                Assert.That(f.ScaleY, Is.EqualTo(1f));
            }
        }

        [Test]
        public void CutsceneWidthParses()
        {
            Assert.That(Viewport.ParseCutsceneWidth("16:9"), Is.EqualTo(CutsceneWidth.Sixteen9));
            Assert.That(Viewport.ParseCutsceneWidth("21:9"), Is.EqualTo(CutsceneWidth.TwentyOne9));
            Assert.That(Viewport.ParseCutsceneWidth("full"), Is.EqualTo(CutsceneWidth.Full));
            Assert.That(Viewport.ParseCutsceneWidth("x"), Is.Null);
        }

        [Test]
        public void ScreenPointToRayMatchesIndependentProjectionAtEveryAspect()
        {
            // B70's click-to-move picks through Camera.ScreenPointToRay: prove the ray from an independently projected
            // screen pixel passes through the 3D world point at every aspect (including 21:9 and 1:2), with a rotated/
            // translated camera, non-zero shift, and both 3D and squeezed 2D frustums.
            var cases = new (string Name, int W, int H, float Squeeze, Vector2 Shift, float OffsetY)[]
            {
                ("4:3", 1440, 1080, 1f, new Vector2(0.02f, -0.01f), 0f),
                ("16:9", 1920, 1080, 1f, new Vector2(0.03f, 0.02f), 0f),
                ("21:9", 1920, 822, 1f, new Vector2(-0.04f, 0.015f), 0f),
                ("32:9", 1920, 540, 1f, Vector2.zero, 0f),
                ("9:16", 608, 1080, 1f, new Vector2(0.02f, -0.03f), 0f),
                ("1:2 3D", 540, 1080, 1f, new Vector2(0.03f, -0.02f), 0f),
                ("1:2 2D squeezed", 540, 1080, 4f / 3f, new Vector2(0.04f, 0.018f), -0.2567f),
                ("21:9 2D squeezed", 1920, 822, 4f / 3f, new Vector2(-0.03f, -0.02f), -0.2567f),
            };
            var go = new GameObject("viewport test camera");
            try
            {
                go.transform.SetPositionAndRotation(new Vector3(12f, 4.5f, -8f), Quaternion.Euler(14f, -32f, 0f));
                var cam = go.AddComponent<Camera>();
                cam.nearClipPlane = Near; cam.farClipPlane = Far;
                foreach (var (name, w, h, squeeze, shift, offsetY) in cases)
                {
                    var rt = new RenderTexture(w, h, 0);
                    try
                    {
                        cam.targetTexture = rt;
                        Assert.That(cam.pixelWidth, Is.EqualTo(w), $"{name}: pixelWidth");
                        Assert.That(cam.pixelHeight, Is.EqualTo(h), $"{name}: pixelHeight");
                        float aspect = cam.aspect;
                        var proj = Viewport.Projection(Viewport.For(aspect), Fov, squeeze, shift, offsetY, Near, Far);
                        cam.projectionMatrix = proj;
                        // pick a world point comfortably in front of the rotated camera (view space z = -12)
                        var viewPoint = new Vector3(1.1f, -0.7f, -12f);
                        var world = cam.cameraToWorldMatrix.MultiplyPoint3x4(viewPoint);
                        // project independently with proj * worldToCameraMatrix (not cam.WorldToScreenPoint)
                        var clip = proj * (cam.worldToCameraMatrix * new Vector4(world.x, world.y, world.z, 1f));
                        var ndc = new Vector2(clip.x / clip.w, clip.y / clip.w);
                        var pixel = new Vector3((ndc.x * 0.5f + 0.5f) * w, (ndc.y * 0.5f + 0.5f) * h, 0f);
                        var ray = cam.ScreenPointToRay(pixel);
                        float along = Vector3.Dot(world - ray.origin, ray.direction.normalized);
                        Assert.That(along, Is.GreaterThan(0f), $"{name}: world point ahead of ray");
                        float dist = Vector3.Distance(world, ray.origin + ray.direction.normalized * along);
                        Assert.That(dist, Is.LessThan(1e-3f), $"{name}: ray miss distance");
                    }
                    finally
                    {
                        cam.targetTexture = null;
                        rt.Release();
                        Object.DestroyImmediate(rt);
                    }
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void SafeAreaFitClampsLandscapePortraitAndSquare()
        {
            var prev = FFXU.Runtime.UI.SafeArea.CurrentLayout;
            FFXU.Runtime.UI.SafeArea.SetLayout(FFXU.Runtime.UI.UiLayout.FullWidth);
            try
            {
                // Default (Full width, build 060): 4:3, 16:9, 21:9, 32:9 across 720p..8K all span full panel
                foreach (var (w, h) in new[] { (1280f, 960f), (1280f, 720f), (1920f, 1080f), (2100f, 900f), (2560f, 720f), (3840f, 2160f), (7680f, 4320f) })
                {
                    var r = FFXU.Runtime.UI.SafeArea.Fit(w, h);
                    Assert.That(r, Is.EqualTo(new Rect(0, 0, w, h)), $"{w}x{h}");
                }
                // 5:4 narrow landscape and 1:1 square: full panel (unchanged from B11)
                Assert.That(FFXU.Runtime.UI.SafeArea.Fit(1000f, 1000f), Is.EqualTo(new Rect(0, 0, 1000f, 1000f)));
                Assert.That(FFXU.Runtime.UI.SafeArea.Fit(1250f, 1000f), Is.EqualTo(new Rect(0, 0, 1250f, 1000f)));
                // 9:16 and 3:4 portrait edges: full panel
                var nine16 = FFXU.Runtime.UI.SafeArea.Fit(960f, 960f * 16f / 9f);
                Assert.That(nine16.x, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(nine16.y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(nine16.width, Is.EqualTo(960f).Within(1e-3f));
                Assert.That(FFXU.Runtime.UI.SafeArea.Fit(960f, 1280f), Is.EqualTo(new Rect(0, 0, 960f, 1280f)));
                // 1:2 portrait (taller than 9:16): B11 vertical margins kept under Full width
                var tall = FFXU.Runtime.UI.SafeArea.Fit(960f, 1920f);
                Assert.That(tall.width, Is.EqualTo(960f).Within(1e-3f));
                Assert.That(tall.height, Is.EqualTo(960f / (9f / 16f)).Within(1e-2f));
                Assert.That(tall.x, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(tall.y, Is.EqualTo((1920f - tall.height) / 2f).Within(1e-2f));
                // Invalid sizes: non-negative, finite
                var zero = FFXU.Runtime.UI.SafeArea.Fit(0f, 720f);
                Assert.That(zero.width, Is.EqualTo(0f));
                Assert.That(zero.height, Is.EqualTo(720f));
                var neg = FFXU.Runtime.UI.SafeArea.Fit(-10f, -20f);
                Assert.That(neg.width, Is.EqualTo(0f));
                Assert.That(neg.height, Is.EqualTo(0f));
            }
            finally { FFXU.Runtime.UI.SafeArea.SetLayout(prev); }
        }

        [Test]
        public void UiLayoutOptionsClampLandscapeWidthAndKeepPortraitMargins()
        {
            // Every option keeps 4:3, 16:9, square and portrait (1:2 vertical margins) identical.
            foreach (FFXU.Runtime.UI.UiLayout layout in new[]
            {
                FFXU.Runtime.UI.UiLayout.FullWidth,
                FFXU.Runtime.UI.UiLayout.WideHud,
                FFXU.Runtime.UI.UiLayout.Box21x9,
                FFXU.Runtime.UI.UiLayout.Box16x9,
            })
            {
                foreach (var role in new[] { FFXU.Runtime.UI.SafeAreaRole.Hud, FFXU.Runtime.UI.SafeAreaRole.Menu })
                {
                    Assert.That(FFXU.Runtime.UI.SafeArea.Fit(1280f, 960f, layout, role), Is.EqualTo(new Rect(0, 0, 1280f, 960f)), $"{layout} {role} 4:3");
                    Assert.That(FFXU.Runtime.UI.SafeArea.Fit(1280f, 720f, layout, role), Is.EqualTo(new Rect(0, 0, 1280f, 720f)), $"{layout} {role} 16:9");
                    Assert.That(FFXU.Runtime.UI.SafeArea.Fit(1250f, 1000f, layout, role), Is.EqualTo(new Rect(0, 0, 1250f, 1000f)), $"{layout} {role} 5:4");
                    var tall = FFXU.Runtime.UI.SafeArea.Fit(960f, 1920f, layout, role);
                    Assert.That(tall.width, Is.EqualTo(960f).Within(1e-3f), $"{layout} {role} 1:2 w");
                    Assert.That(tall.height, Is.EqualTo(960f / (9f / 16f)).Within(1e-2f), $"{layout} {role} 1:2 h");
                    Assert.That(tall.y, Is.EqualTo((1920f - tall.height) / 2f).Within(1e-2f), $"{layout} {role} 1:2 y");
                }
            }

            // Full width (build 060): 21:9 (2560x1080 -> 1706.7x720) and 32:9 (2560x720) span the whole width for HUD & menus.
            Assert.That(FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.FullWidth, FFXU.Runtime.UI.SafeAreaRole.Hud),
                Is.EqualTo(new Rect(0f, 0f, 2560f, 720f)));
            Assert.That(FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.FullWidth, FFXU.Runtime.UI.SafeAreaRole.Menu),
                Is.EqualTo(new Rect(0f, 0f, 2560f, 720f)));

            // Wide HUD, 21:9 menus: HUD spans full 32:9 width while Menu caps to centred 21:9.
            var wideHud = FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.WideHud, FFXU.Runtime.UI.SafeAreaRole.Hud);
            Assert.That(wideHud, Is.EqualTo(new Rect(0f, 0f, 2560f, 720f)));
            var wideMenu = FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.WideHud, FFXU.Runtime.UI.SafeAreaRole.Menu);
            Assert.That(wideMenu.width, Is.EqualTo(720f * (21f / 9f)).Within(1e-3f));
            Assert.That(wideMenu.x, Is.EqualTo((2560f - wideMenu.width) / 2f).Within(1e-3f));
            Assert.That(wideMenu.height, Is.EqualTo(720f).Within(1e-3f));

            // 21:9 box (B11): both HUD and Menu cap at centred 21:9 on 32:9.
            foreach (var role in new[] { FFXU.Runtime.UI.SafeAreaRole.Hud, FFXU.Runtime.UI.SafeAreaRole.Menu })
            {
                var r21 = FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.Box21x9, role);
                Assert.That(r21.width, Is.EqualTo(1680f).Within(1e-2f), $"21:9 {role}");
                Assert.That(r21.x, Is.EqualTo(440f).Within(1e-2f), $"21:9 {role}");
            }

            // 16:9 box: both HUD and Menu cap at centred 16:9 on both 21:9 (1680x720) and 32:9 (2560x720).
            foreach (var role in new[] { FFXU.Runtime.UI.SafeAreaRole.Hud, FFXU.Runtime.UI.SafeAreaRole.Menu })
            {
                var at21 = FFXU.Runtime.UI.SafeArea.Fit(1680f, 720f, FFXU.Runtime.UI.UiLayout.Box16x9, role);
                Assert.That(at21.width, Is.EqualTo(1280f).Within(1e-2f), $"16:9 @ 21:9 {role}");
                Assert.That(at21.x, Is.EqualTo(200f).Within(1e-2f), $"16:9 @ 21:9 {role}");
                var at32 = FFXU.Runtime.UI.SafeArea.Fit(2560f, 720f, FFXU.Runtime.UI.UiLayout.Box16x9, role);
                Assert.That(at32.width, Is.EqualTo(1280f).Within(1e-2f), $"16:9 @ 32:9 {role}");
                Assert.That(at32.x, Is.EqualTo(640f).Within(1e-2f), $"16:9 @ 32:9 {role}");
            }
        }

        [Test]
        public void UiLayoutParsesAndAppliesCommandLineOverrides()
        {
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("full"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.FullWidth));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("full-width"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.FullWidth));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("060"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.FullWidth));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("wide-hud"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.WideHud));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("hybrid"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.WideHud));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("21:9"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.Box21x9));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("16:9"), Is.EqualTo(FFXU.Runtime.UI.UiLayout.Box16x9));
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout("bogus"), Is.Null);
            Assert.That(FFXU.Runtime.UI.SafeArea.ParseLayout(null), Is.Null);

            var defaults = new UserSettings();
            Assert.That(defaults.UiLayout, Is.EqualTo((int)FFXU.Runtime.UI.UiLayout.FullWidth), "default is Full width (build 060)");
            var viaLayout = defaults.WithOverrides(k => k == "ui-layout" ? "16:9" : null, _ => false, false);
            Assert.That(viaLayout.UiLayout, Is.EqualTo((int)FFXU.Runtime.UI.UiLayout.Box16x9));
            var viaAlias = defaults.WithOverrides(k => k == "ui-width" ? "wide-hud" : null, _ => false, false);
            Assert.That(viaAlias.UiLayout, Is.EqualTo((int)FFXU.Runtime.UI.UiLayout.WideHud));
        }

        [Test]
        public void SafeAreaPlaceFollowsCurrentLayoutForHudAndMenuRoles()
        {
            var prev = FFXU.Runtime.UI.SafeArea.CurrentLayout;
            try
            {
                var hud = new UnityEngine.UIElements.VisualElement();
                var menu = new UnityEngine.UIElements.VisualElement();

                FFXU.Runtime.UI.SafeArea.SetLayout(FFXU.Runtime.UI.UiLayout.FullWidth);
                FFXU.Runtime.UI.SafeArea.Place(hud, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Hud);
                FFXU.Runtime.UI.SafeArea.Place(menu, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Menu);
                Assert.That(hud.style.left.value.value, Is.EqualTo(0f).Within(1e-2f));
                Assert.That(menu.style.left.value.value, Is.EqualTo(0f).Within(1e-2f));

                FFXU.Runtime.UI.SafeArea.SetLayout(FFXU.Runtime.UI.UiLayout.WideHud);
                FFXU.Runtime.UI.SafeArea.Place(hud, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Hud);
                FFXU.Runtime.UI.SafeArea.Place(menu, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Menu);
                Assert.That(hud.style.left.value.value, Is.EqualTo(0f).Within(1e-2f));
                Assert.That(menu.style.left.value.value, Is.EqualTo(440f).Within(1e-2f));
                Assert.That(menu.style.right.value.value, Is.EqualTo(440f).Within(1e-2f));

                FFXU.Runtime.UI.SafeArea.SetLayout(FFXU.Runtime.UI.UiLayout.Box16x9);
                FFXU.Runtime.UI.SafeArea.Place(hud, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Hud);
                FFXU.Runtime.UI.SafeArea.Place(menu, 2560f, 720f, FFXU.Runtime.UI.SafeAreaRole.Menu);
                Assert.That(hud.style.left.value.value, Is.EqualTo(640f).Within(1e-2f));
                Assert.That(menu.style.left.value.value, Is.EqualTo(640f).Within(1e-2f));
            }
            finally { FFXU.Runtime.UI.SafeArea.SetLayout(prev); }
        }

        [Test]
        public void TwoDRoomVerticalFillBoundsFollowVertMinus()
        {
            var identity = new FFXU.Gd.Transform3D(new FFXU.Gd.Basis(Quaternion.identity), Vector3.zero);
            var unsqueezed = new GameStateView.CameraFrame(identity, Fov, Far, 16f / 9f, false, Vector2.zero, 0f, 0f);
            var squeezed = new GameStateView.CameraFrame(identity, Fov, Far, 4f / 3f, true, new Vector2(0.02f, -0.01f), 0.165f, 0.33333337f - 2f * 0.165f);
            // At 16:9 and 4:3: neither side fill nor vertical fill is needed
            Assert.That(MapLayers.NeedsFill(16f / 9f, MapLayers.LayerWindow(unsqueezed, 16f / 9f)), Is.False);
            Assert.That(MapLayers.NeedsFill(4f / 3f, MapLayers.LayerWindow(unsqueezed, 4f / 3f)), Is.False);
            // At 32:9: side fill is needed, vertical bounds cover [-1, 1]
            var w32 = MapLayers.LayerWindow(unsqueezed, 32f / 9f);
            Assert.That(MapLayers.NeedsFill(32f / 9f, w32), Is.True);
            var (b32, t32) = MapLayers.PaintingVerticalBoundsNdc(w32);
            Assert.That(b32, Is.LessThanOrEqualTo(-1f + 1e-5f));
            Assert.That(t32, Is.GreaterThanOrEqualTo(1f - 1e-5f));
            // At 1:2 and 9:16: vertical fill is needed and bounds match LayerToNdc edges
            foreach (float aspect in new[] { 0.5f, 9f / 16f })
            {
                foreach (var cam in new[] { unsqueezed, squeezed })
                {
                    var w = MapLayers.LayerWindow(cam, aspect);
                    Assert.That(MapLayers.NeedsFill(aspect, w), Is.True, $"aspect {aspect}");
                    var (bottomY, topY) = MapLayers.PaintingVerticalBoundsNdc(w);
                    Assert.That(bottomY, Is.GreaterThan(-1f), $"aspect {aspect} bottom");
                    Assert.That(topY, Is.LessThan(1f), $"aspect {aspect} top");
                    Assert.That(bottomY, Is.EqualTo(MapLayers.LayerToNdc(256f, 448f, cam, aspect).y).Within(1e-5f));
                    Assert.That(topY, Is.EqualTo(MapLayers.LayerToNdc(256f, 0f, cam, aspect).y).Within(1e-5f));
                }
            }
        }

        [Test]
        public void PortraitScreensUseATallerPanelReference()
        {
            Assert.That(FFXU.Runtime.UI.SafeArea.Reference(1920, 1080), Is.EqualTo(new Vector2Int(1280, 720)));
            Assert.That(FFXU.Runtime.UI.SafeArea.Reference(5120, 1440), Is.EqualTo(new Vector2Int(1280, 720)));
            Assert.That(FFXU.Runtime.UI.SafeArea.Reference(1080, 1080), Is.EqualTo(new Vector2Int(1280, 720)));
            var portrait = FFXU.Runtime.UI.SafeArea.Reference(608, 1080);
            Assert.That(portrait, Is.EqualTo(new Vector2Int(960, 1280)));
            // Expand: the smaller of the two ratios sets the scale; 9:16 text is larger than with 1280x720
            float tall = Mathf.Min(608f / portrait.x, 1080f / portrait.y), wide = Mathf.Min(608f / 1280, 1080f / 720);
            Assert.That(tall, Is.GreaterThan(wide * 1.3f));
        }
    }
}
