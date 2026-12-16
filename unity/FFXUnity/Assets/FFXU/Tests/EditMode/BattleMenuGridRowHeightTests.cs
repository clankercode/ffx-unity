// FFXU (lane B486, battle-grid-rows): the battle command rows of a list that fits long labels (FitLongLabels) keep
// one row height, in a list and in a 2-column grid, in any window and at any UI scale (build 220 drew the grid's
// rows about 95 px tall after B441's measuring label joined the grid's wrapping layout).
#nullable enable
using System.Collections.Generic;
using System.Text;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleMenuGridRowHeightTests
    {
        private static readonly string[] ShortNames = { "Flee", "Steal", "Use", "Cheer" };
        private static readonly string[] Commands = { "Attack", "Skill", "Special", "Blk Magic", "Wht Magic", "Item" };

        /// <summary>The height of every shown row, as laid out.</summary>
        private static List<float> Heights(MenuList list, int count)
        {
            var heights = new List<float>();
            for (int i = 0; i < count; i++) heights.Add(list.RowElement(i)!.layout.height);
            return heights;
        }

        private static string Describe(List<float> heights)
        {
            var sb = new StringBuilder();
            foreach (float h in heights) sb.Append(h.ToString("F1")).Append(' ');
            return sb.ToString();
        }

        private static (BattleMenuListFitTests.LayoutHost host, GameObject go, BattleMenuView menu) Make(int columns,
            bool fit, string[] names)
        {
            var host = new BattleMenuListFitTests.LayoutHost();
            var go = new GameObject("battle-grid-rows-test");
            go.SetActive(false);
            var ui = go.AddComponent<Ui>();
            var menu = new BattleMenuView(host.Root, ui);
            menu.Panel.style.display = DisplayStyle.Flex;
            if (columns > 1)
            {
                menu.Panel.AddToClassList("battle-grid");
                menu.Panel.style.width = 600;
            }
            else menu.Panel.style.width = 340;
            menu.Commands.FitLongLabels = fit;
            menu.Commands.SetColumns(columns);
            menu.Commands.Present(names, cursor: 2, scope: 1, enabled: null, local: null, counts: null, greyed: null,
                icons: null, gearMarks: null);
            return (host, go, menu);
        }

        private static readonly (int w, int h, float scale)[] Windows =
        {
            (631, 1343, 0.75f), (631, 1343, 1.0f), (2005, 1343, 0.75f), (1920, 1080, 0.75f), (1920, 1080, 1.0f),
            (1280, 720, 1.5f),
        };

        [Test]
        public void TwoColumnGridRowsWithFitLongLabelsAreAsTallAsWithout()
        {
            foreach (var (w, h, scale) in Windows)
            {
                var plain = Make(2, false, ShortNames);
                var fit = Make(2, true, ShortNames);
                try
                {
                    plain.host.LayoutAt(w, h, scale);
                    fit.host.LayoutAt(w, h, scale);
                    var plainH = Heights(plain.menu.Commands, ShortNames.Length);
                    var fitH = Heights(fit.menu.Commands, ShortNames.Length);
                    Assert.That(plainH[0], Is.GreaterThan(10f), $"no layout at {w}x{h} x{scale}");
                    for (int i = 0; i < ShortNames.Length; i++)
                        Assert.That(fitH[i], Is.EqualTo(plainH[i]).Within(1f),
                            $"grid row {i} at {w}x{h} UI {scale}: fit rows {Describe(fitH)}, plain rows {Describe(plainH)}");
                }
                finally
                {
                    foreach (var m in new[] { plain, fit })
                    {
                        m.menu.Dispose();
                        m.host.Dispose();
                        Object.DestroyImmediate(m.go);
                    }
                }
            }
        }

        [Test]
        public void ListRowsWithFitLongLabelsAreAsTallAsWithout()
        {
            foreach (var (w, h, scale) in Windows)
            {
                var plain = Make(1, false, Commands);
                var fit = Make(1, true, Commands);
                try
                {
                    plain.host.LayoutAt(w, h, scale);
                    fit.host.LayoutAt(w, h, scale);
                    var plainH = Heights(plain.menu.Commands, Commands.Length);
                    var fitH = Heights(fit.menu.Commands, Commands.Length);
                    Assert.That(plainH[0], Is.GreaterThan(10f), $"no layout at {w}x{h} x{scale}");
                    for (int i = 0; i < Commands.Length; i++)
                        Assert.That(fitH[i], Is.EqualTo(plainH[i]).Within(1f),
                            $"list row {i} at {w}x{h} UI {scale}: fit rows {Describe(fitH)}, plain rows {Describe(plainH)}");
                }
                finally
                {
                    foreach (var m in new[] { plain, fit })
                    {
                        m.menu.Dispose();
                        m.host.Dispose();
                        Object.DestroyImmediate(m.go);
                    }
                }
            }
        }

        [Test]
        public void TheMeasuringLabelNeverJoinsTheLayoutOfTheRows()
        {
            foreach (int columns in new[] { 1, 2 })
            {
                var m = Make(columns, true, columns == 2 ? ShortNames : Commands);
                try
                {
                    m.host.LayoutAt(1920, 1080, 1.0f);
                    Assert.That(m.menu.Commands.Root.Q<Label>("label-measure"), Is.Null,
                        $"the measuring label is a child of the {columns}-column list: it takes part in the rows' layout");
                    Assert.That(m.menu.Panel.Q<Label>("label-measure"), Is.Not.Null, "the fit has no measuring label");
                }
                finally
                {
                    m.menu.Dispose();
                    m.host.Dispose();
                    Object.DestroyImmediate(m.go);
                }
            }
        }
    }
}
