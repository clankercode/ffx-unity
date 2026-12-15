// FFXU (lane B333, double-input-speed): EditMode tests for press-to-update mapping across speeds.
#nullable enable
using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Operations;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Tests.EditMode
{
    public sealed class GameInputSpeedTests
    {
        private const int ScanConfirm = 0x2e; // Key.C
        private const int ScanDown = 0xd0;    // Key.DownArrow
        private const int ScanUp = 0xc8;      // Key.UpArrow
        private const int ScanLeft = 0xcb;    // Key.LeftArrow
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
            GameInput.OwnModeDrawn = false;
            GameInput.OwnModeKeys = false;
            GameInput.Turn = GameInput.TurnIdentity;
            GameInput.ResetBindings();
            Array.Clear(GameInput.PressesSent, 0, GameInput.PressesSent.Length);
        }

        [TearDown]
        public void TearDown()
        {
            GameInput.OwnModeDrawn = false;
            GameInput.OwnModeKeys = false;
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

            long minBytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 64; i++)
                    _input.Poll(_game, focused: true, captured: false, update: update++);
                return AllocCounter.Since(before);
            });
            Assert.That(minBytes, Is.EqualTo(0), "GameInput.Poll must allocate 0 bytes per frame");

            Allocations.None("GameInput.Poll steady state", () =>
            {
                for (int i = 0; i < 32; i++)
                    _input.Poll(_game, focused: true, captured: false, update: update++);
            });
        }

        [Test]
        public void UnfocusedWithAutoInputCancelsInFlightSubframePlayerHold()
        {
            long update = 700;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Frame 1: sub-frame press+release of Confirm while focused.
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1));

            // Frame 2 (same update, game hasn't stepped): window loses focus while FFXU AutoInputHeld is active (B322).
            // Player's in-flight sub-frame hold MUST be cancelled, while FFXU's own TapUpdates still goes through.
            _input.TapUpdates(ScanEnter, 2);
            InputSystem.Update();
            _input.Poll(_game, focused: false, captured: false, update: update, ffxuInput: true);
            Assert.That(_input.KeyThisFrame(ScanConfirm, playerDown: false, taps: true, update: update, now: 0, paused: false),
                Is.False, "unfocused window with B322 ffxuInput must cancel player's in-flight sub-frame hold");
            Assert.That(GameInput.PressesSent[ScanEnter], Is.EqualTo(1),
                "FFXU's own TapUpdates must still run while unfocused with ffxuInput");
        }

        [Test]
        public void CaptureAndHoldAllCancelInFlightSubframePlayerHold()
        {
            long update = 750;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1));

            // Capturing view opens before next game update -> must release player's sub-frame hold immediately.
            InputSystem.Update();
            _input.ReleaseForCapture(_game, focused: true, update: update);
            Assert.That(_input.KeyThisFrame(ScanConfirm, playerDown: false, taps: true, update: update, now: 0, paused: false),
                Is.False, "ReleaseForCapture must cancel in-flight sub-frame player hold");

            // Same for HoldAll (free camera).
            t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            GameInput.HoldAll = true;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(_input.KeyThisFrame(ScanConfirm, playerDown: false, taps: true, update: update, now: 0, paused: false),
                Is.False, "HoldAll must cancel in-flight sub-frame player hold");
        }

        [Test]
        public void BlockHeldInputAndPcMenuCloseClearSameFrameTransitions()
        {
            long update = 800;
            _input.SetPcCapture(_game, true);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Same-frame press+release of Confirm while closing Esc/PC menu (SetPcCapture(false) runs before Poll).
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.SetPcCapture(_game, false);
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0),
                "closing PC menu must clear same-frame transitions so menu button presses never leak");

            // Explicit BlockHeldInput() before Poll also clears same-frame transitions.
            t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            GameInput.BlockHeldInput();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0),
                "BlockHeldInput must clear same-frame transitions");
        }

        [Test]
        public void SpeedChordAndWithholdBlockSubframePresses()
        {
            long update = 850;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Ctrl+Shift+UpArrow pressed and released within the same frame -> speed chord, must not reach game.
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftCtrl, Key.LeftShift, Key.UpArrow), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftCtrl, Key.LeftShift), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(0),
                "sub-frame Ctrl+Shift+UpArrow speed chord must not leak ArrowUp to game");

            // Release modifiers.
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            // WithholdUntilReleased(ScanConfirm) on a sub-frame press+release must not leak Confirm.
            t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            GameInput.WithholdUntilReleased(ScanConfirm);
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0),
                "WithholdUntilReleased must block sub-frame press+release too");
        }

        [Test]
        public void HorizontalListNavProjectsSubframeLeftRightOntoUpDown()
        {
            long update = 900;
            GameInput.HorizontalListNav = true;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftArrow), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            Assert.That(GameInput.PressesSent[ScanLeft], Is.EqualTo(0),
                "HorizontalListNav must not leak raw LeftArrow on sub-frame tap");
            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(1),
                "HorizontalListNav must project sub-frame LeftArrow onto UpArrow");
        }

        [Test]
        public void DisposeUnsubscribesFromInputSystemOnEvent()
        {
            int before = GameInput.ActiveEventSubscriptions;
            var extra = new GameInput();
            Assert.That(GameInput.ActiveEventSubscriptions, Is.EqualTo(before + 1));
            extra.Dispose();
            Assert.That(GameInput.ActiveEventSubscriptions, Is.EqualTo(before));
            // Idempotent second Dispose must not decrement again.
            extra.Dispose();
            Assert.That(GameInput.ActiveEventSubscriptions, Is.EqualTo(before));
        }

        [Test]
        public void SteadyStateOnInputEventAndPollAllocateZeroBytes()
        {
            long update = 950;
            // Pre-build states outside the measurement loop (KeyboardState(params Key[]) allocates a Key[] argument).
            var kbDown = new KeyboardState(Key.DownArrow);
            var kbUp = new KeyboardState();
            var padDown = new GamepadState { buttons = 1u << (int)GamepadButton.DpadDown };
            var padUp = new GamepadState();
            // Warm up keyboard and gamepad event handling.
            for (int i = 0; i < 4; i++)
            {
                InputSystem.QueueStateEvent(_keyboard, i % 2 == 0 ? kbDown : kbUp);
                InputSystem.QueueStateEvent(_gamepad, i % 2 == 0 ? padDown : padUp);
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: update++);
            }

            AllocCounter.ResetSourceForTest();
            Assert.That(AllocCounter.Available, Is.True);
            Allocations.None("GameInput.OnInputEvent + Poll steady state", () =>
            {
                for (int i = 0; i < 16; i++)
                {
                    InputSystem.QueueStateEvent(_keyboard, i % 2 == 0 ? kbDown : kbUp);
                    InputSystem.QueueStateEvent(_gamepad, i % 2 == 0 ? padDown : padUp);
                    InputSystem.Update();
                    _input.Poll(_game, focused: true, captured: false, update: update++);
                }
            });
        }

        [Test]
        public void WithheldKeyReleasedAndRepressedSameFrameIsNotSwallowed()
        {
            long update = 1000;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Frame 1: press Confirm (Key.C) and withhold it until released (as PartyPicker/Overdrive/Cloister do).
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C));
            InputSystem.Update();
            GameInput.WithholdUntilReleased(ScanConfirm);
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0), "withheld press must not reach game");

            // Frame 2: release C AND press C again within the same Unity frame (no withhold on the new press).
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1),
                "releasing and re-pressing a previously withheld key in the same frame must clear the withhold and deliver the new press");

            // Frame 3: withhold again while held, then release + press + release (sub-frame tap) on Frame 4.
            GameInput.WithholdUntilReleased(ScanConfirm);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1));

            t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.C), time: t + 0.002);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.003);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(2),
                "releasing a withheld key followed by a sub-frame tap in the same frame must deliver the new tap");
        }

        [Test]
        public void WithheldPadButtonReleasedAndRepressedSameFrameIsNotSwallowed()
        {
            long update = 1050;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Frame 1: press South and withhold it until released.
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1u << (int)GamepadButton.South });
            InputSystem.Update();
            GameInput.WithholdPadButtonUntilReleased(PadSouth);
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(_input.SentPadButtonsForTest(0) & PadSouth, Is.EqualTo(0), "withheld pad press must not reach game");

            // Frame 2: release + re-press South in the same frame without withholding.
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 0 }, time: t + 0.001);
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1u << (int)GamepadButton.South }, time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(_input.SentPadButtonsForTest(0) & PadSouth, Is.EqualTo(PadSouth),
                "same-frame release + re-press on a previously withheld pad button must clear the block and deliver the new press");
        }

        [Test]
        public void WithholdPadButtonUntilReleasedBlocksSubframePadPress()
        {
            long update = 1075;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Press and release South within the same frame while WithholdPadButtonUntilReleased(PadSouth) is pending:
            // raw.Buttons is 0 at frame end, so withholdPad must also exclude the button from subframeRaw.
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1u << (int)GamepadButton.South }, time: t + 0.001);
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 0 }, time: t + 0.002);
            InputSystem.Update();
            GameInput.WithholdPadButtonUntilReleased(PadSouth);
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(_input.SentPadButtonsForTest(0) & PadSouth, Is.EqualTo(0),
                "WithholdPadButtonUntilReleased must also block a sub-frame press+release on that frame");
        }

        [Test]
        public void BackslashNeverReachesGameEvenWithLegacyGameplayBinding()
        {
            // Even if a pre-B343 settings.json mapped Confirm (0x2e) to Backslash (0x2b), OwnKey keeps \ from the game
            // on held presses and sub-frame taps while leaving the key visible to FFXU hotkey readers.
            GameInput.Bind(UserSettings.Current, ScanConfirm, OperationsMenu.BackslashScan, pad: false);
            long update = 1090;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Backslash));
            InputSystem.Update();
            Assert.That(FfxuKeys.Held(_keyboard, FfxuAction.OperationsMenu), Is.True, "\\ stays visible to FFXU");
            for (int f = 0; f < 3; f++)
            {
                _input.Poll(_game, focused: true, captured: false, update: ++update);
                InputSystem.Update();
            }
            Assert.That(GameInput.PressesSent[OperationsMenu.BackslashScan], Is.EqualTo(0));
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0));

            // Release, then sub-frame tap of \ -> still never reaches the game.
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Backslash), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[OperationsMenu.BackslashScan], Is.EqualTo(0));
            Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(0));
        }

        [Test]
        public void NonCurrentVirtualKeyboardFirstSubframeTapIsNotDropped()
        {
            long update = 1100;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Add a second keyboard WITHOUT calling MakeCurrent(): InputSystem.onEvent fires before ProcessEvent
            // updates Keyboard.current, so the new keyboard's first sub-frame tap must still be observed.
            var extraKb = InputSystem.AddDevice<Keyboard>("GameInputSpeedTestExtraKb");
            try
            {
                _keyboard.MakeCurrent();
                Assert.That(Keyboard.current, Is.SameAs(_keyboard));
                double t = InputState.currentTime;
                InputSystem.QueueStateEvent(extraKb, new KeyboardState(Key.C), time: t + 0.001);
                InputSystem.QueueStateEvent(extraKb, new KeyboardState(), time: t + 0.002);
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);
                Assert.That(GameInput.PressesSent[ScanConfirm], Is.EqualTo(1),
                    "first sub-frame tap on a newly active keyboard must not be dropped before Keyboard.current flips");
            }
            finally
            {
                if (extraKb != null && extraKb.added) InputSystem.RemoveDevice(extraKb);
                _keyboard.MakeCurrent();
            }
        }

        [Test]
        public void SpeedChordArrowReleasedAndRepressedSameFrameIsNotSwallowed()
        {
            long update = 1150;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);

            // Frame 1: Ctrl+Shift+UpArrow speed chord holds UpArrow blocked.
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftCtrl, Key.LeftShift, Key.UpArrow));
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(0), "speed chord arrow must stay withheld");

            // Frame 2: release Ctrl+Shift+UpArrow and immediately press UpArrow again in the same frame.
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.UpArrow), time: t + 0.002);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(1),
                "releasing a speed chord arrow and pressing the arrow again in the same frame must reach the game");
        }

        [Test]
        public void FfxuHotkeysAreNeverSwallowedByGameInputEventPathOrStaleBlocks()
        {
            // Class census: fixed and default FFXU hotkeys (\, F-keys, ~, Esc, [, ], -, M, ., Insert) must be
            // withheld from the game, remain visible to FFXU hotkey readers, and unblock on a fresh press on a later frame.
            Key[] hotkeys =
            {
                Key.Escape, Key.Backslash, Key.Backquote, Key.LeftBracket, Key.RightBracket,
                Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
                Key.Minus, Key.M, Key.Period, Key.Insert,
            };
            long update = 1400;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            foreach (var key in hotkeys)
            {
                Assert.That(GameInput.OwnKey(key), Is.True, $"{key} must be withheld from GameInput");
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.That(_keyboard[key].isPressed, Is.True, $"{key} press must remain visible to FFXU hotkey readers");
                _input.Poll(_game, focused: true, captured: false, update: ++update);
                if (ScanCode.Of(key) is int scan)
                    Assert.That(GameInput.PressesSent[scan], Is.EqualTo(0), $"{key} must never leak to the game");

                // Block while held on frame F, then release+repress in the same frame on frame F+1 -> must unblock.
                FfxuKeys.BlockKey(key, frame: 10);
                Assert.That(FfxuKeys.IsKeyBlocked(key, isPressed: true, wasPressedThisFrame: true, frame: 10), Is.True);
                Assert.That(FfxuKeys.IsKeyBlocked(key, isPressed: true, wasPressedThisFrame: true, frame: 11), Is.False,
                    $"{key} must clear FfxuKeys block on a fresh press on a later frame");

                InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: ++update);
            }
        }

        [Test]
        public void ClosingSuppressDirectionalInputDoesNotEatFreshDirectionPress()
        {
            // Lane B392 review: exiting SuppressDirectionalInput (e.g. the frame Aeons finishes closing) must keep
            // directions that were already held from leaking, without eating a brand-new press on the closing frame.
            long update = 1500;
            GameInput.SuppressDirectionalInput = true;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.UpArrow));
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { buttons = 1u << (int)GamepadButton.DpadUp });
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(0), "held UpArrow suppressed while page is open");
            Assert.That(_input.SentPadButtonsForTest(0), Is.EqualTo(0), "held DpadUp suppressed while page is open");

            // Next frame: page closes (SuppressDirectionalInput -> false); Up stays held, Down is freshly pressed.
            GameInput.SuppressDirectionalInput = false;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.UpArrow, Key.DownArrow));
            InputSystem.QueueStateEvent(_gamepad, new GamepadState
            {
                buttons = (1u << (int)GamepadButton.DpadUp) | (1u << (int)GamepadButton.DpadDown),
            });
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            Assert.That(GameInput.PressesSent[ScanUp], Is.EqualTo(0),
                "previously held UpArrow must remain blocked until released");
            Assert.That(_input.SentPadButtonsForTest(0) & 1, Is.EqualTo(0),
                "previously held DpadUp must remain blocked until released");
            Assert.That(GameInput.PressesSent[ScanDown], Is.EqualTo(1),
                "fresh DownArrow pressed on the closing frame must reach the game");
            Assert.That(_input.SentPadButtonsForTest(0) & 2, Is.Not.EqualTo(0),
                "fresh DpadDown pressed on the closing frame must reach the game");
        }

        [Test]
        public void OwnModeWalkKeysDoNotTriggerShoulderPress()
        {
            // Lane B392 review: in Third/First-person camera (OwnModeDrawn = true), S and D are WASD Down/Right, not L1/R1.
            long update = 1600;
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            GameInput.OwnModeDrawn = false;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.S));
            InputSystem.Update();
            Assert.That(GameInput.ReadShoulderPress(withhold: true, includeHeld: true), Is.EqualTo(-1), "Game camera: S triggers L1");
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: ++update);

            GameInput.OwnModeDrawn = true;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.S));
            InputSystem.Update();
            Assert.That(GameInput.ReadShoulderPress(withhold: true, includeHeld: true), Is.EqualTo(0),
                "OwnModeDrawn: S (WASD Down) must not trigger L1 shoulder press");
            _input.Poll(_game, focused: true, captured: false, update: ++update);
            Assert.That(GameInput.PressesSent[ScanDown], Is.EqualTo(1),
                "OwnModeDrawn: S must reach the game as ArrowDown, not be withheld as L1");

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.D));
            InputSystem.Update();
            Assert.That(GameInput.ReadShoulderPress(withhold: true, includeHeld: true), Is.EqualTo(0),
                "OwnModeDrawn: D (WASD Right) must not trigger R1 shoulder press");
        }
    }
}
