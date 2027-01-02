// FFXU (lane B497, free-cam-keys): F toggles the free camera (the field) and its controls (a battle); P holds the game in Free.
#nullable enable
using System;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class FreeCameraKeysTests
    {
        [SetUp]
        public void DefaultBindings()
        {
            var prefs = UserSettings.Current;
            prefs.Keys = Array.Empty<int>();
            prefs.PadButtons = Array.Empty<int>();
            prefs.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
            FfxuKeys.Changed();
            CameraModes.ResetForTest();
        }

        [TearDown]
        public void Reset() => CameraModes.ResetForTest();

        // ---- the keys ----

        [Test]
        public void FTogglesTheFreeCameraAndPPausesItByDefault()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FreeCamera), Is.EqualTo(Key.F));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.PauseGame), Is.EqualTo(Key.P));
            Assert.That(FfxuKeys.Info(FfxuAction.FreeCamera).Rebindable && FfxuKeys.Info(FfxuAction.PauseGame).Rebindable, Is.True);
            Assert.That(FfxuKeys.Info(FfxuAction.FreeCamera).Withheld, Is.True, "F never reaches the game");
            Assert.That(FfxuKeys.Info(FfxuAction.PauseGame).Scope, Is.EqualTo(FfxuScope.Free), "P counts only in Free");
            Assert.That(FfxuKeys.Info(FfxuAction.FreeCamera).Id, Is.EqualTo("free-camera"));
            Assert.That(FfxuKeys.Info(FfxuAction.PauseGame).Id, Is.EqualTo("pause-game"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FreeCamera, Key.F), Is.Null, "F is no game action's");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.PauseGame, Key.P), Is.Null, "P is no other FFXU key's");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.PauseGame, Key.W), Does.Contain("FFXU"), "W moves the free camera");
        }

        // ---- F: the field's free camera, as the operations menu's row ----

        [Test]
        public void FTogglesAskedTheSameAsTheOperationsRow()
        {
            var modes = FrameCall.Bare<CameraModes>();
            modes.StepMode(1);
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Free), "the row's next mode from Game is Free");
            string rowSaid = OperationRows.Said;
            modes.StepMode(-1);
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Game));

            modes.ToggleFree();
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Free), "F from Game");
            Assert.That(OperationRows.Said, Is.EqualTo(rowSaid), "the key says what the row says (one path)");
            modes.ToggleFree();
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Game), "F again: back to Game");

            modes.Ask(CameraMode.Third);
            modes.ToggleFree();
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Free), "F from Third person");
            modes.ToggleFree();
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Third), "F again: back to the mode it came from");

            modes.Ask(CameraMode.First);
            modes.StepMode(-1); // the row from First to Third
            modes.StepMode(-1); // and from Third to Free
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Free));
            modes.ToggleFree();
            Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Third), "the mode asked just before Free, whoever asked it");
        }

        [Test]
        public void TheToggleTargetIsFreeOrTheModeBeforeIt()
        {
            Assert.That(CameraModes.FreeToggleTarget(CameraMode.Game, CameraMode.Game), Is.EqualTo(CameraMode.Free));
            Assert.That(CameraModes.FreeToggleTarget(CameraMode.First, CameraMode.Game), Is.EqualTo(CameraMode.Free));
            Assert.That(CameraModes.FreeToggleTarget(CameraMode.Free, CameraMode.Third), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraModes.FreeToggleTarget(CameraMode.Free, CameraMode.Free), Is.EqualTo(CameraMode.Game), "never Free to Free");
        }

        [Test]
        public void TheFreeHelpLineNamesTheKeysAsBound()
        {
            var modes = FrameCall.Bare<CameraModes>();
            modes.ToggleFree();
            Assert.That(OperationRows.Said, Does.Contain("(F on and off)").And.Contain("F pauses the game in the field (not in a battle)")
                .And.Contain("P pauses and resumes"));
            modes.ToggleFree();
            Assert.That(FfxuKeys.Bind(UserSettings.Current, FfxuAction.PauseGame, Key.K, out var conflict), Is.True, conflict);
            modes.ToggleFree();
            Assert.That(OperationRows.Said, Does.Contain("K pauses and resumes"));
        }

        // ---- P, the hold and the toast ----

        [Test]
        public void PCountsOnlyInFreeInTheFieldOrABattle()
        {
            Assert.That(CameraModes.PauseKeyCounts(CameraMode.Free), Is.True, "the field's Free and a battle's free camera");
            foreach (var mode in new[] { CameraMode.Game, CameraMode.Third, CameraMode.First })
                Assert.That(CameraModes.PauseKeyCounts(mode), Is.False, mode.ToString());
        }

        /// <summary>Lane B520 item 2: while Free is drawn the pause key is withheld from the game in the field and in
        /// a battle (with its controls on or off), so a press never reaches both; elsewhere it is the game's.</summary>
        [Test]
        public void ThePauseKeyIsWithheldOnlyWhileFreeIsDrawn()
        {
            Assert.That(CameraModes.WithholdsPauseKey(CameraMode.Free), Is.True, "Free drawn: P is FFXU's alone");
            foreach (var mode in new[] { CameraMode.Game, CameraMode.Third, CameraMode.First })
                Assert.That(CameraModes.WithholdsPauseKey(mode), Is.False, mode.ToString());
            Assert.That(FfxuKeys.Withheld(Key.P), Is.False, "P is not withheld outright: outside Free it belongs to the game");
        }

        /// <summary>The owner's rule (2026-12-17): F pauses in the field, as P would; in a battle it doesn't.</summary>
        [Test]
        public void FPausesInTheFieldButNotInABattle()
        {
            Assert.That(CameraModes.EnterHolds(battleFree: false), Is.True, "field: paused right after F");
            Assert.That(CameraModes.EnterHolds(battleFree: true), Is.False, "battle: still running after F");
        }

        /// <summary>Records every hold the free camera asks of the game, as GameHost.HoldPause would count it.</summary>
        private sealed class RecordingHost : IFreeCamPauseHost
        {
            public readonly System.Collections.Generic.List<bool> Calls = new();
            public bool HoldAll { get; set; }
            public void BlockHeldInput() { }
            private readonly System.Collections.Generic.HashSet<object> _holders = new();
            public bool Paused => _holders.Count > 0;
            public bool HoldPause(object owner, bool on, out bool refused)
            {
                refused = false;
                Calls.Add(on);
                return on ? _holders.Add(owner) : _holders.Remove(owner);
            }
        }

        /// <summary>The game is not running (FfxGame.SetPaused fails then): every ask is refused, as GameHost.HoldPause
        /// reports it, and the owner is still added to or removed from the set.</summary>
        private sealed class RefusingHost : IFreeCamPauseHost
        {
            public readonly System.Collections.Generic.List<bool> Calls = new();
            public bool HoldAll { get; set; }
            public void BlockHeldInput() { }
            public object? Last;
            private readonly System.Collections.Generic.HashSet<object> _holders = new();
            public bool Paused => _holders.Count > 0;
            public bool HoldPause(object owner, bool on, out bool refused)
            {
                refused = true;
                Last = owner;
                Calls.Add(on);
                bool changed = on ? _holders.Add(owner) : _holders.Remove(owner);
                // lane B520 item 1: the host takes a refused hold back itself, inside the one call
                if (on && refused) _holders.Remove(owner);
                return changed;
            }
        }

        /// <summary>
        /// Review of lane B497, lane B520 item 1: GameHost.HoldPause takes a refused hold back itself, so Free asks
        /// once and claims nothing when the game would not pause (the RefusingHost plays the whole host, take-back
        /// included, as PauseHoldTakeBackGuardTests guards in the real code). The toast would otherwise say
        /// "paused" of a game that runs.
        /// </summary>
        [Test]
        public void ARefusedHoldIsTakenBackAndNotClaimed()
        {
            var host = new RefusingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: false);
            Assert.That(host.Calls, Is.EqualTo(new[] { true }), "Enter: one ask (the host takes a refused hold back itself)");
            Assert.That(pause.Holding, Is.False, "Enter claims no hold the game refused");
            Assert.That(host.Paused, Is.False, "nothing of Free's is left among the owners");
            Assert.That(pause.Asks, Is.EqualTo(1), "one ask: the take-back is the game's answer, not another ask");
            Assert.That(host.Last, Is.InstanceOf<FFXU.Runtime.PauseHolds.Owner>(), "the owner is named, for F12's line and a bug report");
            Assert.That(((FFXU.Runtime.PauseHolds.Owner)host.Last!).Name, Is.EqualTo("the free camera"));

            Assert.That(pause.Toggle(host), Is.False, "P: the game would not hold, so it is not held");
            Assert.That(pause.Holding, Is.False, "Toggle claims no hold the game refused");
            Assert.That(host.Calls, Is.EqualTo(new[] { true, true }), "P: one ask, taken back by the host");
            Assert.That(host.Paused, Is.False);
            pause.Leave(host);
            Assert.That(host.Calls.Count, Is.EqualTo(2), "nothing held: leaving asks nothing");
        }

        [Test]
        public void FieldFOnThenFOffHoldsThenLetsGo()
        {
            var host = new RecordingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: false);
            Assert.That(host.Paused && pause.Holding, Is.True, "field: paused right after F");
            pause.Leave(host);
            Assert.That(host.Paused || pause.Holding, Is.False, "F off lets the game go");
            Assert.That(host.Calls, Is.EqualTo(new[] { true, false }), "one hold, one release");
        }

        [Test]
        public void FieldFOnPFOffStaysRunningAndReleasesOnce()
        {
            var host = new RecordingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: false);
            Assert.That(pause.Toggle(host), Is.False, "P lets the game run");
            Assert.That(host.Paused, Is.False, "running after P");
            pause.Leave(host);
            Assert.That(host.Paused, Is.False, "F off leaves it running");
            Assert.That(host.Calls, Is.EqualTo(new[] { true, false }), "F off asked nothing more of the game");
        }

        [Test]
        public void BattleFOnFOffNeverHoldsTheGame()
        {
            var host = new RecordingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: true);
            Assert.That(host.Paused || pause.Holding, Is.False, "battle: not paused after F");
            pause.Leave(host);
            Assert.That(host.Calls, Is.Empty, "HoldPause is never called in a battle without P");
        }

        [Test]
        public void BattlePPausesAndFOffLetsThatGo()
        {
            var host = new RecordingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: true);
            Assert.That(pause.Toggle(host), Is.True, "P pauses the battle");
            Assert.That(host.Paused, Is.True);
            pause.Leave(host);
            Assert.That(host.Paused, Is.False, "F off lets P's pause go");
            Assert.That(host.Calls, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void AnotherOwnersHoldOutlivesFOff()
        {
            var host = new RecordingHost();
            var esc = new object();
            host.HoldPause(esc, true, out _);
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: false);
            pause.Leave(host);
            Assert.That(host.Paused, Is.True, "the other owner's hold is not let go by F off");
        }

        [Test]
        public void ThePausedToastShowsOnlyWhileFreeHoldsTheGame()
        {
            Assert.That(CameraModes.ToastFor(CameraMode.Free, false, false, holding: true), Is.EqualTo(CameraModes.ToastPaused));
            Assert.That(CameraModes.ToastFor(CameraMode.Free, false, false, holding: false), Is.EqualTo(CameraModes.ToastNone), "P let it run");
            Assert.That(CameraModes.ToastFor(CameraMode.Game, false, false, holding: true), Is.EqualTo(CameraModes.ToastNone), "Free left");
            Assert.That(CameraModes.ToastFor(CameraMode.Third, false, false, holding: false), Is.EqualTo(CameraModes.ToastNone));
            Assert.That(CameraModes.ToastFor(CameraMode.Free, true, true, holding: true), Is.EqualTo(CameraModes.ToastPaused),
                "a battle P paused: the paused toast comes first");
            Assert.That(CameraModes.ToastFor(CameraMode.Free, true, false, holding: true), Is.EqualTo(CameraModes.ToastPaused));
        }

        [Test]
        public void FreeKeepsTheInputFromTheGameWhetherHeldOrNot()
        {
            Assert.That(CameraModes.HoldsInput(CameraMode.Free, false, false), Is.True, "the field's Free: P doesn't give the game the keys");
            Assert.That(CameraModes.HoldsInput(CameraMode.Game, false, false), Is.False);
            Assert.That(CameraModes.HoldsInput(CameraMode.Third, false, false), Is.False);
        }

        // ---- the battle's free camera ----

        [Test]
        public void FInABattleTurnsTheControlsOnAndOffAndTheCameraStays()
        {
            var s = CameraModes.BattleFreeStep(false, false, option: true, inBattle: true, battleOver: false, fPressed: true);
            Assert.That(s, Is.EqualTo((true, true)), "F: the camera is the player's, its controls on");
            s = CameraModes.BattleFreeStep(s.Free, s.Control, true, true, false, false);
            Assert.That(s, Is.EqualTo((true, true)), "nothing pressed: as it was");
            s = CameraModes.BattleFreeStep(s.Free, s.Control, true, true, false, true);
            Assert.That(s, Is.EqualTo((true, false)), "F again: the controls off, the camera stays where it was left");
            s = CameraModes.BattleFreeStep(s.Free, s.Control, true, true, false, true);
            Assert.That(s, Is.EqualTo((true, true)), "F again: the controls back on, from where it stayed");
        }

        [Test]
        public void TheBattlesEndAGameOverOrLeavingDropTheFreeCamera()
        {
            Assert.That(CameraModes.BattleFreeStep(true, true, true, inBattle: true, battleOver: true, fPressed: false), Is.EqualTo((false, false)),
                "the results (or a game over)");
            Assert.That(CameraModes.BattleFreeStep(true, false, true, inBattle: false, battleOver: false, fPressed: false), Is.EqualTo((false, false)),
                "the battle left");
            Assert.That(CameraModes.BattleFreeStep(true, true, option: false, inBattle: true, battleOver: false, fPressed: false), Is.EqualTo((false, false)),
                "the option switched off");
            Assert.That(CameraModes.BattleFreeStep(false, false, option: false, inBattle: true, battleOver: false, fPressed: true), Is.EqualTo((false, false)),
                "option off: F does nothing");
            Assert.That(CameraModes.BattleFreeStep(false, false, true, inBattle: true, battleOver: true, fPressed: true), Is.EqualTo((false, false)),
                "F on the results does nothing");
        }

        [Test]
        public void TheBattlesInputIsWithheldOnlyWhileItsControlsAreOn()
        {
            Assert.That(CameraModes.HoldsInput(CameraMode.Free, battleFree: true, battleControl: true), Is.True);
            Assert.That(CameraModes.HoldsInput(CameraMode.Free, battleFree: true, battleControl: false), Is.False, "controls off: the menus work");
            Assert.That(CameraModes.ToastFor(CameraMode.Free, true, true, false), Is.EqualTo(CameraModes.ToastBattleControl));
            Assert.That(CameraModes.ToastFor(CameraMode.Free, true, false, false), Is.EqualTo(CameraModes.ToastNone), "no toast with the controls off");
        }

        [Test]
        public void TheBattleFreeCameraNeedsTheBattleCameraControls()
        {
            // Lane B528: the separate "Battle free camera" setting is gone; F in battle needs only the battle
            // camera controls. The --battle-free-camera command line still forces it off/on for a run, and a
            // saved file's old BattleFreeCamera field is simply unread.
            var prefs = UserSettings.Current;
            CameraModes.ForcedBattleFree = null;
            prefs.BattleCameras = false;
            Assert.That(CameraModes.BattleFreeAvailable, Is.EqualTo(BattleCameraBar.Forced == true), "the bar is the way back");
            prefs.BattleCameras = true;
            Assert.That(CameraModes.BattleFreeAvailable, Is.EqualTo(BattleCameraBar.Forced != false),
                "with the controls on, F works without any separate setting");
            CameraModes.ForcedBattleFree = false;
            Assert.That(CameraModes.BattleFreeAvailable, Is.False, "--battle-free-camera=off wins for the run");
        }

        /// <summary>Lane B528 item 2: the refusal toast's text, and that the wiring shows it only on a refused F.</summary>
        [Test]
        public void ARefusedFInBattleNamesTheSettingToTurnOn()
        {
            Assert.That(CameraModes.RefusalText(),
                Is.EqualTo("Free camera in battle needs Settings \u203a Game \u203a Battle camera controls"));
        }

        /// <summary>Lane B528 item 2: F pressed with the battle camera controls off: refused, told once, nothing held.</summary>
        [Test]
        public void FWithTheControlsOffIsRefusedAndTold()
        {
            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = false;
            CameraModes.ForcedBattleFree = null;
            try
            {
                CameraNotice.ResetForTest();
                modes.StepBattleFreeForTest(host, BattleSnapshot(), fPressed: true);
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "nothing was taken");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "the game's camera stays");
                Assert.That(host.HoldAll, Is.False, "the input was not taken");
                Assert.That(CameraNotice.Shown, Does.Contain("Battle camera controls"), "the refusal names the setting: " + CameraNotice.Shown);
                CameraNotice.ResetForTest();
                modes.StepBattleFreeForTest(host, BattleSnapshot(), fPressed: false);
                Assert.That(CameraNotice.Shown, Is.Empty, "no F, no toast");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; CameraNotice.ResetForTest(); Unwire(); }
        }

        /// <summary>
        /// Review of lane B528: no refusal of F in a battle is silent. The controls on but the run started with
        /// <c>--battle-free-camera=off</c>: refused, and the toast says that, not the setting (which is on).
        /// </summary>
        [Test]
        public void FForcedOffForTheRunIsRefusedAndTold()
        {
            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = true;
            CameraModes.ForcedBattleFree = false;
            try
            {
                Assert.That(CameraModes.BattleFreeAvailable, Is.False, "the command line wins for the run");
                CameraNotice.ResetForTest();
                modes.StepBattleFreeForTest(host, BattleSnapshot(), fPressed: true);
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "nothing was taken");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "the game's camera stays");
                Assert.That(host.HoldAll, Is.False, "the input was not taken");
                Assert.That(CameraNotice.Shown, Does.Contain("--battle-free-camera=off"),
                    "the refusal says the run was started with it off: '" + CameraNotice.Shown + "'");
                Assert.That(CameraNotice.Shown, Does.Not.Contain("Battle camera controls"),
                    "the controls are on: their setting is not what refuses");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; CameraNotice.ResetForTest(); Unwire(); }
        }

        /// <summary>Lane B528 item 3: the bar's Free button toggles exactly as F does, through the same seam.</summary>
        [Test]
        public void TheBarsFreeButtonTogglesAsFDoes()
        {
            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = true;
            CameraModes.ForcedBattleFree = null;
            try
            {
                var s = BattleSnapshot();
                modes.ToggleBattleFreeForTest(host, s);
                Assert.That(modes.BattleFree && modes.BattleControl && modes.Drawn == CameraMode.Free && host.HoldAll, Is.True,
                    "the button: controls on, Free drawn, input the camera's");
                Assert.That(host.Paused || modes.HoldsPause, Is.False, "the button never pauses the battle, as F does not");
                modes.ToggleBattleFreeForTest(host, s);
                Assert.That(modes.BattleFree && !modes.BattleControl && modes.Drawn == CameraMode.Free && !host.HoldAll, Is.True,
                    "again: the controls off, the camera stays, the menus back");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; Unwire(); }
        }

        /// <summary>
        /// Review of lane B528: the bar's Free button is F, not a copy of F's battle step. Where F is the field's
        /// toggle (a Free asked in the field and still drawn when the game runs into a battle), the button is too:
        /// it leaves Free, as F does, and never turns the battle's free camera on under it.
        /// </summary>
        [Test]
        public void TheBarsFreeButtonIsFWhereAFieldFreeIsDrawnInABattle()
        {
            // the one rule both use: outside a battle, and in a battle while Free is asked, the key is the field's
            Assert.That(CameraModes.FreeKeyIsTheFields(battle: false, CameraMode.Game), Is.True, "the field: always");
            Assert.That(CameraModes.FreeKeyIsTheFields(battle: false, CameraMode.Free), Is.True);
            Assert.That(CameraModes.FreeKeyIsTheFields(battle: true, CameraMode.Free), Is.True, "a field's Free drawn in a battle: F leaves it");
            foreach (var asked in new[] { CameraMode.Game, CameraMode.Third, CameraMode.First })
                Assert.That(CameraModes.FreeKeyIsTheFields(battle: true, asked), Is.False, asked.ToString() + ": the battle's step");

            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = true;
            CameraModes.ForcedBattleFree = null;
            try
            {
                // the field's Free, holding the game, as a random encounter finds it
                modes.Ask(CameraMode.Free);
                modes.LeaveForTest(host, CameraMode.Free);
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Free));
                Assert.That(modes.HoldsPause && host.Paused && host.HoldAll, Is.True, "field Free: held, input held");

                modes.ToggleBattleFreeForTest(host, BattleSnapshot());
                Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Game), "the button leaves Free, as F does");
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "and turns nothing of the battle's free camera on");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "the battle's camera is drawn again");
                Assert.That(host.HoldAll, Is.False, "the input is the battle's again");
                Assert.That(modes.HoldsPause || host.Paused, Is.False, "Free's own hold is let go: the battle runs on");
                Assert.That(CameraNotice.Shown, Is.Empty, "nothing was refused");

                // and where F is the battle's step (no Free asked), the button is too: controls on, no hold
                modes.ToggleBattleFreeForTest(host, BattleSnapshot());
                Assert.That(modes.BattleFree && modes.BattleControl && modes.Drawn == CameraMode.Free, Is.True, "the battle's free camera, controls on");
                Assert.That(host.Paused || modes.HoldsPause, Is.False, "never a hold");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; CameraNotice.ResetForTest(); Unwire(); }
        }

        /// <summary>
        /// Lane B547 (review of lane B528, follow-up 4): a Free asked in the field and still drawn when the game runs
        /// into a battle leaves the camera the player's, so the bar says what it says for the battle's own free camera:
        /// its indicator "Camera · free", Free lit, Auto not lit. A camera of the battle's picked (Auto, the arrows,
        /// the step key) gives it back, as F does.
        /// </summary>
        [Test]
        public void TheBarSaysFreeForAFieldFreeDrawnInABattleAndItsPickGivesItBack()
        {
            // the one rule the indicator, the Free button and the Auto button read
            Assert.That(CameraModes.BattleCameraIsThePlayers(battleFree: true, CameraMode.Game), Is.True, "the battle's free camera");
            Assert.That(CameraModes.BattleCameraIsThePlayers(battleFree: false, CameraMode.Free), Is.True, "the field's Free, drawn in a battle");
            foreach (var asked in new[] { CameraMode.Game, CameraMode.Third, CameraMode.First })
                Assert.That(CameraModes.BattleCameraIsThePlayers(battleFree: false, asked), Is.False, asked.ToString() + ": the game's camera");
            Assert.That(BattleCameraBar.AutoOn(CameraModes.BattleCameraIsThePlayers(false, CameraMode.Free), BattleCameraBar.Auto), Is.False,
                "the field's Free drawn in a battle is not Auto either");

            var (modes, host) = WiredModes();
            // the bar's state reads the static Instance, which Awake sets in the game: a bare test object has no Awake,
            // so it is pointed at this one (as the bar census does) and cleared after
            var instance = typeof(CameraModes).GetProperty(nameof(CameraModes.Instance),
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            try
            {
                instance.SetValue(null, modes);
                // the field's Free, as a random encounter finds it
                modes.Ask(CameraMode.Free);
                modes.LeaveForTest(host, CameraMode.Free);
                Assert.That(modes.BattleFree, Is.False, "not the battle's free camera");
                Assert.That(CameraModes.BattleFreeNow, Is.True, "and still the battle's camera is the player's");

                // the bar's pick (what Step asks for): the field's Free is left, as F leaves it
                CameraModes.DropBattleFree();
                Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Game), "Free is left: the mode asked before it");
                Assert.That(CameraModes.BattleFreeNow, Is.False);
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "nothing of the battle's free camera is on");

                // with no Free asked and nothing of the battle's on, a pick changes nothing
                CameraModes.DropBattleFree();
                Assert.That(CameraModes.Asked, Is.EqualTo(CameraMode.Game));
                Assert.That(CameraModes.BattleFreeNow, Is.False);
            }
            finally { instance.SetValue(null, null); Unwire(); }
        }

        // ---- the toast's text and cost ----

        [Test]
        public void TheToastsNameTheKeysAsBound()
        {
            var toast = new FreeCamToast(new VisualElement());
            toast.Tick(CameraModes.ToastNone);
            Assert.That(toast.Text, Is.Empty);
            toast.Tick(CameraModes.ToastPaused);
            Assert.That(toast.Key, Is.EqualTo("P"));
            Assert.That(toast.Text, Is.EqualTo("Game paused: P lets it run on"));
            toast.Tick(CameraModes.ToastBattleControl);
            Assert.That(toast.Key, Is.EqualTo("F"));
            Assert.That(toast.Text, Is.EqualTo("Battle free camera controls on: F to turn off"));

            Assert.That(FfxuKeys.Bind(UserSettings.Current, FfxuAction.FreeCamera, Key.G, out var conflict), Is.True, conflict);
            Assert.That(FfxuKeys.Bind(UserSettings.Current, FfxuAction.PauseGame, Key.K, out conflict), Is.True, conflict);
            toast.Tick(CameraModes.ToastBattleControl);
            Assert.That(toast.Key, Is.EqualTo("G"), "a rebind shows at once");
            Assert.That(toast.Text, Does.Contain("G to turn off"));
            toast.Tick(CameraModes.ToastPaused);
            Assert.That(toast.Text, Is.EqualTo("Game paused: K lets it run on"));
            toast.Tick(CameraModes.ToastNone);
            Assert.That(toast.Shown, Is.EqualTo(CameraModes.ToastNone));
        }

        [Test]
        public void AFrameWithTheToastUpAllocatesNothing()
        {
            var toast = new FreeCamToast(new VisualElement());
            toast.Tick(CameraModes.ToastPaused);
            Assert.That(FrameCall.BytesOf(() => toast.Tick(CameraModes.ToastPaused)), Is.Zero, "steady frames with the toast up");
            toast.Tick(CameraModes.ToastNone);
            Assert.That(FrameCall.BytesOf(() => toast.Tick(CameraModes.ToastNone)), Is.Zero, "steady frames with it hidden");
            Assert.That(FrameCall.BytesOf(() =>
            {
                toast.Tick(CameraModes.ToastPaused);
                toast.Tick(CameraModes.ToastBattleControl);
                toast.Tick(CameraModes.ToastNone);
            }), Is.Zero, "showing, switching and hiding it");
        }

        [Test]
        public void TheBarSaysFreeWhileTheBattlesCameraIsThePlayers()
        {
            Assert.That(BattleCameraBar.FreeIndicator, Is.EqualTo("Camera · free"));
            Assert.That(BattleCameraBar.FreeName, Does.Contain("Auto"));
            Assert.That(CameraModes.BattleFreeNow, Is.False, "no camera modes: nothing is free");
            Assert.That(CameraModes.BattleInputTaken, Is.False);
        }

        /// <summary>Review of lane B497: with the pick on Auto the bar lit its Auto button while the camera was the
        /// player's ("Camera · free"): free is not Auto.</summary>
        [Test]
        public void TheBarsAutoIsNotLitWhileTheCameraIsFree()
        {
            Assert.That(BattleCameraBar.AutoOn(free: true, pick: BattleCameraBar.Auto), Is.False, "'Camera · free' is not Auto");
            Assert.That(BattleCameraBar.AutoOn(free: false, pick: BattleCameraBar.Auto), Is.True, "Auto picked: lit");
            Assert.That(BattleCameraBar.AutoOn(free: false, pick: 0), Is.False, "a camera picked: Auto not lit");
        }

        /// <summary>
        /// Review of lane B497: while the free camera holds the player's input (GameInput.HoldAll), FFXU's own helpers
        /// that scan the keys before the poll must stand down, or a key pressed for the camera navigates the battle's
        /// list through FFXU's own taps (the favourites-first Weapon/Armor list, lane B391) or is logged as a held-back
        /// Confirm (the gil entry, lane B374). They take the host's "input blocked", which did not look at a held input.
        /// </summary>
        // ---- lane B520 item 5: the wiring (StepBattleFree and Leave) behind a seam ----

        /// <summary>
        /// Lane B520 item 5: the battle wiring behind a seam, as <see cref="IFreeCamPauseHost"/> is for the hold.
        /// Records the input hold and the held-input block the cameras ask for, and plays the game's part of the
        /// hold through <see cref="PauseHolds"/> as <c>GameHost.HoldPause</c> applies it (a refused answer leaves
        /// the owner counted until the take-back the host now does itself).
        /// </summary>
        private sealed class WiringHost : IFreeCamPauseHost
        {
            public readonly PauseHolds Holds = new PauseHolds();
            public bool Refuse;
            public bool HoldAll { get; set; }
            public int Blocks;
            public bool PausedNative;
            public bool Paused => Holds.Count > 0;
            public void BlockHeldInput() => Blocks++;

            public bool HoldPause(object owner, bool on, out bool refused)
            {
                bool changed = Holds.Set(owner, on, out bool flip);
                refused = false;
                if (flip)
                {
                    if (Refuse) { refused = true; }
                    else PausedNative = on;
                }
                // lane B520 item 1: the host takes a refused hold back itself, in this one place
                if (on && refused) Holds.Set(owner, false, out _);
                return changed;
            }
        }

        private static FFXU.Api.Snapshot BattleSnapshot(bool battleEnd = false)
        {
            var s = new FFXU.Api.Snapshot();
            s.World.Battle = true;
            if (battleEnd) s.Menus.BattleEnd.Open = true;
            return s;
        }

        /// <summary>
        /// The seams the wiring test drives: F in a battle (the battle's keys taken, the game running), P (the
        /// battle paused, the input still held), the battle's end and a game over (both dropped, the input given
        /// back, Free's own hold let go) and leaving Free in the field (the hold let go, the input given back).
        /// The seams end in the transition Update itself makes (CameraModes.Draw), so what is checked is the
        /// game's: the camera drawn, the hold and the input together. A bare component has no constructor-run
        /// fields, so the pause and the wiring host are set here; the room colliders are a plain object whose Clear
        /// is safe unbuilt, and SeeThroughFade.Off only clears a shader global.
        /// </summary>
        private static (CameraModes Modes, WiringHost Host) WiredModes()
        {
            var modes = FrameCall.Bare<CameraModes>();
            var host = new WiringHost();
            FrameCall.Set(modes, "_pause", new FreeCamPause());
            FrameCall.Set(modes, "_room", new RoomColliders());
            FrameCall.Set(modes, "_host", host);
            FrameCall.Set(modes, "_hidden", new System.Collections.Generic.List<UnityEngine.Renderer>());
            FrameCall.Set(modes, "_scan", new System.Collections.Generic.List<UnityEngine.Renderer>());
            FrameCall.Set(modes, "<Suspended>k__BackingField", ""); // Enter lengths it; a bare instance has none
            return (modes, host);
        }

        /// <summary>The seams ask for the pause key to be withheld while Free is drawn (GameInput's static ask): no ask
        /// is left standing for the next test.</summary>
        private static void Unwire() => GameInput.ClearPauseKeyWithholdForTest();

        [Test]
        public void FBattleAndItsEndDriveTheInputHoldAndThePauseTogether()
        {
            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = true; // the battle camera controls (the bar is the way back)
            CameraModes.ForcedBattleFree = true;
            try
            {
                var s = BattleSnapshot();
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "before F: the game's camera");
                modes.StepBattleFreeForTest(host, s, fPressed: true); // F: the battle's camera is the player's, controls on
                Assert.That(modes.BattleFree && modes.BattleControl, Is.True, "F: free with its controls on");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Free), "F: Free is drawn, as the frame's transition draws it");
                Assert.That(host.HoldAll, Is.True, "F: the battle's input is the camera's (GameInput.HoldAll)");
                Assert.That(host.Paused || modes.HoldsPause, Is.False, "F in a battle never pauses it");

                modes.PressPauseForTest(host); // P: the battle held, the input still the camera's
                Assert.That(modes.HoldsPause && host.Paused, Is.True, "P pauses the battle");
                Assert.That(host.HoldAll, Is.True, "P keeps the input held");

                modes.StepBattleFreeForTest(host, s, fPressed: true); // F again: the controls off, the camera stays drawn
                Assert.That(modes.BattleFree && !modes.BattleControl, Is.True, "F again: the camera stays, its controls off");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Free), "F again: the camera stays drawn");
                Assert.That(host.HoldAll, Is.False, "the controls off give the battle its menus back");
                Assert.That(host.Blocks, Is.EqualTo(1), "what was still held stays from the battle until let go");
                Assert.That(modes.HoldsPause && host.Paused, Is.True, "the controls off do not let P's pause go");

                modes.StepBattleFreeForTest(host, BattleSnapshot(battleEnd: true), fPressed: false); // the results
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "the battle's end drops the free camera");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "the battle's end draws the game's camera again");
                Assert.That(host.HoldAll, Is.False, "the input is back with the game");
                Assert.That(modes.HoldsPause || host.Paused, Is.False, "the battle's end lets Free's own hold go");
                Assert.That(host.Blocks, Is.EqualTo(2), "the battle's end keeps what was still held from the battle until let go, as leaving Free does");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; Unwire(); }
        }

        [Test]
        public void AGameOverDropsTheBattlesFreeCameraAndLeavingFreeLetsGo()
        {
            var (modes, host) = WiredModes();
            UserSettings.Current.BattleCameras = true; // the battle camera controls (the bar is the way back)
            CameraModes.ForcedBattleFree = true;
            try
            {
                var s = BattleSnapshot();
                modes.StepBattleFreeForTest(host, s, fPressed: true);
                Assert.That(modes.BattleFree && modes.BattleControl && host.HoldAll, Is.True, "F: controls on, input held");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Free), "F: Free is drawn");
                modes.StepBattleFreeForTest(host, s, fPressed: false, gameOver: true); // a game over, not the results
                Assert.That(modes.BattleFree || modes.BattleControl, Is.False, "a game over drops the free camera");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "a game over draws the game's camera again");
                Assert.That(host.HoldAll, Is.False, "the input is back with the game");
                Assert.That(host.Blocks, Is.EqualTo(1), "a game over keeps what was still held from the battle until let go");

                // the field's Free: entering holds the game, leaving lets go of only its own hold
                modes.LeaveForTest(host, CameraMode.Free); // enters Free (was Game): held, input held
                Assert.That(modes.HoldsPause && host.Paused && host.HoldAll, Is.True, "field Free: held, input held");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Free), "field Free: Free is drawn");
                modes.LeaveForTest(host, CameraMode.Game); // leaving Free
                Assert.That(modes.HoldsPause || host.Paused, Is.False, "leaving Free lets its hold go");
                Assert.That(host.HoldAll, Is.False, "leaving Free gives the input back");
                Assert.That(modes.Drawn, Is.EqualTo(CameraMode.Game), "leaving Free: the game's camera is drawn");
                Assert.That(host.Blocks, Is.EqualTo(2), "leaving Free blocks what was still held until let go (once for the battle drop, once here)");
            }
            finally { CameraModes.ForcedBattleFree = null; UserSettings.Current.BattleCameras = false; Unwire(); }
        }

        // ---- review of lane B520 (item 2): the pause key's withhold through the real GameInput.Poll ----

        private const int ScanPause = 0x19; // Key.P, the pause key as bound by default

        /// <summary>
        /// Review of lane B520 (item 2): the pause key through the real <see cref="GameInput.Poll"/>, a frame at a time,
        /// with Free drawn from the first frame on when <paramref name="asked"/> (the cameras' Update asks after each
        /// Poll, as in the game). Returns how many presses of P reached the game by the end of: the frame P went down;
        /// the next frame (held); the frame it was let go; and a second press.
        /// </summary>
        private int[] PausePressesThroughPoll(bool asked)
        {
            var prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var keyboard = InputSystem.AddDevice<Keyboard>("FreeCamPauseKeyKb");
            keyboard.MakeCurrent();
            var game = new FFXU.Interop.FfxGame(false); // no native game: the poll routes the keys and counts the presses
            var input = new GameInput();
            try
            {
                GameInput.HoldAll = false;
                GameInput.OwnModeDrawn = false;
                GameInput.OwnModeKeys = false;
                GameInput.Turn = GameInput.TurnIdentity;
                GameInput.ResetBindings();
                Array.Clear(GameInput.PressesSent, 0, GameInput.PressesSent.Length);
                GameInput.ClearPauseKeyWithholdForTest();
                long update = 100;
                void Frame(KeyboardState? keys)
                {
                    if (keys is { } state) InputSystem.QueueStateEvent(keyboard, state);
                    InputSystem.Update();
                    input.Poll(game, focused: true, captured: false, update: update++);
                    // the cameras' Update, after Poll: Free is drawn, so the pause key is FFXU's alone
                    if (asked) GameInput.WithholdPauseKeyNow();
                }
                var sent = new int[4];
                Frame(null); // Free is drawn
                Frame(new KeyboardState(Key.P)); // P goes down
                sent[0] = GameInput.PressesSent[ScanPause];
                Assert.That(input.SentKeyForTest(ScanPause), Is.EqualTo(sent[0] == 1), "the press frame's own state");
                Frame(new KeyboardState(Key.P)); // held
                sent[1] = GameInput.PressesSent[ScanPause];
                Frame(new KeyboardState()); // let go
                sent[2] = GameInput.PressesSent[ScanPause];
                Frame(new KeyboardState(Key.P)); // pressed again
                sent[3] = GameInput.PressesSent[ScanPause];
                return sent;
            }
            finally
            {
                input.ReleaseHeld(game);
                input.Dispose();
                game.Dispose();
                if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = prevBg;
                GameInput.ClearPauseKeyWithholdForTest();
                GameInput.HoldAll = false;
            }
        }

        /// <summary>
        /// Review of lane B520 (item 2): the lane's own caveat had it that the game is blocked "only from the next
        /// frame", so P's press frame would reach it. It does not: the ask stands from the frame before (it is made
        /// every frame Free is drawn) and the next Poll takes it up before its key loop, so P pressed on that frame is
        /// kept on its own press frame and a held P stays kept until let go. Only P pressed in the very frame Free is
        /// first drawn has no ask yet.
        /// </summary>
        [Test]
        public void WhileFreeIsDrawnAPausePressNeverReachesTheGameNotEvenItsPressFrame() =>
            Assert.That(PausePressesThroughPoll(asked: true), Is.EqualTo(new[] { 0, 0, 0, 0 }),
                "press frame, held, let go, pressed again: nothing of P reaches the game while Free is drawn");

        /// <summary>The control for the test above: with no ask (Free not drawn) the same presses all reach the game,
        /// so the zeros above are the withhold's doing and not a poll that never sends P.</summary>
        [Test]
        public void OutsideFreeThePauseKeyIsTheGames() =>
            Assert.That(PausePressesThroughPoll(asked: false), Is.EqualTo(new[] { 1, 1, 1, 2 }),
                "press frame, held, let go, pressed again: two presses reach the game");

        [Test]
        public void HeldInputBlocksTheHelpersThatReadTheKeys()
        {
            Assert.That(GameInput.NavigationBlocked(true, false, 0, false, false, false, holdAll: true), Is.True,
                "the free camera has the keys (the field's Free, or a battle's free camera with its controls on)");
            Assert.That(GameInput.NavigationBlocked(true, false, 0, false, false, false, holdAll: false), Is.False,
                "nothing blocks and nobody holds the keys: the player's keys are live");
            // what blocked before still blocks
            Assert.That(GameInput.NavigationBlocked(false, false, 0, false, false, false, false), Is.True, "the window unfocused");
            Assert.That(GameInput.NavigationBlocked(true, true, 0, false, false, false, false), Is.True, "a start-up load");
            Assert.That(GameInput.NavigationBlocked(true, false, 1, false, false, false, false), Is.True, "a capturing view");
            Assert.That(GameInput.NavigationBlocked(true, false, 0, true, false, false, false), Is.True, "the PC menu");
            Assert.That(GameInput.NavigationBlocked(true, false, 0, false, true, false, false), Is.True, "the room map");
            Assert.That(GameInput.NavigationBlocked(true, false, 0, false, false, true, false), Is.True, "the state overlay");
            // the poll keeps that same input from the game, so none of it is the player's navigation
            Assert.That(GameInput.Gates(focused: true, captured: false, pcCaptured: false, holdAll: true, ffxuInput: false).Player, Is.False);
        }
    }

    /// <summary>UBC-1 and UBC-3: a refused pause is said, and an Overdrive window gets the battle's keys back.</summary>
    public sealed class CameraModesOverdriveTests
    {
        private sealed class WiringHost : IFreeCamPauseHost
        {
            public readonly PauseHolds Holds = new PauseHolds();
            public bool Refuse;
            public bool HoldAll { get; set; }
            public int Blocks;
            public void BlockHeldInput() => Blocks++;

            public bool HoldPause(object owner, bool on, out bool refused)
            {
                bool changed = Holds.Set(owner, on, out bool flip);
                refused = flip && Refuse;
                if (on && refused) Holds.Set(owner, false, out _);
                return changed;
            }
        }

        private static (CameraModes Modes, WiringHost Host) Wired()
        {
            var modes = FrameCall.Bare<CameraModes>();
            var host = new WiringHost();
            FrameCall.Set(modes, "_pause", new FreeCamPause());
            FrameCall.Set(modes, "_room", new RoomColliders());
            FrameCall.Set(modes, "_host", host);
            FrameCall.Set(modes, "_hidden", new System.Collections.Generic.List<UnityEngine.Renderer>());
            FrameCall.Set(modes, "_scan", new System.Collections.Generic.List<UnityEngine.Renderer>());
            FrameCall.Set(modes, "<Suspended>k__BackingField", "");
            return (modes, host);
        }

        private static FFXU.Api.Snapshot Battle()
        {
            var s = new FFXU.Api.Snapshot();
            s.World.Battle = true;
            return s;
        }

        [Test]
        public void ARefusedPauseIsShownNotOnlyLogged()
        {
            CameraNotice.ResetForTest();
            try
            {
                Assert.That(CameraModes.PauseRefusalNotice("Not during a shared multiplayer battle."),
                    Is.EqualTo("Not during a shared multiplayer battle."));
                Assert.That(CameraModes.PauseRefusalNotice(null), Is.EqualTo("The game would not pause."));
                Assert.That(CameraModes.PauseRefusalNotice(""), Is.EqualTo("The game would not pause."));
                CameraModes.NotePauseRefusal(false, "Not during a shared multiplayer battle.");
                Assert.That(CameraNotice.Shown, Is.EqualTo(""), "a pause the game took shows nothing");
                CameraModes.NotePauseRefusal(true, "Not during a shared multiplayer battle.");
                Assert.That(CameraNotice.Shown, Is.EqualTo("Not during a shared multiplayer battle."));

                var (modes, host) = Wired();
                UserSettings.Current.BattleCameras = true;
                CameraModes.ForcedBattleFree = true;
                modes.StepBattleFreeForTest(host, Battle(), fPressed: true);
                host.Refuse = true;
                modes.PressPauseForTest(host);
                Assert.That(modes.HoldsPause, Is.False, "a refused pause is not held");
                Assert.That(CameraNotice.Shown, Is.EqualTo("The game would not pause."));
            }
            finally
            {
                CameraModes.ForcedBattleFree = null;
                UserSettings.Current.BattleCameras = false;
                CameraNotice.ResetForTest();
                GameInput.ClearPauseKeyWithholdForTest();
            }
        }

        [Test]
        public void AnOverdriveWindowGetsTheKeysBackAndClosingItRestoresThem()
        {
            Assert.That(CameraModes.OverdriveTakesKeys(windowOpen: true, showing: false), Is.True);
            Assert.That(CameraModes.OverdriveTakesKeys(false, true), Is.True);
            Assert.That(CameraModes.OverdriveTakesKeys(false, false), Is.False);
            Assert.That(CameraModes.EffectiveBattleControl(control: true, overdriveOpen: true), Is.False);
            Assert.That(CameraModes.EffectiveBattleControl(true, false), Is.True);
            Assert.That(CameraModes.EffectiveBattleControl(false, false), Is.False);

            CameraNotice.ResetForTest();
            var (modes, host) = Wired();
            UserSettings.Current.BattleCameras = true;
            CameraModes.ForcedBattleFree = true;
            try
            {
                modes.StepBattleFreeForTest(host, Battle(), fPressed: true);
                Assert.That(modes.BattleFree && modes.BattleControl && host.HoldAll, Is.True, "F: the camera holds the keys");
                int blocks = host.Blocks;
                modes.ApplyOverdriveYieldForTest(true);
                Assert.That(host.HoldAll, Is.False, "the window has the keys");
                Assert.That(modes.BattleControl, Is.True, "the player's choice is kept");
                Assert.That(host.Blocks, Is.EqualTo(blocks + 1), "a key still held for the camera stays until let go");
                Assert.That(CameraNotice.Shown, Is.EqualTo("Overdrive has the keys; the free camera waits."));

                modes.ApplyOverdriveYieldForTest(true);
                Assert.That(host.Blocks, Is.EqualTo(blocks + 1), "a window that stays open does not block again");
                Assert.That(host.HoldAll, Is.False);

                modes.ApplyOverdriveYieldForTest(false);
                Assert.That(host.HoldAll, Is.True, "the camera has the keys again");
                Assert.That(modes.BattleControl, Is.True);
                Assert.That(host.Blocks, Is.EqualTo(blocks + 2), "a key still held for the window stays until let go");
            }
            finally
            {
                CameraModes.ForcedBattleFree = null;
                UserSettings.Current.BattleCameras = false;
                CameraNotice.ResetForTest();
                GameInput.ClearPauseKeyWithholdForTest();
            }
        }
    }
}
