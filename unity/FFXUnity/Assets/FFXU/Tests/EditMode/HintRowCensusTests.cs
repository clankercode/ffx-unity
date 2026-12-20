// FFXU (lane B575, audit-small-fixes): every screen's key-hint row keeps its line (the owner's Monster Arena report).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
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
    /// built as the game builds it, at each Interface scale and at 16:9 and 21:9, and each of its hint and help
    /// labels shows a short keyed line, then a longer one (as a page's screens do), and keeps the longer line whole
    /// where its row has room for it. The battle results' hint row (<see cref="BattleEndView"/>) needs the game's
    /// <c>Ui</c>, and is covered by the rule's own tests (<see cref="KeyRunLabelTests"/>).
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
        };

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

        [TestCase(0.85f, 1920, 1080), TestCase(1f, 1920, 1080), TestCase(1.25f, 1920, 1080),
         TestCase(0.85f, 2560, 1080), TestCase(1f, 2560, 1080), TestCase(1.25f, 2560, 1080)]
        public void EveryHintRowKeepsItsLine(float uiScale, int width, int height)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            var squeezed = new StringBuilder();
            var census = new StringBuilder();
            int rows = 0, byContent = 0, ownWidth = 0, unbroken = 0, neverLaidOut = 0;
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
                    using var panel = Panel();
                    panel.Window(size, InterfaceScale.Current);
                    var view = build(panel.Root);
                    try
                    {
                        panel.Layout();
                        foreach (var label in HintLabels(panel.Root, new List<Label>()))
                        {
                            Unhide(label, panel);
                            if (HiddenAncestor(label, panel.Root)) { neverLaidOut++; continue; }
                            if (!(label.contentRect.width > 1f) || label.parent == null
                                || !(label.parent.contentRect.width > 1f))
                            {
                                neverLaidOut++;
                                continue;
                            }
                            if (label.resolvedStyle.whiteSpace == WhiteSpace.NoWrap
                                || label.resolvedStyle.whiteSpace == WhiteSpace.Pre)
                            {
                                unbroken++;
                                continue;
                            }
                            rows++;
                            Ui.Hint(label, Short);
                            Frames(panel, label, 4);
                            Ui.Hint(label, Long);
                            Frames(panel, label, 8);
                            if (!KeyRunLabel.RoomForTest(label, out float room, out bool content)) continue;
                            if (content) byContent++; else ownWidth++;
                            var mode = VisualElement.MeasureMode.Undefined;
                            float natural = label.MeasureTextSize(rich, 0f, mode, 0f, mode).x;
                            bool whole = natural <= room + 1f;
                            string where = name + " " + string.Join(" ", label.GetClasses()) + " (" + "UI "
                                + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x" + height
                                + ", room " + room.ToString("0", CultureInfo.InvariantCulture) + ", text "
                                + natural.ToString("0", CultureInfo.InvariantCulture) + ")";
                            if (whole && (label.text.IndexOf('\n') >= 0 || label.contentRect.width < natural - 1f))
                                squeezed.Append(where).Append(": \"").Append(Words(label.text)).Append("\"\n");
                            else if (!whole && label.text.IndexOf('\n') < 0)
                                squeezed.Append(where).Append(": wider than its row (")
                                    .Append(label.contentRect.width.ToString("0", CultureInfo.InvariantCulture))
                                    .Append(")\n");
                        }
                    }
                    finally
                    {
                        (view as IDisposable)?.Dispose();
                    }
                    census.Append(name).Append(before == squeezed.Length ? " ok" : " SQUEEZED").Append("; ");
                }
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
            string line = "hint rows " + rows + " (" + byContent + " as wide as their content, " + ownWidth
                + " with a width of their own), never broken " + unbroken + ", not laid out " + neverLaidOut + ": "
                + census;
            TestContext.WriteLine(line);
            Assert.That(squeezed.ToString(), Is.Empty, "hint rows squeezed at UI "
                + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x" + height + "\n" + line);
        }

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
