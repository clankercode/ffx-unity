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

        /// <summary>Lane B344 (cutscene-skip-fast, owner report 1010): the skip runs at x16 (at least), the top of the speed
        /// list, now that the native pacer presses Confirm on the game's own updates. Lane B318 kept it at x8.</summary>
        [Test]
        public void TheSkipRunsAtSixteenTheTopOfTheSpeedList()
        {
            Assert.That(CutsceneSkip.SkipSpeed, Is.GreaterThanOrEqualTo(16.0));
            Assert.That(UserSettings.Speeds, Does.Contain(CutsceneSkip.SkipSpeed), "a speed the game takes");
            Assert.That(CutsceneSkip.SkipSpeed, Is.EqualTo(UserSettings.MaxSpeed), "the top of the list");
            Assert.That(CutsceneSkip.CloisterSkipSpeed, Is.EqualTo(8.0), "the cloister keeps the speed it was tried at");
        }

        /// <summary>Lane B344: every speed the player may pick comes back exactly when the skip ends, whichever way it ends.</summary>
        [Test]
        public void EverySpeedComesBackExactlyAfterTheSkip()
        {
            foreach (double before in UserSettings.Speeds)
            {
                foreach (var stop in new[] { CutsceneSkip.StopReason.Control, CutsceneSkip.StopReason.Choice, CutsceneSkip.StopReason.UserCancel })
                {
                    var skip = new CutsceneSkip();
                    double speed = before;
                    Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                    Assert.That(speed, Is.EqualTo(16.0), $"skip speed from x{before}");
                    if (stop == CutsceneSkip.StopReason.UserCancel)
                    {
                        Assert.That(skip.OnChord(CutsceneSnapshot(101), false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Cancelled));
                    }
                    else
                    {
                        var s = stop == CutsceneSkip.StopReason.Control ? CutsceneSnapshot(101, playerControl: true) : CutsceneSnapshot(101);
                        if (stop == CutsceneSkip.StopReason.Choice) s.Messages.Add(ChoiceDialog());
                        for (uint u = 0; u <= CutsceneSkip.ControlHoldUpdates && skip.Active; u++)
                        {
                            s.Update = 101 + u;
                            skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed);
                        }
                        Assert.That(skip.LastStop, Is.EqualTo(stop));
                    }
                    Assert.That(skip.Active, Is.False);
                    Assert.That(speed, Is.EqualTo(before), $"x{before} after {stop}");
                }
            }
        }

        /// <summary>Lane B344: a number entry (mode bit 0x40, no choice count, no cursor) is never answered: it stops the
        /// skip as a choice does and hands it back. Before lane B344 only 0x22 counted, so the skip tapped it.</summary>
        [Test]
        public void ANumberEntryStopsTheSkipLikeAChoice()
        {
            var number = new Message { Window = 1, State = 2, Mode = 0x40 | CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50 } };
            Assert.That(CutsceneSkip.IsChoice(number), Is.True);

            var skip = new CutsceneSkip();
            double speed = 1.5;
            int taps = 0;
            skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v);
            var s = CutsceneSnapshot(101);
            s.Messages.Add(number);
            Assert.That(CutsceneSkip.FindWaitingPlainWindow(s, 0), Is.EqualTo(-1), "never a plain line to tap");
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.Choice));
            Assert.That(taps, Is.Zero);
            Assert.That(speed, Is.EqualTo(1.5));
        }

        /// <summary>Lane B344: the native pacer saw a choice on the game's own update (between two Unity frames): the skip
        /// stops as Choice at once, even when the frame's snapshot has no choice yet, and C# taps nothing.</summary>
        [Test]
        public void TheNativePacersChoiceStopsTheSkipAndNothingIsTapped()
        {
            var skip = new CutsceneSkip();
            double speed = 2;
            int taps = 0;
            skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v);
            var s = CutsceneSnapshot(101);
            s.Messages.Add(PlainDialog());
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: 3, nativeChoice: true),
                Is.EqualTo(CutsceneSkip.StopReason.Choice));
            Assert.That(taps, Is.Zero);
            Assert.That(speed, Is.EqualTo(2));
            Assert.That(skip.Taps, Is.EqualTo(3), "the native presses count as the skip's taps");
        }

        /// <summary>Lane B344: with the native pacer C# never taps a plain line the pacer is pressing (no double press); only a
        /// line that waits <see cref="CutsceneSkip.NativeFallbackUpdates"/> with no native press gets C#'s own tap.</summary>
        [Test]
        public void WithTheNativePacerCSharpTapsOnlyALineThePacerLeaves()
        {
            var skip = new CutsceneSkip();
            double speed = 1;
            int taps = 0;
            skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v);
            var s = CutsceneSnapshot(100);
            s.Messages.Add(PlainDialog());
            long presses = 0;
            for (uint u = 101; u < 101 + CutsceneSkip.NativeFallbackUpdates - 1; u++)
            {
                s.Update = u;
                if (u % 4 == 0) presses++; // the pacer presses on its own
                skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: presses);
            }
            Assert.That(taps, Is.Zero, "the pacer presses, C# waits");
            // the pacer stops pressing (a line its stricter rule refuses): C# taps it once the fallback wait is over
            uint last = s.Update;
            for (uint u = last + 1; u <= last + CutsceneSkip.NativeFallbackUpdates + CutsceneSkip.WaitingConfirmSnapshots; u++)
            {
                s.Update = u;
                skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: presses);
            }
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(skip.Taps, Is.EqualTo((int)presses + 1));
        }

        /// <summary>Lane B344: without the native pacer (an older plug-in, <c>-1</c>) C# taps plain lines as before.</summary>
        [Test]
        public void WithoutTheNativePacerCSharpTapsAsBefore()
        {
            var skip = new CutsceneSkip();
            double speed = 1;
            int taps = 0;
            skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v);
            var s = CutsceneSnapshot(101);
            s.Messages.Add(PlainDialog());
            skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: -1);
            s.Update = 102;
            skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: -1);
            Assert.That(taps, Is.EqualTo(1));
        }

        /// <summary>Review finding 7: a Skip cutscene button click and Ctrl+Shift+Right in the same frame must not cancel each other.</summary>
        [Test]
        public void ButtonClickAndChordInSameFrameDoNotCancelEachOther()
        {
            // Order A: button click first, then chord in the same frame -> stays active at x16; chord next frame cancels.
            var skipA = new CutsceneSkip();
            double speedA = 1.5;
            Assert.That(skipA.OnChord(CutsceneSnapshot(100), false, null, false, speedA, v => speedA = v, fromButton: true, frame: 42),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(speedA, Is.EqualTo(CutsceneSkip.SkipSpeed));
            Assert.That(skipA.OnChord(CutsceneSnapshot(100), false, null, false, speedA, v => speedA = v, fromButton: false, frame: 42),
                Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), "same-frame chord after button click must not cancel");
            Assert.That(skipA.Active, Is.True);
            Assert.That(speedA, Is.EqualTo(CutsceneSkip.SkipSpeed));
            Assert.That(skipA.OnChord(CutsceneSnapshot(101), false, null, false, speedA, v => speedA = v, fromButton: false, frame: 43),
                Is.EqualTo(CutsceneSkip.TriggerResult.Cancelled), "chord on the next frame still cancels");
            Assert.That(skipA.Active, Is.False);
            Assert.That(speedA, Is.EqualTo(1.5));

            // Order B: chord first, then button click in the same frame -> stays active at x16.
            var skipB = new CutsceneSkip();
            double speedB = 2.0;
            Assert.That(skipB.OnChord(CutsceneSnapshot(100), false, null, false, speedB, v => speedB = v, fromButton: false, frame: 50),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skipB.OnChord(CutsceneSnapshot(100), false, null, false, speedB, v => speedB = v, fromButton: true, frame: 50),
                Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), "same-frame button click after chord must not cancel");
            Assert.That(skipB.Active, Is.True);
            Assert.That(speedB, Is.EqualTo(CutsceneSkip.SkipSpeed));
        }

        /// <summary>Review finding 5: every speed in <see cref="UserSettings.Speeds"/> comes back exactly across every way a skip
        /// can end (finish, cancel key, button click, choice/number/native choice, battle, room change, game stop, Esc/FFXU UI/menus,
        /// name entry, pause, movie, stall, tutorial end, and continuing through focus loss before ending).</summary>
        [Test]
        public void SpeedRestoresAcrossEveryStopReasonAndExitPath()
        {
            foreach (double before in UserSettings.Speeds)
            {
                // 1. Finish (Control), chord cancel, Esc cancel, button click -> finish, button click -> cancel.
                AssertRestores(before, CutsceneSkip.StopReason.Control, (skip, getSpeed, setSpeed) =>
                {
                    var s = CutsceneSnapshot(101, playerControl: true);
                    for (uint u = 0; u <= CutsceneSkip.ControlHoldUpdates && skip.Active; u++)
                    {
                        s.Update = 101 + u;
                        skip.Tick(s, false, false, 0, setSpeed, null, currentSpeed: getSpeed());
                    }
                }, "finish");

                AssertRestores(before, CutsceneSkip.StopReason.UserCancel, (skip, getSpeed, setSpeed) =>
                    Assert.That(skip.OnChord(CutsceneSnapshot(101), false, null, false, getSpeed(), setSpeed),
                        Is.EqualTo(CutsceneSkip.TriggerResult.Cancelled)), "chord cancel");

                AssertRestores(before, CutsceneSkip.StopReason.UserCancel, (skip, getSpeed, setSpeed) =>
                    Assert.That(skip.Cancel(setSpeed, CutsceneSkip.StopReason.UserCancel, currentSpeed: getSpeed()), Is.True), "esc cancel");

                AssertRestores(before, CutsceneSkip.StopReason.Control, (skip, getSpeed, setSpeed) =>
                {
                    var s = CutsceneSnapshot(101, playerControl: true);
                    for (uint u = 0; u <= CutsceneSkip.ControlHoldUpdates && skip.Active; u++)
                    {
                        s.Update = 101 + u;
                        skip.Tick(s, false, false, 0, setSpeed, null, currentSpeed: getSpeed());
                    }
                }, "button click -> finish", fromButton: true);

                AssertRestores(before, CutsceneSkip.StopReason.UserCancel, (skip, getSpeed, setSpeed) =>
                    Assert.That(skip.Cancel(setSpeed, CutsceneSkip.StopReason.UserCancel, currentSpeed: getSpeed()), Is.True),
                    "button click -> cancel", fromButton: true);

                // 2. Choice reached (snapshot choice, number entry 0x40, native pacer choice).
                AssertRestores(before, CutsceneSkip.StopReason.Choice, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithMessage(CutsceneSnapshot(101), ChoiceDialog()), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "snapshot choice");

                AssertRestores(before, CutsceneSkip.StopReason.Choice, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithMessage(CutsceneSnapshot(101), new Message { Window = 0, State = 2, Mode = 0x40 | CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 1 } }),
                        false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "number entry");

                AssertRestores(before, CutsceneSkip.StopReason.Choice, (skip, getSpeed, setSpeed) =>
                    skip.Tick(CutsceneSnapshot(101), false, false, 0, setSpeed, null, currentSpeed: getSpeed(), nativePresses: 1, nativeChoice: true), "native choice");

                // 3. Battle starts.
                AssertRestores(before, CutsceneSkip.StopReason.Battle, (skip, getSpeed, setSpeed) =>
                    skip.Tick(new Snapshot { Update = 101, World = new World { Map = 17, Battle = true } }, false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "battle");

                // 4. Room change: mid-cutscene transition keeps x16 and restores once control returns in the new room;
                //    transition into Title / Boot / Blitzball stops immediately and restores.
                AssertRestores(before, CutsceneSkip.StopReason.Control, (skip, getSpeed, setSpeed) =>
                {
                    var changing = new Snapshot { Update = 101, World = new World { Map = 18, PlayerControl = true, MapChange = true } };
                    Assert.That(skip.Tick(changing, false, false, 0, setSpeed, null, currentSpeed: getSpeed()), Is.EqualTo(CutsceneSkip.StopReason.None));
                    Assert.That(getSpeed(), Is.EqualTo(CutsceneSkip.SkipSpeed), "mid-cutscene map change keeps skip speed");
                    var loading = new Snapshot { Update = 102, World = new World { Map = 18, SceneLoading = true } };
                    Assert.That(skip.Tick(loading, false, false, 0, setSpeed, null, currentSpeed: getSpeed()), Is.EqualTo(CutsceneSkip.StopReason.None));
                    var arrived = CutsceneSnapshot(103, map: 18, playerControl: true);
                    for (uint u = 0; u <= CutsceneSkip.ControlHoldUpdates && skip.Active; u++)
                    {
                        arrived.Update = 103 + u;
                        skip.Tick(arrived, false, false, 0, setSpeed, null, currentSpeed: getSpeed());
                    }
                }, "room change -> finish");

                AssertRestores(before, CutsceneSkip.StopReason.Title, (skip, getSpeed, setSpeed) =>
                    skip.Tick(CutsceneSnapshot(101, map: PcMenuRouting.TitleMap), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "room change -> title");

                AssertRestores(before, CutsceneSkip.StopReason.Blitzball, (skip, getSpeed, setSpeed) =>
                    skip.Tick(CutsceneSnapshot(101, map: CutsceneSkip.BlitzMatchMap), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "room change -> blitzball");

                // 5. Game stop.
                AssertRestores(before, CutsceneSkip.StopReason.GameStopped, (skip, getSpeed, setSpeed) =>
                    Assert.That(skip.Cancel(setSpeed, CutsceneSkip.StopReason.GameStopped, currentSpeed: getSpeed()), Is.True), "game stopped");

                // 6. Esc menu (FFXU PauseView Ui stop, uiBlocked tick, game EscMenu, field menu, save screen, sphere grid),
                //    name entry, pause, movie without callback.
                AssertRestores(before, CutsceneSkip.StopReason.Ui, (skip, getSpeed, setSpeed) =>
                    skip.Tick(CutsceneSnapshot(101), false, uiBlocked: true, 0, setSpeed, null, currentSpeed: getSpeed()), "ui blocked");

                AssertRestores(before, CutsceneSkip.StopReason.Ui, (skip, getSpeed, setSpeed) =>
                    Assert.That(skip.Cancel(setSpeed, CutsceneSkip.StopReason.Ui, currentSpeed: getSpeed()), Is.True), "pause menu open");

                AssertRestores(before, CutsceneSkip.StopReason.Menu, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithMenu(CutsceneSnapshot(101), escMenu: true), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "game esc menu");

                AssertRestores(before, CutsceneSkip.StopReason.Menu, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithMenu(CutsceneSnapshot(101), saveState: 2), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "save screen");

                AssertRestores(before, CutsceneSkip.StopReason.Menu, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithSphereGrid(CutsceneSnapshot(101)), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "sphere grid");

                AssertRestores(before, CutsceneSkip.StopReason.NameEntry, (skip, getSpeed, setSpeed) =>
                    skip.Tick(WithMenu(CutsceneSnapshot(101), mainMask: CutsceneSkip.NameEntryMask), false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "name entry");

                AssertRestores(before, CutsceneSkip.StopReason.Paused, (skip, getSpeed, setSpeed) =>
                    skip.Tick(new Snapshot { Update = 101, World = new World { Map = 17, Paused = true } }, false, false, 0, setSpeed, null, currentSpeed: getSpeed()), "paused");

                AssertRestores(before, CutsceneSkip.StopReason.Movie, (skip, getSpeed, setSpeed) =>
                    skip.Tick(CutsceneSnapshot(101), movieActive: true, false, 0, setSpeed, null, currentSpeed: getSpeed()), "movie");

                // 7. Focus loss (lane B322: the skip keeps x16 while unfocused and still restores the exact speed on end).
                AssertRestores(before, CutsceneSkip.StopReason.Control, (skip, getSpeed, setSpeed) =>
                {
                    var talking = WithMessage(CutsceneSnapshot(101), PlainDialog());
                    Assert.That(skip.Tick(talking, false, false, 0, setSpeed, null, currentSpeed: getSpeed(), nativePresses: 1), Is.EqualTo(CutsceneSkip.StopReason.None));
                    Assert.That(getSpeed(), Is.EqualTo(CutsceneSkip.SkipSpeed), "unfocused skip keeps x16");
                    var control = CutsceneSnapshot(102, playerControl: true);
                    for (uint u = 0; u <= CutsceneSkip.ControlHoldUpdates && skip.Active; u++)
                    {
                        control.Update = 102 + u;
                        skip.Tick(control, false, false, 0, setSpeed, null, currentSpeed: getSpeed());
                    }
                }, "focus loss -> finish");
            }

            // Tutorial-only end and tutorial stall restore speed too.
            foreach (double before in UserSettings.Speeds)
            {
                double speed = before;
                var tutEnd = new CutsceneSkip();
                Assert.That(tutEnd.OnChord(TutorialControllerSnapshot(100), false, null, false, speed, v => speed = v, tutorialOnly: true),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                Assert.That(tutEnd.Tick(CutsceneSnapshot(101), false, false, 0, v => speed = v, null, currentSpeed: speed),
                    Is.EqualTo(CutsceneSkip.StopReason.TutorialEnd));
                Assert.That(speed, Is.EqualTo(before), $"x{before} after TutorialEnd");

                speed = before;
                double now = 0;
                uint upd = 100;
                var snap = WithMessage(TutorialGridSnapshot(upd), PlainDialog());
                var stalled = new CutsceneSkip();
                Assert.That(stalled.OnChord(snap, false, null, false, speed, v => speed = v, clock: () => now),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                while (stalled.Active)
                {
                    now += 0.25;
                    snap.Update = ++upd;
                    stalled.Tick(snap, false, false, 0, v => speed = v, null, currentSpeed: speed, clock: () => now);
                }
                Assert.That(stalled.LastStop, Is.EqualTo(CutsceneSkip.StopReason.Stalled));
                Assert.That(speed, Is.EqualTo(before), $"x{before} after Stalled");
            }
        }

        private static void AssertRestores(
            double before,
            CutsceneSkip.StopReason expected,
            Action<CutsceneSkip, Func<double>, Action<double>> endSkip,
            string label,
            bool fromButton = false)
        {
            var skip = new CutsceneSkip();
            double speed = before;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, fromButton: fromButton, frame: fromButton ? 10 : -1),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started), $"{label}: start from x{before}");
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed), $"{label}: runs at x16");
            endSkip(skip, () => speed, v => speed = v);
            Assert.That(skip.Active, Is.False, $"{label}: inactive after {expected}");
            Assert.That(skip.LastStop, Is.EqualTo(expected), $"{label}: stop reason");
            Assert.That(speed, Is.EqualTo(before), $"{label}: x{before} restored");
        }

        /// <summary>Review finding 5: a hand-picked x16 (<see cref="CutsceneSkip.NoteHandSpeed"/>) stays across every stop reason.</summary>
        [Test]
        public void HandPickedSkipSpeedStaysAcrossEveryStopReason()
        {
            var stops = new CutsceneSkip.StopReason[]
            {
                CutsceneSkip.StopReason.Control,
                CutsceneSkip.StopReason.Choice,
                CutsceneSkip.StopReason.UserCancel,
                CutsceneSkip.StopReason.Ui,
                CutsceneSkip.StopReason.Battle,
                CutsceneSkip.StopReason.Menu,
                CutsceneSkip.StopReason.NameEntry,
                CutsceneSkip.StopReason.Paused,
                CutsceneSkip.StopReason.Title,
                CutsceneSkip.StopReason.Blitzball,
                CutsceneSkip.StopReason.Movie,
                CutsceneSkip.StopReason.GameStopped,
                CutsceneSkip.StopReason.Stalled,
                CutsceneSkip.StopReason.TutorialEnd,
            };
            foreach (var reason in stops)
            {
                var skip = new CutsceneSkip();
                double speed = 1.5;
                Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                skip.NoteHandSpeed();
                Assert.That(skip.Cancel(v => speed = v, reason, currentSpeed: speed), Is.True);
                Assert.That(skip.LastStop, Is.EqualTo(reason));
                Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed), $"hand-picked x16 must stay after {reason}");
            }
        }

        /// <summary>Review finding 5: C# taps nothing while native presses advance, including across a cancel and restart.</summary>
        [Test]
        public void NativePacerRestartSuppressesCSharpTapsWhilePressesAdvanceAndResetsCount()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            int taps = 0;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            var s = WithMessage(CutsceneSnapshot(100), PlainDialog());
            long presses = 0;
            for (uint u = 101; u <= 115; u++)
            {
                s.Update = u;
                if (u % 5 == 0) presses++;
                skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: presses);
            }
            Assert.That(taps, Is.Zero);
            Assert.That(skip.Taps, Is.EqualTo(3));

            // Cancel and start a new skip whose native generation resets nativePresses back to 0.
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: speed), Is.True);
            Assert.That(speed, Is.EqualTo(1.5));
            Assert.That(skip.OnChord(CutsceneSnapshot(116), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            long presses2 = 0;
            for (uint u = 117; u <= 117 + CutsceneSkip.NativeFallbackUpdates + 8; u++)
            {
                s.Update = u;
                if ((u - 116) % 10 == 0) presses2++;
                skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: presses2);
            }
            Assert.That(taps, Is.Zero, "C# must still tap nothing while the restarted skip's native pacer advances");
            Assert.That(skip.Taps, Is.EqualTo((int)presses2), "restarted skip counts only its own native presses");

            // Once native stops advancing, C# fallback taps after NativeFallbackUpdates.
            uint last = s.Update;
            for (uint u = last + 1; u <= last + CutsceneSkip.NativeFallbackUpdates + CutsceneSkip.WaitingConfirmSnapshots; u++)
            {
                s.Update = u;
                skip.Tick(s, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed, nativePresses: presses2);
            }
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(skip.Taps, Is.EqualTo((int)presses2 + 1));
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
            Assert.That(skip.Tick(talking, false, false, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(taps, Is.Zero, "first snapshot of waiting window must not tap yet");

            // Same snapshot update repeated does not count as a second snapshot.
            skip.Tick(talking, false, false, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "duplicate snapshot update must not satisfy 2-snapshot gate");

            talking.Update = 101;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, h) => { taps++; lastHoldUpdates = h; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(lastHoldUpdates, Is.EqualTo(1), "confirm tap must hold for 1 update");

            // TapGapUpdates paces subsequent taps even after 2 snapshots.
            talking.Update = 104;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            talking.Update = 105;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "must wait TapGapUpdates between taps");

            talking.Update = 109;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2));

            // Lane B322: the skip itself asks nothing about the window's focus (the host's auto-input hold sees to
            // it that its taps go in an unfocused window too); the gap still paces them.
            talking.Update = 120;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(2), "the waiting line is seen again before the next tap");
            talking.Update = 121;
            skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(3), "and tapped again once the gap has passed");

            // Brief control blip (< ControlHoldUpdates) does not stop skipping.
            Assert.That(skip.Tick(CutsceneSnapshot(122, playerControl: true), false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Active, Is.True);
            Assert.That(skip.Tick(CutsceneSnapshot(125, playerControl: false), false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            // Sustained control (>= ControlHoldUpdates) stops fast-forward and restores player speed.
            Assert.That(skip.Tick(CutsceneSnapshot(130, playerControl: true), false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Tick(CutsceneSnapshot(144, playerControl: true), false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            var stop = skip.Tick(CutsceneSnapshot(145, playerControl: true), false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed);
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
            skip.Tick(opening, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            opening.Update = 102;
            skip.Tick(opening, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "state 1 opening message must not be tapped");

            // State == 2 without Mode 0x10 (auto-closing / non-waiting line) must not be tapped.
            var nonWaiting = WithMessage(CutsceneSnapshot(103), PlainDialog(state: 2, mode: 0x00));
            skip.Tick(nonWaiting, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            nonWaiting.Update = 104;
            skip.Tick(nonWaiting, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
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
                var reason = skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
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
                var stop = active.Tick(c.Snap, false, false, 0, v => speed = v, (_, _) => taps++, currentSpeed: speed);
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
            Assert.That(skip.Tick(WithMenu(CutsceneSnapshot(101), battleWindow: 1), false, false, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            // Inside an actual battle (World.Battle == true), BattleWindow is live and blocks both HasBlockingMenu and CutsceneSkip.
            var liveBattle = WithMenu(new Snapshot { Update = 102, World = new World { Map = 17, Battle = true } }, battleWindow: 1);
            Assert.That(CutsceneSkip.HasBlockingMenu(liveBattle), Is.True, "live BattleWindow during battle");
            Assert.That(skip.Tick(liveBattle, false, false, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Battle));
        }

        [Test]
        public void UiBlockedStopsActiveSkipWithUiReason()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            var stop = skip.Tick(CutsceneSnapshot(101), movieActive: false, uiBlocked: true, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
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
            skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 144;
            skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 145;
            Assert.That(skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed),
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
        public void TheSkipGoesOnAndTapsWithoutAnyWordAboutTheWindowsFocus()
        {
            // Lane B322 undoes B215's hold: the controller has no focus input any more. Unfocused, the host tells the
            // game it is active while the skip runs (GameHost.HoldAutoInput), so the skip keeps its speed and taps
            // exactly as focused; this is the same ticks as before the focus went, with nothing held back.
            var skip = new CutsceneSkip();
            double speed = 2.0;
            int taps = 0, speedWrites = 0;
            var talking = WithMessage(CutsceneSnapshot(100), PlainDialog());
            Assert.That(skip.OnChord(talking, false, null, false, speed, v => { speed = v; speedWrites++; }, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));
            int writesAtStart = speedWrites;

            // A line that waits: tapped at the observed pacing, the speed left alone (never written back to the
            // player's and up again).
            talking.Update = 101;
            Assert.That(skip.Tick(talking, false, false, 0, v => { speed = v; speedWrites++; }, (_, _) => taps++, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            talking.Update = 102;
            skip.Tick(talking, false, false, 0, v => { speed = v; speedWrites++; }, (_, _) => taps++, _ => { }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the second snapshot of the waiting line is tapped");
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));
            Assert.That(speedWrites, Is.EqualTo(writesAtStart), "the speed is not written again while the skip runs");
            Assert.That(skip.Active, Is.True);

            // The end still gives the player their speed.
            var control = CutsceneSnapshot(130, playerControl: true);
            skip.Tick(control, false, false, 0, v => { speed = v; speedWrites++; }, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 144;
            skip.Tick(control, false, false, 0, v => { speed = v; speedWrites++; }, (_, _) => { }, _ => { }, currentSpeed: speed);
            control.Update = 145;
            Assert.That(skip.Tick(control, false, false, 0, v => { speed = v; speedWrites++; }, (_, _) => { }, _ => { }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(speed, Is.EqualTo(2.0));
            Assert.That(skip.Active, Is.False);
        }
        [Test]
        public void AHandPickedSpeedIsLeftAloneWhileTheSkipRuns()
        {
            // Picked while the skip runs (the operations menu's Speed row, a mod's request, the developer panel):
            // every tick leaves it alone, and so does the skip's end.
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => { }),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            skip.NoteHandSpeed();
            speed = 4.0;
            var talking = WithMessage(CutsceneSnapshot(101), PlainDialog());
            for (uint u = 102; u < 140; u++)
            {
                talking.Update = u;
                Assert.That(skip.Tick(talking, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed),
                    Is.EqualTo(CutsceneSkip.StopReason.None));
                Assert.That(speed, Is.EqualTo(4.0), $"at update {u}: a hand-picked speed is left alone");
            }
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel, currentSpeed: speed), Is.True);
            Assert.That(speed, Is.EqualTo(4.0), "nor the skip's end");
        }
        [Test]
        public void ATutorialSkipWhoseGameStandsStillDoesNotStall()
        {
            // Lane B322: the window's focus is no longer an input. What can still stop the game is a hold (the window
            // minimized with "Pause while minimized"): the snapshot's update counter stands still, nothing can progress,
            // and the stall clock must not count that time. It counts the game's running time again once it moves.
            var skip = new CutsceneSkip();
            double speed = 1.0, now = 0;
            uint update = 100;
            var snap = TutorialGridSnapshot(update);
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => { }, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            now = CutsceneSkip.StallSeconds * 3;
            Assert.That(skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                Is.EqualTo(CutsceneSkip.StopReason.None), "no update since the skip started: the game is not running");
            Assert.That(skip.Active, Is.True);
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed), "and the skip's speed stands");
            for (now += 0.25; now < CutsceneSkip.StallSeconds * 6; now += 0.25)
            {
                Assert.That(skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                    Is.EqualTo(CutsceneSkip.StopReason.None), $"the game still for {now:F2} s");
            }
            Assert.That(skip.Active, Is.True, "a held game is no stall, however long");

            // The game moves again (four updates a second): the clock starts from here, not from the skip's start.
            void Tick()
            {
                now += 0.25;
                snap.Update = ++update;
                skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now);
            }
            double woke = now;
            for (int i = 0; i < 36; i++) Tick();
            Assert.That(skip.Active, Is.True, $"{now - woke:F2} s of running time is under {CutsceneSkip.StallSeconds} s");
            for (int i = 0; i < 4; i++) Tick();
            Assert.That(skip.Active, Is.False, $"{now - woke:F2} s of running time without a change stops it");
            Assert.That(skip.LastStop, Is.EqualTo(CutsceneSkip.StopReason.Stalled));
            Assert.That(speed, Is.EqualTo(1.0));
        }

        [Test]
        public void ATutorialSkipCountsOnlyTheRunningTimeOverAStillStretch()
        {
            // Running for a while, held for a minute, running again: the second stretch adds to the first, and the
            // minute in between is not counted.
            var skip = new CutsceneSkip();
            double speed = 1.0, now = 0;
            uint update = 100;
            var snap = TutorialGridSnapshot(update);
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => { }, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    now += 0.25;
                    snap.Update = ++update;
                    skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now);
                }
            }
            void Hold(double seconds)
            {
                for (double t = 0; t < seconds; t += 0.25)
                {
                    now += 0.25;
                    skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now);
                }
            }
            Run(20);
            Hold(60);
            Assert.That(skip.Active, Is.True, "held for a minute: no stall");
            Run(19);
            Assert.That(skip.Active, Is.True, $"{20 * 0.25 + 19 * 0.25:F2} s of running time is under {CutsceneSkip.StallSeconds} s");
            Run(1);
            Assert.That(skip.Active, Is.False, $"{20 * 0.25 + 20 * 0.25:F2} s of running time stops it");
            Assert.That(skip.LastStop, Is.EqualTo(CutsceneSkip.StopReason.Stalled));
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
            skip.Tick(hiddenMsg, false, false, hiddenMessages: 1u << 1, v => speed = v, (_, _) => taps++, currentSpeed: speed);
            hiddenMsg.Update = 111;
            skip.Tick(hiddenMsg, false, false, hiddenMessages: 1u << 1, v => speed = v, (_, _) => taps++, currentSpeed: speed);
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
            var stop = stopSkip.Tick(CutsceneSnapshot(110), movieActive: true, uiBlocked: false, 0, v => speed = v, (_, _) => { }, currentSpeed: speed);
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Movie));
            Assert.That(stopSkip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));

            // With skipMovie callback: skips the movie once playback starts and keeps fast-forwarding.
            var seamless = new CutsceneSkip();
            int movieSkips = 0;
            bool playing = false;
            Assert.That(seamless.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(seamless.Tick(CutsceneSnapshot(110), movieActive: true, false, 0, v => speed = v, (_, _) => { },
                skipMovie: () => { if (!playing) return false; movieSkips++; return true; }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(movieSkips, Is.Zero);
            playing = true;
            Assert.That(seamless.Tick(CutsceneSnapshot(111), movieActive: true, false, 0, v => speed = v, (_, _) => { },
                skipMovie: () => { movieSkips++; return true; }, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(movieSkips, Is.EqualTo(1));
            // Subsequent frames while movie closes must not re-call Skip or stop fast-forward.
            Assert.That(seamless.Tick(CutsceneSnapshot(112), movieActive: true, false, 0, v => speed = v, (_, _) => { },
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
                skip.Tick(snap, false, false, 0, setSpeed, tapConfirm, clearTap, skipMovie, CutsceneSkip.SkipSpeed);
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
            Assert.That(active.Tick(normal, false, false, 0, v => speed = v, (_, _) => { }, currentSpeed: speed),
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

            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.Zero, "first snapshot of the tutorial message must not tap");

            snap.Update = 101;
            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1));
            Assert.That(lastScan, Is.EqualTo(CutsceneSkip.ConfirmScan));
            Assert.That(lastHold, Is.EqualTo(CutsceneSkip.TutorialTapHoldUpdates));

            snap.Update = 124;
            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the observed tutorial gap is 24 game updates");
            snap.Update = 125;
            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, _ => clears++, currentSpeed: speed);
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

            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the tutorial's panel/confirmation states take a player's Confirm even without a message");
            Assert.That(lastScan, Is.EqualTo(CutsceneSkip.ConfirmScan));
            Assert.That(lastHold, Is.EqualTo(CutsceneSkip.TutorialTapHoldUpdates));

            snap.Update = 123;
            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
            Assert.That(taps, Is.EqualTo(1), "the tutorial confirmation uses the observed 24-update cadence");
            snap.Update = 124;
            skip.Tick(snap, false, false, 0, v => speed = v, (scan, hold) => { taps++; lastScan = scan; lastHold = hold; }, currentSpeed: speed);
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
                Assert.That(skip.Tick(c.Snap, false, false, 0, v => speed = v, (_, _) => taps++, _ => clears++, currentSpeed: speed),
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
            // Lane B322: the game runs (its update counter moves), so the clock counts.
            double speed = 1.0, now = 0;
            int clears = 0;
            uint frame = 1000, update = 100;
            var snap = WithMessage(TutorialGridSnapshot(update), PlainDialog(window: 0));
            CutsceneSkip.StopReason Tick(CutsceneSkip skip)
            {
                snap.World.EventFrame = ++frame;
                snap.Update = ++update;
                now += 0.25;
                return skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => clears++,
                    currentSpeed: speed, clock: () => now);
            }

            var stuck = new CutsceneSkip();
            Assert.That(stuck.OnChord(snap, false, null, false, speed, v => speed = v, _ => clears++, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            while (now < CutsceneSkip.StallSeconds - 0.5) Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.None), $"at {now:F2} s");
            Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.None), $"{CutsceneSkip.StallSeconds - 0.25:F2} s is under the limit");
            Assert.That(Tick(stuck), Is.EqualTo(CutsceneSkip.StopReason.Stalled));
            Assert.That(stuck.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));
            Assert.That(clears, Is.GreaterThan(0));

            // A state change restarts the stall window.
            var moving = new CutsceneSkip();
            now = 0;
            Assert.That(moving.OnChord(snap, false, null, false, speed, v => speed = v, _ => clears++, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            while (now < 4.0) Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None));
            snap.SphereGrid.Cursor = 1;
            double restarted = now + 0.25;
            Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None));
            while (now < restarted + CutsceneSkip.StallSeconds - 0.5) Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None), $"at {now - restarted:F2} s");
            Assert.That(Tick(moving), Is.EqualTo(CutsceneSkip.StopReason.None));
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
            uint frame = 1000, update = 100;
            var snap = TutorialGridSnapshot(update);
            var skip = new CutsceneSkip();
            Assert.That(skip.OnChord(snap, false, null, false, speed, v => speed = v, _ => { }, () => now),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            for (int i = 0; i < (int)(CutsceneSkip.StallSeconds * 3 * 4); i++)
            {
                now += 0.25;
                snap.Update = ++update;
                snap.World.EventFrame = ++frame;
                Assert.That(skip.Tick(snap, false, false, 0, v => speed = v, (_, _) => { }, _ => { }, currentSpeed: speed, clock: () => now),
                    Is.EqualTo(CutsceneSkip.StopReason.None), $"at {now:F2} s");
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
            Assert.That(skip.Tick(closing, false, false, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            var control = CutsceneSnapshot(110, map: 71, playerControl: true);
            Assert.That(skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            control.Update = 124;
            Assert.That(skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            control.Update = 125;
            Assert.That(skip.Tick(control, false, false, 0, v => speed = v, (_, _) => { }, _ => clears++, currentSpeed: speed),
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
