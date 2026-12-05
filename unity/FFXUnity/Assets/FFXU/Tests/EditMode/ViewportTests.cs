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
        public void ScreenPointToRayMatchesTheProjectionUnderVertMinus()
        {
            // B70's click-to-move picks through Camera.ScreenPointToRay: the camera's own matrix is the one drawn
            var go = new GameObject("viewport test camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.nearClipPlane = Near; cam.farClipPlane = Far;
                cam.pixelRect = new Rect(0, 0, 500, 1000);
                var f = Viewport.For(0.5f);
                cam.projectionMatrix = Viewport.Projection(f, Fov, 1, Vector2.zero, 0, Near, Far);
                var world = new Vector3(0.3f, -0.4f, 5f); // a Unity camera looks along +z in the world
                var screen = cam.WorldToScreenPoint(world);
                var ray = cam.ScreenPointToRay(screen);
                var toWorld = (world - ray.origin).normalized;
                Assert.That(Vector3.Dot(ray.direction.normalized, toWorld), Is.GreaterThan(0.99999f));
            }
            finally { Object.DestroyImmediate(go); }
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
