// FFXU (lane B462, underwater-fixes): the battle's KO framing (it moves the game's camera back) and a camera-mode switch
// or cut. Owner report (build 206): the underwater overlay "eases" in front of the camera after free cam -> game cam,
// because the game's camera-attached effects stayed at the game's eye while the drawn camera was moved back, and the
// framing eased back from the other camera's pose.
#nullable enable
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Tests
{
    public sealed class KoFramingSwitchTests
    {
        [Test]
        public void WhileTheFramingMovesTheGameCameraItsAttachedEffectsFollowTheDrawnCamera()
        {
            // the game's camera drawn but moved back by the framing: the effects are drawn for the drawn camera, like an own mode
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Game, false, framingMoves: true), Is.True);
            Assert.That(CameraMath.SendDrawnCamera(CameraMode.Game, false, false, framingMoves: true), Is.True);
            // the game's camera as the game set it: its own cull and camera, as before
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Game, false, framingMoves: false), Is.False);
            Assert.That(CameraMath.SendDrawnCamera(CameraMode.Game, false, false, framingMoves: false), Is.False);
            // own modes unchanged; the switches still turn it off
            Assert.That(CameraMath.SendDrawnCamera(CameraMode.Free, false, false, false), Is.True);
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Game, true, true), Is.False, "the cull bypass disabled");
            Assert.That(CameraMath.SendDrawnCamera(CameraMode.Game, false, true, true), Is.False, "the own effects camera disabled");
            Assert.That(CameraMath.SendDrawnCamera(CameraMode.Free, true, false, false), Is.False);
        }

        [Test]
        public void ASwitchOrCutPutsTheFramingWhereItIsNeededAtOnce()
        {
            var (back, wider) = KoFraming.Step(0, 1, 30, 1.2f, 1f / 60, snap: true);
            Assert.That(back, Is.EqualTo(30)); Assert.That(wider, Is.EqualTo(1.2f));
            (back, wider) = KoFraming.Step(30, 1.2f, 0, 1, 1f / 60, snap: true);
            Assert.That(back, Is.EqualTo(0)); Assert.That(wider, Is.EqualTo(1));
            // without a switch it still eases (one frame's worth)
            (back, wider) = KoFraming.Step(0, 1, 30, 1.2f, 1f / 60, snap: false);
            Assert.That(back, Is.GreaterThan(0).And.LessThan(30));
            Assert.That(wider, Is.GreaterThan(1).And.LessThan(1.2f));
        }

        [Test]
        public void AnOwnCameraModeOrACutDropsTheFramingInOneFrame()
        {
            var go = new GameObject("ko switch camera");
            var hud = new FFXU.Runtime.UI.BattleHudView(new UnityEngine.UIElements.VisualElement());
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.fieldOfView = 40;
                var record = KoBodyTestsRecord(showing: 1, moving: false);
                Assert.That(hud.Cameras.Parse(record, record.Length), Is.True);
                var s = new FFXU.Api.Snapshot();
                s.World.Battle = true;

                // free camera drawn: the framing does nothing (and remembers nothing to ease from)
                KoFraming.SetForTest(30, 1.2f);
                KoFraming.Apply(camera, s, 1f / 60, gameMode: false, closeUp: false);
                Assert.That(KoFraming.Back, Is.EqualTo(0)); Assert.That(KoFraming.Wider, Is.EqualTo(1));
                Assert.That(KoFraming.Adjusting, Is.False);
                Assert.That(camera.fieldOfView, Is.EqualTo(40).Within(1e-4), "the own camera's view untouched");

                // a cut while the idle shot still shows: no ease back from the old pose
                KoFraming.SetForTest(30, 1.2f);
                KoFraming.Apply(camera, s, 1f / 60, gameMode: true, closeUp: false, cut: true);
                Assert.That(KoFraming.Back, Is.EqualTo(0), "a cut lets go at once");
                Assert.That(KoFraming.Adjusting, Is.False);
            }
            finally
            {
                KoFraming.Reset();
                hud.Dispose();
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>An "FXBC" battle-camera record (as KoBodyTests): in battle, the idle shot <paramref name="showing"/>.</summary>
        private static byte[] KoBodyTestsRecord(int showing, bool moving)
        {
            const int shots = 3;
            var b = new byte[FFXU.Runtime.UI.Battle.BattleCameras.Header + FFXU.Runtime.UI.Battle.BattleCameras.ShotBytes * shots];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'C';
            b[4] = 1; b[6] = 1; b[8] = shots; b[9] = shots - 1; b[10] = 0xff;
            b[76] = (byte)showing; b[78] = (byte)(moving ? 1 : 0);
            return b;
        }
    }
}
