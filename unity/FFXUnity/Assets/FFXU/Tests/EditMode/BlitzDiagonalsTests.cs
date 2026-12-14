// FFXU (lane B366, blitz-diagonals): EditMode tests for 8-direction keyboard/pad forwarding and blitz radar heading frame.
#nullable enable
using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Tests
{
    public sealed class BlitzDiagonalsTests
    {
        private const int ScanUp = 0xc8;
        private const int ScanDown = 0xd0;
        private const int ScanLeft = 0xcb;
        private const int ScanRight = 0xcd;

        private Keyboard _keyboard = null!;
        private Gamepad _gamepad = null!;
        private InputSettings.BackgroundBehavior _prevBg;
        private FfxGame _game = null!;
        private GameInput _input = null!;

        [SetUp]
        public void Setup()
        {
            _prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _keyboard = InputSystem.AddDevice<Keyboard>("BlitzDiagTestKb");
            _keyboard.MakeCurrent();
            _gamepad = InputSystem.AddDevice<Gamepad>("BlitzDiagTestPad");
            _gamepad.MakeCurrent();
            _game = new FfxGame(false);
            _input = new GameInput();
            GameInput.HoldAll = false;
            GameInput.HorizontalListNav = false;
            GameInput.SuppressDirectionalInput = false;
            GameInput.SuppressGameMouse = false;
            GameInput.Turn = GameInput.TurnIdentity;
            GameInput.OwnModeDrawn = false;
            GameInput.OwnModeKeys = false;
            GameInput.ResetBindings();
            Array.Clear(GameInput.PressesSent, 0, GameInput.PressesSent.Length);
        }

        [TearDown]
        public void TearDown()
        {
            _input.ReleaseHeld(_game);
            _input.Dispose();
            _game.Dispose();
            if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
            if (_gamepad != null && _gamepad.added) InputSystem.RemoveDevice(_gamepad);
            InputSystem.settings.backgroundBehavior = _prevBg;
        }

        [Test]
        public void KeyboardArrowsSendAllEightDirectionsWithoutDroppingAnAxis()
        {
            var cases = new (string name, Key[] keys, bool u, bool d, bool l, bool r)[]
            {
                ("U",  new[] { Key.UpArrow },                   true,  false, false, false),
                ("UR", new[] { Key.UpArrow, Key.RightArrow },   true,  false, false, true),
                ("R",  new[] { Key.RightArrow },                false, false, false, true),
                ("DR", new[] { Key.DownArrow, Key.RightArrow }, false, true,  false, true),
                ("D",  new[] { Key.DownArrow },                 false, true,  false, false),
                ("DL", new[] { Key.DownArrow, Key.LeftArrow },  false, true,  true,  false),
                ("L",  new[] { Key.LeftArrow },                 false, false, true,  false),
                ("UL", new[] { Key.UpArrow, Key.LeftArrow },    true,  false, true,  false),
            };

            long update = 100;
            foreach (var c in cases)
            {
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState(c.keys));
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);

                Assert.That(_input.SentKeyForTest(ScanUp), Is.EqualTo(c.u), $"{c.name}: Up scan 0xc8");
                Assert.That(_input.SentKeyForTest(ScanDown), Is.EqualTo(c.d), $"{c.name}: Down scan 0xd0");
                Assert.That(_input.SentKeyForTest(ScanLeft), Is.EqualTo(c.l), $"{c.name}: Left scan 0xcb");
                Assert.That(_input.SentKeyForTest(ScanRight), Is.EqualTo(c.r), $"{c.name}: Right scan 0xcd");

                InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);
            }
        }

        [Test]
        public void GamepadDpadAndStickSendAllEightDirectionsWithoutDroppingAnAxis()
        {
            long update = 200;
            // Warm up pad slot attachment
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            var dpadCases = new (string name, GamepadButton[] btns, ushort mask)[]
            {
                ("U",  new[] { GamepadButton.DpadUp },                          0x01),
                ("UR", new[] { GamepadButton.DpadUp, GamepadButton.DpadRight }, 0x09),
                ("R",  new[] { GamepadButton.DpadRight },                       0x08),
                ("DR", new[] { GamepadButton.DpadDown, GamepadButton.DpadRight }, 0x0a),
                ("D",  new[] { GamepadButton.DpadDown },                        0x02),
                ("DL", new[] { GamepadButton.DpadDown, GamepadButton.DpadLeft }, 0x06),
                ("L",  new[] { GamepadButton.DpadLeft },                        0x04),
                ("UL", new[] { GamepadButton.DpadUp, GamepadButton.DpadLeft },  0x05),
            };

            foreach (var c in dpadCases)
            {
                var st = new GamepadState();
                for (int i = 0; i < c.btns.Length; i++) st = st.WithButton(c.btns[i], true);
                InputSystem.QueueStateEvent(_gamepad, st);
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);

                var sent = _input.SentPadForTest(0);
                Assert.That(sent.Buttons & 0x0f, Is.EqualTo(c.mask), $"D-pad {c.name}");

                InputSystem.QueueStateEvent(_gamepad, new GamepadState());
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);
            }

            float d45 = 0.70710678f;
            var stickCases = new (string name, Vector2 stick, float expectedDeg)[]
            {
                ("U",       new Vector2( 0f,   1f),    90f),
                ("UR_unit", new Vector2( d45,  d45),   45f),
                ("UR_full", new Vector2( 1f,   1f),    45f),
                ("R",       new Vector2( 1f,   0f),     0f),
                ("DR_unit", new Vector2( d45, -d45),  -45f),
                ("DR_full", new Vector2( 1f,  -1f),   -45f),
                ("D",       new Vector2( 0f,  -1f),   -90f),
                ("DL_unit", new Vector2(-d45, -d45), -135f),
                ("DL_full", new Vector2(-1f,  -1f),  -135f),
                ("L",       new Vector2(-1f,   0f),   180f),
                ("UL_unit", new Vector2(-d45,  d45),  135f),
                ("UL_full", new Vector2(-1f,   1f),   135f),
            };

            foreach (var c in stickCases)
            {
                InputSystem.QueueStateEvent(_gamepad, new GamepadState { leftStick = c.stick });
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);

                var sent = _input.SentPadForTest(0);
                float sentDeg = Mathf.Atan2(sent.ThumbLY, sent.ThumbLX) * Mathf.Rad2Deg;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(c.expectedDeg, sentDeg)), Is.LessThan(0.1f),
                    $"Stick {c.name}: sent ({sent.ThumbLX}, {sent.ThumbLY}) -> {sentDeg:F2} deg");
                Assert.That(Mathf.Sqrt((float)sent.ThumbLX * sent.ThumbLX + (float)sent.ThumbLY * sent.ThumbLY),
                    Is.GreaterThan(30000f), $"Stick {c.name}: full magnitude preserved");

                InputSystem.QueueStateEvent(_gamepad, new GamepadState());
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);
            }
        }

        [Test]
        public void RadarHeadingArrowMatchesPoolDisplacementAndManualADirections()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 300f;
            var attack1 = BlitzRadar.DefaultAttack; // (0, +1): 1st half, +z left, +x up

            // Manual A (Sg_PlayerSetDirFix(1, 0)): game DIR = -atan2(right - left, up - down)
            var dirs = new (string name, int lr, int ud, float expectedRadarDeg)[]
            {
                ("U",   0,  1,  -90f),
                ("UR",  1,  1,  -45f),
                ("R",   1,  0,    0f),
                ("DR",  1, -1,   45f),
                ("D",   0, -1,   90f),
                ("DL", -1, -1,  135f),
                ("L",  -1,  0,  180f),
                ("UL", -1,  1, -135f),
            };

            foreach (var c in dirs)
            {
                float stickDir = Mathf.Atan2(c.lr, c.ud);
                float gameDir = -stickDir; // Sg_ControlPlayer with DIR_FIX = 0
                Vector2 moveGame = CameraMath.HeadingDirection(gameDir); // (cos, sin) on (X, Z)

                var smoother = new BlitzRadar.FacingSmoother();
                smoother.Track(0, gameDir);
                Assert.That(smoother.Heading(0, out float hx, out float hz), Is.True);
                Vector2 arrowScreen = BlitzRadar.ScreenHeading(hx, hz, attack1);
                float arrowDeg = Mathf.Atan2(arrowScreen.y, arrowScreen.x) * Mathf.Rad2Deg;

                Vector2 p0 = bounds.Map(0f, 0f, size, attack1);
                Vector2 p1 = bounds.Map(moveGame.x * 50f, moveGame.y * 50f, size, attack1);
                Vector2 moveScreen = p1 - p0;
                float moveDeg = Mathf.Atan2(moveScreen.y, moveScreen.x) * Mathf.Rad2Deg;

                Assert.That(Mathf.Abs(Mathf.DeltaAngle(moveDeg, arrowDeg)), Is.LessThan(0.01f),
                    $"{c.name}: radar arrow ({arrowDeg:F2} deg) must match actual pool displacement ({moveDeg:F2} deg)");
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(c.expectedRadarDeg, arrowDeg)), Is.LessThan(0.01f),
                    $"{c.name}: Manual A must move at {c.expectedRadarDeg:F0} deg on radar (got {arrowDeg:F2} deg)");
            }
        }

        [Test]
        public void RadarHeadingArrowShowsTrueCameraRelativeDirectionInManualB()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 300f;
            var attack1 = BlitzRadar.DefaultAttack;

            // Owner report 2026-12-14 17:28 camera: eye (142.1, -540.8, 371.3), target (52.9, -520.0, 448.9) -> yaw ~139.0 deg
            float ownerCamYaw = Mathf.Atan2(448.9f - 371.3f, 52.9f - 142.1f);
            float[] camYaws = { ownerCamYaw, 48.3f * Mathf.Deg2Rad, -120f * Mathf.Deg2Rad };
            var dirs = new (string name, int lr, int ud, float poolRadarDeg)[]
            {
                ("U",   0,  1,  -90f),
                ("UR",  1,  1,  -45f),
                ("R",   1,  0,    0f),
                ("DR",  1, -1,   45f),
                ("D",   0, -1,   90f),
                ("DL", -1, -1,  135f),
                ("L",  -1,  0,  180f),
                ("UL", -1,  1, -135f),
            };

            foreach (float camYaw in camYaws)
            {
                foreach (var c in dirs)
                {
                    // Sg_ControlPlayer Manual B (DIR_FIX_ON = 0): chr.DIR = CAMERA_YAW - atan2(right - left, up - down)
                    float stickDir = Mathf.Atan2(c.lr, c.ud);
                    float gameDir = camYaw - stickDir;
                    Vector2 moveGame = CameraMath.HeadingDirection(gameDir);

                    var smoother = new BlitzRadar.FacingSmoother();
                    smoother.Track(0, gameDir);
                    Assert.That(smoother.Heading(0, out float hx, out float hz), Is.True);
                    Vector2 arrowScreen = BlitzRadar.ScreenHeading(hx, hz, attack1);
                    float arrowDeg = Mathf.Atan2(arrowScreen.y, arrowScreen.x) * Mathf.Rad2Deg;

                    Vector2 p0 = bounds.Map(0f, 0f, size, attack1);
                    Vector2 p1 = bounds.Map(moveGame.x * 50f, moveGame.y * 50f, size, attack1);
                    Vector2 moveScreen = p1 - p0;
                    float moveDeg = Mathf.Atan2(moveScreen.y, moveScreen.x) * Mathf.Rad2Deg;

                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(moveDeg, arrowDeg)), Is.LessThan(0.01f),
                        $"Manual B camYaw={camYaw * Mathf.Rad2Deg:F1} {c.name}: radar arrow must show true swim direction");
                    // Manual B rotates every direction on the fixed pool radar by -camYaw
                    float expectedCamRadarDeg = c.poolRadarDeg - camYaw * Mathf.Rad2Deg;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(expectedCamRadarDeg, arrowDeg)), Is.LessThan(0.01f),
                        $"Manual B camYaw={camYaw * Mathf.Rad2Deg:F1} {c.name}: expected {expectedCamRadarDeg:F1}, got {arrowDeg:F1}");
                }
            }
        }

        [Test]
        public void RadarHeadingArrowMatchesPoolDisplacementWithSwappedAttackAxis()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 300f;
            var swapped = new Vector2(0f, -1f);
            for (int i = 0; i < 8; i++)
            {
                float yaw = i * (Mathf.PI / 4f);
                Vector2 moveGame = CameraMath.HeadingDirection(yaw);
                var smoother = new BlitzRadar.FacingSmoother();
                smoother.Track(0, yaw);
                Assert.That(smoother.Heading(0, out float hx, out float hz), Is.True);
                Vector2 arrowScreen = BlitzRadar.ScreenHeading(hx, hz, swapped);
                float arrowDeg = Mathf.Atan2(arrowScreen.y, arrowScreen.x) * Mathf.Rad2Deg;

                Vector2 p0 = bounds.Map(0f, 0f, size, swapped);
                Vector2 p1 = bounds.Map(moveGame.x * 50f, moveGame.y * 50f, size, swapped);
                float moveDeg = Mathf.Atan2(p1.y - p0.y, p1.x - p0.x) * Mathf.Rad2Deg;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(moveDeg, arrowDeg)), Is.LessThan(0.01f),
                    $"swapped axis yaw={yaw * Mathf.Rad2Deg:F0}: arrow must match pool displacement");
            }
        }
    }
}
