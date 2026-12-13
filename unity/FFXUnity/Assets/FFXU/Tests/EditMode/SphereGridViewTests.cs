using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B32: the sphere grid view's game-coordinate to screen mapping.</summary>
    public sealed class SphereGridViewTests
    {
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

            Assert.That(column, Is.Not.Null, "HUD needs a flex-column container so docks never overlap the stats row");
            Assert.That(dockArea, Is.Not.Null, "dock panels need a flex-flow area below the top bar");
            Assert.That(topBar.parent, Is.SameAs(column), "top bar is a direct child of the HUD column");
            Assert.That(stats.parent, Is.SameAs(topBar), "stats row sits inside the top bar");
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
    }
}