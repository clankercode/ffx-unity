// FFXU (lane B322, subtitle-skip-focus): FFXU's own input reaches the game while the window is unfocused.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B322 undoes lane B215's hold: a cutscene skip keeps its speed and its Confirm taps while another window
    /// has the focus. Four gates stood in the way (the skip's own focus check, the input's, the taps let go at a
    /// focus loss, and the native game told it is inactive), and the last three are the host's and the input's.
    /// The EditMode tests have no native game: these take the rules apart from it. What the game is told is
    /// <see cref="GameHost.FocusSentForTest"/>; the live proof is <c>--selftest-cutscene-skip --skip-unfocused</c>.
    /// </summary>
    public sealed class CutsceneSkipAutoInputTests
    {
        private static readonly FramePace Player = new FramePace(120, 1, 1);
        private GameObject? _go;
        private readonly List<bool> _told = new();

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("Auto input test");
            GameHost.FocusSentForTest = _told.Add;
        }

        [TearDown]
        public void TearDown()
        {
            GameHost.FocusSentForTest = null;
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        /// <summary>A host whose window just lost the focus, with nothing told yet.</summary>
        private GameHost UnfocusedHost()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(false);
            _told.Clear();
            return host;
        }

        // ---- the input's two gates: the player's keys and FFXU's own presses ----

        [Test]
        public void UnfocusedWithFfxuInputTheTapsGoAndThePlayersKeysWait()
        {
            var (player, taps) = GameInput.Gates(focused: false, captured: false, pcCaptured: false, holdAll: false, ffxuInput: true);
            Assert.That(player, Is.False, "the player's own keys, mouse and pads still wait for the window");
            Assert.That(taps, Is.True, "FFXU's own presses (the skip's Confirm) go");
        }

        [Test]
        public void UnfocusedWithoutFfxuInputNothingGoes()
        {
            var (player, taps) = GameInput.Gates(focused: false, captured: false, pcCaptured: false, holdAll: false, ffxuInput: false);
            Assert.That((player, taps), Is.EqualTo((false, false)), "an unfocused window sends nothing, as before");
        }

        [Test]
        public void FocusedEverythingGoesWhetherOrNotFfxuIsSendingInput()
        {
            Assert.That(GameInput.Gates(true, false, false, false, false), Is.EqualTo((true, true)));
            Assert.That(GameInput.Gates(true, false, false, false, true), Is.EqualTo((true, true)));
        }

        [Test]
        public void CapturedPcMenuAndHoldAllKeepThePlayersKeysOutAndLetTheTapsGo()
        {
            foreach (var (name, gates) in new (string, (bool Player, bool Taps))[]
            {
                ("a capturing view", GameInput.Gates(true, true, false, false, false)),
                ("the PC menu", GameInput.Gates(true, false, true, false, false)),
                ("the free camera", GameInput.Gates(true, false, false, true, false)),
            })
            {
                Assert.That(gates.Player, Is.False, name);
                Assert.That(gates.Taps, Is.True, name);
            }
            // and in an unfocused window with FFXU sending input they still keep the player's keys out
            Assert.That(GameInput.Gates(false, true, false, false, true), Is.EqualTo((false, true)));
            Assert.That(GameInput.Gates(false, false, true, false, true), Is.EqualTo((false, true)));
        }

        // ---- the host: the native game is told its window is active while FFXU sends input ----

        [Test]
        public void WhileFfxuSendsInputAnUnfocusedWindowTellsTheGameItIsActive()
        {
            var host = UnfocusedHost();
            object skip = new();
            Assert.That(host.HoldAutoInput(skip, true), Is.True, "the set of owners changed");
            Assert.That(host.AutoInputHeld, Is.True);
            Assert.That(host.Focused, Is.False, "the window itself is still unfocused: the hotkeys stay held back");
            Assert.That(_told, Is.EqualTo(new[] { true }), "the game is given the focus FFXU's input stands in for");
            Assert.That(host.HoldAutoInput(skip, true), Is.False, "a second hold by the same owner changes nothing");
            Assert.That(_told.Count, Is.EqualTo(1), "and tells the game nothing again");
        }

        [Test]
        public void AFocusLossDuringTheHoldKeepsTheGameToldActive()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(true);
            host.HoldAutoInput(new object(), true);
            _told.Clear();

            host.ForceFocusForTest(false); // the player clicks another window while the skip runs
            Assert.That(host.Focused, Is.False);
            Assert.That(host.AutoInputHeld, Is.True);
            Assert.That(_told, Is.EqualTo(new[] { true }), "the loss does not reach the game: its input goes on");
        }

        [Test]
        public void TheLastReleaseOfAnUnfocusedWindowTellsTheGameItIsInactiveAgain()
        {
            var host = UnfocusedHost();
            object skip = new();
            host.HoldAutoInput(skip, true);
            _told.Clear();

            Assert.That(host.HoldAutoInput(skip, false), Is.True);
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { false }), "the game is told the focus the window really has");
            Assert.That(host.HoldAutoInput(skip, false), Is.False, "letting go again changes nothing");
            Assert.That(_told.Count, Is.EqualTo(1));
        }

        [Test]
        public void ASecondOwnerKeepsTheGameToldActive()
        {
            var host = UnfocusedHost();
            object skip = new(), other = new();
            host.HoldAutoInput(skip, true);
            host.HoldAutoInput(other, true);
            _told.Clear();

            Assert.That(host.HoldAutoInput(skip, false), Is.True);
            Assert.That(host.AutoInputHeld, Is.True, "one owner still sends input");
            Assert.That(_told, Is.Empty, "so the game is told nothing");
            host.HoldAutoInput(other, false);
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { false }));
        }

        [Test]
        public void ReleasingWhileFocusedTellsTheGameNothingNew()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(true);
            _told.Clear();
            object skip = new();
            host.HoldAutoInput(skip, true);
            host.HoldAutoInput(skip, false);
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { true, true }), "the hold and the release both tell the game what it already has");
        }

        // ---- the background frame limit: lifted while FFXU sends input, restored after ----

        [Test]
        public void AnUnfocusedWindowKeepsThePlayersPaceWhileFfxuSendsInput()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player), Is.EqualTo(new FramePace(30, 0, 1)),
                "as before: capped at 30 fps without VSync");
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, autoInput: true), Is.EqualTo(Player),
                "the skip's taps are decided once per frame: the window keeps the player's own pace");
            Assert.That(BackgroundPolicy.Lifted(WindowState.Unfocused, true, 30, true), Is.True);
        }

        [Test]
        public void TheLiftEndsWithTheInput()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: 60, autoInput: true), Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: 60, autoInput: false), Is.EqualTo(new FramePace(60, 0, 1)),
                "once FFXU's input stops the window's own limit applies again");
            // the Display rows keep their say while it is lifted: the player's own lower limit is never raised
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(20, 0, 1), autoInput: true), Is.EqualTo(new FramePace(20, 0, 1)));
        }

        [Test]
        public void TheLiftIsNotForAHiddenWindowFullSpeedOrAnUnlimitedCap()
        {
            var hidden = new FramePace(BackgroundPolicy.HiddenLoopRate, 0, BackgroundPolicy.HiddenLoopRate);
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, true, Player, autoInput: true), Is.EqualTo(hidden),
                "minimized: the 10 Hz loop of lanes B69/B81 stays");
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, Player, autoInput: true), Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, false, Player, autoInput: true), Is.EqualTo(Player), "Full speed changes nothing");
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: -1, autoInput: true), Is.EqualTo(Player));

            Assert.That(BackgroundPolicy.Lifted(WindowState.Hidden, true, 30, true), Is.False);
            Assert.That(BackgroundPolicy.Lifted(WindowState.Focused, true, 30, true), Is.False);
            Assert.That(BackgroundPolicy.Lifted(WindowState.Unfocused, false, 30, true), Is.False, "Full speed lifts nothing");
            Assert.That(BackgroundPolicy.Lifted(WindowState.Unfocused, true, -1, true), Is.False, "Unlimited lifts nothing");
            Assert.That(BackgroundPolicy.Lifted(WindowState.Unfocused, true, 30, false), Is.False, "nobody sending input");
        }

        // ---- the host fails (review of lane B322): it does not tick again, so it lets the hold go itself ----

        [Test]
        public void AFailedHostLetsAnUnfocusedWindowsAutoInputGo()
        {
            var host = UnfocusedHost();
            object skip = new object(), other = new object();
            host.HoldAutoInput(skip, true);
            host.HoldAutoInput(other, true);
            _told.Clear();

            host.FailForTest("a test's failure");
            LogAssert.Expect(LogType.Error, "ffx: a test's failure");
            Assert.That(host.Error, Is.EqualTo("a test's failure"));
            Assert.That(host.AutoInputHeld, Is.False, "no owner is left: no view ticks again to let its own hold go");
            Assert.That(_told, Is.EqualTo(new[] { false }), "the game is told the focus the window really has");
            // and a host that has nothing held tells the game nothing
            host.FailForTest("once more");
            LogAssert.Expect(LogType.Error, "ffx: once more");
            Assert.That(_told.Count, Is.EqualTo(1));
        }

        [Test]
        public void AFailedHostKeepsAFocusedWindowsGameToldActive()
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(true);
            host.HoldAutoInput(new object(), true);
            _told.Clear();

            host.FailForTest("a focused failure");
            LogAssert.Expect(LogType.Error, "ffx: a focused failure");
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { true }), "a focused window keeps the focus it has");

            // the drop is no plant: a hold asked for afterwards is taken again
            Assert.That(host.HoldAutoInput(new object(), true), Is.True);
            Assert.That(host.AutoInputHeld, Is.True);
            Assert.That(_told, Is.EqualTo(new[] { true, true }));
        }

        [Test]
        public void AHostThatStopsItsGameLetsTheHoldGo()
        {
            var host = UnfocusedHost();
            host.HoldAutoInput(new object(), true);
            _told.Clear();

            host.StopGameForTest(); // these tests have no game: only the holds go
            Assert.That(host.AutoInputHeld, Is.False, "nobody sends input to a game that is going");
            Assert.That(_told, Is.Empty, "and nothing is told to it");
        }
    }
}
