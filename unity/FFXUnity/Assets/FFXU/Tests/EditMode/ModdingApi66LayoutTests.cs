// FFXU (lane ui-api66-wire): mod API 66: nothing in a window is drawn over something else, past the window or cut off, in windows
// that are short, narrow, or as wide as what they hold; and what stands in one column starts at one x.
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
        private static string Api66Place(VisualElement e) => $"{e.name} {e.worldBound.xMin:0.#}..{e.worldBound.xMax:0.#} x {e.worldBound.yMin:0.#}..{e.worldBound.yMax:0.#}";

        private static void Api66IsInside(VisualElement e, VisualElement of, string what)
        {
            Rect a = e.worldBound, b = of.worldBound;
            Assert.That(a.xMin >= b.xMin - 0.6f && a.xMax <= b.xMax + 0.6f && a.yMin >= b.yMin - 0.6f && a.yMax <= b.yMax + 0.6f, Is.True,
                $"{what}: {Api66Place(e)} is not inside {Api66Place(of)}");
        }

        /// <summary>All its words show: none past its box, on one line or on more.</summary>
        private static void Api66WordsFit(TextElement t, string what)
        {
            var has = t.contentRect.size;
            var need = t.MeasureTextSize(t.text, has.x, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
            bool cut = t.resolvedStyle.whiteSpace == WhiteSpace.NoWrap && t.MeasureTextSize(t.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x > has.x + 0.6f;
            Assert.That(!cut && need.x <= has.x + 0.6f && need.y <= has.y + 0.6f, Is.True, $"{what}: '{t.text}' needs {need.x:0.#}x{need.y:0.#} and has {has.x:0.#}x{has.y:0.#}{(cut ? ", on one line" : "")}");
        }

        /// <summary>A press of the player's at the middle of an element, on whatever is really there: it must be that element's.</summary>
        private static void Api66PressAt(B610Stage s, VisualElement e, string what)
        {
            var hit = s.Panel.Root.panel.Pick(e.worldBound.center);
            Assert.That(hit != null && (hit == e || e.Contains(hit)), Is.True, $"{what}: at the middle of {Api66Place(e)} is {(hit == null ? "nothing" : Api66Place(hit))}");
            Api66Click(s, hit);
        }

        /// <summary>The window's body is scrolled until an element shows, as the player's wheel would.</summary>
        private static void Api66BringIntoView(B610Stage s, VisualElement e)
        {
            if (s.Root().Q<ScrollView>("mod-body-scroll") is { } body) body.ScrollTo(e);
            Api66Frames(s, 2);
        }

        // ---- a window with a height, shorter than what it holds ------------------------------------------------------------------

        private const string Api66Five = "{ 'choice', 'Side', id = 'o', value = 'a', options = { 'a', 'b', 'c', 'd', 'e' }, on_change = said('o') }";

        [TestCase("a section", "{ 'section', 'Head', id = 's', items = { " + Api66Five + " } }")]
        [TestCase("the window itself", Api66Five)]
        [TestCase("columns", "{ 'columns', id = 'k', items = { { 'section', 'Head', id = 's', items = { " + Api66Five + " } } } }")]
        public void Api66AnOpenChoiceInAShortWindowIsNotUnderWhatComesNext(string where, string items)
        {
            using var s = Api66Items("short", items + ", { 'button', 'Delete', id = 'b', on_click = said('deleted') }", "", "width = 400, height = 190");
            s.Tick(8);
            Api66Click(s, Api66Part(s, "o", "mod-choice-box"));
            s.Tick(4);
            var options = Api66Drawn(s, "o").Query("mod-option").ToList();
            var delete = Api66Drawn(s, "b");
            Assert.That(options.Count, Is.EqualTo(5));
            foreach (var option in options)
                Assert.That(option.worldBound.Overlaps(delete.worldBound), Is.False, $"{where}: option '{Api66Text(option)}' {Api66Place(option)} and {Api66Place(delete)}");
            Assert.That(s.Root().layout.height, Is.EqualTo(190f).Within(0.6f), "the window keeps its height");
            if (where != "the window itself") Api66IsInside(Api66Part(s, "s", "mod-section-head").Q<Label>(), Api66Part(s, "s", "mod-section-head"), "the section's title on its bar");
            Api66BringIntoView(s, delete);
            Api66IsInside(delete, s.Root(), "what comes next can be brought into view");
            Api66PressAt(s, delete, where);
            Api66BringIntoView(s, options[2]);
            Api66PressAt(s, options[2], where);
            Assert.That(Api66Log("short"), Is.EqualTo(new[] { "deleted(b)", "o(c,o)" }));
        }

        [TestCase(260), TestCase(170)]
        public void Api66ASectionInAShortWindowKeepsItsRowsApartAndTheRestIsScrolledTo(int height)
        {
            using var s = Api66Items("rows", "{ 'section', 'Head', id = 's', items = many(6, function(i) return { 'checkbox', 'Option ' .. i, id = 'k' .. i, on_change = said('k') } end) }, "
                + "{ 'button', 'After', id = 'b', on_click = said('after') }", "", "height = " + height);
            s.Tick(8);
            var all = Enumerable.Range(1, 6).Select(i => Api66Drawn(s, "k" + i)).Append(Api66Drawn(s, "b")).ToList();
            for (int i = 1; i < all.Count; i++)
                Assert.That(all[i].worldBound.yMin, Is.GreaterThanOrEqualTo(all[i - 1].worldBound.yMax - 0.6f), $"{Api66Place(all[i - 1])} and {Api66Place(all[i])}");
            Api66IsInside(Api66Part(s, "s", "mod-section-head").Q<Label>(), Api66Part(s, "s", "mod-section-head"), "the section's title on its bar");
            Assert.That(s.Root().layout.height, Is.EqualTo((float)height).Within(0.6f));
            foreach (var e in all)
            {
                Api66BringIntoView(s, e);
                Api66IsInside(e, s.Root(), "it can be brought into view");
                Api66PressAt(s, e, "in view");
            }
            Assert.That(Api66Log("rows"), Is.EqualTo(Enumerable.Range(1, 6).Select(i => $"k(true,k{i})").Append("after(b)")));
        }

        [Test]
        public void Api66AHeightChangesNothingInAWindowThatHoldsAll([Values("width = 400", "width = 0")] string width)
        {
            const string items = "{ 'section', 'Head', id = 's', items = { { 'text', 'Some words of text', id = 't' }, { 'checkbox', 'Show HP', id = 'c' } } }, { 'button', 'After', id = 'b' }";
            string[] ids = { "s", "t", "c", "b" };
            using var free = Api66Items("free", items, "", width);
            using var tall = Api66Items("tall", items, "", width + ", height = 400");
            free.Tick(8);
            tall.Tick(8);
            Assert.That(tall.Root().layout.height, Is.EqualTo(400f).Within(0.6f));
            Assert.That(tall.Root().layout.width, Is.EqualTo(free.Root().layout.width).Within(0.6f));
            foreach (string id in ids) Assert.That((Api66Drawn(tall, id).worldBound.size - Api66Drawn(free, id).worldBound.size).magnitude, Is.LessThan(0.9f), id);
        }

        // Live, fix round 1: Down, pressed to walk, went to the scrollbar of a window too and scrolled it.
        [Test]
        public void Api66NothingInAWindowTakesTheKeyboardsFocusByItself([Values("height = 190", "max_height = 190", "height = 190, resizable = true", "width = 300")] string window)
        {
            using var s = Api66Items("focus", Api66EveryKind + ", { 'section', 'Long', id = 'long', max_height = 60, items = many(6, function(i) return { 'text', 'line ' .. i } end) }", "", window);
            Api66Click(s, Api66Part(s, "choice", "mod-choice-box"));
            var takes = new List<string>();
            void Walk(VisualElement e)
            {
                if (e.focusable) takes.Add(e.GetType().Name + " " + e.name + " in " + e.hierarchy.parent?.name);
                for (int i = 0; i < e.hierarchy.childCount; i++) Walk(e.hierarchy[i]);
            }
            Walk(s.Root());
            Assert.That(takes, Is.Empty);
        }

        [Test]
        public void Api66ABareWindowOfAHeightShowsNoScrollbar()
        {
            using var s = Api66Items("bare", "{ 'section', id = 's', items = many(6, function(i) return { 'text', 'line ' .. i, id = 't' .. i } end) }, { 'text', 'last', id = 'last' }", "",
                "bare = true, width = 200, height = 60");
            s.Tick(6);
            Assert.That(s.Root().Query<Scroller>().ToList().Where(Api66Seen), Is.Empty);
            Assert.That(s.Root().layout.height, Is.EqualTo(60f).Within(0.6f));
            Assert.That(Api66Drawn(s, "last").worldBound.yMin, Is.GreaterThanOrEqualTo(Api66Drawn(s, "t6").worldBound.yMax - 0.6f), "and nothing is drawn over the rest");
        }

        // The cap of the HUD's room is worked out from the height the window would have: its own, whatever it holds.
        [Test]
        public void Api66AHeightIsCappedToTheRoomTheHudLeavesAndStaysSo()
        {
            using var s = Api66Items("room", "{ 'text', 'words', id = 't' }", "", "height = 600, avoid_hud = true");
            s.Views.KeepOutsForTest = new List<HudKeepOut> { new HudKeepOut(new Rect(0, 520, 1280, 200), HudAvoidDir.Up) };
            s.Tick(30);
            var heights = new List<float>();
            for (int i = 0; i < 8; i++) { s.Tick(1); heights.Add(s.Root().layout.height); }
            Assert.That(heights.Max() - heights.Min(), Is.LessThan(0.6f), "it does not go up and down: " + string.Join(", ", heights));
            Assert.That(s.Root().worldBound.yMax, Is.LessThanOrEqualTo(520.6f), Api66Place(s.Root()));
        }

        // ---- a narrow window ---------------------------------------------------------------------------------------------------------

        /// <summary>A number's parts: one beside the other, none over another, all in <paramref name="within"/>.</summary>
        private static void Api66NumberIsWhole(B610Stage s, string id, VisualElement within, string what)
        {
            var parts = new[] { "minus", "track", "value", "plus" }.Select(p => Api66Part(s, id, "mod-number-" + p)).Where(Api66Seen).ToList();
            string said = what + ": " + string.Join(", ", parts.Select(Api66Place)) + " in " + Api66Place(within);
            foreach (var p in parts) Assert.That(p.worldBound.xMin >= within.worldBound.xMin - 0.6f && p.worldBound.xMax <= within.worldBound.xMax + 0.6f, Is.True, said);
            for (int i = 1; i < parts.Count; i++) Assert.That(parts[i].worldBound.xMin, Is.GreaterThanOrEqualTo(parts[i - 1].worldBound.xMax - 0.6f), said);
            var label = Api66Part(s, id, "mod-label");
            if (Api66Seen(label)) foreach (var p in parts) Assert.That(p.worldBound.Overlaps(label.worldBound), Is.False, said + "; " + Api66Place(label));
            Api66WordsFit((TextElement)Api66Part(s, id, "mod-number-value"), what);
        }

        [Test]
        public void Api66ANumberStaysInsideANarrowWindow([Values(220, 240, 260, 280, 300, 340, 380)] int width,
            [Values("Size", "Size of the labels over fiends")] string label, [Values(true, false)] bool slider)
        {
            using var s = Api66Items("narrow", $"{{ 'number', '{label}', id = 'n', value = 100, min = 50, max = 200, step = 5, slider = {(slider ? "true" : "false")}, format = '%d%%', on_change = said('n') }}, "
                + "{ 'text', 'below', id = 'below' }", "", "width = " + width);
            s.Tick(8);
            string what = $"{width} wide, '{label}'";
            var row = Api66Drawn(s, "n");
            Api66NumberIsWhole(s, "n", s.Root(), what);
            Assert.That(row.worldBound.xMax, Is.LessThan(s.Root().worldBound.xMax));
            Assert.That(Api66Drawn(s, "below").worldBound.yMin, Is.GreaterThanOrEqualTo(Api66Part(s, "n", "mod-number-plus").worldBound.yMax - 0.6f), "what is under it makes room");
            if (slider)
            {
                var track = Api66Part(s, "n", "mod-number-track");
                Assert.That(Api66Seen(track) && track.layout.width >= 29f, Is.True, what + ": there is still a slider: " + Api66Place(track));
            }
            Api66PressAt(s, Api66Part(s, "n", "mod-number-plus"), what);
            Assert.That(Api66Log("narrow"), Is.EqualTo(new[] { "n(105,n)" }));
        }

        [TestCase(480, true), TestCase(300, false)]
        public void Api66ASliderInAColumnIsNotUnderItsNeighbour(int width, bool track)
        {
            using var s = Api66Items("beside", "{ 'columns', items = { { 'section', id = 'l', items = { { 'number', 'Size', id = 'n', value = 1, min = 0, max = 9, slider = true, on_change = said('n') } } }, "
                + "{ 'section', id = 'r', items = { { 'button', 'Beside', id = 'b', on_click = said('beside') } } } } }", "", "width = " + width);
            s.Tick(8);
            string what = width + " wide";
            Api66NumberIsWhole(s, "n", Api66Drawn(s, "l"), what);
            Assert.That(Api66Part(s, "n", "mod-number-plus").worldBound.xMax, Is.LessThanOrEqualTo(Api66Drawn(s, "b").worldBound.xMin), what);
            Assert.That(Api66Seen(Api66Part(s, "n", "mod-number-track")), Is.EqualTo(track), what + ": a track too short to use goes, the buttons stay");
            Api66PressAt(s, Api66Part(s, "n", "mod-number-plus"), what);
            Assert.That(Api66Log("beside"), Is.EqualTo(new[] { "n(2,n)" }));
        }

        // The same fault in the other control with buttons: its box can be no narrower than its frame.
        [TestCase(300, "Side"), TestCase(240, "Side"), TestCase(300, "Side of the screen"), TestCase(480, "Side")]
        public void Api66AChoiceInAColumnIsNotUnderItsNeighbour(int width, string label)
        {
            using var s = Api66Items("beside2", $"{{ 'columns', items = {{ {{ 'section', id = 'l', items = {{ {{ 'choice', '{label}', id = 'o', options = {{ 'left', 'right' }}, value = 'left', on_change = said('o') }} }} }}, "
                + "{ 'section', id = 'r', items = { { 'button', 'Beside', id = 'b', on_click = said('beside') } } } } }, { 'text', 'below', id = 'below' }", "", "width = " + width);
            s.Tick(8);
            var parts = new[] { "prev", "box", "next" }.Select(p => Api66Part(s, "o", "mod-choice-" + p)).ToList();
            var within = Api66Drawn(s, "l");
            string said = width + " wide: " + string.Join(", ", parts.Select(Api66Place)) + " in " + Api66Place(within);
            var seen = parts.Where(Api66Seen).ToList();
            Assert.That(seen.Count, Is.EqualTo(width == 240 ? 1 : 3), said + ": the step buttons go last, its box stays");
            foreach (var p in seen) Assert.That(p.worldBound.xMin >= within.worldBound.xMin - 0.6f && p.worldBound.xMax <= within.worldBound.xMax + 0.6f, Is.True, said);
            for (int i = 1; i < seen.Count; i++) Assert.That(seen[i].worldBound.xMin, Is.GreaterThanOrEqualTo(seen[i - 1].worldBound.xMax - 0.6f), said);
            foreach (var p in seen) Assert.That(p.worldBound.Overlaps(Api66Part(s, "o", "mod-label").worldBound), Is.False, said);
            Api66WordsFit((TextElement)parts[1], said);
            if (seen.Count == 3) Api66PressAt(s, parts[2], said);
            Api66PressAt(s, parts[1], said);
            s.Tick(4);
            if (seen.Count == 1)
            {
                Api66PressAt(s, Api66Drawn(s, "o").Query("mod-option").ToList()[1], said);
                Api66PressAt(s, parts[1], said);
                s.Tick(4);
            }
            Assert.That(Api66Log("beside2"), Is.EqualTo(new[] { "o(right,o)" }));
            var list = Api66Part(s, "o", "mod-choice-list");
            Assert.That(list.worldBound.xMin >= within.worldBound.xMin - 0.6f && list.worldBound.xMax <= within.worldBound.xMax + 0.6f && list.layout.width > 60f, Is.True, said + ": " + Api66Place(list));
            Assert.That(Api66Drawn(s, "below").worldBound.yMin, Is.GreaterThanOrEqualTo(list.worldBound.yMax - 0.6f));
        }

        [TestCase(2), TestCase(6)]
        public void Api66SlidersInTheColumnsOfAWindowWithoutAWidthStayApart(int columns)
        {
            using var s = Api66Items("many", $"{{ 'columns', items = many({columns}, function(i) return {{ 'section', id = 's' .. i, items = {{ {{ 'number', 'Size', id = 'n' .. i, value = 1, min = 0, max = 9, slider = true }} }} }} end) }}", "", "width = 0");
            s.Tick(10);
            for (int i = 1; i <= columns; i++)
            {
                Api66NumberIsWhole(s, "n" + i, Api66Drawn(s, "s" + i), columns + " columns, " + i);
                Api66IsInside(Api66Drawn(s, "n" + i), s.Root(), "number " + i);
            }
        }

        [Test]
        public void Api66ASliderHasItsPlaceBackWhenTheWindowIsWiderAgain()
        {
            const string number = "{ 'number', 'Size', id = 'n', value = 1, min = 0, max = 9, slider = true }";
            using var s = Api66Items("wider", number, "action('narrow', function() draw({ " + number + " }, { width = 150 }) end)");
            Rect Of(string part) => Api66Part(s, "n", "mod-number-" + part).worldBound;
            Api66Frames(s, 4);
            Rect track = Of("track"), value = Of("value");
            s.Run("narrow");
            Api66Frames(s, 4);
            Assert.That(Api66Seen(Api66Part(s, "n", "mod-number-track")), Is.False);
            Api66NumberIsWhole(s, "n", s.Root(), "150 wide");
            s.Run("draw");
            Api66Frames(s, 4);
            Assert.That((Of("track"), Of("value")), Is.EqualTo((track, value)));
        }

        [Test]
        public void Api66ALongTabIsReadWholeInANarrowWindow([Values("", ", style = 'chips'")] string style)
        {
            using var s = Api66Items("tabs", "{ 'tabs', { { id = 'a', label = 'A rather long label that does not' }, { id = 'b', label = 'Short' } }, id = 't', selected = 'b'" + style + " }, { 'text', 'below', id = 'below' }",
                "", "width = 220");
            s.Tick(8);
            var tabs = Api66Drawn(s, "t").Query<Button>().ToList();
            foreach (var tab in tabs)
            {
                Api66WordsFit(tab, "a tab");
                Api66IsInside(tab, s.Root(), "a tab");
            }
            Assert.That(tabs[1].layout.height, Is.LessThan(30f), "a short one is on one line");
            Assert.That(tabs[1].worldBound.Overlaps(tabs[0].worldBound), Is.False);
            Assert.That(Api66Drawn(s, "below").worldBound.yMin, Is.GreaterThanOrEqualTo(tabs[1].worldBound.yMax - 0.6f));
        }

        // ---- a window as wide as what it holds -----------------------------------------------------------------------------------------

        [TestCase("Hello there, world", "Second column of text", true)]
        [TestCase("Words that go on for so long that no window has the room to show all of them on a single line of text, so they take more than one of them, however wide it is",
            "And the same again on the other side: a text that is as long as the first, or a little longer, which has to be on several lines too for all of it to be read", false)]
        public void Api66ColumnsInAWindowWithoutAWidthLoseNothing(string left, string right, bool oneLine)
        {
            using var s = Api66Items("wide", $"{{ 'columns', id = 'k', items = {{ {{ 'section', id = 'l', items = {{ {{ 'text', '{left}', id = 'lt' }}, {{ 'checkbox', 'Show HP', id = 'c', on_change = said('c') }} }} }}, "
                + $"{{ 'section', id = 'r', items = {{ {{ 'text', '{right}', id = 'rt' }} }} }} }} }}", "", "width = 0");
            s.Tick(8);
            foreach (string id in new[] { "lt", "rt", "c" }) Api66IsInside(Api66Drawn(s, id), s.Root(), id);
            foreach (string id in new[] { "lt", "rt" }) Api66WordsFit((Label)Api66Drawn(s, id), id);
            if (oneLine) Assert.That(Api66Drawn(s, "lt").layout.height, Is.LessThan(30f), "there is room for one line");
            Assert.That(Api66Drawn(s, "l").worldBound.xMax, Is.LessThanOrEqualTo(Api66Drawn(s, "r").worldBound.xMin + 0.6f));
            Api66PressAt(s, Api66Part(s, "c", "mod-check"), "the checkbox");
            Assert.That(Api66Log("wide"), Is.EqualTo(new[] { "c(true,c)" }));
        }

        [Test]
        public void Api66ColumnsShareTheWidthThePlayerGaveTheWindow()
        {
            using var s = Api66Items("dragged", "{ 'columns', items = { { 'section', id = 'l', items = { { 'text', 'a' } } }, { 'section', id = 'r', items = { { 'text', 'a much longer text' } } } } }", "",
                "width = 0, resizable = true");
            s.Tick(8);
            Assert.That(s.Views.ResizeWindowForTest(s.Window(), 500, 200), Is.True);
            s.Tick(4);
            Assert.That(Api66Drawn(s, "l").layout.width, Is.EqualTo(Api66Drawn(s, "r").layout.width).Within(1.1f), "as in a window whose mod gave it a width");
        }

        // ---- labels, a fixed number, a chart ---------------------------------------------------------------------------------------------

        // The layout stands on whole screen pixels: a label's column may lose one of them, and with it the label's last letter's room.
        [Test]
        public void Api66TheWidestLabelOfAColumnIsOnOneLine([Values(1f, 0.4f, 0.75f, 1.62f)] float scale)
        {
            string[] words = { "Show HP", "Show MP", "Show names", "Overdrive", "Font size", "Attack first", "Item colour", "World map", "Hide menus", "Sort by HP", "Warn me", "Auto save", "Use items", "Show steps" };
            // each in a section of its own: there it is the widest
            string items = string.Join(", ", words.Select(w => $"{{ 'section', items = {{ {{ 'checkbox', '{w}', id = '{w}' }} }} }}"));
            Write("line66", Api66Lua + "draw({ " + items + " })", Toml("line66", 66));
            using var s = new TypeStage(Load());
            for (int i = 0; i < 6; i++)
            {
                s.Views.TickAnchored(new Snapshot(), hidden: false, battle: false, gameMenu: false, now: 100 + i / 60.0, paused: false);
                s.Panel.LayoutAt(1280, 720, scale);
            }
            var wrapped = new List<string>();
            foreach (var label in s.Views.RootOfForTest(s.Window("line66")).Query<Label>("mod-label").ToList())
            {
                float line = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).y;
                float drawn = label.MeasureTextSize(label.text, label.contentRect.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined).y;
                if (drawn > line * 1.5f || label.layout.height > line * 1.5f) wrapped.Add($"'{label.text}' in {label.contentRect.width:0.##}");
            }
            Assert.That(wrapped, Is.Empty);
        }

        [Test]
        public void Api66ANumberWithOneValueStartsWhereTheOtherControlsDo()
        {
            using var s = Api66Items("flush", "{ 'checkbox', 'Show', id = 'c' }, { 'number', 'Owned', id = 'n', value = 1, min = 1, max = 1 }, { 'number', 'Size', id = 'm', value = 1 }");
            Api66Frames(s, 4);
            float x = Api66Part(s, "c", "mod-check-box").worldBound.xMin;
            Assert.That(Api66Part(s, "n", "mod-number-value").worldBound.xMin, Is.EqualTo(x).Within(0.6f));
            Assert.That(Api66Part(s, "m", "mod-number-minus").worldBound.xMin, Is.EqualTo(x).Within(0.6f));
        }

        [Test]
        public void Api66AChartsWordsAreInsideTheirBoxInBothLooks() => Api66InBothLooks(look =>
        {
            string id = look.IsClassic ? "chartc" : "chart";
            using var s = Api66Items(id, @"{ 'flow', { width = 360, path = { 's', 'a', 'long' }, nodes = {
                { id = 's', label = 'Turn' }, { id = 'a', label = 'Attack the weakest' }, { id = 'b', label = 'Attack the weakest' }, { id = 'm', label = 'MMMMMMMM WWWW' },
                { id = 'long', label = 'Cure whoever has the least HP left before the next fiend acts' }, { id = 'thin', label = 'Use a Potion', w = 60 } },
                edges = { { from = 's', to = 'a' }, { from = 's', to = 'b' }, { from = 'a', to = 'long' }, { from = 'b', to = 'm' }, { from = 'long', to = 'thin' } } }, id = 'f' }");
            s.Tick(6);
            var boxes = new[] { "s", "a", "b", "m", "long", "thin" }.ToDictionary(n => n, n => (Button)s.Root().Q("flow-node-" + n));
            foreach (var box in boxes.Values) Api66WordsFit(box, (look.IsClassic ? "Classic " : "Remastered ") + box.name);
            Assert.That(boxes["s"].layout.height, Is.EqualTo(26f).Within(0.6f), "one line needs no more than it did");
            foreach (var (over, under) in new[] { ("s", "a"), ("s", "b"), ("a", "long"), ("b", "m"), ("long", "thin") })
                Assert.That(boxes[under].worldBound.yMin, Is.GreaterThan(boxes[over].worldBound.yMax + 10f), over + " over " + under + ": the rows make room");
            var canvas = s.Root().Q("mod-flow");
            foreach (var box in boxes.Values) Api66IsInside(box, canvas, "the chart is as tall as its boxes");
        });

        [Test]
        public void Api66AChartsBoxIsAsTallAsItsModSaysAndAnOlderOneAsItWas()
        {
            const string flow = "{ 'flow', { width = 300, nodes = { { id = 'own', label = 'Attack the weakest', h = 30 }, { id = 'none', label = 'Attack the weakest' } } }, id = 'f' }";
            using (var s = Api66Items("own66", flow)) Assert.That(Api66Item(s, "f").Flow.Node("own").H, Is.EqualTo(30));
            using (var s = Api66Items("own65", flow, api: 65)) Assert.That((Api66Item(s, "f").Flow.Node("own").H, Api66Item(s, "f").Flow.Node("none").H), Is.EqualTo((30, 26)));
        }

        // ---- fix round 2: every width, and a scrollbar that comes and goes ----------------------------------------------------------------

        /// <summary>Where all that shows in a window stands, from <paramref name="corner"/>.</summary>
        private static string Api66Places(VisualElement root, Vector2 corner = default)
        {
            var b = new StringBuilder();
            void Walk(VisualElement e)
            {
                if (e.resolvedStyle.display == DisplayStyle.None) return;
                b.Append($"{e.worldBound.x - corner.x:0.#},{e.worldBound.y - corner.y:0.#},{e.worldBound.width:0.#},{e.worldBound.height:0.#};");
                for (int i = 0; i < e.hierarchy.childCount; i++) Walk(e.hierarchy[i]);
            }
            Walk(root);
            return b.ToString();
        }

        /// <summary>Null when nothing in the window moves from one frame to the next, else the heights it goes through.</summary>
        private static string Api66Restless(B610Stage s, int settle = 10, int watch = 6)
        {
            Api66Frames(s, settle);
            var places = new HashSet<string>();
            var heights = new List<string>();
            for (int i = 0; i < watch; i++)
            {
                Api66Frames(s, 1);
                places.Add(Api66Places(s.Root()));
                heights.Add($"{s.Root().layout.height:0.#}");
            }
            return places.Count == 1 ? null : $"{places.Count} layouts in {watch} frames, heights {string.Join(" ", heights)}";
        }

        /// <summary>One window after another, each opened new (an open one drawn again keeps styles that hide a fault), <c>n</c> counting
        /// from 0: what is wrong with any of them.</summary>
        private void Api66EachTime(string id, int times, string items, string window, Func<B610Stage, int, string> fault)
        {
            using var s = Api66Items(id, "{ 'text', 'start' }", "n = -1\naction('next', function() n = n + 1; ffxu.ui.close('w'); draw({ " + items + " }, { " + window + " }) end)");
            var bad = new List<string>();
            for (int n = 0; n < times; n++)
            {
                s.Run("next");
                if (fault(s, n) is { } why) bad.Add(why);
            }
            Assert.That(bad.Count, Is.Zero, $"{bad.Count} of {times}:\n" + string.Join("\n", bad.Take(12)));
        }

        /// <summary>A control of each kind, and the part of it that goes first when there is no room.</summary>
        private static (string Items, string Last) Api66Control(string kind, string label) => kind switch
        {
            "checkbox" => ($"{{ 'checkbox', '{label}', id = 'n' }}", "mod-check-box"),
            "choice" => ($"{{ 'choice', '{label}', id = 'n', options = {{ 'a', 'b' }}, value = 'a' }}", "mod-choice-next"),
            "text_input" => ($"{{ 'text_input', '{label}', id = 'n' }}", "mod-text-input"),
            _ => ($"{{ 'number', '{label}', id = 'n', value = 100, min = 50, max = 200, step = 5, slider = {(kind == "slider" ? "true" : "false")}, format = '%d%%' }}", "mod-number-plus"),
        };

        /// <summary>What is wrong with a control's parts: past <paramref name="within"/>, one over another, not the one a press at its middle goes to.</summary>
        private static string Api66Faults(B610Stage s, string id, VisualElement within)
        {
            var root = Api66Drawn(s, id);
            var parts = root.Query<VisualElement>().ToList().Where(e => (Api66PartNames.Contains(e.name) || e is TextField) && Api66Seen(e)).ToList();
            Rect box = within.worldBound;
            foreach (var p in parts)
            {
                Rect at = p.worldBound;
                if (at.xMin < box.xMin - 0.6f || at.xMax > box.xMax + 0.6f || at.yMax > s.Root().worldBound.yMax + 0.6f) return $"{Api66Place(p)} is not in {Api66Place(within)}";
                foreach (var other in parts)
                {
                    Rect o = other.worldBound;
                    if (other != p && Mathf.Min(at.xMax, o.xMax) - Mathf.Max(at.xMin, o.xMin) > 0.6f && Mathf.Min(at.yMax, o.yMax) - Mathf.Max(at.yMin, o.yMin) > 0.6f)
                        return $"{Api66Place(p)} is over {Api66Place(other)}";
                }
                if (!(p is Button)) continue;
                var hit = s.Panel.Root.panel.Pick(at.center);
                if (hit == null || hit != p && !p.Contains(hit)) return $"a press on {Api66Place(p)} goes to {(hit == null ? "nothing" : Api66Place(hit))}";
            }
            return parts.Count == 0 ? "nothing of it shows" : null;
        }

        private static readonly HashSet<string> Api66PartNames = new HashSet<string>
        {
            "mod-label", "mod-check-box", "mod-choice-prev", "mod-choice-box", "mod-choice-next",
            "mod-number-minus", "mod-number-track", "mod-number-value", "mod-number-plus",
        };

        // Review 2, N1: the scrollbar's room decided how the controls stand, and that decided whether there is a scrollbar.
        private static string Api66InAScrollingColumn(string what, string cap) => "{ 'columns', items = { { 'section', 'Left', id = 'l', max_height = " + cap + ", items = many("
            + (what == "choice" ? "3, function(i) return { 'choice', 'Side', id = 'n' .. i, value = 'a', options = { 'a', 'b' } } end"
                : what == "slider" ? "4, function(i) return { 'number', 'Size', id = 'n' .. i, value = 1, min = 0, max = 9, slider = true } end"
                : "6, function(i) return { 'line', items = { { 'number', 'N', id = 'n' .. i, value = 1, min = 0, max = 9, slider = true } } } end")
            + ") }, { 'section', 'Right', id = 'r', items = { { 'text', 'x' } } } } }";

        [TestCase("choice", 320, 120), TestCase("line", 380, 240)]
        public void Api66ASectionWithAMaxHeightDoesNotGoBetweenTwoHeights(string what, int width, int cap)
        {
            using var s = Api66Items("still", Api66InAScrollingColumn(what, cap.ToString()), "", "width = " + width);
            Assert.That(Api66Restless(s, 14, 12), Is.Null);
        }

        [Test]
        public void Api66NoWidthOrMaxHeightMakesASectionFlicker([Values("choice", "line", "slider")] string what)
        {
            const int widths = 29;
            int[] caps = { 100, 120, 140, 200, 260 };
            Api66EachTime("sweep", widths * caps.Length, Api66InAScrollingColumn(what, "({ " + string.Join(", ", caps) + $" }})[math.floor(n / {widths}) + 1]"), $"width = 280 + 5 * (n % {widths})",
                (s, n) => Api66Restless(s, 8, 4) is { } r ? $"{280 + 5 * (n % widths)} wide, max_height {caps[n / widths]}: {r}" : null);
        }

        // Review 2, N2: in a line a number did not give up width, so its + went out of the window or under the next column.
        [Test]
        public void Api66AControlInALineOrAColumnStaysInsideAtEveryWidth([Values("slider", "number", "choice", "checkbox", "text_input")] string kind,
            [Values("", "N", "Size of the labels over fiends")] string label, [Values("a line", "a line in a column", "a column")] string where)
        {
            bool column = where != "a line";
            string line = where == "a column" ? Api66Control(kind, label).Items : "{ 'line', items = { " + Api66Control(kind, label).Items + ", { 'button', 'Reset', id = 'z' } } }";
            string items = column ? "{ 'columns', items = { { 'section', 'L', id = 'l', items = { " + line + " } }, { 'section', 'R', id = 'r', items = { { 'button', 'Beside', id = 'b' } } } } }" : line;
            Api66EachTime("inline", 43, items, "width = 190 + 5 * n", (s, n) =>
            {
                Api66Frames(s, 6);
                return Api66Faults(s, "n", column ? Api66Drawn(s, "l") : s.Root()) is { } why ? $"{190 + 5 * n} wide: {why}" : null;
            });
        }

        // Review 2, N3: the wrap went round the old body, which the swap then took out of it.
        [TestCase("height = 190", 66), TestCase("max_height = 190", 66), TestCase("width = 300", 66), TestCase("max_height = 190", 65), TestCase("width = 300", 65)]
        public void Api66AWindowThatIsNoLongerResizableIsAsOneThatNeverWas(string size, int api)
        {
            string items = "{ 'list', many(12, function(i) return 'row ' .. i end) }, " + string.Join(", ", Enumerable.Range(1, 12).Select(i => $"{{ 'text', 'line {i}' }}")) + ", { 'button', 'After' }";
            using var fresh = Api66Items("never", items, "", size, api);
            using var s = Api66Items("once", items, "action('on', function() draw({ " + items + " }, { " + size + ", height = 260, resizable = true }) end)", size, api);
            for (int turn = 0; turn < 2; turn++)
            {
                s.Run("on");
                Api66Frames(s, 6);
                Assert.That(s.Root().Query<ScrollView>("mod-body-scroll").ToList().Count, Is.EqualTo(1), "resizable");
                s.Run("draw");
                Api66Frames(s, 6);
                Api66Frames(fresh, 6);
                // (from its corner: the windows of two mods stand a step apart)
                Assert.That(Api66Places(s.Root(), s.Root().worldBound.position), Is.EqualTo(Api66Places(fresh.Root(), fresh.Root().worldBound.position)),
                    $"{s.Root().layout.height:0.#} high, not {fresh.Root().layout.height:0.#}");
                var last = s.Item(s.Window().Count - 1);
                Api66BringIntoView(s, last);
                Api66IsInside(last, s.Root(), "the last item can be brought into view");
                last.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(s.Item(0));
            }
        }

        // Review 2, N4: the value was squeezed below its words, which were then drawn over the buttons beside it.
        [Test]
        public void Api66ANumbersValueIsNeverOverItsButtons([Values(2, 3)] int columns, [Values("slider", "number", "fixed")] string kind)
        {
            // the words themselves have no room below these
            int from = columns == 2 ? 160 : 220;
            string number = kind == "fixed" ? "value = 100, min = 100, max = 100" : "value = 100, min = 50, max = 200, slider = " + (kind == "slider" ? "true" : "false");
            Api66EachTime("value", (480 - from) / 10 + 1, $"{{ 'columns', items = many({columns}, function(i) return {{ 'section', 'S', id = 's' .. i, items = {{ {{ 'number', 'Size', id = 'n' .. i, {number}, format = '%d%%' }} }} }} end) }}",
                $"width = {from} + 10 * n", (s, n) =>
                {
                    Api66Frames(s, 8);
                    for (int i = 1; i <= columns; i++)
                    {
                        if (Api66Faults(s, "n" + i, Api66Drawn(s, "s" + i)) is { } why) return $"{from + 10 * n} wide, number {i}: {why}";
                        var value = (TextElement)Api66Part(s, "n" + i, "mod-number-value");
                        float need = value.MeasureTextSize(value.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                        if (need > value.contentRect.width + 0.6f) return $"{from + 10 * n} wide, number {i}: '{value.text}' needs {need:0.#} and has {value.contentRect.width:0.#}";
                    }
                    return null;
                });
        }

        // Review 2, N6: nothing said how wide the label of a window as wide as what it holds may be.
        [Test]
        public void Api66ALongLabelLeavesItsControlInAWindowWithoutAWidth([Values("checkbox", "slider", "choice", "text_input")] string kind,
            [Values("the window", "a section", "a section that scrolls", "a line", "columns", "a blitz card")] string where)
        {
            string label = string.Join(" ", Enumerable.Repeat("words", 34)).Substring(0, 200);
            var (control, last) = Api66Control(kind, label);
            string items = where switch
            {
                "a section" => "{ 'section', 'Head', id = 's', items = { " + control + " } }",
                "a section that scrolls" => "{ 'section', 'Head', id = 's', max_height = 60, items = { " + control + ", { 'text', 'a' }, { 'text', 'b' }, { 'text', 'c' } } }",
                "a line" => "{ 'line', items = { " + control + ", { 'button', 'Reset', id = 'z' } } }",
                "columns" => "{ 'columns', items = { { 'section', 'L', id = 'l', items = { " + control + " } }, { 'section', 'R', id = 'r', items = { { 'button', 'Beside', id = 'b' } } } } }",
                _ => control,
            };
            using var s = Api66Items("long", items, "", "width = 0" + (where == "a blitz card" ? ", style = 'blitz'" : ""));
            Assert.That(Api66Restless(s), Is.Null);
            var part = Api66Part(s, "n", last);
            if (kind == "text_input") part = part.Q<TextField>(); // (its place may be narrower than it)
            Rect at = part.worldBound, root = s.Root().worldBound;
            Assert.That(at.width > 8f && at.xMin >= root.xMin && at.xMax <= root.xMax, Is.True, $"{Api66Place(part)} in {Api66Place(s.Root())}, label {Api66Place(Api66Part(s, "n", "mod-label"))}");
            Assert.That(root.xMax, Is.LessThanOrEqualTo(1280f));
            Api66WordsFit((Label)Api66Part(s, "n", "mod-label"), "the label");
            if (where != "a section that scrolls") Api66IsInside(Api66Drawn(s, "n"), s.Root(), "and all of it is in the window's height");
        }

        // ---- fix round 3: what comes after something else in its line, and what was folded -----------------------------------------------

        private const string Api66Words42 = "{ 'text', 'The name your friends see over your figure' }";

        private static string Api66InTheLeftColumn(string items) =>
            "{ 'columns', items = { { 'section', 'L', id = 'l', items = { " + items + " } }, { 'section', 'R', id = 'r', items = { { 'button', 'Beside', id = 'b' } } } } }";

        // Review 3, P1: the line squeezed such a field, to nothing at many widths, where it should have gone to a row of its own.
        [Test]
        public void Api66AFieldAfterSomethingElseInItsLineCanBePressedAtEveryWidth([Values("number", "slider", "choice", "text")] string first,
            [Values("", "Name")] string label, [Values(false, true)] bool column)
        {
            string line = "{ 'line', items = { " + (first == "text" ? Api66Words42 : Api66Control(first, "Size").Items.Replace("id = 'n'", "id = 'm'")) + ", " + Api66Control("text_input", label).Items + " } }";
            int from = column ? 320 : 200;
            Api66EachTime("after", 101, column ? Api66InTheLeftColumn(line) : line, $"width = {from} + 4 * n", (s, n) =>
            {
                Api66Frames(s, 8);
                var field = Api66Drawn(s, "n").Q<TextField>();
                Rect at = field.worldBound, within = (column ? Api66Drawn(s, "l") : s.Root()).worldBound;
                var hit = s.Panel.Root.panel.Pick(at.center);
                bool pressed = hit != null && (hit == field || field.Contains(hit)), inside = at.xMin >= within.xMin - 0.6f && at.xMax <= within.xMax + 0.6f;
                return at.width >= 40f && inside && pressed ? null
                    : $"{from + 4 * n} wide: the field is {at.width:0.#} wide{(inside ? "" : ", past its place")}{(pressed ? "" : ", a press on it is lost")}";
            });
        }

        // The least width it has there is that line's: the same item drawn elsewhere has the room of that place.
        [Test]
        public void Api66AFieldThatLeavesItsLineTakesNoWidthAlong()
        {
            string field = Api66Control("text_input", "Name").Items;
            using var s = Api66Items("leaves", "{ 'line', items = { { 'button', 'Go' }, " + field + " } }", "action('out', function() draw({ " + Api66InTheLeftColumn(field) + " }, { width = 300 }) end)");
            Api66Frames(s, 8);
            var drawn = Api66Drawn(s, "n");
            s.Run("out");
            Api66Frames(s, 8);
            Assert.That(Api66Drawn(s, "n"), Is.SameAs(drawn), "it is the same field, with what was typed");
            Assert.That(Api66Faults(s, "n", Api66Drawn(s, "l")), Is.Null);
        }

        // Review 3, P2: the gap before it was not taken off the room it has.
        [Test]
        public void Api66ANumberThatIsNotTheFirstOfItsLineStaysInIt([Values("slider", "number")] string kind, [Values(false, true)] bool column)
        {
            string line = "{ 'line', id = 'k', items = { { 'button', 'Go' }, " + Api66Control(kind, "N").Items + " } }";
            int from = column ? 220 : 120;
            Api66EachTime("second", 140, column ? Api66InTheLeftColumn(line) : line, $"width = {from} + 2 * n", (s, n) =>
            {
                Api66Frames(s, 6);
                return Api66Faults(s, "n", Api66Drawn(s, "k")) is { } why ? $"{from + 2 * n} wide: {why}" : null;
            });
        }

        // Review 3, P3: a folded section has no width to fit a label to, and only numbers and choices were fitted once it was open.
        [Test]
        public void Api66ASectionThePlayerOpensIsAsOneThatWasOpen([Values("checkbox", "text_input")] string kind, [Values(false, true)] bool line, [Values(260, 300, 400)] int width)
        {
            string control = Api66Control(kind, line ? "Name" : "Show the names of all fiends over their heads").Items;
            string items = "items = { " + (line ? "{ 'line', items = { " + Api66Words42 + ", " + control + " } }" : control) + " } }";
            using var open = Api66Items("open", "{ 'section', 'Head', id = 's', " + items, "", "width = " + width);
            using var s = Api66Items("folded", "{ 'section', 'Head', id = 's', collapsed = true, " + items, "", "width = " + width);
            Api66Frames(open, 10);
            Api66Frames(s, 8);
            s.Host.ToggleSection(s.Window(), Api66At(s, "s"));
            Api66Frames(s, 10);
            Assert.That(Api66Faults(s, "n", s.Root()), Is.Null);
            Assert.That(Api66Places(s.Root(), s.Root().worldBound.position), Is.EqualTo(Api66Places(open.Root(), open.Root().worldBound.position)));
        }

        // ---- a table's cells ----------------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66ACellPastTheTablesColumnsIsToldOnce()
        {
            using var s = Api66Items("cells", "{ 'table', { 'A', 'B' }, { { 1, 2, 3 }, { 1, 2, 3, 4 } }, id = 't' }, { 'table', { 'A' }, { { 1 } }, id = 'u' }", @"
                action('rows', function() answer('rows', ffxu.ui.set('w', 'u', { { 1, 2 } })) end)");
            s.Run("draw");
            Assert.That(Api66Log("cells"), Is.EqualTo(new[] { "window 'w', item 't' (#1), row 1: has 3 cells, and only the first 2 are read" }));
            s.Run("rows");
            Assert.That(Api66Log("cells").Skip(1), Is.EqualTo(new[] { "window 'w', item 'u' (#2), row 1: has 2 cells, and only the first is read", "rows true nil" }));
        }

        [Test]
        public void Api66CellsAreCountedAgainstTheColumnsGivenWithThem()
        {
            using var s = Api66Items("cells2", "{ 'table', { 'A', 'B' }, { { 1, 2 } }, id = 't' }", @"
                action('both', function() answer('both', ffxu.ui.set('w', 't', { rows = { { 1, 2, 3 } }, columns = { 'A', 'B', 'C' } })) end)");
            s.Run("both");
            Assert.That(Api66Log("cells2"), Is.EqualTo(new[] { "both true nil" }));
            Assert.That(Api66Item(s, "t").Table[0].Cells.Count, Is.EqualTo(3));
        }
    }
}
