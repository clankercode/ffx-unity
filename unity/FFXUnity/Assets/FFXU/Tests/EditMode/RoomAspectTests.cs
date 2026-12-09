using FFXU.Gd;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class RoomAspectTests
    {
        private static readonly (string Name, int Width, int Height)[] Aspects =
        {
            ("4:3", 1280, 960),
            ("16:9", 1280, 720),
            ("owner 2.23:1", 2989, 1343),
            ("21:9", 2560, 1080),
            ("32:9", 3840, 1080),
            ("narrow 1:1", 960, 960),
        };

        /// <summary>
        /// Constructs a view-space 3D point (looking along -Z in Unity camera space, depth <paramref name="d"/>)
        /// that projects to the exact same screen position as PS2 layer pixel (<paramref name="px"/>, <paramref name="py"/>)
        /// in the PC game's 16:9 framing (with zero shift).
        /// </summary>
        private static Vector3 MatchingViewPoint(float px, float py, GameStateView.CameraFrame c, float d)
        {
            float squeeze = c.Squeezed ? 4f / 3f : 1f;
            float tanHalfY = Mathf.Tan(c.FovY / 2f);
            float xGame = (px - 256f) / 256f;
            float yGame = -(py - 224f) / 224f;
            // At 16:9, n / w_16_9 = squeeze / (tanHalfY * 16/9) and n / h = squeeze / tanHalfY.
            float xv = xGame * d * tanHalfY * MapLayers.PaintingAspect / squeeze;
            float yv = yGame * d * tanHalfY;
            return new Vector3(xv, yv, -d);
        }

        private static Vector2 ProjectToNdc(Matrix4x4 proj, Vector3 viewPoint)
        {
            Vector4 clip = proj * new Vector4(viewPoint.x, viewPoint.y, viewPoint.z, 1f);
            return new Vector2(clip.x / clip.w, clip.y / clip.w);
        }

        private static Vector2 NdcToPixel(Vector2 ndc, int width, int height) =>
            new Vector2((ndc.x * 0.5f + 0.5f) * width, (ndc.y * 0.5f + 0.5f) * height);

        private static readonly Transform3D IdentityTransform = new(new Basis(Quaternion.identity), Vector3.zero);

        [Test]
        public void PaintedPixelAndMatching3dPointLandOnSamePixelAtEveryAspect()
        {
            // Squeezed 2D room (S.S. Liki style: 4/3 camera aspect, squeezed, panned, zero shift).
            float pan = 0.295f;
            float offsetY = 0.33333337f - 2f * pan;
            var cam = new GameStateView.CameraFrame(
                IdentityTransform, fovY: 0.76f, far: 65536f, aspect: 4f / 3f,
                squeezed: true, shift: Vector2.zero, pan: pan, offsetY: offsetY);

            (float Px, float Py)[] pixels = { (0f, 50f), (120f, 224f), (256f, 224f), (410f, 180f), (512f, 350f) };
            foreach (var (name, width, height) in Aspects)
            {
                float aspect = width / (float)height;
                Matrix4x4 proj = MapLayers.Projection3D(cam, aspect, near: 0.5f, far: cam.Far);
                foreach (var (px, py) in pixels)
                {
                    Vector3 viewPoint = MatchingViewPoint(px, py, cam, d: 120f);
                    Vector2 ndc3d = ProjectToNdc(proj, viewPoint);
                    Vector2 ndcLayer = MapLayers.LayerToNdc(px, py, cam, aspect);
                    Vector2 px3d = NdcToPixel(ndc3d, width, height);
                    Vector2 pxLayer = NdcToPixel(ndcLayer, width, height);
                    Assert.That(pxLayer.x, Is.EqualTo(px3d.x).Within(1e-3f), $"{name} x for ({px},{py})");
                    Assert.That(pxLayer.y, Is.EqualTo(px3d.y).Within(1e-3f), $"{name} y for ({px},{py})");
                }
            }
        }

        [Test]
        public void CameraShiftAndShipSwayMovePaintedRoomAnd3dTogetherAtEveryAspect()
        {
            // Representative sway and pan combinations (both vertical sway as on S.S. Liki and horizontal shift).
            (bool Squeezed, float Pan, Vector2 Shift)[] cases =
            {
                (true, 0.295f, new Vector2(0f, 0.018f)),
                (true, 0.295f, new Vector2(0f, -0.022f)),
                (true, 0.035f, new Vector2(0.065f, 0.015f)),
                (true, 0.165f, new Vector2(-0.080f, -0.030f)),
                (false, 0f, new Vector2(0.050f, -0.040f)),
            };

            foreach (var (squeezed, pan, shift) in cases)
            {
                float offsetY = squeezed ? 0.33333337f - 2f * pan : 0f;
                var cam = new GameStateView.CameraFrame(
                    IdentityTransform, fovY: 0.72f, far: 65536f, aspect: squeezed ? 4f / 3f : MapLayers.PaintingAspect,
                    squeezed: squeezed, shift: shift, pan: pan, offsetY: offsetY);

                foreach (var (name, width, height) in Aspects)
                {
                    float aspect = width / (float)height;
                    Matrix4x4 proj = MapLayers.Projection3D(cam, aspect, near: 0.5f, far: cam.Far);
                    Vector3 viewPoint = MatchingViewPoint(390f, 210f, cam, d: 85f);
                    Vector2 px3d = NdcToPixel(ProjectToNdc(proj, viewPoint), width, height);
                    Vector2 pxLayer = NdcToPixel(MapLayers.LayerToNdc(390f, 210f, cam, aspect), width, height);
                    Assert.That(pxLayer.x, Is.EqualTo(px3d.x).Within(1e-3f), $"{name} shift={shift} squeezed={squeezed} x");
                    Assert.That(pxLayer.y, Is.EqualTo(px3d.y).Within(1e-3f), $"{name} shift={shift} squeezed={squeezed} y");
                }
            }
        }

        [Test]
        public void HorizontalScaleAndSideFillBoundsFollowWindowShape()
        {
            Assert.That(MapLayers.HorizontalScale(16f / 9f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(MapLayers.NeedsSideFill(16f / 9f, 0f), Is.False);

            // Narrower than 16:9: sides cropped (scale > 1), no side fill.
            Assert.That(MapLayers.HorizontalScale(4f / 3f), Is.EqualTo(4f / 3f).Within(1e-6f));
            Assert.That(MapLayers.NeedsSideFill(4f / 3f, 0f), Is.False);
            Assert.That(MapLayers.NeedsSideFill(1f, 0f), Is.False);

            // Wider than 16:9 (owner's 2989x1343): centred painting, side fill active.
            float ownerAspect = 2989f / 1343f;
            float ownerScale = MapLayers.HorizontalScale(ownerAspect);
            Assert.That(ownerScale, Is.EqualTo((16f / 9f) / ownerAspect).Within(1e-6f));
            Assert.That(ownerScale, Is.LessThan(1f));
            Assert.That(MapLayers.NeedsSideFill(ownerAspect, 0f), Is.True);

            var (left, right) = MapLayers.PaintingBoundsNdc(ownerAspect, 0.05f);
            Assert.That(left, Is.EqualTo(-ownerScale + 0.05f).Within(1e-6f));
            Assert.That(right, Is.EqualTo(ownerScale + 0.05f).Within(1e-6f));

            // Guard against invalid aspect values.
            Assert.That(MapLayers.HorizontalScale(0f), Is.EqualTo(1f));
            Assert.That(MapLayers.HorizontalScale(-1f), Is.EqualTo(1f));
            Assert.That(MapLayers.HorizontalScale(float.NaN), Is.EqualTo(1f));
        }

        [Test]
        public void RoomSideFillShaderLoadsFromResources()
        {
            var shader = Resources.Load<Shader>("RoomSideFill");
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.name, Is.EqualTo("Hidden/FFXU/RoomSideFill"));
        }

        [Test]
        public void SceneryClipBoundsMatchSideFillAndExcludeUiOverlaysAndInactiveRooms()
        {
            var window16 = new Vector4(0f, 1f, 0f, 0f);
            float aspect21 = 2560f / 1080f;
            float scale21 = MapLayers.HorizontalScale(aspect21);

            // 21:9 2D painted room: side fill active and scenery clipped to exact painting horizontal bounds
            Assert.That(MapLayers.ShouldShowSideFill(1, uiOverlay: false, aspect21, window16), Is.True);
            var b21 = MapLayers.SceneryClipBounds(active: true, uiOverlay: false, aspect21, window16);
            Assert.That(b21.x, Is.EqualTo(-scale21).Within(1e-6f));
            Assert.That(b21.y, Is.EqualTo(scale21).Within(1e-6f));
            Assert.That(b21.z, Is.EqualTo(-2f));
            Assert.That(b21.w, Is.EqualTo(2f));

            // 16:9 without shift: no side fill, scenery clip disabled (rightX <= leftX)
            Assert.That(MapLayers.ShouldShowSideFill(1, uiOverlay: false, 16f / 9f, window16), Is.False);
            Assert.That(MapLayers.SceneryClipBounds(active: true, uiOverlay: false, 16f / 9f, window16), Is.EqualTo(Vector4.zero));

            // 3D room with UI prerender overlay (swin02/slik00 travel map): never shows side fill or clips 3D world
            Assert.That(MapLayers.ShouldShowSideFill(4, uiOverlay: true, aspect21, window16), Is.False);
            Assert.That(MapLayers.SceneryClipBounds(active: true, uiOverlay: true, aspect21, window16), Is.EqualTo(Vector4.zero));

            // No visible layers: disabled
            Assert.That(MapLayers.ShouldShowSideFill(0, uiOverlay: false, aspect21, window16), Is.False);
            Assert.That(MapLayers.SceneryClipBounds(active: false, uiOverlay: false, aspect21, window16), Is.EqualTo(Vector4.zero));

            // Narrow portrait (1:2, Vert-): vertical bounds clipped to painting, horizontal stays open
            float aspectPortrait = 0.5f;
            var cam = new GameStateView.CameraFrame(
                IdentityTransform, fovY: 0.72f, far: 65536f, aspect: MapLayers.PaintingAspect,
                squeezed: false, shift: Vector2.zero, pan: 0f, offsetY: 0f);
            var wPort = MapLayers.LayerWindow(cam, aspectPortrait);
            var (botY, topY) = MapLayers.PaintingVerticalBoundsNdc(wPort);
            Assert.That(MapLayers.ShouldShowSideFill(1, uiOverlay: false, aspectPortrait, wPort), Is.True);
            var bPort = MapLayers.SceneryClipBounds(active: true, uiOverlay: false, aspectPortrait, wPort);
            Assert.That(bPort.x, Is.EqualTo(-2f));
            Assert.That(bPort.y, Is.EqualTo(2f));
            Assert.That(bPort.z, Is.EqualTo(botY).Within(1e-6f));
            Assert.That(bPort.w, Is.EqualTo(topY).Within(1e-6f));
        }

        [Test]
        public void FillVsSceneryShaderRuleClipsSceneryAndEffectsWhilePreservingCharacters()
        {
            // Every 3D scenery, water and FXDR effect shader must clip outside _FfxuSceneryBounds while characters
            // (FFX_CHARACTER) stay excluded so actors can still walk over the side fill.
            string root = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders");
            string clip = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "RoomSceneryClip.hlsl"));
            string seeThrough = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "SeeThrough.hlsl"));
            string surface = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "ClassicSurface.hlsl"));
            string effect = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Resources", "ClassicEffect.shader"));

            Assert.That(clip, Does.Contain("_FfxuSceneryBounds"));
            Assert.That(clip, Does.Contain("_FfxuWaterMirror"));
            Assert.That(seeThrough, Does.Contain("RoomSceneryClip(positionCS)"));
            Assert.That(surface, Does.Contain("!FFX_CHARACTER"));
            Assert.That(surface, Does.Contain("SeeThroughClip(i.world,i.normal,i.clip)"));
            Assert.That(effect, Does.Contain("RoomSceneryClip(i.p)"));
        }
    }
}
