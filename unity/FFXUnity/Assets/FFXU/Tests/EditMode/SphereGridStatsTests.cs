using System.Reflection;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B515: pure sphere-grid statistics on synthetic boards.</summary>
    public sealed class SphereGridStatsTests
    {
        private static SphereGridBoard Board()
        {
            var b = new SphereGridBoard();
            b.ResetSynthetic();
            b.SetKind(0, 0x0000, 0, 0, 0x01); // empty
            b.SetKind(1, 0x0001, 1, 0, 0x02); // Strength +1
            b.SetKind(2, 0x0001, 4, 0, 0x02); // Strength +4 (also creation-sphere kind 5)
            b.SetKind(3, 0x0100, 4, 0, 0x0a); // HP +200
            b.SetKind(4, 0x0100, 6, 0, 0x0a); // HP +300 (creation kind 0x23 index below)
            b.SetKind(5, 0x0001, 4, 0, 0x02); // duplicate creation-kind index used by node kind 5
            b.SetKind(6, 0x0200, 8, 0, 0x0b); // MP +40 (DisplayAmount 8*5)
            b.SetKind(7, 0x0400, 0, 0x3001, 0x0c); // White Magic ability
            b.SetKind(8, 0x0400, 0, 0x3002, 0x0d); // Black Magic ability
            b.SetKind(9, 0x8000, 0, 0, 0x12); // Lv.1 lock
            b.SetKind(10, 0x8000, 0, 0, 0x00); // Lv.3 lock
            b.SetKind(35, 0x0100, 6, 0, 0x0a); // kind index 0x23: HP creation target
            return b;
        }

        [Test]
        public void TotalsPercentagesAndAnyoneActivated()
        {
            var b = Board();
            b.AddNode(0, 0, 1, actMask: 0x01);
            b.AddNode(10, 0, 2, actMask: 0x02);
            b.AddNode(20, 0, 3, actMask: 0x03);
            b.AddNode(30, 0, 0, actMask: 0x01);
            b.AddNode(40, 0, 0xffff);
            var s = SphereGridStats.Compute(b, 0);
            Assert.That(s.TotalNodes, Is.EqualTo(4));
            Assert.That(s.ActivatedByCharacter, Is.EqualTo(3));
            Assert.That(s.ActivatedPercent, Is.EqualTo(75).Within(0.001));
            Assert.That(s.ActivatedByAnyone, Is.EqualTo(4));
            Assert.That(s.RemainingForCharacter, Is.EqualTo(1));
        }

        [Test]
        public void PerAmountBreakdownAndStatLeftComeFromKindData()
        {
            var b = Board();
            b.AddNode(0, 0, 1, actMask: 0x01);
            b.AddNode(10, 0, 2, actMask: 0x00);
            b.AddNode(20, 0, 3, actMask: 0x00);
            b.AddNode(30, 0, 4, actMask: 0x01);
            b.AddNode(40, 0, 6, actMask: 0x00);
            var s = SphereGridStats.Compute(b, 0);
            var str = s.FindType("Strength");
            Assert.That(str, Is.Not.Null);
            Assert.That(str.Total, Is.EqualTo(2));
            Assert.That(str.Activated, Is.EqualTo(1));
            Assert.That(str.Amounts.Count, Is.EqualTo(2));
            Assert.That(str.Amounts[0].DisplayAmount, Is.EqualTo(1));
            Assert.That(str.Amounts[1].DisplayAmount, Is.EqualTo(4));
            Assert.That(str.StatLeft, Is.EqualTo(4));
            var hp = s.FindType("HP");
            Assert.That(hp.Amounts.Count, Is.EqualTo(2));
            Assert.That(hp.StatLeft, Is.EqualTo(200));
        }

        [Test]
        public void PlayerFilledKindsCountedApartWithHonestLimit()
        {
            var b = Board();
            b.AddNode(0, 0, 35, actMask: 0x01); // 0x23 HP creation kind
            b.AddNode(10, 0, 3, actMask: 0x01); // original HP +200 kind index 3
            b.AddNode(20, 0, 0, actMask: 0x00);
            var s = SphereGridStats.Compute(b, 0);
            Assert.That(s.PlayerFilledMax, Is.EqualTo(1));
            Assert.That(s.PlayerFilledNote, Does.Contain("at most"));
            Assert.That(s.EmptyNodes, Is.EqualTo(1));
            var filled = s.FindType("Sphere-made (at most)");
            Assert.That(filled, Is.Not.Null);
            Assert.That(filled.Total, Is.EqualTo(1));
        }

        [Test]
        public void LocksVsKeysSharePlannerCounting()
        {
            var b = Board();
            b.AddNode(0, 0, 9);
            b.AddNode(10, 0, 9);
            b.AddNode(20, 0, 10);
            b.AddSphere(100, 1, 3, 1, 0, 1, 1);
            b.AddSphere(101, 3, 1, 1, 0, 1, 3);
            SphereGridPlanner.CountLocksAndKeys(b, out int[] locks, out int[] held);
            Assert.That(locks[1], Is.EqualTo(2));
            Assert.That(locks[3], Is.EqualTo(1));
            Assert.That(held[1], Is.EqualTo(3));
            var s = SphereGridStats.Compute(b, 0);
            Assert.That(s.Locks[1], Is.EqualTo(locks[1]));
            Assert.That(s.KeysHeld[3], Is.EqualTo(held[3]));
            Assert.That(s.FindType("Lv.1 Lock").Total, Is.EqualTo(2));
        }

        [Test]
        public void PanelStartsCollapsedAndTypeRowsExpandIndependently()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new FFXU.Runtime.UI.SphereGridView(root);
            Assert.That(view.StatsPanelOpen, Is.False, "collapsed by default");
            var strength = view.StatsTypeRowForTest("Strength");
            Assert.That(strength, Is.Not.Null);
            Assert.That(view.StatsTypeExpandedForTest("Strength"), Is.False);
            view.ToggleStatsTypeForTest("Strength");
            view.ToggleStatsTypeForTest("HP");
            Assert.That(view.StatsTypeExpandedForTest("Strength"), Is.True);
            Assert.That(view.StatsTypeExpandedForTest("HP"), Is.True);
            view.ToggleStatsTypeForTest("Strength");
            Assert.That(view.StatsTypeExpandedForTest("Strength"), Is.False);
            Assert.That(view.StatsTypeExpandedForTest("HP"), Is.True, "collapsing one type leaves another open");
            view.StatsPanelOpen = true;
            Assert.That(view.StatsPanelOpen, Is.True);
            var panel = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "sphere-stats-panel");
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
        }

        // Lane B569: the panel's title and its toolbar button name T only while T is the grid's (they kept "[T]"
        // after a mod had taken T). The player moves the free camera's key onto T and back.
        [Test]
        public void StatsLabelsNameTheKeyOnlyWhileItIsTheGrids()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new FFXU.Runtime.UI.SphereGridView(root);
            var button = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, "sphere-stats-btn");
            Assert.That(button, Is.Not.Null);
            var prefs = FFXU.Runtime.UserSettings.Current;
            var action = FFXU.Runtime.FfxuAction.FreeCamera;
            var was = FFXU.Runtime.FfxuKeys.KeyOf(prefs, action);
            Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"), "T free: the title names it");
            Assert.That(button!.text, Is.EqualTo("Stats [T]"), "and the button");
            view.StatsPanelOpen = true;
            Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▾ Grid Stats [T]"));
            Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, UnityEngine.InputSystem.Key.T, out var conflict), Is.True, conflict);
            try
            {
                Assert.That(FFXU.Runtime.UI.SphereGridView.StatsKeyFreeForTest, Is.False, "an FFXU action on T: the grid gives the key up");
                Assert.That(FFXU.Runtime.UI.SphereGridView.AutoKeyFreeForTest, Is.True, "G is still the grid's");
                view.RefreshKeyHintsForTest();
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▾ Grid Stats"), "the title names a key only when it works");
                Assert.That(button.text, Is.EqualTo("Stats"), "the button too");
                Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill [G]"), "and Auto-fill keeps its hint");
            }
            finally
            {
                Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, was, out var back), Is.True, back);
            }
            view.RefreshKeyHintsForTest();
            Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▾ Grid Stats [T]"), "T the grid's again: the hint is back");
            Assert.That(button.text, Is.EqualTo("Stats [T]"));
        }

        // Lane B569 review: Auto-fill's label names G by the same rule (FfxuKeys.ScreenKeyFree). The free camera's key
        // moves onto G: the button drops its hint, and the stats labels keep theirs.
        [Test]
        public void AutoFillNamesItsKeyOnlyWhileItIsTheGrids()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new FFXU.Runtime.UI.SphereGridView(root);
            Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill [G]"), "G free: the button names it");
            var prefs = FFXU.Runtime.UserSettings.Current;
            var action = FFXU.Runtime.FfxuAction.FreeCamera;
            var was = FFXU.Runtime.FfxuKeys.KeyOf(prefs, action);
            Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, UnityEngine.InputSystem.Key.G, out var conflict), Is.True, conflict);
            try
            {
                Assert.That(FFXU.Runtime.UI.SphereGridView.AutoKeyFreeForTest, Is.False, "an FFXU action on G: the grid gives the key up");
                Assert.That(FFXU.Runtime.UI.SphereGridView.StatsKeyFreeForTest, Is.True, "T is still the grid's");
                view.RefreshKeyHintsForTest();
                Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill"), "the button names a key only when it works");
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"), "and the stats labels keep theirs");
                Assert.That(view.StatsButtonTextForTest, Is.EqualTo("Stats [T]"));
            }
            finally
            {
                Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, was, out var back), Is.True, back);
            }
            view.RefreshKeyHintsForTest();
            Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill [G]"), "G the grid's again: the hint is back");
        }

        [Test]
        public void AbilitiesSplitByGlyphColour()
        {
            var b = Board();
            b.AddNode(0, 0, 7, actMask: 0x01);
            b.AddNode(10, 0, 8, actMask: 0x00);
            var s = SphereGridStats.Compute(b, 0);
            Assert.That(s.FindType("White Magic").Total, Is.EqualTo(1));
            Assert.That(s.FindType("White Magic").Activated, Is.EqualTo(1));
            Assert.That(s.FindType("Black Magic").Total, Is.EqualTo(1));
            Assert.That(s.FindType("Abilities").Total, Is.EqualTo(2));
        }

        [Test]
        public void ZeroAmountStatKindsFormNoBucket()
        {
            var b = Board();
            b.SetKind(1, 0x0001, 0, 0, 0x02); // Strength bit, amount 0: grants nothing
            b.AddNode(0, 0, 1, actMask: 0x00);
            var s = SphereGridStats.Compute(b, 0);
            var str = s.FindType("Strength");
            Assert.That(str, Is.Not.Null);
            Assert.That(str.Amounts.Count, Is.EqualTo(0), "amount-0 kind must not show a '+0' sub-row");
            Assert.That(str.Total, Is.EqualTo(0));
        }

        [Test]
        public void StatsKeyIgnoresCursorAndLinkTravelledButSeesActivationAndCharacter()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new FFXU.Runtime.UI.SphereGridView(root);
            var board = (SphereGridBoard)typeof(FFXU.Runtime.UI.SphereGridView)
                .GetField("_board", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
            board.SetKind(1, 0x0001, 4, 0, 0x02);
            board.AddNode(0, 0, 1, actMask: 0x00);
            board.AddNode(40, 0, 1, actMask: 0x00);
            board.AddLink(0, 1);
            board.SetCharacter(0, 0, 5);
            board.SetCharacter(1, 1, 5);

            ulong k0 = view.ComputeStatsKey(0);
            board.CursorNode = 1;                 // cursor move: model unchanged
            board.Links[0].Travelled = 0x03;      // link travelled: model unchanged
            Assert.That(view.ComputeStatsKey(0), Is.EqualTo(k0),
                "stats key must not change when only cursor/link state moves (no recompute mid-sweep)");
            Assert.That(view.ComputeStatsKey(1), Is.Not.EqualTo(k0), "character switch must re-key");

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            ulong k1 = view.ComputeStatsKey(0);
            long settled = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(k1, Is.EqualTo(k0));
            Assert.That(settled, Is.EqualTo(0L), "stats key must allocate 0 bytes per call");

            board.Nodes[0].ActMask = 0x01;        // node lit: model changes
            Assert.That(view.ComputeStatsKey(0), Is.Not.EqualTo(k0), "activation must re-key");
        }

        [Test]
        public void PooledRowsStartWithArrowGlyphsAndBodyIsScrollable()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using var view = new FFXU.Runtime.UI.SphereGridView(root);
            view.StatsTypeRowForTest("HP"); // seeds pooled rows
            var body = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.ScrollView>(root, "sphere-stats-body");
            Assert.That(body, Is.Not.Null, "stats body must be a ScrollView so clipped rows are reachable");
            var toggle = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(root, className: "sg-stats-arrow");
            Assert.That(toggle, Is.Not.Null);
            Assert.That(toggle!.text, Is.EqualTo("▸"), "pooled row arrow must show ▸ before any toggle");
        }
    }
}
