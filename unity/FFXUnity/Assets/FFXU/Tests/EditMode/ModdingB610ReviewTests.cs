// FFXU (lane B610, mod-ui-repairs): what review 1 of the lane found, each seen to fail before its fix.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // ---- M1, m8: windows on one anchor -----------------------------------------------------------------------------

        /// <summary>One mod has 16 windows at most, so more on one anchor takes two mods.</summary>
        [TestCase(16, 1)]
        [TestCase(16, 2)]
        [TestCase(16, 8)]
        public void B610ReviewMoreThanSixteenWindowsOnOneAnchor(int first, int second)
        {
            string Lua(int n, int from) => "for i = 0, " + (n - 1) + " do local k = i + " + from + "\n" +
                "  ffxu.ui.window('w' .. k, { title = 'W' .. k, show = 'always', anchor = 'top_left', x = (k % 6) * 210, y = math.floor(k / 6) * 90, width = 200,\n" +
                "    items = { {'text', 'one'} } })\nend";
            Write("aa", Lua(first, 0), Toml("aa", ModManifest.CurrentApi));
            using var s = B610("bb", Lua(second, first));
            Assert.That(s.Host.Windows.Count, Is.EqualTo(first + second));
            foreach (var w in s.Host.Windows)
            {
                int k = int.Parse(w.Id.Substring(1));
                Rect at = s.Views.RootOfForTest(w).worldBound;
                Assert.That((at.x, at.y), Is.EqualTo((16f + k % 6 * 210, 16f + k / 6 * 90)).Within(0.5f), w.Id + " is where its mod put it");
            }
        }

        [Test]
        public void B610ReviewAWindowBesideTheFirstLeavesASteppedOnesTitleAndCrossOnShow()
        {
            using var s = B610("step", @"
                for i, x in ipairs({ 0, 0, 210 }) do
                  ffxu.ui.window('w' .. i, { title = 'W' .. i, show = 'always', anchor = 'top_left', x = x, width = 200, height = 150, closable = true, items = { {'text', 'one'} } })
                end");
            Rect second = s.Root("w2").worldBound, third = s.Root("w3").worldBound;
            Assert.That(second.x, Is.GreaterThan(40f), "the second stepped off the first, toward the third");
            Assert.That(third.Overlaps(s.Root("w2").Q<Button>("mod-window-close").worldBound), Is.False, "the second's [x] is free: " + second + " " + third);
            Assert.That(third.Overlaps(new Rect(second.x, second.y, second.width, ModWindows.TitleBand)), Is.False, "and its title");
        }

        /// <summary>Windows so low that the second's step takes it off the third's own place: the third still steps past both.</summary>
        [Test]
        public void B610ReviewLowWindowsOnOnePlaceStepPastEachOther()
        {
            using var s = B610("low", @"
                for i = 1, 3 do ffxu.ui.window('w' .. i, { show = 'always', anchor = 'top_left', width = 200, bare = true, items = { {'text', 'one'} } }) end");
            var at = new[] { "w1", "w2", "w3" }.Select(id => s.Root(id).worldBound).ToArray();
            Assert.That(at[0].height, Is.LessThan(40f), "lower than one step");
            Assert.That((at[1].y - at[0].y, at[2].y - at[0].y), Is.EqualTo((40f, 80f)).Within(0.5f));
        }

        // ---- m1, m2: presses -------------------------------------------------------------------------------------------

        /// <summary>UI Toolkit sends PointerUp for the last button to go up only; the others' releases come as moves. Sent the
        /// way the player's window sends them: made from the system's event, and given to what the panel picks.</summary>
        [TestCase("section")]
        [TestCase("card")]
        [TestCase("button")]
        [TestCase("list")]
        public void B610ReviewASecondMouseButtonDuringAPress(string which)
        {
            using var s = B610("two", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', anchor = 'top_left', width = 300, items = {
                  {'section', 'S', on_toggle = function() ffxu.log('section') end},
                  {'cards', { { title = 'A' } }, on_select = function(i) ffxu.log('card') end},
                  {'button', 'B', on_click = function() ffxu.log('button') end},
                  {'list', { 'L' }, on_select = function() ffxu.log('list') end},
                  {'button', 'N', on_click = function() ffxu.log('next') end} } })");
            var create = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.UIElementsUtility").GetMethods(B610Any)
                .Where(m => m.Name == "CreateEvent").OrderBy(m => m.GetParameters().Length).First();
            // the panel's record of the buttons down is one for all tests, and some leave a press without its release
            var buttons = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.PointerDeviceState");
            TestContext.WriteLine("buttons left down by earlier tests: " + buttons.GetMethod("GetPressedButtons", B610Any).Invoke(null, new object[] { PointerId.mousePointerId }));
            buttons.GetMethod("ReleaseAllButtons", B610Any).Invoke(null, new object[] { PointerId.mousePointerId });
            void Send(EventType type, int button, Vector2 at)
            {
                using var e = (EventBase)create.Invoke(null, new object[] { new UnityEngine.Event { type = type, button = button, mousePosition = at } });
                s.Panel.Root.SendEvent(e);
            }
            var el = which == "section" ? s.Item(0) : which == "card" ? s.Item(1).Q("mod-card") : which == "button" ? s.Item(2) : s.Item(3).Q<Button>();
            Vector2 on = el.worldBound.center, next = s.Item(4).worldBound.center, away = new Vector2(900, 600);
            bool Held() => el.HasPointerCapture(PointerId.mousePointerId);

            Send(EventType.MouseMove, 0, on);
            Send(EventType.MouseDown, 0, on); Send(EventType.MouseDown, 1, on);
            Assert.That(B610Said("two", which), Is.Zero, "not before the left button is up");
            Send(EventType.MouseUp, 0, on);
            if (which is "section" or "card") Assert.That(B610Said("two", which), Is.EqualTo(1), "the left button is up: it acts (UI Toolkit's own buttons wait for the last one)");
            Send(EventType.MouseUp, 1, on);
            Assert.That((B610Said("two", which), Held()), Is.EqualTo((1, false)), "once, and it keeps no hold of the mouse");
            Send(EventType.MouseMove, 0, next); Send(EventType.MouseDown, 0, next); Send(EventType.MouseUp, 0, next);
            Assert.That(B610Said("two", "next"), Is.EqualTo(1), "the next click, on another button, works");

            Send(EventType.MouseMove, 0, on);
            Send(EventType.MouseDown, 0, on); Send(EventType.MouseDown, 1, on); Send(EventType.MouseUp, 1, on);
            Assert.That(B610Said("two", which), Is.EqualTo(1), "the other button's release is not its click");
            Send(EventType.MouseUp, 0, on);
            Assert.That((B610Said("two", which), Held()), Is.EqualTo((2, false)));

            Send(EventType.MouseDown, 0, on); Send(EventType.MouseDown, 1, on);
            Send(EventType.MouseDrag, 0, away); Send(EventType.MouseUp, 0, away); Send(EventType.MouseUp, 1, away);
            Assert.That((B610Said("two", which), Held()), Is.EqualTo((2, false)), "let go elsewhere: nothing, and no hold");
        }

        /// <summary>Beside the airship's password screen a click on anything in a mod's window leaves the keys with the box.</summary>
        [Test]
        public void B610ReviewThePasswordBoxKeepsTheKeysAfterAClick(
            [Values("button", "list", "section", "card", "tab", "flow", "title", "close", "grip", "scrollbar", "section let go elsewhere")] string which)
        {
            // all of it shows, so that each is truly clicked; but for the scrollbar, which needs more than fits
            Write("air", "local function act() ffxu.log('acted') end\nffxu.ui.window('w', { title = 'Air', width = 320, height = " + (which == "scrollbar" ? 160 : 460) + ", resizable = true, closable = true, collapsible = true, draggable = true, show = { 'field', 'password' }, items = {\n" +
                "  { 'button', 'Go', on_click = act }, { 'section', 'S', on_toggle = act },\n" +
                "  { 'cards', { { title = 'A' } }, on_select = act }, { 'tabs', { { id = 'a', label = 'A' } }, on_click = act },\n" +
                "  { 'list', { 'L' }, on_select = act }, { 'flow', { nodes = { { id = 'a' } }, on_click = act } } } })", Toml("air", 58));
            using var s = new TypeStage(Load());
            var screen = new NameEntryView(s.Panel.Root);
            screen.Layer.style.height = 200;
            s.Layer.BringToFront();
            s.Views.NameEntryForTest = screen;
            screen.OpenForTest(new NameEntrySession
            {
                seq = 1, target = -1, max_chars = 10, max_bytes = 31, language = "us", prompt = "Please enter password.", default_name = "", current_name = "",
                pages = new[] { new NameEntryPage { label = "ABC", chars = "ABCDEFGHIJ".Select(c => c.ToString()).ToArray() } },
            });
            FFXU.Tests.EditMode.FrameCall.Set(screen, "_openedFrame", -1);
            s.Views.SetNameEntry(true, true);
            s.Tick();
            screen.RestoreFocusAfterOverlayClick();
            s.Type("A");
            Assert.That(screen.CurrentText, Is.EqualTo("A"), "it types to begin with");
            var root = s.Views.RootOfForTest(s.Window("air"));
            object view = ((System.Collections.IDictionary)typeof(ModWindows).GetField("_views", B610Any).GetValue(s.Views))[s.Window("air")];
            var items = (List<VisualElement>)view.GetType().GetField("Items", B610Any).GetValue(view);
            VisualElement e = which switch
            {
                "button" => items[0],
                "card" => items[2].Q("mod-card"),
                "tab" => items[3].Q<Button>(),
                "list" => items[4].Q<Button>(),
                "flow" => root.Q("flow-node-a"),
                "title" => root.Q<Label>(className: "ui-title"),
                "close" => root.Q<Button>("mod-window-close"),
                "grip" => root.Q("mod-window-resize"),
                "scrollbar" => root.Q<ScrollView>(name: "mod-body-scroll").verticalScroller.slider.Q("unity-dragger"),
                _ => items[1],
            };
            Vector2 at = which == "section let go elsewhere" ? new Vector2(900, 600) : e.worldBound.center;
            Pointer(e, EventType.MouseDown, e.worldBound.center);
            Pointer(e, EventType.MouseUp, at);
            bool acts = which is "button" or "list" or "section" or "card" or "tab" or "flow";
            Assert.That(B610Said("air", "acted"), Is.EqualTo(acts ? 1 : 0), "the click did what it is for");
            s.MouseAt(at);
            s.Tick();
            s.Type("B");
            Assert.That(screen.CurrentText, Is.EqualTo("AB"));
        }

        // ---- m3, m10: the toasts, and the developer screens ------------------------------------------------------------

        [Test]
        public void B610ReviewTheToastsAreBackAtTheirPlaceForTheNextOne([Values("the last one went", "mods off")] string how)
        {
            using var s = B610("t2", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', anchor = 'bottom', width = 400, height = 300, items = { {'text', 'one'} } })
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)");
            var feed = new PickupFeed(s.Panel.Root);
            var box = s.Panel.Root.Q("pickup-feed");
            var runtime = new GameObject("mod runtime, toasts' place").AddComponent<ModRuntime>();
            void Field(string name, object value) => typeof(ModRuntime).GetField(name, B610Any).SetValue(runtime, value);
            void Call(string name) => typeof(ModRuntime).GetMethod(name, B610Any).Invoke(runtime, null);
            try
            {
                Field("_host", s.Host); Field("_windows", s.Views); Field("_feed", feed);
                feed.Add(1, 0, 1, "first", 0);
                feed.Render(1);
                s.Panel.Layout();
                Rect own = box.worldBound;
                Call("ToastsClearOfWindows");
                s.Panel.Layout();
                Assert.That(feed.Moved, Is.Not.EqualTo(Vector2.zero), "the first toast stands clear of the window");
                if (how == "mods off")
                {
                    Field("_windows", null); // the stage lets its windows go itself
                    Call("TurnOff"); // nothing moves the feed from here on
                }
                else
                {
                    feed.Render(100);
                    Call("ToastsClearOfWindows");
                    s.Run("shut");
                    Call("ToastsClearOfWindows");
                    feed.Add(1, 0, 1, "first", 100);
                    feed.Render(101);
                }
                s.Panel.Layout();
                Assert.That(feed.Moved, Is.EqualTo(Vector2.zero));
                Assert.That((box.worldBound.x, box.worldBound.y), Is.EqualTo((own.x, own.y)).Within(0.5f), "drawn at its own place");
            }
            finally
            {
                Field("_host", null); Field("_windows", null); Field("_feed", null);
                UnityEngine.Object.DestroyImmediate(runtime.gameObject);
            }
        }

        /// <summary>The Room graph and the ATEL view cover the mods' windows and use the pad themselves.</summary>
        [Test]
        public void B610ReviewADeveloperScreenHasThePadAlone([Values(typeof(RoomGraphView), typeof(AtelView))] Type screen) => B610WithPad(send =>
        {
            using var s = B610("under", B610TallRows +
                "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, collapsible = true, items = rows })");
            var body = s.Root().Q<ScrollView>(name: "mod-body-scroll");
            var go = new GameObject("developer screen");
            var instance = screen.GetProperty("Instance");
            object before = instance.GetValue(null);
            try
            {
                var view = go.AddComponent(screen);
                instance.SetValue(null, view);
                void Open(bool on) => screen.GetField("_open", B610Any).SetValue(view, on);
                var takes = new Func<(bool, bool, bool)>(() => (ModWindowInput.RightStick, ModWindowInput.LeftTrigger, ModWindowInput.RightTrigger));
                send(new GamepadState());
                s.Pad();
                Assert.That(takes(), Is.EqualTo((true, true, true)), "closed: the pad is the window's");
                Open(true);
                send(new GamepadState { rightStick = new Vector2(0, -1), leftTrigger = 1f });
                s.Pad();
                s.Pad();
                Assert.That(takes(), Is.EqualTo((false, false, false)), "open: the window takes nothing of the pad");
                Assert.That((body.scrollOffset.y, s.Window().Collapsed), Is.EqualTo((0f, false)), "and does nothing with it");
                Open(false);
                s.Pad();
                Assert.That(s.Window().Collapsed, Is.False, "L2 still held from the screen is no press");
                Assert.That(body.scrollOffset.y, Is.GreaterThan(0f), "the stick is the window's again");
                send(new GamepadState());
                s.Pad();
                send(new GamepadState { leftTrigger = 1f });
                s.Pad();
                Assert.That(s.Window().Collapsed, Is.True, "a press of its own folds it");
            }
            finally
            {
                instance.SetValue(null, before);
                UnityEngine.Object.DestroyImmediate(go);
            }
        });

        // ---- m4, m6: ffxu.ui.set ----------------------------------------------------------------------------------------

        [Test]
        public void B610ReviewSetOnAChartKeepsTheHeightItsModAskedFor()
        {
            using var s = B610("fh", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = {
                  {'flow', { height = 333, nodes = { { id = 'a' } } }, id = 'x'}, {'flow', { nodes = { { id = 'a' } } }, id = 'y'} } })
                local two = { { id = 'b' }, { id = 'c' } }
                local edge = { { from = 'b', to = 'c' } }
                ffxu.menu.action('go', 'Go', function() for _, id in ipairs({ 'x', 'y' }) do ffxu.ui.set('w', id, { nodes = two, edges = edge }) end end)
                ffxu.menu.action('own', 'Own', function() ffxu.ui.set('w', 'x', { height = 200, nodes = { { id = 'd' } } }) end)
                ffxu.menu.action('again', 'Again', function() ffxu.ui.set('w', 'x', { nodes = { { id = 'e' } } }) end)
                ffxu.menu.action('fit', 'Fit', function() ffxu.ui.set('w', 'x', { height = 0, nodes = { { id = 'e' } } }) end)");
            int Height(int i) => s.Window().Items[i].FlowHeight;
            int one = Height(1);
            Assert.That(Height(0), Is.EqualTo(333));
            s.Run("go");
            Assert.That(Height(0), Is.EqualTo(333), "asked for: kept, as its width is");
            Assert.That(Height(1), Is.GreaterThan(one), "not asked for: what the new graph needs");
            s.Run("own");
            s.Run("again");
            Assert.That(Height(0), Is.EqualTo(200), "the height set last is the one kept");
            s.Run("fit");
            Assert.That(Height(0), Is.EqualTo(one), "0 is what the graph needs again, the same graph too");
        }

        [TestCase("flow", "{'flow', { nodes = { { id = 'a', label = 'A' } } }, id = 'x'}")]
        [TestCase("list", "{'list', { 'A' }, id = 'x'}")]
        [TestCase("table", "{'table', { 'H' }, { { 'A' } }, id = 'x'}")]
        [TestCase("tabs", "{'tabs', { { id = 'a', label = 'A' } }, id = 'x'}")]
        [TestCase("cards", "{'cards', { { title = 'A' } }, id = 'x'}")]
        public void B610ReviewSetAnswersFalseToAWordWhereRowsGo(string kind, string item)
        {
            using var s = B610("word", "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, items = { " + item + " } })\n" +
                "ffxu.menu.action('go', 'Go', function() for _, v in ipairs({ 'word', true }) do ffxu.log('answered ' .. tostring(ffxu.ui.set('w', 'x', v))) end\n" +
                "  ffxu.log('answered ' .. tostring(ffxu.ui.set('w', 'x', nil))) end)");
            string before = B610Look(s.Item(0));
            s.Host.RunAction("word", "go");
            Assert.That(s.Mod.Running, Is.True, kind + ": " + s.Mod.Error);
            Assert.That(B610Said("word", "answered false"), Is.EqualTo(3));
            s.Tick();
            Assert.That(B610Look(s.Item(0)), Is.EqualTo(before), "it shows what it did");
        }

        // ---- m7, m9: what a cap says --------------------------------------------------------------------------------------

        [Test]
        public void B610ReviewAPanelPastItsLinesSaysSo()
        {
            const string many = "local function many(n) local t = {} for i = 1, n do t[i] = 'line ' .. i end return t end\n";
            Write("p20", many + "ffxu.ui.panel('P', many(20))", Toml("p20", ModManifest.CurrentApi));
            Write("p17", many + "ffxu.ui.panel('P', table.concat(many(17), '\\n'))", Toml("p17", ModManifest.CurrentApi));
            Write("p16", many + "ffxu.ui.panel('P', many(16))", Toml("p16", ModManifest.CurrentApi));
            Write("p16s", many + "ffxu.ui.panel('P', table.concat(many(16), '\\n') .. '\\n')", Toml("p16s", ModManifest.CurrentApi));
            var host = Load();
            string kept = "P|" + string.Join("|", Enumerable.Range(1, 16).Select(i => "line " + i));
            Assert.That(_services.Panels["p20"], Is.EqualTo(kept + "|4 more lines are not shown: a panel keeps its first 16."));
            Assert.That(_services.Panels["p17"], Is.EqualTo(kept + "|1 more line is not shown: a panel keeps its first 16."));
            Assert.That(_services.Panels["p16"], Is.EqualTo(kept), "all of it fits");
            Assert.That(_services.Panels["p16s"], Is.EqualTo(kept), "a line end after the last line is no line");
            host.UnloadAll();
        }

        [Test]
        public void B610ReviewTheNoteUnderASettingsListHasNoBox()
        {
            bool cut = true;
            var setting = new ModsPage.ModSetting
            {
                Key = "things", Label = "Things", Kind = ModsPage.SettingKind.List,
                ReadList = () => new ModsPage.ModSettingList
                {
                    Rows = Enumerable.Range(1, cut ? 2 : 3).Select(i => new ModsPage.ModSettingRow { Text = "r" + i, Found = false }).ToArray(),
                    Note = cut ? "2 more rows are not shown" : "", Summary = "",
                },
            };
            var card = new ModsPage.ModCard { Id = "note", Name = "Note", Settings = new[] { setting }, SettingsRevision = 1 };
            var ui = new PcMenuModCard(card, _ => { }, _ => { }, (c, e, d) => { }, (c, e, i) => { }, startExpanded: true, animateAppear: false, now: 0);
            var entry = ui.ActiveSettings[0];
            bool Box(int i) => entry.ListBoxes[i].style.visibility != Visibility.Hidden;
            Assert.That(entry.ListTexts[2].text, Is.EqualTo("2 more rows are not shown"));
            Assert.That((Box(0), Box(1), Box(2)), Is.EqualTo((true, true, false)), "the note is no entry to tick off");
            cut = false;
            ui.SyncFromModel(card, 0.4, false);
            Assert.That(entry.ListTexts[2].text, Is.EqualTo("r3"));
            Assert.That(Box(2), Is.True, "an entry in its place has its box");
        }
    }
}
