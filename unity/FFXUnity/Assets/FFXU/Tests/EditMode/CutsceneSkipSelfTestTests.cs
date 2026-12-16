// FFXU (lane B213, selftest-fixes): the cutscene-skip self-check's stall key and its planted stall.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class CutsceneSkipSelfTestTests
    {
        private const int Confirm = CutsceneSkip.ConfirmScan;
        private const byte Waiting = CutsceneSkip.WaitingModeBit;

        private static Snapshot Scene(uint eventFrame = 100, string ev = "bl/bltz0000")
        {
            var s = new Snapshot { Update = eventFrame, World = new World { Map = 70, Event = ev, EventFrame = eventFrame } };
            return s;
        }

        private static readonly byte[] Line = { 0x50, 0x51, 0x52 };

        private static Message Window(ushort state = 2, byte mode = Waiting, short choice = -1, short picked = -1, ushort flags = 0,
            byte window = 0, byte[]? text = null) => new()
        {
            Window = window, State = state, Mode = mode, Choice = choice, Picked = picked, Flags = flags,
            Text = text ?? Line,
        };

        [Test]
        public void EventFrameIsNotProgressWhileALineWaitsForConfirm()
        {
            // The fault (lane B213): the key hashed World.EventFrame, which goes up every update an event runs, so a
            // dialogue box that never advanced always looked like progress and only the 180 s timeout fired.
            var s = Scene(100);
            s.Messages.Add(Window());
            ulong key = CutsceneSkipSelfTest.ProgressKey(s);
            long motion = CutsceneSkipSelfTest.StallMotion(s, 0);
            for (uint frame = 101; frame < 400; frame++)
            {
                s.World.EventFrame = frame;
                s.Update = frame;
                Assert.That(CutsceneSkipSelfTest.ProgressKey(s), Is.EqualTo(key), $"frame {frame}");
                Assert.That(CutsceneSkipSelfTest.StallMotion(s, 0), Is.EqualTo(motion), $"frame {frame}");
            }
            Assert.That(CutsceneSkipSelfTest.WaitsWithoutATap(s, 0), Is.False, "the line takes a Confirm tap");
        }

        [Test]
        public void NewLineEventCursorOrStateChangesTheKey()
        {
            var s = Scene();
            s.Messages.Add(Window());
            ulong key = CutsceneSkipSelfTest.ProgressKey(s);

            var nextLine = Scene();
            nextLine.Messages.Add(Window(text: new byte[] { 0x60, 0x61, 0x62 }));
            Assert.That(CutsceneSkipSelfTest.ProgressKey(nextLine), Is.Not.EqualTo(key), "another line");

            // Two lines of one length that differ only in their middle bytes are two lines.
            var sameEnds = Scene();
            sameEnds.Messages.Add(Window(text: new byte[] { 0x50, 0x99, 0x52 }));
            Assert.That(CutsceneSkipSelfTest.ProgressKey(sameEnds), Is.Not.EqualTo(key), "the middle of the text counts");

            var otherEvent = Scene(ev: "bl/bltz0001");
            otherEvent.Messages.Add(Window());
            Assert.That(CutsceneSkipSelfTest.ProgressKey(otherEvent), Is.Not.EqualTo(key), "the event's id");

            var closing = Scene();
            closing.Messages.Add(Window(state: 3));
            Assert.That(CutsceneSkipSelfTest.ProgressKey(closing), Is.Not.EqualTo(key), "the window's state");

            var choice = Scene();
            choice.Messages.Add(Window(mode: 0x02, choice: 0, flags: 0x0200));
            ulong cursor0 = CutsceneSkipSelfTest.ProgressKey(choice);
            choice.Messages[0].Choice = 1;
            Assert.That(CutsceneSkipSelfTest.ProgressKey(choice), Is.Not.EqualTo(cursor0), "the choice cursor");
            choice.Messages[0].Choice = 0;
            choice.Messages[0].Picked = 0;
            Assert.That(CutsceneSkipSelfTest.ProgressKey(choice), Is.Not.EqualTo(cursor0), "the pick");
        }

        [Test]
        public void SilentSceneMovesWithTheEventFrame()
        {
            // No window open: a scene may play on in silence (a camera move, a walk), and its frame is the only sign.
            var s = Scene(100);
            long motion = CutsceneSkipSelfTest.StallMotion(s, 0);
            s.World.EventFrame = 101;
            s.Update = 101;
            Assert.That(CutsceneSkipSelfTest.StallMotion(s, 0), Is.Not.EqualTo(motion));
            Assert.That(CutsceneSkipSelfTest.WaitsWithoutATap(s, 0), Is.False, "no window: nothing to tap, nothing held");
        }

        [Test]
        public void StuckLineStallsInFiveSecondsThoughTheEventFrameRuns()
        {
            var s = Scene();
            s.Messages.Add(Window());
            var stall = new SelfTestProgress("CutsceneSkip", 5) { Held = () => CutsceneSkipSelfTest.WaitsWithoutATap(s, 0) };
            uint frame = 100;
            for (double now = 0; now < 4.9; now += 0.1)
            {
                s.World.EventFrame = ++frame;
                Assert.That(stall.Check(now, "skip phase 2", CutsceneSkipSelfTest.StallMotion(s, 0), "skip phase 2 to advance"),
                    Is.False, $"now {now:F1}");
            }
            Assert.That(stall.Check(5.0, "skip phase 2", CutsceneSkipSelfTest.StallMotion(s, 0), "skip phase 2 to advance"), Is.True);
            Assert.That(stall.Message, Does.Contain("stalled for 5 s"));
            Assert.That(stall.Message, Does.Contain("skip phase 2"));
        }

        [Test]
        public void AWindowNoTapEndsIsHeldUpToTheCapThenFails()
        {
            // A voiced line or a timed caption stands still by the game's own wait: held like a room load. Each time
            // the stall window runs out the hold restarts it, until MaxHeldSeconds of one still stretch have passed;
            // then the next window that runs out is the failure (60 s of holds, then one 5 s window more).
            var s = Scene();
            s.Messages.Add(Window(mode: 0)); // open, not waiting for Confirm
            Assert.That(CutsceneSkipSelfTest.WaitsWithoutATap(s, 0), Is.True);
            var stall = new SelfTestProgress("CutsceneSkip", 5) { Held = () => CutsceneSkipSelfTest.WaitsWithoutATap(s, 0) };
            for (double now = 0; now <= SelfTestProgress.MaxHeldSeconds; now += 5)
                Assert.That(stall.Check(now, "natural phase 1", CutsceneSkipSelfTest.StallMotion(s, 0), "the line to end"), Is.False,
                    $"now {now}");
            Assert.That(stall.Check(SelfTestProgress.MaxHeldSeconds + 5, "natural phase 1", CutsceneSkipSelfTest.StallMotion(s, 0), "the line to end"),
                Is.True);
        }

        [Test]
        public void TheTitleAndTheOpeningLogoAreNotTheScene()
        {
            // The check once started there (the PC menu is warm before the developer save loads) and got Ignored.
            foreach (ushort map in new ushort[] { 0x17, 0x15c, 0x15d })
                Assert.That(CutsceneSkipSelfTest.SceneArrived(new Snapshot { World = new World { Map = map } }), Is.False, $"map {map}");
            Assert.That(CutsceneSkipSelfTest.SceneArrived(new Snapshot { World = new World { Map = 70 } }), Is.True);
            Assert.That(CutsceneSkipSelfTest.SceneArrived(new Snapshot { World = new World { Map = 70, MapChange = true } }), Is.False);
            Assert.That(CutsceneSkipSelfTest.SceneArrived(new Snapshot { World = new World { Map = 70, SceneLoading = true } }), Is.False);
        }

        // Lane B456: the cancel-and-restart step of the skip self-check.
        [Test]
        public void TheRestartWaitsForAFrameTheSceneTakesASkipIn()
        {
            // The fault: the restart was demanded in the frame after the start, on whatever the scene showed there. A
            // moment's control in the scene, or a menu the running skip taps through, refused it (Ignored) while the
            // skip still ran; the frame the start's own rule accepts again is the one it waits for.
            Assert.That(CutsceneSkipSelfTest.RestartReady(inTheScene: true, playerControl: false, startable: true), Is.True,
                "the scene, no control, the start rule: cancel and restart");
            Assert.That(CutsceneSkipSelfTest.RestartReady(true, playerControl: true, startable: true), Is.False,
                "a moment's control in the scene");
            Assert.That(CutsceneSkipSelfTest.RestartReady(true, false, startable: false), Is.False,
                "a menu or a choice up: the start rule refuses");
            Assert.That(CutsceneSkipSelfTest.RestartReady(inTheScene: false, playerControl: false, startable: true), Is.False,
                "the scene ended, or another map loads");
        }

        [Test]
        public void ARefusedRestartStillFailsAndOnlyALateOneIsWaitedFor()
        {
            // B456 review (masking): the wait must not turn a restart the scene refuses into a pass. Planted refusals: a
            // frame the start rule never takes fails once the wait runs out; a skip that ended on its own fails at once.
            const double limit = CutsceneSkipSelfTest.RestartWaitSeconds;
            Assert.That(CutsceneSkipSelfTest.RestartWait(ready: true, skipping: true, waited: 0),
                Is.EqualTo(CutsceneSkipSelfTest.RestartStep.Go), "a frame the start rule takes: cancel and restart");
            Assert.That(CutsceneSkipSelfTest.RestartWait(false, true, limit * 0.5),
                Is.EqualTo(CutsceneSkipSelfTest.RestartStep.Wait), "late, within the wait");
            Assert.That(CutsceneSkipSelfTest.RestartWait(false, true, limit + 0.01),
                Is.EqualTo(CutsceneSkipSelfTest.RestartStep.Refused), "planted: refused for longer than the wait fails");
            Assert.That(CutsceneSkipSelfTest.RestartWait(false, false, 0),
                Is.EqualTo(CutsceneSkipSelfTest.RestartStep.SkipEnded), "planted: the skip ended by itself fails at once");
            Assert.That(CutsceneSkipSelfTest.RestartWait(false, false, limit + 1),
                Is.EqualTo(CutsceneSkipSelfTest.RestartStep.SkipEnded), "an ended skip is never waited for");
            Assert.That(limit, Is.LessThanOrEqualTo(5), "the wait stays short (a stuck self-check stops within ~5 s)");
        }

        [Test]
        public void ControlBackRefusesAStartThoughNothingElseDoes()
        {
            // The rule the restart waits on is the skip's own: control handed to the player inside the scene keeps a
            // start out (the running skip goes on until its 15 updates of control have passed). The scene is a plain
            // one: a blitzball script is never a cutscene, so the fixture's default event would refuse either way.
            var scene = Scene(ev: "bj/bjyt0000");
            scene.World.PlayerControl = false;
            Assert.That(CutsceneSkip.CanStartInEngine(scene, false, false), Is.True, "the scene without control takes a skip");
            var handed = Scene(ev: "bj/bjyt0000");
            handed.World.PlayerControl = true;
            Assert.That(CutsceneSkip.CanStartInEngine(handed, false, false), Is.False, "control handed to the player");
        }

        [Test]
        public void TheCancelAndTheRestartComeAfterTheWaitInTheHarness()
        {
            string source = System.IO.File.ReadAllText(System.IO.Path.Combine(UnityEngine.Application.dataPath,
                "FFXU/Runtime/SelfTests/CutsceneSkipSelfTest.cs"));
            int step = source.IndexOf("case 1:", System.StringComparison.Ordinal);
            int wait = source.IndexOf("switch (RestartWait(", System.StringComparison.Ordinal);
            int cancel = source.IndexOf("if (!ui.Pause.CancelCutsceneSkipForTest(game))", System.StringComparison.Ordinal);
            Assert.That(step, Is.GreaterThanOrEqualTo(0), "the cancel-and-restart step");
            Assert.That(wait, Is.GreaterThan(step), "waits for a startable frame");
            Assert.That(cancel, Is.GreaterThan(wait), "and cancels only after that wait");
        }

        [Test]
        public void DroppedTapScanDropsOnlyThatScanAndOnlyWhileSet()
        {
            int saved = GameInput.DroppedTapScan;
            try
            {
                using var input = new GameInput();
                GameInput.DroppedTapScan = Confirm;
                input.TapUpdates(Confirm, 1);
                Assert.That(input.IsScanTapBusy(Confirm), Is.False, "the planted stall drops Confirm taps");
                Assert.That(input.StepPacedTap(Confirm, 100, 10.0, focused: true, paused: false), Is.False);
                input.TapUpdates(0x2e, 1);
                Assert.That(input.IsScanTapBusy(0x2e), Is.True, "other keys are queued as before");
                GameInput.DroppedTapScan = -1;
                input.TapUpdates(Confirm, 1);
                Assert.That(input.IsScanTapBusy(Confirm), Is.True, "with the plant off the taps go through again");
            }
            finally
            {
                GameInput.DroppedTapScan = saved;
            }
        }
    }
}
