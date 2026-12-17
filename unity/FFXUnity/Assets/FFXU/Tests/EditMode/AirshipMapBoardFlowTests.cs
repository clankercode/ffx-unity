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
