// FFXU (lane B212, esc-movie): the first Esc after a window-manager focus flap opens the PC menu.
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// A window manager can take the keyboard focus and give it back without Unity reporting the return (the owner's
    /// KDE; the hidden test box). FFXU then goes by the proof it has, a key pressed in the window. The Input System's
    /// own runtime is not driven from these EditMode tests: the two readers of the frame's keys take the tests' answer
    /// (<see cref="GameHost.KeyPressedHereForTest"/>, <see cref="PauseView.EscapePressedForTest"/>).
    /// </summary>
    public sealed class PauseFocusTests
    {
        private GameObject? _go;
        private PauseView? _view;
        private bool _keyThisFrame, _escapeThisFrame;
        private int _losses, _gains;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("Pause focus test");
            _keyThisFrame = _escapeThisFrame = false;
            _losses = _gains = 0;
            GameHost.FocusChanged += OnFocus;
            GameHost.KeyPressedHereForTest = () => _keyThisFrame;
            PauseView.EscapePressedForTest = _ => _escapeThisFrame;
        }

        [TearDown]
        public void TearDown()
        {
            GameHost.FocusChanged -= OnFocus;
            GameHost.KeyPressedHereForTest = null;
            PauseView.EscapePressedForTest = null;
            if (_view != null) { _view.Dispose(); _view = null; }
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
            FfxuKeys.ClearBlocked();
        }

        private void OnFocus(bool focused)
        {
            if (focused) _gains++; else _losses++;
        }

        /// <summary>A host whose window just lost the focus: Unity's last word was a loss, as after a window manager's flap.</summary>
        private GameHost Host()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(false);
            return host;
        }

        // ---- the cause: FFXU's keys were read before the focus a key press proves was settled ----

        [Test]
        public void AfterAFocusLossTheWindowStaysUnfocusedWhileNoKeyIsPressed()
        {
            var host = Host();
            Assert.That(host.Focused, Is.False);
            Assert.That(host.HotkeysFree, Is.False, "the hotkeys are held back until the window is used again");
            Assert.That(host.SettleFocus(), Is.False);
            Assert.That(_gains, Is.EqualTo(0));
        }

        [Test]
        public void AKeyPressedAfterAFocusLossProvesItToTheFramesFirstReaderOfTheFocus()
        {
            var host = Host();
            _keyThisFrame = true;
            // No settle call first: the reader may be any of the ones that run before GameHost.Update.
            Assert.That(host.Focused, Is.True, "the press that proves the focus must count in its own frame");
            Assert.That(_gains, Is.EqualTo(1), "one regain, told once");
            Assert.That(_losses, Is.EqualTo(1));
        }

        [Test]
        public void AKeyPressedAfterAFocusLossFreesTheHotkeysInTheSameFrame()
        {
            var host = Host();
            Assert.That(FfxuKeys.HotkeysFree(host), Is.False);
            _keyThisFrame = true;
            Assert.That(FfxuKeys.HotkeysFree(host), Is.True, "a hotkey pressed first after the flap is read in its frame");
            Assert.That(host.Focused, Is.True);
        }

        [Test]
        public void SettleFocusRegainsOnceAndKeepsTheFocus()
        {
            var host = Host();
            _keyThisFrame = true;
            Assert.That(host.SettleFocus(), Is.True);
            _keyThisFrame = false;
            Assert.That(host.SettleFocus(), Is.True, "kept while the key is let go");
            Assert.That(host.Focused, Is.True);
            Assert.That(_gains, Is.EqualTo(1), "the regain is not told twice");
        }

        [Test]
        public void TheRegainIsNotMadeWhileTheLossIsBeingTold()
        {
            var host = _go!.AddComponent<GameHost>();
            _keyThisFrame = true; // a key pressed in the very frame the focus is lost
            int readsDuringLoss = 0;
            void Reader(bool focused)
            {
                if (!focused && !host.Focused) readsDuringLoss++;
            }
            GameHost.FocusChanged += Reader;
            try
            {
                host.ForceFocusForTest(false);
            }
            finally { GameHost.FocusChanged -= Reader; }
            Assert.That(readsDuringLoss, Is.EqualTo(1), "the loss was told once, with the flag as it is");
            Assert.That(host.Focused, Is.True, "and the key is settled once the telling is over");
            Assert.That(_gains, Is.EqualTo(1), "the one regain came after the telling");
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

            _keyThisFrame = _escapeThisFrame = true;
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

            _keyThisFrame = _escapeThisFrame = true;
            view.ReadOpenInput(host, null);
            Assert.That(host.IsScanTapBusy(PcMenuRouting.CancelScan), Is.True, "Esc after a focus flap did not tap the game's cancel");
            Assert.That(view.Blocking, Is.False);
        }

        [Test]
        public void WithoutAKeyTheClosedMenuIgnoresAFocusLoss()
        {
            var host = Host();
            var view = WarmClosedMenu(host, new Snapshot { World = new World { Map = 70, PlayerControl = true } });
            view.ReadOpenInput(host, null);
            Assert.That(view.Blocking, Is.False);
            Assert.That(_gains, Is.EqualTo(0));
        }

        // ---- the self-test side ----

        [Test]
        public void ASelfTestKeyboardIsEnabledWhateverTheFocus()
        {
            using var input = new SelfTestInput();
            var kb = input.EnsureKeyboard();
            Assert.That(kb.added && kb.enabled, Is.True, "a self-test's keyboard must arrive enabled");
            Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(InputSettings.BackgroundBehavior.IgnoreFocus));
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
    }
}
