// FFXU (lane B333, double-input-speed): EditMode tests for press-to-update mapping across speeds.
#nullable enable
using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Tests.EditMode
{
    public sealed class GameInputSpeedTests
    {
        private const int ScanConfirm = 0x2e; // Key.C
        private const int ScanDown = 0xd0;    // Key.DownArrow
        private const int ScanEnter = 0x1c;   // Key.Enter
        private const ushort PadSouth = 0x1000;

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
            _keyboard = InputSystem.AddDevice<Keyboard>("GameInputSpeedTestKb");
            _keyboard.MakeCurrent();
            _gamepad = InputSystem.AddDevice<Gamepad>("GameInputSpeedTestPad");
            _gamepad.MakeCurrent();
            _game = new FfxGame(false);
            _input = new GameInput();
            GameInput.HoldAll = false;
            GameInput.HorizontalListNav = false;
            GameInput.SuppressDirectionalInput = false;
            GameInput.SuppressGameMouse = false;
            GameInput.Turn = GameInput.TurnIdentity;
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

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        public void SingleKeyboardPressOverNUpdatesPerFrameSendsOneEdge(int updatesPerFrame)
        {
            long update = 100;
            // Idle frame
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Press Down and hold for 3 frames while the game advances N updates per frame.
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.DownArrow));
            InputSystem.Update();
            update += updatesPerFrame;
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanDown], Is.EqualTo(1), $"N={updatesPerFrame}: press frame must send 1 edge");

            for (int f = 0; f < 3; f++)
            {
                InputSystem.Update();
                update += updatesPerFrame;
                _input.Poll(_game, focused: true, captured: false, update: update);
            }
            Assert.That(GameInput.PressesSent[ScanDown], Is.EqualTo(1), $"N={updatesPerFrame}: held press must not re-edge");

            // Release
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            update += updatesPerFrame;
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanDown], Is.EqualTo(1), $"N={updatesPerFrame}: release must not edge");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        public void SingleTapUpdatesOverNUpdatesPerFrameSendsOneEdge(int updatesPerFrame)
        {
            long update = 200;
            _input.TapUpdates(ScanEnter, 2);

            int risingEdges = 0;
            bool prev = false;
            double now = 10.0;
            for (int frame = 0; frame < 10; frame++)
            {
                bool down = _input.StepPacedTap(ScanEnter, update, now, focused: true, paused: false);
                if (down && !prev) risingEdges++;
                prev = down;
                update += updatesPerFrame;
                now += 1.0 / 60.0;
            }
            Assert.That(risingEdges, Is.EqualTo(1), $"N={updatesPerFrame}: one TapUpdates must produce exactly 1 rising edge");
            Assert.That(prev, Is.False, $"N={updatesPerFrame}: tap must be cleanly released");
        }

        [Test]
        public void ReleaseAndNewPressInSameFrameProducesTwoKeyboardEdges()
        {
            long update = 300;
            // Frame 1: initial press of Confirm (Key.C)
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C));
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1), "initial press sends edge #1");

            // Frame 2: release AND press again within the same Unity frame (distinct event times)
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.002);
            InputSystem.Update();
            Assert.That(_keyboard.cKey.isPressed, Is.True, "key is down at frame end");

            update += 1;
            _input.Poll(_game, focused: true, captured: false, update: update);
            // Release update observed by the game; next update re-asserts press -> edge #2
            update += 1;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(2),
                "release + new press in the same Unity frame must send a release gap and edge #2");
        }

        [Test]
        public void SubframePressAndReleaseProducesOneKeyboardEdge()
        {
            long update = 400;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Press and release within the same Unity frame (never held at frame end).
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            Assert.That(_keyboard.cKey.isPressed, Is.False, "key is up at frame end");

            update += 1;
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1),
                "press + release within one frame must still deliver 1 edge");

            // Next update releases it cleanly.
            update += 2;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1));
        }

        [Test]
        public void ReleaseAndNewPressInSameFrameProducesTwoPadEdges()
        {
            long update = 500;
            // Frame 1: press South on gamepad
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1 << (int)GamepadButton.South });
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Frame 2: release + press South in the same Unity frame
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 0 }, time: t + 0.001);
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1 << (int)GamepadButton.South }, time: t + 0.002);
            InputSystem.Update();
            Assert.That(_gamepad.buttonSouth.isPressed, Is.True, "South is down at frame end");

            update += 1;
            _input.Poll(_game, focused: true, captured: false, update: update);
            ushort buttonsDuringRelease = _input.SentPadButtonsForTest(0);
            Assert.That(buttonsDuringRelease & PadSouth, Is.EqualTo(0),
                "same-frame pad release + press must emit a release frame first");

            update += 1;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            ushort buttonsAfterReassert = _input.SentPadButtonsForTest(0);
            Assert.That(buttonsAfterReassert & PadSouth, Is.EqualTo(PadSouth),
                "following update must re-assert South for edge #2");
        }

        [Test]
        public void SteadyStatePollAllocatesZeroBytes()
        {
            long update = 600;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.DownArrow));
            InputSystem.Update();
            // Warm up once before measuring.
            for (int i = 0; i < 4; i++)
                _input.Poll(_game, focused: true, captured: false, update: update++);

            AllocCounter.ResetSourceForTest();
            Assert.That(AllocCounter.Available, Is.True, "AllocCounter must be available in EditMode");

            long minBytes = long.MaxValue;
            for (int attempt = 0; attempt < 5 && minBytes > 0; attempt++)
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 64; i++)
                    _input.Poll(_game, focused: true, captured: false, update: update++);
                long delta = AllocCounter.Since(before);
                if (delta >= 0 && delta < minBytes) minBytes = delta;
            }
            Assert.That(minBytes, Is.EqualTo(0), "GameInput.Poll must allocate 0 bytes per frame");

            Allocations.None("GameInput.Poll steady state", () =>
            {
                for (int i = 0; i < 32; i++)
                    _input.Poll(_game, focused: true, captured: false, update: update++);
            });
        }
    }
}
