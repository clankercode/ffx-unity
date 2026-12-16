// FFXU: a ScrollView.ScrollTo on an element that a rebuild has removed throws ArgumentException (owner's build 208
// log, ModActionsView.Tick: the row kept for the next frame's re-scroll was gone by then). SafeScroll.ScrollToIfChild
// checks first; this file pins the behaviour and keeps bare ScrollTo calls out of the runtime.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class SafeScrollTests
    {
        [Test]
        public void ABareScrollToARemovedRowThrows()
        {
            // the failure the helper exists for: if UI Toolkit ever stops throwing here, the guard can go
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            row.RemoveFromHierarchy();
            Assert.Throws<ArgumentException>(() => scroll.ScrollTo(row));
        }

        [Test]
        public void ARemovedRowIsSkipped()
        {
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            row.RemoveFromHierarchy();
            Assert.That(scroll.ScrollToIfChild(row), Is.False);
            Assert.That(scroll.ScrollToIfChild(null), Is.False);
            Assert.That(((ScrollView)null).ScrollToIfChild(row), Is.False);
        }

        [Test]
        public void ANestedRowCountsAsInside()
        {
            var scroll = new ScrollView();
            var box = new VisualElement();
            var row = new VisualElement();
            box.Add(row);
            scroll.Add(box);
            Assert.That(SafeScroll.HoldsRow(scroll, row), Is.True, "nested rows count as inside");
            row.RemoveFromHierarchy();
            Assert.That(SafeScroll.HoldsRow(scroll, row), Is.False);
        }

        [Test]
        public void AScrollOffPanelIsSkippedNotThrown()
        {
            // a bare ScrollTo on a scroll view with no panel throws inside UI Toolkit; the guard must not
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            Assert.That(scroll.panel, Is.Null);
            Assert.That(scroll.ScrollToIfChild(row), Is.False);
        }

        [Test]
        public void NoRuntimeCodeCallsScrollToDirectly()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            var bare = new List<string>();
            var call = new Regex(@"\.ScrollTo\(");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == "SafeScroll.cs") continue;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                    if (call.IsMatch(lines[i])) bare.Add(Path.GetFileName(file) + ":" + (i + 1));
            }
            Assert.That(bare, Is.Empty, "use ScrollToIfChild (SafeScroll.cs): " + string.Join(", ", bare));
        }
    }
}
