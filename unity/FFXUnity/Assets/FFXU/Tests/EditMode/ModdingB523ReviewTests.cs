// FFXU (review of lane B523, smart-autobattle-2): what the review found in the mod windows' class, each with the test
// that failed before its fix. A long list row wraps inside the list and is never cut at the list's right edge (the
// lead's still of the quick rules: "(malboro_sv", "(demonolitl"); a window that keeps out of the HUD's way keeps out of
// it where the player dragged it too (the still after a drag: the panel's last row under the party panel); and such a
// window is never taller than the room the party panel leaves above it (B464's follow-up h: the panel at 720 px). The
// game's own keep-outs are stood in for by ModWindows.KeepOutsForTest, in the layer's local pixels.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
        /// <summary>The party panel of a battle at 1280×720, as BattleHudView.CollectKeepOuts gives it: bottom right,
        /// pushing what meets it upward.</summary>
        private static readonly Rect PartyKeepOut = new Rect(900f, 560f, 364f, 152f);

        /// <summary>The Smarter Autobattle panel's own shape (top right, 44 px down, 310 wide, keeping out of the HUD's
        /// way), with <paramref name="rows"/> quick rules and its buttons above them.</summary>
        private static string Review523Panel(string id, int rows, bool draggable)
        {
            var lua = new StringBuilder();
            lua.Append("ffxu.ui.window('").Append(id).Append("', { title = 'Smarter Autobattle', anchor = 'top_right', x = 0, y = 44, width = 310, show = 'always', avoid_hud = true,")
                .Append(draggable ? " draggable = true," : "").Append(" items = {\n");
            foreach (string label in new[] { "Resume", "Step", "Vanilla" })
                lua.Append("  { 'button', '").Append(label).Append("', on_click = function() end },\n");
            lua.Append("  { 'list', {");
            for (int i = 1; i <= rows; i++) lua.Append(i > 1 ? ", " : "").Append("'[ON] Any: rule ").Append(i).Append(" of the profile'");
            lua.Append(" } } } })\n");
            return lua.ToString();
        }

        /// <summary>Where <paramref name="root"/> is drawn in its layer: its layout rect moved by its translate.</summary>
        private static Rect Review523Drawn(VisualElement root) =>
            new Rect(root.layout.x + root.resolvedStyle.translate.x, root.layout.y + root.resolvedStyle.translate.y, root.layout.width, root.layout.height);

        private static string Review523At(Rect r) =>
            r.xMin.ToString("0") + "," + r.yMin.ToString("0") + " " + r.width.ToString("0") + "×" + r.height.ToString("0");

        /// <summary>The tree under <paramref name="root"/> (every child, scroll contents too, six levels deep, the first
        /// six of a row), each element with its box and the height styles a window is sized by: what a test reports
        /// when a window is not the size it should be.</summary>
        private static string Review523Tree(VisualElement root)
        {
            var sb = new StringBuilder();
            void Walk(VisualElement e, int depth)
            {
                if (depth > 6) return;
                var st = e.style;
                sb.Append(" [").Append(e.GetType().Name).Append(" '").Append(e.name).Append("' ").Append(Review523At(e.layout))
                    .Append(" h=").Append(Review523Length(st.height)).Append(" max=").Append(Review523Length(st.maxHeight))
                    .Append(" min=").Append(Review523Length(st.minHeight)).Append(" grow=").Append(Review523Float(st.flexGrow))
                    .Append(" shrink=").Append(Review523Float(st.flexShrink)).Append(" pad=").Append(Review523Length(st.paddingTop))
                    .Append('/').Append(Review523Length(st.paddingBottom)).Append(';');
                int shown = 0;
                for (int i = 0; i < e.childCount && shown < 6; i++, shown++) Walk(e[i], depth + 1);
                if (e.childCount > shown) sb.Append(" …").Append(e.childCount - shown).Append(" more");
                sb.Append(']');
            }
            Walk(root, 0);
            return sb.ToString();
        }

        private static string Review523Length(StyleLength len) =>
            len.keyword != StyleKeyword.Undefined ? len.keyword.ToString()
                : len.value.unit == LengthUnit.Pixel ? len.value.value.ToString("0") : len.value.unit.ToString();

        private static string Review523Float(StyleFloat f) =>
            f.keyword != StyleKeyword.Undefined ? f.keyword.ToString() : f.value.ToString("0");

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

        // The lead's still after a drag (defaults_drag_cla.png): dragged down, the panel's last row was under the party
        // panel. A window that asks avoid_hud was kept clear of the HUD at its anchor only; the player's drag put it
        // anywhere, under the HUD too. It keeps out of the game's HUD's way from the corner the player chose: moved
        // clear of the party panel (the corner is its place, the move a smooth one), whole, since it fits above the panel.
        [Test]
        public void ReviewB523BAvoidHudWindowDraggedOntoThePartyPanelIsMovedClearOfIt()
        {
            Write("dragavoid", Review523Panel("panel", 6, draggable: true), Toml("dragavoid", 51));
            var host = Load();
            var mod = host.Find("dragavoid");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            Assert.That(w.Draggable && w.AvoidHud, Is.True);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                views.KeepOutsForTest = new List<HudKeepOut> { new HudKeepOut(PartyKeepOut, HudAvoidDir.Up) };
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                Tick(20);
                var root = views.RootOfForTest(w);
                var layer = root.parent;
                var before = Review523Drawn(root);
                Assert.That(SabOverlaps(before, PartyKeepOut), Is.False, "at its anchor the panel is clear of the party panel (" + Review523At(before) + ")");

                // the player drags it straight down, its middle below the party panel's top edge
                Assert.That(views.DragWindowForTest(w, 0f, PartyKeepOut.yMin + before.height * 0.5f - before.yMin), Is.True, "the panel is draggable");
                var dropped = new Rect(w.DragX, w.DragY, root.layout.width, root.layout.height);
                Assert.That(SabOverlaps(dropped, PartyKeepOut), Is.True, "the drag alone puts it on the party panel (" + Review523At(dropped) + ")");
                Tick(30);
                var after = Review523Drawn(root);
                string at = " (anchor " + Review523At(before) + ", dragged to " + Review523At(dropped) + ", drawn " + Review523At(after)
                    + ", party panel " + Review523At(PartyKeepOut) + ")";
                Assert.That(SabOverlaps(after, PartyKeepOut), Is.False, "the panel as it is drawn stays clear of the party panel" + at);
                Assert.That(after.xMin, Is.EqualTo(dropped.xMin).Within(0.6f), "it keeps the columns the player chose" + at);
                Assert.That(after.height, Is.EqualTo(before.height).Within(0.5f), "and its size: it is moved, not shortened" + at);
                Assert.That(after.yMax, Is.InRange(PartyKeepOut.yMin - 12.5f, PartyKeepOut.yMin - 4f), "its last row is just above the party panel" + at);
                Assert.That(root.parent, Is.SameAs(layer), "and it is where it was drawn: under the game's UI, not lifted over the HUD");

                // a window with no keep-out to meet goes back to the corner it was dragged to
                views.KeepOutsForTest = null;
                Tick(30);
                after = Review523Drawn(root);
                Assert.That(after.xMin, Is.EqualTo(dropped.xMin).Within(0.6f), "with the party panel gone the panel is at its corner's x" + at);
                Assert.That(after.yMin, Is.EqualTo(dropped.yMin).Within(0.6f), "and its corner's y" + at);
            }
        }

        // B464's follow-up (h): at 720 px the Smarter Autobattle panel is taller than the screen has above the party
        // panel, and its last rows ran under it (pushed up to clear it, it came back down at the screen's top edge). A
        // window that keeps out of the HUD's way is never taller than the room a bottom-anchored piece of the HUD leaves
        // under it: its list scrolls in what is left and its body for the rest, and the window ends above the panel.
        [Test]
        public void ReviewB523CTallAvoidHudPanelIsNoTallerThanTheRoomAboveThePartyPanel()
        {
            Write("tallavoid", Review523Panel("panel", 24, draggable: false), Toml("tallavoid", 51));
            var host = Load();
            var mod = host.Find("tallavoid");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                Tick(20);
                var root = views.RootOfForTest(w);
                float whole = root.layout.height;
                float room = PartyKeepOut.yMin - 16f;
                Assert.That(whole, Is.GreaterThan(room + 40f), "the panel as it was is taller than the room above the party panel ("
                    + whole.ToString("0") + " px, room " + room.ToString("0") + ")");
                Assert.That(root.Q(name: "mod-body-scroll"), Is.Null, "with nothing under it its body does not scroll");

                views.KeepOutsForTest = new List<HudKeepOut> { new HudKeepOut(PartyKeepOut, HudAvoidDir.Up) };
                Tick(30);
                var drawn = Review523Drawn(root);
                string at = " (window " + root.layout.height.ToString("0") + " px of room " + room.ToString("0") + ", drawn " + Review523At(drawn)
                    + ", party panel " + Review523At(PartyKeepOut) + ")";
                Assert.That(SabOverlaps(drawn, PartyKeepOut), Is.False, "no part of the panel is under the party panel" + at);
                Assert.That(root.layout.height, Is.LessThanOrEqualTo(room + 0.5f), "the panel is no taller than the room above the party panel" + at);
                Assert.That(drawn.yMax, Is.InRange(PartyKeepOut.yMin - 12.5f, PartyKeepOut.yMin - 4f), "it ends just above the party panel" + at);
                Assert.That(root.layout.height, Is.GreaterThanOrEqualTo(room - 40f), "and takes the room: it is shortened only as far as it must be" + at);
                var body = root.Q<ScrollView>(name: "mod-body-scroll");
                Assert.That(body, Is.Not.Null, "its body scrolls inside the room (as a max_height window's does)" + at);
                var list = (ScrollView)body.contentContainer[0][3];
                Assert.That(list, Is.InstanceOf<ScrollView>(), "its quick rules are the list");
                Assert.That(list.contentContainer.layout.height, Is.GreaterThan(list.contentViewport.layout.height + 20f), "the list scrolls for the rules that do not fit" + at);
                Assert.That(list.contentViewport.layout.height, Is.LessThanOrEqualTo(list.layout.height + 0.5f), "and clips to its own box: no row paints below the list" + at);
                Assert.That(body.contentContainer.layout.height, Is.LessThanOrEqualTo(body.contentViewport.layout.height + 0.5f),
                    "the body itself has nothing to scroll: the list took the room that was left (content "
                    + body.contentContainer.layout.height.ToString("0") + " px, on show " + body.contentViewport.layout.height.ToString("0") + ")" + at);

                // with the party panel gone (out of battle) the panel is as it was
                views.KeepOutsForTest = null;
                Tick(30);
                Assert.That(root.layout.height, Is.EqualTo(whole).Within(0.5f), "with nothing under it the panel is whole again ("
                    + root.layout.height.ToString("0") + " of " + whole.ToString("0") + ") " + Review523Tree(root));
                Assert.That(root.Q(name: "mod-body-scroll"), Is.Null, "and its body does not scroll");
            }
        }

        // The corner the player chose is the window's place: the game's HUD moves it, other mod windows do not (a
        // window the player put over another one stays there, as any dragged window does).
        [Test]
        public void ReviewB523DAvoidHudWindowDraggedOntoAnotherModWindowStaysWhereItWasPut()
        {
            Write("twowindows",
                "ffxu.ui.window('other', { title = 'Encounters', anchor = 'top_left', width = 220, show = 'always', items = { { 'button', 'Reset', on_click = function() end } } })\n" +
                Review523Panel("panel", 4, draggable: true), Toml("twowindows", 51));
            var host = Load();
            var mod = host.Find("twowindows");
            Assert.That(mod.Running, Is.True, mod.Error);
            ModWindow w = null, other = null;
            foreach (var open in mod.OpenWindows)
            {
                if (open.Id == "panel") w = open;
                if (open.Id == "other") other = open;
            }
            Assert.That(w != null && other != null, Is.True);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                Tick(20);
                var root = views.RootOfForTest(w);
                var otherAt = Review523Drawn(views.RootOfForTest(other));
                var mine = Review523Drawn(root);
                Assert.That(views.DragWindowForTest(w, otherAt.xMin + 40f - mine.xMin, otherAt.yMin + 20f - mine.yMin), Is.True);
                Tick(30);
                var after = Review523Drawn(root);
                string at = " (dragged to " + w.DragX.ToString("0") + "," + w.DragY.ToString("0") + ", drawn " + Review523At(after)
                    + ", the other window " + Review523At(otherAt) + ")";
                Assert.That(SabOverlaps(after, otherAt), Is.True, "the panel is over the other window, where the player put it" + at);
                Assert.That(after.xMin, Is.EqualTo(w.DragX).Within(0.6f), "and is not moved from it" + at);
                Assert.That(after.yMin, Is.EqualTo(w.DragY).Within(0.6f), "or from its y" + at);
            }
        }

        // A list that does not fit a capped window gets the room there is as its own height (B464). When its rows fit
        // again that height comes off. It came off with StyleKeyword.Undefined, which lays a UI Toolkit element out at
        // 0 px: the list stood at its 80 px minimum and scrolled its own rows (found fixing C, which needs the same
        // release for a window whose cap came off).
        [Test]
        public void ReviewB523EAListThatFitsAgainInsideACappedWindowIsAsTallAsItsRows()
        {
            Write("shrinklist",
                "local function show(n)\n" +
                "  local rows = {}\n" +
                "  for i = 1, n do rows[#rows + 1] = '[ON] Any: rule ' .. i .. ' of the profile' end\n" +
                "  ffxu.ui.window('panel', { title = 'Smarter Autobattle', anchor = 'top_right', x = 0, y = 44, width = 310,\n" +
                "    show = 'always', max_height = 360,\n" +
                "    items = { { 'button', 'Fewer rows', on_click = function() show(4) end }, { 'list', rows } } })\n" +
                "end\n" +
                "show(24)\n", Toml("shrinklist", 51));
            var host = Load();
            var mod = host.Find("shrinklist");
            Assert.That(mod.Running, Is.True, mod.Error);
            ModWindow w = null;
            foreach (var open in mod.OpenWindows) if (open.Id == "panel") w = open;
            Assert.That(w != null, Is.True);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                Tick(20);
                var root = views.RootOfForTest(w);
                Assert.That(root.Q(name: "mod-body-scroll"), Is.Not.Null, "a window with a max_height has a scrolling body");
                var list = root.Q<ScrollView>(name: "mod-list");
                Assert.That(list, Is.Not.Null, Review523Tree(root));
                Assert.That(list.contentContainer.childCount, Is.EqualTo(24), Review523Tree(root));
                float row = list.contentContainer[0].layout.height;
                Assert.That(list.contentContainer.layout.height, Is.GreaterThan(list.contentViewport.layout.height + 20f),
                    "24 rules do not fit the room: the list scrolls" + Review523Tree(root));
                Assert.That(list.style.height.keyword, Is.EqualTo(StyleKeyword.Undefined),
                    "the room is written as the list's own height" + Review523Tree(root));
                float room = list.layout.height;

                host.Click(w, 0);
                Tick(20);
                w = null;
                foreach (var open in mod.OpenWindows) if (open.Id == "panel") w = open;
                Assert.That(w != null, Is.True);
                root = views.RootOfForTest(w);
                list = root.Q<ScrollView>(name: "mod-list");
                Assert.That(list, Is.Not.Null, Review523Tree(root));
                float rows = list.contentContainer.layout.height;
                string at = " (rows " + rows.ToString("0") + " px, the list " + list.layout.height.ToString("0") + " px of a "
                    + room.ToString("0") + " px room, " + list.contentContainer.childCount + " rows)" + Review523Tree(root);
                Assert.That(list.contentContainer.childCount, Is.EqualTo(4), "four rules are left" + at);
                Assert.That(rows, Is.EqualTo(4 * row).Within(1f), "in four rows" + at);
                Assert.That(list.layout.height, Is.GreaterThanOrEqualTo(rows - 0.5f),
                    "and the list is as tall as them: the room it was given went off with the rest" + at);
                Assert.That(list.contentViewport.layout.height, Is.GreaterThanOrEqualTo(rows - 0.5f),
                    "nothing in the list is left to scroll to" + at);
            }
        }
    }
}
