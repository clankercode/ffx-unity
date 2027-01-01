// FFXU (lane B575, audit-small-fixes): every screen's key-hint row keeps its line (the owner's Monster Arena report).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.Battle.Overdrive;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.Shop;
using FFXU.Runtime.UI.Text;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B575: the census of every screen with a key-hint row. The owner's Monster Arena hint was squeezed to two
    /// letters a line under an empty footer (2026-12-17, build 228): a hint label with no width of its own had its
    /// lines broken at the width of the text before it, and again at each narrower width they left. Each screen is
    /// built as the game builds it, at each Interface scale, at 16:9 or 21:9, twice: once showing each of its
    /// hint and help labels the long line alone, and once a short keyed line first and then the long one (as a page's
    /// screens do). The two must show the same (review of B575: the row's own width is no measure of its room, so the
    /// long line shown alone is). The battle results' hint row (<see cref="BattleEndView"/>) needs the game's
    /// <c>Ui</c>, and is covered by the rule's own tests (<see cref="KeyRunLabelTests"/>). A row set never to break its
    /// lines (white-space nowrap, as the Abilities and Items pages' hints are) is shown the long line too: it must
    /// show the one line, as before the lane (review of B575).
    /// </summary>
    [TestFixture]
    public sealed class HintRowCensusTests
    {
        private const string Short = "[Confirm] Confirm";
        private const string Long = "[Arrows]: Select  ·  [Enter]/Click: Confirm  ·  [Cross]/[Esc]: Back";

        /// <summary>The screens with a hint row, each built as its own tests build it (no game state).</summary>
        private static readonly (string Name, Func<VisualElement, object> Build)[] Screens =
        {
            ("Equipment", root => new EquipmentPage(root, null)),
            ("Items", root => new ItemsPage(root, null)),
            ("Abilities", root => new AbilitiesPage(root, null)),
            ("Overdrive", root => new OverdrivePage(root, null)),
            ("Status", root => new StatusPage(root, null)),
            ("Aeons", root => new AeonsPage(root, null)),
            ("Customize", root => new CustomizePage(root, null)),
            ("Formation", root => new FormationView(root)),
            ("PartyPicker", root => new PartyPickerView(root)),
            ("Shop", root => new ShopView(root, null)),
            ("SphereGrid", root => new SphereGridView(root)),
            ("Fury", root => new FuryView(root, false)),
            // the screen the lane's rule is for (review): its hint has no width of its own, at the end of a footer row
            ("Arena", root =>
            {
                var page = new ArenaPage(root, null);
                page.Show(true);
                return page;
            }),
        };

        /// <summary>What the census counted over its rows.</summary>
        private sealed class Counts
        {
            public int Rows, ByContent, OwnWidth, Unbroken, UnbrokenWider, NeverLaidOut;
            public readonly StringBuilder Wider = new StringBuilder();
        }

        /// <summary>What one hint row shows for a text: its lines as set (the words for a message) and how wide its
        /// label is.</summary>
        private sealed class Showing
        {
            public string Classes, Raw, Text;
            public float Width, Room, Natural;
            public bool ByContent, Broken, NeverBroken;
        }

        private static KeyHintTests.HintPanel Panel()
        {
            var panel = new KeyHintTests.HintPanel(1920, 1080);
            // the sheets a screen's hint may be styled by that its view does not load itself
            foreach (string name in new[] { "ffxu-battle" })
            {
                var sheet = Resources.Load<StyleSheet>(name);
                if (sheet != null) panel.Root.styleSheets.Add(sheet);
            }
            return panel;
        }

        /// <summary>Frames as the player's panel gives them: a layout, then the label's geometry change answered.</summary>
        private static void Frames(KeyHintTests.HintPanel panel, Label label, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                panel.Layout();
                KeyRunLabel.RelayoutForTest(label);
            }
            panel.Layout();
        }

        private static bool IsHint(Label label)
        {
            foreach (string cls in label.GetClasses())
                if (cls.IndexOf("hint", StringComparison.OrdinalIgnoreCase) >= 0
                    || cls.IndexOf("help", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static List<Label> HintLabels(VisualElement root, List<Label> into)
        {
            if (root is Label label && IsHint(label)) into.Add(label);
            for (int i = 0; i < root.childCount; i++) HintLabels(root[i], into);
            return into;
        }

        /// <summary>Shows what a view hid inline above <paramref name="label"/> (a page shut until its screen opens).</summary>
        private static bool Unhide(Label label, KeyHintTests.HintPanel panel)
        {
            bool any = false;
            for (VisualElement e = label; e != null && e != panel.Root; e = e.parent)
            {
                if (e.style.display.value != DisplayStyle.None) continue;
                e.style.display = DisplayStyle.Flex;
                any = true;
            }
            if (any) panel.Layout();
            return any;
        }

        private static bool HiddenAncestor(Label label, VisualElement root)
        {
            for (var e = label.parent; e != null && e != root; e = e.parent)
                if (e.resolvedStyle.display == DisplayStyle.None) return true;
            return false;
        }

        /// <summary>
        /// Builds a screen and, for each of its hint and help labels, shows <paramref name="first"/> (when it has
        /// one), then the long line: what each label shows then, in the order the tree has them. <paramref name="counts"/>
        /// (when it is given) counts the rows met on the way.
        /// </summary>
        private static List<Showing> Show(Func<VisualElement, object> build, Vector2Int size, string first, string rich,
            Counts counts)
        {
            var shown = new List<Showing>();
            using var panel = Panel();
            panel.Window(size, InterfaceScale.Current);
            var view = build(panel.Root);
            try
            {
                panel.Layout();
                foreach (var label in HintLabels(panel.Root, new List<Label>()))
                {
                    Unhide(label, panel);
                    if (label.parent == null || HiddenAncestor(label, panel.Root))
                    {
                        if (counts != null) counts.NeverLaidOut++;
                        continue;
                    }
                    // the line is shown before the row is judged: a hint that shows nothing has no width, and one only as
                    // wide as its content has none before its text. Judged first, as the lane's census did, the Monster
                    // Arena's own hint and two screens' were skipped as not laid out (review of B575)
                    if (first != null)
                    {
                        Ui.Hint(label, first);
                        Frames(panel, label, 4);
                    }
                    Ui.Hint(label, Long);
                    Frames(panel, label, 8);
                    bool laid = label.contentRect.width > 1f && label.parent.contentRect.width > 1f;
                    float room = float.NaN;
                    bool content = false;
                    laid &= KeyRunLabel.RoomForTest(label, out room, out content);
                    if (!laid)
                    {
                        if (counts != null) counts.NeverLaidOut++;
                        continue;
                    }
                    // a row set never to break its lines (white-space nowrap or pre) is measured too: it shows the one
                    // line, past its box when the line is wider than that
                    bool never = label.resolvedStyle.whiteSpace == WhiteSpace.NoWrap
                        || label.resolvedStyle.whiteSpace == WhiteSpace.Pre;
                    if (counts != null)
                    {
                        if (never) counts.Unbroken++;
                        else counts.Rows++;
                    }
                    var mode = VisualElement.MeasureMode.Undefined;
                    float natural = label.MeasureTextSize(rich, 0f, mode, 0f, mode).x;
                    if (never && natural > label.contentRect.width + 1f && counts != null)
                    {
                        counts.UnbrokenWider++;
                        counts.Wider.Append(Name(label)).Append(' ');
                    }
                    if (counts != null && !never)
                    {
                        if (content) counts.ByContent++;
                        else counts.OwnWidth++;
                    }
                    shown.Add(new Showing
                    {
                        Classes = string.Join(" ", label.GetClasses()),
                        Raw = label.text,
                        Text = Words(label.text),
                        Broken = label.text.IndexOf('\n') >= 0,
                        NeverBroken = never,
                        Width = label.contentRect.width,
                        Room = room,
                        Natural = natural,
                        ByContent = content && !never,
                    });
                }
            }
            finally
            {
                (view as IDisposable)?.Dispose();
            }
            return shown;
        }

        private static string Number(float value) => value.ToString("0", CultureInfo.InvariantCulture);

        // the least room a row has (1,536 units across), the usual, and the most (3,012): every scale, both shapes
        [TestCase(1.25f, 1920, 1080), TestCase(1f, 1920, 1080), TestCase(0.85f, 2560, 1080)]
        public void EveryHintRowKeepsItsLine(float uiScale, int width, int height)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            var squeezed = new StringBuilder();
            var census = new StringBuilder();
            var unmeasured = new StringBuilder();
            var contentScreens = new StringBuilder();
            var counts = new Counts();
            var keyed = HintLine.Of(Long);
            string rich = KeyRunText.Rich(keyed.Plain, keyed.Spans, false);
            try
            {
                var size = new Vector2Int(width, height);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = uiScale;
                foreach (var (name, build) in Screens)
                {
                    int before = squeezed.Length;
                    // the long line alone: what the row has room for is read off nothing but the row ...
                    List<Showing> alone = Show(build, size, null, rich, counts);
                    // ... and after a short line, as a page's screens show them (the fiend list's Back, then the game's hint)
                    List<Showing> after = Show(build, size, Short, rich, null);
                    Assert.That(after.Count, Is.EqualTo(alone.Count), name + ": the same hint rows in both passes");
                    for (int i = 0; i < alone.Count; i++)
                    {
                        Showing a = alone[i], b = after[i];
                        string where = name + " " + a.Classes + " (UI "
                            + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x" + height + ", room "
                            + Number(a.Room) + ", text " + Number(a.Natural) + ")";
                        if (a.NeverBroken)
                        {
                            // never breaks its lines: the one line, whatever came before it and however wide it is
                            if (a.Broken || b.Broken)
                                squeezed.Append(where).Append(": broken, although its row never breaks lines: alone \"")
                                    .Append(BrokenInto(a.Raw)).Append("\", after a short line \"")
                                    .Append(BrokenInto(b.Raw)).Append("\"\n");
                        }
                        else if (b.Raw != a.Raw || Mathf.Abs(b.Width - a.Width) > 1f)
                            squeezed.Append(where).Append(": after a short line \"").Append(BrokenInto(b.Raw))
                                .Append("\" (").Append(Number(b.Width)).Append("), shown alone \"").Append(BrokenInto(a.Raw))
                                .Append("\" (").Append(Number(a.Width)).Append(")\n");
                        else if (a.Natural > a.Room + 1f && !a.Broken)
                            squeezed.Append(where).Append(": wider than its row (").Append(Number(a.Width)).Append(")\n");
                    }
                    if (alone.Count == 0) unmeasured.Append(name).Append(' ');
                    if (alone.Exists(row => row.ByContent)) contentScreens.Append(name).Append(' ');
                    census.Append(name).Append(' ').Append(alone.Count)
                        .Append(alone.Exists(row => row.ByContent) ? "+" : "")
                        .Append(before == squeezed.Length ? " ok" : " SQUEEZED").Append("; ");
                }
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
            string on = contentScreens.Length > 0 ? contentScreens.ToString() : "none";
            string line = "hint rows " + counts.Rows + " (" + counts.ByContent + " as wide as their content, "
                + counts.OwnWidth + " with a width of their own), never broken " + counts.Unbroken + " ("
                + counts.UnbrokenWider + " wider than their box: "
                + (counts.UnbrokenWider > 0 ? counts.Wider.ToString() : "none") + "), not laid out "
                + counts.NeverLaidOut
                + ", rows as wide as their content on: " + on + ": " + census;
            TestContext.WriteLine(line);
            Assert.That(squeezed.ToString(), Is.Empty, "hint rows squeezed at UI "
                + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x" + height + "\n" + line);
            Assert.That(unmeasured.ToString(), Is.Empty, "screens with a hint row the census did not measure (it was hidden, "
                + "renamed or not built without the game): " + line);
            Assert.That(counts.ByContent, Is.GreaterThan(0), "no hint row is as wide as its content: the census never reaches "
                + "the rule it is for (the Monster Arena's hint): " + line);
            Assert.That(contentScreens.ToString(), Does.Contain("Arena "),
                "the Monster Arena's hint is the row the rule is for: " + line);
        }

        /// <summary>A label's own class (the one naming it a hint or a help), for the census line.</summary>
        private static string Name(Label label)
        {
            foreach (string cls in label.GetClasses())
                if (cls.IndexOf("hint", StringComparison.OrdinalIgnoreCase) >= 0
                    || cls.IndexOf("help", StringComparison.OrdinalIgnoreCase) >= 0) return cls;
            return label.name;
        }

        /// <summary>A label's text for a message: its lines as <see cref="Words"/> writes them, between bars.</summary>
        private static string BrokenInto(string text) =>
            string.Join(" | ", Array.ConvertAll(text.Split('\n'), Words));

        /// <summary>The words of a rich text (its tags gone, its spaces one each), for a message.</summary>
        private static string Words(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool space = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close >= 0) { i = close; continue; }
                }
                if (c == KeyRunText.Pad || c == KeyRunText.Thin || c == '\n') c = ' ';
                if (c == ' ') { space = sb.Length > 0; continue; }
                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
