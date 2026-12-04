using System;
using FFXU.Api;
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

        private static Message PlainDialog(byte window = 0, ushort state = 2) => new()
        {
            Window = window,
            State = state,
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

        [Test]
        public void InEngineCutsceneFastForwardsAdvancesDialogueAndRestoresSpeedOnControl()
        {
            var skip = new CutsceneSkip();
            double speed = 1.5;
            int taps = 0;
            int clears = 0;

            var start = skip.OnChord(CutsceneSnapshot(100), false, null, false, speed, v => speed = v, _ => clears++);
            Assert.That(start, Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skip.Active, Is.True);
            Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));

            // Plain open dialogue taps confirm, paced by TapGapUpdates.
            var talking = CutsceneSnapshot(100);
            talking.Messages.Add(PlainDialog());
            Assert.That(skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(taps, Is.EqualTo(1));

            talking.Update = 104;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++);
            Assert.That(taps, Is.EqualTo(1), "must wait TapGapUpdates between taps");

            talking.Update = 108;
            skip.Tick(talking, false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++);
            Assert.That(taps, Is.EqualTo(2));

            // Unfocused window does not queue confirm taps.
            talking.Update = 120;
            skip.Tick(talking, false, false, canTap: false, 0, v => speed = v, (_, _) => taps++, _ => clears++);
            Assert.That(taps, Is.EqualTo(2), "must not queue confirm taps while unfocused");

            // Brief control blip (< ControlHoldUpdates) does not stop skipping.
            Assert.That(skip.Tick(CutsceneSnapshot(120, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Active, Is.True);
            Assert.That(skip.Tick(CutsceneSnapshot(125, playerControl: false), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++),
                Is.EqualTo(CutsceneSkip.StopReason.None));

            // Sustained control (>= ControlHoldUpdates) stops fast-forward and restores player speed.
            Assert.That(skip.Tick(CutsceneSnapshot(130, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            Assert.That(skip.Tick(CutsceneSnapshot(144, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++),
                Is.EqualTo(CutsceneSkip.StopReason.None));
            var stop = skip.Tick(CutsceneSnapshot(145, playerControl: true), false, false, true, 0, v => speed = v, (_, _) => taps++, _ => clears++);
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Control));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.5));
            Assert.That(clears, Is.GreaterThan(0));
        }

        [Test]
        public void NeverSkipsChoicesNameEntryMenusBattleTitleOrBootLogo()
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
                ("save screen", WithMenu(CutsceneSnapshot(), saveState: 2), CutsceneSkip.StopReason.Menu),
                ("sphere grid", WithSphereGrid(CutsceneSnapshot()), CutsceneSkip.StopReason.Menu),
                ("battle", new Snapshot { Update = 100, World = new World { Map = 17, Battle = true } }, CutsceneSkip.StopReason.Battle),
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
                var stop = active.Tick(c.Snap, false, false, true, 0, v => speed = v, (_, _) => taps++);
                Assert.That(stop, Is.EqualTo(c.Expected), $"{c.Name}: must stop with {c.Expected}");
                Assert.That(active.Active, Is.False, $"{c.Name}: inactive after stop");
                Assert.That(speed, Is.EqualTo(2.0), $"{c.Name}: restored speed");
                Assert.That(taps, Is.Zero, $"{c.Name}: must never tap confirm");
            }
        }

        [Test]
        public void SecondChordOrCancelStopsImmediatelyAndRestoresSpeed()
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

            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            Assert.That(skip.Cancel(v => speed = v, CutsceneSkip.StopReason.UserCancel), Is.True);
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(0.5));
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
            skip.Tick(hiddenMsg, false, false, true, hiddenMessages: 1u << 1, v => speed = v, (_, _) => taps++);
            Assert.That(taps, Is.Zero, "hidden pickup toast window must not be tapped");
        }

        [Test]
        public void StopsWhenMovieStartsMidCutscene()
        {
            var skip = new CutsceneSkip();
            double speed = 1.0;
            Assert.That(skip.OnChord(CutsceneSnapshot(), false, null, false, speed, v => speed = v),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            var stop = skip.Tick(CutsceneSnapshot(110), movieActive: true, uiBlocked: false, canTap: true, 0, v => speed = v, (_, _) => { });
            Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.Movie));
            Assert.That(skip.Active, Is.False);
            Assert.That(speed, Is.EqualTo(1.0));
        }

        [Test]
        public void SteadyStateTickAllocatesNothing()
        {
            var skip = new CutsceneSkip();
            var snap = WithMessage(CutsceneSnapshot(100), PlainDialog());
            Action<double> setSpeed = _ => { };
            Action<int, int> tapConfirm = (_, _) => { };
            Action<int> clearTap = _ => { };
            Assert.That(skip.OnChord(snap, false, null, false, 1.0, setSpeed, clearTap),
                Is.EqualTo(CutsceneSkip.TriggerResult.Started));

            Action tick = () =>
            {
                snap.Update++;
                skip.Tick(snap, false, false, true, 0, setSpeed, tapConfirm, clearTap);
            };
            tick();
            Assert.That(Allocations.Least(tick), Is.EqualTo(0));
        }

        private static Snapshot WithMessage(Snapshot s, Message m) { s.Messages.Add(m); return s; }
        private static Snapshot WithMenu(Snapshot s, uint mainMask = 0, uint saveState = 0)
        {
            s.Menus.MainMask = mainMask;
            s.Menus.SaveState = saveState;
            return s;
        }
        private static Snapshot WithSphereGrid(Snapshot s) { s.SphereGrid.Open = true; return s; }
    }
}
