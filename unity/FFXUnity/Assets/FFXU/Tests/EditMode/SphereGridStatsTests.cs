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
    }
}
