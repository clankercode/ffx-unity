// FFXU (review of lane B523, smart-autobattle-2): what the review found in the mod windows' class, with the test
// that failed before its fix. A long list row wraps inside the list and is never cut at the list's right edge (the
// lead's still of the quick rules: "(malboro_sv", "(demonolitl"); a button's own label is not cut at its edges either.
using System.Collections.Generic;
using System.Linq;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // The lead's still of the panel's quick rules (.scratch/smart-autobattle-2/live3/shots/defaults_rem.png): a rule
        // wider than the list was cut at the list's right edge, mid-word ("(malboro_sv" for "(malboro_swap)",
        // "(demonolitl" for "(demonolith_sil"). A list's rows are buttons, whose words UI Toolkit keeps on one line. The
        // words of a row wrap inside the list now (at its spaces; a word too long for the row breaks and goes on), and
        // the row is as tall as its lines. The same for every list in every mod window, and for a button's own label,
        // which was cut the same way at the button's edges.
        [Test]
        public void ReviewB523ALongListRowWrapsInsideTheListAndIsNeverCut()
        {
            const string fits = "[ON] Tidus: Attack (first)";
            const string malboro = "[ON] Any: swap_has:Provoke (malboro_swap)";
            const string oneWord = "[ON] Any: a_rule_whose_name_alone_is_longer_than_the_row (x)";
            const string longButton = "Editor: Profiles, Rules & a name too long for the button";
            Write("rowwrap",
                "ffxu.ui.window('panel', { title = 'Smarter Autobattle', anchor = 'top_right', x = 0, y = 44, width = 310, show = 'always', items = {\n" +
                "  { 'button', '" + longButton + "', on_click = function() end },\n" +
                "  { 'list', { '" + fits + "', '" + malboro + "', '" + oneWord + "' } } } })\n", Toml("rowwrap", 51));
            var host = Load();
            var mod = host.Find("rowwrap");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                for (int i = 0; i < 8; i++)
                {
                    now += 0.05;
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now, paused: false);
                    panel.Layout();
                }
                var root = views.RootOfForTest(w);
                var list = (ScrollView)root[1][1];
                Assert.That(root[1][0], Is.InstanceOf<Button>(), "the window's button comes first, then its list");
                var texts = new List<TextElement> { (Button)root[1][0] };
                texts.AddRange(list.contentContainer.Children().OfType<Button>());
                Assert.That(texts.Count, Is.EqualTo(4), "the button and a row an entry");
                string[] names = { "the button", "row 1", "row 2", "row 3" };
                float line = 0f;
                for (int i = 0; i < texts.Count; i++)
                {
                    var t = texts[i];
                    var rs = t.resolvedStyle;
                    float inner = t.layout.width - rs.paddingLeft - rs.paddingRight - rs.borderLeftWidth - rs.borderRightWidth;
                    float tall = t.layout.height - rs.paddingTop - rs.paddingBottom - rs.borderTopWidth - rs.borderBottomWidth;
                    var box = t.MeasureTextSize(t.text, inner, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
                    var natural = t.MeasureTextSize(t.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                    var one = t.MeasureTextSize("Ag", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                    if (line <= 0f) line = one.y;
                    string at = " (" + names[i] + ": '" + t.text + "', box " + inner.ToString("0") + " px inside, as drawn "
                        + box.x.ToString("0") + "×" + box.y.ToString("0") + ", on one line " + natural.x.ToString("0") + " px, one line "
                        + line.ToString("0") + " px, the element " + t.layout.height.ToString("0") + " px)";
                    Assert.That(inner, Is.GreaterThan(100f), "the words have the list's width" + at);
                    Assert.That(box.x, Is.LessThanOrEqualTo(inner + 0.5f), "no line is wider than the words' box: nothing is cut off" + at);
                    Assert.That(box.y, Is.LessThanOrEqualTo(tall + 0.5f), "every line is on show: the element is as tall as its lines" + at);
                    bool wraps = natural.x > inner + 0.5f;
                    Assert.That(t.layout.height > line * 1.5f, Is.EqualTo(wraps), wraps ? "words wider than the box wrap to more lines" + at
                        : "words that fit keep one line" + at);
                    if (wraps) Assert.That(tall - box.y, Is.InRange(-0.5f, line * 0.75f), "the element is as tall as its lines: no line is cut off, and none is left empty" + at);
                }
                Assert.That(texts[2].layout.height, Is.GreaterThan(line * 1.5f), "the malboro_swap rule, cut mid-word in the lead's still, is on two lines");
                Assert.That(texts[3].layout.height, Is.GreaterThan(line * 1.5f), "and a word too long for the row breaks and goes on");
                var last = texts[3];
                var lastText = last.MeasureTextSize(last.text, last.layout.width - last.resolvedStyle.paddingLeft - last.resolvedStyle.paddingRight
                    - last.resolvedStyle.borderLeftWidth - last.resolvedStyle.borderRightWidth, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined);
                Assert.That(last.layout.x + last.resolvedStyle.paddingLeft + last.resolvedStyle.borderLeftWidth + lastText.x,
                    Is.LessThanOrEqualTo(list.contentContainer.layout.width + 0.5f), "every line ends inside the list, clear of its right edge");
            }
        }
    }
}
