using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class CutsceneSkipTests
    {
        private static Snapshot CutsceneSnapshot(uint update = 100, ushort map = 17, bool playerControl = false) => new()
        {
            Update = update,
            World = new World { Map = map, PlayerControl = playerControl },
        };

        private static Message PlainDialog(byte window = 0, ushort state = 2, byte mode = CutsceneSkip.WaitingModeBit) => new()
        {
            Window = window,
            State = state,
            Mode = mode,
            Choice = -1,
            Text = new byte[] { 0x50, 0x51 },
        };

        private static Message ChoiceDialog(byte window = 0, ushort state = 2, byte mode = 0x02, short choice = 0, ushort flags = 0x0200) => new()
        {
            Window = window,
            State = state,
            Mode = mode,
            Choice = choice,
            Flags = flags,
            Text = new byte[] { 0x50, 0x51 },
        };

        [Test]
        public void ChordSkipsPlayingMovieWithoutStartingFastForward()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            int movieSkips = 0;
            var result = skip.OnChord(
                CutsceneSnapshot(),
                movieActive: true,
                skipMovie: () => { movieSkips++; return true; },
                uiBlocked: false,
                currentSpeed: speed,
                setSpeed: v => speed = v);

            Assert.That(result, Is.EqualTo(CutsceneSkip.TriggerResult.SkippedMovie));
            Assert.That(movieSkips, Is.EqualTo(1));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
        }

        [Test]
        public void ChordRefusedMovieDoesNotStartFastForward()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            var result = skip.OnChord(
                CutsceneSnapshot(),
                movieActive: true,
                skipMovie: () => false,
                uiBlocked: false,
                currentSpeed: speed,
                setSpeed: v => speed = v);

            Assert.That(result, Is.EqualTo(CutsceneSkip.TriggerResult.Ignored));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));
        }

        /// <summary>Lane B318 (speed-16x): the skip keeps its own top speed, x8, now that the speed list goes to x16. Its taps
        /// and holds are counted in game updates and were tried at x8; x12 and x16 have not been shown to work in cutscenes.</summary>
        [Test]
        public void TheSkipSpeedStaysAtEightWhateverTheSpeedListsTopIs()
        {
            Assert.That(CutsceneSkip.SkipSpeed, Is.EqualTo(8.0));
            Assert.That(UserSettings.Speeds, Does.Contain(CutsceneSkip.SkipSpeed), "a speed the game takes");
            Assert.That(UserSettings.MaxSpeed, Is.GreaterThan(CutsceneSkip.SkipSpeed), "the list has faster speeds, which the skip leaves alone");
        }

        [Test]
        public void InEngineCutsceneRequiresTwoWaitingSnapshotsHoldsOneUpdateAndRestoresSpeed()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            int taps = 0;
            int lastHoldUpdates = 0;
            int clears = 0;

            var start = skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => clears++);
            Assert.That(start, Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skip.Active, Is.True);
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));

            // Plain waiting dialogue must be seen in 2 distinct snapshots in a row before tapping, with a 1-update hold.
            var talking = CutsceneSnapshot(100);
            talking.Messages.Add(PlainDialog());
            Assert.That(skip.Tick(talking, false, false, true, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(taps, Is.Zero, "first snapshot of waiting window must not tap yet");

            // Same snapshot update repeated does not count as a second snapshot.
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "duplicate snapshot update must not satisfy 2-snapshot gate");

            talking.Update = 101;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(lastHoldUpdates, Is.EqualTo(1), "confirm tap must hold for 1 update");

            // TapGapUpdates paces subsequent taps even after 2 snapshots.
            talking.Update = 104;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            talking.Update = 105;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "must wait TapGapUpdates between taps");

            talking.Update = 109;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2));

            // Unfocused window does not queue confirm taps.
            talking.Update = 120;
            skip.Tick(talking, false, false, focused: false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            talking.Update = 121;
            skip.Tick(talking, false, false, focused: false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2), "must not queue confirm taps while unfocused");

            // Brief control blip (< ControlHoldUpdates) does not stop skipping.
            Assert.That(skip.Tick(CutsceneSnapshot(122, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Active, Is.True);
            Assert.That(skip.Tick(CutsceneSnapshot(125, playerControl: false), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            // Sustained control (>= ControlHoldUpdates) stops fast-forward and restores player speed.
            Assert.That(skip.Tick(CutsceneSnapshot(130, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Tick(CutsceneSnapshot(144, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            var stop = skip.Tick(CutsceneSnapshot(145, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
            Assert.That(clears, Is.GreaterThan(0));
        }

        [Test]
        public void NonWaitingOrOpeningPlainMessagesAreNotTapped()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            int taps = 0;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            // State == 1 (opening) with Mode 0x10 must not be tapped.
            var opening = WithMessage(CutsceneSnapshot(101), PlainDialog(state: 1, mode: CutsceneSkip.WaitingModeBit));
            skip.Tick(opening, false, false, true, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            opening.Update = 102;
            skip.Tick(opening, false, false, true, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "state 1 opening message must not be tapped");

            // State == 2 without Mode 0x10 (auto-closing / non-waiting line) must not be tapped.
            var nonWaiting = WithMessage(CutsceneSnapshot(103), PlainDialog(state: 2, mode: 0x00));
            skip.Tick(nonWaiting, false, false, true, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            nonWaiting.Update = 104;
            skip.Tick(nonWaiting, false, false, true, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "plain message without Mode 0x10 waiting bit must not be tapped");
        }

        [Test]
        public void ControlDuringMapChangeDoesNotEndSkip()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            for (uint u = 101; u <= 130; u++)
            {
                var snap = new Snapshot
                {
                    Update = u,
                    World = new World { Map = 17, PlayerControl = true, MapChange = true },
                };
                var reason = skip.Tick(snap, false, false, true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
                Assert.That(reason, Is.EqualTo(CutsceneSkip.StopReason.None));
                Assert.That(skip.Active, Is.True);
            }
        }

        [Test]
        public void NeverSkipsChoicesNameEntryMenusBattlePausedTitleOrBootLogo()
        {
            var cases = new (string Name, Snapshot Snap, CutsceneSkip.StopReason Expected)[]
            {
                ("choice mode bit", WithMessage(CutsceneSnapshot(), ChoiceDialog(mode: 0x02, choice: -1, flags: 0)), CutsceneSkip.StopReason.Choice),
                ("selection mode bit", WithMessage(CutsceneSnapshot(), ChoiceDialog(mode: 0x20, choice: -1, flags: 0)), CutsceneSkip.StopReason.Choice),
                ("choice cursor", WithMessage(CutsceneSnapshot(), ChoiceDialog(mode: 0, choice: 0, flags: 0)), CutsceneSkip.StopReason.Choice),
                ("choice option count", WithMessage(CutsceneSnapshot(), ChoiceDialog(mode: 0, choice: -1, flags: 0x0200)), CutsceneSkip.StopReason.Choice),
                ("opening choice", WithMessage(CutsceneSnapshot(), ChoiceDialog(state: 1)), CutsceneSkip.StopReason.Choice),
                ("name entry", WithMenu(CutsceneSnapshot(), mainMask: CutsceneSkip.NameEntryMask), CutsceneSkip.StopReason.NameEntry),
                ("field menu", WithMenu(CutsceneSnapshot(), mainMask: 0x2), CutsceneSkip.StopReason.Menu),
                ("esc menu", WithMenu(CutsceneSnapshot(), escMenu: true), CutsceneSkip.StopReason.Menu),
                ("save screen", WithMenu(CutsceneSnapshot(), saveState: 2), CutsceneSkip.StopReason.Menu),
                ("sphere grid", WithSphereGrid(CutsceneSnapshot()), CutsceneSkip.StopReason.Menu),
                ("battle", new Snapshot { Update = 100, World = new World { Map = 17, Battle = true } }, CutsceneSkip.StopReason.Battle),
                ("paused", new Snapshot { Update = 100, World = new World { Map = 17, Paused = true } }, CutsceneSkip.StopReason.Paused),
                ("title", CutsceneSnapshot(map: PcMenuRouting.TitleMap), CutsceneSkip.StopReason.Title),
                ("boot logo", CutsceneSnapshot(map: OpeningView.ProjectLogoMap), CutsceneSkip.StopReason.Title),
                ("blitzball", CutsceneSnapshot(map: CutsceneSkip.BlitzMatchMap), CutsceneSkip.StopReason.Blitzball),
            };

            foreach (var c in cases)
            {
                var startCheck = new CutsceneSkip();
                double speed = 2.0;
                Assert.That(startCheck.OnChord(c.Snap, false, null, false, speed, v => speed = v),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"{c.Name}: must not start");
                Assert.That(speed, Is.EqualTo(2.0), $"{c.Name}: speed untouched");

                var active = new CutsceneSkip();
                int taps = 0;
                Assert.That(active.OnChord(CutsceneSnapshot(), false, null, false, 2.0, v => speed = v),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                var stop = active.Tick(c.Snap, false, false, true, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
                Assert.That(stop, Is.EqualTo(c.Expected), $"{c.Name}: must stop with {c.Expected}");
                Assert.That(active.Active, Is.False, $"{c.Name}: inactive after stop");
                Assert.That(speed, Is.EqualTo(2.0), $"{c.Name}: restored speed");
                Assert.That(taps, Is.Zero, $"{c.Name}: must never tap confirm");
            }
        }

        [Test]
        public void StaleBattleWindowOnFieldDoesNotBlockSkipOrMenus()
        {
            // B301: FFX leaves BTL_WINDOW_OPEN (Menus.BattleWindow) non-zero after leaving a battle.
            // Outside battle (World.Battle == false) it is stale residue and must not block cutscene skip or cloister offers.
            var fieldAfterBattle = WithMenu(CutsceneSnapshot(), battleWindow: 1);
            Assert.That(CutsceneSkip.HasBlockingMenu(fieldAfterBattle), Is.False, "stale BattleWindow on field");
            Assert.That(CutsceneSkip.CanStartInEngine(fieldAfterBattle, false, false), Is.True, "can skip cutscene after battle");

            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(fieldAfterBattle, false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skip.Tick(WithMenu(CutsceneSnapshot(101), battleWindow: 1), false, false, true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            // Inside an actual battle (World.Battle == true), BattleWindow is live and blocks both HasBlockingMenu and CutsceneSkip.
            var liveBattle = WithMenu(new Snapshot { Update = 102, World = new World { Map = 17, Battle = true } }, battleWindow: 1);
            Assert.That(CutsceneSkip.HasBlockingMenu(liveBattle), Is.True, "live BattleWindow during battle");
            Assert.That(skip.Tick(liveBattle, false, false, true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Battle));
        }

        [Test]
        public void UiBlockedStopsActiveSkipWithUiReason()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            var stop = skip.Tick(CutsceneSnapshot(101), movieActive: false, uiBlocked: true, focused: true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Ui));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
        }

        [Test]
        public void SecondChordOrCancelStopsImmediatelyAndRespectsManualSpeedOverride()
        {
            var skip = new CutsceneSkip();
            double speed = 0.5;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));

            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Cancelled));
            Assert.That(skip.Active, Is.False);
            Assert.That(skip.LastStop, Is.EqualTo(CutsceneSkip.StopReason.UserCancel));
            Assert.That(speed, Is.EqualTo(0.5));

            // If the dev panel changed speed away from SkipSpeed while skipping, stopping must not overwrite it.
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            speed = 2.0;
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: speed), Is.True);
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(2.0));
        }

        [Test]
        public void AHandPickedTopSpeedStaysWhenTheSkipEnds()
        {
            // The operations menu's Speed row, a mod or the developer panel chose the top speed while the skip ran.
            // It is the skip's own value, so a value compare alone could not tell them apart.
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            skip.NoteHandSpeed();
            var control = CutsceneSnapshot(130, playerControl: true);
            skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 144;
            skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 145;
            Assert.That(skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed), "the hand-picked speed stays");

            // A cancel (Esc, the chord, the host going away) leaves it too.
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            skip.NoteHandSpeed();
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: CutsceneSkip.SkipSpeed), Is.True);
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed), "the hand-picked speed stays");

            // The note was for those skips: the next one restores as before.
            speed = 2.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: CutsceneSkip.SkipSpeed), Is.True);
            Assert.That(speed, Is.EqualTo(2.0), "a skip without a hand-picked speed restores the player's");
        }

        [Test]
        public void AnUnfocusedWindowHoldsTheSkipAndTheFocusTakesItBack()
        {
            var skip = new CutsceneSkip();
            double speed = 2.0;
            int taps = 0;
            var talking = WithMessage(CutsceneSnapshot(100), PlainDialog());
            Assert.That(skip.OnChord(talking, false, null, false, speed, v => speed = v, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));
            Assert.That(skip.Held, Is.False);

            // Focus lost: nothing reaches the game then, so the skip must not run its speed blind. It waits at the
            // player's speed.
            talking.Update = 101;
            Assert.That(skip.Tick(talking, false, false, false, 0, v => speed = v, (_, _) => taps++, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Active, Is.True);
            Assert.That(skip.Held, Is.True);
            Assert.That(speed, Is.EqualTo(2.0), "unfocused, the player's speed stands in");
            talking.Update = 102;
            skip.Tick(talking, false, false, false, 0, v => speed = v, (_, _) => taps++, _ => { }, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "must not queue confirm taps while unfocused");
            Assert.That(speed, Is.EqualTo(2.0), "the speed is set when the focus changes, not every tick");

            // Focus back: the skip's speed and its taps return.
            talking.Update = 103;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => { }, currentSpeed: speed);
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));
            Assert.That(skip.Held, Is.False);
            talking.Update = 104;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => { }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the waiting dialogue is tapped again once the window is focused");

            // The end still gives the player their speed.
            var control = CutsceneSnapshot(130, playerControl: true);
            skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 144;
            skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 145;
            Assert.That(skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(speed, Is.EqualTo(2.0));
        }

        [Test]
        public void ASkipThatEndsWhileUnfocusedLeavesThePlayersSpeed()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            var control = CutsceneSnapshot(110, playerControl: true);
            skip.Tick(control, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            Assert.That(speed, Is.EqualTo(1.5));
            control.Update = 120;
            skip.Tick(control, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 125;
            Assert.That(skip.Tick(control, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(skip.Active, Is.False);
            Assert.That(skip.Held, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
        }

        [Test]
        public void AHandPickedSpeedStaysThroughTheHoldAndBack()
        {
            // Picked while focused, then the window loses focus.
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            skip.NoteHandSpeed();
            speed = 4.0;
            var talking = WithMessage(CutsceneSnapshot(101), PlainDialog());
            skip.Tick(talking, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            Assert.That(skip.Held, Is.True);
            Assert.That(speed, Is.EqualTo(4.0), "unfocused, a hand-picked speed is left alone");
            talking.Update = 102;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            Assert.That(speed, Is.EqualTo(4.0), "focused again, a hand-picked speed is left alone");

            // Picked during the hold (a mod's request while the player is in another window).
            var picked = new CutsceneSkip();
            speed = 1.0;
            Assert.That(picked.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            talking.Update = 103;
            picked.Tick(talking, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            Assert.That(speed, Is.EqualTo(1.0));
            picked.NoteHandSpeed();
            speed = 4.0;
            talking.Update = 104;
            picked.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            Assert.That(speed, Is.EqualTo(4.0), "the focus returning must not override the hand-picked speed");
            Assert.That(picked.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: speed), Is.True);
            Assert.That(speed, Is.EqualTo(4.0), "nor the skip's end");
        }

        [Test]
        public void AnUnfocusedTutorialSkipDoesNotStall()
        {
            // Unfocused nothing taps, so the state cannot change: the stall clock waits for the focus.
            var skip = new CutsceneSkip();
            double speed = 1.0, now = 0;
            var snap = TutorialGridSnapshot(100);
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => { }, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            now = CutsceneSkip.StallSeconds * 3;
            Assert.That(skip.Tick(snap, false, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Active, Is.True);
            now += CutsceneSkip.StallSeconds - 0.1;
            Assert.That(skip.Tick(snap, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            now += 0.1;
            Assert.That(skip.Tick(snap, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                Is.EqualTo(CutsceneSkip.StopReason.Stalled));
            Assert.That(speed, Is.EqualTo(1.0));
        }

        [Test]
        public void HiddenPickupWindowIsNotTappedAndClosingChoiceDoesNotBlockStart()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            int taps = 0;

            var closingChoice = WithMessage(CutsceneSnapshot(), ChoiceDialog(state: 3));
            Assert.That(skip.OnChord(closingChoice, false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started), "already-closing choice must not block starting skip");

            var hiddenMsg = WithMessage(CutsceneSnapshot(110), PlainDialog(window: 1, state: 2));
            skip.Tick(hiddenMsg, false, false, true, hiddenMessages: 1u << 1, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            hiddenMsg.Update = 111;
            skip.Tick(hiddenMsg, false, false, true, hiddenMessages: 1u << 1, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "hidden pickup toast window must not be tapped");
        }

        [Test]
        public void MovieMidCutsceneIsSkippedSeamlesslyOrStopsWithoutCallback()
        {
            // Without skipMovie callback: stops with Movie.
            var stopSkip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(stopSkip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            var stop = stopSkip.Tick(CutsceneSnapshot(110), movieActive: true, uiBlocked: false, focused: true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Movie));
            Assert.That(stopSkip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));

            // With skipMovie callback: skips the movie once playback starts and keeps fast-forwarding.
            var seamless = new CutsceneSkip();
            int movieSkips = 0;
            bool playing = false;
            Assert.That(seamless.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(seamless.Tick(CutsceneSnapshot(110), movieActive: true, false, true, 0, v => speed = v, (_, _) => { },
                skipMovie: () => { if (!playing) return false; movieSkips++; return true; }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(movieSkips, Is.Zero);
            playing = true;
            Assert.That(seamless.Tick(CutsceneSnapshot(111), movieActive: true, false, true, 0, v => speed = v, (_, _) => { },
                skipMovie: () => { movieSkips++; return true; }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(movieSkips, Is.EqualTo(1));
            // Subsequent frames while movie closes must not re-call Skip or stop fast-forward.
            Assert.That(seamless.Tick(CutsceneSnapshot(112), movieActive: true, false, true, 0, v => speed = v, (_, _) => { },
                skipMovie: () => { movieSkips++; return false; }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(movieSkips, Is.EqualTo(1));
            Assert.That(seamless.Active, Is.True);
        }

        [Test]
        public void SteadyStateTickAllocatesNothing()
        {
            var skip = new CutsceneSkip();
            var snap = WithMessage(CutsceneSnapshot(100), PlainDialog());
            Action<double> setSpeed = _ => { };
            Action<int, int> tapConfirm = (_, _) => { };
            Action<int> clearTap = _ => { };
            Func<bool> skipMovie = () => false;
            Assert.That(skip.OnChord(snap, false, null, false, 1.0, setSpeed, clearTap),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            Action tick = () =>
            {
                snap.Update++;
                skip.Tick(snap, false, false, true, 0, setSpeed, tapConfirm, clearTap, skipMovie, CutsceneSkip.SkipSpeed);
            };
            tick();
            Assert.That(Allocations.Least(tick), Is.EqualTo(0));
        }

        [Test]
        public void NormalSphereGridStillRefusesAndStopsMenu()
        {
            var normal = WithMenu(CutsceneSnapshot(), mainMask: CutsceneSkip.GridMenuMask);
            normal.SphereGrid.Open = true;

            var start = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(start.OnChord(normal, false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), "a normal field-menu grid must still refuse the chord");

            var active = new CutsceneSkip();
            Assert.That(active.OnChord(CutsceneSnapshot(), false, null, false, 2.0, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(active.Tick(normal, false, false, true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Menu));
            Assert.That(active.Active, Is.False);
            Assert.That(speed, Is.EqualTo(2.0));
        }

        [Test]
        public void TutorialGridCanStartBeforeAndDuringTheGrid()
        {
            var before = WithMessage(CutsceneSnapshot(100), PlainDialog());
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(before, false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started), "the tutorial's first waiting line starts the skip");

            foreach (var snap in new[] { TutorialGridSnapshot(101), TutorialControllerSnapshot(102) })
            {
                var s = new CutsceneSkip();
                speed = 1.0;
                Assert.That(s.OnChord(snap, false, null, false, speed, v => speed = v),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started), "tutorial menu state must be allowed");
                Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));
            }
        }

        [Test]
        public void TutorialMessagesTapConfirmWithObservedSnapshotPacing()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            int taps = 0, clears = 0, lastScan = 0, lastHold = 0;
            var snap = TutorialGridSnapshot(100);
            snap.Messages.Add(PlainDialog(mode: 0));
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => clears++),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "first snapshot of the tutorial message must not tap");

            snap.Update = 101;
            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(lastScan, Is.EqualTo(CutsceneSkip.ConfirmScan));
            Assert.That(lastHold, Is.EqualTo(CutsceneSkip.TutorialTapHoldUpdates));

            snap.Update = 124;
            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the observed tutorial gap is 24 game updates");
            snap.Update = 125;
            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2));
        }

        [Test]
        public void TutorialGridWithoutAMessageStillTapsTheGamesOwnConfirm()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            int taps = 0, lastScan = 0, lastHold = 0;
            var snap = TutorialGridSnapshot(100);
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the tutorial's panel/confirmation states take a player's Confirm even without a message");
            Assert.That(lastScan, Is.EqualTo(CutsceneSkip.ConfirmScan));
            Assert.That(lastHold, Is.EqualTo(CutsceneSkip.TutorialTapHoldUpdates));

            snap.Update = 123;
            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the tutorial confirmation uses the observed 24-update cadence");
            snap.Update = 124;
            skip.Tick(snap, false, false, true, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2));
        }

        [Test]
        public void TutorialChoiceNameEntryAndOtherMenusStopWithoutTaps()
        {
            var choice = WithMessage(TutorialGridSnapshot(), ChoiceDialog());
            var name = TutorialGridSnapshot();
            name.Menus.MainMask |= CutsceneSkip.NameEntryMask;
            var other = TutorialGridSnapshot();
            other.Menus.MainMask |= 0x2;
            var cases = new (string Name, Snapshot Snap, CutsceneSkip.StopReason Expected)[]
            {
                ("ordinary message choice", choice, CutsceneSkip.StopReason.Choice),
                ("name entry", name, CutsceneSkip.StopReason.NameEntry),
                ("unrelated menu", other, CutsceneSkip.StopReason.Menu),
            };

            foreach (var c in cases)
            {
                double speed = 2.0;
                int taps = 0, clears = 0;
                var skip = new CutsceneSkip();
                Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                Assert.That(skip.Tick(c.Snap, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                    Is.EqualTo(c.Expected), c.Name);
                Assert.That(skip.Active, Is.False, c.Name);
                Assert.That(taps, Is.Zero, c.Name);
                Assert.That(clears, Is.GreaterThan(0), c.Name);
                Assert.That(speed, Is.EqualTo(2.0), c.Name);
            }
        }

        [Test]
        public void TutorialStallStopsSafelyAndProgressRearmsIt()
        {
            // A tutorial line that waits while the event runs. The event's frame goes up every tick and is no
            // progress: the key used to hash it unconditionally, so a line that never advanced always looked like
            // progress and this stop never fired (lane B215, the fault lane B213 found in the self-test's key).
            double speed = 1.0, now = 0;
            int clears = 0;
            uint frame = 1000;
            var snap = WithMessage(TutorialGridSnapshot(100), PlainDialog(window: 0));
            CutsceneSkip.StopReason Tick(CutsceneSkip skip)
            {
                snap.World.EventFrame = ++frame;
                return skip.Tick(snap, false, false, true, 0, v => speed = v, (_, _) => { }, _ => clears++,
                    currentSpeed: speed, clock: () => now);
            }

            var stuck = new CutsceneSkip();
            Assert.That(stuck.OnChord(snap, false, null, false, speed, v => speed = v, _ => clears++, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.None));

            now = CutsceneSkip.StallSeconds - 0.1;
            Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.None));
            now = CutsceneSkip.StallSeconds;
            Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.Stalled));
            Assert.That(stuck.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));
            Assert.That(clears, Is.GreaterThan(0));

            // A state change restarts the stall window.
            var moving = new CutsceneSkip();
            now = 0;
            Assert.That(moving.OnChord(snap, false, null, false, speed, v => speed = v, _ => clears++, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            now = 4.0;
            snap.SphereGrid.Cursor = 1;
            Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None));
            now = 4.0 + CutsceneSkip.StallSeconds - 0.1;
            Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None));
            now = 4.0 + CutsceneSkip.StallSeconds;
            Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.Stalled));
        }

        [Test]
        public void ProgressKeyIsTheTutorialStateNotAClock()
        {
            var s = WithMessage(TutorialGridSnapshot(100), PlainDialog(window: 0));
            s.World.Event = "tk/tk_tuto_01";
            ulong key = CutsceneSkip.ProgressKey(s);
            s.World.EventFrame++;
            Assert.That(CutsceneSkip.ProgressKey(s), Is.EqualTo(key), "with a window open the event's frame is no progress");

            var otherLine = WithMessage(TutorialGridSnapshot(100), PlainDialog(window: 0));
            otherLine.World.Event = s.World.Event;
            otherLine.Messages[0].Text = new byte[] { 0x50, 0x52 };
            Assert.That(CutsceneSkip.ProgressKey(otherLine), Is.Not.EqualTo(key), "the text's bytes (the same length)");

            var picked = WithMessage(TutorialGridSnapshot(100), PlainDialog(window: 0));
            picked.World.Event = s.World.Event;
            picked.Messages[0].Picked = 1;
            Assert.That(CutsceneSkip.ProgressKey(picked), Is.Not.EqualTo(key), "the pick");

            var otherEvent = WithMessage(TutorialGridSnapshot(100), PlainDialog(window: 0));
            otherEvent.World.Event = "tk/tk_tuto_02";
            Assert.That(CutsceneSkip.ProgressKey(otherEvent), Is.Not.EqualTo(key), "the event's name");

            // A closed window is no state: whatever its bytes hold, the key is the same.
            var closedA = TutorialGridSnapshot(100);
            closedA.Messages.Add(new Message { State = 0, Text = new byte[] { 1, 2, 3 } });
            var closedB = TutorialGridSnapshot(100);
            closedB.Messages.Add(new Message { State = 0, Text = new byte[] { 9, 9, 9, 9, 9 }, Choice = 2 });
            Assert.That(CutsceneSkip.ProgressKey(closedA), Is.EqualTo(CutsceneSkip.ProgressKey(closedB)));

            // With no window open a demonstration may play on in silence: the running event's frame is its motion.
            var silent = TutorialGridSnapshot(100);
            ulong silentKey = CutsceneSkip.ProgressKey(silent);
            silent.World.EventFrame++;
            Assert.That(CutsceneSkip.ProgressKey(silent), Is.Not.EqualTo(silentKey));
        }

        [Test]
        public void ASilentTutorialDemoIsNotAStall()
        {
            double speed = 1.0, now = 0;
            uint frame = 1000;
            var snap = TutorialGridSnapshot(100);
            var skip = new CutsceneSkip();
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => { }, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            for (now = 0.5; now <= CutsceneSkip.StallSeconds * 3; now += 0.5)
            {
                snap.World.EventFrame = ++frame;
                Assert.That(skip.Tick(snap, false, false, true, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                    Is.EqualTo(CutsceneSkip.StopReason.None), $"at {now:F1} s");
            }
            Assert.That(skip.Active, Is.True);
        }

        [Test]
        public void TutorialGridCloseReturnsControlAndRestoresSpeed()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            int clears = 0;
            Assert.That(skip.OnChord(TutorialGridSnapshot(100), false, null, false, speed, v => speed = v, _ => clears++),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));

            var closing = TutorialControllerSnapshot(105);
            Assert.That(skip.Tick(closing, false, false, true, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            var control = CutsceneSnapshot(110, map: 71, playerControl: true);
            Assert.That(skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            control.Update = 124;
            Assert.That(skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            control.Update = 125;
            Assert.That(skip.Tick(control, false, false, true, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
            Assert.That(clears, Is.GreaterThan(0));
        }

        private static Snapshot TutorialControllerSnapshot(uint update = 100)
        {
            var s = CutsceneSnapshot(update);
            s.Menus.MainMask = CutsceneSkip.TutorialMenuMask;
            return s;
        }

        private static Snapshot TutorialGridSnapshot(uint update = 100)
        {
            var s = CutsceneSnapshot(update);
            s.Menus.MainMask = CutsceneSkip.TutorialMenuMask | CutsceneSkip.GridMenuMask;
            s.SphereGrid.Open = true;
            return s;
        }

        private static Snapshot WithMessage(Snapshot s, Message m) { s.Messages.Add(m); return s; }
        private static Snapshot WithMenu(Snapshot s, uint mainMask = 0, uint saveState = 0, bool escMenu = false, uint battleWindow = 0)
        {
            s.Menus.MainMask = mainMask;
            s.Menus.SaveState = saveState;
            s.Menus.EscMenu = escMenu;
            s.Menus.BattleWindow = battleWindow;
            return s;
        }
        private static Snapshot WithSphereGrid(Snapshot s) { s.SphereGrid.Open = true; return s; }
    }
}
