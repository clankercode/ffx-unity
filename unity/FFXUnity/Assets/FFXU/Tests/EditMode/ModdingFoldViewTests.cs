// FFXU (lane B395 review, small-ui-fixes): the collapsible window as drawn (mod API 24): the title's mark, the hidden
// body, the click that folds and unfolds, and a plain window left as it was. Lane B460 (small-ui-fixes-4): the mark is a
// drawn chevron in a fixed box left of the words, so the words sit at one x folded and open.
using System;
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
        // ---- Lane B538 (the owner, build 243): a collapsed window is its title bar alone -----------------------------------
        //
        // "When I collapse the 'Monster Arena' window on the RHS, it doesn't collapse. (Kinda pointless when it's just the
        // contents disappearing. Who wants an empty window?" A window with a height of its own (the spec's, or the size the
        // player dragged it to) kept that height with its body hidden: an empty frame. A collapsed framed window is now its
        // title bar alone, whatever gives it its height, and the size returns when it expands.

        /// <summary>What a collapsed framed window is: the frame's paddings and borders, the title row and its own margin.</summary>
        private static float TitleBarHeight(VisualElement root, VisualElement title)
        {
            var r = root.resolvedStyle;
            var t = title.resolvedStyle;
            return r.paddingTop + r.paddingBottom + r.borderTopWidth + r.borderBottomWidth
                + title.layout.height + t.marginTop + t.marginBottom;
        }

        /// <summary>What a window's root holds, two levels deep (type, name, layout rect, display; a text's words and
        /// font), for a failure line.</summary>
        private static string Dump(VisualElement root)
        {
            var b = new System.Text.StringBuilder();
            void Walk(VisualElement e, int depth)
            {
                var l = e.layout;
                var s = e.resolvedStyle;
                b.Append(' ', depth * 2).Append(e.GetType().Name).Append(" '").Append(e.name).Append("' ")
                    .Append(l.width.ToString("F1")).Append('x').Append(l.height.ToString("F1"))
                    .Append(" at ").Append(l.xMin.ToString("F1")).Append(',').Append(l.yMin.ToString("F1"))
                    .Append(" display ").Append(s.display).Append(" pad ").Append(s.paddingTop.ToString("F1")).Append('/')
                    .Append(s.paddingBottom.ToString("F1")).Append(" margin ").Append(s.marginTop.ToString("F1")).Append('/')
                    .Append(s.marginBottom.ToString("F1"));
                if (e is UnityEngine.UIElements.TextElement t) b.Append(" \"").Append(t.text).Append("\" ").Append(s.fontSize.ToString("F1")).Append("px ").Append(s.whiteSpace);
                b.Append('\n');
                if (depth >= 2) return;
                for (int i = 0; i < e.childCount; i++) Walk(e[i], depth + 1);
            }
            Walk(root, 0);
            return b.ToString();
        }

        /// <summary>A left click on <paramref name="e"/> at <paramref name="at"/>: down and up at one place (a drag handle's
        /// click is its up, a plain fold's is its down).</summary>
        private static void Tap(VisualElement e, Vector2 at)
        {
            using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = at }))
            { down.target = e; e.SendEvent(down); }
            using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = at }))
            { up.target = e; e.SendEvent(up); }
        }

        /// <summary>A left-button pointer event of <paramref name="type"/> at <paramref name="at"/> (panel pixels), sent
        /// to <paramref name="target"/>.</summary>
        private static void Pointer(VisualElement target, EventType type, Vector2 at)
        {
            EventBase e = type switch
            {
                EventType.MouseDown => PointerDownEvent.GetPooled(new UnityEngine.Event { type = type, button = 0, mousePosition = at }),
                EventType.MouseUp => PointerUpEvent.GetPooled(new UnityEngine.Event { type = type, button = 0, mousePosition = at }),
                _ => PointerMoveEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDrag, button = 0, mousePosition = at }),
            };
            using (e) { e.target = target; target.SendEvent(e); }
        }

        // One framed collapsible window per way a window gets its height (the body is twenty rows, so an auto one is tall and
        // a capped one scrolls): collapsed, each is its title bar alone and keeps its width; expanded, each is the height it
        // had. "player" is the Arena window's own kind: closable, resizable, sized by the player, never by the spec.
        [TestCase("spec")]
        [TestCase("player")]
        [TestCase("capped")]
        [TestCase("auto")]
        [TestCase("blitz")]
        public void ACollapsedWindowIsItsTitleBarAloneAndExpandsToItsHeightAgain(string kind)
        {
            string spec = kind switch
            {
                "spec" => "title = 'W', anchor = 'top_right', width = 260, height = 420, draggable = true, collapsible = true",
                "player" => "title = 'Monster Arena', anchor = 'top_right', width = 260, draggable = true, closable = true, collapsible = true, resizable = true, min_width = 120, min_height = 120",
                "capped" => "title = 'W', width = 220, collapsible = true, max_height = 160",
                "auto" => "title = 'W', collapsible = true",
                _ => "title = 'W', width = 260, height = 200, style = 'blitz', collapsible = true",
            };
            Write("foldbar", "local items = {}\n" +
                "for i = 1, 20 do items[#items + 1] = { 'text', 'row ' .. i } end\n" +
                "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { " + spec + ", items = items })\n" +
                "end)\n", Toml("foldbar", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var m = host.Find("foldbar");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            Assert.That(win.Collapsed, Is.False, "expanded until the player folds it");
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                double now = 1.0;
                void Tick()
                {
                    now += 0.05;
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    panel.Layout();
                }
                Tick();
                var root = views.RootOfForTest(win);
                var title = root[0] as Label;
                Assert.That(title, Is.Not.Null);
                float w0 = root.layout.width, h0 = root.layout.height;
                if (kind == "player")
                {
                    Assert.That(views.ResizeWindowForTest(win, 300, 500), Is.True, "the grip path resizes");
                    Tick();
                    Assert.That(root.layout.height, Is.EqualTo(500f).Within(0.5f), "the player's size");
                    w0 = root.layout.width;
                    h0 = root.layout.height;
                }
                Assert.That(h0, Is.GreaterThan(150f), kind + ": expanded, the window has a body's height");

                // the player folds it: the title bar alone
                Tap(title, title.worldBound.center);
                Assert.That(win.Collapsed, Is.True, kind + ": the click folds it");
                Tick();
                float bar = root.layout.height;
                TestContext.WriteLine($"{kind}: expanded {w0:0.0}x{h0:0.0}, folded bar {bar:0.0}");
                Assert.That(root[1].style.display.value, Is.EqualTo(DisplayStyle.None), "the body hides");
                Assert.That(bar, Is.EqualTo(TitleBarHeight(root, title)).Within(0.6f), kind + ": the title bar alone, not a frame");
                Assert.That(bar, Is.LessThan(64f), kind + ": a bar");
                Assert.That(bar, Is.LessThan(h0), kind + ": less than expanded");
                Assert.That(root.layout.width, Is.EqualTo(w0).Within(0.01f), "the width is not the fold's to change");
                Assert.That(root.resolvedStyle.paddingBottom, Is.EqualTo(root.resolvedStyle.paddingTop).Within(0.01f),
                    kind + ": as much frame under the title as over it");
                Assert.That(title.resolvedStyle.marginBottom, Is.EqualTo(0f).Within(0.01f), kind + ": no gap under a title with no body under it");
                foreach (string named in new[] { "mod-window-close", "mod-window-resize" })
                {
                    var e = root.Q(named);
                    if (e == null) continue;
                    Assert.That(e.worldBound.yMax, Is.LessThanOrEqualTo(root.worldBound.yMax + 0.5f), named + " sits inside the bar");
                }

                // ...and unfolds it: the height it had is back, with the frame's own gaps
                Tap(title, title.worldBound.center);
                Assert.That(win.Collapsed, Is.False, kind + ": the click unfolds it");
                Tick();
                Assert.That(root.layout.height, Is.EqualTo(h0).Within(0.01f), kind + ": expanded to the height it had");
                Assert.That(root.resolvedStyle.paddingBottom, Is.EqualTo(kind == "blitz" ? 8f : 10f).Within(0.01f), "the frame's bottom padding is back");
                Assert.That(title.resolvedStyle.marginBottom, Is.EqualTo(kind == "blitz" ? 3f : 4f).Within(0.01f), "the title's gap over the body is back");
                Assert.That(root.layout.width, Is.EqualTo(w0).Within(0.01f));
            }
            host.UnloadAll();
        }

        // The bundled Arena window itself (the owner's report): open at its 420, sized by the player to 380x520, collapsed
        // to its title bar, expanded to the 520 again.
        [Test]
        public void TheArenaWindowCollapsesToItsTitleBarAndExpandsToItsSize()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null);
            Assert.That(win.Collapsible, Is.True);
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                double now = 1.0;
                void Tick()
                {
                    now += 0.05;
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    panel.Layout();
                }
                Tick();
                var root = views.RootOfForTest(win);
                var title = root[0] as Label;
                Assert.That(title.text, Is.EqualTo("Monster Arena"));
                Assert.That(root.layout.height, Is.EqualTo(420f).Within(0.5f), "the spec's height");
                Assert.That(views.ResizeWindowForTest(win, 380, 520), Is.True, "the grip path resizes");
                Tick();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((380f, 520f)).Within(0.5f), "the player's size");

                Tap(title, title.worldBound.center);
                Assert.That(win.Collapsed, Is.True, "the title's click folds it");
                Tick();
                Assert.That(root.layout.height, Is.EqualTo(TitleBarHeight(root, title)).Within(0.6f), "collapsed: the title bar alone");
                Assert.That(root.layout.height, Is.LessThan(64f));
                Assert.That(views.VisibleCardRowsForTest(win, 1), Is.EqualTo(0), "no card shows while collapsed");
                Assert.That(root.layout.width, Is.EqualTo(380f).Within(0.01f), "the width stays");

                Tap(title, title.worldBound.center);
                Assert.That(win.Collapsed, Is.False, "the title's click unfolds it");
                Tick();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((380f, 520f)).Within(0.5f), "expanded: the size the player left");
            }
            host.UnloadAll();
        }

        // The fold is remembered like the size and the place are: a window that remembers (draggable, remember = true)
        // comes back folded as the player left it, for as long as its mod runs. The mod's same ask holds the player's click;
        // an ask of the mod's that changed wins. A fold is no drag: the window stays on its anchor.
        [Test]
        public void AFoldIsRememberedLikeTheSizeAndStaysOnItsAnchor()
        {
            Write("foldkeep", @"
                local ask = true
                local function open()
                  ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,
                    draggable = true, remember = true, closable = true, collapsible = true, collapsed = ask,
                    resizable = true, min_width = 200, min_height = 260, max_width = 520,
                    items = { {'text', 'row'} } })
                end
                open()
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)
                ffxu.menu.action('open', 'Open', open)
                ffxu.menu.action('ask', 'Ask', function() ask = not ask open() end)
            ", Toml("foldkeep", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldkeep");
            Assert.That(m.Running, Is.True, m.Error);
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.05;
                    panel.Layout();
                }
                void FoldByClick()
                {
                    var root = views.RootOfForTest(m.OpenWindows[0]);
                    Tap(root[0], root[0].worldBound.center);
                    Tick();
                }
                void Reopen()
                {
                    Assert.That(host.RunAction("foldkeep", "shut"), Is.Null, "shut");
                    Assert.That(m.OpenWindows, Is.Empty);
                    Assert.That(host.RunAction("foldkeep", "open"), Is.Null, "open");
                    Assert.That(m.OpenWindows.Count, Is.EqualTo(1));
                }
                float right = 0f, bar = 0f;
                void DrawnIs(bool folded)
                {
                    Tick();
                    var root = views.RootOfForTest(m.OpenWindows[0]);
                    Assert.That(Mark(root[0]), Is.EqualTo(!folded), "the mark shows " + (folded ? "folded" : "open"));
                    Assert.That(root.worldBound.xMax, Is.EqualTo(right).Within(0.5f), "on its anchor (a fold is no drag)");
                    Assert.That(m.OpenWindows[0].HasDragPos, Is.False, "no place was remembered for a fold");
                    Assert.That(root.layout.height, Is.EqualTo(folded ? bar : 420f).Within(folded ? 0.6f : 0.5f), folded ? "the title bar\n" + Dump(root) : "expanded");
                }

                // the mod asks folded: it opens folded
                Assert.That(m.OpenWindows[0].Collapsed, Is.True, "the mod's ask");
                Tick();
                right = views.RootOfForTest(m.OpenWindows[0]).worldBound.xMax;
                FoldByClick(); FoldByClick(); // unfold, fold: the player's own, at the mod's ask
                Assert.That(m.OpenWindows[0].Collapsed, Is.True);
                bar = views.RootOfForTest(m.OpenWindows[0]).layout.height;
                Assert.That(bar, Is.LessThan(64f));

                // the mod changes its ask (unfolded): the ask wins over what the player left
                Assert.That(host.RunAction("foldkeep", "ask"), Is.Null, "ask");
                Assert.That(m.OpenWindows[0].Collapsed, Is.False, "a changed ask of the mod's wins");
                DrawnIs(false);

                // the player folds it; closed and opened again with the same ask, it is folded as the player left it
                FoldByClick();
                Reopen();
                Assert.That(m.OpenWindows[0].Collapsed, Is.True, "the fold the player left, though the mod asks unfolded");
                DrawnIs(true);

                // ...and unfolded again: the same ask holds that too
                FoldByClick();
                Reopen();
                Assert.That(m.OpenWindows[0].Collapsed, Is.False);
                DrawnIs(false);
            }
            host.UnloadAll();
        }

        // Only a window that remembers keeps a fold, and only while it is collapsible: one without remember opens as asked,
        // and one that stopped being collapsible (which unfolds it) has lost the fold for good.
        [Test]
        public void AFoldIsKeptOnlyWhileTheWindowRemembersAndIsCollapsible()
        {
            Write("foldlose", @"
                local coll = true
                local function draw()
                  ffxu.ui.window('k', { title = 'Keeps', anchor = 'top_right', y = 40, draggable = true, remember = true,
                    collapsible = coll, items = { {'text', 'row'} } })
                  ffxu.ui.window('n', { title = 'Plain', anchor = 'top_right', draggable = true,
                    collapsible = coll, items = { {'text', 'row'} } })
                end
                draw()
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('k') ffxu.ui.close('n') end)
                ffxu.menu.action('open', 'Open', draw)
                ffxu.menu.action('plain', 'Plain', function() coll = false draw() end)
                ffxu.menu.action('foldable', 'Foldable', function() coll = true draw() end)
            ", Toml("foldlose", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldlose");
            Assert.That(m.Running, Is.True, m.Error);
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.05;
                    panel.Layout();
                }
                ModWindow Of(string id)
                {
                    foreach (var w in m.OpenWindows) if (w.Id == id) return w;
                    return null;
                }
                void Fold(ModWindow w)
                {
                    var root = views.RootOfForTest(w);
                    Tap(root[0], root[0].worldBound.center);
                    Assert.That(w.Collapsed, Is.True, w.Id + " folds");
                    Tick();
                }
                void Reopen()
                {
                    Assert.That(host.RunAction("foldlose", "shut"), Is.Null, "shut");
                    Assert.That(host.RunAction("foldlose", "open"), Is.Null, "open");
                    Assert.That(m.OpenWindows.Count, Is.EqualTo(2));
                }
                Tick();
                Fold(Of("k"));
                Fold(Of("n"));

                // without remember the fold is the ask's alone
                Reopen();
                Assert.That(Of("n").Collapsed, Is.False, "a window that does not remember opens as asked");
                Assert.That(Of("k").Collapsed, Is.True, "one that remembers comes back folded");
                Tick();

                // it stops being collapsible: it unfolds now, and the fold is gone when it is collapsible again
                Assert.That(host.RunAction("foldlose", "plain"), Is.Null, "plain");
                Assert.That(Of("k").Collapsed, Is.False, "not collapsible: unfolded");
                Assert.That(Of("k").Collapsible, Is.False);
                Assert.That(host.RunAction("foldlose", "foldable"), Is.Null, "foldable");
                Assert.That(Of("k").Collapsed, Is.False, "collapsible again: as asked (the old fold is gone)");
                Reopen();
                Assert.That(Of("k").Collapsed, Is.False, "the fold of a window that stopped being collapsible is not remembered");
            }
            host.UnloadAll();
        }

        // A resize alone is no drag: a window the player resized but never moved comes back on its anchor with its size.
        // (One record held the place and the size, so the size alone came back with a place at 0, 0: the window jumped
        // to the screen's top-left corner.)
        [Test]
        public void AResizedWindowThatWasNeverDraggedReopensOnItsAnchor()
        {
            Write("sizeplace", @"
                local function open()
                  ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,
                    draggable = true, remember = true, collapsible = true,
                    resizable = true, min_width = 200, min_height = 260, max_width = 520,
                    items = { {'text', 'row'} } })
                end
                open()
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)
                ffxu.menu.action('open', 'Open', open)
            ", Toml("sizeplace", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("sizeplace");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.05;
                    panel.Layout();
                }
                Tick();
                var root = views.RootOfForTest(win);
                Assert.That(views.ResizeWindowForTest(win, 320, 500), Is.True, "the grip path resizes");
                Tick();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((320f, 500f)).Within(0.5f));
                Assert.That(win.HasDragPos, Is.False, "a resize is no drag");
                Vector2 at = root.layout.position;

                Assert.That(host.RunAction("sizeplace", "shut"), Is.Null, "shut");
                Assert.That(host.RunAction("sizeplace", "open"), Is.Null, "open");
                var again = m.OpenWindows[0];
                Assert.That(again.HasSize, Is.True, "the size the player left");
                Assert.That((again.SizeW, again.SizeH), Is.EqualTo((320f, 500f)).Within(0.01f));
                Assert.That(again.HasDragPos, Is.False, "and no place: it was never dragged");
                Tick();
                var root2 = views.RootOfForTest(again);
                Assert.That((root2.layout.x, root2.layout.y), Is.EqualTo((at.x, at.y)).Within(0.01f), "back on its anchor, not at the top-left corner");
                Assert.That((root2.layout.width, root2.layout.height), Is.EqualTo((320f, 500f)).Within(0.5f));
            }
            host.UnloadAll();
        }

        // Drag, [×] and grip still work on a collapsed window: a click on the grip changes nothing, a drag of it unfolds
        // the window and sizes it in one go, a drag of the title moves the bar and keeps it folded, the [×] closes it.
        [Test]
        public void ACollapsedWindowStillDragsClosesAndResizes()
        {
            Write("folduse", @"
                ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,
                  draggable = true, remember = true, closable = true, collapsible = true,
                  resizable = true, min_width = 200, min_height = 260, max_width = 520,
                  items = { {'text', 'row'} } })
                ffxu.menu.action('open', 'Open', function()
                  ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,
                    draggable = true, remember = true, closable = true, collapsible = true,
                    resizable = true, min_width = 200, min_height = 260, max_width = 520,
                    items = { {'text', 'row'} } })
                end)
            ", Toml("folduse", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("folduse");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.05;
                    panel.Layout();
                }
                void Fold()
                {
                    var root = views.RootOfForTest(m.OpenWindows[0]);
                    Tap(root[0], root[0].worldBound.center);
                    Assert.That(m.OpenWindows[0].Collapsed, Is.True, "folded");
                    Tick();
                }
                Tick();
                Fold();
                var root = views.RootOfForTest(win);
                var title = root[0] as Label;
                var grip = root.Q("mod-window-resize");
                var cross = root.Q<UnityEngine.UIElements.Button>("mod-window-close");
                Assert.That(grip, Is.Not.Null, "the grip is there while collapsed");
                Assert.That(cross, Is.Not.Null, "the [×] is there while collapsed");
                float bar = root.layout.height;

                // a click on the grip is not a resize (and not an unfold)
                Vector2 g = grip.worldBound.center;
                Pointer(grip, EventType.MouseDown, g);
                Pointer(grip, EventType.MouseDrag, g + new Vector2(2, 2));
                Pointer(grip, EventType.MouseUp, g + new Vector2(2, 2));
                Assert.That(win.Collapsed, Is.True, "a click on the grip leaves the bar folded");
                Assert.That(win.HasSize, Is.False);

                // a drag of the grip unfolds the window to the height it had and sizes it from there (review B538: not
                // from the bar, which would throw the height away): 420 + 300, as far as the layer's room below its top
                float room = 720f - root.layout.y - 8f;
                float tall = Math.Min(420f + 300f, room);
                Pointer(grip, EventType.MouseDown, g);
                Pointer(grip, EventType.MouseDrag, g + new Vector2(-40, 300));
                Assert.That(win.Collapsed, Is.False, "the grip's drag unfolds it");
                Pointer(grip, EventType.MouseUp, g + new Vector2(-40, 300));
                Assert.That(win.HasSize, Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((300f, tall)).Within(1f), "sized from the height it had by the drag");
                Tick();
                Assert.That(root.layout.height, Is.EqualTo(tall).Within(0.5f));

                // folded again: a drag of the title moves the bar and keeps it folded
                Fold();
                float x0 = root.layout.x, y0 = root.layout.y;
                Vector2 t = title.worldBound.center;
                Pointer(title, EventType.MouseDown, t);
                Pointer(title, EventType.MouseDrag, t + new Vector2(-40, 30));
                Pointer(title, EventType.MouseUp, t + new Vector2(-40, 30));
                Assert.That(win.HasDragPos, Is.True, "the title drags");
                Assert.That(win.Collapsed, Is.True, "a drag is no click: still folded");
                Tick();
                Assert.That(root.layout.height, Is.EqualTo(bar).Within(0.6f), "still the bar\n" + Dump(root));
                Assert.That((root.layout.x, root.layout.y), Is.EqualTo((x0 - 40f, y0 + 30f)).Within(0.5f), "moved by the drag");

                // the [×] closes it
                using (var click = ClickEvent.GetPooled()) { click.target = cross; cross.SendEvent(click); }
                Assert.That(m.OpenWindows, Is.Empty, "closed by the player");

                // opened again, it is the bar the player left, where they left it
                Assert.That(host.RunAction("folduse", "open"), Is.Null, "open");
                var again = m.OpenWindows[0];
                Assert.That(again.Collapsed, Is.True, "the fold was remembered");
                Assert.That(again.HasDragPos, Is.True, "the place was remembered");
                Assert.That((again.DragX, again.DragY), Is.EqualTo((x0 - 40f, y0 + 30f)).Within(0.5f));
                Tick();
                Assert.That(views.RootOfForTest(again).layout.height, Is.EqualTo(bar).Within(0.6f));
            }
            host.UnloadAll();
        }

        // Review B538: a resize that starts on a folded bar never replaces the height the player left with the bar's. A
        // small drag (a slip of the mouse beside the [×]) unfolds the window to that height, plus the drag. A window
        // whose height is its content's has none to keep: there the drag sizes it from the bar, as any resize does.
        [TestCase("spec")]
        [TestCase("player")]
        [TestCase("auto")]
        public void AResizeFromAFoldedBarKeepsTheHeightThePlayerLeft(string kind)
        {
            Write("foldgrip", "local items = {}\n" +
                "for i = 1, 20 do items[#items + 1] = { 'text', 'row ' .. i } end\n" +
                "ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260" +
                (kind == "spec" ? ", height = 500" : "") + ",\n" +
                "  draggable = true, remember = true, closable = true, collapsible = true,\n" +
                "  resizable = true, min_width = 200, min_height = 260, max_width = 520, items = items })\n",
                Toml("foldgrip", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldgrip");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.05;
                    panel.Layout();
                }
                Tick();
                var root = views.RootOfForTest(win);
                if (kind == "player")
                {
                    Assert.That(views.ResizeWindowForTest(win, 300, 500), Is.True, "the grip path resizes");
                    Tick();
                    Assert.That((root.layout.width, root.layout.height), Is.EqualTo((300f, 500f)).Within(0.5f), "the player's size");
                }
                float w0 = root.layout.width, h0 = root.layout.height;
                Assert.That(h0, Is.GreaterThan(260f), kind + ": a body taller than the minimum");
                Tap(root[0], root[0].worldBound.center);
                Assert.That(win.Collapsed, Is.True, kind + ": folded");
                Tick();
                float bar = root.layout.height;
                Assert.That(bar, Is.LessThan(64f), kind + ": the title bar alone");

                // a small drag of the grip: it unfolds the window and keeps the height it had
                var grip = root.Q("mod-window-resize");
                Vector2 g = grip.worldBound.center;
                Pointer(grip, EventType.MouseDown, g);
                Pointer(grip, EventType.MouseDrag, g + new Vector2(-6, 6));
                Pointer(grip, EventType.MouseUp, g + new Vector2(-6, 6));
                Assert.That(win.Collapsed, Is.False, kind + ": the grip's drag unfolds it");
                float kept = kind == "auto" ? Math.Max(bar + 6f, 260f) : h0 + 6f;
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((w0 + 6f, kept)).Within(1f),
                    kind + ": the height the player left, plus the drag (the bar's is never stored)");
                Tick();
                Assert.That(root.layout.height, Is.EqualTo(kept).Within(0.5f), kind + ": drawn at it\n" + Dump(root));
            }
            host.UnloadAll();
        }

        // Steady frames with the window collapsed, and with it expanded, allocate nothing: the height is a style, written
        // when the fold changes and by Layout, never per tick.
        [TestCase(true)]
        [TestCase(false)]
        public void ACollapsedWindowTicksWithoutAllocating(bool collapsed)
        {
            Write("foldalloc", "folded = " + (collapsed ? "true" : "false") + "\n" +
                "ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,\n" +
                "  draggable = true, remember = true, closable = true, collapsible = true, collapsed = folded,\n" +
                "  resizable = true, min_width = 200, min_height = 260, max_width = 520,\n" +
                "  items = { {'text', 'row'} } })\n", Toml("foldalloc", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldalloc");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                for (int i = 0; i < 4; i++)
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 2.0 + i * 0.016, paused: false);
                panel.Layout();
                Assert.That(win.Collapsed, Is.EqualTo(collapsed));
                Assert.That(views.RootOfForTest(win).layout.height < 64f, Is.EqualTo(collapsed), "the window as it opened\n" + Dump(views.RootOfForTest(win)));
                double t = 3.0;
                long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
                {
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    for (int f = 0; f < 30; f++)
                    {
                        t += 0.016;
                        host.BeginFrame();
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: t, paused: false);
                    }
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0L), $"steady frames with the window {(collapsed ? "collapsed" : "expanded")} allocated {bytes} B over 30 frames");
            }
            host.UnloadAll();
        }

        // Review B538: a mod that draws its window on every update (several of the bundled ones do) leaves the folded
        // bar alone. The same ask holds the player's fold, the host asks for no new layout (the height is written by
        // Layout and by the fold, never per update), the bar does not move, and the view's tick allocates nothing.
        [Test]
        public void AModThatDrawsItsWindowEveryUpdateLeavesTheFoldedBarAlone()
        {
            Write("foldevery", "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { title = 'Monster Arena', anchor = 'top_right', y = 56, width = 260, height = 420,\n" +
                "    draggable = true, remember = true, collapsible = true, collapsed = false,\n" +
                "    resizable = true, min_width = 200, min_height = 260, max_width = 520,\n" +
                "    items = { {'text', 'row'} } })\n" +
                "end)\n", Toml("foldevery", ModManifest.CurrentApi));
            var host = Load();
            var m = host.Find("foldevery");
            Assert.That(m.Running, Is.True, m.Error);
            host.Fire(ModEvent.Update);
            var win = m.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick()
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                    now += 0.016;
                    panel.Layout();
                }
                Tick();
                var root = views.RootOfForTest(win);
                var title = root[0] as Label;
                Assert.That(root.layout.height, Is.EqualTo(420f).Within(0.5f), "the spec's height");
                Tap(title, title.worldBound.center);
                Assert.That(win.Collapsed, Is.True, "the player's click folds it");
                Tick();
                float bar = root.layout.height;
                Assert.That(bar, Is.LessThan(64f), "the title bar alone");

                long worst = 0;
                int layouts = 0;
                for (int i = 0; i < 30; i++)
                {
                    host.Fire(ModEvent.Update); // the mod draws the window again, with the same ask
                    if (win.LayoutDirty) layouts++;
                    long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                        return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                    });
                    worst = Math.Max(worst, bytes);
                    now += 0.016;
                }
                panel.Layout();
                Assert.That(win.Collapsed, Is.True, "the same ask holds the player's fold");
                Assert.That(layouts, Is.EqualTo(0), "no update asked for a new layout (nothing writes the height per update)");
                Assert.That(root.layout.height, Is.EqualTo(bar).Within(0.01f), "still the bar");
                Assert.That(worst, Is.EqualTo(0L), $"the view's tick after an update allocated {worst} B");
            }
            host.UnloadAll();
        }
    }
}
