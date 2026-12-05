// FFXU (lane B44, debug-launcher): the test helper's tabs, added with one call each.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>One row of a test helper tab: a line to show, an optional value at its right, and what choosing it does.</summary>
    public struct TestRow
    {
        public string Text, Value;
        /// <summary>Drawn grey; choosing it does nothing (the tab says why in its rows or <see cref="TestHelperTab.Info"/>).</summary>
        public bool Greyed;
        /// <summary>A heading: not selectable.</summary>
        public bool Header;
        public Action? Choose;

        public static TestRow Heading(string text) => new TestRow { Text = text, Value = "", Header = true };
        public static TestRow Button(string text, Action choose, bool greyed = false, string value = "") =>
            new TestRow { Text = text, Value = value, Choose = choose, Greyed = greyed };
    }

    /// <summary>
    /// A tab of the test helper: its title and its rows, asked for again a few times a second (so they show the game as it
    /// is). Long steps run as the helper's job (<see cref="TestHelper.Run"/>) and report with <see cref="TestHelper.Say"/>.
    /// </summary>
    public abstract class TestHelperTab
    {
        public abstract string Title { get; }
        /// <summary>Fills <paramref name="rows"/> (cleared before the call).</summary>
        public abstract void Rows(List<TestRow> rows);
        /// <summary>A line or two under the rows (what the chosen row does), or "".</summary>
        public virtual string Info => "";
    }

    /// <summary>
    /// The test helper's tabs, one per test area. A tab is added with one call, from anywhere, before or after the helper
    /// is built: <c>TestHelperTabs.Add(new CloisterTab());</c>. Adding a tab with the same title again replaces it.
    /// </summary>
    public static class TestHelperTabs
    {
        private static readonly List<TestHelperTab> List = new List<TestHelperTab>();
        public static IReadOnlyList<TestHelperTab> Tabs => List;
        public static int Version { get; private set; }

        public static TestHelperTab Add(TestHelperTab tab)
        {
            if (tab == null) throw new ArgumentNullException(nameof(tab));
            int at = List.FindIndex(t => t.Title == tab.Title);
            if (at >= 0) List[at] = tab;
            else List.Add(tab);
            Version++;
            return tab;
        }

        public static void Remove(string title)
        {
            if (List.RemoveAll(t => t.Title == title) > 0) Version++;
        }
    }
}
