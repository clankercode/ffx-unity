// FFXU (lane ui-api66-wire): mod API 66: a window's spec checked whole, the ask rule, ui.set, the stamp, the new kinds and both
// looks, each on the real Lua and a laid-out panel. The keyboard and the pad are in ModdingApi66ControlsTests.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string Api66Lua = @"
            function said(what) return function(...)
              local out = {}
              for i = 1, select('#', ...) do out[i] = tostring((select(i, ...))) end
              ffxu.log(what .. '(' .. table.concat(out, ',') .. ')')
            end end
            function answer(what, ok, why) ffxu.log(what .. ' ' .. tostring(ok) .. ' ' .. tostring(why)) end
            function many(n, make) local out = {} for i = 1, n do out[i] = make(i) end return out end
            function draw(items, more)
              local spec = { title = 'W', show = 'always', width = 400, items = items }
              for k, v in pairs(more or {}) do spec[k] = v end
              return ffxu.ui.window('w', spec)
            end
            function action(name, fn) ffxu.menu.action(name, name, fn) end
            ";

        /// <summary>A mod at API 66 whose window 'w' holds <paramref name="items"/>; its action "draw" draws the same spec again.</summary>
        private B610Stage Api66Items(string id, string items, string more = "", string window = "", int api = 66) =>
            B610(id, Api66Lua + "function again() return draw({ " + items + " }, { " + window + " }) end\nagain()\naction('draw', function() again() end)\n" + more, api);

        private static int Api66At(B610Stage s, string id)
        {
            var w = s.Window();
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            throw new AssertionException("no item '" + id + "'");
        }

        private static ModItem Api66Item(B610Stage s, string id) => s.Window().Items[Api66At(s, id)];
        private static VisualElement Api66Drawn(B610Stage s, string id) => s.Item(Api66At(s, id));

        /// <summary>A named part of an item as it is drawn.</summary>
        private static VisualElement Api66Part(B610Stage s, string id, string name)
        {
            var e = Api66Drawn(s, id);
            return (e.name == name ? e : e.Q(name)) ?? throw new AssertionException("no " + name + " in\n" + B610Look(e));
        }

        private static string Api66Text(VisualElement e) => (e as TextElement ?? e.Q<TextElement>()).text;
        private static bool Api66Seen(VisualElement e)
        {
            for (var at = e; at != null; at = at.parent) if (at.resolvedStyle.display == DisplayStyle.None || at.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        private static void Api66Pointer(VisualElement on, EventType type, Vector2? at = null)
        {
            var e = new Event { type = type, button = 0, clickCount = 1, mousePosition = at ?? on.worldBound.center };
            if (type == EventType.MouseDown) { using var d = PointerDownEvent.GetPooled(e); d.target = on; on.SendEvent(d); }
            else if (type == EventType.MouseUp) { using var u = PointerUpEvent.GetPooled(e); u.target = on; on.SendEvent(u); }
            else { using var m = PointerMoveEvent.GetPooled(e); m.target = on; on.SendEvent(m); }
        }

        /// <summary>Both of the view's passes, as the runtime calls them, and layout.</summary>
        private static void Api66Frames(B610Stage s, int frames = 3)
        {
            for (int i = 0; i < frames; i++)
            {
                s.Tick(1);
                s.Views.TickFollow(new Snapshot(), hidden: false, battle: false, gameMenu: false, hudView: null);
                s.Panel.Layout();
            }
        }

        /// <summary>The mouse button down and up again on an element, and the frames after it.</summary>
        private static void Api66Click(B610Stage s, VisualElement on)
        {
            Api66Pointer(on, EventType.MouseDown);
            Api66Frames(s, 1);
            Api66Pointer(on, EventType.MouseUp);
            Api66Frames(s);
        }

        private string[] Api66Log(string mod) => OwnLogs(_services, mod).ToArray();

        private static void Api66InBothLooks(Action<ModUiLook> check)
        {
            try
            {
                foreach (bool classic in new[] { false, true })
                {
                    LiveLook.ResetForTest(classic: classic, pinned: false);
                    check(ModUiTheme.For(classic));
                }
            }
            finally { LiveLook.ForgetForTest(); }
        }

        private static void Api66IsColour(Color drawn, Color wanted, string what) => Assert.That((Color32)drawn, Is.EqualTo((Color32)wanted), what);

        // ---- the spec is checked whole ---------------------------------------------------------------------------------------

        [Test]
        public void Api66ABadSpecChangesNothingOnTheScreenAndNamesTheField()
        {
            using var s = Api66Items("whole", "{ 'text', 'before', id = 't' }, { 'row', 'L', 'V' }", @"
                action('bad', function()
                  answer('bad', pcall(ffxu.ui.window, 'w', { title = 'Other', width = 200, items = { { 'text', 'after', id = 't' }, { 'row', 'L', 'V', bold = 'yes' } } }))
                  answer('new', pcall(ffxu.ui.window, 'second', { title = 'S', items = { { 'nothing' } } }))
                end)");
            string before = B610Look(s.Root());
            s.Run("bad");
            Assert.That(B610Look(s.Root()), Is.EqualTo(before));
            Assert.That((s.Window().Title, s.Window().Items[0].Text), Is.EqualTo(("W", "before")));
            Assert.That(s.Mod.OpenWindows.Count(), Is.EqualTo(1), "a new window with a bad spec is not opened");
            var said = Api66Log("whole");
            Assert.That(said[0], Does.Contain("window 'w', item #2: 'bold' must be true or false"));
            Assert.That(said[1], Does.Contain("window 'second', item #1: there is no kind 'nothing'"));
        }

        [Test]
        public void Api66AnUnknownFieldIsToldOnce()
        {
            using var s = Api66Items("unknown", "{ 'row', 'HP', '1', id = 'hp', colour = 'red' }");
            s.Run("draw");
            s.Run("draw");
            Assert.That(Api66Log("unknown"), Is.EqualTo(new[] { "window 'w', item 'hp' (#1): unknown field 'colour'" }));
        }

        [Test]
        public void Api66APictureThatCannotBeDrawnIsRefusedAndAGoodOneIsDrawn()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "pics"));
            var picture = new Texture2D(8, 8);
            File.WriteAllBytes(Path.Combine(_dir, "pics", "a.png"), picture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(picture);
            File.WriteAllText(Path.Combine(_dir, "pics", "text.png"), "not a picture, and longer than its header");
            using var s = Api66Items("pics", "{ 'image', 'a.png', id = 'i' }", @"
                for _, file in ipairs({ 'text.png', 'gone.png', '../x.png' }) do
                  answer(file, pcall(ffxu.ui.window, 'x', { items = { { 'image', file } } }))
                end");
            Assert.That(((Image)s.Item(0)).image, Is.Not.Null);
            var said = Api66Log("pics");
            Assert.That(said.Length, Is.EqualTo(3));
            foreach (string line in said) Assert.That(line, Does.Contain("window 'x', item #1: "));
            Assert.That(said[0], Does.Contain("text.png is not a valid PNG"));
            Assert.That(said[1], Does.Contain("gone.png is missing"));
            Assert.That(said[2], Does.Contain("not a .png file inside the mod's folder"));
        }

        [TestCase("{ 'list', many(76, function(i) return 'r' .. i end), id = 'x' }", "12 more rows are not shown")]
        [TestCase("{ 'cards', many(130, function(i) return { title = 'c' .. i } end), id = 'x' }", "2 more cards are not shown")]
        [TestCase("{ 'table', { 'H' }, many(65, function(i) return { i } end), id = 'x' }", "1 more row is not shown")]
        [TestCase("{ 'tabs', many(15, function(i) return { id = 't' .. i, label = 'T' } end), id = 'x' }", "+3")]
        [TestCase("{ 'choice', 'C', options = many(66, function(i) return 'o' .. i end), id = 'x' }", "2 more options are not shown")]
        public void Api66RowsPastTheCapAreCountedInTheLastLine(string item, string line)
        {
            using var s = Api66Items("more", item);
            if (item.Contains("'choice'")) Api66Click(s, Api66Part(s, "x", "mod-choice-box"));
            Assert.That(Api66Drawn(s, "x").Query<TextElement>().ToList().Last(t => Api66Seen(t)).text, Does.StartWith(line));
            Assert.That(Api66Log("more").Single(), Does.Contain("are read"), "and the log says so once");
        }

        // ---- what holds items ----------------------------------------------------------------------------------------------------

        [Test]
        public void Api66ColumnsHoldSectionsASectionItemsAndALineSingleItemsSideBySide()
        {
            using var s = Api66Items("holds", @"
                { 'columns', id = 'cols', items = {
                  { 'section', width = 120, id = 'left', items = { { 'text', 'one', id = 'one' }, { 'text', 'two', id = 'two' } } },
                  { 'section', grow = 1, id = 'right', items = { { 'line', align = 'right', id = 'line', items = {
                    { 'button', 'A', id = 'a' }, { 'button', 'B', id = 'b' } } } } } } },
                { 'text', 'last', id = 'last' }");
            Assert.That(s.Window().Items.Take(s.Window().Count).Select(i => i.Id), Is.EqualTo(new[] { "cols", "left", "one", "two", "right", "line", "a", "b", "last" }),
                "one flat list, what holds before what is held");
            Rect Box(string id) => Api66Drawn(s, id).worldBound;
            Assert.That(Api66Drawn(s, "cols").Contains(Api66Drawn(s, "b")), Is.True);
            Assert.That(Box("left").width, Is.EqualTo(120f).Within(0.6f));
            Assert.That(Box("right").xMin, Is.GreaterThanOrEqualTo(Box("left").xMax), "beside it");
            Assert.That(Box("right").yMin, Is.EqualTo(Box("left").yMin).Within(0.6f));
            Assert.That(Box("right").width, Is.GreaterThan(200f), "and it takes the rest");
            Assert.That(Box("two").yMin, Is.GreaterThanOrEqualTo(Box("one").yMax), "one under the other in a section");
            Assert.That(Box("b").xMin, Is.GreaterThan(Box("a").xMax), "side by side in a line");
            Assert.That(Box("b").yMin, Is.EqualTo(Box("a").yMin).Within(0.6f));
            Assert.That(Box("b").xMax, Is.EqualTo(Box("right").xMax).Within(1f), "at the right");
            Assert.That(Box("last").yMin, Is.GreaterThanOrEqualTo(Box("cols").yMax));
        }

        [TestCase("left"), TestCase("center"), TestCase("right")]
        public void Api66ALineAlignsWhatItHolds(string align)
        {
            using var s = Api66Items("align", "{ 'line', align = '" + align + "', id = 'l', items = { { 'button', 'Go', id = 'b' } } }");
            Rect line = Api66Drawn(s, "l").worldBound, b = Api66Drawn(s, "b").worldBound;
            float left = b.xMin - line.xMin, right = line.xMax - b.xMax;
            Assert.That(b.width, Is.LessThan(200f), "a button in a line is as wide as its words");
            if (align == "left") Assert.That(left, Is.LessThan(1f));
            else if (align == "right") Assert.That(right, Is.LessThan(1f));
            else Assert.That(left, Is.EqualTo(right).Within(1.5f));
        }

        [Test]
        public void Api66ItemsThatMoveKeepWhatTheyShow()
        {
            using var s = Api66Items("move", @"
                { 'section', 'S', id = 's', max_height = 80, items = many(20, function(i) return { 'text', 'line ' .. i } end) }", @"
                action('above', function() draw({ { 'text', 'new' }, { 'row', 'and', 'this' },
                  { 'section', 'S', id = 's', max_height = 80, items = many(21, function(i) return { 'text', 'line ' .. i } end) } }) end)");
            var scroll = Api66Drawn(s, "s").Q<ScrollView>();
            scroll.scrollOffset = new Vector2(0, 40);
            Api66Frames(s);
            s.Run("above");
            Api66Frames(s);
            Assert.That(Api66Drawn(s, "s").Q<ScrollView>(), Is.SameAs(scroll), "found again by its id");
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(40f).Within(0.5f));
            Assert.That(scroll.contentContainer.childCount, Is.EqualTo(21));
        }

        [Test]
        public void Api66DisabledOnWhatHoldsCoversWhatItHolds()
        {
            using var s = Api66Items("busy", @"
                { 'section', 'S', id = 's', disabled = true, on_toggle = said('toggle'), items = {
                  { 'checkbox', 'C', id = 'c', on_change = said('check') },
                  { 'line', items = { { 'button', 'B', id = 'b', on_click = said('click') } } },
                  { 'list', { 'r' }, id = 'l', on_select = said('list') } } }", @"
                action('on', function() answer('on', ffxu.ui.set('w', 's', { disabled = false })) end)
                action('off', function() answer('off', ffxu.ui.set('w', 's', { disabled = true })) end)");
            void ClickAll()
            {
                Api66Click(s, Api66Part(s, "c", "mod-check"));
                Api66Click(s, Api66Drawn(s, "b"));
                Api66Click(s, ((ScrollView)Api66Drawn(s, "l")).contentContainer[0]);
            }
            var look = ModUiTheme.Current;
            ClickAll();
            Api66Click(s, Api66Part(s, "s", "mod-section-head"));
            Assert.That(Api66Log("busy"), Is.Empty);
            Assert.That(Api66Item(s, "s").Collapsed, Is.False, "nor does it fold");
            Api66IsColour(Api66Drawn(s, "b").resolvedStyle.color, look[ModUiColor.DisabledText], "a button in it is dim");
            s.Run("on");
            Api66IsColour(Api66Drawn(s, "b").resolvedStyle.color, look[ModUiColor.Text], "and now it is not");
            ClickAll();
            Assert.That(Api66Log("busy"), Is.EqualTo(new[] { "on true nil", "check(true,c)", "click(b)", "list(1,nil,l)" }));
            s.Run("off");
            ClickAll();
            Assert.That(Api66Log("busy").Length, Is.EqualTo(5));
        }

        // ---- the new kinds, with the mouse -----------------------------------------------------------------------------------------

        [Test]
        public void Api66ACheckboxIsTickedByAPressOnItsRowInBothLooks() => Api66InBothLooks(look =>
        {
            string id = look.IsClassic ? "tickc" : "tick";
            using var s = Api66Items(id, "{ 'checkbox', 'Show HP', id = 'hp', value = true, on_change = said('hp') }");
            VisualElement Mark() => Api66Part(s, "hp", "mod-check-mark");
            Assert.That(Api66Text(Api66Part(s, "hp", "mod-label")), Is.EqualTo("Show HP"));
            Assert.That(Api66Seen(Mark()), Is.True);
            Api66IsColour(Mark().resolvedStyle.backgroundColor, look[ModUiColor.Gold], "the mark");
            Api66IsColour(Api66Part(s, "hp", "mod-check-box").resolvedStyle.backgroundColor, look[ModUiColor.Control], "its box");
            Api66Click(s, Api66Part(s, "hp", "mod-check"));
            Assert.That(Api66Seen(Mark()), Is.False);
            Api66Click(s, Api66Part(s, "hp", "mod-check"));
            Assert.That(Api66Seen(Mark()), Is.True);
            Assert.That(Api66Log(id), Is.EqualTo(new[] { "hp(false,hp)", "hp(true,hp)" }));
        });

        private const string Api66Choice = "{ 'choice', 'Side', id = 'side', value = 'left', on_change = said('side'), "
            + "options = { { id = 'left', label = 'Left' }, 'middle', { id = 'off', label = 'Off', disabled = true }, { id = 'right', label = 'Right' } } }";

        [Test]
        public void Api66AChoiceOpensInPlaceUnderItsRowAndAnOptionIsPicked()
        {
            using var s = Api66Items("choice", Api66Choice + ", { 'text', 'below', id = 'below' }");
            string Shown() => Api66Text(Api66Part(s, "side", "mod-choice-box"));
            var list = Api66Part(s, "side", "mod-choice-list");
            float below = Api66Drawn(s, "below").worldBound.yMin;
            Assert.That((Shown(), Api66Seen(list)), Is.EqualTo(("Left", false)));
            Api66Click(s, Api66Part(s, "side", "mod-choice-box"));
            Assert.That(Api66Seen(list), Is.True);
            Assert.That(list.worldBound.yMin, Is.GreaterThanOrEqualTo(Api66Part(s, "side", "mod-choice-box").worldBound.yMax));
            Assert.That(Api66Drawn(s, "below").worldBound.yMin, Is.GreaterThan(below + 60f), "it makes its room: no popup over the rest");
            var options = list.Query("mod-option").ToList();
            Assert.That(options.Select(Api66Text), Is.EqualTo(new[] { "Left", "middle", "Off", "Right" }));
            Api66IsColour(options[0].resolvedStyle.backgroundColor, ModUiTheme.Current[ModUiColor.Selected], "the one picked stands out");
            Assert.That(options[1].resolvedStyle.backgroundColor.a, Is.Zero);
            Api66Click(s, options[2]);
            Assert.That((Shown(), Api66Seen(list)), Is.EqualTo(("Left", true)), "a disabled option is no press");
            Api66Click(s, options[1]);
            Assert.That((Shown(), Api66Seen(list)), Is.EqualTo(("middle", false)), "picked, and shut");
            Api66Click(s, Api66Part(s, "side", "mod-choice-box"));
            Api66Click(s, Api66Part(s, "side", "mod-choice-box"));
            Assert.That(Api66Seen(list), Is.False, "a second press on it shuts it");
            Assert.That(Api66Log("choice"), Is.EqualTo(new[] { "side(middle,side)" }));
        }

        [Test]
        public void Api66AChoiceStepsWithItsButtonsPastWhatIsDisabledAndRound()
        {
            using var s = Api66Items("steps", Api66Choice);
            foreach (string button in new[] { "next", "next", "next", "prev", "prev" }) Api66Click(s, Api66Part(s, "side", "mod-choice-" + button));
            Assert.That(Api66Log("steps"), Is.EqualTo(new[] { "side(middle,side)", "side(right,side)", "side(left,side)", "side(right,side)", "side(middle,side)" }));
        }

        [Test]
        public void Api66ANumberStepsBetweenItsEndsAndIsWrittenByItsFormat()
        {
            using var s = Api66Items("number", "{ 'number', 'Size', id = 'n', value = 90, min = 50, max = 100, step = 5, format = '%d%%', on_change = said('n') }, "
                + "{ 'number', 'Fine', id = 'f', value = 0.1, step = 0.1, format = '%.1f s' }, { 'number', 'Plain', id = 'p', value = 2.5 }");
            string Shown(string id) => Api66Text(Api66Part(s, id, "mod-number-value"));
            Assert.That((Shown("n"), Shown("f"), Shown("p")), Is.EqualTo(("90%", "0.1 s", "2.5")));
            for (int i = 0; i < 4; i++) Api66Click(s, Api66Part(s, "n", "mod-number-plus"));
            Assert.That(Shown("n"), Is.EqualTo("100%"));
            Api66Click(s, Api66Part(s, "n", "mod-number-minus"));
            Assert.That(Api66Log("number"), Is.EqualTo(new[] { "n(95,n)", "n(100,n)", "n(95,n)" }), "at the end there is no change to tell");
            for (int i = 0; i < 7; i++) Api66Click(s, Api66Part(s, "f", "mod-number-plus"));
            Assert.That((Shown("f"), Api66Item(s, "f").Number), Is.EqualTo(("0.8 s", 0.8)), "no 0.7999999999999999");
            Api66Click(s, Api66Part(s, "p", "mod-number-minus"));
            Api66Click(s, Api66Part(s, "p", "mod-number-minus"));
            Api66Click(s, Api66Part(s, "p", "mod-number-minus"));
            Assert.That(Shown("p"), Is.EqualTo("-0.5"), "without ends it has none");
        }

        [Test]
        public void Api66HoldingANumbersButtonRepeatsAndTellsOnce()
        {
            using var s = Api66Items("hold", "{ 'number', 'N', id = 'n', value = 0, on_change = said('n') }");
            var plus = Api66Part(s, "n", "mod-number-plus");
            Api66Pointer(plus, EventType.MouseDown);
            Api66Frames(s, 1);
            Assert.That(Api66Item(s, "n").Number, Is.EqualTo(1), "at once");
            Api66Frames(s, 60);
            double held = Api66Item(s, "n").Number;
            Assert.That(held, Is.GreaterThan(8), "and again while it is held, as in FFXU's menus");
            Assert.That(Api66Log("hold"), Is.Empty, "the edit is not over");
            Api66Pointer(plus, EventType.MouseUp);
            Api66Frames(s, 30);
            Assert.That(Api66Item(s, "n").Number, Is.EqualTo(held));
            Assert.That(Api66Log("hold"), Is.EqualTo(new[] { "n(" + held + ",n)" }));
        }

        [Test]
        public void Api66ANumberWithOneValueToTakeIsDrawnAsThatValue()
        {
            using var s = Api66Items("fixed", "{ 'number', 'Owned', id = 'n', value = 1, min = 1, max = 1, slider = true, on_change = said('n') }",
                "action('more', function() ffxu.ui.set('w', 'n', { max = 3 }) end)");
            Assert.That(Api66Text(Api66Part(s, "n", "mod-number-value")), Is.EqualTo("1"));
            foreach (string part in new[] { "minus", "plus", "track" }) Assert.That(Api66Seen(Api66Part(s, "n", "mod-number-" + part)), Is.False, part);
            s.Run("more");
            foreach (string part in new[] { "minus", "plus", "track" }) Assert.That(Api66Seen(Api66Part(s, "n", "mod-number-" + part)), Is.True, part);
        }

        [Test]
        public void Api66ASliderFollowsTheMouseInStepsAndTellsOnce()
        {
            using var s = Api66Items("slide", "{ 'number', 'N', id = 'n', value = 0, min = 0, max = 10, step = 2, slider = true, on_change = said('n') }");
            var track = Api66Part(s, "n", "mod-number-track");
            Vector2 At(float f) => new Vector2(Mathf.Lerp(track.worldBound.xMin, track.worldBound.xMax, f), track.worldBound.center.y);
            Api66Pointer(track, EventType.MouseDown, At(0.52f));
            Assert.That(Api66Item(s, "n").Number, Is.EqualTo(6));
            foreach (var (f, n) in new[] { (0.22f, 2d), (0.75f, 8d), (2f, 10d), (0.41f, 4d) })
            {
                Api66Pointer(track, EventType.MouseMove, At(f));
                Api66Frames(s, 1);
                Assert.That(Api66Item(s, "n").Number, Is.EqualTo(n), "at " + f);
            }
            Assert.That(Api66Log("slide"), Is.Empty);
            Api66Pointer(track, EventType.MouseUp, At(0.41f));
            Api66Frames(s);
            Assert.That(Api66Log("slide"), Is.EqualTo(new[] { "n(4,n)" }));
            var fill = Api66Part(s, "n", "mod-number-fill");
            Assert.That(fill.layout.width / fill.parent.layout.width, Is.EqualTo(0.4f).Within(0.02f));
        }

        [Test]
        public void Api66ANumberTheModSetsUnderThePlayersHandIsTheMods()
        {
            using var s = Api66Items("hand", "{ 'number', 'N', id = 'n', value = 0, on_change = said('n') }", "action('set', function() ffxu.ui.set('w', 'n', 40) end)");
            var plus = Api66Part(s, "n", "mod-number-plus");
            Api66Pointer(plus, EventType.MouseDown);
            Api66Frames(s, 2);
            s.Run("set");
            Api66Frames(s, 60);
            Api66Pointer(plus, EventType.MouseUp);
            Api66Frames(s);
            Assert.That(Api66Item(s, "n").Number, Is.EqualTo(40), "ui.set always wins");
            Assert.That(Api66Log("hand"), Is.Empty);
        }

        [Test]
        public void Api66ANumberDisabledUnderThePlayersHandGoesBackToWhatItWas()
        {
            using var s = Api66Items("handoff", "{ 'number', 'N', id = 'n', value = 3, format = '%d s', on_change = said('n') }", "action('off', function() ffxu.ui.set('w', 'n', { disabled = true }) end)");
            var plus = Api66Part(s, "n", "mod-number-plus");
            Api66Pointer(plus, EventType.MouseDown);
            Api66Frames(s, 1);
            Assert.That(Api66Text(Api66Part(s, "n", "mod-number-value")), Is.EqualTo("4 s"));
            Api66IsColour(plus.resolvedStyle.backgroundColor, ModUiTheme.Current[ModUiColor.ButtonPressed], "a button held down looks it");
            s.Run("off");
            Api66Frames(s, 60);
            Api66Pointer(plus, EventType.MouseUp);
            Api66Frames(s);
            Assert.That((Api66Item(s, "n").Number, Api66Text(Api66Part(s, "n", "mod-number-value"))), Is.EqualTo((3d, "3 s")));
            Assert.That(Api66Log("handoff"), Is.Empty);
        }

        [Test]
        public void Api66ASectionFoldsWhatItHoldsAndTellsItsMod()
        {
            using var s = Api66Items("fold", "{ 'section', 'Head', id = 's', hint = '3', on_toggle = said('fold'), items = { { 'text', 'inside', id = 'in' } } }, "
                + "{ 'section', id = 'g', items = { { 'text', 'group', id = 'gin' } } }");
            var head = Api66Part(s, "s", "mod-section-head");
            Assert.That((Api66Seen(Api66Drawn(s, "in")), Mark(head.Q<Label>())), Is.EqualTo((true, (bool?)true)));
            Api66Click(s, head);
            Assert.That((Api66Seen(Api66Drawn(s, "in")), Mark(head.Q<Label>())), Is.EqualTo((false, (bool?)false)));
            s.Run("draw");
            Assert.That(Api66Seen(Api66Drawn(s, "in")), Is.False, "the host keeps the fold");
            Api66Click(s, head);
            Assert.That(Api66Seen(Api66Drawn(s, "in")), Is.True);
            Assert.That(Api66Log("fold"), Is.EqualTo(new[] { "fold(true,s)", "fold(false,s)" }));
            Assert.That(Api66Drawn(s, "g").Q("mod-section-head") is { } none && Api66Seen(none), Is.False, "no label, no head");
            Assert.That(Api66Seen(Api66Drawn(s, "gin")), Is.True);
        }

        [Test]
        public void Api66ASectionScrollsPastItsHeightAndSticksToItsEndUntilThePlayerLooksBack()
        {
            using var s = Api66Items("chat", "", @"
                local n = 20
                function lines() return draw({ { 'section', 'Chat', id = 'c', max_height = 100, stick_to_end = true, items = many(n, function(i) return { 'text', 'line ' .. i } end) } }) end
                lines()
                action('say', function() n = n + 1 lines() end)");
            Api66Frames(s);
            var scroll = Api66Drawn(s, "c").Q<ScrollView>();
            float End() => scroll.contentContainer.layout.height - scroll.contentViewport.layout.height;
            Assert.That(scroll.layout.height, Is.EqualTo(100f).Within(1f));
            Assert.That(End(), Is.GreaterThan(100f));
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(End()).Within(1f), "it opens at its end");
            float before = End();
            s.Run("say");
            Api66Frames(s);
            Assert.That(End(), Is.GreaterThan(before));
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(End()).Within(1f));
            scroll.scrollOffset = new Vector2(0, 30);
            Api66Frames(s);
            s.Run("say");
            Api66Frames(s);
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(30f).Within(1f), "the player reads an older line");
        }

        [Test]
        public void Api66TheLabelsOfASectionsControlsShareAColumn()
        {
            using var s = Api66Items("columns", @"
                { 'section', 'S', id = 's', items = {
                  { 'checkbox', 'HP', id = 'a' }, { 'number', 'A longer label', id = 'b' }, { 'choice', 'Side', id = 'c', options = { 'x' } }, { 'text_input', 'Name', id = 'd' } } },
                { 'checkbox', 'Top', id = 'top' }");
            Api66Frames(s);
            float X(string id, string part) => Api66Part(s, id, part).worldBound.xMin;
            float x = X("a", "mod-check-box");
            Assert.That(X("b", "mod-number-minus"), Is.EqualTo(x).Within(0.6f));
            Assert.That(X("c", "mod-choice-prev"), Is.EqualTo(x).Within(0.6f));
            Assert.That(X("d", "mod-text-input"), Is.EqualTo(x).Within(0.6f));
            Assert.That(x, Is.GreaterThan(Api66Part(s, "b", "mod-label").worldBound.xMin + 60f));
            Assert.That(X("top", "mod-check-box"), Is.LessThan(x - 20f), "each section has its own");
        }

        [Test]
        public void Api66HelpIsShownUnderThePointerForADisabledItemToo()
        {
            using var s = Api66Items("help", "{ 'button', 'Go', id = 'b', disabled = true, help = 'Not now.' }, { 'text', 'plain', id = 't' }");
            VisualElement Tip() => s.Panel.Root.Q("mod-help");
            void Over(VisualElement e)
            {
                using var o = PointerOverEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = e.worldBound.center });
                o.target = e;
                e.SendEvent(o);
                s.Hover();
                Api66Frames(s);
            }
            float height = s.Root().layout.height;
            Over(Api66Drawn(s, "b"));
            Assert.That((Api66Text(Tip()), Api66Seen(Tip())), Is.EqualTo(("Not now.", true)));
            Assert.That(Tip().worldBound.Overlaps(Api66Drawn(s, "b").worldBound), Is.False, "it does not cover what it is about");
            Assert.That(s.Root().layout.height, Is.EqualTo(height), "nor move anything");
            Over(Api66Drawn(s, "t"));
            Assert.That(Api66Seen(Tip()), Is.False);
        }

        // ---- the ask rule ----------------------------------------------------------------------------------------------------------

        private const string Api66Ids = "{ { id = 'a', label = 'A' }, { id = 'b', label = 'B' }, { id = 'c', label = 'C' } }";

        // the item with an ask (%s), the ask, what the player does (the element pressed), what it then shows, a new ask, ui.set
        [TestCase("{ 'checkbox', 'X', id = 'x', value = %s }", "false", "mod-check", "true", "nil", "false")]
        [TestCase("{ 'choice', 'X', id = 'x', options = " + Api66Ids + ", value = %s }", "'a'", "mod-choice-next", "b", "'c'", "'a'")]
        [TestCase("{ 'number', 'X', id = 'x', value = %s }", "5", "mod-number-plus", "6", "9", "5")]
        [TestCase("{ 'list', " + Api66Ids + ", id = 'x', selected = %s }", "'a'", "#1", "b", "'c'", "'a'")]
        [TestCase("{ 'cards', " + Api66Ids + ", id = 'x', selected = %s }", "'a'", "#1", "b", "'c'", "'a'")]
        [TestCase("{ 'tabs', " + Api66Ids + ", id = 'x', selected = %s }", "'a'", "#1", "b", "'c'", "'a'")]
        [TestCase("{ 'section', 'X', id = 'x', collapsed = %s }", "false", "mod-section-head", "true", "nil", "false")]
        public void Api66TheAskRule(string item, string ask, string press, string pressed, string other, string first)
        {
            using var s = Api66Items("ask", item.Replace("%s", ask), @"
                action('other', function() draw({ " + item.Replace("%s", other == "nil" ? "true" : other) + @" }) end)
                action('without', function() draw({ " + item.Replace("%s", "nil") + @" }) end)
                action('set', function() answer('set', ffxu.ui.set('w', 'x', " + first + @")) end)
                action('first', function() draw({ " + item.Replace("%s", ask) + " }) end)");
            string Shows()
            {
                var i = Api66Item(s, "x");
                return i.Kind.ToString() switch
                {
                    "Checkbox" => Api66Seen(Api66Part(s, "x", "mod-check-mark")) ? "true" : "false",
                    "Section" => i.Collapsed ? "true" : "false",
                    "Number" => i.Number.ToString(),
                    _ => i.Selected == 0 ? "none" : "abc".Substring(i.Selected - 1, 1),
                };
            }
            void Press() => Api66Click(s, press[0] != '#' ? Api66Part(s, "x", press)
                : (Api66Drawn(s, "x") is ScrollView scroll ? scroll.contentContainer : Api66Drawn(s, "x"))[press[1] - '0']);
            string asked = ask.Trim('\''), then = other == "nil" ? "true" : other.Trim('\'');
            Assert.That(Shows(), Is.EqualTo(asked), "the first ask");
            Press();
            Assert.That(Shows(), Is.EqualTo(pressed), "the player's change");
            s.Run("draw");
            Assert.That(Shows(), Is.EqualTo(pressed), "the same ask again leaves it alone");
            s.Run("without");
            Assert.That(Shows(), Is.EqualTo(pressed), "and so does a spec without the field");
            s.Run("set");
            Assert.That(Shows(), Is.EqualTo(first.Trim('\'')), "ui.set always wins");
            Assert.That(Api66Log("ask").Last(), Is.EqualTo("set true nil"));
            s.Run("other");
            Assert.That(Shows(), Is.EqualTo(then), "and so does a new ask");
            s.Run("first");
            Assert.That(Shows(), Is.EqualTo(asked), "back to the first is new too");
        }

        [Test]
        public void Api66ATextFieldKeepsTheAskRuleAndTellsItsId()
        {
            using var s = Api66Items("typed", "{ 'text_input', 'Name', id = 'n', value = 'Tidus', on_change = said('change'), on_submit = said('submit') }",
                "action('set', function() ffxu.ui.set('w', 'n', 'Yuna') end)");
            var input = Api66Item(s, "n").Input;
            s.Host.InputChanged(s.Window(), input, "Wakka");
            s.Host.InputSubmitted(s.Window(), input);
            Assert.That(Api66Log("typed"), Is.EqualTo(new[] { "change(Wakka,n)", "submit(Wakka,n)" }));
            s.Run("draw");
            Assert.That(input.Text, Is.EqualTo("Wakka"));
            s.Run("set");
            Assert.That(input.Text, Is.EqualTo("Yuna"));
        }

        [Test]
        public void Api66AnEditIsRefusedBySettingTheOldValueBack()
        {
            using var s = Api66Items("refuse", "{ 'checkbox', 'X', id = 'x', value = false, on_change = function(v, id) answer('set', ffxu.ui.set('w', id, false)) end }");
            Api66Click(s, Api66Part(s, "x", "mod-check"));
            Assert.That(Api66Seen(Api66Part(s, "x", "mod-check-mark")), Is.False);
            Assert.That(Api66Log("refuse"), Is.EqualTo(new[] { "set true nil" }));
        }

        [Test]
        public void Api66APickFollowsItsRowsId()
        {
            using var s = Api66Items("rowids", "{ 'list', { { id = 'heal', label = 'Heal' }, { id = 'steal', label = 'Steal' } }, id = 'l', selected = 'steal', on_select = said('pick') }", @"
                action('rows', function() answer('rows', ffxu.ui.set('w', 'l', { { id = 'steal', label = 'Steal' }, { id = 'new', label = 'New', disabled = true }, { id = 'heal', label = 'Heal' } })) end)");
            Assert.That(Api66Item(s, "l").Selected, Is.EqualTo(2));
            s.Run("rows");
            Assert.That(Api66Item(s, "l").Selected, Is.EqualTo(1), "the same row, in its new place");
            var rows = ((ScrollView)Api66Drawn(s, "l")).contentContainer;
            Api66Click(s, rows[1]);
            Api66Click(s, rows[2]);
            Assert.That(Api66Log("rowids"), Is.EqualTo(new[] { "rows true nil", "pick(3,heal,l)" }), "a disabled row is no press");
        }

        // ---- what handlers are given ---------------------------------------------------------------------------------------------------

        [Test]
        public void Api66WhatChangedComesFirstAndTheItemsIdLast()
        {
            using var s = Api66Items("events", @"
                { 'button', 'B', id = 'b', on_click = said('button') }, { 'button', 'N', on_click = said('no id') },
                { 'cards', { { id = 'c1', title = 'C' } }, id = 'c', on_select = said('cards') },
                { 'tabs', { { id = 'one', label = '1' }, { label = '2' } }, id = 't', on_click = said('tabs') },
                { 'table', { 'H' }, { { 'x', id = 'r1' }, { 'y', disabled = true } }, id = 'tab', on_select = said('table') },
                { 'flow', { nodes = { { id = 'n1' } }, on_click = said('flow') }, id = 'f' }");
            Api66Click(s, Api66Drawn(s, "b"));
            Api66Click(s, s.Item(1));
            Api66Click(s, ((ScrollView)Api66Drawn(s, "c")).contentContainer[0]);
            Api66Click(s, Api66Drawn(s, "t")[1]);
            var rows = Api66Drawn(s, "tab").Query("mod-table-row").ToList();
            Api66Click(s, rows[0]);
            Api66Click(s, rows[1]);
            s.Views.ClickFlowNodeForTest(s.Window(), Api66At(s, "f"), "n1");
            Assert.That(Api66Log("events"), Is.EqualTo(new[] { "button(b)", "no id(nil)", "cards(1,c1,c)", "tabs(2,t)", "table(1,r1,tab)", "flow(n1,f)" }));
            Assert.That(Api66Item(s, "t").Selected, Is.EqualTo(2), "the host moves a tab's highlight");
        }

        // ---- ui.set ---------------------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66SetTakesAValueRowsAPatchOrSeveralItems()
        {
            using var s = Api66Items("set", @"
                { 'text', 'a', id = 't' }, { 'row', 'L', 'V', id = 'r' }, { 'list', { 'a', 'b' }, id = 'l' }, { 'button', 'Go', id = 'b' },
                { 'number', 'N', id = 'n', value = 1, min = 0, max = 9 }, { 'checkbox', 'C', id = 'c' }, { 'section', 'S', id = 's' }", @"
                action('go', function()
                  local set = ffxu.ui.set
                  answer('value', set('w', 't', 'b'))
                  answer('rows', set('w', 'l', { 'x', 'y', 'z' }))
                  answer('pick', set('w', 'l', 3))
                  answer('patch', set('w', 'r', { label = 'Label', value = 7, color = 'gold' }))
                  answer('fold', set('w', 's', true))
                  answer('several', set('w', { n = 4, c = true, b = { label = 'Stop', disabled = true } }))
                end)
                action('none', function() answer('none', ffxu.ui.set('w', 'l', {})) end)");
            s.Run("go");
            Assert.That(Api66Log("set"), Is.EqualTo(new[] { "value true nil", "rows true nil", "pick true nil", "patch true nil", "fold true nil", "several true nil" }));
            var (list, row) = (Api66Item(s, "l"), Api66Drawn(s, "r"));
            Assert.That(Api66Text(Api66Drawn(s, "t")), Is.EqualTo("b"));
            Assert.That((string.Join(",", list.Rows), list.Selected), Is.EqualTo(("x,y,z", 3)));
            Assert.That((((Label)row[0]).text, ((Label)row[1]).text), Is.EqualTo(("Label", "7")));
            Api66IsColour(row[1].resolvedStyle.color, ModUiTheme.Current[ModUiColor.Gold], "the row's value");
            Assert.That((Api66Item(s, "n").Number, Api66Seen(Api66Part(s, "c", "mod-check-mark")), Api66Item(s, "s").Collapsed), Is.EqualTo((4d, true, true)));
            Assert.That((Api66Text(Api66Drawn(s, "b")), Api66Item(s, "b").Disabled), Is.EqualTo(("Stop", true)));
            s.Run("none");
            Assert.That(((ScrollView)Api66Drawn(s, "l")).contentContainer.childCount, Is.Zero, "an empty table is no rows");
        }

        [TestCase("'nowhere', 't', 'x'", "no window 'nowhere'")]
        [TestCase("'w', 'nothing', 'x'", "no item 'nothing' in window 'w'")]
        [TestCase("'w', 't', nil", "nothing to set")]
        [TestCase("'w', 'r', { colour = 'red' }", "window 'w', item 'r' (#2): a row has no field 'colour'")]
        [TestCase("'w', 'r', { color = 'reddish' }", "window 'w', item 'r' (#2): 'color' must be #rgb")]
        [TestCase("'w', 'r', { bold = 1 }", "'bold' must be true or false")]
        [TestCase("'w', 'r', { id = 'z' }", "'id' stays what the spec said")]
        [TestCase("'w', 's', { items = {} }", "'items' come with ui.window")]
        [TestCase("'w', 's', { { 'text', 'x' } }", "'items' come with ui.window")]
        [TestCase("'w', 'r', { 'x' }", "a row has no rows")]
        [TestCase("'w', 'c', 'yes'", "'value' must be true or false")]
        [TestCase("'w', 'n', 'many'", "'value' must be a number")]
        [TestCase("'w', 'n', { min = 20 }", "'min' must not be over 'max'")]
        [TestCase("'w', 'n', { format = 'x' }", "'format' must hold one number")]
        [TestCase("'w', 'o', 'z'", "there is no option 'z'")]
        [TestCase("'w', 'o', {}", "'options' needs an option")]
        [TestCase("'w', 'l', 7", "there is no row '7'")]
        [TestCase("'w', 'g', 'B'", "there is no tab 'B'")]
        [TestCase("'w', 'l', { 'a', nil, 'c' }", "has nothing at 2")]
        [TestCase("'w', { t = 'new', zz = 1 }", "no item 'zz' in window 'w'")]
        [TestCase("'w', { t = 'new', c = 3 }", "'value' must be true or false")]
        public void Api66SetSaysWhyItDidNothingAndDoesNothing(string call, string why)
        {
            using var s = Api66Items("no", @"
                { 'text', 'a', id = 't' }, { 'row', 'L', 'V', id = 'r' }, { 'list', { 'a', 'b' }, id = 'l' }, { 'checkbox', 'C', id = 'c' },
                { 'number', 'N', id = 'n', min = 0, max = 9 }, { 'choice', 'O', id = 'o', options = { 'x', 'y' } }, { 'section', 'S', id = 's' },
                { 'tabs', { { id = 'a', label = 'A' } }, id = 'g' }", "action('go', function() answer('set', ffxu.ui.set(" + call + ")) end)");
            string before = B610Look(s.Root());
            s.Run("go");
            Assert.That(Api66Log("no").Single(), Does.StartWith("set nil ").And.Contain(why));
            Assert.That(B610Look(s.Root()), Is.EqualTo(before));
        }

        [Test]
        public void Api66SeveralItemsAreOneCallOfTheUiBudget()
        {
            using var s = Api66Items("budget", "{ 'text', 'a', id = 'a' }, { 'text', 'b', id = 'b' }, { 'text', 'c', id = 'c' }", @"
                action('go', function() for i = 1, 250 do ffxu.ui.set('w', { a = 'a' .. i, b = 'b' .. i, c = 'c' .. i }) end end)");
            s.Host.BeginFrame();
            s.Run("go");
            Assert.That((Api66Item(s, "a").Text, Api66Item(s, "c").Text), Is.EqualTo(("a250", "c250")));
        }

        // ---- the stamp -------------------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66AStampedWindowIsBuiltOnlyWhenItsStampChanged()
        {
            using var s = B610("stamp", Api66Lua + @"
                local stamp, builds, fail = 1, 0, false
                local function build() builds = builds + 1 ffxu.log('build ' .. builds) if fail then error('no') end
                  return { title = 'W', show = 'always', items = { { 'text', 'built ' .. builds, id = 't' }, { 'checkbox', 'C', id = 'c', value = false } } } end
                function show() return ffxu.ui.window('w', stamp, build) end
                answer('show', show())
                action('same', function() answer('show', show()) end)
                action('new', function() stamp = stamp .. 'x' answer('show', show()) end)
                action('bad', function() stamp = 'bad' fail = true answer('show', pcall(show)) fail = false end)
                action('plain', function() draw({ { 'text', 'plain', id = 't' } }) end)
                action('close', function() ffxu.ui.close('w') answer('show', show()) end)
                action('wrong', function() answer('spec', pcall(ffxu.ui.window, 'w', 99, function() return 'x' end)) answer('no build', pcall(ffxu.ui.window, 'w', 98)) end)", 66);
            string Text() => Api66Text(Api66Drawn(s, "t"));
            int read = 0;
            string[] Said() { var all = Api66Log("stamp"); var l = all.Skip(read).ToArray(); read = all.Length; return l; }
            Assert.That(Said(), Is.EqualTo(new[] { "build 1", "show true nil" }));
            Api66Click(s, Api66Part(s, "c", "mod-check"));
            s.Run("same");
            Assert.That(Said(), Is.EqualTo(new[] { "show true nil" }), "the same stamp builds nothing");
            Assert.That(Text(), Is.EqualTo("built 1"));
            s.Run("new");
            Assert.That(Said(), Is.EqualTo(new[] { "build 2", "show true nil" }));
            Assert.That(Text(), Is.EqualTo("built 2"));
            Assert.That(Api66Seen(Api66Part(s, "c", "mod-check-mark")), Is.True, "the player's tick stays: the ask is the same");
            s.Run("bad");
            Assert.That(Said()[1], Does.StartWith("show false "));
            Assert.That(Text(), Is.EqualTo("built 2"), "an error in build() leaves the window");
            s.Run("same");
            Assert.That(Said(), Is.EqualTo(new[] { "build 4", "show true nil" }), "and the stamp is tried again");
            Assert.That(Text(), Is.EqualTo("built 4"));
            s.Run("plain");
            s.Run("same");
            Assert.That(Text(), Is.EqualTo("built 5"), "another spec was drawn since");
            Said();
            s.Run("close");
            Assert.That(Said(), Is.EqualTo(new[] { "build 6", "show true nil" }), "a window that is gone is built again");
            Api66Frames(s);
            s.Run("wrong");
            var wrong = Said();
            Assert.That(wrong[0], Does.StartWith("spec false ").And.Contain("build() must return the window's spec, a table"));
            Assert.That(wrong[1], Does.StartWith("no build false "));
            Assert.That(Text(), Is.EqualTo("built 6"));
        }

        // MoonSharp loses the values of a host's call an error leaves: with pcall on the host's own function the next statement
        // of the mod did nothing, and nobody heard of it.
        [Test]
        public void Api66AnErrorInABuildReachesThePcallAndTheModGoesOn()
        {
            Write("caught", Api66Lua + @"
                answer('caught', pcall(ffxu.ui.window, 'w', 1, function() error('no spec today') end))
                answer('and', 'on', 'it goes')", Toml("caught", 66));
            var host = Load();
            Assert.That(host.Find("caught").Running, Is.True, host.Find("caught").Error);
            var said = Api66Log("caught");
            Assert.That(said.Length, Is.EqualTo(2), string.Join("\n", said));
            Assert.That(said[0], Does.StartWith("caught false ").And.Contain("window 'w': build(): ").And.Contain("no spec today"));
            Assert.That(said[1], Is.EqualTo("and on it goes"));
        }

        [Test]
        public void Api66ABuildThatDrawsItsOwnWindowEnds()
        {
            Write("loop", Api66Lua + @"
                local n = 0
                local function build() n = n + 1 ffxu.ui.window('w', n, build) return { items = {} } end
                answer('loop', pcall(ffxu.ui.window, 'w', 0, build))", Toml("loop", 66));
            var host = Load();
            Assert.That(host.Find("loop").Running, Is.True, host.Find("loop").Error);
            Assert.That(Api66Log("loop").Single(), Does.StartWith("loop false ").And.Contain("build()"));
        }

        [Test]
        public void Api66AWindowClosedUnderThePlayersHandLeavesNothingBehind()
        {
            using var s = Api66Items("gone", "{ 'number', 'N', id = 'n', on_change = said('n') }", "action('close', function() ffxu.ui.close('w') end)");
            Api66Pointer(Api66Part(s, "n", "mod-number-plus"), EventType.MouseDown);
            Api66Frames(s, 2);
            Assert.That(s.Host.RunAction("gone", "close"), Is.Null);
            Api66Frames(s, 60);
            Assert.That(s.Mod.Running, Is.True, s.Mod.Error);
            Assert.That(Api66Log("gone"), Is.Empty, "nobody is told of a window that is gone");
            s.Run("draw");
            Assert.That(Api66Item(s, "n").Number, Is.Zero, "and it starts afresh");
        }

        // ---- the window's own fields -------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66APresetTurnsOnWhatAToolWindowHasAndTheSpecMaySayNo()
        {
            using var s = Api66Items("tool", "{ 'text', 'a' }", "", "preset = 'tool', collapsible = false,");
            var w = s.Window();
            Assert.That((w.Draggable, w.Closable, w.Remember, w.Collapsible), Is.EqualTo((true, true, true, false)));
        }

        [Test]
        public void Api66AWindowsNamedKeysAreItsOwnAndTheRestAreOnKeys()
        {
            using var s = Api66Items("keys", "{ 'text', 'a' }", "", "keys = { J = said('J'), Digit5 = said('5') }, on_key = said('on_key'),");
            s.Host.WindowKey(s.Window(), "J");
            s.Host.WindowKey(s.Window(), "K");
            s.Host.WindowKey(s.Window(), "Digit5");
            Assert.That(Api66Log("keys"), Is.EqualTo(new[] { "J(J)", "on_key(K)", "5(Digit5)" }));
            Assert.That(s.Window().Interactive, Is.True);
        }

        [Test]
        public void Api66AWindowSaysWhetherItIsOverTheBattlesHud()
        {
            Write("layers", Api66Lua + @"
                local function open(id, layer, avoid, items) ffxu.ui.window(id, { title = id, show = 'always', layer = layer, avoid_hud = avoid, items = items }) end
                open('over', 'over', true, { { 'text', 'no control' } })
                open('under', 'under', false, { { 'button', 'B', on_click = print } })
                open('works', nil, false, { { 'checkbox', 'C', id = 'c' } })
                open('shows', nil, false, { { 'text', 'x' } })", Toml("layers", 66));
            var host = Load();
            var mod = host.Find("layers");
            Assert.That(mod.Running, Is.True, mod.Error);
            var root = new VisualElement();
            root.Add(new VisualElement { name = SafeArea.Name });
            root.Add(new VisualElement { name = UiOrder.ScanLayerName });
            var under = UiOrder.AddUnderGameUi(root, new VisualElement { name = "mod-windows-safe" });
            var views = new ModWindows(host);
            views.AttachForTest(under);
            for (int i = 0; i < 4; i++) views.TickAnchored(new Snapshot(), hidden: false, battle: true, gameMenu: false, now: 1 + i / 60.0, paused: false);
            var over = root.Q(UiOrder.OverHudLayerName);
            foreach (var (id, on) in new[] { ("over", over), ("under", under), ("works", over), ("shows", under) })
                Assert.That(views.RootOfForTest(mod.OpenWindows.First(w => w.Id == id)).parent, Is.SameAs(on), id);
        }

        [Test]
        public void Api66AWindowThatOnlyFoldsRemembersItsFold()
        {
            using var s = Api66Items("remember", "{ 'text', 'a' }", "action('close', function() ffxu.ui.close('w') again() end)", "collapsible = true, remember = true,");
            s.Host.ToggleFold(s.Window());
            s.Run("close");
            Assert.That(s.Window().Collapsed, Is.True);
        }

        [Test]
        public void Api66AColumnsGrowSharesTheWidthTheOthersLeave()
        {
            using var s = Api66Items("grow", "{ 'table', { { label = 'A' }, { label = 'B', grow = 1 }, { label = 'C', grow = 3 } }, { { 'a', 'b', 'c' } }, id = 't' }");
            Api66Frames(s, 4);
            var row = Api66Part(s, "t", "mod-table-row");
            float a = row[0].layout.width, b = row[1].layout.width, c = row[2].layout.width;
            Assert.That(a, Is.LessThan(60f), "the first has only its own");
            Assert.That(c, Is.GreaterThan(b + 80f));
            Assert.That(a + b + c, Is.EqualTo(row.contentRect.width).Within(1.5f), "and the row is full");
        }

        [Test]
        public void Api66TabsMayBeDrawnAsChips()
        {
            using var s = Api66Items("chips", "{ 'tabs', { { id = 'a', label = 'A' }, { id = 'b', label = 'B' } }, id = 'c', style = 'chips', selected = 'a' }, "
                + "{ 'tabs', { { id = 'a', label = 'A' }, { id = 'b', label = 'B' } }, id = 't', selected = 'a' }");
            Api66IsColour(Api66Drawn(s, "c")[1].resolvedStyle.backgroundColor, ModUiTheme.Current[ModUiColor.Chip], "a chip");
            Assert.That(Api66Drawn(s, "c")[1].resolvedStyle.borderTopLeftRadius, Is.GreaterThan(Api66Drawn(s, "t")[1].resolvedStyle.borderTopLeftRadius));
            Assert.That(Api66Drawn(s, "c")[1].layout.height, Is.LessThan(Api66Drawn(s, "t")[1].layout.height));
        }

        // ---- both looks ---------------------------------------------------------------------------------------------------------------------

        private const string Api66EveryKind = @"
            { 'text', 'words', id = 'text' }, { 'text', 'head', id = 'role', role = 'heading' }, { 'text', 'own', id = 'hex', color = '#336699' },
            { 'row', 'label', 'value', id = 'row', color = 'gold' }, { 'bar', 0.5, id = 'bar', label = 'HP', value = '5' },
            { 'button', 'Go', id = 'button' }, { 'button', 'Del', id = 'danger', role = 'danger' },
            { 'list', { 'one', 'two' }, id = 'list', selected = 1 }, { 'space', 4 }, { 'tabs', { { id = 'a', label = 'A' }, { id = 'b', label = 'B' } }, id = 'tabs', selected = 'a' },
            { 'cards', { { title = 'card', sub = 'sub', badge = '1', mark = 'm', chips = { 'c' } } }, id = 'cards' }, { 'table', { 'H' }, { { 'x' }, { 'y' } }, id = 'table' },
            { 'flow', { nodes = { { id = 'n', label = 'node' } } }, id = 'flow' }, { 'text_input', 'Name', id = 'field', value = 'typed' },
            { 'section', 'Section', id = 'section', hint = 'hint', items = {
              { 'checkbox', 'Check', id = 'check', value = true }, { 'choice', 'Choice', id = 'choice', options = { 'x', 'y' }, value = 'x' },
              { 'number', 'Number', id = 'number', value = 3, min = 0, max = 9, slider = true }, { 'line', items = { { 'button', 'In a line', id = 'inline' } } } } },
            { 'columns', items = { { 'section', items = { { 'text', 'c1' } } }, { 'section', items = { { 'text', 'c2' } } } } }";

        [Test]
        public void Api66EveryPartHasTheColoursOfTheLookAndF7ChangesThem()
        {
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                using var s = Api66Items("looks", Api66EveryKind);
                foreach (bool classic in new[] { false, true, false })
                {
                    LiveLook.ResetForTest(classic: classic, pinned: false);
                    Api66Frames(s, 4);
                    var look = ModUiTheme.For(classic);
                    Color C(ModUiColor c) => look[c];
                    string on = classic ? "Classic: " : "Remastered: ";
                    void Words(VisualElement e, ModUiColor c, string what) => Api66IsColour(e.resolvedStyle.color, C(c), on + what);
                    void Back(VisualElement e, ModUiColor c, string what) => Api66IsColour(e.resolvedStyle.backgroundColor, C(c), on + what);
                    Back(s.Root(), ModUiColor.Window, "window");
                    Words(s.Root().Q<Label>(className: "ui-title"), ModUiColor.Title, "title");
                    Words(Api66Drawn(s, "text"), ModUiColor.Text, "text");
                    Words(Api66Drawn(s, "role"), ModUiColor.Title, "a heading");
                    Api66IsColour(Api66Drawn(s, "hex").resolvedStyle.color, new Color32(0x33, 0x66, 0x99, 0xff), on + "a hex colour is what it says");
                    Words(Api66Drawn(s, "row")[0], ModUiColor.Muted, "a row's label");
                    Words(Api66Drawn(s, "row")[1], ModUiColor.Gold, "a named colour");
                    Back(Api66Drawn(s, "bar")[1], ModUiColor.Track, "a bar's track");
                    Back(Api66Drawn(s, "button"), ModUiColor.Button, "a button");
                    Back(Api66Drawn(s, "danger"), ModUiColor.Danger, "a dangerous one");
                    Back(((ScrollView)Api66Drawn(s, "list")).contentContainer[0], ModUiColor.Selected, "the picked row");
                    Words(((ScrollView)Api66Drawn(s, "list")).contentContainer[1], ModUiColor.Text, "another");
                    Back(Api66Drawn(s, "tabs")[0], ModUiColor.TabActive, "the active tab");
                    Back(Api66Drawn(s, "tabs")[1], ModUiColor.Tab, "another");
                    Back(Api66Part(s, "cards", "mod-card"), ModUiColor.Card, "a card");
                    Words(Api66Part(s, "cards", "mod-card-sub"), ModUiColor.Muted, "its small words");
                    Back(Api66Part(s, "cards", "mod-card-chips")[0], ModUiColor.Chip, "a chip");
                    Back(Api66Part(s, "table", "mod-table-head"), ModUiColor.TableHead, "a table's head");
                    Back(Api66Part(s, "section", "mod-section-head"), ModUiColor.Section, "a section's head");
                    Back(Api66Part(s, "check", "mod-check-box"), ModUiColor.Control, "a checkbox");
                    Back(Api66Part(s, "choice", "mod-choice-box"), ModUiColor.Control, "a choice");
                    Back(Api66Part(s, "number", "mod-number-fill"), ModUiColor.Accent, "a slider");
                    var field = Api66Part(s, "field", "mod-text-input").Q(className: "unity-base-text-field__input");
                    Back(field, ModUiColor.Control, "a text field");
                    Words(field, ModUiColor.Text, "its text");
                    Words(Api66Part(s, "flow", "flow-node-n"), ModUiColor.Text, "a chart's node");
                    Back(Api66Part(s, "flow", "flow-node-n"), ModUiColor.Card, "and its box");
                }
            }
            finally { LiveLook.ForgetForTest(); }
        }

        [Test]
        public void Api66NoTextIsUnderFourteenUnits()
        {
            using var s = Api66Items("floor", Api66EveryKind + ", { 'text', 'tiny', id = 'tiny', size = 8 }, { 'text', 'big', id = 'big', size = 30 }, { 'row', 'a', 'b', size = 9 }, "
                + "{ 'table', { 'H' }, { { 'x' } }, size = 7 }, { 'list', many(70, function(i) return i end) }");
            Api66Click(s, Api66Part(s, "choice", "mod-choice-box"));
            var small = s.Root().Query<TextElement>().ToList().Where(t => t.text.Length > 0 && t.resolvedStyle.fontSize < 14f).Select(t => t.text + " " + t.resolvedStyle.fontSize);
            Assert.That(small, Is.Empty);
            Assert.That(Api66Drawn(s, "big").resolvedStyle.fontSize, Is.EqualTo(30f));
        }

        [Test]
        public void Api66ATextMayBeLongAndMayEndInAnEllipsis()
        {
            using var s = Api66Items("long", "{ 'text', string.rep('word ', 190), id = 'long' }, { 'text', string.rep('word ', 40), id = 'cut', wrap = false }, { 'row', 'r', string.rep('x', 300), id = 'row' }");
            Assert.That(Api66Item(s, "long").Text.Length, Is.EqualTo(950));
            Assert.That(Api66Item(s, "row").Value.Length, Is.EqualTo(ModHost.ItemTextLength));
            var cut = Api66Drawn(s, "cut");
            Assert.That((cut.resolvedStyle.whiteSpace, cut.resolvedStyle.textOverflow), Is.EqualTo((WhiteSpace.NoWrap, TextOverflow.Ellipsis)));
            Assert.That(cut.layout.width, Is.LessThanOrEqualTo(400f));
            Assert.That(cut.layout.height, Is.LessThan(30f));
        }

        // ---- a frame --------------------------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66AnIdleFrameWithEveryKindAllocatesNothing()
        {
            if (!FFXU.Runtime.Allocation.AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            using var s = Api66Items("idle", Api66EveryKind + ", { 'button', 'H', id = 'helped', help = 'words' }", "", "max_height = 500, collapsible = true,");
            using (var o = PointerOverEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = Api66Drawn(s, "helped").worldBound.center }))
            {
                o.target = Api66Drawn(s, "helped");
                Api66Drawn(s, "helped").SendEvent(o);
            }
            s.Hover();
            Api66Frames(s, 6);
            var snapshot = new Snapshot();
            double now = 5;
            long bytes = FFXU.Tests.EditMode.FrameCall.BytesOf(() =>
            {
                s.Views.TickAnchored(snapshot, hidden: false, battle: false, gameMenu: false, now: now += 1.0 / 60.0, paused: false);
                s.Views.TickFollow(snapshot, hidden: false, battle: false, gameMenu: false, hudView: null);
            });
            Assert.That(bytes, Is.Zero);
        }

        // ---- docs/modding.md ---------------------------------------------------------------------------------------------------------------------

        private static string Api66DocsExample()
        {
            string text = B610Docs();
            int from = text.IndexOf("### Example: a settings window", text.IndexOf("## API version 66", StringComparison.Ordinal), StringComparison.Ordinal);
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            return text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from);
        }

        [Test]
        public void Api66TheExampleInTheDocsRunsAndItsControlsWork()
        {
            // (its window shows in the field alone; what is asked here is the host's)
            Write("doc66", Api66DocsExample() + "ffxu.menu.action('say', 'Say', function() ffxu.log(tostring(opts.hp) .. ' ' .. opts.size .. ' ' .. opts.side) end)\nshow()", Toml("doc66", 66));
            using var s = new AskStage(Api66Load());
            var mod = s.On.Mods.Find("doc66");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows.Single();
            string Said() { s.On.Mods.RunAction("doc66", "say"); return Api66Log("doc66").Last(); }
            int At(string id) => w.Items.FindIndex(i => i.Id == id);
            s.On.Mods.Toggle(w, At("hp"));
            s.On.Mods.StepChoice(w, At("side"), 1);
            s.On.Mods.StepNumber(w, At("size"), 1);
            s.On.Mods.EndNumber(w, w.Items[At("size")]);
            Assert.That(Said(), Is.EqualTo("false 105 right"));
            Assert.That(w.Items[At("size")].Value, Is.EqualTo("105%"));
            s.On.Mods.Click(w, At("reset"));
            Assert.That(s.Box.Open, Is.True);
            s.Settle();
            s.Box.ReadKeys = () => new ModUiConfirm.Keys { Right = true };
            s.Frame();
            s.Box.ReadKeys = () => new ModUiConfirm.Keys { Confirm = true };
            s.Frame();
            Assert.That(Said(), Is.EqualTo("true 100 left"));
            Assert.That((w.Items[At("hp")].Checked, w.Items[At("size")].Value, w.Items[At("side")].Selected), Is.EqualTo((true, "100%", 1)));
            Assert.That(Api66Log("doc66").Where(l => l.Contains("unknown field")), Is.Empty);
        }

        // ---- the mods below ---------------------------------------------------------------------------------------------------------------------

        [Test]
        public void Api66AnOlderWindowIsReadAndDrawnAsItWas()
        {
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                using var s = Api66Items("older", @"
                    { 'text', 'tiny', id = 't', size = 8, colour = 'x' }, { 'row', 'L', 'V', id = 'r', color = 'gold' }, { 'button', 'B', id = 'b', on_click = said('click') },
                    { 'list', { 'a', 'b' }, id = 'l', selected = 1, on_select = said('list') }, { 'section', 'S', id = 's', items = { { 'text', 'x' } } }",
                    @"answer('new kind', pcall(ffxu.ui.window, 'x', { items = { { 'checkbox', 'C', id = 'c' } } }))
                    answer('confirm', ffxu.ui.confirm, ffxu.clipboard)
                    action('set', function() answer('set', ffxu.ui.set('w', 'none', 1)) end)", api: 65);
                foreach (bool classic in new[] { false, true })
                {
                    LiveLook.ResetForTest(classic: classic, pinned: false);
                    s.Tick(3);
                    var label = Api66Drawn(s, "t");
                    Assert.That(label.resolvedStyle.fontSize, Is.EqualTo(8f));
                    Api66IsColour(label.resolvedStyle.color, new Color32(244, 245, 236, 255), "text");
                    Api66IsColour(Api66Drawn(s, "r")[1].resolvedStyle.color, new Color32(255, 225, 170, 255), "the older gold");
                    Api66IsColour(Api66Drawn(s, "b").resolvedStyle.backgroundColor, new Color32(30, 62, 70, 255), "a button");
                    Assert.That(Api66Drawn(s, "b").resolvedStyle.borderLeftWidth, Is.EqualTo(3f), "with its stripe");
                    Api66IsColour(((ScrollView)Api66Drawn(s, "l")).contentContainer[0].resolvedStyle.backgroundColor, new Color32(33, 70, 77, 255), "the picked row");
                }
                Assert.That(s.Window().Count, Is.EqualTo(5), "a section holds nothing there");
                s.Host.Click(s.Window(), Api66At(s, "b"));
                s.Host.Click(s.Window(), Api66At(s, "l"), 2);
                s.Run("draw");
                Assert.That(Api66Item(s, "l").Selected, Is.EqualTo(1), "a spec there is what is shown");
                s.Run("set");
                var said = Api66Log("older");
                Assert.That(said[0], Does.Contain("item 1: no kind 'checkbox' (text, row, bar, image, button, list, space, tabs, section, cards, table, flow, text_input)"));
                Assert.That(said.Skip(1), Is.EqualTo(new[] { "confirm nil nil", "click(nil)", "list(2)", "set false nil" }));
            }
            finally { LiveLook.ForgetForTest(); }
        }
    }
}
