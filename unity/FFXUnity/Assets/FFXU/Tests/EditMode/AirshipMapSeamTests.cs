// FFXU (lane B463b, airship-map-design): the core seams the design lane's board screen stands on. The game's 2D overlay
// (MapLayers.SetUiOverlayHidden) and its HELP line (MessageView.HideMessageWindow) are hidden by owners: with two
// owners, one releasing leaves the other; the board host keeps only the game's question while the game asks; and the
// host runs a fake IAirshipMapScreen given by AirshipMapScreens.Factory.
#nullable enable
using System;
using System.IO;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class AirshipMapSeamTests
    {
        // ---- seam 4: which screen the airship's list gets (Settings › Interface › "Airship map") ----

        [Test]
        public void TheAirshipMapArgumentNamesTheGamesListOrALook()
        {
            Assert.That(AirshipMapChoice.Parse("game"), Is.EqualTo(AirshipMapChoiceKind.Game));
            Assert.That(AirshipMapChoice.Parse(" OFF "), Is.EqualTo(AirshipMapChoiceKind.Game));
            Assert.That(AirshipMapChoice.Parse("Glass"), Is.EqualTo(AirshipMapChoiceKind.Glass));
            Assert.That(AirshipMapChoice.Parse("minimal"), Is.EqualTo(AirshipMapChoiceKind.Minimal));
            Assert.That(AirshipMapChoice.Parse("readout"), Is.EqualTo(AirshipMapChoiceKind.Minimal), "the take's old name");
            Assert.That(AirshipMapChoice.Parse("console"), Is.Null, "a dropped take is not a look");
            Assert.That(AirshipMapChoice.Parse(null), Is.Null);
            Assert.That(AirshipMapChoice.Clamp(7), Is.EqualTo(AirshipMapChoiceKind.Glass), "an unknown saved value: the default");
            Assert.That(AirshipMapChoice.Clamp(-1), Is.EqualTo(AirshipMapChoiceKind.Glass));
            Assert.That(AirshipMapChoice.Labels.Length, Is.EqualTo(3));
        }

        [Test]
        public void TheBoardHostIsMadeForPlayersAndForSelfTestsOnlyWhenAsked()
        {
            // a player's run: always (the setting decides at each open)
            Assert.That(AirshipMapChoice.HostInstalls(null, boardFlag: false, selfEnding: false), Is.True);
            // a self-test, bench or shot keeps the game's list as before, unless it asks for the board
            Assert.That(AirshipMapChoice.HostInstalls(null, boardFlag: false, selfEnding: true), Is.False);
            Assert.That(AirshipMapChoice.HostInstalls(null, boardFlag: true, selfEnding: true), Is.True);
            Assert.That(AirshipMapChoice.HostInstalls("glass", boardFlag: false, selfEnding: true), Is.True);
            // --airship-map=game: no host at all, for anyone
            Assert.That(AirshipMapChoice.HostInstalls("game", boardFlag: true, selfEnding: false), Is.False);
        }

        [Test]
        public void TheBoardTakesTheListOnlyWhenTheLookIsNotTheGamesAndADesignScreenIsThere()
        {
            int glass = (int)AirshipMapChoiceKind.Glass, game = (int)AirshipMapChoiceKind.Game;
            Assert.That(AirshipMapChoice.BoardWanted(null, false, glass, designScreen: true), Is.True);
            Assert.That(AirshipMapChoice.BoardWanted(null, false, game, designScreen: true), Is.False, "the player picked the game's list");
            Assert.That(AirshipMapChoice.BoardWanted(null, false, glass, designScreen: false), Is.False,
                "no design screen: a player never meets the core's preview view");
            // the flag and the argument win over the setting
            Assert.That(AirshipMapChoice.BoardWanted(null, true, game, designScreen: false), Is.True);
            Assert.That(AirshipMapChoice.BoardWanted("minimal", false, game, designScreen: false), Is.True);
            Assert.That(AirshipMapChoice.BoardWanted("game", true, glass, designScreen: true), Is.False);
            Assert.That(AirshipMapChoice.Effective("minimal", glass), Is.EqualTo(AirshipMapChoiceKind.Minimal));
            Assert.That(AirshipMapChoice.Effective(null, (int)AirshipMapChoiceKind.Minimal), Is.EqualTo(AirshipMapChoiceKind.Minimal));
        }

        [Test]
        public void AnOldSettingsFileGetsTheGlassBoardAndAnUnknownValueIsClamped()
        {
            Assert.That(new UserSettings().AirshipMapScreen, Is.EqualTo((int)AirshipMapChoiceKind.Glass));
            var s = new UserSettings { AirshipMapScreen = 9 };
            var run = s.WithOverrides(_ => null!, _ => false);
            Assert.That(run.AirshipMapScreen, Is.EqualTo((int)AirshipMapChoiceKind.Glass));
            var typed = new UserSettings().WithOverrides(n => n == "airship-map" ? "game" : null!, _ => false);
            Assert.That(typed.AirshipMapScreen, Is.EqualTo((int)AirshipMapChoiceKind.Game));
        }

        // ---- the 2D overlay (MapLayers) ----

        /// <summary>Tick's gate for one layer of an overlay room, as the owners' holds stand.</summary>
        private static bool OverlayLayerDraws(int layerId) =>
            MapLayers.ShouldDrawOverlayLayer(true, MapLayers.UiOverlayHidden, MapLayers.UiOverlayLayerKept(layerId));

        [Test]
        public void AnOverlayLayerDrawsUnlessHeldAndNotKept()
        {
            // a room without an overlay is never touched, whatever is held
            Assert.That(MapLayers.ShouldDrawOverlayLayer(uiOverlay: false, hidden: true, kept: false), Is.True);
            // an overlay nobody holds: every layer as the game shows it
            Assert.That(MapLayers.ShouldDrawOverlayLayer(uiOverlay: true, hidden: false, kept: false), Is.True);
            Assert.That(MapLayers.ShouldDrawOverlayLayer(uiOverlay: true, hidden: false, kept: true), Is.True);
            // held: only a layer every holder keeps
            Assert.That(MapLayers.ShouldDrawOverlayLayer(uiOverlay: true, hidden: true, kept: false), Is.False);
            Assert.That(MapLayers.ShouldDrawOverlayLayer(uiOverlay: true, hidden: true, kept: true), Is.True);
        }

        [Test]
        public void AnOverlayWithEveryLayerOffDrawsNoPass()
        {
            // Every layer hidden leaves none on (Tick's visible list), so UiOverlayActive is false, and ClassicPost then
            // enqueues no overlay pass: a hidden overlay costs nothing.
            Assert.That(MapLayers.OverlayActive(uiOverlay: true, visibleCount: 0), Is.False);
            Assert.That(MapLayers.OverlayActive(uiOverlay: true, visibleCount: 1), Is.True,
                "one kept layer: the pass draws it");
            Assert.That(MapLayers.OverlayActive(uiOverlay: false, visibleCount: 4), Is.False,
                "a painted room: no overlay pass");

            // the chain as wired: the flag comes from the visible count, which the gate feeds, and it gates the pass
            string runtime = Path.Combine(Application.dataPath, "FFXU/Runtime");
            string layers = File.ReadAllText(Path.Combine(runtime, "MapLayers.cs"));
            Assert.That(layers, Does.Contain("UiOverlayActive = OverlayActive(uiOverlay, _visible.Count);"));
            string tick = layers.Substring(layers.IndexOf("internal void Tick(", StringComparison.Ordinal));
            Assert.That(tick, Does.Contain(
                "&& ShouldDrawOverlayLayer(uiOverlay, overlayHeld, overlayHeld && UiOverlayLayerKept(id));"));
            Assert.That(tick, Does.Contain("if (on) _visible.Add(r);"));
            string post = File.ReadAllText(Path.Combine(runtime, "ClassicPost.cs"));
            Assert.That(post, Does.Contain(
                "_uiOverlay != null && MapLayers.UiOverlayActive) renderer.EnqueuePass(_uiOverlay)"));
        }

        [Test]
        public void TwoOwnersHoldTheOverlayHiddenAndTheirKeepsCombineStrictly()
        {
            // map 382 (hiku21..30) has 48 layers: the sidebar is 1, the bottom bar 2/8/9, the list 10..12 (rows 11-25),
            // the popups 28/29 (B380's notes, METHOD.md). The board keeps only the game's question, 29.
            object board = new object(), other = new object();
            try
            {
                MapLayers.SetUiOverlayHidden(board, true, AirshipMapBoardHost.OverlayKeepFor(BoardPhase.GameAsks));
                Assert.That(MapLayers.UiOverlayHidden, Is.True);
                Assert.That(OverlayLayerDraws(AirshipMapBoardHost.AskLayer), Is.True, "the kept layer stays");
                foreach (int layer in new[] { 0, 1, 2, 4, 7, 8, 9, 10, 11, 12, 25, 28 })
                    Assert.That(OverlayLayerDraws(layer), Is.False, "layer " + layer);

                MapLayers.SetUiOverlayHidden(other, true);
                Assert.That(MapLayers.UiOverlayHidden, Is.True);
                Assert.That(OverlayLayerDraws(AirshipMapBoardHost.AskLayer), Is.False,
                    "the other owner keeps nothing: a layer draws only while every holder keeps it");

                MapLayers.SetUiOverlayHidden(board, false);
                Assert.That(MapLayers.UiOverlayHidden, Is.True, "one owner released: the other still holds");
                Assert.That(OverlayLayerDraws(AirshipMapBoardHost.AskLayer), Is.False);

                MapLayers.SetUiOverlayHidden(other, false);
                Assert.That(MapLayers.UiOverlayHidden, Is.False);
                Assert.That(OverlayLayerDraws(1) && OverlayLayerDraws(10) && OverlayLayerDraws(29), Is.True,
                    "released: the game's layers again");
                MapLayers.SetUiOverlayHidden(other, false);
                Assert.That(MapLayers.UiOverlayHidden, Is.False, "released twice: nothing");
            }
            finally { MapLayers.ClearUiOverlayHoldsForTest(); }
        }

        [Test]
        public void AnOwnerRearmsItsKeepInPlace()
        {
            object board = new object();
            try
            {
                MapLayers.SetUiOverlayHidden(board, true, AirshipMapBoardHost.OverlayKeepFor(BoardPhase.GameAsks));
                MapLayers.SetUiOverlayHidden(board, true, AirshipMapBoardHost.OverlayKeepFor(BoardPhase.Board));
                Assert.That(MapLayers.UiOverlayHidden, Is.True, "still held");
                Assert.That(MapLayers.UiOverlayLayerKept(AirshipMapBoardHost.AskLayer), Is.False,
                    "with the new keep: nothing kept");
                MapLayers.SetUiOverlayHidden(board, false);
                Assert.That(MapLayers.UiOverlayHidden, Is.False);
            }
            finally { MapLayers.ClearUiOverlayHoldsForTest(); }
        }

        // ---- the board host's hold ----

        [Test]
        public void TheBoardKeepsOnlyTheGamesQuestionWhileTheGameAsks()
        {
            foreach (BoardPhase phase in new[] { BoardPhase.Off, BoardPhase.Board, BoardPhase.Driving })
            {
                Assert.That(AirshipMapBoardHost.OverlayKeepFor(phase), Is.Null, phase.ToString());
                Assert.That(AirshipMapBoardHost.KeepsOverlayLayer(phase, AirshipMapBoardHost.AskLayer), Is.False,
                    phase.ToString());
            }
            var asking = AirshipMapBoardHost.OverlayKeepFor(BoardPhase.GameAsks);
            Assert.That(asking, Is.Not.Null);
            for (int layer = 0; layer <= 47; layer++)
                Assert.That(asking!(layer), Is.EqualTo(layer == 29), "layer " + layer);
            Assert.That(AirshipMapBoardHost.OverlayKeepFor(BoardPhase.GameAsks), Is.SameAs(asking),
                "one predicate, not a delegate per hold");
        }

        [Test]
        public void TheGamesScreenIsHeldOnlyWhileTheFlowIsNotOff()
        {
            Assert.That(AirshipMapBoardHost.HoldsGameUi(BoardPhase.Off), Is.False,
                "Off releases the overlay and the HELP line");
            foreach (BoardPhase phase in new[] { BoardPhase.Board, BoardPhase.Driving, BoardPhase.GameAsks })
                Assert.That(AirshipMapBoardHost.HoldsGameUi(phase), Is.True, phase.ToString());
            Assert.That(AirshipMapBoardHost.HelpWindow, Is.EqualTo(1), "the NavMap's HELP line is message window 1");
        }

        // ---- the HELP line (MessageView) ----

        [Test]
        public void AMessageWindowDrawsWhenShownAndNotHeld()
        {
            Assert.That(MessageView.ShouldDrawMessageWindow(shown: true, hiddenByOwner: false), Is.True);
            Assert.That(MessageView.ShouldDrawMessageWindow(shown: false, hiddenByOwner: false), Is.False,
                "the game closed it");
            Assert.That(MessageView.ShouldDrawMessageWindow(shown: true, hiddenByOwner: true), Is.False);
            Assert.That(MessageView.ShouldDrawMessageWindow(shown: false, hiddenByOwner: true), Is.False);
        }

        [Test]
        public void AHiddenMessageWindowIsNotDrawnAndTheGamesOwnShowHideStays()
        {
            var panel = new VisualElement { name = "message-1" };
            panel.style.display = DisplayStyle.Flex;
            object board = new object();
            try
            {
                MessageView.HideMessageWindow(board, AirshipMapBoardHost.HelpWindow, true);
                Assert.That(MessageView.WindowHiddenByOwner(1), Is.True);
                Assert.That(MessageView.WindowHiddenByOwner(2), Is.False, "only the window named");
                // as a window made while held is, and one held after it was made
                MessageView.ApplyOwnerHide(panel, MessageView.WindowHiddenByOwner(1));
                Assert.That(panel.style.visibility.value, Is.EqualTo(Visibility.Hidden));
                Assert.That(panel.style.display.value, Is.EqualTo(DisplayStyle.Flex),
                    "display is the game's own show/hide: not written");
                // the game closes the window and opens it again: its show/hide stays display, and the hold stands
                panel.style.display = DisplayStyle.None;
                panel.style.display = DisplayStyle.Flex;
                Assert.That(panel.style.visibility.value, Is.EqualTo(Visibility.Hidden));
            }
            finally { MessageView.ClearHiddenMessageWindowsForTest(); }
            MessageView.ApplyOwnerHide(panel, MessageView.WindowHiddenByOwner(1));
            Assert.That(panel.style.visibility.keyword, Is.EqualTo(StyleKeyword.Null), "released: its own visibility again");
            Assert.That(panel.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void TwoOwnersHoldAMessageWindowHiddenUntilBothRelease()
        {
            object board = new object(), other = new object();
            try
            {
                MessageView.HideMessageWindow(board, 1, true);
                MessageView.HideMessageWindow(board, 1, true);
                MessageView.HideMessageWindow(other, 1, true);
                Assert.That(MessageView.WindowHiddenByOwner(1), Is.True);
                MessageView.HideMessageWindow(board, 1, false);
                Assert.That(MessageView.WindowHiddenByOwner(1), Is.True, "one owner released: the other still holds it");
                MessageView.HideMessageWindow(other, 1, false);
                Assert.That(MessageView.WindowHiddenByOwner(1), Is.False);

                MessageView.HideMessageWindow(board, 2, true);
                Assert.That(MessageView.WindowHiddenByOwner(1), Is.False, "one owner, another window");
                Assert.That(MessageView.WindowHiddenByOwner(2), Is.True);
                Assert.That(MessageView.ShouldDrawMessageWindow(shown: true, hiddenByOwner: true), Is.False);
                // out of range: nothing held, nothing thrown
                MessageView.HideMessageWindow(board, 32, true);
                Assert.That(MessageView.WindowHiddenByOwner(2), Is.True, "the hold from before stands");
                Assert.That(MessageView.WindowHiddenByOwner(31), Is.False);
            }
            finally { MessageView.ClearHiddenMessageWindowsForTest(); }
        }

        // ---- the board screen seam ----

        /// <summary>A screen for the tests: what the host did to it, and the player's confirm and back on it.</summary>
        private sealed class FakeScreen : IAirshipMapScreen
        {
            public bool IsOpen { get; private set; }
            /// <summary>What OpenLive answers (false: a screen whose stage could not be built).</summary>
            public bool OpensLive = true;
            public int Opens, Closes;
            public AirshipMapWorld? World { get; set; }
            public Action? CancelRequested { get; set; }
            public event Action<int>? PlaceConfirmed;

            public bool OpenLive()
            {
                Opens++;
                if (!OpensLive) return false;
                IsOpen = true;
                return true;
            }

            public void Close()
            {
                Closes++;
                IsOpen = false;
            }

            public int Selected = -1;
            public bool SelectPlace(int index)
            {
                if (!IsOpen || World == null || (uint)index >= (uint)World.Places.Length) return false;
                Selected = index;
                return true;
            }

            /// <summary>The player confirmed place <paramref name="index"/>.</summary>
            public void Confirm(int index) => PlaceConfirmed?.Invoke(index);

            /// <summary>The player backed out.</summary>
            public void Back() => CancelRequested?.Invoke();

            /// <summary>How many listeners the confirmed-place event has.</summary>
            public int Listeners => PlaceConfirmed?.GetInvocationList().Length ?? 0;
        }

        private static FakeScreen ScreenWithPlaces() =>
            new FakeScreen { World = new AirshipMapWorld { Places = AirshipMapData.BuildPlaces(0x07f5, null) } };

        [Test]
        public void AModsSelectionIsMadeOnOurScreen()
        {
            // Lane menu-instant-select (mod API 67): under the board the game's own cursor is held still, so a mod reads
            // and moves the one the player sees, and its trigger is the pick a player makes.
            var flow = new NavMapBoardFlow();
            var link = new BoardScreenLink(flow);
            var screen = ScreenWithPlaces();
            var places = screen.World!.Places;
            var ids = new byte[] { (byte)places[4].DestId, (byte)places[1].DestId, (byte)places[7].DestId };
            BoardFacts list = new BoardFacts(true, true, false, new NavMapRead(true, 0, 2, ids[0]), true, ids, 3, MenuJumpState.Free);
            Assert.That(AirshipMapBoardHost.SelectMenuRow(flow, link.Bound, 1, false), Does.Contain("busy"), "not up yet");
            link.Step(screen, flow.Tick(list, 0));

            Assert.That(AirshipMapBoardHost.SelectMenuRow(flow, link.Bound, 2, false), Is.Null);
            Assert.That((screen.Selected, flow.Phase), Is.EqualTo((7, BoardPhase.Board)), "the row's place, and nothing picked");
            foreach (int row in new[] { -1, 3, 99 })
                Assert.That(AirshipMapBoardHost.SelectMenuRow(flow, link.Bound, row, true), Is.Not.Null, "row " + row);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));

            var menu = new GameMenuState { Kind = GameMenuKind.AirshipList, Row = 0, Count = 3, Selectable = true, Triggerable = true };
            try
            {
                AirshipMapSelection.Publish(2, 3, ids[2]);
                AirshipMapBoardHost.OverlayMenu(flow, ref menu);
                Assert.That((menu.Row, menu.Selectable, menu.Triggerable), Is.EqualTo((2, true, true)), "the row the player sees");
                Assert.That(AirshipMapBoardHost.SelectMenuRow(flow, link.Bound, 1, true), Is.Null);
                Assert.That((screen.Selected, flow.Phase, flow.TargetDest), Is.EqualTo((1, BoardPhase.Driving, (int)ids[1])));
                AirshipMapBoardHost.OverlayMenu(flow, ref menu);
                Assert.That((menu.Selectable, menu.Triggerable), Is.EqualTo((false, false)), "one pick at a time");
                Assert.That(AirshipMapBoardHost.SelectMenuRow(flow, link.Bound, 0, true), Does.Contain("busy"));
                var top = new GameMenuState { Kind = GameMenuKind.AirshipMenu, Row = 1, Count = 3, Selectable = true };
                AirshipMapBoardHost.OverlayMenu(flow, ref top);
                Assert.That((top.Row, top.Selectable), Is.EqualTo((1, true)), "another menu is left as the game has it");
            }
            finally { AirshipMapSelection.Clear(); }
        }

        // ---- lane menu-instant-select-lists: where a mod's selection goes (review 1, findings 1 to 3) ----

        [Test]
        public void ACallForTheFirstMenuNeverGoesToTheClosingList()
        {
            // After Cancel on the list the game's first menu is up a few frames before the board leaves Board: a call for
            // it was applied to the list there, and lost.
            foreach (var phase in new[] { BoardPhase.Board, BoardPhase.Driving })
            {
                string why = ModRuntime.RouteGameMenu(GameMenuKind.AirshipMenu, phase, false, true, false, out bool onBoard);
                Assert.That((why, onBoard), Is.EqualTo(("another screen has the input", false)), phase + ": refused, and said so");
                why = ModRuntime.RouteGameMenu(GameMenuKind.AirshipList, phase, false, true, false, out onBoard);
                Assert.That((why, onBoard), Is.EqualTo(((string?)null, true)), phase + ": the list is the board's");
            }
            // the board let go of the input: the game's
            foreach (var kind in new[] { GameMenuKind.AirshipMenu, GameMenuKind.AirshipList })
                foreach (var phase in new[] { BoardPhase.Off, BoardPhase.GameAsks })
                {
                    string why = ModRuntime.RouteGameMenu(kind, phase, false, false, false, out bool onBoard);
                    Assert.That((why, onBoard), Is.EqualTo(((string?)null, false)), kind + " in " + phase);
                }
        }

        [Test]
        public void APausedGameOrAnotherScreenRefusesUnderTheBoardToo()
        {
            foreach (var phase in new[] { BoardPhase.Board, BoardPhase.Driving, BoardPhase.Off })
            {
                bool board = phase != BoardPhase.Off;
                string why = ModRuntime.RouteGameMenu(GameMenuKind.AirshipList, phase, true, board, false, out bool onBoard);
                Assert.That((why, onBoard), Is.EqualTo(("the game is paused", false)), phase + ", paused");
                why = ModRuntime.RouteGameMenu(GameMenuKind.AirshipList, phase, false, true, true, out onBoard);
                Assert.That((why, onBoard), Is.EqualTo(("another screen has the input", false)), phase + ", the bug report box");
            }
        }

        [Test]
        public void TheHostTellsTheBoardsCaptureFromAnothers()
        {
            var go = new GameObject("host");
            try
            {
                var host = go.AddComponent<GameHost>();
                object board = new object(), box = new object();
                Assert.That((host.Captured, host.CapturedBesides(board)), Is.EqualTo((false, false)));
                host.Capture(board, true);
                Assert.That((host.Captured, host.CapturedBesides(board), host.CapturedBesides(box)), Is.EqualTo((true, false, true)));
                host.Capture(box, true);
                Assert.That(host.CapturedBesides(board), Is.True, "the box over the board");
                host.Capture(board, false);
                Assert.That(host.CapturedBesides(board), Is.True, "the box alone");
                host.Capture(box, false);
                Assert.That(host.CapturedBesides(board), Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void UnderTheBoardTheRowsShownAreTheBoardsOwn()
        {
            var ids = new byte[24];
            for (int i = 0; i < ids.Length; i++) ids[i] = (byte)(i + 1);
            var flow = new NavMapBoardFlow();
            var link = new BoardScreenLink(flow);
            link.Step(ScreenWithPlaces(),
                flow.Tick(new BoardFacts(true, true, false, new NavMapRead(true, 0, 23, 1), true, ids, 24, MenuJumpState.Free), 0));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            GameMenuState Seen(int row, int top, int visible)
            {
                AirshipMapSelection.Publish(row, 24, ids[row], top, visible);
                // the game's hidden list, held where it opened
                var menu = new GameMenuState { Kind = GameMenuKind.AirshipList, Row = 0, Count = 24, Top = 0, Visible = 15, Selectable = true };
                AirshipMapBoardHost.OverlayMenu(flow, ref menu);
                return menu;
            }
            try
            {
                var m = Seen(19, 9, 12);
                Assert.That((m.Row, m.Top, m.Visible), Is.EqualTo((19, 9, 12)), "the board's own window");
                // the wheel scrolled the cursor out of the window, or the screen said no window: the one that shows the cursor
                foreach (var (row, top, visible) in new[] { (0, 9, 12), (23, 0, 12), (19, 0, 0), (0, 0, 0), (5, 99, 12) })
                {
                    m = Seen(row, top, visible);
                    Assert.That(m.Row, Is.EqualTo(row));
                    Assert.That(m.Row, Is.InRange(m.Top, m.Top + m.Visible - 1), $"row {row}, top {top}, {visible} shown: {m.Top} {m.Visible}");
                    Assert.That((m.Top >= 0, m.Top + m.Visible <= m.Count), Is.EqualTo((true, true)), $"row {row}: inside the list");
                }
            }
            finally { AirshipMapSelection.Clear(); }
        }

        private static BoardFacts TheList(int destId) =>
            new BoardFacts(true, true, false, new NavMapRead(true, 0, 5, destId));

        [Test]
        public void TheBoardRunsTheFactoriesScreenElseItsOwnView()
        {
            var fake = new FakeScreen();
            try
            {
                Assert.That(AirshipMapScreens.Factory, Is.Null, "the core sets no factory");
                Assert.That(AirshipMapBoardHost.Screen(), Is.Null, "EditMode installs no AirshipMapView");
                AirshipMapScreens.Factory = () => fake;
                Assert.That(AirshipMapBoardHost.Screen(), Is.SameAs(fake));
                AirshipMapScreens.Factory = () => null;
                Assert.That(AirshipMapBoardHost.Screen(), Is.Null, "a factory with no screen: the core's view, none here");
            }
            finally { AirshipMapScreens.Factory = null; }
        }

        [Test]
        public void TheLinkOpensBindsAndReleasesAFakeScreen()
        {
            var flow = new NavMapBoardFlow();
            var link = new BoardScreenLink(flow);
            var screen = ScreenWithPlaces();
            var places = screen.World!.Places;
            BoardFacts list = TheList(places[2].DestId);

            // the board is shown with no screen to run: nothing
            link.Step(null, new BoardAction(true, true, 0));
            Assert.That(link.Bound, Is.Null);

            link.Step(screen, new BoardAction(true, true, 0));
            Assert.That(screen.Opens, Is.EqualTo(1), "opened live, once");
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(link.Bound, Is.SameAs(screen));
            Assert.That(screen.CancelRequested, Is.Not.Null, "the host takes the screen's cancel");
            Assert.That(screen.Listeners, Is.EqualTo(1), "and its confirmed place");
            link.Step(screen, new BoardAction(true, true, 0));
            Assert.That(screen.Opens, Is.EqualTo(1), "open already: not again");

            // the flow is Off: a confirmed place is the flow's to refuse, and nothing moves
            screen.Confirm(2);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));

            // on the game's list the confirmed place is the flow's pick, by its destination id
            flow.Tick(list, 0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            screen.Confirm(2);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Driving));
            Assert.That(flow.TargetDest, Is.EqualTo(places[2].DestId));

            // the screen's cancel is the flow's: the drive is abandoned with one Cancel
            screen.Back();
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Driving), "not before the flow ticks");
            var a = flow.Tick(list, 0.1);
            Assert.That(a.TapScan, Is.EqualTo(NavMapBoardFlow.CancelScan));
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));

            // the board goes: closed once, and let go
            link.Step(screen, new BoardAction(false, false, 0));
            Assert.That(screen.Closes, Is.EqualTo(1));
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(link.Bound, Is.Null);
            Assert.That(screen.CancelRequested, Is.Null);
            Assert.That(screen.Listeners, Is.Zero);
            link.Step(screen, new BoardAction(false, false, 0));
            Assert.That(screen.Closes, Is.EqualTo(1), "not the link's any more");
            flow.Tick(list, 0.2);
            screen.Confirm(0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board), "a released screen's confirm reaches nothing");
            screen.Back();
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
        }

        [Test]
        public void AScreenThatCannotOpenGivesTheGameItsListBack()
        {
            var flow = new NavMapBoardFlow();
            var link = new BoardScreenLink(flow);
            var screen = new FakeScreen { OpensLive = false };
            BoardFacts list = TheList(19);
            flow.Tick(list, 0);
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));

            link.Step(screen, new BoardAction(true, true, 0));
            Assert.That(screen.Opens, Is.EqualTo(1));
            Assert.That(link.Bound, Is.Null, "never bound");
            Assert.That(screen.CancelRequested, Is.Null);
            var a = flow.Tick(list, 0.1);
            Assert.That(a.TapScan, Is.EqualTo(NavMapBoardFlow.CancelScan), "one Cancel: the game closes its own list");
        }

        [Test]
        public void AnotherScreenTakesTheBoundOnesPlace()
        {
            var link = new BoardScreenLink(new NavMapBoardFlow());
            var first = new FakeScreen();
            var second = new FakeScreen();
            link.Step(first, new BoardAction(true, true, 0));
            link.Step(second, new BoardAction(true, true, 0));
            Assert.That(second.Opens, Is.EqualTo(1));
            Assert.That(link.Bound, Is.SameAs(second));
            Assert.That(first.Listeners, Is.Zero, "the first is let go");
            Assert.That(first.CancelRequested, Is.Null);
            link.Unbind();
            Assert.That(second.Listeners, Is.Zero);
            Assert.That(link.Bound, Is.Null);
            link.Unbind();
            Assert.That(link.Bound, Is.Null, "harmless twice");
        }
    }
}
