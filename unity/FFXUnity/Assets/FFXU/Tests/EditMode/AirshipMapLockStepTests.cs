// FFXU (lane B463a, airship-world-map): the game lock-step's rules (METHOD.md step 3). A simulated NavMap
// list answers the planner's taps the way hiku2100's worker 9 does (one row per Up/Down tap, clamped at the
// ends, a tap may take a few frames to show); the planner must reach the chosen destination's row without
// overshooting, never confirm a destination the list does not hold, and never learn from or act on a read of
// another list (the game's question), which only a Reset makes the next list.
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AirshipMapLockStepTests
    {
        /// <summary>A stand-in for the script's list: dests per row, a cursor, taps that land after a delay.
        /// Taps queue like the game's input does: every tap sent lands, each <see cref="Lag"/> frames later.</summary>
        private sealed class FakeList
        {
            public readonly int[] Dests;
            public int Row;
            public readonly int Lag; // frames a tap takes to move the cursor
            public int Taps;
            private readonly Queue<(int dir, int frame)> _inFlight = new Queue<(int dir, int frame)>();
            private int _frame;

            public FakeList(int[] dests, int row = 0, int lag = 0) { Dests = dests; Row = row; Lag = lag; }

            public NavMapRead Read() => new NavMapRead(true, Row, Dests.Length - 1, Dests[Row]);

            public void Tap(int scan)
            {
                if (scan == 0) return;
                Taps++;
                int dir = scan == NavMapLockStep.DownScan ? 1 : -1;
                if (Lag == 0) Move(dir);
                else _inFlight.Enqueue((dir, _frame + Lag));
            }

            public void Frame()
            {
                _frame++;
                while (_inFlight.Count > 0 && _inFlight.Peek().frame <= _frame) Move(_inFlight.Dequeue().dir);
            }

            private void Move(int dir) => Row = System.Math.Clamp(Row + dir, 0, Dests.Length - 1);
        }

        private static NavMapStepState Drive(FakeList list, NavMapLockStep step, int target, int maxFrames = 600)
        {
            double t = 0;
            var state = NavMapStepState.Idle;
            for (int f = 0; f < maxFrames; f++, t += 1.0 / 60.0)
            {
                list.Frame();
                var read = list.Read();
                step.Observe(read);
                state = step.Step(read, target, t, out int tap);
                if (state == NavMapStepState.OnTarget || state == NavMapStepState.NotInList) return state;
                list.Tap(tap);
            }
            return state;
        }

        [Test]
        public void ReachesARowBelowWithOneTapPerRow()
        {
            var list = new FakeList(new[] { 19, 2, 22, 21, 92, 49 });
            var step = new NavMapLockStep();
            Assert.That(Drive(list, step, 92), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(list.Row, Is.EqualTo(4));
            Assert.That(list.Taps, Is.EqualTo(4), "one Down per row, no extra taps");
        }

        [Test]
        public void NeverOvershootsWhenTapsLandLate()
        {
            // Taps that take 5 frames to show: a planner that taps every frame would queue taps past the row.
            var list = new FakeList(new[] { 19, 2, 22, 21, 92, 49 }, lag: 5);
            var step = new NavMapLockStep();
            Assert.That(Drive(list, step, 21), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(list.Row, Is.EqualTo(3));
            Assert.That(list.Taps, Is.EqualTo(3), "one tap in flight at a time");
            for (int f = 0; f < 10; f++) list.Frame(); // nothing queued behind it may land later
            Assert.That(list.Row, Is.EqualTo(3), "no late tap moved the cursor off the target");
        }

        [Test]
        public void GoesBackUpToALearnedRow()
        {
            var list = new FakeList(new[] { 19, 2, 22, 21, 92, 49 });
            var step = new NavMapLockStep();
            Assert.That(Drive(list, step, 49), Is.EqualTo(NavMapStepState.OnTarget));
            int before = list.Taps;
            Assert.That(Drive(list, step, 2), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(list.Row, Is.EqualTo(1));
            Assert.That(list.Taps - before, Is.EqualTo(4), "straight back up, the row was learned on the way down");
        }

        [Test]
        public void FindsADestinationAboveAStartInTheMiddle()
        {
            // The cursor starts mid-list (the script remembers it); the target is above and never seen.
            var list = new FakeList(new[] { 19, 2, 22, 21, 92, 49 }, row: 3);
            var step = new NavMapLockStep();
            Assert.That(Drive(list, step, 2), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(list.Row, Is.EqualTo(1));
        }

        [Test]
        public void ALockedDestinationIsNeverConfirmed()
        {
            // 258 is not in this save's list: after every row is seen the planner says so and stops tapping.
            var list = new FakeList(new[] { 19, 2, 22, 21 });
            var step = new NavMapLockStep();
            Assert.That(Drive(list, step, 258), Is.EqualTo(NavMapStepState.NotInList));
            Assert.That(step.AllRowsSeen, Is.True);
            int taps = list.Taps;
            var read = list.Read();
            step.Observe(read);
            Assert.That(step.Step(read, 258, 99.0, out int tap), Is.EqualTo(NavMapStepState.NotInList));
            Assert.That(tap, Is.EqualTo(0), "no tap once the list is known not to hold it");
            Assert.That(list.Taps, Is.EqualTo(taps));
        }

        [Test]
        public void AlreadyOnTargetSendsNothing()
        {
            var list = new FakeList(new[] { 19, 2, 22 }, row: 2);
            var step = new NavMapLockStep();
            var read = list.Read();
            step.Observe(read);
            Assert.That(step.Step(read, 22, 0, out int tap), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(tap, Is.EqualTo(0));
        }

        [Test]
        public void ALostTapIsSentAgainAfterTheRetapWindow()
        {
            var list = new FakeList(new[] { 19, 2, 22 });
            var step = new NavMapLockStep();
            var read = list.Read();
            step.Observe(read);
            step.Step(read, 22, 0.0, out int first);
            Assert.That(first, Is.EqualTo(NavMapLockStep.DownScan));
            // The game dropped it (a fade): the cursor did not move.
            step.Observe(read);
            step.Step(read, 22, 0.1, out int early);
            Assert.That(early, Is.EqualTo(0), "no second tap while the first may still land");
            step.Observe(read);
            step.Step(read, 22, NavMapLockStep.RetapSeconds + 0.05, out int again);
            Assert.That(again, Is.EqualTo(NavMapLockStep.DownScan), "sent again after the retap window");
        }

        [Test]
        public void ABusyKeyHoldsTheNextTapWithoutStartingTheRetapWait()
        {
            // live-chain-8: the cursor moves on the first update a tap is held, while the key is still held (2 updates)
            // and then in its release gap (2 more). A tap asked for then is refused by the input (TapUpdatesIfIdle); if
            // the lock-step counts it as sent, it waits the whole retap window for a row that never comes: 0.6 s a row,
            // 13 rows in the 8 s the board then gave a drive. While the keys are busy it must ask for nothing.
            var step = new NavMapLockStep();
            var r0 = new NavMapRead(true, 0, 3, 19);
            step.Observe(r0);
            Assert.That(step.Step(r0, 21, 0.0, out int first, keysFree: true), Is.EqualTo(NavMapStepState.Moving));
            Assert.That(first, Is.EqualTo(NavMapLockStep.DownScan));
            var r1 = new NavMapRead(true, 1, 3, 2); // moved on the hold's first update; the key is still busy
            step.Observe(r1);
            Assert.That(step.Step(r1, 21, 0.04, out int busy, keysFree: false), Is.EqualTo(NavMapStepState.Moving));
            Assert.That(busy, Is.EqualTo(0), "no tap while the keys are busy: the input would refuse it");
            step.Observe(r1);
            Assert.That(step.Step(r1, 21, 0.14, out int next, keysFree: true), Is.EqualTo(NavMapStepState.Moving));
            Assert.That(next, Is.EqualTo(NavMapLockStep.DownScan),
                "the next row's tap goes as soon as the keys are free, not a retap window later");
        }

        [Test]
        public void AReadOfAnotherLengthIsNotThisList()
        {
            // The game's Yes/No question reuses the script's cursor variables (row 0..1 of last row 1, v18[row] still the
            // list's table; live-chain-7): such a read neither teaches the lock-step nor moves it. A new list (a place
            // found since, another save) comes only through Reset, which the board does whenever the game leaves its list.
            var step = new NavMapLockStep();
            step.Observe(new NavMapRead(true, 0, 3, 19));
            step.Observe(new NavMapRead(true, 1, 3, 2));
            var answers = new NavMapRead(true, 0, 1, 19);
            step.Observe(answers);
            Assert.That(step.RowOf(2), Is.EqualTo(1), "the question's read unlearned the list");
            Assert.That(step.RowOf(19), Is.EqualTo(0));
            Assert.That(step.Step(answers, 19, 0, out int tap), Is.EqualTo(NavMapStepState.Idle),
                "never on target on the question's read: its row 0 is the question's cursor, not the list's");
            Assert.That(tap, Is.EqualTo(0));
            var stray = new NavMapRead(true, 1, 2, 22); // another length naming another destination on a learned row
            step.Observe(stray);
            Assert.That(step.RowOf(2), Is.EqualTo(1), "a read of another length taught the list's row 1");
            Assert.That(step.RowOf(22), Is.EqualTo(-1));
            var longer = new NavMapRead(true, 0, 5, 19);
            step.Observe(longer);
            Assert.That(step.RowOf(2), Is.EqualTo(1), "a longer read before a Reset is not this list either");
            step.Reset();
            step.Observe(longer);
            Assert.That(step.RowOf(2), Is.EqualTo(-1), "after a Reset the next list is learned afresh");
            Assert.That(step.RowOf(19), Is.EqualTo(0));
        }

        [Test]
        public void InactiveReadsDoNothing()
        {
            var step = new NavMapLockStep();
            var off = new NavMapRead(false, 0, 0, 0);
            step.Observe(off);
            Assert.That(step.Step(off, 19, 0, out int tap), Is.EqualTo(NavMapStepState.Idle));
            Assert.That(tap, Is.EqualTo(0));
            var on = new NavMapRead(true, 0, 3, 19);
            Assert.That(step.Step(on, 0, 0, out tap), Is.EqualTo(NavMapStepState.Idle), "no target, no taps");
            Assert.That(tap, Is.EqualTo(0));
        }

        private static byte[] Ids(params int[] dests)
        {
            var b = new byte[64];
            for (int i = 0; i < dests.Length; i++) b[i] = (byte)dests[i];
            return b;
        }

        [Test]
        public void ATaughtListGoesStraightToARowAbove()
        {
            // Lane B463b: the whole list read at once. The cursor sits on row 4 and the target (row 1) was never seen:
            // row by row the lock-step would explore down first; taught, it goes straight up, one tap a row.
            int[] dests = { 19, 2, 22, 21, 16, 26 }; // real destination ids (1..26): Teach checks them
            var list = new FakeList(dests, row: 4);
            var step = new NavMapLockStep();
            var read = list.Read();
            step.Observe(read);
            Assert.That(step.Teach(read, Ids(dests), dests.Length), Is.True);
            Assert.That(step.AllRowsSeen, Is.True);
            Assert.That(step.RowOf(2), Is.EqualTo(1));
            Assert.That(Drive(list, step, 2), Is.EqualTo(NavMapStepState.OnTarget));
            Assert.That(list.Taps, Is.EqualTo(3), "three Ups, no exploring below");
        }

        [Test]
        public void ATaughtListRefusesAMissingPlaceWithoutATap()
        {
            int[] dests = { 19, 2, 22, 21 };
            var list = new FakeList(dests, row: 2);
            var step = new NavMapLockStep();
            var read = list.Read();
            step.Observe(read);
            Assert.That(step.Teach(read, Ids(dests), dests.Length), Is.True);
            Assert.That(step.Step(read, 9, 0, out int tap), Is.EqualTo(NavMapStepState.NotInList));
            Assert.That(tap, Is.EqualTo(0), "known at once: no walk through the list");
        }

        [Test]
        public void TeachIgnoresAListThatDisagreesWithTheRead()
        {
            int[] dests = { 19, 2, 22, 21 };
            var read = new NavMapRead(true, 1, 3, 2);
            var step = new NavMapLockStep();
            Assert.That(step.Teach(read, Ids(19, 2, 22), 3), Is.False, "another length than the cursor's list");
            Assert.That(step.Teach(read, Ids(19, 5, 22, 21), 4), Is.False, "the cursor's row holds another id");
            Assert.That(step.Teach(read, Ids(19, 2, 0, 21), 4), Is.False, "a row out of 1..26");
            Assert.That(step.Teach(read, Ids(19, 2, 27, 21), 4), Is.False, "a row out of 1..26");
            Assert.That(step.Teach(read, null, 4), Is.False);
            Assert.That(step.Teach(read, Ids(dests), 0), Is.False);
            Assert.That(step.Teach(default, Ids(dests), 4), Is.False, "an inactive read");
            Assert.That(step.AllRowsSeen, Is.False, "nothing was taught");
            // The list being learned has 4 rows: the question's 2-row read is not it, so its list teaches nothing.
            step.Observe(read);
            var question = new NavMapRead(true, 0, 1, 19);
            Assert.That(step.Teach(question, Ids(19, 2), 2), Is.False);
            Assert.That(step.Teach(read, Ids(dests), 4), Is.True);
            Assert.That(step.DestOf(3), Is.EqualTo(21));
        }

        [Test]
        public void ExploresUpwardFromTheLastRow()
        {
            // The target is unknown and the cursor sits on the last row: explore upward, never Down past the end.
            var step = new NavMapLockStep();
            var read = new NavMapRead(true, 3, 3, 21);
            step.Observe(read);
            step.Step(read, 92, 0, out int tap);
            Assert.That(tap, Is.EqualTo(NavMapLockStep.UpScan));
        }
    }
}
