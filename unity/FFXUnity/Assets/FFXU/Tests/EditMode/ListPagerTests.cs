using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B509 (shop-lists): the page rule for every list that pages, and the walks that bring a list of the game's
    /// cursor to it. The game's list window is a model of <c>tk_menu_list_window_ctrl</c> (<see cref="GameList"/>).
    /// </summary>
    public class ListPagerTests
    {
        /// <summary>The game's list window rows.</summary>
        private const int GameRows = 9;
        private const int Up = ListPager.ScanUp, Down = ListPager.ScanDown, L2 = ListPager.ScanL2, R2 = ListPager.ScanR2;

        [SetUp]
        public void SetUp() => ShopDriver.PagesEnabled = true;

        [TearDown]
        public void TearDown() => ShopDriver.PagesEnabled = true;

        // ---- the rule ------------------------------------------------------------------------------------------------------------

        [Test]
        public void TheGamesOwnPageKeysStopShortOfBothEnds()
        {
            // the owner's list: 80 rows, the game's window of nine, FFXU's of eight
            var list = new GameList(80, GameRows);
            for (int i = 0; i < 12; i++) list.Tap(R2);
            Assert.That((list.Top, list.Cursor), Is.EqualTo((71, 71)), "the game's last page, its cursor on its first row");
            Assert.That(ListWindow.Compute(80, 1, 8, list.Top, list.Cursor).FirstLine, Is.EqualTo(71),
                "FFXU shows rows 72-79: row 80 is never paged to, and the game's Page Down does nothing here");

            // back up all the way: the cursor keeps the game's ninth row, FFXU shows rows 2-9, Page Up does nothing
            var top = new GameList(80, GameRows) { Cursor = 79, Top = 71 };
            for (int i = 0; i < 12; i++) top.Tap(L2);
            Assert.That((top.Top, top.Cursor), Is.EqualTo((0, 8)));
            Assert.That(ListWindow.Compute(80, 1, 8, top.Top, top.Cursor).FirstLine, Is.EqualTo(1), "rows 2-9");
            top.Tap(L2);
            Assert.That((top.Top, top.Cursor), Is.EqualTo((0, 8)), "stuck");
        }

        [Test]
        public void PageUpOnRowsTwoToNineShowsRowsOneToEight()
        {
            int shown = ListWindow.Compute(80, 1, 8, 0, 8).FirstLine;
            Assert.That(shown, Is.EqualTo(1), "rows 2-9");
            Assert.That(ListPager.PageCursor(8, shown, 80, 8, up: true), Is.EqualTo(7), "the cursor keeps its row: row 8");
            Assert.That(ListPager.PageFirst(shown, 80, 8, up: true), Is.EqualTo(0), "rows 1-8");
            // and the last page: the game's window at its end with its cursor on row 72 (rows 72-79 showing)
            Assert.That(ListPager.PageCursor(71, 71, 80, 8, up: false), Is.EqualTo(72), "the cursor goes to row 73");
            Assert.That(ListPager.PageFirst(71, 80, 8, up: false), Is.EqualTo(72), "rows 73-80");
        }

        [TestCase(80, 9, 8)]
        [TestCase(37, 9, 8)]
        [TestCase(37, 9, 7)]
        [TestCase(37, 9, 5)]
        [TestCase(37, 9, 9)]
        [TestCase(37, 9, 12)]
        [TestCase(12, 9, 8)]
        [TestCase(9, 9, 8)]
        [TestCase(7, 9, 8)]
        [TestCase(37, 4, 8)]
        public void PageDownFromTheTopEndsOnTheLastFullPage(int total, int rows, int visible)
        {
            var list = new GameList(total, rows);
            int shown = 0, presses = 0;
            while (presses++ < 64)
            {
                int target = ListPager.PageCursor(list.Cursor, shown, total, visible, up: false);
                if (target == list.Cursor) break;
                shown = ListPager.PageFirst(shown, total, visible, up: false);
                PlannerWalk(list, target);
                Assert.That(list.Cursor, Is.EqualTo(target));
                Assert.That(list.Cursor, Is.InRange(shown, shown + visible - 1), "the cursor stays in the page shown");
            }
            Assert.That(shown, Is.EqualTo(Math.Max(0, total - visible)), "the last full page");
        }

        [TestCase(80, 9, 8)]
        [TestCase(37, 9, 7)]
        [TestCase(37, 9, 12)]
        [TestCase(12, 9, 8)]
        public void PageUpFromTheBottomEndsOnTheFirstFullPage(int total, int rows, int visible)
        {
            // the game's last page with its cursor on its first row: where the game's own Page Down gives up
            var list = new GameList(total, rows);
            list.Cursor = list.Last;
            list.Top = list.Last;
            int shown = ListWindow.Compute(total, 1, visible, list.Top, list.Cursor).FirstLine;
            int presses = 0;
            while (presses++ < 64)
            {
                int target = ListPager.PageCursor(list.Cursor, shown, total, visible, up: true);
                if (target == list.Cursor) break;
                shown = ListPager.PageFirst(shown, total, visible, up: true);
                PlannerWalk(list, target);
            }
            Assert.That(shown, Is.EqualTo(0), "the first full page");
            Assert.That(list.Cursor, Is.InRange(0, Math.Min(visible, total) - 1), "the cursor is on the first page");
            Assert.That(list.Top, Is.LessThanOrEqualTo(list.Cursor), "and in the game's window");
            // with no more rows than the game's window, the first page is the game's too
            if (visible <= rows) Assert.That(list.Top, Is.EqualTo(0), "the game's window is at its top");
        }

        [TestCase(80, 9)]
        [TestCase(37, 9)]
        [TestCase(37, 4)]
        public void AListDrawnWithTheGamesOwnRowsIsPagedByTheGameToBothEnds(int total, int rows)
        {
            // the shop's lists: FFXU draws the game's own window, so the page key is the game's and reaches both ends
            var list = new GameList(total, rows);
            while (list.Top < list.Last) list.Tap(R2);
            Assert.That((list.Top, list.Cursor), Is.EqualTo((list.Last, list.Last)), "the last full page, the cursor on it");
            Assert.That(ListPager.PageCursor(list.Cursor, list.Top, total, rows, up: false), Is.EqualTo(list.Cursor),
                "a page of FFXU's from there has nowhere to go");
            while (list.Top > 0) list.Tap(L2);
            Assert.That((list.Top, list.Cursor), Is.EqualTo((0, 0)), "the first full page, the cursor on it");
            Assert.That(ListPager.PageCursor(list.Cursor, 0, total, rows, up: true), Is.EqualTo(list.Cursor));
        }

        [Test]
        public void AWindowOfFfxusOwnPagesByItsRowsAndEndsOnFullPages()
        {
            int shown = 0;
            var downs = new List<int>();
            for (int i = 0; i < 4; i++) { shown = ListPager.PageFirst(shown, 10, 4, up: false); downs.Add(shown); }
            Assert.That(downs, Is.EqualTo(new[] { 4, 6, 6, 6 }), "a page of four, then the last full page");
            var ups = new List<int>();
            for (int i = 0; i < 4; i++) { shown = ListPager.PageFirst(shown, 10, 4, up: true); ups.Add(shown); }
            Assert.That(ups, Is.EqualTo(new[] { 2, 0, 0, 0 }), "back to the first full page");
            Assert.That(ListPager.PageFirst(0, 3, 8, up: false), Is.EqualTo(0), "a list that fits its window does not move");
            Assert.That(ListPager.PageCursor(2, 0, 3, 8, up: true), Is.EqualTo(2));
        }

        // ---- the walk ------------------------------------------------------------------------------------------------------------

        [Test]
        public void AFarWalkJumpsByPagesThenSteps()
        {
            var list = new GameList(37, GameRows);
            var pager = new ListPager();
            var taps = new List<int>();
            while (list.Cursor != 29 && taps.Count < 100)
            {
                int scan = ShopDriver.PlanWalk(ref pager, list.Cursor, 29, list.Top, list.Rows, list.Count);
                Assert.That(scan, Is.Not.EqualTo(0), "a tap while the cursor is {0}", list.Cursor);
                list.Tap(scan);
                taps.Add(scan);
            }
            Assert.That(taps, Is.EqualTo(new[] { R2, R2, R2, Down, Down }), "three pages of nine, then two rows");
            Assert.That(list.Cursor, Is.EqualTo(29));
            Assert.That(taps.Count, Is.LessThan(29), "fewer taps than rows");
        }

        [Test]
        public void APageOfFfxusRowsInTheGamesWindowIsTheSoonerWay()
        {
            // Page Down on FFXU's rows 1-8: the game's page goes nine rows; one step back keeps the cursor's row
            var list = new GameList(80, GameRows);
            var pager = new ListPager();
            var taps = WalkTaps(ref pager, list, 8);
            Assert.That(taps, Is.EqualTo(new[] { R2, Up }));
            Assert.That((list.Top, list.Cursor), Is.EqualTo((8, 8)));

            // six rows inside the game's window do not scroll it: six quick steps are sooner than a page
            list = new GameList(80, GameRows);
            pager = default;
            Assert.That(WalkTaps(ref pager, list, 6), Is.EqualTo(new[] { Down, Down, Down, Down, Down, Down }));

            // six rows from the window's bottom row each scroll it: the page key and three steps back are sooner
            list = new GameList(80, GameRows) { Cursor = 8, Top = 0 };
            pager = default;
            Assert.That(WalkTaps(ref pager, list, 14), Is.EqualTo(new[] { R2, Up, Up, Up }));
            Assert.That((list.Top, list.Cursor), Is.EqualTo((9, 14)));
        }

        [Test]
        public void ThirtyRowsTakeThreePagesAndAStepNotThirtySteps()
        {
            // the batch's first walk: 30 rows down from the top of a long list
            var list = new GameList(120, GameRows);
            var pager = new ListPager();
            var taps = WalkTaps(ref pager, list, 30);
            Assert.That(taps.Count, Is.EqualTo(6), string.Join(",", taps));
            Assert.That(taps[0], Is.EqualTo(R2));
            Assert.That(taps[taps.Count - 1], Is.EqualTo(Down), "the last rows are steps");
            Assert.That(list.PageTaps, Is.EqualTo(3));
        }

        [Test]
        public void WhereTheGamesPageKeyDoesNothingTheWalkGoesOnBySteps()
        {
            // the game's last page, its cursor on its first row: the target is the last row
            var list = new GameList(80, GameRows) { Cursor = 71, Top = 71 };
            var pager = new ListPager();
            Assert.That(WalkTaps(ref pager, list, 79), Is.EqualTo(new[] { Down, Down, Down, Down, Down, Down, Down, Down }));
            Assert.That(list.PageNoOps, Is.EqualTo(0), "no page key is spent where it does nothing");
        }

        [Test]
        public void AListWhosePageKeyMovesNothingIsWalkedBySteps()
        {
            var list = new GameList(37, GameRows) { PageKeysWork = false };
            var pager = new ListPager();
            var taps = WalkTaps(ref pager, list, 20);
            Assert.That(taps.Count, Is.EqualTo(21), "one page key that did nothing, then twenty rows");
            Assert.That(taps[0], Is.EqualTo(R2));
            Assert.That(taps.GetRange(1, 20), Is.All.EqualTo(Down));
            Assert.That(list.PageNoOps, Is.EqualTo(1));
        }

        [Test]
        public void TheOldWalkIsOneTapARow()
        {
            var list = new GameList(37, GameRows);
            var pager = new ListPager();
            ShopDriver.PagesEnabled = false;
            var taps = WalkTaps(ref pager, list, 20);
            Assert.That(taps.Count, Is.EqualTo(20));
            Assert.That(taps, Is.All.EqualTo(Down));
            Assert.That(ShopDriver.PlanWalk(ref pager, 7, 7, 0, GameRows, 37), Is.EqualTo(0), "there: no tap");
        }

        [TestCase(80, 9, 8, 8, 0, true)]    // the owner's: Page Up with the game's cursor on row 9 of its first page
        [TestCase(80, 9, 8, 0, 0, false)]   // Page Down from row 1
        [TestCase(80, 9, 8, 71, 71, false)] // Page Down where the game's does nothing
        [TestCase(37, 9, 7, 0, 0, false)]
        [TestCase(20, 9, 12, 9, 9, true)]   // FFXU draws more rows than the game's window
        public void TheEquipmentPagesCursorReachesThePage(int total, int rows, int visible, int cursor, int top, bool up)
        {
            var list = new GameList(total, rows) { Cursor = cursor, Top = top };
            var clock = new Clock();
            var state = Equipment(list, total);
            var driver = new EquipmentDriver();
            int first = ListWindow.Compute(total, 1, visible, top, cursor).FirstLine;
            int target = ListPager.PageCursor(cursor, first, total, visible, up);
            Assert.That(driver.Page(target, state, clock.Now), Is.True, "the walk starts");
            int updates = Run(list, clock, () => driver.Paging, () =>
            {
                Sync(state, list, clock);
                return driver.NextScan(state, true, false, false, clock.Now, out _);
            });
            Assert.That(driver.Paging, Is.False, "the walk ended");
            Assert.That(list.Cursor, Is.EqualTo(target));
            int shown = ListPager.PageFirst(first, total, visible, up);
            Assert.That(target, Is.InRange(shown, shown + visible - 1), "the cursor is on the row the page shows for it");
            Assert.That(updates, Is.LessThan(150), "{0} updates", updates);
        }

        [TestCase(80, 9, 8, 8, 0, true)]
        [TestCase(80, 9, 8, 0, 0, false)]
        [TestCase(37, 9, 8, 0, 0, false)]
        public void TheItemsGearListCursorReachesThePage(int total, int rows, int visible, int cursor, int top, bool up)
        {
            var list = new GameList(total, rows) { Cursor = cursor, Top = top };
            var clock = new Clock();
            var state = Items(list, total);
            var driver = new ItemsDriver();
            int first = ListWindow.Compute(total, 1, visible, top, cursor).FirstLine;
            int target = ListPager.PageCursor(cursor, first, total, visible, up);
            Assert.That(driver.Page(target, state, clock.Now), Is.True, "the walk starts");
            int updates = Run(list, clock, () => driver.Paging, () =>
            {
                Sync(state, list, clock);
                return driver.NextScan(state, true, false, false, clock.Now, out _);
            });
            Assert.That(driver.Paging, Is.False, "the walk ended");
            Assert.That(list.Cursor, Is.EqualTo(target));
            Assert.That(updates, Is.LessThan(150), "{0} updates", updates);
        }

        // ---- review of lane B509 ------------------------------------------------------------------------------------------------

        [Test]
        public void ACursorOutsideTheWindowLandsOnThePageNotBesideIt()
        {
            // the player wheeled the window to rows 21-28 away from the cursor on row 4: Page Down shows rows 29-36
            // and the cursor goes to the page (row 29), not to row 12 where no page shows it
            var move = ListPager.Page(+1, cursor: 3, firstLine: 20, totalLines: 80, visibleLines: 8);
            Assert.That((move.Value.Target, move.Value.First), Is.EqualTo((28, 28)));
            move = ListPager.Page(-1, cursor: 3, firstLine: 20, totalLines: 80, visibleLines: 8);
            Assert.That((move.Value.Target, move.Value.First), Is.EqualTo((12, 12)));
            // a cursor under the window goes to the page's last row; one inside keeps its row
            move = ListPager.Page(+1, cursor: 60, firstLine: 20, totalLines: 80, visibleLines: 8);
            Assert.That((move.Value.Target, move.Value.First), Is.EqualTo((35, 28)));
            move = ListPager.Page(+1, cursor: 23, firstLine: 20, totalLines: 80, visibleLines: 8);
            Assert.That((move.Value.Target, move.Value.First), Is.EqualTo((31, 28)));
            // a list of five rows in a window of eight: every target is a row of it
            Assert.That(ListPager.PageCursor(4, 0, 5, 8, up: false), Is.EqualTo(4));
        }

        [Test]
        public void APageKeyPressedDuringAWalkPagesOnFromTheRowTheWalkGoesTo()
        {
            // rows 1-8, the cursor on row 1: Page Down -> the cursor walks to row 8, rows 9-16 show
            var first = ListPager.Page(+1, cursor: 0, firstLine: 0, totalLines: 80, visibleLines: 8);
            Assert.That((first.Value.Target, first.Value.First), Is.EqualTo((8, 8)));
            // pressed again before the cursor is there: on from that row, not from where the cursor still is
            var second = ListPager.Page(+1, cursor: first.Value.Target, firstLine: first.Value.First, totalLines: 80, visibleLines: 8);
            Assert.That((second.Value.Target, second.Value.First), Is.EqualTo((16, 16)));
            var third = ListPager.Page(-1, cursor: second.Value.Target, firstLine: second.Value.First, totalLines: 80, visibleLines: 8);
            Assert.That((third.Value.Target, third.Value.First), Is.EqualTo((8, 8)));
        }

        [Test]
        public void APageKeyAtAnEndOrOnAListThatFitsMovesNothing()
        {
            int last = 80 - 8;
            Assert.That(ListPager.Page(+1, cursor: 75, firstLine: last, totalLines: 80, visibleLines: 8), Is.Null, "the last page");
            Assert.That(ListPager.Page(-1, cursor: 3, firstLine: 0, totalLines: 80, visibleLines: 8), Is.Null, "the first page");
            Assert.That(ListPager.Page(+1, cursor: 2, firstLine: 0, totalLines: 7, visibleLines: 8), Is.Null, "a list shorter than a page");
            Assert.That(ListPager.Page(+1, cursor: 0, firstLine: 0, totalLines: 0, visibleLines: 8), Is.Null, "empty");
            // a last page the window can move on from, to the list's full last page
            Assert.That(ListPager.Page(+1, cursor: 3, firstLine: 70, totalLines: 80, visibleLines: 8)?.First, Is.EqualTo(72));
        }

        [Test]
        public void APageIsGivenBackWhenTheWindowChangesItsRowsOrItsWalkEndsShort()
        {
            // the review of lane B509. Equipment and Items hold the window on the page a page key showed. The hold
            // goes when that is no longer a page with the cursor on it; a cursor moved by other input gives the
            // window back itself (the page's own code)
            ListPager.PageShown page = default;
            Assert.That(page.Shown, Is.False);
            Assert.That(page.Kept(8, walking: false, cursor: 4), Is.True, "no page held: nothing to give back");
            page.Show(rows: 8, target: 8);
            Assert.That(page.Shown, Is.True);
            Assert.That(page.Kept(8, walking: true, cursor: 3), Is.True, "the walk to its row is under way");
            Assert.That(page.Kept(8, walking: false, cursor: 8), Is.True, "the walk reached its row: the page stays");
            Assert.That(page.Kept(8, walking: false, cursor: 5), Is.True, "the player moved the cursor: the page stays shown");
            page.Show(8, 24);
            Assert.That(page.Kept(8, walking: false, cursor: 9), Is.False, "the walk ended short (Esc, a click, the cap)");
            Assert.That(page.Shown, Is.False);
            Assert.That(page.Kept(8, walking: false, cursor: 9), Is.True, "given back once");
            page.Show(8, 40);
            Assert.That(page.Kept(6, walking: true, cursor: 0), Is.False, "a UI scale or aspect change: fewer rows");
            Assert.That(page.Shown, Is.False);
            page.Show(8, 40);
            Assert.That(page.Kept(10, walking: true, cursor: 0), Is.False, "or more rows");
            // why the rows matter: a window kept on the first line of the last page of eight draws rows 73-78
            // with six, where the last full page is 75-80
            Assert.That(ListWindow.Compute(80, 1, 8, 72, 72, pinCursor: false).FirstLine, Is.EqualTo(72));
            Assert.That(ListWindow.Compute(80, 1, 6, 72, 72, pinCursor: false).FirstLine, Is.EqualTo(72));
            Assert.That(ListWindow.Compute(80, 1, 6, 999, 72, pinCursor: false).FirstLine, Is.EqualTo(74));
        }

        [TestCase(80, 9, 8, 8, 0, true, 1)]    // one step back: the walk's only tap keeps the sound
        [TestCase(80, 9, 8, 0, 0, false, 2)]   // the game's page down, then a step back: one sound for the two
        [TestCase(80, 9, 8, 71, 71, true, 2)]  // the game's page up, then a step down: one sound for the two
        public void AWalkOfTheEquipmentListSoundsOnceHoweverItWalks(int total, int rows, int visible, int cursor, int top, bool up,
            int tapsWanted)
        {
            // lane B476: the first direction tap the game answers keeps its cursor sound, every later one is quiet;
            // the game's page key moves the cursor as a step does (the review: it was fed with the sound)
            var list = new GameList(total, rows) { Cursor = cursor, Top = top };
            var clock = new Clock();
            var state = Equipment(list, total);
            var driver = new EquipmentDriver();
            int first = ListWindow.Compute(total, 1, visible, top, cursor).FirstLine;
            Assert.That(driver.Page(ListPager.PageCursor(cursor, first, total, visible, up), state, clock.Now), Is.True);
            var loud = new List<int>();
            int taps = 0;
            while (driver.Paging && taps < 100)
            {
                Sync(state, list, clock);
                int scan = driver.NextScan(state, true, false, false, clock.Now, out bool quiet);
                if (scan == 0) { list.Tick(); clock.Tick(); continue; }
                taps++;
                if (!quiet) loud.Add(scan);
                list.Tap(scan);
                list.Tick();
                clock.Tick();
            }
            Assert.That(taps, Is.EqualTo(tapsWanted));
            Assert.That(loud.Count, Is.EqualTo(1), "one sound for the walk, whichever taps it is made of");
            Assert.That(driver.PageTarget, Is.EqualTo(-1), "the walk ended");
        }

        [Test]
        public void AWalkThatReachedItsRowEndsThePager()
        {
            var list = new GameList(37, GameRows);
            var pager = new ListPager();
            WalkTaps(ref pager, list, 20);
            Assert.That(pager.Done, Is.False, "not until the walk is asked for a tap at its row");
            // the drivers ask once more the update the cursor is there (that answer ends their goal)
            Assert.That(pager.Step(list.Cursor, list.Top, list.Rows, list.Count), Is.EqualTo(0));
            Assert.That(pager.Done, Is.True);
            Assert.That(pager.Begun, Is.True);
            // the cursor left the row by other input (a sale moved the list under it): a walk to the same row
            // again is a new one, which trusts the page keys anew whatever the last one ended with
            list = new GameList(37, GameRows) { Cursor = 21, Top = 13 };
            Assert.That(ShopDriver.PlanWalk(ref pager, list.Cursor, 20, list.Top, list.Rows, list.Count), Is.EqualTo(Up));
            Assert.That(pager.Done, Is.False, "walking again");
        }

        [TestCase(55, 3, 12, 0)]  // the self-test's: every third row from the twelfth of 55, three rows a walk
        [TestCase(55, 1, 5, 0)]   // neighbours: each sale moves the next marked row onto the index just sold
        [TestCase(30, 9, 3, 1)]   // far apart: the walks are the game's page keys
        public void ABatchSellsEveryMarkedRowWhileTheListShrinksUnderIt(int count, int every, int first, int pageTaps)
        {
            var shop = new ShopList(count, GameRows);
            for (int i = first; i < count; i += every) shop.Mark(i);
            int planned = shop.MarkedCount;
            var driver = new ShopDriver();
            var clock = new Clock();
            Assert.That(driver.StartSellBatch(shop.NextMarked, shop.IsMarked, planned, shop.State, clock.Now), Is.True);
            int updates = 0, taps = 0;
            while (driver.SellingBatch && updates < 20000)
            {
                int scan = driver.NextScan(shop.State, true, false, false, clock.Now, out _);
                if (scan != 0) { shop.Take(scan); taps++; }
                shop.Tick();
                shop.Read();
                clock.Tick();
                updates++;
            }
            Assert.That(driver.BatchSoldCount, Is.EqualTo(planned), "every marked row sold");
            Assert.That(shop.State.Sell.Count, Is.EqualTo(count - planned), "a sale removes its row");
            Assert.That(shop.MarkedCount, Is.EqualTo(0));
            Assert.That(shop.State.Page, Is.EqualTo(ShopPage.SellList));
            Assert.That(shop.ConfirmedOnList, Is.EqualTo(planned), "one Confirm on the list a row");
            Assert.That(shop.BadConfirms, Is.EqualTo(0), "never on a row that is not marked");
            Assert.That(shop.PageTaps, Is.GreaterThanOrEqualTo(pageTaps), "the walks use the game's page keys");
            Assert.That(updates, Is.LessThan(6000), "{0} updates", updates);
            Assert.That(taps, Is.LessThan(planned * 12), "{0} taps for {1} rows", taps, planned);
        }

        // ---- helpers -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The game's list window as its taps move it (<c>tk_menu_list_window_ctrl</c>: the window follows the cursor
        /// one row at a time; L2 and R2 move it by its rows, no further than its first or last page, keeping the
        /// cursor's row in it), with the game updates each move takes.
        /// </summary>
        private sealed class GameList
        {
            internal int Count; // a sale removes a row
            internal readonly int Rows;
            internal int Cursor, Top, PageTaps, Steps, PageNoOps, Left;
            internal bool PageKeysWork = true;
            internal bool Scrolling => Left > 0;
            internal int Last => Math.Max(0, Count - Rows);

            internal GameList(int count, int rows)
            {
                Count = count;
                Rows = Math.Max(1, rows);
            }

            internal void Tap(int scan)
            {
                int from = Cursor, fromTop = Top;
                bool page = scan == R2 || scan == L2;
                switch (scan)
                {
                    case ListPager.ScanDown:
                        if (Cursor < Count - 1) Cursor++;
                        Steps++;
                        break;
                    case ListPager.ScanUp:
                        if (Cursor > 0) Cursor--;
                        Steps++;
                        break;
                    case ListPager.ScanR2:
                        if (!PageKeysWork || Top >= Last) PageNoOps++;
                        else { int t = Top + Rows < Last ? Top + Rows : Last; Cursor += t - Top; Top = t; PageTaps++; }
                        break;
                    case ListPager.ScanL2:
                        if (!PageKeysWork || Top <= 0) PageNoOps++;
                        else { int t = Math.Max(Top - Rows, 0); Cursor += t - Top; Top = t; PageTaps++; }
                        break;
                    default:
                        throw new InvalidOperationException($"a list walk sent 0x{scan:x2}");
                }
                if (!page)
                {
                    if (Cursor < Top) Top = Cursor;
                    else if (Cursor >= Top + Rows) Top = Cursor - Rows + 1;
                    Top = Math.Clamp(Top, 0, Last);
                }
                // a row the window scrolls after takes eleven updates, a page fifteen or twenty-three; a row inside
                // the window none
                Left = page ? (scan == R2 ? 23 : 15) : Top != fromTop ? 11 : 0;
            }

            internal void Tick()
            {
                if (Left > 0) Left--;
            }
        }

        /// <summary>
        /// A weapon shop's Sell list for the batch: the driver's taps move <see cref="GameList"/>; its Confirm opens
        /// the game's Yes/No (the cursor on No), Up and Confirm sell the row, which leaves the list.
        /// </summary>
        private sealed class ShopList
        {
            internal readonly GameList Rows;
            internal readonly ShopState State = new ShopState();
            internal int ConfirmedOnList, BadConfirms, PageTaps;

            internal ShopList(int count, int rows)
            {
                Rows = new GameList(count, rows);
                for (int i = 0; i < count; i++) State.Sell.Add(new ShopEntry { Id = (ushort)i, Flags = ShopEntry.FlagSellable });
                State.Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady;
                State.Page = ShopPage.SellList;
                Read();
            }

            internal int MarkedCount
            {
                get { int n = 0; for (int i = 0; i < State.Sell.Count; i++) if (State.Sell[i].Held != 0) n++; return n; }
            }

            internal void Mark(int index)
            {
                var entry = State.Sell[index];
                entry.Held = 1;
                State.Sell[index] = entry;
            }

            /// <summary>The picker the view gives the driver: the next marked row by its index in the live list.</summary>
            internal int NextMarked(ShopState s)
            {
                for (int i = 0; i < s.Sell.Count; i++) if (s.Sell[i].Held != 0) return i;
                return -1;
            }

            internal bool IsMarked(ShopState s, int index) =>
                index >= 0 && index < s.Sell.Count && s.Sell[index].Held != 0;

            internal void Take(int scan)
            {
                if (State.Page == ShopPage.SellConfirm)
                {
                    if (scan == ListPager.ScanUp) State.DialogCursor = 0;
                    else if (scan == ShopDriver.ScanConfirm && State.DialogCursor == 0) Sell();
                    return;
                }
                if (scan == ShopDriver.ScanConfirm)
                {
                    if (!IsMarked(State, Rows.Cursor)) BadConfirms++;
                    ConfirmedOnList++;
                    State.Page = ShopPage.SellConfirm;
                    State.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
                    State.DialogCursor = 1; // on No, as the game's own sell question opens
                    return;
                }
                if (ListPager.IsPage(scan)) PageTaps++;
                Rows.Tap(scan);
            }

            private void Sell()
            {
                State.Sell.RemoveAt(Rows.Cursor);
                Rows.Count = State.Sell.Count;
                if (Rows.Cursor >= Rows.Count) Rows.Cursor = Rows.Count - 1;
                Rows.Top = Math.Clamp(Rows.Top, 0, Rows.Last);
                State.Page = ShopPage.SellList;
                State.Flags &= unchecked((ushort)~(ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo));
            }

            internal void Tick()
            {
                Rows.Tick();
                State.Update++;
            }

            /// <summary>The state the driver reads, off the list after its last move.</summary>
            internal void Read()
            {
                State.ListCursor = (short)Rows.Cursor;
                State.ListFirst = (short)Rows.Top;
                State.ListVisible = (ushort)Rows.Rows;
                State.ListCount = (ushort)Rows.Count;
                State.Flags = Rows.Scrolling
                    ? (ushort)(State.Flags | ShopState.FlagListScrolling)
                    : (ushort)(State.Flags & ~ShopState.FlagListScrolling);
            }
        }

        private sealed class Clock
        {
            internal uint Update = 100;
            internal double Now = 1.0;

            internal void Tick()
            {
                Update++;
                Now += 1.0 / 60.0;
            }
        }

        private static void PlannerWalk(GameList list, int target)
        {
            var pager = new ListPager();
            pager.Begin(target);
            int taps = 0;
            while (list.Cursor != target)
            {
                list.Tap(pager.Step(list.Cursor, list.Top, list.Rows, list.Count));
                Assert.That(++taps, Is.LessThan(400), "the walk does not end");
            }
        }

        private static List<int> WalkTaps(ref ListPager pager, GameList list, int target)
        {
            var taps = new List<int>();
            while (list.Cursor != target)
            {
                int scan = ShopDriver.PlanWalk(ref pager, list.Cursor, target, list.Top, list.Rows, list.Count);
                Assert.That(scan, Is.Not.EqualTo(0), "a tap while the cursor is {0}", list.Cursor);
                Assert.That(taps.Count, Is.LessThan(200), "the walk does not end");
                list.Tap(scan);
                taps.Add(scan);
            }
            return taps;
        }

        /// <summary>Runs a driver's walk: each update the state is read off the list and the driver asked for its next tap.</summary>
        private static int Run(GameList list, Clock clock, Func<bool> busy, Func<int> next)
        {
            int updates = 0;
            while (busy() && updates < 2000)
            {
                int scan = next();
                if (scan != 0) list.Tap(scan);
                list.Tick();
                clock.Tick();
                updates++;
            }
            return updates;
        }

        private static EquipmentState Equipment(GameList list, int total)
        {
            var s = new EquipmentState
            {
                Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagListOpen | EquipmentState.FlagInputReady),
                PlayerCount = 1,
                ListCursor = (short)list.Cursor,
                ListFirst = (short)list.Top,
                ListVisible = (ushort)list.Rows,
            };
            var entries = (IList)s.Entries;
            var args = entries.GetType().GetGenericArguments();
            while (entries.Count < total) entries.Add(args.Length == 0 ? null : Activator.CreateInstance(args[0]));
            return s;
        }

        private static ItemsState Items(GameList list, int total) => new ItemsState
        {
            Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady,
            Focus = ItemsFocus.GearListSort,
            ListTotal = total,
            ListCursor = list.Cursor,
            ListTop = list.Top,
            ListVisibleRows = list.Rows,
        };

        private static void Sync(EquipmentState s, GameList list, Clock clock)
        {
            s.Update = clock.Update;
            s.ListCursor = (short)list.Cursor;
            s.ListFirst = (short)list.Top;
            s.Flags = list.Scrolling
                ? (ushort)(s.Flags | EquipmentState.FlagListScrolling)
                : (ushort)(s.Flags & ~EquipmentState.FlagListScrolling);
        }

        private static void Sync(ItemsState s, GameList list, Clock clock)
        {
            s.Update = clock.Update;
            s.ListCursor = list.Cursor;
            s.ListTop = list.Top;
            s.Flags = list.Scrolling
                ? (ushort)(s.Flags | ItemsState.FlagListScrolling)
                : (ushort)(s.Flags & ~ItemsState.FlagListScrolling);
        }
    }
}
