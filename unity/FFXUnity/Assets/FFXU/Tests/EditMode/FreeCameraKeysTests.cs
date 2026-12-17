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
            public object? Last;
            private readonly System.Collections.Generic.HashSet<object> _holders = new();
            public bool Paused => _holders.Count > 0;
            public bool HoldPause(object owner, bool on, out bool refused)
            {
                refused = true;
                Last = owner;
                Calls.Add(on);
                return on ? _holders.Add(owner) : _holders.Remove(owner);
            }
        }

        /// <summary>
        /// Review of lane B497: GameHost.HoldPause returns whether the set of owners changed, not whether the game is
        /// held, and says in <c>refused</c> when the game would not change its native pause. Every other holder takes
        /// such a hold back at once; Free must do the same from Enter and from Toggle, and not claim it (the toast
        /// would say "paused" of a game that runs).
        /// </summary>
        [Test]
        public void ARefusedHoldIsTakenBackAndNotClaimed()
        {
            var host = new RefusingHost();
            var pause = new FreeCamPause();
            pause.Enter(host, battleFree: false);
            Assert.That(host.Calls, Is.EqualTo(new[] { true, false }), "Enter: the refused hold is taken back at once");
            Assert.That(pause.Holding, Is.False, "Enter claims no hold the game refused");
            Assert.That(host.Paused, Is.False, "nothing of Free's is left among the owners");
            Assert.That(pause.Asks, Is.EqualTo(1), "one ask: the take-back is the game's answer, not another ask");
            Assert.That(host.Last, Is.InstanceOf<FFXU.Runtime.PauseHolds.Owner>(), "the owner is named, for F12's line and a bug report");
            Assert.That(((FFXU.Runtime.PauseHolds.Owner)host.Last!).Name, Is.EqualTo("the free camera"));

            Assert.That(pause.Toggle(host), Is.False, "P: the game would not hold, so it is not held");
            Assert.That(pause.Holding, Is.False, "Toggle claims no hold the game refused");
            Assert.That(host.Calls, Is.EqualTo(new[] { true, false, true, false }), "P's refused hold is taken back too");
            Assert.That(host.Paused, Is.False);
            pause.Leave(host);
            Assert.That(host.Calls.Count, Is.EqualTo(4), "nothing held: leaving asks nothing");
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
            var prefs = UserSettings.Current;
            CameraModes.ForcedBattleFree = null;
            prefs.BattleCameras = false; prefs.BattleFreeCamera = true;
            Assert.That(CameraModes.BattleFreeAvailable, Is.EqualTo(BattleCameraBar.Forced == true), "the bar is the way back");
            prefs.BattleCameras = true; prefs.BattleFreeCamera = false;
            Assert.That(CameraModes.BattleFreeAvailable, Is.False);
            prefs.BattleFreeCamera = true;
            Assert.That(CameraModes.BattleFreeAvailable, Is.EqualTo(BattleCameraBar.Forced != false));
            CameraModes.ForcedBattleFree = false;
            Assert.That(CameraModes.BattleFreeAvailable, Is.False, "--battle-free-camera=off wins over the saved setting");
            Assert.That(prefs.WithOverrides(a => a == "battle-free-camera" ? "off" : null!, _ => false).BattleFreeCamera, Is.False);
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
}
