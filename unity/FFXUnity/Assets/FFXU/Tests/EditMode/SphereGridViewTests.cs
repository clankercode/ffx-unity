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
    }
}