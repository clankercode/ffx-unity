// FFXU (lane B395 review, small-ui-fixes): the collapsible window as drawn (mod API 24): the title's mark, the hidden
// body, the click that folds and unfolds, and a plain window left as it was. Lane B460 (small-ui-fixes-4): the mark is a
// drawn chevron in a fixed box left of the words, so the words sit at one x folded and open.
using System;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private static void ClickTitle(VisualElement title, int button)
        {
            using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = button }))
            {
                down.target = title;
                title.SendEvent(down);
            }
        }

        private static bool? Mark(VisualElement label) => FoldMark.State(label);

        // The x where <paramref name="words"/> start in a laid-out label: its box, border and padding, and the width of any
        // text before them (a "> " or "v " the old title drew). Measured with a bar after the prefix so a trailing space
        // counts.
        private static float WordsX(TextElement te, string words)
        {
            int at = te.text.IndexOf(words, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), $"'{words}' in '{te.text}'");
            float pre = 0f;
            if (at > 0)
            {
                const VisualElement.MeasureMode U = VisualElement.MeasureMode.Undefined;
                pre = te.MeasureTextSize(te.text.Substring(0, at) + "|", 0, U, 0, U).x - te.MeasureTextSize("|", 0, U, 0, U).x;
            }
            float x = te.worldBound.x + te.resolvedStyle.borderLeftWidth + te.resolvedStyle.paddingLeft + pre;
            TestContext.WriteLine($"'{te.text}': box {te.worldBound.x:0.00} pad {te.resolvedStyle.paddingLeft:0.00} pre {pre:0.00} -> {x:0.00}");
            return x;
        }

        // Lane B460 (the owner, 2026-12-16): a foldable title's words do not move when it folds or opens. Laid out with
        // the game's font, the words start at one x folded and open.
        [Test]
        public void AFoldableTitlesWordsStayAtOneXFoldedAndOpen()
        {
            // as the owner's Smarter Autobattle panel draws it: a fixed width, anchored top right
            Write("foldx", "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { title = 'Smarter Autobattle · default', anchor = 'top_right', width = 310,\n" +
                "    collapsible = true, collapsed = true, items = { {'text', 'row'} } })\n" +
                "end)\n", Toml("foldx", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var win = host.Find("foldx").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                var title = (Label)root[0];
                panel.Layout();
                Assert.That(win.Collapsed, Is.True);
                // the live picture of the first try: a child box in the Label stopped it measuring its text, so the title
                // row shrank to the box and clipped its words. The mark adds no child and the row stays as tall as its text.
                Assert.That(title.childCount, Is.EqualTo(0), "the mark is drawn by the label, not a child of it");
                const VisualElement.MeasureMode Und = VisualElement.MeasureMode.Undefined;
                float textH = title.MeasureTextSize(title.text, 0, Und, 0, Und).y;
                Assert.That(title.contentRect.height, Is.GreaterThanOrEqualTo(textH - 0.5f),
                    $"the title row ({title.contentRect.height:0.0}) holds its text ({textH:0.0})");
                float folded = WordsX(title, "Smarter");
                ClickTitle(title, 0);
                Assert.That(win.Collapsed, Is.False);
                panel.Layout();
                float open = WordsX(title, "Smarter");
                Assert.That(open, Is.EqualTo(folded).Within(0.01f), $"the words start at {folded:0.00} folded and {open:0.00} open");
                ClickTitle(title, 0);
                panel.Layout();
                Assert.That(WordsX(title, "Smarter"), Is.EqualTo(folded).Within(0.01f));
            }
        }

        // The same for the other fold rows in a mod window: a "section" head and a list row that starts with "▸ "/"▾ "
        // (primer-helper's regions). Each shows a chevron, and its words start at one x either way.
        [Test]
        public void SectionHeadsAndFoldListRowsKeepTheirWordsStill()
        {
            Write("foldrows", "open = false\n" +
                "ffxu.menu.action('flip', 'Flip', function() open = not open end)\n" +
                "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { title = 'Rows', items = {\n" +
                "    {'section', 'Besaid', collapsed = not open},\n" +
                "    {'list', { (open and '▾ ' or '▸ ') .. 'Area 1 (2/3)', 'Plain row' }} } })\n" +
                "end)\n", Toml("foldrows", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldrows");
            Assert.That(m.Running, Is.True, m.Error);
            host.Fire(ModEvent.Update);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                Label sectionHead = null;
                TextElement row = null, plain = null;
                views.RootOfForTest(win).Query<TextElement>().ForEach(t =>
                {
                    if (t.text == "Besaid") sectionHead ??= t as Label;
                    if (t.text == "Area 1 (2/3)") row = t;
                    if (t.text == "Plain row") plain = t;
                });
                Assert.That(sectionHead, Is.Not.Null, "the section head draws its words alone");
                Assert.That(row, Is.Not.Null, "the fold row draws its words without the glyph");
                Assert.That(plain, Is.Not.Null);
                Assert.That(Mark(sectionHead), Is.EqualTo(false));
                Assert.That(Mark(row), Is.EqualTo(false));
                Assert.That(Mark(plain), Is.Null, "a plain row shows no chevron");
                float headX = WordsX(sectionHead, "Besaid"), rowX = WordsX(row, "Area");
                Assert.That(rowX, Is.GreaterThan(WordsX(plain, "Plain")), "a fold row's words sit after its chevron");

                Assert.That(host.RunAction("foldrows", "flip"), Is.Null);
                host.Fire(ModEvent.Update);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                Assert.That(Mark(sectionHead), Is.EqualTo(true));
                Assert.That(Mark(row), Is.EqualTo(true));
                Assert.That(WordsX(sectionHead, "Besaid"), Is.EqualTo(headX).Within(0.01f), "the section head's words stay");
                Assert.That(WordsX(row, "Area"), Is.EqualTo(rowX).Within(0.01f), "the fold row's words stay");
            }
        }

        // A folded window's title carries a right-pointing chevron and takes the click, its body hides, a left click on the title unfolds it
        // at once, and the mod's next same ask does not fold it again.
        [Test]
        public void AFoldedWindowsTitleShowsTheMarkAndATitleClickUnfoldsIt()
        {
            Write("foldview", FoldOnceScript, Toml("foldview", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var win = host.Find("foldview").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null);
                Assert.That(root.panel, Is.Not.Null, "the window is in a live panel, so its title can take a click");
                var title = root[0] as Label;
                Assert.That(title, Is.Not.Null, "the window's title label comes first");
                Assert.That(title.ClassListContains("ui-title"), Is.True);
                var body = root[1];
                Assert.That(title.text, Is.EqualTo("Airship Destinations (9/9)"), "the words carry no glyph");
                Assert.That(Mark(title), Is.EqualTo(false), "folded: the chevron shows and points right");
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.None), "folded: the body hides");
                Assert.That(title.pickingMode, Is.EqualTo(PickingMode.Position), "a collapsible title takes the click");
                Assert.That(root.pickingMode, Is.EqualTo(PickingMode.Position), "a collapsible window takes the mouse");

                // another button does nothing
                ClickTitle(title, 1);
                Assert.That(win.Collapsed, Is.True, "only the left button folds");
                Assert.That(Mark(title), Is.EqualTo(false));

                // the player clicks the title: unfolded on the spot
                ClickTitle(title, 0);
                Assert.That(win.Collapsed, Is.False, "a left click on the title unfolds the window");
                Assert.That(Mark(title), Is.EqualTo(true), "open: the chevron points down");
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.Flex), "open: the body shows");

                // the mod asks for folded again (the same ask as before the click): the click holds
                host.Fire(ModEvent.Update);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                Assert.That(win.Collapsed, Is.False, "the same ask does not undo the click");
                Assert.That(Mark(title), Is.EqualTo(true));
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.Flex));

                // a click folds it again
                ClickTitle(title, 0);
                Assert.That(win.Collapsed, Is.True);
                Assert.That(Mark(title), Is.EqualTo(false));
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.None));
            }
        }

        // A plain titled window draws as before: its title takes no click and shows no mark, the window takes no mouse,
        // and a bare window never carries a mark.
        [Test]
        public void APlainWindowTitleTakesNoClickAndShowsNoMark()
        {
            Write("plainview", "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { title = 'Plain', items = { {'text', 'row'} } })\n" +
                "  ffxu.ui.window('b', { title = 'Bare', bare = true, collapsible = true, collapsed = true, items = { {'text', 'x'} } })\n" +
                "end)\n", Toml("plainview", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var m = host.Find("plainview");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var plain = views.RootOfForTest(m.OpenWindows[0]);
                var plainTitle = plain[0] as Label;
                Assert.That(plainTitle, Is.Not.Null);
                Assert.That(plainTitle.text, Is.EqualTo("Plain"));
                Assert.That(Mark(plainTitle), Is.Null, "a plain title shows no chevron");
                Assert.That(plainTitle.pickingMode, Is.EqualTo(PickingMode.Ignore), "a plain title takes no click");
                Assert.That(plain.pickingMode, Is.EqualTo(PickingMode.Ignore), "a plain window takes no mouse");
                ClickTitle(plainTitle, 0);
                Assert.That(m.OpenWindows[0].Collapsed, Is.False);
                Assert.That(plain[1].style.display.value, Is.EqualTo(DisplayStyle.Flex), "the body stays shown");

                var bareTitle = views.RootOfForTest(m.OpenWindows[1])[0] as Label;
                Assert.That(bareTitle.text, Is.EqualTo("Bare"), "a bare window's title carries no mark");
                Assert.That(Mark(bareTitle), Is.Null);
                Assert.That(bareTitle.pickingMode, Is.EqualTo(PickingMode.Ignore));
            }
        }
    }
}
