using System.Text.RegularExpressions;
using FFXU.Runtime.Operations;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane ops-help (the owner, 2026-12-06): the operations menu's line under the rows (what a row said, such as Third
    /// person's controls) drew over the last rows when they filled the box. The rows now scroll and the line keeps an
    /// area of its own, outside the scroll and of a fixed height. The live layout is checked by
    /// <c>--selftest-operations-layout</c>; these check the tree and the style that make it so.
    /// </summary>
    public sealed class OpsLayoutTests
    {
        private GameObject _host;

        [TearDown]
        public void TearDown() { if (_host != null) Object.DestroyImmediate(_host); }

        private OperationsMenu Built(VisualElement root)
        {
            _host = new GameObject("ops-layout test");
            var menu = _host.AddComponent<OperationsMenu>(); // Awake does not run in EditMode
            Assert.That(menu.Build(root, null), Is.True);
            return menu;
        }

        [Test]
        public void TheRowsScrollAndTheLineIsOutsideTheScroll()
        {
            var root = new VisualElement();
            var menu = Built(root);
            var scroll = menu.RowsScroll;
            Assert.That(scroll, Is.Not.Null, "the rows are in a scroll view");
            Assert.That(scroll.contentContainer.Contains(menu.RowsRoot), Is.True, "the rows scroll");
            var said = menu.SaidLine;
            Assert.That(said, Is.Not.Null);
            Assert.That(scroll.Contains(said), Is.False, "the line is not in the scroll (it would scroll away or draw over rows)");
            Assert.That(said.parent, Is.SameAs(scroll.parent), "the line is the scroll's sibling, below it");
            Assert.That(said.parent.IndexOf(said), Is.GreaterThan(said.parent.IndexOf(scroll)), "below the rows");
            Assert.That(said.ClassListContains("ops-said"), Is.True);
            Assert.That(scroll.ClassListContains("ops-scroll"), Is.True);
            Assert.That(menu.HelpLine.style.flexShrink.value, Is.EqualTo(0f), "the hints never squash");
            Assert.That(menu.HelpLine.parent, Is.SameAs(root.Q("operations-menu")), "the hints are the box's, outside the content");
        }

        [Test]
        public void TheLinesAreaHasAFixedHeightAndTheScrollGivesWay()
        {
            Assert.That(Resources.Load<StyleSheet>("pc-menu"), Is.Not.Null);
            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            var said = Regex.Match(uss, @"\.ops-said \{([^}]*)\}");
            Assert.That(said.Success, Is.True, ".ops-said is styled");
            string s = said.Groups[1].Value;
            var height = Regex.Match(s, @"(?<![-\w])height: (\d+)px;");
            var font = Regex.Match(s, @"font-size: (\d+)px;");
            Assert.That(height.Success && font.Success, Is.True, "a fixed height and a font size");
            float lines = int.Parse(height.Groups[1].Value) / (int.Parse(font.Groups[1].Value) * 1.2f);
            Assert.That(lines, Is.InRange(2.5f, 3.6f), "room for about three lines, whatever the line says (nothing jumps)");
            Assert.That(s, Does.Contain("flex-shrink: 0;"), "the line never squashes");
            Assert.That(s, Does.Contain("overflow: hidden;"), "a longer line is cut, never drawn over the hints");
            Assert.That(s, Does.Contain("text-overflow: ellipsis;"));
            Assert.That(s, Does.Contain("white-space: normal;"), "it wraps");
            var scroll = Regex.Match(uss, @"\.ops-scroll \{([^}]*)\}");
            Assert.That(scroll.Success, Is.True);
            Assert.That(scroll.Groups[1].Value, Does.Contain("flex-shrink: 1;").And.Contain("min-height: 0;"), "the rows give way, not the line");
        }
    }
}
