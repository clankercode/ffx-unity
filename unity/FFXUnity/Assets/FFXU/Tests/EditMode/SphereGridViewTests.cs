using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B32: the sphere grid view's game-coordinate to screen mapping.</summary>
    public sealed class SphereGridViewTests
    {
        [Test]
        public void PickStaysMutedAfterAFailedGoalUntilTheCursorMovesOn()
        {
            // Lane B417: a goal that gave up while the game still asks for a move target must not have the node under the
            // cursor shown as a fresh pick (Confirm Move, Move & Sweep). The card stays off until the cursor moves, the
            // screen changes or the player picks a node; a goal that ended well mutes nothing.
            const FFXU.Runtime.UI.SphereGrid.SphereGridMode Pick = FFXU.Runtime.UI.SphereGrid.SphereGridMode.ChooseMoveTarget;
            const FFXU.Runtime.UI.SphereGrid.SphereGridMode Browse = FFXU.Runtime.UI.SphereGrid.SphereGridMode.Browse;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            Assert.That(view.PickMuted, Is.False);
            view.NoteGoalEnded(error: false, Pick, 7);
            Assert.That(view.PickMuted, Is.False, "a goal that ended well leaves the card alone");
            view.NoteGoalEnded(error: true, Browse, 7);
            Assert.That(view.PickMuted, Is.False, "nothing to mute outside the move-target screen");

            view.NoteGoalEnded(error: true, Pick, 7);
            Assert.That(view.PickMuted, Is.True, "the node a failed goal left the cursor on is not a pick");
            view.NoteCursor(Pick, 7);
            Assert.That(view.PickMuted, Is.True, "the same node on the same screen stays muted");
            view.NoteCursor(Pick, 8);
            Assert.That(view.PickMuted, Is.False, "a moved cursor is the player's pick again");

            view.NoteGoalEnded(error: true, Pick, 7);
            view.InspectNodeForTest(3);
            Assert.That(view.PickMuted, Is.False, "a clicked node is a fresh pick");
            view.NoteGoalEnded(error: true, Pick, 7);
            view.NoteCursor(Browse, 7);
            Assert.That(view.PickMuted, Is.False, "another screen lifts it");
        }

        [Test]
        public void StatsFollowSelectedCharacterAndInPlaceSnapshotUpdates()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var snapshot = new FFXU.Api.Snapshot();
            snapshot.Save.Valid = true;
            snapshot.Save.Members.Add(new FFXU.Api.PartyMember { MaxHp = 400, Stats = new byte[] { 10 } });
            snapshot.Save.Members.Add(new FFXU.Api.PartyMember { MaxHp = 600, Stats = new byte[] { 20 } });
            var render = typeof(SphereGridView).GetMethod("RenderStats", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);
            Assert.That(render, Is.Not.Null, "Grid should render the selected member's stats");
            var stats = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-stats");
            var strength = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(stats, "sphere-stat-2");
            render.Invoke(view, new object[] { snapshot, 0 });
            Assert.That(strength.text, Is.EqualTo("10"));
            render.Invoke(view, new object[] { snapshot, 1 });
            Assert.That(strength.text, Is.EqualTo("20"));
            snapshot.Save.Members[1].Stats[0] += 4;
            render.Invoke(view, new object[] { snapshot, 1 });
            Assert.That(strength.text, Is.EqualTo("24"));
        }

        [Test]
        public void StatsRowMapsMaxHpMaxMpAndAllEightEffectiveStatsInSaveOrder()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var snapshot = new FFXU.Api.Snapshot();
            snapshot.Save.Valid = true;
            // ply_save +0x24/+0x28/+0x2f..+0x36 (MsSetSaveParam equipment-adjusted effective values):
            // HP, MP, Str, Def, Mag, MDef, Agi, Lck, Eva, Acc.
            snapshot.Save.Members.Add(new FFXU.Api.PartyMember
            {
                MaxHp = 572,
                MaxMp = 244,
                Stats = new byte[] { 18, 31, 6, 7, 42, 26, 31, 28 },
            });
            var render = typeof(SphereGridView).GetMethod("RenderStats", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);
            render.Invoke(view, new object[] { snapshot, 0 });
            var stats = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-stats");
            string[] expected = { "572", "244", "18", "31", "6", "7", "42", "26", "31", "28" };
            for (int i = 0; i < expected.Length; i++)
            {
                var label = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(
                    stats, $"sphere-stat-{i}");
                Assert.That(label.text, Is.EqualTo(expected[i]), $"stat cell {i}");
            }
        }

        [Test]
        public void HoverSwitchesFromEmptyToUnactivatedStatNode()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            for (int i = 0; i < 4; i++) board.AddNode(0, 0, 0xffff);
            board.AddNode(0, 0, 0);
            board.AddNode(25, 0, 1);
            var text = new UiText();
            var names = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_grid", Flags).GetValue(text);
            names.Add(0, "Empty node");
            names.Add(1, "Strength +1");
            type.GetField("_pointerInside", Flags).SetValue(view, true);
            var hovered = type.GetField("_hoveredNode", Flags);
            var update = type.GetMethod("UpdateHoverTooltip", Flags);
            var title = (UnityEngine.UIElements.Label)type.GetField("_hoverTitle", Flags).GetValue(view);
            hovered.SetValue(view, 4);
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(title.text, Is.EqualTo("Empty node"));
            hovered.SetValue(view, 5);
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(title.text, Is.EqualTo("Strength +1"));
        }

        [Test]
        public void ViewMapsGameCoordinatesAroundTheCursorAtTheZoomScale()
        {
            var origin = new UnityEngine.Vector2(640, 380);
            var center = new UnityEngine.Vector2(100, 200);
            Assert.That(SphereGridView.Map(center, center, 0.5f, origin), Is.EqualTo(origin));
            Assert.That(SphereGridView.Map(new UnityEngine.Vector2(110, 190), center, 0.5f, origin),
                Is.EqualTo(origin + new UnityEngine.Vector2(5, -5)));
            Assert.That(SphereGridView.Map(new UnityEngine.Vector2(110, 190), center, 0.125f, origin),
                Is.EqualTo(origin + new UnityEngine.Vector2(1.25f, -1.25f)));
        }

        [Test]
        public void PanelRowsAreRebuiltOnlyWhenWhatTheyShowChanges()
        {
            var p = new FFXU.Runtime.UI.SphereGrid.SphereGridPanel
            {
                Panel = 7, Rows = 2, Columns = 1, Count = 2, EntryCount = 2, Update = 10, Cursor = 0,
            };
            p.Entries[0].B = 0x1f;
            p.Entries[1].B = 0x1e;
            ulong key = SphereGridView.PanelKey(p);
            // A new game update, a cursor move or the scroll animation re-uses the rows (no decode a frame).
            p.Update = 11; p.Cursor = 1; p.Scroll = 0x0101;
            Assert.That(SphereGridView.PanelKey(p), Is.EqualTo(key));
            // A different row, lock, first shown row or panel rebuilds them.
            p.Entries[1].Locked = true;
            Assert.That(SphereGridView.PanelKey(p), Is.Not.EqualTo(key));
            p.Entries[1].Locked = false;
            p.First = 1;
            Assert.That(SphereGridView.PanelKey(p), Is.Not.EqualTo(key));
            p.First = 0; p.Panel = 11;
            Assert.That(SphereGridView.PanelKey(p), Is.Not.EqualTo(key));
        }

        [Test]
        public void PanelRowsUseTheGamesNameOrTheirOwnId()
        {
            // Menu-text panels 6/7/9/10/11 use the native name (MsMenuGetText(9, B)).
            Assert.That(SphereGridView.RowName(7, 0x11, 0x1f, "Use", "", ""), Is.EqualTo("Use"));
            Assert.That(SphereGridView.RowName(6, 0, 0x1e, "Move", "", ""), Is.EqualTo("Move"));
            Assert.That(SphereGridView.RowName(11, 0, 0x2c, "Yes", "", ""), Is.EqualTo("Yes"));
            Assert.That(SphereGridView.RowName(9, 0, 0x2c, "", "", ""), Is.EqualTo("#44"));
            // The item panel uses item id B; the ability lists use command id A.
            Assert.That(SphereGridView.RowName(8, 0, 0x2049, "", "", "Ability Sphere"), Is.EqualTo("Ability Sphere"));
            Assert.That(SphereGridView.RowName(8, 0, 0xff, "", "", ""), Is.EqualTo(""));
            Assert.That(SphereGridView.RowName(3, 0x3001, 1, "", "Cheer", ""), Is.EqualTo("Cheer"));
            Assert.That(SphereGridView.RowName(2, 0x3001, 1, "", "", ""), Is.EqualTo("#12289"));
            // No guessed labels for other panels.
            Assert.That(SphereGridView.RowName(1, 0, 9, "", "", ""), Is.EqualTo("#9"));
            Assert.That(SphereGridView.RowName(1, 0, 0, "", "", ""), Is.EqualTo(""));
        }

        [Test]
        public void EverySphereGridPanelHeaderMatchesItsGameList()
        {
            // eiAbmStart (upstream/ffx-rust crates/ffx-sg/src/abmap.rs:2280-2285):
            //   panel 1 -> stat panel (STATUS)
            //   panel 2 -> kind 0x41 (SPECIAL)
            //   panel 3 -> kind 0x40 (SKILL)
            //   panel 4 -> kind 0x45 (WHITE MAGIC)
            //   panel 5 -> kind 0x44 (BLACK MAGIC)
            //   panel 6 -> compact hint ("")
            //   panel 7 -> COMMAND (Move / Use)
            //   panel 8 -> USE SPHERE (item list)
            //   panel 11 -> CONFIRM MOVE? / EXIT SPHERE GRID?
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var panelHeader = typeof(SphereGridView).GetMethod("PanelHeaderText", Any);
            Assert.That(panelHeader, Is.Not.Null, "SphereGridView.PanelHeaderText");

            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            string HeaderFor(short panel, uint handler = 0)
            {
                var p = new FFXU.Runtime.UI.SphereGrid.SphereGridPanel { Panel = panel, Handler = handler };
                return (string)panelHeader!.Invoke(panelHeader.IsStatic ? null : view, new object[] { p });
            }

            Assert.That(HeaderFor(1), Is.EqualTo("STATUS"));
            Assert.That(HeaderFor(2), Is.EqualTo("SPECIAL"));
            Assert.That(HeaderFor(3), Is.EqualTo("SKILL"));
            Assert.That(HeaderFor(4), Is.EqualTo("WHITE MAGIC"), "panel 4 is filled with kind 0x45 (White Magic)");
            Assert.That(HeaderFor(5), Is.EqualTo("BLACK MAGIC"), "panel 5 is filled with kind 0x44 (Black Magic)");
            Assert.That(HeaderFor(6), Is.EqualTo(""));
            Assert.That(HeaderFor(FFXU.Runtime.UI.SphereGrid.SphereGridPanel.CommandPanel), Is.EqualTo("COMMAND"));
            Assert.That(HeaderFor(FFXU.Runtime.UI.SphereGrid.SphereGridPanel.ItemsPanel), Is.EqualTo("USE SPHERE"));
            Assert.That(HeaderFor(FFXU.Runtime.UI.SphereGrid.SphereGridPanel.ConfirmPanel, 0), Is.EqualTo("CONFIRM MOVE?"));
            Assert.That(HeaderFor(FFXU.Runtime.UI.SphereGrid.SphereGridPanel.ConfirmPanel, FFXU.Runtime.UI.SphereGrid.SphereGridBoard.HandlerQuit), Is.EqualTo("EXIT SPHERE GRID?"));
        }

        [Test]
        public void DockPanelsFlowBelowTopBarInHudColumnAndNeverOverlapStats()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);

            var column = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-hud-column");
            var topBar = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-topbar");
            var stats = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-stats");
            var dockArea = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-dock-area");
            var panel = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-panel");
            var inspector = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-inspector");

            var subRow = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-topbar-subrow");
            var extraStock = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                root, "sphere-extra-stock-bar");
            Assert.That(column, Is.Not.Null, "HUD needs a flex-column container so docks never overlap the stats row");
            Assert.That(dockArea, Is.Not.Null, "dock panels need a flex-flow area below the top bar");
            Assert.That(topBar.parent, Is.SameAs(column), "top bar is a direct child of the HUD column");
            Assert.That(subRow, Is.Not.Null, "top bar has a second row shared by stats and extra sphere stock");
            Assert.That(subRow.parent, Is.SameAs(topBar), "sub-row sits directly inside the top bar");
            Assert.That(stats.parent, Is.SameAs(subRow), "stats row sits inside the top bar's sub-row");
            Assert.That(extraStock, Is.Not.Null, "extra sphere stock row exists");
            Assert.That(extraStock.parent, Is.SameAs(subRow), "extra sphere stock sits beside stats in the top bar's sub-row");
            Assert.That(dockArea.parent, Is.SameAs(column), "dock area is a sibling of the top bar in the HUD column");
            Assert.That(column.IndexOf(dockArea), Is.GreaterThan(column.IndexOf(topBar)),
                "dock area flows below the top bar on Frame 0 and at every aspect ratio");
            Assert.That(panel.parent, Is.SameAs(dockArea),
                "the [V] status hint and list panels live inside the dock area, never at a fixed root top offset");
            Assert.That(inspector.parent, Is.SameAs(dockArea),
                "the node inspector lives inside the dock area below the top bar");

            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-sphere-grid.uss"));
            var colRule = System.Text.RegularExpressions.Regex.Match(uss, @"\.sg-hud-column\s*\{([^}]*)\}");
            Assert.That(colRule.Success, Is.True, ".sg-hud-column rule exists");
            Assert.That(colRule.Groups[1].Value, Does.Contain("flex-direction: column;"));

            var topRule = System.Text.RegularExpressions.Regex.Match(uss, @"(?<!\S)\.sg-topbar\s*\{([^}]*)\}");
            Assert.That(topRule.Success, Is.True, ".sg-topbar rule exists");
            Assert.That(topRule.Groups[1].Value, Does.Not.Contain("position: absolute;"),
                ".sg-topbar stays in flex flow so its real height pushes docks down");
            Assert.That(topRule.Groups[1].Value, Does.Contain("flex-shrink: 0;"));

            var dockRule = System.Text.RegularExpressions.Regex.Match(uss, @"\.sg-dock-area\s*\{([^}]*)\}");
            Assert.That(dockRule.Success, Is.True, ".sg-dock-area rule exists");
            Assert.That(dockRule.Groups[1].Value, Does.Contain("flex-grow: 1;").And.Contain("margin-top:"));

            var panelRule = System.Text.RegularExpressions.Regex.Match(uss, @"(?<!\S)\.sg-panel\s*\{([^}]*)\}");
            Assert.That(panelRule.Success, Is.True, ".sg-panel rule exists");
            Assert.That(panelRule.Groups[1].Value, Does.Contain("top: 0;"),
                ".sg-panel anchors to the top of .sg-dock-area, not a fixed screen pixel offset");
        }

        [Test]
        public void DockAreaKeepsMinimum160PxHeightWithoutReintroducingTopBarOverlap()
        {
            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-sphere-grid.uss"));

            var colRule = System.Text.RegularExpressions.Regex.Match(uss, @"\.sg-hud-column\s*\{([^}]*)\}");
            Assert.That(colRule.Success, Is.True, ".sg-hud-column rule exists");
            Assert.That(colRule.Groups[1].Value, Does.Not.Contain("overflow: hidden;"),
                ".sg-hud-column must not clip .sg-dock-area when a very short window hits the 160 px floor");

            var dockRule = System.Text.RegularExpressions.Regex.Match(uss, @"\.sg-dock-area\s*\{([^}]*)\}");
            Assert.That(dockRule.Success, Is.True, ".sg-dock-area rule exists");
            Assert.That(dockRule.Groups[1].Value, Does.Contain("min-height: 160px;"),
                ".sg-dock-area floors dock max-height at 160 px in very short windows while keeping short panels compact");

            var panelRule = System.Text.RegularExpressions.Regex.Match(uss, @"(?<!\S)\.sg-panel\s*\{([^}]*)\}");
            Assert.That(panelRule.Success, Is.True, ".sg-panel rule exists");
            Assert.That(panelRule.Groups[1].Value, Does.Contain("max-height: 100%;").And.Contain("top: 0;"));

            var inspRule = System.Text.RegularExpressions.Regex.Match(uss, @"(?<!\S)\.sg-inspector\s*\{([^}]*)\}");
            Assert.That(inspRule.Success, Is.True, ".sg-inspector rule exists");
            Assert.That(inspRule.Groups[1].Value, Does.Contain("max-height: 100%;").And.Contain("top: 0;"));
        }

        [Test]
        public void SyncDockLayoutUsesDockAreaWorldBoundAndTracksDockAndHeightChanges()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var lastDockTop = type.GetField("_lastDockTop", Flags);
            Assert.That(lastDockTop, Is.Not.Null);

            // Unlaid-out dock area (worldBound.y == NaN/0) should not fabricate a fallback from _topBar.layout.yMax.
            var syncArea = type.GetMethod("SyncDockLayout", Flags, null, new[] { typeof(UnityEngine.Rect) }, null);
            Assert.That(syncArea, Is.Not.Null);
            bool unlaid = (bool)syncArea.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 768) });
            Assert.That(unlaid, Is.False, "unlaid-out dock area must not invent a fallback _lastDockTop");
            Assert.That((float)lastDockTop.GetValue(view), Is.EqualTo(-1f));

            var syncWithY = type.GetMethod("SyncDockLayout", Flags, null,
                new[] { typeof(UnityEngine.Rect), typeof(float) }, null);
            Assert.That(syncWithY, Is.Not.Null, "SyncDockLayout(Rect, float) seam should exist");

            // Too-short area and unlaid-out Y both return false.
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 90), 120f }), Is.False);
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 768), float.NaN }), Is.False);
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 768), 0f }), Is.False);

            // First laid-out reading records rounded dockTop and reports dockMoved.
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 768), 112.4f }), Is.True);
            Assert.That((float)lastDockTop.GetValue(view), Is.EqualTo(112f));

            // Within 1 px vertically and 2 px area height does not churn.
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 769), 112.9f }), Is.False);

            // Header wrap shifting dockTop by > 1 px reports dockMoved and updates _lastDockTop.
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1024, 768), 142.2f }), Is.True);
            Assert.That((float)lastDockTop.GetValue(view), Is.EqualTo(142f));

            // Window height change > 2 px at same dockTop reports dockMoved.
            Assert.That((bool)syncWithY.Invoke(view, new object[] { new UnityEngine.Rect(0, 0, 1280, 600), 142f }), Is.True);
            Assert.That((float)lastDockTop.GetValue(view), Is.EqualTo(142f));

            // Source guard: dead _topBar.layout.yMax fallback removed.
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "FFXU/Runtime/UI/SphereGridView.cs"));
            Assert.That(src, Does.Not.Contain("_topBar.layout.yMax"),
                "dead _topBar.layout.yMax fallback should be removed");
            Assert.That(src, Does.Contain("_dockArea.worldBound.y"),
                "SyncDockLayout should read _dockArea.worldBound.y directly");
        }

        [Test]
        public void ExploreSelfTestIgnoresParkedPartyActorsAndUsesFieldMenuOffTutorialMap()
        {
            const System.Reflection.BindingFlags StaticFlags = System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var testType = typeof(FFXU.Runtime.SphereGridSelfTest);
            var targetAt = testType.GetMethod("TargetAt", StaticFlags);
            Assert.That(targetAt, Is.Not.Null);

            // Reproduces devsave 109 (map 203 sins02): player at (223,29,964), party slots 2..7 parked at (0,0,0).
            var devsave109 = new FFXU.Api.Snapshot();
            devsave109.World.Map = 203;
            devsave109.Actors.Add(new FFXU.Api.Actor { Kind = 0, Id = 1, Position = new UnityEngine.Vector3(223, 29, 964) });
            for (ushort id = 2; id <= 7; id++)
                devsave109.Actors.Add(new FFXU.Api.Actor { Kind = 0, Id = id, Position = UnityEngine.Vector3.zero });

            object[] args = new object[] { devsave109, UnityEngine.Vector3.zero };
            bool foundOn109 = (bool)targetAt.Invoke(null, args);
            Assert.That(foundOn109, Is.False,
                "devsave 109 parked party slots at (0,0,0) must not be chosen as an NPC walk target");

            var shouldMenu = testType.GetMethod("ShouldUseMenuExplore", StaticFlags);
            Assert.That(shouldMenu, Is.Not.Null, "ShouldUseMenuExplore helper should exist");
            Assert.That((bool)shouldMenu.Invoke(null, new object[] { "explore", devsave109 }), Is.True,
                "explore on a non-tutorial save should open the sphere grid from the field menu");
            Assert.That((bool)shouldMenu.Invoke(null, new object[] { "tutorial-trace", devsave109 }), Is.False);
            Assert.That((bool)shouldMenu.Invoke(null, new object[] { "skip", devsave109 }), Is.False);

            // Al Bhed ship tutorial (map 71) with Rikku (actor 41) keeps the tutorial walk.
            var tutorial = new FFXU.Api.Snapshot();
            tutorial.World.Map = 71;
            tutorial.Actors.Add(new FFXU.Api.Actor { Kind = 0, Id = 1, Position = new UnityEngine.Vector3(10, 0, 20) });
            tutorial.Actors.Add(new FFXU.Api.Actor { Kind = 0, Id = 2, Position = UnityEngine.Vector3.zero });
            tutorial.Actors.Add(new FFXU.Api.Actor { Kind = 0, Id = 41, Position = new UnityEngine.Vector3(50, 0, 80) });

            object[] tutArgs = new object[] { tutorial, UnityEngine.Vector3.zero };
            Assert.That((bool)targetAt.Invoke(null, tutArgs), Is.True, "Rikku (actor 41) is found on map 71");
            Assert.That((UnityEngine.Vector3)tutArgs[1], Is.EqualTo(FFXU.Runtime.GameStateView.FieldPoint(new UnityEngine.Vector3(50, 0, 80))));
            Assert.That((bool)shouldMenu.Invoke(null, new object[] { "explore", tutorial }), Is.False,
                "explore on the Al Bhed ship tutorial save keeps walking to Rikku");
        }

        [Test]
        public void ArcTessellationKeepsChordErrorUnderQuarterPixelAtAnyZoom()
        {
            float[] scales = new float[] { 0.18f, 0.26f, 0.62f, 1.25f, 2.40f, 3.20f };
            float[] worldRadii = new float[] { 40f, 95f, 145f };
            float[] sweeps = new float[] { 0.6f, 1.5707963f, 2.6f };
            float[] halfWidths = new float[] { 2.0f, 8.0f };
            var pts = new UnityEngine.Vector2[FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxArcSegments + 1];

            foreach (float scale in scales)
            {
                foreach (float worldR in worldRadii)
                {
                    float r = worldR * scale;
                    foreach (float halfW in halfWidths)
                    {
                        // Full cluster circle rule
                        int ringSegs = FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.ArcSegmentCount(
                            r, UnityEngine.Mathf.PI * 2f, halfW,
                            FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxChordErrorPx,
                            FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxRingSegments);
                        float ringStep = (UnityEngine.Mathf.PI * 2f) / ringSegs;
                        float ringSagitta = (r + halfW) * (1f - UnityEngine.Mathf.Cos(ringStep * 0.5f));
                        Assert.That(ringSagitta, Is.LessThanOrEqualTo(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxChordErrorPx + 0.01f),
                            $"ring sagitta at scale={scale} worldR={worldR} halfW={halfW} segs={ringSegs}");

                        // Link arc rule
                        foreach (float sweep in sweeps)
                        {
                            var sc = new UnityEngine.Vector2(500f, 400f);
                            var sa = sc + new UnityEngine.Vector2(r, 0f);
                            var sb = sc + new UnityEngine.Vector2(UnityEngine.Mathf.Cos(sweep) * r, UnityEngine.Mathf.Sin(sweep) * r);
                            int count = FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildArcPoints(sa, sb, sc, halfW, pts);
                            Assert.That(count, Is.GreaterThanOrEqualTo(3));

                            for (int k = 0; k < count - 1; k++)
                            {
                                var mid = (pts[k] + pts[k + 1]) * 0.5f;
                                float err = UnityEngine.Mathf.Abs((mid - sc).magnitude - r);
                                Assert.That(err, Is.LessThanOrEqualTo(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxChordErrorPx + 0.01f),
                                    $"arc chord error at scale={scale} worldR={worldR} sweep={sweep:F2} seg={k}/{count - 1}");
                            }
                        }
                    }
                }
            }

            // Zoomed-in large arc must exceed the old 8-segment cap so no facet edges show.
            var center = UnityEngine.Vector2.zero;
            float zoomedR = 130f * 3.20f;
            int zoomedCount = FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildArcPoints(
                new UnityEngine.Vector2(zoomedR, 0f),
                new UnityEngine.Vector2(0f, zoomedR),
                center, 8f, pts);
            Assert.That(zoomedCount - 1, Is.GreaterThan(16), "zoomed-in 90-deg arc must adaptively subdivide beyond 8 segments");
        }

        [Test]
        public void StripJoinsShareVerticesWithZeroGapAndUniformWidth()
        {
            const float halfW = 6.5f;
            var sc = new UnityEngine.Vector2(200f, 200f);
            float r = 180f;
            var arcPts = new UnityEngine.Vector2[FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxArcSegments + 1];
            int arcCount = FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildArcPoints(
                sc + new UnityEngine.Vector2(r, 0f),
                sc + new UnityEngine.Vector2(-r * 0.5f, r * 0.8660254f),
                sc, halfW, arcPts);

            var verts = new UnityEngine.Vector2[arcCount * 2];
            var indices = new ushort[(arcCount - 1) * 6];
            FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildStripGeometry(
                arcPts, arcCount, halfW, closed: false, verts, indices, out int vCount, out int iCount);

            Assert.That(vCount, Is.EqualTo(arcCount * 2));
            Assert.That(iCount, Is.EqualTo((arcCount - 1) * 6));

            // Every consecutive pair of segments must share the exact same join vertex indices and positions (zero gap).
            for (int seg = 0; seg < arcCount - 2; seg++)
            {
                // Segment `seg` quad: (a0, b0, b1) + (a0, b1, a1) -> trailing edge is (b0, b1)
                ushort prevTrailLeft = indices[seg * 6 + 1];
                ushort prevTrailRight = indices[seg * 6 + 2];
                // Segment `seg + 1` quad: leading edge is (a0, a1)
                ushort nextLeadLeft = indices[(seg + 1) * 6 + 0];
                ushort nextLeadRight = indices[(seg + 1) * 6 + 5];

                Assert.That(nextLeadLeft, Is.EqualTo(prevTrailLeft), $"left edge index continuity at join {seg}");
                Assert.That(nextLeadRight, Is.EqualTo(prevTrailRight), $"right edge index continuity at join {seg}");
                Assert.That(UnityEngine.Vector2.Distance(verts[prevTrailLeft], verts[nextLeadLeft]), Is.EqualTo(0f));
                Assert.That(UnityEngine.Vector2.Distance(verts[prevTrailRight], verts[nextLeadRight]), Is.EqualTo(0f));

                // Perpendicular distance from each join vertex to both adjacent segment centerlines equals halfW.
                var dPrev = (arcPts[seg + 1] - arcPts[seg]).normalized;
                var nPrev = new UnityEngine.Vector2(-dPrev.y, dPrev.x);
                var dNext = (arcPts[seg + 2] - arcPts[seg + 1]).normalized;
                var nNext = new UnityEngine.Vector2(-dNext.y, dNext.x);
                var offRight = verts[prevTrailRight] - arcPts[seg + 1];
                Assert.That(UnityEngine.Mathf.Abs(UnityEngine.Vector2.Dot(offRight, nPrev) - halfW), Is.LessThan(1e-3f));
                Assert.That(UnityEngine.Mathf.Abs(UnityEngine.Vector2.Dot(offRight, nNext) - halfW), Is.LessThan(1e-3f));
            }

            // Closed ring: final segment wraps seamlessly back onto vertex 0/1 with zero gap.
            const int ringN = 36;
            var ringPts = new UnityEngine.Vector2[ringN];
            for (int k = 0; k < ringN; k++)
            {
                float a = k * (UnityEngine.Mathf.PI * 2f / ringN);
                ringPts[k] = new UnityEngine.Vector2(UnityEngine.Mathf.Cos(a) * 100f, UnityEngine.Mathf.Sin(a) * 100f);
            }
            var rVerts = new UnityEngine.Vector2[ringN * 2];
            var rIndices = new ushort[ringN * 6];
            FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildStripGeometry(
                ringPts, ringN, 2.5f, closed: true, rVerts, rIndices, out int rvCount, out int riCount);
            Assert.That(rvCount, Is.EqualTo(ringN * 2));
            Assert.That(riCount, Is.EqualTo(ringN * 6));
            int lastBase = (ringN - 1) * 6;
            Assert.That(rIndices[lastBase + 1], Is.EqualTo(rIndices[0]), "closed ring left seam wraps to vertex 0");
            Assert.That(rIndices[lastBase + 2], Is.EqualTo(rIndices[5]), "closed ring right seam wraps to vertex 1");
        }

        [Test]
        public void StripMiterCapsSharpTurnsWithoutSpikes()
        {
            const float halfW = 8f;
            float maxAllowed = halfW * FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.MaxMiterRatio + 1e-3f;
            var verts = new UnityEngine.Vector2[6];
            var indices = new ushort[12];

            // 90-degree turn: exact miter length is sqrt(2) * halfW (< MaxMiterRatio * halfW).
            var rightAngle = new[]
            {
                new UnityEngine.Vector2(0f, 0f),
                new UnityEngine.Vector2(100f, 0f),
                new UnityEngine.Vector2(100f, 100f),
            };
            FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildStripGeometry(
                rightAngle, 3, halfW, closed: false, verts, indices, out int v90, out _);
            Assert.That(v90, Is.EqualTo(6));
            float off90 = UnityEngine.Vector2.Distance(verts[2], rightAngle[1]);
            Assert.That(off90, Is.EqualTo(halfW * UnityEngine.Mathf.Sqrt(2f)).Within(1e-3f));

            // Sharp turns (20 deg, 5 deg interior angle) and exact 180 deg hairpin reversal must not shoot out.
            float[] interiorAnglesDeg = new[] { 40f, 20f, 5f, 0f };
            foreach (float deg in interiorAnglesDeg)
            {
                float rad = deg * UnityEngine.Mathf.Deg2Rad;
                var hairpin = new[]
                {
                    new UnityEngine.Vector2(0f, 0f),
                    new UnityEngine.Vector2(100f, 0f),
                    new UnityEngine.Vector2(100f - 100f * UnityEngine.Mathf.Cos(rad), 100f * UnityEngine.Mathf.Sin(rad)),
                };
                FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.BuildStripGeometry(
                    hairpin, 3, halfW, closed: false, verts, indices, out int vc, out _);
                Assert.That(vc, Is.EqualTo(6));
                for (int i = 2; i <= 3; i++)
                {
                    Assert.That(float.IsNaN(verts[i].x) || float.IsNaN(verts[i].y), Is.False);
                    float dist = UnityEngine.Vector2.Distance(verts[i], hairpin[1]);
                    Assert.That(dist, Is.LessThanOrEqualTo(maxAllowed),
                        $"sharp turn {deg} deg miter vertex {i} spiked to {dist:F2}px (limit {maxAllowed:F2}px)");
                }
            }
        }

        [Test]
        public void LinkColorsAndOutlinedAtlasCellMaintainContrastInBothLooks()
        {
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeLockColor.r, Is.GreaterThanOrEqualTo(0.90f));
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeLockColor.a, Is.GreaterThanOrEqualTo(0.90f));
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeClassicLockColor.r, Is.GreaterThanOrEqualTo(0.90f));
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeClassicLockColor.a, Is.GreaterThanOrEqualTo(0.90f));
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeBaseColor.a, Is.GreaterThanOrEqualTo(0.85f));
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridCanvas.EdgeClassicBaseColor.a, Is.GreaterThanOrEqualTo(0.85f));

            var renderLink = typeof(FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas).GetMethod(
                "RenderEdgeLinkCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(renderLink, Is.Not.Null);
            var pixels = new UnityEngine.Color32[FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.AtlasSize
                * FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.AtlasSize];
            renderLink.Invoke(null, new object[] { pixels, FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.CellEdgeLink });

            int cx = (FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.CellEdgeLink % FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.GridCols)
                * FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.CellSize;
            int cy = (FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.CellEdgeLink / FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.GridCols)
                * FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.CellSize;
            int stride = FFXU.Runtime.UI.SphereGrid.SphereGridIconAtlas.AtlasSize;

            // Center row (ly = 32, av = 0.0) is bright core; outer casing row (ly = 12, av = 0.61) is dark framing outline.
            var corePx = pixels[(cy + 32) * stride + (cx + 32)];
            var borderPx = pixels[(cy + 12) * stride + (cx + 32)];
            Assert.That(corePx.r, Is.GreaterThanOrEqualTo(240), "link ribbon core must stay bright");
            Assert.That(corePx.a, Is.GreaterThanOrEqualTo(245), "link ribbon core must be opaque");
            Assert.That(borderPx.r, Is.LessThanOrEqualTo(40), "link ribbon outer casing must be dark for bright-background contrast");
            Assert.That(borderPx.a, Is.GreaterThanOrEqualTo(180), "link ribbon outer casing must be clearly visible");
        }

        [Test]
        public void UnlockedCharactersLookupReadsGameActMaskFromBuiltBoard()
        {
            var src = new FFXU.Runtime.UI.SphereGrid.SphereGridBoard();
            src.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            src.SetKind(0, bits: 0x0000, amount: 0, glyph: 0x01); // Empty
            src.SetKind(1, bits: 0x0100, amount: 4, glyph: 0x0a); // HP +200
            src.SetKind(2, bits: 0x0400, amount: 0, command: 0x3001, glyph: 0x0e); // Ability
            src.SetKind(3, bits: 0x8000, amount: 0, glyph: 0x00); // Lv.3 Lock

            src.AddNode(0, 0, kind: 1, actMask: 0x55);   // node 0: Tidus(0), Auron(2), Wakka(4), Rikku(6)
            src.AddNode(40, 0, kind: 2, actMask: 0x02);  // node 1: Yuna(1)
            src.AddNode(80, 0, kind: 1, actMask: 0x00);  // node 2: unactivated
            src.AddNode(120, 0, kind: 3, actMask: 0x7f); // node 3: lock (ignored)
            src.AddNode(160, 0, kind: 0, actMask: 0x01); // node 4: empty (ignored)
            src.AddNode(200, 0, kind: 0xffff, actMask: 0x7f); // node 5: invalid

            // Round-trip through FXSB binary snapshot to verify end-to-end board state.
            var buf = new byte[FFXU.Runtime.UI.SphereGrid.SphereGridBoard.Bytes];
            Assert.That(src.Encode(buf), Is.EqualTo(FFXU.Runtime.UI.SphereGrid.SphereGridBoard.Bytes));
            var board = new FFXU.Runtime.UI.SphereGrid.SphereGridBoard();
            Assert.That(board.Parse(buf, buf.Length), Is.True);

            var dst = new int[FFXU.Runtime.UI.SphereGrid.SphereGridBoard.MaxCharacters];
            int n0 = board.UnlockedCharactersOf(0, dst);
            Assert.That(n0, Is.EqualTo(4));
            Assert.That(new[] { dst[0], dst[1], dst[2], dst[3] }, Is.EqualTo(new[] { 0, 2, 4, 6 }));

            int n1 = board.UnlockedCharactersOf(1, dst);
            Assert.That(n1, Is.EqualTo(1));
            Assert.That(dst[0], Is.EqualTo(1));

            Assert.That(board.UnlockedCharactersOf(2, dst), Is.EqualTo(0));
            Assert.That(board.UnlockedCharactersOf(3, dst), Is.EqualTo(0));
            Assert.That(board.UnlockedCharactersOf(4, dst), Is.EqualTo(0));
            Assert.That(board.UnlockedCharactersOf(5, dst), Is.EqualTo(0));
            Assert.That(board.UnlockedCharactersOf(-1, dst), Is.EqualTo(0));
            Assert.That(board.UnlockedCharactersOf(99, dst), Is.EqualTo(0));
        }

        [Test]
        public void HoverAndCursorCardsDisplayUnlockedCharactersForActiveNode()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(0, bits: 0x0000, amount: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0100, amount: 4, glyph: 0x0a); // HP +200
            board.SetKind(2, bits: 0x8000, amount: 0, glyph: 0x00); // Lv.3 Lock
            board.AddNode(0, 0, kind: 1, actMask: 0x45);   // node 0: Tidus(0), Auron(2), Rikku(6)
            board.AddNode(40, 0, kind: 1, actMask: 0x00);  // node 1: unactivated
            board.AddNode(80, 0, kind: 2, actMask: 0x00);  // node 2: lock
            board.CursorNode = 0;

            var text = new UiText();
            var names = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_grid", Flags).GetValue(text);
            names.Add(1, "HP +200");
            names.Add(2, "Lv.3 Lock");

            var update = type.GetMethod("UpdateHoverTooltip", Flags);
            var hoverBox = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-hover");
            var hoverTitle = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(root, "sphere-hover-title");
            var unlockedWrap = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-hover-unlocked");
            var unlockedLabel = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(root, "sphere-hover-unlocked-label");

            // 1. Pointer hover on multi-character unlocked node.
            type.GetField("_pointerInside", Flags).SetValue(view, true);
            type.GetField("_hoveredNode", Flags).SetValue(view, 0);
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(hoverBox.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(hoverTitle.text, Is.EqualTo("HP +200"));
            Assert.That(unlockedWrap.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(unlockedLabel.text, Is.EqualTo("Unlocked by"));
            for (int c = 0; c < FFXU.Runtime.UI.SphereGrid.SphereGridBoard.MaxCharacters; c++)
            {
                var chip = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, $"sphere-hover-unlock-{c}");
                bool expect = c == 0 || c == 2 || c == 6;
                Assert.That(chip.style.display.value != UnityEngine.UIElements.DisplayStyle.None, Is.EqualTo(expect),
                    $"pointer hover chip {c} visibility");
            }

            // 2. Pointer hover on unactivated stat node shows "Not yet unlocked".
            type.GetField("_hoveredNode", Flags).SetValue(view, 1);
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(unlockedLabel.text, Is.EqualTo("Not yet unlocked"));

            // 3. Pointer hover on lock node hides unlocked row.
            type.GetField("_hoveredNode", Flags).SetValue(view, 2);
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(unlockedWrap.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None));

            // 4. Keys/pad cursor with no pointer hover keeps the floating box hidden (current node details live in the footer).
            type.GetField("_pointerInside", Flags).SetValue(view, false);
            type.GetField("_hoveredNode", Flags).SetValue(view, -1);
            board.CursorNode = 0;
            update.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "passive floating cursor box next to character must stay hidden without pointer hover");

            // Pointer hover over the cursor node still displays the hover card with active character chip highlighted.
            type.GetField("_pointerInside", Flags).SetValue(view, true);
            type.GetField("_hoveredNode", Flags).SetValue(view, 0);
            update.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(hoverTitle.text, Is.EqualTo("HP +200"));
            Assert.That(unlockedLabel.text, Is.EqualTo("Unlocked by"));
            var rikkuChip = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-hover-unlock-6");
            Assert.That(rikkuChip.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(rikkuChip.ClassListContains("sg-unlock-chip-active"), Is.True, "active character chip highlighted");

            // 5. Settled pointer hover allocates 0 bytes when hovered node and position do not change.
            update.Invoke(view, new object[] { text, 6 });
            long beforeAlloc = System.GC.GetAllocatedBytesForCurrentThread();
            update.Invoke(view, new object[] { text, 6 });
            long settledAlloc = System.GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            Assert.That(settledAlloc, Is.EqualTo(0L), "settled hover card update must allocate 0 bytes");

            // 6. Fit zoom keeps pointer hover visible while non-hovered cursor remains hidden.
            type.GetField("_scale", Flags).SetValue(view, 0.26f);
            type.GetField("_pointerInside", Flags).SetValue(view, false);
            type.GetField("_hoveredNode", Flags).SetValue(view, -1);
            update.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "floating box stays hidden without pointer hover at Fit zoom");
            type.GetField("_pointerInside", Flags).SetValue(view, true);
            type.GetField("_hoveredNode", Flags).SetValue(view, 0);
            update.Invoke(view, new object[] { text, 6 });
            Assert.That(hoverBox.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "pointer hover card must remain visible at Fit zoom");

            // 7. Unjoined character in ActMask and Japanese language switch refresh both hover card and footer chips.
            var langProp = typeof(UiText).GetProperty("Language", Flags);
            var renderFooter = type.GetMethod("RenderFooter", Flags);
            langProp.SetValue(text, "en");
            renderFooter.Invoke(view, new object[] { new FFXU.Api.Snapshot(), text, 0, 0, false });
            var footerNode = (UnityEngine.UIElements.Label)type.GetField("_footerNode", Flags).GetValue(view);
            Assert.That(footerNode.text, Does.Contain("Tidus").And.Contain("HP +200"));

            board.JoinedMask = 0x01; // only Tidus joined; Auron(2) and Rikku(6) not yet in party
            var chrNames = (string[])type.GetField("_chrNames", Flags).GetValue(view);
            chrNames[0] = "ティーダ";
            chrNames[2] = "アーロン";
            chrNames[6] = "リュック";
            names[1] = "ＨＰ＋２００";
            langProp.SetValue(text, "jp");
            renderFooter.Invoke(view, new object[] { new FFXU.Api.Snapshot(), text, 0, 0, false });
            update.Invoke(view, new object[] { text, 0 });
            Assert.That(hoverTitle.text, Is.EqualTo("ＨＰ＋２００"));
            Assert.That(footerNode.text, Does.Contain("ティーダ").And.Contain("ＨＰ＋２００"));
            var footerRikku = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-footer-unlock-6");
            Assert.That(footerRikku.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "unjoined character present in ActMask still displays its name chip");
            var footerRikkuLbl = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(footerRikku);
            Assert.That(footerRikkuLbl.text, Is.EqualTo("リュック"));
        }

        [Test]
        public void LinkTessellationCacheReusesGeometryWhileZoomUnchangedAndInvalidatesOnScaleOrBoardChange()
        {
            var board = new FFXU.Runtime.UI.SphereGrid.SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(1, bits: 0x0100, amount: 4, glyph: 0x0a);
            board.AddNode(100, 0, kind: 1);   // 0
            board.AddNode(0, 100, kind: 1);   // 1
            board.AddNode(0, 0, kind: 1);     // 2 (arc anchor)
            board.AddLink(0, 1, anchor: 2);   // 0: curved arc
            board.AddLink(0, 2);              // 1: straight
            board.RebuildAdjacencyIfNeeded();

            using var canvas = new FFXU.Runtime.UI.SphereGrid.SphereGridCanvas();
            canvas.BeginLinkCacheFrame(board, 1.25f);
            canvas.ResolveLinkStrip(board, 0, 1.25f, 4f, out var pts0, out var mit0, out int s0, out int c0);
            canvas.ResolveLinkStrip(board, 1, 1.25f, 4f, out _, out _, out _, out int c1);
            Assert.That(canvas.LastLinkCacheMisses, Is.EqualTo(2));
            Assert.That(canvas.LastLinkCacheHits, Is.EqualTo(0));
            Assert.That(c0, Is.GreaterThan(4));
            Assert.That(c1, Is.EqualTo(2));

            // Panning frame at same zoom: 100% cache hits, identical cached buffers, zero allocations.
            canvas.BeginLinkCacheFrame(board, 1.25f);
            long beforeAlloc = System.GC.GetAllocatedBytesForCurrentThread();
            canvas.ResolveLinkStrip(board, 0, 1.25f, 4f, out var pts0Hit, out var mit0Hit, out int s0Hit, out int c0Hit);
            canvas.ResolveLinkStrip(board, 1, 1.25f, 4f, out _, out _, out _, out _);
            long allocBytes = System.GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            Assert.That(canvas.LastLinkCacheHits, Is.EqualTo(2));
            Assert.That(canvas.LastLinkCacheMisses, Is.EqualTo(2));
            Assert.That(pts0Hit, Is.SameAs(pts0));
            Assert.That(mit0Hit, Is.SameAs(mit0));
            Assert.That(s0Hit, Is.EqualTo(s0));
            Assert.That(c0Hit, Is.EqualTo(c0));
            Assert.That(allocBytes, Is.EqualTo(0L), "cached link lookup during panning must allocate 0 bytes");

            // Zoom change invalidates cache and re-tessellates at new scale.
            canvas.BeginLinkCacheFrame(board, 2.50f);
            canvas.ResolveLinkStrip(board, 0, 2.50f, 4f, out _, out _, out _, out int cZoomed);
            Assert.That(canvas.LastLinkCacheMisses, Is.EqualTo(3));
            Assert.That(cZoomed, Is.GreaterThan(c0), "zooming in must increase adaptive arc subdivisions");

            // Board geometry change invalidates cache at the same scale.
            board.AddNode(200, 0, kind: 1);
            board.RebuildAdjacencyIfNeeded();
            canvas.BeginLinkCacheFrame(board, 2.50f);
            canvas.ResolveLinkStrip(board, 0, 2.50f, 4f, out _, out _, out _, out _);
            Assert.That(canvas.LastLinkCacheMisses, Is.EqualTo(4));
        }

        [Test]
        public void ZoomWhileDraggingKeepsCursorAnchoredAndFooterAvoidsToolbarOverlap()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.AddNode(-1000, -1000, kind: 1);
            board.AddNode(1000, 1000, kind: 1);
            board.RebuildAdjacencyIfNeeded();

            // Simulate active drag at scale 1.0, centered at (0, 0), pointer at (800, 400) on 1280x720.
            var area = new UnityEngine.Rect(0f, 0f, 1280f, 720f);
            var pointer = new UnityEngine.Vector2(800f, 400f);
            type.GetField("_scale", Flags).SetValue(view, 1.0f);
            type.GetField("_targetScale", Flags).SetValue(view, 1.0f);
            type.GetField("_center", Flags).SetValue(view, UnityEngine.Vector2.zero);
            type.GetField("_targetCenter", Flags).SetValue(view, UnityEngine.Vector2.zero);
            type.GetField("_dragging", Flags).SetValue(view, true);
            type.GetField("_lastPointerPos", Flags).SetValue(view, pointer);
            type.GetField("_lastDragPos", Flags).SetValue(view, pointer);

            var originMethod = type.GetMethod("CanvasOrigin", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var origin = (UnityEngine.Vector2)originMethod.Invoke(null, new object[] { area });
            var worldBefore = view.ViewCenter + (pointer - origin) / view.ViewScale;

            var zoomMethod = type.GetMethod("ZoomAroundPoint", Flags, null,
                new[] { typeof(UnityEngine.Vector2), typeof(float), typeof(UnityEngine.Rect) }, null);
            Assert.That(zoomMethod, Is.Not.Null);
            zoomMethod.Invoke(view, new object[] { pointer, 1.5f, area });

            // Immediate scale & anchor update while dragging keeps the world point under the cursor fixed.
            Assert.That(view.ViewScale, Is.EqualTo(1.5f).Within(1e-3f));
            var worldAfter = view.ViewCenter + (pointer - origin) / view.ViewScale;
            Assert.That(UnityEngine.Vector2.Distance(worldAfter, worldBefore), Is.LessThan(1e-2f),
                "zooming while dragging must keep the world point under the pointer anchored");

            // Footer responsive max-width keeps clear of bottom-right zoom toolbar at 4:3, 150%-scaled, and 21:9 widths.
            var syncFooter = type.GetMethod("SyncFooterMaxWidth", Flags);
            var footer = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-title");
            foreach (float width in new[] { 682f, 853f, 1024f, 1280f, 1920f })
            {
                syncFooter.Invoke(view, new object[] { width });
                float maxW = footer.style.maxWidth.value.value;
                Assert.That(maxW, Is.LessThanOrEqualTo(width - 379f).Or.EqualTo(220f).Within(1f),
                    $"footer max-width ({maxW:F0}px) must leave room for toolbar at width {width:F0}px");
            }
        }

        private static UiText MakeTestUiText()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var text = new UiText();
            var grid = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_grid", Flags).GetValue(text);
            grid[0] = "Empty node";
            grid[1] = "Lv. 3 Lock";
            grid[2] = "HP +300";
            grid[3] = "Defense +2";
            grid[4] = "Defense +3";
            grid[5] = "Agility +2";

            var kernel = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_kernel", Flags).GetValue(text);
            kernel[0x2046] = "Power Sphere";
            kernel[0x2047] = "Mana Sphere";
            kernel[0x2048] = "Speed Sphere";
            kernel[0x2049] = "Ability Sphere";
            kernel[0x204a] = "Fortune Sphere";
            kernel[0x2053] = "Lv. 1 Key Sphere";
            kernel[0x2054] = "Lv. 2 Key Sphere";
            kernel[0x2055] = "Lv. 3 Key Sphere";
            kernel[0x2056] = "Lv. 4 Key Sphere";
            kernel[0x2057] = "HP Sphere";
            kernel[0x2058] = "MP Sphere";
            kernel[0x2059] = "Strength Sphere";
            kernel[0x2060] = "Clear Sphere";
            return text;
        }

        [Test]
        public void LockNodeShowsActivateWhenAdjacentAndKeyHeldAndGreyedWithReasonOtherwise()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x8000, amount: 0, command: 0, glyph: 0x00); // Lv.3 Lock
            board.AddNode(0, 0, kind: 0);   // 0: standing
            board.AddNode(40, 0, kind: 1);  // 1: adjacent Lv.3 Lock
            board.AddNode(80, 0, kind: 1);  // 2: distant Lv.3 Lock
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            board.AddSphere(0x2055, sphereId: 15, count: 2, behaviour: 2, activates: 0x8000, range: 1, special: 3);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            var btnActivate = (UnityEngine.UIElements.Button)type.GetField("_btnActivate", Flags).GetValue(view);
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            // Adjacent Lv.3 Lock with Lv.3 Key held -> Activate button shown and enabled.
            view.InspectNodeForTest(1);
            Assert.That(btnActivate.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Adjacent lock with key sphere held must show Activate button");
            Assert.That(btnActivate.enabledSelf, Is.True,
                "Adjacent lock with key sphere held must enable Activate button");

            // Adjacent Lv.3 Lock with 0 Lv.3 Keys held -> Activate button shown, greyed out with reason.
            board.Spheres[0].Count = 0;
            view.InspectNodeForTest(1);
            Assert.That(btnActivate.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Adjacent lock without key sphere must still show greyed Activate button with reason");
            Assert.That(btnActivate.enabledSelf, Is.False);
            Assert.That(btnActivate.ClassListContains("sg-btn-disabled"), Is.True);
            Assert.That(btnActivate.text, Does.Contain("Lv. 3").Or.Contain("Lv.3").Or.Contain("Key"));

            // Distant Lv.3 Lock even with key held -> greyed out with "Not adjacent" reason.
            board.Spheres[0].Count = 2;
            view.InspectNodeForTest(2);
            Assert.That(btnActivate.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Distant lock must show greyed Activate button with reason");
            Assert.That(btnActivate.enabledSelf, Is.False);
            Assert.That(btnActivate.text, Does.Contain("adjacent").IgnoreCase);
        }

        [Test]
        public void EmptyAdjacentNodeShowsCollapsedFillSectionListingHeldFillSpheres()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.AddNode(0, 0, kind: 0);   // 0: standing
            board.AddNode(40, 0, kind: 0);  // 1: adjacent empty
            board.AddLink(0, 1);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            // Held HP Sphere (special 6), Strength Sphere (special 16), Clear Sphere (special 23 - NOT usable on empty!)
            board.AddSphere(0x2057, sphereId: 17, count: 4, behaviour: 2, activates: 0, range: 1, special: 6);
            board.AddSphere(0x2059, sphereId: 19, count: 2, behaviour: 2, activates: 0, range: 1, special: 16);
            board.AddSphere(0x2060, sphereId: 26, count: 5, behaviour: 2, activates: 0, range: 1, special: 23);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            view.InspectNodeForTest(1);

            var section = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-empty-fill");
            var body = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-empty-fill-body");
            Assert.That(section, Is.Not.Null, "Empty adjacent node must have a fill-sphere section");
            Assert.That(section.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(body, Is.Not.Null);
            Assert.That(body.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Empty-node fill section must be collapsed by default");
        }

        [Test]
        public void MouseCommandButtonExistsInToolbar()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var cmdBtn = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, "sphere-command-btn");
            Assert.That(cmdBtn, Is.Not.Null, "Toolbar must expose a mouse-only Command menu button");
            Assert.That(cmdBtn.text, Is.Not.Empty);
        }

        [Test]
        public void LongSweepPreviewGroupsByStatTypeWithSumsAndFlagsShortSpheresInRed()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0100, amount: 4, command: 0, glyph: 0x0a); // HP +200
            board.SetKind(2, bits: 0x0100, amount: 6, command: 0, glyph: 0x0a); // HP +300
            board.SetKind(3, bits: 0x0002, amount: 2, command: 0, glyph: 0x04); // Defense +2
            board.SetKind(4, bits: 0x0002, amount: 3, command: 0, glyph: 0x04); // Defense +3
            board.SetKind(5, bits: 0x0010, amount: 2, command: 0, glyph: 0x09); // Agility +2

            // Chain: 0(empty) -> 1..3(HP+200) -> 4(HP+300) -> 5..7(Def+2) -> 8..10(Def+3) -> 11(Agi+2)
            // Total Power nodes: 4 HP (+900) + 6 Defense (+15) = 10 Power needed; 1 Speed needed.
            board.AddNode(0, 0, kind: 0);
            board.AddNode(30, 0, kind: 1);
            board.AddNode(60, 0, kind: 1);
            board.AddNode(90, 0, kind: 1);
            board.AddNode(120, 0, kind: 2);
            board.AddNode(150, 0, kind: 3);
            board.AddNode(180, 0, kind: 3);
            board.AddNode(210, 0, kind: 3);
            board.AddNode(240, 0, kind: 4);
            board.AddNode(270, 0, kind: 4);
            board.AddNode(300, 0, kind: 4);
            board.AddNode(330, 0, kind: 5);
            for (int i = 0; i < 11; i++) board.AddLink((ushort)i, (ushort)(i + 1));
            board.SetCharacter(0, node: 0, slvAvail: 20);
            // Hold plenty of Power and Speed first to check full grouped sums.
            board.AddSphere(0x2046, sphereId: 0, count: 20, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2048, sphereId: 2, count: 5, behaviour: 1, activates: 0x00d0, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            var grid = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_grid", Flags).GetValue(text);
            grid[1] = "HP +200";
            var detail = (UnityEngine.UIElements.Label)type.GetField("_inspSweepDetail", Flags).GetValue(view);
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            view.InspectNodeForTest(11);
            Assert.That(detail.text, Does.Contain("4× HP (+900)"));
            Assert.That(detail.text, Does.Contain("6× Defense (+15)"));
            Assert.That(detail.text, Does.Not.Contain("more"), "Grouped preview must replace '+N more'");

            // Now make Power short (hold 5 < 10 needed): short Power sphere must be flagged red.
            board.Spheres[0].Count = 5;
            view.InspectNodeForTest(11);
            var shortLabels = UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Label>(
                root, className: "sg-insp-sphere-short").ToList();
            Assert.That(shortLabels.Count, Is.EqualTo(1), "Exactly the short Power sphere must carry the red short-stock class");
            Assert.That(shortLabels[0].text, Does.Contain("Power"));
        }

        [Test]
        public void StopBeforeSkippedNodeCheckboxExistsAndHaltsSweepBeforeFirstSkippedNode()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0001, amount: 4, command: 0, glyph: 0x02); // Strength +4 (Power)
            board.SetKind(2, bits: 0x0004, amount: 3, command: 0, glyph: 0x03); // Magic +3 (Mana)
            board.AddNode(0, 0, kind: 0);
            board.AddNode(30, 0, kind: 1); // Power #1 -> OK
            board.AddNode(60, 0, kind: 1); // Power #2 -> SHORT
            board.AddNode(90, 0, kind: 2); // Mana #1 -> after skipped node
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.SetCharacter(0, node: 0, slvAvail: 10);
            board.AddSphere(0x2046, sphereId: 0, count: 1, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2047, sphereId: 1, count: 5, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            var grid = (System.Collections.Generic.Dictionary<int, string>)typeof(UiText)
                .GetField("_grid", Flags).GetValue(text);
            grid[1] = "Strength +4";
            grid[2] = "Magic +3";
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            view.InspectNodeForTest(3);
            var toggle = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Toggle>(root, "sphere-stop-before-skip");
            Assert.That(toggle, Is.Not.Null, "Inspector must expose 'Stop before a skipped node (missing sphere)' checkbox under Move & Sweep");
            Assert.That(toggle.text, Is.EqualTo("Stop before a skipped node (missing sphere)"));

            // Default ON (lane B398): halts before skipped node 2 -> only activates node 1, never walks past node 2 to node 3.
            Assert.That(toggle.value, Is.True, "Stop before a skipped node must default to on");
            Assert.That(view.PreviewSweep, Is.Not.Null);
            Assert.That(view.PreviewSweep!.AllLights.Count, Is.EqualTo(1));
            Assert.That(view.PreviewSweep.AllLights[0].Node, Is.EqualTo(1));

            // Turn OFF: sweeps past skipped node 2 and activates node 1 and node 3 (2 lights).
            view.SetStopBeforeSkipForTest(false);
            Assert.That(toggle.value, Is.False);
            Assert.That(view.PreviewSweep!.AllLights.Count, Is.EqualTo(2));

            // Turn ON again: halts before skipped node 2 -> only activates node 1.
            view.SetStopBeforeSkipForTest(true);
            Assert.That(toggle.value, Is.True);
            Assert.That(view.PreviewSweep!.AllLights.Count, Is.EqualTo(1));
            Assert.That(view.PreviewSweep.AllLights[0].Node, Is.EqualTo(1));
            Assert.That(FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip, Is.True,
                "Checkbox must persist to UserSettings");
            Assert.That(view.PreviewSweep.HaltedBeforeSkip, Is.True);
        }

        [Test]
        public void EmptyFillSectionExpandsToListOnlyUsableFillSpheresAndPanelWheelStepsByOne()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01);
            board.AddNode(0, 0, kind: 0);
            board.AddNode(40, 0, kind: 0);
            board.AddLink(0, 1);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            board.AddSphere(0x2057, sphereId: 17, count: 4, behaviour: 2, activates: 0, range: 1, special: 6);  // HP
            board.AddSphere(0x2059, sphereId: 19, count: 2, behaviour: 2, activates: 0, range: 1, special: 16); // Strength
            board.AddSphere(0x2060, sphereId: 26, count: 5, behaviour: 2, activates: 0, range: 1, special: 23); // Clear (excluded)
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            view.InspectNodeForTest(1);
            Assert.That(view.EmptyFillCount, Is.EqualTo(2));
            Assert.That(view.EmptyFillExpanded, Is.False);
            view.EmptyFillExpanded = true;
            var body = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-empty-fill-body");
            Assert.That(body.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            var btn0 = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, "sphere-empty-fill-btn-0");
            var btn1 = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, "sphere-empty-fill-btn-1");
            var btn2 = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, "sphere-empty-fill-btn-2");
            Assert.That(btn0.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(btn1.style.display.value, Is.Not.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            Assert.That(btn2.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Clear Sphere must not appear in empty-node fill buttons");

            // Wheel over open Use Sphere panel steps cursor down/up by 1 row.
            var panel = view.Panel;
            panel.Open = true;
            panel.Shown = true;
            panel.Panel = FFXU.Runtime.UI.SphereGrid.SphereGridPanel.ItemsPanel;
            panel.Handler = FFXU.Runtime.UI.SphereGrid.SphereGridBoard.HandlerItems;
            panel.Rows = 6;
            panel.Columns = 1;
            panel.Count = 10;
            panel.EntryCount = 10;
            panel.Cursor = 2;

            Assert.That(view.HandlePanelWheelForTest(+3f), Is.True);
            Assert.That(view.Driver.PanelTargetRow, Is.EqualTo(3));
            Assert.That(view.HandlePanelWheelForTest(+3f), Is.True);
            Assert.That(view.Driver.PanelTargetRow, Is.EqualTo(4));
            Assert.That(view.HandlePanelWheelForTest(-3f), Is.True);
            Assert.That(view.Driver.PanelTargetRow, Is.EqualTo(3));
        }

        [Test]
        public void KeySphereFallbackNamesMatchGameItemIdsAndEmptyFillRequiresEmptyGlyph()
        {
            const System.Reflection.BindingFlags StaticNonPublic = System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic;
            var emptyText = (UiText)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(UiText));
            typeof(UiText).GetField("_kernel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(emptyText, new System.Collections.Generic.Dictionary<int, string>());
            var shortName = typeof(SphereGridView).GetMethod("SphereShortName", StaticNonPublic);
            Assert.That(shortName, Is.Not.Null);

            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2051 }), Is.EqualTo("Lv. 1 Key"));
            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2052 }), Is.EqualTo("Lv. 2 Key"));
            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2053 }), Is.EqualTo("Lv. 3 Key"));
            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2054 }), Is.EqualTo("Lv. 4 Key"));
            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2055 }), Is.EqualTo("HP"));
            Assert.That(shortName.Invoke(null, new object[] { emptyText, 0x2056 }), Is.EqualTo("MP"));

            // Game truth (abmap_special_effect): empty-node fill spheres apply strictly to panel type 0x01 (Empty),
            // never to a blank/sentinel kind with Bits == 0 and Glyph != 0x01.
            var board = new FFXU.Runtime.UI.SphereGrid.SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x00); // Non-empty sentinel glyph
            board.SetKind(1, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // True Empty node (ty == 1)
            board.AddNode(0, 0, kind: 1);
            board.AddNode(40, 0, kind: 0);
            board.AddLink(0, 1);
            board.SetCharacter(0, node: 0, slvAvail: 1);
            board.RebuildAdjacencyIfNeeded();

            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridPlanner.IsEmptyNodeInRange(board, 0, 0), Is.True);
            Assert.That(FFXU.Runtime.UI.SphereGrid.SphereGridPlanner.IsEmptyNodeInRange(board, 0, 1), Is.False,
                "Blank kind with Glyph != 0x01 must not be treated as a fillable Empty node");
        }

        [Test]
        public void StopBeforeSkipToggleNeverStealsFocusAndPreviewShowsHaltedRoute()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);

            // Toggle and its internal visual input must never take keyboard focus (avoiding Space/Enter double-toggle).
            var toggle = view.StopBeforeSkipToggle;
            Assert.That(toggle.focusable, Is.False);
            Assert.That(toggle.delegatesFocus, Is.False);
            var toggleInput = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                toggle, className: UnityEngine.UIElements.Toggle.inputUssClassName);
            Assert.That(toggleInput, Is.Not.Null);
            Assert.That(toggleInput.focusable, Is.False, "Toggle visualInput must not be focusable");

            // Halted sweep route preview: 0(Empty) -> 1(Str+4, 1 Power) -> 2(Str+4, SHORT) -> 3(Mag+3, 5 Mana), slvHave=1.
            // Full route to #3 needs 3 S.Lv (unaffordable), but halted sweep stops at #1 (1 S.Lv, affordable!).
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0001, amount: 4, command: 0, glyph: 0x02); // Strength +4 (Power)
            board.SetKind(2, bits: 0x0004, amount: 3, command: 0, glyph: 0x03); // Magic +3 (Mana)
            board.AddNode(0, 0, kind: 0);
            board.AddNode(30, 0, kind: 1);
            board.AddNode(60, 0, kind: 1);
            board.AddNode(90, 0, kind: 2);
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.SetCharacter(0, node: 0, slvAvail: 1);
            board.AddSphere(0x2046, sphereId: 0, count: 1, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2047, sphereId: 1, count: 5, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            view.SetStopBeforeSkipForTest(true);
            view.InspectNodeForTest(3);

            Assert.That(view.PreviewSweep, Is.Not.Null);
            Assert.That(view.PreviewSweep!.HaltedBeforeSkip, Is.True);
            Assert.That(view.PreviewSweep.CanAfford, Is.True);
            var routeLinks = (int[])type.GetField("_previewRouteLinks", Flags).GetValue(view);
            var affordable = (bool)type.GetField("_previewAffordable", Flags).GetValue(view);
            Assert.That(routeLinks, Is.Not.Null);
            Assert.That(routeLinks.Length, Is.EqualTo(1), "Canvas route preview must stop at HaltNode when halted");
            Assert.That(affordable, Is.True, "Halted sweep within S.Lv budget must preview as affordable");

            // CLI override --sphere-grid-stop-before-skip=off overrides saved true without mutating UserSettings.Current.
            Assert.That(FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip, Is.True);
            SphereGridView.SetStopBeforeSkipCliForTest(false);
            view.InspectNodeForTest(3);
            Assert.That(toggle.value, Is.False, "CLI override=off must take effect in SphereGridView");
            Assert.That(view.PreviewSweep!.HaltedBeforeSkip, Is.False);
            Assert.That(FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip, Is.True,
                "CLI override must not mutate saved settings");

            // CLI override=on overrides saved false without mutating UserSettings.Current.
            FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip = false;
            SphereGridView.SetStopBeforeSkipCliForTest(true);
            view.InspectNodeForTest(3);
            Assert.That(toggle.value, Is.True, "CLI override=on must take effect in SphereGridView");
            Assert.That(view.PreviewSweep!.HaltedBeforeSkip, Is.True);
            Assert.That(FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip, Is.False);

            // Interactive checkbox toggle supersedes the session CLI override and persists to UserSettings.
            view.SetStopBeforeSkipForTest(false);
            Assert.That(toggle.value, Is.False);
            Assert.That(view.PreviewSweep!.HaltedBeforeSkip, Is.False);
            Assert.That(FFXU.Runtime.UserSettings.Current.SphereGridStopBeforeSkip, Is.False);
            SphereGridView.ResetStopBeforeSkipForTest();
        }

        [Test]
        public void PanelWheelScrollStaysSilentAndAllowsImmediateRowClickAndKeyCancel()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.Open = true;
            board.FadeFrame = 30;
            board.AddNode(0, 0, kind: 0);
            board.SetCharacter(0, node: 0, slvAvail: 5);

            var panel = view.Panel;
            panel.Open = true;
            panel.Shown = true;
            panel.Panel = FFXU.Runtime.UI.SphereGrid.SphereGridPanel.ItemsPanel;
            panel.Handler = FFXU.Runtime.UI.SphereGrid.SphereGridBoard.HandlerItems;
            panel.Rows = 6;
            panel.Columns = 1;
            panel.Count = 10;
            panel.EntryCount = 10;
            panel.Cursor = 2;

            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_mode", Flags).SetValue(view, FFXU.Runtime.UI.SphereGrid.SphereGridMode.ItemsPanel);

            // Wheel notch down -> driver steps to row 3 without flashing sweep banner or disabling Command button.
            Assert.That(view.HandlePanelWheelForTest(+3f), Is.True);
            Assert.That(view.Driver.Active, Is.True);
            Assert.That(view.Driver.PanelTargetRow, Is.EqualTo(3));

            type.GetMethod("RenderSweepBannerAndToast", Flags).Invoke(view, new object[] { 10.0 });
            type.GetMethod("RenderToolbar", Flags).Invoke(view, null);
            var sweepBanner = (UnityEngine.UIElements.VisualElement)type.GetField("_sweepBanner", Flags).GetValue(view);
            Assert.That(sweepBanner.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),
                "Mouse wheel panel scroll must not flash the top-center sweep banner");
            Assert.That(view.CommandButton.enabledSelf, Is.True,
                "Mouse wheel panel scroll must not disable the Command toolbar button");

            // Clicking a panel row while wheel scroll is active must supersede it immediately rather than dropping the click.
            type.GetMethod("OnPanelRowClicked", Flags).Invoke(view, new object[] { 5 });
            Assert.That(view.Driver.PanelTargetRow, Is.EqualTo(5),
                "Clicking a panel row while wheel scroll settles must immediately select that row");

            // Same-frame real keyboard input cancels any pending driver goal before emitting a tap (no double input).
            var taps = new System.Collections.Generic.List<int>();
            view.Driver.Tick(board, panel, blocked: false, playerActed: true, now: 10.0, (scan, _) => taps.Add(scan));
            Assert.That(taps, Is.Empty, "Same-frame key press must cancel pending click/wheel goal with zero taps");
            Assert.That(view.Driver.Active, Is.False);
        }

        [Test]
        public void SteadyFrameInspectorFillSectionAndLongSweepAllocateZeroBytes()
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = (FFXU.Runtime.UI.SphereGrid.SphereGridBoard)type.GetField("_board", Flags).GetValue(view);
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.Open = true;
            board.FadeFrame = 30;
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01); // Empty
            board.SetKind(1, bits: 0x0100, amount: 4, command: 0, glyph: 0x0a); // HP +200
            board.SetKind(2, bits: 0x0002, amount: 3, command: 0, glyph: 0x04); // Defense +3
            board.SetKind(3, bits: 0x8000, amount: 0, command: 0, glyph: 0x12); // Lv.1 Lock
            board.AddNode(0, 0, kind: 0);
            board.AddNode(30, 0, kind: 0); // adjacent empty
            board.AddNode(60, 0, kind: 1);
            board.AddNode(90, 0, kind: 2);
            board.AddNode(120, 0, kind: 1);
            board.AddNode(0, 30, kind: 3); // adjacent lock
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.AddLink(3, 4);
            board.AddLink(0, 5);
            board.SetCharacter(0, node: 0, slvAvail: 10);
            board.AddSphere(0x2046, sphereId: 0, count: 2, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(0x2051, sphereId: 10, count: 2, behaviour: 2, activates: 0, range: 1, special: 1);
            board.AddSphere(0x2055, sphereId: 15, count: 3, behaviour: 2, activates: 0, range: 1, special: 6);
            board.AddSphere(0x2057, sphereId: 21, count: 2, behaviour: 2, activates: 0, range: 1, special: 16);
            board.RebuildAdjacencyIfNeeded();

            var text = MakeTestUiText();
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, text);

            var updatePreview = (System.Action<int, int, UiText>)System.Delegate.CreateDelegate(
                typeof(System.Action<int, int, UiText>), view, type.GetMethod("UpdateRoutePreview", Flags));
            var renderToolbar = (System.Action)System.Delegate.CreateDelegate(
                typeof(System.Action), view, type.GetMethod("RenderToolbar", Flags));
            var renderBanner = (System.Action<double>)System.Delegate.CreateDelegate(
                typeof(System.Action<double>), view, type.GetMethod("RenderSweepBannerAndToast", Flags));
            var fillScratch = new FFXU.Runtime.UI.SphereGrid.SphereStockEntry[12];

            // 1. Long grouped sweep with short spheres open.
            view.InspectNodeForTest(4);
            updatePreview(0, 0, text);
            renderToolbar();
            renderBanner(1.0);
            int allocSweep = Allocations.Least(() =>
            {
                for (int i = 0; i < 64; i++)
                {
                    updatePreview(0, 0, text);
                    renderToolbar();
                    renderBanner(1.0);
                }
            });
            Assert.That(allocSweep, Is.EqualTo(0), "Steady frame with long sweep inspector open must allocate 0 GC blocks");

            // 2. Empty node with Fill Empty Node section expanded.
            view.InspectNodeForTest(1);
            view.EmptyFillExpanded = true;
            updatePreview(0, 0, text);
            int allocFill = Allocations.Least(() =>
            {
                for (int i = 0; i < 64; i++)
                {
                    updatePreview(0, 0, text);
                    FFXU.Runtime.UI.SphereGrid.SphereGridPlanner.CollectEmptyNodeFillSpheres(board, 0, 1, fillScratch);
                    renderToolbar();
                }
            });
            Assert.That(allocFill, Is.EqualTo(0), "Steady frame with expanded empty-node fill section must allocate 0 GC blocks");

            // 3. Adjacent lock node inspector open.
            view.InspectNodeForTest(5);
            updatePreview(0, 0, text);
            int allocLock = Allocations.Least(() =>
            {
                for (int i = 0; i < 64; i++)
                {
                    updatePreview(0, 0, text);
                    renderToolbar();
                }
            });
            Assert.That(allocLock, Is.EqualTo(0), "Steady frame with lock inspector open must allocate 0 GC blocks");
        }

        [Test]
        public void HaltingARunWithEscapeOrStopToastsStoppedNotCancelled()
        {
            // Owner check 456: Stop / Esc during a Move & Sweep run says "Stopped"; closing the Auto-fill preview is unchanged.
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new SphereGridView(root);
            var type = typeof(SphereGridView);
            var board = view.Board;
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.SetKind(0, bits: 0x0000, amount: 0, command: 0, glyph: 0x01);
            board.SetKind(1, bits: 0x0001, amount: 4, command: 0, glyph: 0x02);
            board.AddNode(0, 0, kind: 0);
            board.AddNode(30, 0, kind: 1);
            board.AddNode(60, 0, kind: 1);
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            board.AddSphere(0x2046, sphereId: 0, count: 5, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.RebuildAdjacencyIfNeeded();
            type.GetField("_open", Flags).SetValue(view, true);
            type.GetField("_lastText", Flags).SetValue(view, MakeTestUiText());

            view.InspectNodeForTest(2);
            Assert.That(view.StartSweepForTest(), Is.True, "a sweep run is under way");
            Assert.That(view.DriverActive, Is.True);
            Assert.That(view.HandleEscape(), Is.True);
            Assert.That((string)type.GetField("_lastToastShown", Flags).GetValue(view), Is.EqualTo("Stopped"));
        }
    }
}