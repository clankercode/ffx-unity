// FFXU (lane B463a, airship-world-map): the board's hand-off rules with the game's destination list
// (METHOD.md step 3): shown only on the list, the player's input held only while the board is up, the game's
// cursor driven to the chosen row before one Confirm, the game's own question left to the player, and a locked
// or lost pick returning to the board instead of confirming anything.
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
    }
}
