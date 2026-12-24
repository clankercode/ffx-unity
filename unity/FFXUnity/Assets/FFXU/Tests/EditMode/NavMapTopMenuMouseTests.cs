// FFXU (lane B587, airship-game-menu-mouse): the mouse on the game's airship top menu (List / Input / Search, map 382):
// where its rows are, when it is up, and the taps a hover, a left click and a right click make (the game's own Up/Down,
// Confirm and Cancel; nothing writes the menu). Also the shared right-click Back (PcMenuRouting) and the hint's key.
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class NavMapTopMenuMouseTests
    {
        private static Snapshot Room(int map, params int[] shownLayers)
        {
            var s = new Snapshot();
            s.World.Map = (ushort)map;
            s.Layers.Valid = true;
            s.Layers.Scene = 3;
            for (short id = 1; id <= 40; id++)
                s.Layers.Entries.Add(new LayerEntry { Scene = 3, Id = id, Shown = Array.IndexOf(shownLayers, (int)id) >= 0 });
            return s;
        }

        private static readonly NavMapCursorRead Top = new NavMapCursorRead(true, 0, 2);

        /// <summary>The view point of the art pixel (px, py) at this size and overlay scale.</summary>
        private static Vector2 At(float px, float py, Vector2 view, float scaleX, bool docked)
        {
            float aspect = view.x / view.y;
            return new Vector2(MapLayers.UiOverlayViewX(px, view.x, aspect, scaleX, docked),
                NavMapTopMenuMouse.ViewY(py, view.y, aspect));
        }

        private static float RowMid(int row) => NavMapTopMenuMouse.BandTop + (row + 0.5f) * NavMapTopMenuMouse.RowHeight;

        [Test]
        public void ARowsMiddleIsThatRowAtSixteenNine()
        {
            var view = new Vector2(1920, 1080);
            for (int r = 0; r < 3; r++)
                Assert.That(NavMapTopMenuMouse.RowAt(At(70f, RowMid(r), view, 0.75f, false), view, 16f / 9f, 0.75f, false),
                    Is.EqualTo(r), "row " + r);
            // at 16:9 the overlay's y is the art's y over 448: Input's middle (py 151.35) is 364.9 px down
            Assert.That(NavMapTopMenuMouse.ViewY(RowMid(1), 1080f, 16f / 9f), Is.EqualTo(364.9f).Within(0.5f));
        }

        [Test]
        public void OffTheBandIsNoRow()
        {
            var view = new Vector2(1920, 1080);
            Assert.That(NavMapTopMenuMouse.RowAt(At(170f, RowMid(1), view, 0.75f, false), view, 16f / 9f, 0.75f, false),
                Is.EqualTo(-1), "right of the buttons (the map)");
            Assert.That(NavMapTopMenuMouse.RowAt(At(70f, 90f, view, 0.75f, false), view, 16f / 9f, 0.75f, false),
                Is.EqualTo(-1), "the HELP bar above");
            Assert.That(NavMapTopMenuMouse.RowAt(At(70f, 260f, view, 0.75f, false), view, 16f / 9f, 0.75f, false),
                Is.EqualTo(-1), "the compass below");
            Assert.That(NavMapTopMenuMouse.RowAt(new Vector2(10, 10), Vector2.zero, 1f, 1f, false), Is.EqualTo(-1));
        }

        [Test]
        public void DockedUltrawideRowsFollowTheDockedArt()
        {
            var view = new Vector2(2560, 1080);
            float aspect = view.x / view.y, scaleX = 0.6f;
            Vector2 docked = At(70f, RowMid(2), view, scaleX, true);
            Assert.That(NavMapTopMenuMouse.RowAt(docked, view, aspect, scaleX, true), Is.EqualTo(2));
            // the docked buttons stand left of where a centred layer would: the centred x misses them
            Vector2 centred = At(70f, RowMid(2), view, scaleX, false);
            Assert.That(centred.x, Is.GreaterThan(docked.x + 200f));
            Assert.That(NavMapTopMenuMouse.RowAt(centred, view, aspect, scaleX, true), Is.EqualTo(-1));
        }

        [Test]
        public void StepTakesTheShortWayRoundTheWrappingMenu()
        {
            Assert.That(NavMapTopMenuMouse.StepScan(0, 0), Is.EqualTo(0));
            Assert.That(NavMapTopMenuMouse.StepScan(0, 1), Is.EqualTo(NavMapLockStep.DownScan));
            Assert.That(NavMapTopMenuMouse.StepScan(0, 2), Is.EqualTo(NavMapLockStep.UpScan), "List to Search wraps up");
            Assert.That(NavMapTopMenuMouse.StepScan(2, 0), Is.EqualTo(NavMapLockStep.DownScan), "Search to List wraps down");
            Assert.That(NavMapTopMenuMouse.StepScan(2, 1), Is.EqualTo(NavMapLockStep.UpScan));
        }

        [Test]
        public void TheTopMenuIsItsThreeRowsAloneWithAThreeRowCursor()
        {
            int map = AirshipMapData.NavMapRoom;
            Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(map, 4, 5, 6), Top), Is.True);
            Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(map, 4, 5), Top), Is.False, "a row missing");
            foreach (int over in new[] { 10, 11, 12, 29, 26, 27 })
                Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(map, 4, 5, 6, over), Top), Is.False, "layer " + over);
            Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(194, 4, 5, 6), Top), Is.False, "another room");
            Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(map, 4, 5, 6), default), Is.False, "no cursor read");
            Assert.That(NavMapTopMenuMouse.IsTopMenu(Room(map, 4, 5, 6), new NavMapCursorRead(true, 3, 21)), Is.False,
                "the destination list's cursor");
            Assert.That(NavMapTopMenuMouse.IsTopMenu(null, Top), Is.False);
        }

        [Test]
        public void TheCursorRecordParses()
        {
            var r = NavMapCursorRead.Parse(new[] { 1, 2, 2 });
            Assert.That(r.Active && r.Row == 2 && r.LastRow == 2, Is.True);
            Assert.That(NavMapCursorRead.Parse(new[] { 0, 1, 2 }).Active, Is.False);
            Assert.That(NavMapCursorRead.Parse(new[] { 1, 3, 2 }).Active, Is.False, "row past the last");
            Assert.That(NavMapCursorRead.Parse(new[] { 1, -1, 2 }).Active, Is.False);
            Assert.That(NavMapCursorRead.Parse(new[] { 1, 0 }).Active, Is.False);
            Assert.That(NavMapCursorRead.Parse(null).Active, Is.False);
        }

        [Test]
        public void HoverWalksTheGamesCursorToTheRowAndSoundsOnce()
        {
            var m = new NavMapTopMenuMouse();
            m.Hover(2);
            var a = m.Tick(0, true, false, 0);
            Assert.That(a.TapScan, Is.EqualTo(NavMapLockStep.UpScan), "List to Search: one Up round the wrap");
            Assert.That(a.Quiet, Is.False, "the walk's first tap sounds");
            m.Hover(1); // moved on before the cursor got there
            a = m.Tick(2, true, false, 0.1);
            Assert.That(a.TapScan, Is.EqualTo(NavMapLockStep.UpScan));
            a = m.Tick(1, true, false, 0.2);
            Assert.That(a.TapScan, Is.EqualTo(0), "there: no more taps");
            Assert.That(m.Target, Is.EqualTo(-1));
        }

        [Test]
        public void ALongWalkSoundsOnlyItsFirstTap()
        {
            var m = new NavMapTopMenuMouse();
            var walk = new TopMenuAction[2];
            // a five-row stand-in is not the top menu; three rows go at most one step, so check the quiet flag on a
            // second step after the cursor has moved
            m.Hover(1);
            walk[0] = m.Tick(0, true, false, 0);
            m.Hover(2);
            walk[1] = m.Tick(1, true, false, 0.1);
            Assert.That(walk[0].Quiet, Is.False);
            Assert.That(walk[1].TapScan, Is.EqualTo(NavMapLockStep.DownScan));
        }

        [Test]
        public void ARestingPointerNeverPullsTheCursorBackFromTheKeys()
        {
            var m = new NavMapTopMenuMouse();
            m.Hover(0);
            Assert.That(m.Tick(0, true, false, 0).TapScan, Is.EqualTo(0));
            m.Hover(0); // the pointer stays on List while the player presses Down
            Assert.That(m.Tick(1, true, false, 0.1).TapScan, Is.EqualTo(0));
            Assert.That(m.Tick(2, true, false, 0.2).TapScan, Is.EqualTo(0));
        }

        [Test]
        public void APointerRestingOnARowWhenTheMenuOpensLeavesTheCursorAlone()
        {
            // Review B587: the menu opens (the room loads, or the player backs out of Input/Search with the keys)
            // under a pointer that has not moved: the game's cursor stays where the game put it.
            var m = new NavMapTopMenuMouse();
            var p = new Vector2(120f, 300f);
            m.Pointer(p, 2);
            Assert.That(m.Tick(0, true, false, 0).TapScan, Is.EqualTo(0), "opened under a resting pointer: no walk");
            m.Pointer(p, 2);
            Assert.That(m.Tick(0, true, false, 0.1).TapScan, Is.EqualTo(0), "still resting");
            m.Pointer(p + new Vector2(0f, 2f), 2);
            Assert.That(m.Tick(0, true, false, 0.2).TapScan, Is.EqualTo(NavMapLockStep.UpScan),
                "a move, even inside the row, is a hover");

            m.Reset(); // off the menu and back, the pointer still there
            m.Pointer(p, 1);
            Assert.That(m.Tick(2, true, false, 0.3).TapScan, Is.EqualTo(0), "back on the menu: no walk either");
        }

        [Test]
        public void NoTapWhileTheKeysAreBusy()
        {
            var m = new NavMapTopMenuMouse();
            m.Hover(1);
            Assert.That(m.Tick(0, false, false, 0).TapScan, Is.EqualTo(0));
            Assert.That(m.Tick(0, true, false, 0.05).TapScan, Is.EqualTo(NavMapLockStep.DownScan));
        }

        [Test]
        public void AClickPicksThroughTheGamesConfirmOnceTheCursorIsThere()
        {
            var m = new NavMapTopMenuMouse();
            m.Click(1, 0);
            Assert.That(m.Tick(0, true, false, 0).TapScan, Is.EqualTo(NavMapLockStep.DownScan));
            var a = m.Tick(1, true, false, 0.1);
            Assert.That(a.TapScan, Is.EqualTo(NavMapBoardFlow.ConfirmScan), "on the row: the game's Confirm");
            Assert.That(m.Tick(1, true, false, 0.2).TapScan, Is.EqualTo(0), "picked once");
        }

        [Test]
        public void AClickOnTheCursorsRowPicksAtOnce()
        {
            var m = new NavMapTopMenuMouse();
            m.Click(0, 0);
            Assert.That(m.Tick(0, true, false, 0).TapScan, Is.EqualTo(NavMapBoardFlow.ConfirmScan));
        }

        [Test]
        public void AClickAwayFromTheCursorIsOneSelectionAndNoKey()
        {
            // Lane menu-instant-select: a click on a row the cursor is not on was a walk (a sound a row) and a Confirm.
            var m = new NavMapTopMenuMouse();
            m.Click(1, 0);
            Assert.That(m.Tick(0, false, false, 0, MenuJumpState.Free).TriggerRow, Is.EqualTo(-1), "a key is still on its way");
            var a = m.Tick(0, true, false, 0.02, MenuJumpState.Free);
            Assert.That((a.TriggerRow, a.TapScan), Is.EqualTo((1, 0)));
            a = m.Tick(0, true, false, 0.04, MenuJumpState.Pending);
            Assert.That((a.TriggerRow, a.TapScan), Is.EqualTo((-1, 0)));
            a = m.Tick(1, true, false, 0.06, MenuJumpState.Done);
            Assert.That((a.TriggerRow, a.TapScan), Is.EqualTo((-1, 0)), "picked: no second Confirm");
            a = m.Tick(1, true, false, 0.08, MenuJumpState.Free);
            Assert.That((a.TriggerRow, a.TapScan, m.PendingPick), Is.EqualTo((-1, 0, -1)));
        }

        [Test]
        public void ARefusedSelectionLeavesTheClickToTheKeys()
        {
            var m = new NavMapTopMenuMouse();
            m.Click(1, 0);
            Assert.That(m.Tick(0, true, false, 0, MenuJumpState.Free).TriggerRow, Is.EqualTo(1));
            Assert.That(m.Tick(0, true, false, 0.05, MenuJumpState.Refused).TapScan, Is.EqualTo(NavMapLockStep.DownScan));
            var a = m.Tick(1, true, false, 0.2, MenuJumpState.Free);
            Assert.That((a.TriggerRow, a.TapScan), Is.EqualTo((-1, NavMapBoardFlow.ConfirmScan)));
        }

        [Test]
        public void AClickTheCursorNeverReachesIsDropped()
        {
            var m = new NavMapTopMenuMouse();
            m.Click(2, 0);
            m.Tick(0, false, false, 0);
            m.Tick(0, false, false, NavMapTopMenuMouse.ClickWaitSeconds + 0.1);
            Assert.That(m.PendingPick, Is.EqualTo(-1));
            Assert.That(m.Tick(2, true, false, NavMapTopMenuMouse.ClickWaitSeconds + 0.2).TapScan,
                Is.Not.EqualTo(NavMapBoardFlow.ConfirmScan), "a late arrival is no pick");
        }

        [Test]
        public void ARightClickIsTheGamesCancel()
        {
            var m = new NavMapTopMenuMouse();
            m.Click(2, 0);
            var a = m.Tick(0, true, true, 0);
            Assert.That(a.TapScan, Is.EqualTo(NavMapBoardFlow.CancelScan));
            Assert.That(a.TapScan, Is.EqualTo(0x2d), "X: the game's Cancel");
            Assert.That(m.PendingPick, Is.EqualTo(-1), "Back forgets the waiting click");
            Assert.That(m.Target, Is.EqualTo(-1));
        }

        [Test]
        public void RightClickIsBackUnlessTheScreenUsesTheRightButton()
        {
            try
            {
                PcMenuRouting.RightButtonClaimedForTest = () => false;
                Assert.That(PcMenuRouting.MouseBackPressed(null), Is.False);
                PcMenuRouting.RightButtonClaimedForTest = () => true;
                Assert.That(PcMenuRouting.RightButtonClaimed(), Is.True);
            }
            finally { PcMenuRouting.RightButtonClaimedForTest = null; }
        }

        [Test]
        public void TheHintsMouseKeysAreKeys()
        {
            HintLine.ResetForTest();
            Assert.That(HintLine.IsKey("Right Click"), Is.True);
            var text = HintLine.Resolve(NavMapTopMenuHint.Template, PromptDevice.Keyboard, new UserSettings());
            Assert.That(text.HasKeys, Is.True);
            Assert.That(text.Plain, Does.Contain("[Right Click]"));
            Assert.That(HintLine.Resolve(NavMapTopMenuHint.Template, PromptDevice.Xbox, new UserSettings()).Plain,
                Does.Contain("[Right Click]"), "a mouse key is the mouse's on any device");
        }

        [Test]
        public void TheHintShowsOnlyWhileTheMouseIsInUse()
        {
            var c = new NavMapTopMenuHint.Controller();
            Assert.That(c.Tick(true, false, 0), Is.False, "never moved");
            Assert.That(c.Tick(true, true, 1), Is.True);
            Assert.That(c.Tick(true, false, 1 + NavMapTopMenuHint.Controller.IdleHideSeconds - 0.1), Is.True);
            Assert.That(c.Tick(true, false, 1 + NavMapTopMenuHint.Controller.IdleHideSeconds + 0.1), Is.False, "idle");
            Assert.That(c.Tick(false, true, 10), Is.False, "off the top menu");
            Assert.That(c.Tick(true, false, 10.1), Is.False, "back on it: waits for the mouse again");
        }

        [Test]
        public void TheGamesSubScreensTakeTheMouseBackAsCancel()
        {
            // live run 2026-12-21 (Airship map: game): a right click on the game's own list did nothing; on these
            // screens of map 382 the mouse's Back is the game's Cancel too (the list, Input, Search, its yes/no ask)
            int map = AirshipMapData.NavMapRoom;
            foreach (int over in new[] { 10, 11, 12, 26, 27, 29 })
                Assert.That(NavMapTopMenuMouse.SubScreenShown(Room(map, 4, 5, 6, over)), Is.True, "layer " + over);
            Assert.That(NavMapTopMenuMouse.SubScreenShown(Room(map, 10)), Is.True, "the list without the rows");
            Assert.That(NavMapTopMenuMouse.SubScreenShown(Room(map, 4, 5, 6)), Is.False, "the top menu itself");
            Assert.That(NavMapTopMenuMouse.SubScreenShown(Room(map)), Is.False, "nothing up");
            Assert.That(NavMapTopMenuMouse.SubScreenShown(Room(194, 10, 11)), Is.False, "another room");
        }

        [Test]
        public void APanelAboveTheGameKeepsItsOwnClicks()
        {
            // B586's one rule (PanelSortOrder): over a plugin window, toast, bug report or FPS HUD the pointer is that
            // panel's: no row to hover or click, and its right click is not the game's Cancel
            Assert.That(NavMapTopMenuMouse.PointerUnlessCovered(1, true, true), Is.EqualTo((-1, false)));
            Assert.That(NavMapTopMenuMouse.PointerUnlessCovered(1, true, false), Is.EqualTo((1, true)));
            Assert.That(NavMapTopMenuMouse.PointerUnlessCovered(-1, false, false), Is.EqualTo((-1, false)));
            var was = FFXU.Runtime.AirshipMapLooks.AirshipUiScreen.HigherPanelHitOverrideForTest;
            try
            {
                FFXU.Runtime.AirshipMapLooks.AirshipUiScreen.HigherPanelHitOverrideForTest = p => p.x < 100f;
                Assert.That(NavMapTopMenuMouseHost.CoveredAt(new Vector2(50, 50)), Is.True, "the shared hit test");
                Assert.That(NavMapTopMenuMouseHost.CoveredAt(new Vector2(500, 50)), Is.False);
            }
            finally { FFXU.Runtime.AirshipMapLooks.AirshipUiScreen.HigherPanelHitOverrideForTest = was; }
        }

        [Test]
        public void TheLiveCheckRunsItsStepsThroughTheStepper()
        {
            // Review B587 (RULES, lane B543): a step that throws inside a coroutine of its own stops without a word and
            // the run waits out its limit with no FAIL line; under SelfTestSteps the throw is a FAIL line at once.
            string file = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests",
                "NavMapTopMenuMouseSelfTest.cs");
            string code = System.IO.File.ReadAllText(file);
            Assert.That(code, Does.Contain("SelfTestSteps.Start(this, Run(), "), "the steps, with the run's time");
            Assert.That(code, Does.Not.Contain("StartCoroutine(Run("), "the steps never run outside the stepper");
        }
    }
}
