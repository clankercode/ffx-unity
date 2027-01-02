// The opponents' gauges: a long name and Break HP Limit stay in their columns, and the panel does not cover the
// turn order or the enemy overdrive gauge. Made-up values only.
#nullable enable
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class BattleHudViewTests
    {
        [Test]
        public void OpponentGaugesStayOffTheTurnOrderAndTheNumbersFit()
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var hud = new BattleHudView(host.Root);
            try
            {
                var safe = host.Root.Q(BattleLayout.Name);
                var command = new VisualElement { name = "battle-command", pickingMode = PickingMode.Ignore };
                command.style.position = Position.Absolute;
                command.style.left = 24;
                command.style.top = 90;
                command.style.width = 600; // a weapon/armor grid
                command.style.height = 500;
                safe.Add(command);

                BattleSides.StageForTest(new DuelSideSnapshot(0x51, 0x0e, BattleSides.TeamA));
                var s = new Snapshot { Update = 100, Save = new Save { Valid = true }, World = { Battle = true } };
                foreach (int slot in new[] { 0, 1, 2, 3, 4, 6 })
                    s.Battlers.Add(new Battler { Index = (byte)slot, Exists = true, Hp = 99999, MaxHp = 99999, Mp = 9999, MaxMp = 9999 });
                hud.Render(s, new UiText());
                foreach (var name in hud.RivalsPanel.Query<Label>(className: "party-name").ToList())
                    name.text = "A player with quite a long name";
                hud.ShowEnemyGaugeForTest("Sin", new BattlerInfo { Index = 20, Limit = 40, LimitMax = 100 });

                // one render, then layout: the first frame has no size, so geometry must place the panel
                Layout(host, 1280, 720, 1.62f);
                AssertOffTheTurnOrder(safe, hud, command, slid: false);

                Layout(host, 1280, 720, 1f);
                AssertOffTheTurnOrder(safe, hud, command, slid: true);

                var rivals = hud.RivalsPanel;
                Assert.That(rivals.resolvedStyle.maxWidth.value, Is.LessThanOrEqualTo(BattleHudView.RivalsWidthCap + .5f));
                var hp = rivals.Q<Label>(className: "party-value-hp");
                var mp = rivals.Q<Label>(className: "party-value-mp");
                Assert.That(hp.text, Is.EqualTo("99999 / 99999"));
                Assert.That(hp.resolvedStyle.textOverflow, Is.EqualTo(TextOverflow.Ellipsis));
                Assert.That(hp.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.NoWrap));
                float need = hp.MeasureTextSize(hp.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(40f), "the number was measured");
                Assert.That(need, Is.LessThanOrEqualTo(hp.parent.parent.contentRect.width + .5f), "Break HP Limit fits the HP column");
                Assert.That(hp.worldBound.xMax, Is.LessThanOrEqualTo(mp.worldBound.xMin + .5f), "it does not paint into MP");

                var who = rivals.Q<Label>(className: "party-name");
                Assert.That(who.resolvedStyle.textOverflow, Is.EqualTo(TextOverflow.Ellipsis));
                Assert.That(who.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.NoWrap));
                Assert.That(who.layout.width, Is.LessThanOrEqualTo(74.5f));
                float nameNeed = who.MeasureTextSize(who.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(nameNeed, Is.GreaterThan(who.contentRect.width + 1f), "a long name would have overflowed, and is cut");
                Assert.That(who.worldBound.xMax, Is.LessThanOrEqualTo(rivals.worldBound.xMax + .5f));
            }
            finally
            {
                hud.Dispose();
                BattleSides.ResetForTest();
            }
        }

        private static void Layout(BattleMenuListFitTests.LayoutHost host, int width, int height, float scale) =>
            host.LayoutAt(width, height, scale);

        private static void AssertOffTheTurnOrder(VisualElement safe, BattleHudView hud, VisualElement command, bool slid)
        {
            var rivals = hud.RivalsPanel;
            var od = safe.Q("battle-enemy-od");
            float ctbLeft = safe.worldBound.xMax - BattleLayout.Margin - CtbBar.RowWidth;
            Assert.That(rivals.worldBound.width, Is.GreaterThan(20f));
            Assert.That(rivals.worldBound.xMax, Is.LessThan(ctbLeft - 1f), slid ? "beside the window, still clear of the turn order" : "scaled down, not slid onto the turn order");
            Assert.That(rivals.worldBound.Overlaps(command.worldBound), Is.False, "clear of the command window");
            Assert.That(od.worldBound.height, Is.GreaterThan(8f));
            Assert.That(od.worldBound.Overlaps(rivals.worldBound), Is.False, "the enemy overdrive gauge is not under the opponents");
            bool didSlide = rivals.worldBound.xMin > command.worldBound.xMax - 1f;
            Assert.That(didSlide, Is.EqualTo(slid));
            if (!slid) Assert.That(rivals.worldBound.yMax, Is.LessThanOrEqualTo(command.worldBound.yMin + 1f), "it stays above the window");
        }
    }
}
