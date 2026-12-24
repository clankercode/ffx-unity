// FFXU (lane B463a, airship-world-map): the board's hand-off rules with the game's destination list
// (METHOD.md step 3): shown only on the list, the player's input held only while the board is up, the game's
// cursor driven to the chosen row before one Confirm, the game's own question left to the player, and a locked
// or lost pick returning to the board instead of confirming anything.
using FFXU.Runtime;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AirshipMapBoardFlowTests
    {
        private static readonly int[] Rows = { 19, 2, 22, 21, 92, 49 };

        private static NavMapRead At(int row) => new NavMapRead(true, row, Rows.Length - 1, Rows[row]);

        private static BoardFacts List(int row) => new BoardFacts(true, true, false, At(row));

        [Test]
        public void TheBoardShowsOnlyOnTheGamesList()
        {
            var flow = new NavMapBoardFlow();
            var a = flow.Tick(new BoardFacts(true, false, false, default), 0);
            Assert.That(a.ShowBoard, Is.False, "the NavMap's main buttons: no board");
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
            a = flow.Tick(List(0), 0.1);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(a.ShowBoard && a.HoldInput, Is.True, "on the list: shown, and the player's input held");
            Assert.That(a.TapScan, Is.EqualTo(0));
            a = flow.Tick(new BoardFacts(false, false, false, default), 0.2);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off), "leaving the room ends it");
            Assert.That(a.ShowBoard || a.HoldInput, Is.False);
        }

        [Test]
        public void APickDrivesTheCursorThenConfirmsOnceAndLetsGo()
        {
            var flow = new NavMapBoardFlow();
            int row = 0;
            flow.Tick(List(row), 0);
            Assert.That(flow.Choose(21), Is.True);
            int downs = 0, confirms = 0;
            BoardAction a = default;
            for (int f = 1; f < 200 && flow.Phase == BoardPhase.Driving; f++)
            {
                a = flow.Tick(List(row), f / 60.0);
                if (a.TapScan == NavMapLockStep.DownScan) { downs++; row++; }
                if (a.TapScan == NavMapBoardFlow.ConfirmScan) confirms++;
                if (flow.Phase == BoardPhase.Driving) Assert.That(a.HoldInput, Is.True, "held while driving");
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(row, Is.EqualTo(3), "the game's cursor sits on destination 21's row");
            Assert.That(downs, Is.EqualTo(3));
            Assert.That(confirms, Is.EqualTo(1), "exactly one Confirm, sent on the target row");
            Assert.That(a.ShowBoard || a.HoldInput, Is.False, "the game's own question gets the screen and the player's input");
        }

        [Test]
        public void NoOnTheGamesQuestionReturnsToTheBoard()
        {
            var flow = new NavMapBoardFlow();
            flow.Tick(List(2), 0);
            flow.Choose(22);
            flow.Tick(List(2), 0.02); // already on the row: Confirm
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            var asked = new BoardFacts(true, true, true, At(2));
            var a = flow.Tick(asked, 0.3);
            Assert.That(a.ShowBoard || a.HoldInput || a.TapScan != 0, Is.False, "nothing from the board while the game asks");
            a = flow.Tick(List(2), 1.0); // the player said No: the question is gone, the list remains
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(a.ShowBoard && a.HoldInput, Is.True);
            Assert.That(flow.TargetDest, Is.EqualTo(0));
        }

        [Test]
        public void YesOnTheGamesQuestionLeavesTheRoomAndEndsTheBoard()
        {
            var flow = new NavMapBoardFlow();
            flow.Tick(List(0), 0);
            flow.Choose(19);
            flow.Tick(List(0), 0.02);
            flow.Tick(new BoardFacts(true, true, true, At(0)), 0.3);
            var a = flow.Tick(new BoardFacts(false, false, false, default), 2.0); // the map change
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
            Assert.That(a.TapScan, Is.EqualTo(0));
        }

        [Test]
        public void ALockedDestinationNeverConfirms()
        {
            var flow = new NavMapBoardFlow();
            int row = 0;
            flow.Tick(List(row), 0);
            Assert.That(flow.Choose(258), Is.True);
            int confirms = 0;
            for (int f = 1; f < 400 && flow.Phase == BoardPhase.Driving; f++)
            {
                var a = flow.Tick(List(row), f / 60.0);
                if (a.TapScan == NavMapLockStep.DownScan) row++;
                if (a.TapScan == NavMapLockStep.UpScan) row--;
                if (a.TapScan == NavMapBoardFlow.ConfirmScan) confirms++;
            }
            Assert.That(confirms, Is.EqualTo(0));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board), "back to the board, not stuck");
            Assert.That(flow.LastRefusal, Does.Contain("not in the game's list"));
        }

        [Test]
        public void ALostConfirmReturnsToTheBoardAfterTheWait()
        {
            var flow = new NavMapBoardFlow();
            flow.Tick(List(1), 0);
            flow.Choose(2);
            flow.Tick(List(1), 0.02);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            flow.Tick(List(1), 1.0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), "still waiting for the question");
            flow.Tick(List(1), 0.02 + NavMapBoardFlow.AskWaitSeconds + 0.1);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(flow.LastRefusal, Does.Contain("did not ask"));
        }

        [Test]
        public void CancelSendsOneCancelAndTheBoardEndsWithTheList()
        {
            var flow = new NavMapBoardFlow();
            flow.Tick(List(0), 0);
            flow.Cancel();
            var a = flow.Tick(List(0), 0.02);
            Assert.That(a.TapScan, Is.EqualTo(NavMapBoardFlow.CancelScan));
            a = flow.Tick(List(0), 0.04);
            Assert.That(a.TapScan, Is.EqualTo(0), "one Cancel only");
            a = flow.Tick(new BoardFacts(true, false, false, default), 0.3); // the game left its list
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
            Assert.That(a.HoldInput, Is.False, "input goes back to the player on the main buttons");
        }

        /// <summary>
        /// The game's Yes/No question reuses the list's cursor variables: row 0..1 of last row 1, and v18[row] still
        /// the list's table, so row 0 names the list's first destination (live-chain-6/7: "row=0 last=1 dest=16").
        /// </summary>
        private static readonly NavMapRead Answers = new NavMapRead(true, 0, 1, Rows[0]);

        /// <summary>The list's layers up and the question's layer (29) not shown, but the read already its answers.</summary>
        private static BoardFacts Lag(in NavMapRead read) => new BoardFacts(true, true, false, read);

        private static void DriveTo(NavMapBoardFlow flow, ref int row, ref double t)
        {
            for (int f = 0; f < 200 && flow.Phase == BoardPhase.Driving; f++)
            {
                t += 1.0 / 60.0;
                var a = flow.Tick(List(row), t);
                if (a.TapScan == NavMapLockStep.DownScan) row++;
                else if (a.TapScan == NavMapLockStep.UpScan) row--;
            }
        }

        [Test]
        public void TheQuestionsReadBeforeItShowsDoesNotUnlearnTheList()
        {
            // live-chain-7: the question showed 0.11 s after Confirm, and in those frames the read was already its answers
            // while layer 29 was not yet in the snapshot. The rows learned on the way down must survive.
            var flow = new NavMapBoardFlow();
            int row = 0;
            double t = 0;
            flow.Tick(List(row), t);
            Assert.That(flow.Choose(21), Is.True);
            DriveTo(flow, ref row, ref t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(flow.LockStep.RowOf(21), Is.EqualTo(3));
            for (int i = 0; i < 7; i++) flow.Tick(Lag(Answers), t += 1.0 / 60.0);
            flow.Tick(new BoardFacts(true, true, true, default), t += 0.1);
            Assert.That(flow.LockStep.RowOf(21), Is.EqualTo(3), "the question's read before it showed unlearned the list");
            Assert.That(flow.LockStep.RowOf(2), Is.EqualTo(1));
            Assert.That(flow.LockStep.RowOf(19), Is.EqualTo(0));
        }

        [Test]
        public void TheBoardComesBackOnlyOnTheListsOwnRead()
        {
            // After No the question's read can linger a frame or two with layer 29 gone: the board waits for the list's
            // own read (its length), shows nothing and holds nothing meanwhile, and gives up to Off after the wait.
            var flow = new NavMapBoardFlow();
            flow.Tick(List(2), 0);
            flow.Choose(22);
            flow.Tick(List(2), 0.02);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            flow.Tick(new BoardFacts(true, true, true, default), 0.3);
            var a = flow.Tick(Lag(Answers), 0.5);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), "the answers' read is not the list");
            Assert.That(a.ShowBoard || a.HoldInput || a.TapScan != 0, Is.False);
            a = flow.Tick(List(2), 0.55);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(a.ShowBoard && a.HoldInput, Is.True);
            Assert.That(flow.LockStep.RowOf(22), Is.EqualTo(2));

            var stuck = new NavMapBoardFlow();
            stuck.Tick(List(2), 0);
            stuck.Choose(22);
            stuck.Tick(List(2), 0.02);
            stuck.Tick(new BoardFacts(true, true, true, default), 0.3);
            stuck.Tick(Lag(Answers), 0.5);
            stuck.Tick(Lag(Answers), 0.5 + NavMapBoardFlow.AskWaitSeconds + 0.1);
            Assert.That(stuck.Phase, Is.EqualTo(BoardPhase.Off), "the list's read never came back: Off, not stuck");
        }

        [Test]
        public void AQuestionReadNeverConfirms()
        {
            // On the answers' read, row 0 names the list's first destination (19): that is the question's cursor, so a
            // pick of 19 must not Confirm on it, only on the list's own row 0.
            var flow = new NavMapBoardFlow();
            int row = 3;
            double t = 0;
            flow.Tick(List(row), t);
            Assert.That(flow.Choose(19), Is.True);
            for (int f = 0; f < 30; f++)
            {
                var a = flow.Tick(Lag(Answers), t += 1.0 / 60.0);
                Assert.That(a.TapScan, Is.Not.EqualTo(NavMapBoardFlow.ConfirmScan), "frame " + f);
                Assert.That(a.TapScan, Is.EqualTo(0), "no taps on a read that is not the list's");
            }
            DriveTo(flow, ref row, ref t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(row, Is.EqualTo(0), "Confirm on the list's own row 0");
        }

        [Test]
        public void AStrayReadBeforeTheListDoesNotBecomeIt()
        {
            // Before the list (the NavMap's main buttons) the cursor variables may read as a list of another length; that
            // read must not become the list the board drives: the list's own read, Off or on the board, starts it afresh.
            var flow = new NavMapBoardFlow();
            flow.Tick(new BoardFacts(true, false, false, new NavMapRead(true, 1, 2, 5)), 0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
            int row = 0;
            double t = 0.1;
            flow.Tick(List(row), t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(flow.Choose(92), Is.True);
            DriveTo(flow, ref row, ref t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(row, Is.EqualTo(4));
        }

        [Test]
        public void ABoardThatTookAStrayReadLearnsTheList()
        {
            // The board took the list on a read that was not the list's (the answers, layer 29 not yet seen): on the board,
            // with no pick in flight, the list's own read of another length starts the list afresh, so picks still work.
            var flow = new NavMapBoardFlow();
            flow.Tick(Lag(Answers), 0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            int row = 0;
            double t = 0.1;
            flow.Tick(List(row), t);
            Assert.That(flow.Choose(92), Is.True);
            DriveTo(flow, ref row, ref t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), flow.LastRefusal);
            Assert.That(row, Is.EqualTo(4));
        }

        /// <summary>
        /// The game's list and input the way live-chain-8 showed them: a tap is taken only while the Up/Down keys are
        /// free (TapUpdatesIfIdle), moves the cursor <c>moveAfter</c> later (the hold's first update) and keeps the keys
        /// busy for <c>busyFor</c> (held 2 updates, released 2).
        /// </summary>
        private sealed class PacedList
        {
            private readonly int[] _dests;
            private readonly double _busyFor, _moveAfter;
            private double _busyUntil = double.NegativeInfinity, _moveAt = double.NaN;
            private int _moveDir;
            public int Row, Sent, Refused, StopAtRow = -1;
            /// <summary>Every tap moves the cursor between rows 0 and 1, whichever way it was sent (a cursor that moves
            /// but never gets anywhere).</summary>
            public bool Toggle;

            public PacedList(int count, double busyFor, double moveAfter)
            {
                _dests = new int[count];
                for (int i = 0; i < count; i++) _dests[i] = i + 1; // destination ids 1..count, one per row
                _busyFor = busyFor;
                _moveAfter = moveAfter;
            }

            public int LastRow => _dests.Length - 1;
            public int DestAt(int row) => _dests[row];

            public BoardFacts Facts(double now)
            {
                if (!double.IsNaN(_moveAt) && now >= _moveAt)
                {
                    _moveAt = double.NaN;
                    if (Toggle) Row = Row == 0 ? 1 : 0;
                    else if (Row != StopAtRow) Row = System.Math.Clamp(Row + _moveDir, 0, LastRow);
                }
                return new BoardFacts(true, true, false, new NavMapRead(true, Row, LastRow, _dests[Row]), now >= _busyUntil);
            }

            public void Tap(int scan, double now)
            {
                if (scan != NavMapLockStep.DownScan && scan != NavMapLockStep.UpScan) return;
                if (now < _busyUntil) { Refused++; return; }
                Sent++;
                _busyUntil = now + _busyFor;
                _moveAt = now + _moveAfter;
                _moveDir = scan == NavMapLockStep.DownScan ? 1 : -1;
            }
        }

        /// <summary>Picks <paramref name="dest"/> and ticks at 60 fps until the drive ends; the seconds it took.</summary>
        private static double DrivePaced(NavMapBoardFlow flow, PacedList list, int dest, double limit = 60)
        {
            double t = 0;
            flow.Tick(list.Facts(t), t);
            Assert.That(flow.Choose(dest), Is.True);
            double start = t;
            while (flow.Phase == BoardPhase.Driving && t < limit)
            {
                t += 1.0 / 60.0;
                var a = flow.Tick(list.Facts(t), t);
                list.Tap(a.TapScan, t);
            }
            return t - start;
        }

        [Test]
        public void ALongListIsDrivenAtTheInputsPace()
        {
            // live-chain-8: 24 rows, the pick on row 17 of an unexplored list; the drive gave up on row 14 after 8 s,
            // 0.6 s a row, because each next tap was asked for while the last one was still held and then waited the
            // retap window. At the input's own pace (4 updates a tap) the row is reached in a fraction of that.
            var flow = new NavMapBoardFlow();
            var list = new PacedList(24, busyFor: 4 / 30.0, moveAfter: 1 / 30.0);
            int target = 21;
            double took = DrivePaced(flow, list, list.DestAt(target));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), flow.LastRefusal);
            Assert.That(list.Row, Is.EqualTo(target));
            Assert.That(list.Refused, Is.EqualTo(0), "no tap asked for while the keys were busy");
            Assert.That(list.Sent, Is.EqualTo(target), "one tap a row");
            Assert.That(took, Is.LessThan(target * NavMapLockStep.RetapSeconds / 2),
                $"{took:F2} s for {target} rows: the drive waited on retaps, not on the input");
        }

        [Test]
        public void ASlowButMovingCursorIsNotGivenUpOn()
        {
            // A slow game (0.45 s a row) takes longer over a long list than any fixed limit fit for a fast one; the drive
            // gives up only when the cursor stops moving.
            var flow = new NavMapBoardFlow();
            var list = new PacedList(24, busyFor: 0.45, moveAfter: 0.4);
            double took = DrivePaced(flow, list, list.DestAt(23));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), flow.LastRefusal);
            Assert.That(list.Row, Is.EqualTo(23));
            Assert.That(took, Is.GreaterThan(8.0), "the case: longer than the old fixed 8 s limit");
        }

        [Test]
        public void ACursorThatStopsMovingIsGivenUpOn()
        {
            // The cursor stops on row 5 (the game took its input away): back to the board with a refusal once it has not
            // moved for DriveStallSeconds, not before, and never a Confirm.
            var flow = new NavMapBoardFlow();
            var list = new PacedList(24, busyFor: 4 / 30.0, moveAfter: 1 / 30.0) { StopAtRow = 5 };
            double t = 0, stoppedAt = double.NaN;
            flow.Tick(list.Facts(t), t);
            Assert.That(flow.Choose(list.DestAt(20)), Is.True);
            while (flow.Phase == BoardPhase.Driving && t < 60)
            {
                t += 1.0 / 60.0;
                var f = list.Facts(t);
                if (double.IsNaN(stoppedAt) && list.Row == 5) stoppedAt = t;
                var a = flow.Tick(f, t);
                Assert.That(a.TapScan, Is.Not.EqualTo(NavMapBoardFlow.ConfirmScan));
                list.Tap(a.TapScan, t);
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(flow.LastRefusal, Does.Contain("did not reach destination 21"));
            Assert.That(t - stoppedAt, Is.GreaterThanOrEqualTo(NavMapBoardFlow.DriveStallSeconds - 0.02), "not before the stall time");
            Assert.That(t - stoppedAt, Is.LessThan(NavMapBoardFlow.DriveStallSeconds + 0.1), "given up once the stall time passed");

            var never = new NavMapBoardFlow();
            var dead = new PacedList(24, busyFor: 4 / 30.0, moveAfter: 1 / 30.0) { StopAtRow = 0 };
            double took = DrivePaced(never, dead, dead.DestAt(20));
            Assert.That(never.Phase, Is.EqualTo(BoardPhase.Board), "a cursor that never moves is given up on");
            Assert.That(took, Is.LessThan(NavMapBoardFlow.DriveStallSeconds + 0.1));
        }

        [Test]
        public void ACursorThatMovesButNeverArrivesIsGivenUpOn()
        {
            // No list needs more row moves than down to its end and back up to its top: a cursor that keeps moving past
            // that is not going to the row (here it bounces between rows 0 and 1), so the drive ends, never confirming.
            var flow = new NavMapBoardFlow();
            var list = new PacedList(24, busyFor: 4 / 30.0, moveAfter: 1 / 30.0) { Toggle = true };
            DrivePaced(flow, list, list.DestAt(20));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board), "not still driving: " + flow.LastRefusal);
            Assert.That(flow.LastRefusal, Does.Contain("did not reach destination 21"));
            Assert.That(list.Sent, Is.LessThanOrEqualTo(2 * 24 + 3), "no more taps than a walk down and back up");
        }

        [Test]
        public void BackAbortsADriveWithOneCancelAndNoConfirm()
        {
            // Review: the board claims Esc while Driving (the host's claim covers Board and Driving), but Cancel()
            // used to do nothing outside Board, so no back control could stop a drive: the player waited out the
            // stall or the move cap, with input held. Back during a drive abandons it with one Cancel (the game's
            // list closes as the board's own Cancel does) and never touches Confirm.
            var flow = new NavMapBoardFlow();
            int row = 0;
            double t = 0;
            flow.Tick(List(row), t);
            Assert.That(flow.Choose(22), Is.True);
            // one Down into the drive
            var a = flow.Tick(List(row), t += 1.0 / 60);
            if (a.TapScan == NavMapLockStep.DownScan) row++;
            flow.Cancel();
            var cancels = 0;
            for (int f = 0; f < 10; f++)
            {
                a = flow.Tick(List(row), t += 1.0 / 60);
                Assert.That(a.TapScan, Is.Not.EqualTo(NavMapBoardFlow.ConfirmScan), "never confirms after backing out");
                if (a.TapScan == NavMapBoardFlow.CancelScan) cancels++;
            }
            Assert.That(cancels, Is.EqualTo(1), "the abandoned drive sends exactly one Cancel");
            a = flow.Tick(new BoardFacts(true, false, false, default), t + 0.3); // the game left its list
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
            Assert.That(a.HoldInput, Is.False, "input goes back to the player on the main buttons");
        }

        /// <summary>A list of real destination ids (1..26, the whole-list read checks them).</summary>
        private static readonly int[] IdRows = { 19, 2, 22, 21, 16, 26 };

        private static BoardFacts ListWithIds(int row)
        {
            var ids = new byte[64];
            for (int i = 0; i < IdRows.Length; i++) ids[i] = (byte)IdRows[i];
            var read = new NavMapRead(true, row, IdRows.Length - 1, IdRows[row]);
            return new BoardFacts(true, true, false, read, true, ids, IdRows.Length);
        }

        [Test]
        public void TheGamesWholeListRefusesAMissingPlaceAtOnce()
        {
            // Lane B463b: with the game's whole list read, a place it lacks goes back to the board on the next frame,
            // with no tap: the player never watches the cursor walk the list for nothing.
            var flow = new NavMapBoardFlow();
            flow.Tick(ListWithIds(2), 0);
            Assert.That(flow.Choose(9), Is.True);
            var a = flow.Tick(ListWithIds(2), 1 / 60.0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(a.TapScan, Is.EqualTo(0));
            Assert.That(flow.LastRefusal, Does.Contain("not in the game's list"));
        }

        [Test]
        public void TheGamesWholeListDrivesStraightToTheRow()
        {
            var flow = new NavMapBoardFlow();
            int row = 5, ups = 0, downs = 0;
            flow.Tick(ListWithIds(row), 0);
            Assert.That(flow.Choose(2), Is.True);
            for (int f = 1; f < 200 && flow.Phase == BoardPhase.Driving; f++)
            {
                var a = flow.Tick(ListWithIds(row), f / 60.0);
                if (a.TapScan == NavMapLockStep.UpScan) { ups++; row--; }
                if (a.TapScan == NavMapLockStep.DownScan) { downs++; row++; }
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(row, Is.EqualTo(1));
            Assert.That((ups, downs), Is.EqualTo((4, 0)), "straight up from the last row");
        }

        // ---- lane menu-instant-select: a pick is one selection in the game's list ----

        /// <summary>The game's list of 24 rows (destination ids 1..24 but 12, then 26), read whole, with the native side's
        /// answer to a selection a few frames later.</summary>
        private sealed class JumpList
        {
            private readonly byte[] _ids = new byte[64];
            public const int Rows = 24;
            public int Row, Keys, Jumps, Confirms, Cancels;
            public bool Refuses, Asks;
            private int _asked = -1, _wait, _closing;

            public JumpList()
            {
                for (int i = 0; i < Rows; i++) _ids[i] = (byte)(i < 11 ? i + 1 : i < 23 ? i + 2 : 26);
            }

            public int DestAt(int row) => _ids[row];

            public BoardFacts Facts(bool selects = true, bool keysFree = true)
            {
                var jump = selects ? MenuJumpState.Free : MenuJumpState.Unavailable;
                if (_asked >= 0)
                {
                    jump = --_wait > 0 ? MenuJumpState.Pending : Refuses ? MenuJumpState.Refused : MenuJumpState.Done;
                    if (jump == MenuJumpState.Done) { Row = _asked; Asks = true; }
                    if (jump != MenuJumpState.Pending) _asked = -1;
                }
                if (_closing > 0 && --_closing == 0) Asks = false; // the question goes a few frames after its No
                if (Asks) return new BoardFacts(true, true, true, default, keysFree, jump: jump);
                return new BoardFacts(true, true, false, new NavMapRead(true, Row, Rows - 1, _ids[Row]), keysFree, _ids, Rows, jump);
            }

            public void Take(in BoardAction a)
            {
                if (a.TriggerRow >= 0) { Jumps++; _asked = a.TriggerRow; _wait = 3; }
                if (a.TapScan == NavMapLockStep.DownScan) { Keys++; Row++; }
                if (a.TapScan == NavMapLockStep.UpScan) { Keys++; Row--; }
                if (a.TapScan == NavMapBoardFlow.ConfirmScan) { Confirms++; Asks = true; }
                if (a.TapScan == NavMapBoardFlow.CancelScan) { Cancels++; _closing = 4; }
            }
        }

        private static void Drive(NavMapBoardFlow flow, JumpList list, ref double t, bool selects = true)
        {
            for (int f = 0; f < 400 && flow.Phase == BoardPhase.Driving; f++)
            {
                t += 1.0 / 60.0;
                list.Take(flow.Tick(list.Facts(selects), t));
            }
        }

        [Test]
        public void APickManyRowsAwayIsOneSelectionAndNoKey()
        {
            foreach (int row in new[] { 0, 1, 13, 23 })
            {
                var flow = new NavMapBoardFlow();
                var list = new JumpList { Row = 5 };
                double t = 0;
                flow.Tick(list.Facts(), t);
                Assert.That(flow.Choose(list.DestAt(row)), Is.True);
                Drive(flow, list, ref t);
                Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), "row " + row);
                Assert.That((list.Jumps, list.Keys, list.Confirms), Is.EqualTo((1, 0, 0)), "row " + row + ": one selection, no key");
                Assert.That(list.Row, Is.EqualTo(row));
                Assert.That(t, Is.LessThan(0.1), "row " + row + ": however far it is");
                var a = flow.Tick(list.Facts(), t + 0.02);
                Assert.That(a.ShowBoard || a.HoldInput || a.TapScan != 0 || a.TriggerRow >= 0, Is.False, "the question is the player's");
                Assert.That(flow.TargetDest, Is.EqualTo(list.DestAt(row)));
            }
        }

        [Test]
        public void ADirectionStillOnItsWayIsWaitedOut()
        {
            // It would move the question's cursor, from Yes to No.
            var flow = new NavMapBoardFlow();
            var list = new JumpList();
            flow.Tick(list.Facts(), 0);
            flow.Choose(list.DestAt(9));
            for (int f = 1; f < 5; f++)
            {
                var a = flow.Tick(list.Facts(keysFree: false), f / 60.0);
                Assert.That((a.TriggerRow, a.TapScan), Is.EqualTo((-1, 0)));
            }
            Assert.That(flow.Tick(list.Facts(), 0.1).TriggerRow, Is.EqualTo(9));
        }

        [Test]
        public void ARefusedSelectionGoesOnWithTheKeys()
        {
            var flow = new NavMapBoardFlow();
            var list = new JumpList { Refuses = true };
            double t = 0;
            flow.Tick(list.Facts(), t);
            flow.Choose(list.DestAt(9));
            Drive(flow, list, ref t);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks), flow.LastRefusal);
            Assert.That((list.Jumps, list.Keys, list.Confirms, list.Row), Is.EqualTo((1, 9, 1, 9)), "asked once, then walked there");
            // and the next pick asks for a selection again, once the question was answered
            flow.Tick(list.Facts(), t += 0.02);
            list.Asks = false;
            list.Refuses = false;
            flow.Tick(list.Facts(), t += 0.02);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            flow.Choose(list.DestAt(20));
            Drive(flow, list, ref t);
            Assert.That((list.Jumps, list.Keys, list.Row), Is.EqualTo((2, 9, 20)));
        }

        [Test]
        public void AnOlderLibraryStillWalks()
        {
            var flow = new NavMapBoardFlow();
            var list = new JumpList();
            double t = 0;
            flow.Tick(list.Facts(selects: false), t);
            flow.Choose(list.DestAt(9));
            Drive(flow, list, ref t, selects: false);
            Assert.That((list.Jumps, list.Keys, list.Confirms, list.Row), Is.EqualTo((0, 9, 1, 9)));
        }

        [Test]
        public void APlaceTheListLacksIsNeverSelected()
        {
            var flow = new NavMapBoardFlow();
            var list = new JumpList();
            double t = 0;
            flow.Tick(list.Facts(), t);
            flow.Choose(12);
            Drive(flow, list, ref t);
            Assert.That((list.Jumps, list.Keys, flow.Phase), Is.EqualTo((0, 0, BoardPhase.Board)));
            Assert.That(flow.LastRefusal, Does.Contain("not in the game's list"));
        }

        [Test]
        public void BackWhileTheGameIsAtItAnswersItsQuestionWithNo()
        {
            var flow = new NavMapBoardFlow();
            var list = new JumpList();
            double t = 0;
            flow.Tick(list.Facts(), t);
            flow.Choose(list.DestAt(9));
            list.Take(flow.Tick(list.Facts(), t += 0.02));
            Assert.That(list.Jumps, Is.EqualTo(1));
            flow.Cancel();
            for (int f = 0; f < 30; f++) list.Take(flow.Tick(list.Facts(), t += 1.0 / 60.0));
            Assert.That((list.Cancels, list.Confirms, list.Keys), Is.EqualTo((1, 0, 0)));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board), "back on the board, nowhere travelled");
        }

        [Test]
        public void ChooseIsRefusedOffTheBoard()
        {
            var flow = new NavMapBoardFlow();
            Assert.That(flow.Choose(19), Is.False, "nothing to drive before the list is up");
            flow.Tick(List(0), 0);
            Assert.That(flow.Choose(0), Is.False, "no destination 0");
            Assert.That(flow.Choose(19), Is.True);
            Assert.That(flow.Choose(2), Is.False, "one pick at a time");
        }

        [Test]
        public void TheLiveCheckAllowsNoKeyAndOnlyTheQuestionsOwnSound()
        {
            Assert.That(AirshipCursorSteps.Judge(18, 18, 0, 0), Is.Empty);
            Assert.That(AirshipCursorSteps.Judge(18, 18, 0, AirshipCursorSteps.QuestionSounds), Is.Empty, "the question opening");
            Assert.That(AirshipCursorSteps.Judge(5, 18, 0, 1), Does.Contain("asks about row 5"));
            Assert.That(AirshipCursorSteps.Judge(18, 18, 13, 1), Does.Contain("13 direction keys"), "the old walk");
            Assert.That(AirshipCursorSteps.Judge(18, 18, 0, 14), Does.Contain("14 cursor sounds"));
        }
    }
}
