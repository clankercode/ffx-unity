// FFXU (lane B212, esc-movie): the first Esc after a window-manager focus flap opens the PC menu.
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// A window manager can take the keyboard focus and give it back without Unity reporting the return (the owner's
    /// KDE; the hidden test box at a movie's end). FFXU then goes by the proof it has, a key pressed in the window.
    /// These drive the real Input System with a virtual keyboard, as the self-checks do.
    /// </summary>
    public sealed class PauseFocusTests
    {
        private GameObject? _go;
        private Keyboard? _keys;
        private Keyboard? _wasCurrent;
        private InputSettings.BackgroundBehavior _behavior;
        private PauseView? _view;
        private int _losses, _gains;

        [SetUp]
        public void SetUp()
        {
            // As a self-test run has it (SelfTestInput.DevicesIgnoreFocus): a keyboard added while the editor reports
            // no focus must not arrive disabled.
            _behavior = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _wasCurrent = Keyboard.current;
            _keys = InputSystem.AddDevice<Keyboard>();
            _keys.MakeCurrent();
            _go = new GameObject("Pause focus test");
            _losses = _gains = 0;
            GameHost.FocusChanged += OnFocus;
        }

        [TearDown]
        public void TearDown()
        {
            GameHost.FocusChanged -= OnFocus;
            SelfTestInput.DropFocusOverrideForTest = null;
            if (_view != null) { _view.Dispose(); _view = null; }
            if (_keys != null)
            {
                InputSystem.QueueStateEvent(_keys, new KeyboardState());
                InputSystem.Update();
                InputSystem.RemoveDevice(_keys);
                _keys = null;
            }
            if (_wasCurrent != null && _wasCurrent.added) _wasCurrent.MakeCurrent();
            InputSystem.settings.backgroundBehavior = _behavior;
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
            FfxuKeys.ClearBlocked();
        }

        private void OnFocus(bool focused)
        {
            if (focused) _gains++; else _losses++;
        }

        /// <summary>Delivers what was queued: the next frame's Input System update, before any script reads the keys.</summary>
        private static void Frame() => InputSystem.Update();

        private GameHost Host()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(false); // a window manager's flap: Unity's last word was that the focus was lost
            return host;
        }

        // ---- the cause: the focus a key press proves was settled after FFXU's own keys were read ----

        [Test]
        public void AfterAFocusLossTheWindowStaysUnfocusedWhileNoKeyIsPressed()
        {
            var host = Host();
            Frame();
            Assert.That(host.Focused, Is.False);
            Assert.That(host.HotkeysFree, Is.False, "the game's keys are held back until the window is used again");
            Assert.That(host.SettleFocus(), Is.False);
            Assert.That(_gains, Is.EqualTo(0));
        }

        [Test]
        public void AKeyPressedAfterAFocusLossProvesItToTheFramesFirstReaderOfTheFocus()
        {
            var host = Host();
            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
            Frame();
            // No settle call first: the reader may be any of the ones that run before GameHost.Update.
            Assert.That(host.Focused, Is.True, "the press that proves the focus must count in its own frame");
            Assert.That(_gains, Is.EqualTo(1), "one regain");
        }

        [Test]
        public void AKeyPressedAfterAFocusLossFreesTheHotkeysInTheSameFrame()
        {
            var host = Host();
            Assert.That(FfxuKeys.HotkeysFree(host), Is.False);
            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.F6));
            Frame();
            Assert.That(FfxuKeys.HotkeysFree(host), Is.True, "a hotkey pressed first after the flap is read in its frame");
            Assert.That(host.Focused, Is.True);
        }

        [Test]
        public void SettleFocusRegainsOnceAndKeepsTheFocus()
        {
            var host = Host();
            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.A));
            Frame();
            Assert.That(host.SettleFocus(), Is.True);
            Assert.That(host.SettleFocus(), Is.True);
            Assert.That(host.Focused, Is.True);
            Assert.That(_gains, Is.EqualTo(1), "the regain is not told twice");
            Assert.That(_losses, Is.EqualTo(1));
        }

        [Test]
        public void AKeyReleasedFrameDoesNotRegainTheFocus()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(true);
            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.A));
            Frame();
            InputSystem.QueueStateEvent(_keys!, new KeyboardState());
            Frame();
            host.ForceFocusForTest(false);
            Assert.That(host.Focused, Is.False, "a release is no proof");
            Assert.That(_gains, Is.EqualTo(0));
        }

        [Test]
        public void TheRegainTellsTheGameAndTheListenersOnceAlsoWhenAListenerReadsTheFocus()
        {
            var host = Host();
            int readsDuringLoss = 0;
            void Reader(bool focused)
            {
                if (!focused && !host.Focused) readsDuringLoss++;
            }
            GameHost.FocusChanged += Reader;
            try
            {
                InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
                Frame();
                Assert.That(host.Focused, Is.True);
                Assert.That(readsDuringLoss, Is.EqualTo(1), "the loss was told once, and not regained in the middle of it");
            }
            finally { GameHost.FocusChanged -= Reader; }
        }

        // ---- the Esc paths through the PC menu's reader ----

        private PauseView WarmClosedMenu(GameHost host, Snapshot state)
        {
            var ui = _go!.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            host.View.SetStateForTest(null, state, 1f, 0);
            _view.OpenForTest();
            _view.Resume(); // opened once before (warm), now closed
            return _view;
        }

        [TestCase(false, false, TestName = "TheFirstEscapeAfterAFocusLossOpensThePcMenu_InTheField")]
        [TestCase(true, false, TestName = "TheFirstEscapeAfterAFocusLossOpensThePcMenu_InACutscene")]
        [TestCase(false, true, TestName = "TheFirstEscapeAfterAFocusLossOpensThePcMenu_InBattle")]
        public void TheFirstEscapeAfterAFocusLossOpensThePcMenu(bool cutscene, bool battle)
        {
            var host = Host();
            var view = WarmClosedMenu(host, new Snapshot { World = new World { Map = 70, PlayerControl = !cutscene, Battle = battle } });
            Assert.That(PcMenuRouting.Route(host.View.Current, false), Is.EqualTo(EscapeRoute.OpenMenu), "where this Esc is pressed");

            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
            Frame();
            view.ReadOpenInput(host, null); // what GameHost.Update reads first of FFXU's own keys
            Assert.That(view.Blocking, Is.True, "the Esc that proves the focus opened nothing");
            Assert.That(host.PcCaptured, Is.True);
        }

        [Test]
        public void TheFirstEscapeAfterAFocusLossStillBacksOutOfTheGamesMenu()
        {
            var host = Host();
            var view = WarmClosedMenu(host, new Snapshot
            {
                World = new World { Map = 70, PlayerControl = false },
                Menus = new Menus { MainMask = 0x1 },
            });
            Assert.That(PcMenuRouting.Route(host.View.Current, false), Is.EqualTo(EscapeRoute.GameBack), "where this Esc is pressed");

            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
            Frame();
            view.ReadOpenInput(host, null);
            Assert.That(host.IsScanTapBusy(PcMenuRouting.CancelScan), Is.True, "Esc after a focus flap did not tap the game's cancel");
            Assert.That(view.Blocking, Is.False);
        }

        [Test]
        public void TheSecondEscapeClosesTheMenuAfterAFocusLoss()
        {
            var host = Host();
            var view = WarmClosedMenu(host, new Snapshot { World = new World { Map = 70, PlayerControl = true } });

            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
            Frame();
            view.ReadOpenInput(host, null);
            Assert.That(view.Blocking, Is.True);
            InputSystem.QueueStateEvent(_keys!, new KeyboardState());
            Frame();
            view.ReadOpenInput(host, null);
            InputSystem.QueueStateEvent(_keys!, new KeyboardState(Key.Escape));
            Frame();
            view.ReadOpenInput(host, null);
            Assert.That(view.Blocking, Is.False, "Esc closes the menu again (the close reads the same focus)");
        }

        [Test]
        public void WithoutTheKeysTheClosedMenuIgnoresAFocusLoss()
        {
            var host = Host();
            var view = WarmClosedMenu(host, new Snapshot { World = new World { Map = 70, PlayerControl = true } });
            Frame();
            view.ReadOpenInput(host, null);
            Assert.That(view.Blocking, Is.False);
        }

        // ---- the self-test side: virtual devices and the --focus-drop hook ----

        [Test]
        public void ASelfTestKeyboardIsEnabledAndCurrentWhateverTheFocus()
        {
            using var input = new SelfTestInput();
            var kb = input.EnsureKeyboard();
            Assert.That(kb.added && kb.enabled, Is.True, "a self-test's keyboard must arrive enabled");
            input.Press(Key.Escape);
            Assert.That(Keyboard.current, Is.SameAs(kb));
            Frame();
            Assert.That(kb.escapeKey.wasPressedThisFrame, Is.True, "its Esc reaches the Input System");
        }

        [Test]
        public void ASelfTestRunIsKnownByItsFlag()
        {
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--selftest" }), Is.True);
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--devsave=22", "--selftest-movie" }), Is.True);
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--selftest=quick" }), Is.True);
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--selftest-timeout=60" }), Is.True);
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--selftests", "--no-selftest", "selftest" }), Is.False,
                "a word that only starts like the flag is not one");
            Assert.That(SelfTestInput.SelfTestRun(new[] { "FFXUnity", "--devsave=22", "--focus-drop" }), Is.False);
        }

        [Test]
        public void FocusDropTakesTheFocusBeforeAPressThatStartsFromAllKeysUp()
        {
            SelfTestInput.DropFocusOverrideForTest = () => true;
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(true);
            using var input = new SelfTestInput();

            input.Press(Key.Escape); // all keys were up: the focus goes first
            Assert.That(_losses, Is.EqualTo(1));
            Frame();
            input.Press(Key.Escape, Key.LeftShift); // a key held: no second loss
            Assert.That(_losses, Is.EqualTo(1));
            Frame();
            input.ReleaseKeys();
            Frame();
            input.Press(Key.Escape);
            Assert.That(_losses, Is.EqualTo(2), "the next press from all keys up takes the focus again");
        }

        [Test]
        public void WithoutFocusDropAPressLeavesTheFocusAlone()
        {
            SelfTestInput.DropFocusOverrideForTest = () => false;
            _go!.AddComponent<GameHost>();
            using var input = new SelfTestInput();
            input.Press(Key.Escape);
            Assert.That(_losses, Is.EqualTo(0));
        }
    }
}
