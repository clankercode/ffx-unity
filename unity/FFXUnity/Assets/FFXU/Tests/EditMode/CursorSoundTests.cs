#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B476 (menu-cursor-sound): one cursor sound per move the player makes. The rule itself
    /// (<see cref="CursorWalk"/>), the quiet taps of <see cref="GameInput"/>, and the walkers that are not
    /// <c>NextScan</c> drivers (MenuList, AimWalk). The drivers' own tests are the <c>_OneCursorSoundPerWalk</c> copies of
    /// their walk tests.
    /// </summary>
    public sealed class CursorSoundTests
    {
        private const int Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, Confirm = 0x1c;

        [Test]
        public void TheFirstAnsweredDirectionTapSoundsAndTheWalksOthersAreQuiet()
        {
            var w = new CursorWalk();
            w.Begin();
            w.Observe(0);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Down)), Is.False, "the first tap of a move sounds");
            w.Observe(1);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Down)), Is.True, "the game moved: the rest of the walk is quiet");
            w.Observe(2);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Up)), Is.True);
        }

        [Test]
        public void ATapTheGameDidNotAnswerIsNotTheMove()
        {
            var w = new CursorWalk();
            w.Begin();
            w.Observe(5);
            Assert.That(w.Quiet(true), Is.False);
            w.Observe(5);
            Assert.That(w.Quiet(true), Is.False, "the game did not take the first tap: the next one sounds");
            w.Observe(6);
            Assert.That(w.Quiet(true), Is.True);
        }

        [Test]
        public void ConfirmAndCancelAreNeverQuietEvenAfterTheCursorMoved()
        {
            var w = new CursorWalk();
            w.Begin();
            w.Observe(0);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Confirm)), Is.False);
            w.Observe(3);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Confirm)), Is.False);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Down)), Is.False, "no direction tap was answered yet: this one sounds");
        }

        [Test]
        public void AMoveThePlayerSeesOnAnotherPageStillCountsOnce()
        {
            // a tab key (a direction tap), then Confirm opens the list: the walk has sounded
            var w = new CursorWalk();
            w.Begin();
            w.Observe(0, 0);
            Assert.That(w.Quiet(true), Is.False);
            w.Observe(1, 0);
            Assert.That(w.Quiet(CursorWalk.MovesCursor(Confirm)), Is.False);
            w.Observe(1, 1);
            Assert.That(w.Quiet(true), Is.True, "the page changed after the direction tap: the move has sounded");
        }

        [Test]
        public void ANewWalkSoundsAgain()
        {
            var w = new CursorWalk();
            w.Begin();
            w.Observe(0);
            w.Quiet(true);
            w.Observe(1);
            Assert.That(w.Quiet(true), Is.True);
            w.Begin();
            w.Observe(1);
            Assert.That(w.Quiet(true), Is.False, "the player's next move is a new walk");
        }

        [Test]
        public void MovesCursorIsTheFourDirectionKeys()
        {
            Assert.That(CursorWalk.MovesCursor(Up) && CursorWalk.MovesCursor(Down) && CursorWalk.MovesCursor(Left) && CursorWalk.MovesCursor(Right), Is.True);
            Assert.That(CursorWalk.MovesCursor(Confirm) || CursorWalk.MovesCursor(0x1d), Is.False);
        }

        [Test]
        public void AQueuedQuietTapIsFedQuietAndTheOthersSound()
        {
            var input = new GameInput();
            input.TapUpdates(Down, 2);
            input.TapUpdates(Down, 2, quiet: true);
            input.TapUpdates(Down, 2, quiet: true);
            double now = 1.0;
            var fed = new List<bool>();
            for (uint update = 10; update <= 18; update += 2)
            {
                now += 0.02;
                input.StepPacedTap(Down, update, now, focused: true, paused: false, out bool quiet);
                if (update % 4 == 2) fed.Add(quiet); // the update after each hold began (10, 14, 18)
            }
            Assert.That(fed, Is.EqualTo(new[] { false, true, true }));
        }

        [Test]
        public void AQuietTapQueuedWhileTheKeyIsIdleIsFedQuiet()
        {
            var input = new GameInput();
            Assert.That(input.TapUpdatesIfIdle(Down, 2, quiet: true, now: 1.0), Is.True, "the key is idle: queued");
            Assert.That(input.TapUpdatesIfIdle(Down, 2, quiet: true, now: 1.0), Is.False, "the key is busy: nothing more is queued");
            input.StepPacedTap(Down, 10, 1.02, focused: true, paused: false, out bool quiet);
            Assert.That(quiet, Is.True, "the idle tap is fed quiet");
        }

        [Test]
        public void AClearedTapQueueForgetsItsQuietTaps()
        {
            var input = new GameInput();
            input.TapUpdates(Down, 2, quiet: true);
            input.ClearTap(Down);
            input.TapUpdates(Down, 2);
            input.StepPacedTap(Down, 10, 1.0, focused: true, paused: false, out bool first);
            input.StepPacedTap(Down, 12, 1.02, focused: true, paused: false, out bool quiet);
            Assert.That(first || quiet, Is.False, "the tap left is an ordinary one");
        }

        [Test]
        public void MenuListWalkOfFourRowsSoundsOnce()
        {
            var root = new VisualElement();
            var list = new MenuList(root, "rows", false);
            list.SetColumns(1);
            list.Total = 40;
            list.Base = 0;
            list.AbsoluteCursor = 0;
            list.SelectGameRow(4, confirm: false, now: 1.0);

            uint update = 10;
            double now = 1.0;
            var fed = new List<bool>();
            for (int tick = 0; tick < 40 && list.Pending >= 0; tick++)
            {
                update += 6;
                now += 0.1;
                int scan = list.NextPumpScan(update, now, blocked: false, out bool quiet);
                if (scan == 0) continue;
                Assert.That(scan, Is.EqualTo(Down));
                fed.Add(quiet);
                list.AbsoluteCursor++;
            }
            Assert.That(list.AbsoluteCursor, Is.EqualTo(4), "reached the row");
            Assert.That(fed, Is.EqualTo(new[] { false, true, true, true }), "one cursor sound for the four taps");
        }

        [Test]
        public void AimWalkToAFarBattlerSoundsOnce()
        {
            var aim = new AimWalk();
            aim.Aim(3, confirm: false, now: 1.0);
            uint update = 100;
            double now = 1.0;
            var fed = new List<bool>();
            for (int cursor = 0; cursor < 3; cursor++)
            {
                int key = aim.Tick(picking: true, character: cursor, count: 8, side: 0, mask: 1u << cursor, switchable: false, listed: true,
                    cursorType: 0, update, now, out bool quiet);
                Assert.That(key, Is.EqualTo(Down));
                fed.Add(quiet);
                update += 6;
                now += 0.2;
            }
            Assert.That(aim.Tick(picking: true, character: 3, count: 8, side: 0, mask: 8, switchable: false, listed: true,
                cursorType: 0, update, now, out bool _), Is.EqualTo(0), "arrived without confirming");
            Assert.That(fed, Is.EqualTo(new[] { false, true, true }), "one cursor sound for the three taps");
        }

        [Test]
        public void AWalkOfTheCursorAllocatesNothing()
        {
            // Lane B476 review: the steady state. Four walks of four rows inside one window: CursorWalk, MenuList's
            // pump and GameInput's queue of the taps allocate nothing.
            var root = new VisualElement();
            var list = new MenuList(root, "rows", false);
            list.SetColumns(1);
            list.Total = 400;
            list.Base = 0;
            list.AbsoluteCursor = 0;
            var input = new GameInput();
            uint update = 10;
            double now = 1.0;
            void Walk4()
            {
                list.SelectGameRow(list.AbsoluteCursor + 4, confirm: false, now: now);
                for (int tick = 0; tick < 20 && list.Pending >= 0; tick++)
                {
                    update += 6;
                    now += 0.1;
                    int scan = list.NextPumpScan(update, now, blocked: false, out bool quiet);
                    if (scan == 0) continue;
                    input.TapUpdates(scan, 2, quiet);
                    input.StepPacedTap(scan, update, now, focused: true, paused: false, out _);
                    list.AbsoluteCursor++;
                }
            }
            Walk4();
            AllocCounter.ResetSourceForTest();
            Assert.That(AllocCounter.Available, Is.True, "AllocCounter must be available in EditMode");
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 4; i++) Walk4();
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0), "four walks of four rows, steady state");
            Assert.That(list.AbsoluteCursor, Is.EqualTo(20), "the walks ran");
        }
    }
}
