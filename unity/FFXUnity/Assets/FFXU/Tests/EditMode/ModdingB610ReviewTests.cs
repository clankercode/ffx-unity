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
            Write("air", "ffxu.ui.window('w', { title = 'Air', width = 320, height = 160, resizable = true, closable = true, collapsible = true, draggable = true, show = { 'field', 'password' }, items = {\n" +
                "  { 'button', 'Go', on_click = function() end }, { 'section', 'S', on_toggle = function() end },\n" +
                "  { 'cards', { { title = 'A' } }, on_select = function() end }, { 'tabs', { { id = 'a', label = 'A' } }, on_click = function() end },\n" +
                "  { 'list', { 'L' }, on_select = function() end }, { 'flow', { nodes = { { id = 'a' } }, on_click = function() end } } } })", Toml("air", 58));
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
            s.MouseAt(at);
            s.Tick();
            s.Type("B");
            Assert.That(screen.CurrentText, Is.EqualTo("AB"));
        }

    }
}
