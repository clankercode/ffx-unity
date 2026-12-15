// FFXU (lane B332, auto-input-unfocused): every run of FFXU's own input goes on in an unfocused window.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using FFXU.Runtime.UI.Cloister;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B332 (owner bug 1321: "sweeping should not pause when window is unfocused"). Lane B322 let one run of
    /// FFXU's own input, the cutscene skip, go on in an unfocused window through the host's auto-input hold. This lane
    /// gives the other runs the same hold through one helper (<see cref="AutoInputHold"/>): the Sphere Grid's goals, the
    /// cloister skip, auto Tech Copy, the opening's logo skip and a load's way out of the game's menus. The EditMode
    /// tests have no native game: what the game is told is <see cref="GameHost.FocusSentForTest"/>; wiring that cannot
    /// run here is read from the source, as <c>CutsceneSkipAutoInputTests</c> reads <c>Poll</c>'s. The live proof is
    /// <c>--selftest-sphere-grid=upgrade --grid-unfocused</c> and <c>--selftest-cloister=skip --cloister-unfocused</c>.
    /// </summary>
    public sealed class AutoInputRunTests
    {
        private GameObject? _go;
        private readonly List<bool> _told = new();
        private const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic;

        private static readonly Regex HeldLine = new Regex(@"^ffx input: FFXU's own input held by the test run, the window unfocused$");
        private static readonly Regex LetGoLine = new Regex(@"^ffx input: FFXU's own input let go by the test run, the window unfocused$");

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("Auto input run test");
            GameHost.FocusSentForTest = _told.Add;
            GameHost.PlantNoAutoInput = false;
        }

        [TearDown]
        public void TearDown()
        {
            GameHost.FocusSentForTest = null;
            GameHost.PlantNoAutoInput = false;
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        /// <summary>A host whose window has (<paramref name="focused"/>) or does not have the focus, with nothing told yet.</summary>
        private GameHost Host(bool focused)
        {
            var host = _go!.AddComponent<GameHost>();
            host.ForceFocusForTest(focused);
            _told.Clear();
            return host;
        }

        private static string Source(string path) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime", path));

        private static string Between(string text, string from, string to)
        {
            int a = text.IndexOf(from, StringComparison.Ordinal);
            Assert.That(a, Is.GreaterThanOrEqualTo(0), from + " is in the source");
            int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
            Assert.That(b, Is.GreaterThan(a), to + " follows " + from);
            return text.Substring(a, b - a);
        }

        private static int Count(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        private static Snapshot Field()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            return s;
        }

        // ---- the helper: a run's hold follows what its owner asks each tick ----

        [Test]
        public void ARunHoldsTheInputWhileItGoesAndLetsGoWhenItEnds()
        {
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            Assert.That(host.AutoInputHeld, Is.False);
            LogAssert.Expect(LogType.Log, HeldLine);
            run.Sync(host, true); // the tick the run starts
            Assert.That(host.AutoInputHeld, Is.True);
            Assert.That(run.Held, Is.True);
            Assert.That(_told, Is.EqualTo(new[] { true }), "the game is given the focus FFXU's input stands in for");
            Assert.That(host.Focused, Is.False, "the window itself is still unfocused: FFXU's hotkeys stay held back");

            run.Sync(host, true); // a later tick: the run still goes, nothing is told again
            Assert.That(_told.Count, Is.EqualTo(1));

            LogAssert.Expect(LogType.Log, LetGoLine);
            run.Sync(host, false); // the tick the run ends
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(run.Held, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { true, false }), "the game is told the focus the window really has");
            run.Sync(host, false);
            Assert.That(_told.Count, Is.EqualTo(2), "letting go again tells the game nothing");
        }

        [Test]
        public void AFocusedWindowIsToldNothingNewByAHold()
        {
            var host = Host(true);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            run.Sync(host, false);
            Assert.That(_told, Is.EqualTo(new[] { true, true }), "the hold and its release both tell the game what it already has");
            // the two gates are the same with a hold as without one
            Assert.That(GameInput.Gates(true, false, false, false, true), Is.EqualTo(GameInput.Gates(true, false, false, false, false)));
        }

        [Test]
        public void ASecondRunKeepsTheGameToldActiveUntilItEndsToo()
        {
            var host = Host(false);
            var sweep = new AutoInputHold("the sweep");
            var other = new AutoInputHold("another run");
            sweep.Sync(host, true);
            other.Sync(host, true);
            _told.Clear();

            sweep.Sync(host, false); // the cutscene skip's own way, as another owner
            Assert.That(host.AutoInputHeld, Is.True, "one run still sends input");
            Assert.That(_told, Is.Empty, "so the game is told nothing");
            other.Sync(host, false);
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.EqualTo(new[] { false }));
        }

        [Test]
        public void AHostThatDroppedTheHoldIsAskedAgainTheNextTick()
        {
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            // the host failed: it drops every hold itself (lane B322's review)
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input dropped \(the test run\): nothing ticks to let it go$"));
            host.FailForTest("a test's failure");
            LogAssert.Expect(LogType.Error, "ffx: a test's failure");
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(run.Held, Is.True, "the owner has not been told yet");

            _told.Clear();
            run.Sync(host, true); // its next tick still wants the hold
            Assert.That(host.AutoInputHeld, Is.True, "taken again from the host that dropped it");
            Assert.That(_told, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void ARunThatChangesHostIsLetGoByTheOldOne()
        {
            var first = Host(false);
            var second = new GameObject("second host");
            try
            {
                var host2 = second.AddComponent<GameHost>();
                host2.ForceFocusForTest(false);
                var run = new AutoInputHold("the test run");
                run.Sync(first, true);
                _told.Clear();

                run.Sync(host2, true);
                Assert.That(first.AutoInputHeld, Is.False, "the old host is told nothing is held");
                Assert.That(host2.AutoInputHeld, Is.True);
                Assert.That(_told, Is.EqualTo(new[] { false, true }));
                run.Sync(host2, false);
                Assert.That(host2.AutoInputHeld, Is.False);
                Assert.That(_told, Is.EqualTo(new[] { false, true, false }));
            }
            finally { UnityEngine.Object.DestroyImmediate(second); }
        }

        [Test]
        public void OnlyFfxusGateOpensThePlayersKeysStillWait()
        {
            // a run's hold is AutoInputHeld: the host passes it as ffxuInput, and the gates keep the two apart
            var (player, taps) = GameInput.Gates(focused: false, captured: false, pcCaptured: false, holdAll: false, ffxuInput: true);
            Assert.That(taps, Is.True, "the run's taps go");
            Assert.That(player, Is.False, "the player's own keys, mouse and pads still wait for the window");
            var input = new GameInput();
            input.TapUpdates(CutsceneSkip.ConfirmScan, 2);
            Assert.That(input.KeyThisFrame(CutsceneSkip.ConfirmScan, playerDown: player, taps: taps, update: 10, now: 0.001, paused: false), Is.True,
                "the run's queued Confirm goes down at once in an unfocused window");
        }

        [Test]
        public void F12sInputLineNamesWhoHolds()
        {
            var host = Host(false);
            new AutoInputHold("the test run").Sync(host, true);
            Assert.That(host.InputState(), Does.Contain("auto input held by the test run"));
        }

        // ---- the Sphere Grid: every goal of the driver holds from its start to its end ----

        [Test]
        public void ASphereGridGoalHoldsTheInputFromItsStartToItsEnd()
        {
            var host = Host(false);
            var view = new SphereGridView(new UnityEngine.UIElements.VisualElement());
            try
            {
                view.SyncAutoInput(host); // nothing runs
                Assert.That(host.AutoInputHeld, Is.False, "a grid where nothing runs holds nothing");
                _told.Clear();

                Assert.That(view.Driver.StartSwitchCharacter(1), Is.True);
                view.SyncAutoInput(host); // the tick after the driver's
                Assert.That(view.AutoInputHeld, Is.True);
                Assert.That(_told, Is.EqualTo(new[] { true }), "unfocused, the goal's taps may go");
                view.SyncAutoInput(host);
                Assert.That(_told.Count, Is.EqualTo(1));

                view.Driver.Cancel(); // Esc, a click, the player's own key
                view.SyncAutoInput(host);
                Assert.That(view.AutoInputHeld, Is.False, "a cancelled goal lets go");
                Assert.That(_told, Is.EqualTo(new[] { true, false }));

                Assert.That(view.Driver.StartSwitchCharacter(2), Is.True);
                view.SyncAutoInput(host);
                Assert.That(view.AutoInputHeld, Is.True, "the next goal holds again");
            }
            finally { view.Dispose(); }
            Assert.That(host.AutoInputHeld, Is.False, "the view's end lets the hold go");
            Assert.That(_told[_told.Count - 1], Is.False);
        }

        [Test]
        public void TheGridKeepsItsHoldOnEveryWayOut()
        {
            string src = Source("UI/SphereGridView.cs");
            string pump = Between(src, "internal void Pump(GameHost host, Snapshot s, bool blocked, double now)", "private void StepCameraAndVisuals(");
            Assert.That(src, Does.Contain("internal void SyncAutoInput(GameHost host) => _input.Sync(host, _driver.Active);"), "the hold follows the driver");
            Assert.That(Count(pump, "SyncAutoInput(host);"), Is.EqualTo(2), "closed, gone or blocked, and after the driver's tick");
            int tick = pump.IndexOf("_driver.Tick(", StringComparison.Ordinal);
            int after = pump.IndexOf("SyncAutoInput(host);", tick, StringComparison.Ordinal);
            Assert.That(tick, Is.GreaterThanOrEqualTo(0));
            Assert.That(after, Is.GreaterThan(tick), "the tick a goal ends, is cancelled or gives up lets go at once");
            Assert.That(pump, Does.Not.Contain("host.Focused"), "the window's focus is not an input to the grid");
            Assert.That(Count(src, "_input.Release();"), Is.EqualTo(2), "the grid closes under a running goal, and the view's end");
        }

        // ---- the cloister skip: its Confirm goes unfocused too ----

        [Test]
        public void TheCloisterSkipSendsItsConfirmWhateverWindowHasTheFocus()
        {
            // the rule has no window in it: what stops the taps is the game's state, never the focus
            var names = new List<string>();
            foreach (var parameter in typeof(CloisterRules).GetMethod("SendsInput", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetParameters()) names.Add(parameter.Name!);
            Assert.That(names, Is.EqualTo(new[] { "skipActive", "s", "uiBlocked" }));
            var s = Field();
            Assert.That(CloisterRules.SendsInput(true, s, uiBlocked: false), Is.True, "a running skip in the field sends its Confirm");
            Assert.That(CloisterRules.SendsInput(false, s, uiBlocked: false), Is.False, "no skip, no input");
            Assert.That(CloisterRules.SendsInput(true, s, uiBlocked: true), Is.False, "a menu over the view");

            foreach (var (what, set) in new (string, Action<Snapshot>)[]
            {
                ("a battle", x => x.World.Battle = true), ("the game paused", x => x.World.Paused = true),
                ("a map change", x => x.World.MapChange = true), ("a scene loading", x => x.World.SceneLoading = true),
                ("name entry", x => x.Menus.MainMask = CutsceneSkip.NameEntryMask), ("a blocking menu", x => x.Menus.EscMenu = true),
            })
            {
                var stopped = Field();
                set(stopped);
                Assert.That(CloisterRules.SendsInput(true, stopped, uiBlocked: false), Is.False, what);
            }
        }

        [Test]
        public void TheCloisterSkipKeepsItsHoldWhileItSendsConfirmAndLetsGoOtherwise()
        {
            string src = Source("UI/Cloister/CloisterView.cs");
            string tick = Between(src, "internal void Tick(GameHost host, FfxGame game, Snapshot s, bool uiBlocked, double now)", "private bool TickCore(");
            Assert.That(tick, Does.Contain("_input.Sync(host, TickCore(host, game, s, uiBlocked, now));"));
            Assert.That(Count(src, "_input.Sync("), Is.EqualTo(1), "one sync a tick: a hold taken and let go in one tick would tell the game twice");
            string core = Between(src, "private bool TickCore(", "internal void Dispose()");
            Assert.That(core, Does.Contain("bool canConfirm = CloisterRules.SendsInput(skipActive: true, s, uiBlocked);"));
            Assert.That(core, Does.Contain("_confirmer.Tick(s, hidden, _tapConfirm);"), "the same rule that lets the Confirm go holds the input");
            Assert.That(core, Does.Contain("return canConfirm;"));
            Assert.That(Count(core, "return false;"), Is.GreaterThanOrEqualTo(3), "every other tick lets go: unreadable state, a choice, the end");
            Assert.That(src, Does.Not.Contain("host.Focused"), "the window's focus is not an input to the skip");
            Assert.That(Count(src, "_input.Release();"), Is.EqualTo(1), "the view's end");
        }

        // ---- auto Tech Copy: the native core's held Confirm is read unfocused too ----

        [Test]
        public void AutoTechCopySendsInputExactlyWhileTheCoreHoldsConfirm()
        {
            var s = new BlitzState();
            s.Flags |= BlitzState.FlagActive;
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.False, "a match with no window");
            s.TechCopyFlags = 0x01;
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.False, "the window is open, nobody holds Confirm");
            s.TechCopyFlags = 0x03;
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.True, "FFXU holds Confirm");
            s.TechCopyFlags = 0x07;
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.True, "with the setting on too");
            s.TechCopyFlags = 0x05;
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.False, "the hold ended");
            s.TechCopyFlags = 0x03;
            s.Flags &= unchecked((ushort)~BlitzState.FlagActive);
            Assert.That(BlitzAutoTechCopy.SendsInput(s), Is.False, "no match: a record left from the last one sends nothing");
        }

        [Test]
        public void UiKeepsTechCopysHoldWhileTheCoreHoldsConfirm()
        {
            string src = Source("UI/Ui.cs");
            const string sync = "_techCopyInput.Sync(host, FFXU.Runtime.UI.Blitz.BlitzAutoTechCopy.SendsInput(Blitz.State));";
            Assert.That(Count(src, sync), Is.EqualTo(1), "read once per game update, where the match record is");
            int render = src.IndexOf("Blitz.Render(s, game, blitzBlocked);", StringComparison.Ordinal);
            int at = src.IndexOf(sync, StringComparison.Ordinal);
            Assert.That(render, Is.GreaterThanOrEqualTo(0));
            Assert.That(at, Is.GreaterThan(render), "after the record is read");
            Assert.That(at - render, Is.LessThan(600), "in the same per-update block");
        }

        // ---- the opening: the logo's Start taps (Skip intro) ----

        [Test]
        public void TheLogosSkipHoldsOnlyWhileTheLogoIsBeingSkipped()
        {
            Assert.That(FFXU.Runtime.UI.OpeningView.HoldsInputForLogo(true, autoSkipLogo: true), Is.True);
            Assert.That(FFXU.Runtime.UI.OpeningView.HoldsInputForLogo(true, autoSkipLogo: false), Is.False, "the player watches the logo");
            Assert.That(FFXU.Runtime.UI.OpeningView.HoldsInputForLogo(false, autoSkipLogo: true), Is.False, "the logo is gone");
            string src = Source("UI/OpeningView.cs");
            string tick = Between(src, "internal void Tick(GameHost host, FfxGame game, FlashScreens flash, double now)", "bool hideLogoMap = _skipIntro ||");
            Assert.That(tick, Does.Contain("_input.Sync(host, HoldsInputForLogo(onProjectLogo, autoSkipLogo));"));
            Assert.That(tick.IndexOf("HoldsInputForLogo(onProjectLogo, autoSkipLogo);", StringComparison.Ordinal),
                Is.LessThan(tick.IndexOf("host.TapUpdates(0x30, 3);", StringComparison.Ordinal)), "held before the first Start is queued");
            Assert.That(Count(src, "_input.Release();"), Is.EqualTo(3), "revealed, the view's end, and a tick the PC menu kept from running");
        }

        [Test]
        public void TheLogosHoldGoesWhileThePcMenuKeepsItsViewFromTicking()
        {
            // Review of lane B332: the PC menu (Pause.Blocking) keeps the opening's view from ticking. Nothing then sends
            // the logo's Start, so the hold must not wait for the menu to close: the tick the view does not get lets it go,
            // and the view's next tick takes it again if the logo is still being skipped
            string late = Between(Source("UI/Ui.cs"), "private void LateUpdate()", "private void TickPickups(");
            Assert.That(late, Does.Contain("                    _opening.Tick(host, game, Flash, now);\n                }\n                else _opening.NotTicked();"),
                "the tick the menu keeps from running tells the opening's view");
            string opening = Source("UI/OpeningView.cs");
            Assert.That(opening, Does.Contain("internal void NotTicked() => _input.Release();"));
        }

        // ---- a load's way out of the game's menus ----

        [Test]
        public void ALoadsWayOutOfTheMenusHoldsWhileItWaits()
        {
            string pending = Between(Source("Saves/SaveController.cs"), "private void TickPending(FfxGame game)", "private void TellWaiting()");
            Assert.That(pending, Does.Contain("_input.Sync(GameHost.Instance, LoadWaiting && _wait != null);\n            if (!LoadWaiting || _wait is not { } wait) return;"),
                "every tick, before its early return: the tick a load fires, fails or is dropped lets go");
        }

        // ---- no hold left behind: the UI's tick failing, and the switch ----

        [Test]
        public void AUiTickThatFailsTwiceSwitchesTheInputOff()
        {
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is switched off \(the UI's tick failed two ticks running\); it comes back after 60 clean ticks$"));
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input dropped \(the test run\): nothing ticks to let it go$"));
            host.DisableAutoInput();
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(host.AutoInputOff, Is.True);
            Assert.That(_told[_told.Count - 1], Is.False, "the game is told the focus the window really has");
            Assert.That(host.HoldAutoInput(new object(), true), Is.False, "no hold is taken while it is switched off");
        }

        // ---- the review: the switch is for ticks that fail in a row, and it is not for good ----

        [Test]
        public void TheUiTickSwitchesTheInputOffOnlyWhenTicksFailInARow()
        {
            // the UI's tick has no game here: its wiring is read from the source, as the other wiring above is
            string late = Between(Source("UI/Ui.cs"), "private void LateUpdate()", "private void TickPickups(");
            // every tick tells the host it began, before any of its work and before its early returns (a load's
            // StartupPackPending frames are clean ticks): the host counts the clean ticks of the come-back
            int tries = late.IndexOf("            try\n            {\n", StringComparison.Ordinal);
            int began = late.IndexOf("GameHost.Instance?.UiTickBegan();", StringComparison.Ordinal);
            Assert.That(tries, Is.GreaterThanOrEqualTo(0));
            Assert.That(began, Is.GreaterThan(tries), "the UI's tick tells the host it began");
            var before = new List<string>();
            foreach (string line in late.Substring(tries, began - tries).Split('\n'))
                if (!line.TrimStart().StartsWith("//")) before.Add(line.Trim());
            Assert.That(string.Join("\n", before).Trim(), Is.EqualTo("try\n{"), "nothing of the tick runs before that");

            int catches = late.LastIndexOf("catch (Exception e)", StringComparison.Ordinal);
            Assert.That(catches, Is.GreaterThanOrEqualTo(0), "the tick has a catch of its own");
            string caught = late.Substring(catches); // the tick's catch is the last one in it
            Assert.That(caught, Does.Contain("failed.UiTickFailed() && !failed.AutoInputOff"),
                "the switch is the host's count of ticks that failed in a row, while the input is not switched off already");
            Assert.That(Between(caught, "catch (Exception e)", "DisableAutoInput();"), Does.Not.Contain("_reportedFailure"),
                "not the once-only flag the battle's followers share with the tick: one of theirs, then the tick's first, is no pair");
            int rule = caught.IndexOf("failed.UiTickFailed()", StringComparison.Ordinal);
            int logged = caught.IndexOf("Debug.LogException(e);", rule, StringComparison.Ordinal);
            int off = caught.IndexOf("DisableAutoInput();", StringComparison.Ordinal);
            Assert.That(rule, Is.GreaterThanOrEqualTo(0));
            Assert.That(logged, Is.GreaterThan(rule), "the tick that switches the input off is logged, whoever logged an earlier failure");
            Assert.That(off, Is.GreaterThan(logged), "and the switch comes after it, inside the same branch");
            Assert.That(caught, Does.Contain("if (_reportedFailure) return;"), "a failure that stands alone is still logged once, as before");
            Assert.That(Between(caught, "if (_reportedFailure) return;", "\n            }\n"), Does.Not.Contain("DisableAutoInput"),
                "a failure that stands alone switches nothing off");
        }

        [Test]
        public void OnlyUiTicksThatFailInARowSwitchTheInputOff()
        {
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            Assert.That(host.AutoInputOff, Is.False);

            host.UiTickBegan(); // a tick that fails and stands alone (the battle's followers' once-only flag may be set already)
            Assert.That(host.UiTickFailed(), Is.False, "the first failure of a pair");
            Assert.That(host.AutoInputOff, Is.False, "one failed tick switches nothing off");
            Assert.That(host.AutoInputHeld, Is.True, "the run keeps its hold");

            host.UiTickBegan(); // runs clean
            host.UiTickBegan(); // fails
            Assert.That(host.UiTickFailed(), Is.False, "a failure after a clean tick stands alone, a frame or hours later");
            Assert.That(host.AutoInputOff, Is.False, "two failures with a clean tick between switch nothing off");
            Assert.That(host.AutoInputHeld, Is.True);

            // failures every other tick (a race): the views tick on the ticks between, so nothing can be left held
            for (int i = 0; i < 6; i++)
            {
                host.UiTickBegan(); // runs clean
                host.UiTickBegan(); // fails
                Assert.That(host.UiTickFailed(), Is.False, "a clean tick, then a failed one");
            }
            Assert.That(host.AutoInputOff, Is.False, "failures every other tick switch nothing off");
            Assert.That(_told, Is.EqualTo(new[] { true }), "nothing was told to the game");

            host.UiTickBegan(); // runs clean
            host.UiTickBegan(); // fails: the first of a pair
            Assert.That(host.UiTickFailed(), Is.False, "the first of a pair");
            host.UiTickBegan(); // fails too
            Assert.That(host.UiTickFailed(), Is.True, "the tick before it failed and none ran cleanly between");
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is switched off \(the UI's tick failed two ticks running\); it comes back after 60 clean ticks$"));
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input dropped \(the test run\): nothing ticks to let it go$"));
            host.DisableAutoInput();
            Assert.That(host.AutoInputOff, Is.True, "two in a row switch it off");
            Assert.That(host.AutoInputHeld, Is.False);
        }

        [Test]
        public void ASwitchedOffHostComesBackAfterSixtyCleanTicksAndARunTakesItsHoldAgain()
        {
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            host.UiTickBegan(); host.UiTickFailed();
            host.UiTickBegan(); host.UiTickFailed();
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is switched off"));
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input dropped"));
            host.DisableAutoInput();
            _told.Clear();
            run.Sync(host, true); // the run still goes: its hold is refused, and nothing is logged or told
            Assert.That(host.AutoInputHeld, Is.False);
            Assert.That(_told, Is.Empty);

            // the failure goes on: nothing comes back, however many ticks pass
            for (int i = 0; i < GameHost.AutoInputRecoveryTicks + 5; i++)
            {
                host.UiTickBegan(); host.UiTickFailed();
                Assert.That(host.AutoInputOff, Is.True, $"still off while every tick fails ({i})");
            }
            // the tick runs clean from here: back on the sixtieth tick after the last failed one, not before
            for (int i = 1; i < GameHost.AutoInputRecoveryTicks; i++)
            {
                host.UiTickBegan();
                Assert.That(host.AutoInputOff, Is.True, $"{i} clean ticks are not sixty yet");
            }
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is allowed again \(the UI's tick has run clean for its last 60 ticks\)$"));
            host.UiTickBegan();
            Assert.That(host.AutoInputOff, Is.False);

            // a run that still goes takes its hold again on its next tick
            LogAssert.Expect(LogType.Log, HeldLine);
            run.Sync(host, true);
            Assert.That(host.AutoInputHeld, Is.True, "taken again now that it may be");
            Assert.That(_told, Is.EqualTo(new[] { true }), "the game is given the focus FFXU's input stands in for");

            // allowed again is not a new rule: the next pair in a row switches it off again
            host.UiTickBegan(); host.UiTickFailed();
            host.UiTickBegan(); host.UiTickFailed();
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is switched off"));
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input dropped \(the test run\)"));
            host.DisableAutoInput();
            Assert.That(host.AutoInputOff, Is.True);
            Assert.That(host.AutoInputHeld, Is.False);
        }

        [Test]
        public void WhileNothingFailsAHostNeverSwitchesTheInputOff()
        {
            var host = Host(false);
            for (int i = 0; i < GameHost.AutoInputRecoveryTicks * 3; i++) host.UiTickBegan();
            Assert.That(host.AutoInputOff, Is.False, "clean ticks, however many, switch nothing");
            host.EnableAutoInput(); // allowed again when nothing was switched off: nothing happens and nothing is logged
            Assert.That(host.AutoInputOff, Is.False);
            Assert.That(host.HoldAutoInput(new object(), true), Is.True);
        }

        [Test]
        public void F12sInputLineSaysWhenTheInputIsSwitchedOff()
        {
            var host = Host(false);
            Assert.That(host.InputState(), Does.Contain("auto input off,"));
            host.DisableAutoInput();
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx input: FFXU's own input is switched off"));
            Assert.That(host.InputState(), Does.Contain("auto input switched off (the UI's tick failed),"),
                "a bug report's F12 line tells a switched-off host from a sweep that merely stopped");
        }

        // ---- the review: a host that dropped a hold is asked again by the one view that kept an edge of its own ----

        [Test]
        public void TheCutsceneSkipTakesItsHoldAgainAfterTheHostDroppedIt()
        {
            // the skip (lane B322) kept its own edge, a bool: a hold the host dropped while the skip goes on (its tick
            // failed twice running: FFXU's own input is switched off for a while, then allowed again) was never asked
            // for again, and the skip's Confirm taps stopped for good in an unfocused window
            string src = Source("UI/PauseView.cs");
            string sync = Between(src, "private void SyncSkipInput()", "/// <summary>\n        /// Lane B196:");
            Assert.That(sync, Does.Contain("_skipInput.Sync(_host, _skip.Active && _host != null);"),
                "asked each tick through AutoInputHold, which asks again after the host dropped it");
            Assert.That(src, Does.Contain("private readonly AutoInputHold _skipInput = new(\"the cutscene skip\");"));
            Assert.That(src, Does.Not.Contain("HoldAutoInput(_skipOwner"), "no edge of the own kind is left");
            Assert.That(src, Does.Contain("internal bool SkipInputHeld => _skipInput.Held;"), "the live check reads the same hold");
            Assert.That(Count(src, "_skipInput.Release();"), Is.EqualTo(1), "and the view's end lets it go");
            Assert.That(Count(src, "SyncSkipInput();"), Is.EqualTo(3), "the skip's tick, its start and its cancel ask");
        }

        // ---- cost: a hold that stays asks nothing of the frame ----

        [Test]
        public void AHoldThatStaysAllocatesNothingFrameAfterFrame()
        {
            // the brief's "no per-frame allocations": a run asks for its hold once a frame, and while nothing changes the
            // answer is one lookup in the host's set (the counter is the shared one the frame's numbers use)
            if (FFXU.Runtime.Allocation.AllocCounter.TotalBytes() < 0) Assert.Ignore(FFXU.Runtime.Allocation.AllocCounter.NotMeasurable);
            var host = Host(false);
            var run = new AutoInputHold("the test run");
            run.Sync(host, true);
            long heldBytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int i = 0; i < 20000; i++) run.Sync(host, true); // held, and asked to stay so
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            Assert.That(run.Held, Is.True, "still held by the run");
            Assert.That(heldBytes, Is.LessThan(1024), $"20,000 asks of an unchanged hold allocated {heldBytes} B");

            run.Sync(host, false);
            long freeBytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int i = 0; i < 20000; i++) run.Sync(host, false); // not held, and asked to stay so
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            Assert.That(run.Held, Is.False, "still let go");
            Assert.That(freeBytes, Is.LessThan(1024), $"20,000 asks of an unchanged release allocated {freeBytes} B");
        }
    }
}
