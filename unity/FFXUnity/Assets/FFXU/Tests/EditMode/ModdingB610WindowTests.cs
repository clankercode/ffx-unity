// FFXU (lane B610, mod-ui-repairs): the faults of the plugin windows' review, each on the real Lua and a laid-out panel.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const BindingFlags B610Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>One mod's windows in a laid-out 1280×720 panel.</summary>
        private sealed class B610Stage : IDisposable
        {
            internal readonly ToastPanel Panel = new ToastPanel();
            internal readonly ModWindows Views;
            internal readonly ModHost Host;
            internal readonly ModHost.Mod Mod;
            private int _frame;

            internal B610Stage(ModHost host, string mod)
            {
                Host = host;
                Mod = host.Find(mod);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Views = new ModWindows(host);
                Views.AttachForTest(Panel.Root);
                Tick(4);
            }

            internal void Tick(int frames = 3)
            {
                for (int i = 0; i < frames; i++)
                {
                    Views.TickAnchored(new Snapshot(), hidden: false, battle: false, gameMenu: false, now: 1.0 + ++_frame / 60.0, paused: false);
                    Panel.Layout();
                }
            }

            internal ModWindow Window(string id = "w") => Mod.OpenWindows.First(w => w.Id == id);
            internal VisualElement Root(string id = "w") => Views.RootOfForTest(Window(id));
            internal VisualElement Item(int index, string id = "w")
            {
                object view = View(id);
                return ((List<VisualElement>)view.GetType().GetField("Items", B610Any).GetValue(view))[index];
            }
            private object View(string id)
            {
                var views = (System.Collections.IDictionary)typeof(ModWindows).GetField("_views", B610Any).GetValue(Views);
                return views[Window(id)];
            }
            internal void Hover(string id = "w") => typeof(ModWindows).GetField("_hover", B610Any).SetValue(Views, View(id));
            internal void Pad() => typeof(ModWindows).GetMethod("GamepadScroll", B610Any).Invoke(Views, null);
            internal void Run(string action)
            {
                Assert.That(Host.RunAction(Mod.Id, action), Is.Null);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Tick();
            }

            public void Dispose()
            {
                // the view lets its pictures go with Destroy, which edit mode refuses
                var pictures = (Dictionary<string, Texture2D>)typeof(ModWindows).GetField("_images", B610Any).GetValue(Views);
                foreach (var t in pictures.Values) if (t != null) UnityEngine.Object.DestroyImmediate(t);
                pictures.Clear();
                typeof(ModWindows).GetMethod("Dispose", B610Any).Invoke(Views, null);
                Panel.Dispose();
                Host.UnloadAll();
            }
        }

        /// <summary>The newest API whose windows are read as these tests were written for; 66 has its own (ModdingApi66WindowTests.cs).</summary>
        private const int BeforeApi66 = 65;

        private B610Stage B610(string id, string lua, int api = BeforeApi66)
        {
            Write(id, lua, Toml(id, api));
            return new B610Stage(Load(), id);
        }

        private int B610Said(string mod, string text) => _services.Calls.Count(c => c == "log " + mod + ": " + text);

        /// <summary>All an element shows: its texts, places, sizes and colours, and its children's.</summary>
        private static string B610Look(VisualElement e)
        {
            var b = new StringBuilder();
            void Walk(VisualElement x)
            {
                if (x.resolvedStyle.display == DisplayStyle.None || x.resolvedStyle.visibility == Visibility.Hidden) return;
                b.Append(x.GetType().Name).Append(' ').Append(x.name).Append(' ')
                    .Append(x.layout.x.ToString("0")).Append(": ").Append(x.layout.width.ToString("0")).Append('x').Append(x.layout.height.ToString("0"))
                    .Append(' ').Append(x.resolvedStyle.backgroundColor);
                if (x is TextElement t) b.Append(" '").Append(t.text).Append('\'');
                b.Append('\n');
                for (int i = 0; i < x.hierarchy.childCount; i++) Walk(x.hierarchy[i]);
            }
            Walk(e);
            return b.ToString();
        }

        // ---- R1: a chart where another kind stood ------------------------------------------------------------------

        [Test]
        public void B610AChartDrawnWhereAnotherKindStoodIsDrawn()
        {
            using var s = B610("chart", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'text', 'before'} } })
                ffxu.menu.action('go', 'Go', function()
                  ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'flow', { nodes = { { id = 'a', label = 'Alpha' } } } } } })
                end)");
            s.Run("go");
            Assert.That(s.Root().Q("flow-node-a"), Is.Not.Null, B610Look(s.Root()));
        }

        // ---- R2, R3: ffxu.ui.set -------------------------------------------------------------------------------------

        [TestCase(BeforeApi66)]
        [TestCase(66)]
        public void B610WhatSetSaysItChangedIsOnTheScreenForEveryKind(int api)
        {
            var cases = new (ModItemKind Kind, string Item, string Value)[]
            {
                (ModItemKind.Text, "{'text', 'A', id = 'x'}", "'B'"),
                (ModItemKind.Row, "{'row', 'L', 'A', id = 'x'}", "'B'"),
                (ModItemKind.Bar, "{'bar', 0.2, label = 'L', value = 'A', id = 'x'}", "0.8"),
                (ModItemKind.Bar, "{'bar', 0.2, label = 'L', value = 'A', id = 'x'}", "{ fill = 0.8 }"),
                (ModItemKind.Bar, "{'bar', 0.2, label = 'L', value = 'A', id = 'x'}", "{ value = 'B' }"),
                (ModItemKind.Bar, "{'bar', 0.2, label = 'L', value = 'A', id = 'x'}", "{ label = 'B' }"),
                (ModItemKind.Image, "{'image', 'a.png', id = 'x'}", "'b.png'"),
                (ModItemKind.Button, "{'button', 'A', id = 'x', on_click = act}", "'B'"),
                (ModItemKind.List, "{'list', {'A', 'A2'}, id = 'x', on_select = act}", "{'B'}"),
                (ModItemKind.List, "{'list', {'A', 'A2'}, id = 'x', on_select = act}", "2"),
                (ModItemKind.Space, "{'space', 8, id = 'x'}", "40"),
                (ModItemKind.Tabs, "{'tabs', { { id = 'a', label = 'A' } }, id = 'x', on_click = act}", "{ { id = 'b', label = 'B' } }"),
                (ModItemKind.Section, "{'section', 'A', id = 'x', on_toggle = act}", "'B'"),
                (ModItemKind.Cards, "{'cards', { { title = 'A' }, { title = 'A2' } }, id = 'x', on_select = act}", "{ { title = 'B' } }"),
                (ModItemKind.Cards, "{'cards', { { title = 'A' }, { title = 'A2' } }, id = 'x', on_select = act}", "2"),
                (ModItemKind.Table, "{'table', {'Head'}, { {'A'} }, id = 'x'}", "{ {'B'} }"),
                (ModItemKind.Flow, "{'flow', { nodes = { { id = 'a', label = 'A' } }, on_click = act }, id = 'x'}", "{ nodes = { { id = 'b', label = 'B' } } }"),
                (ModItemKind.TextInput, "{'text_input', id = 'x', value = 'A', on_change = act}", "'B'"),
                (ModItemKind.Checkbox, "{'checkbox', 'A', id = 'x', on_change = act}", "true"),
                (ModItemKind.Choice, "{'choice', 'A', id = 'x', options = {'a', 'b'}, value = 'a', on_change = act}", "'b'"),
                (ModItemKind.Number, "{'number', 'A', id = 'x', on_change = act}", "7"),
                (ModItemKind.Line, "{'line', id = 'x', items = { {'button', 'A'} }}", "{ align = 'right' }"),
                (ModItemKind.Columns, "{'columns', id = 'x', items = { {'section', items = { {'button', 'A'} }} }}", "{ disabled = true }"),
            };
            foreach (ModItemKind kind in Enum.GetValues(typeof(ModItemKind)))
                Assert.That(cases.Any(c => c.Kind == kind), Is.True, "a case for " + kind);
            var wrong = new List<string>();
            for (int i = 0; i < cases.Length; i++)
            {
                if (api < 66 && cases[i].Kind > ModItemKind.TextInput) continue;
                string id = "set" + i, name = cases[i].Kind + " = " + cases[i].Value;
                Directory.CreateDirectory(Path.Combine(_dir, id));
                foreach (var (file, side) in new[] { ("a.png", 8), ("b.png", 24) })
                {
                    var picture = new Texture2D(side, side);
                    File.WriteAllBytes(Path.Combine(_dir, id, file), picture.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(picture);
                }
                using var s = B610(id, "local function act() ffxu.log('acted') end\n" +
                    "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, items = { " + cases[i].Item + " } })\n" +
                    "ffxu.menu.action('go', 'Go', function() ffxu.log(tostring((ffxu.ui.set('w', 'x', " + cases[i].Value + ")))) end)\n", api);
                string before = B610Look(s.Item(0));
                var handler = s.Window().Items[0].Handler;
                s.Run("go");
                if (B610Said(id, "true") != 1) wrong.Add(name + ": set did not answer true");
                if (B610Look(s.Item(0)) == before) wrong.Add(name + ": set said true and nothing on the screen changed");
                if (!ReferenceEquals(s.Window().Items[0].Handler, handler)) wrong.Add(name + ": the item lost its handler");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        [Test]
        public void B610SetAnswersFalseForWhatTabsAndCardsCannotShow()
        {
            using var s = B610("setno", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = {
                  {'tabs', { { id = 'a', label = 'A' } }, id = 't'}, {'cards', { { title = 'A' } }, id = 'c', max_height = 200, selected = 1} } })
                ffxu.menu.action('go', 'Go', function()
                  ffxu.log('tabs ' .. tostring(ffxu.ui.set('w', 't', 'B')))
                  ffxu.log('cards ' .. tostring(ffxu.ui.set('w', 'c', 'B')))
                  ffxu.ui.set('w', 'c', { { title = 'B' }, { title = 'C' } })
                end)");
            s.Run("go");
            Assert.That(B610Said("setno", "tabs false"), Is.EqualTo(1));
            Assert.That(B610Said("setno", "cards false"), Is.EqualTo(1));
            var cards = s.Window().Items[1];
            Assert.That((cards.MaxHeight, cards.Selected), Is.EqualTo((200, 1)), "new rows leave the item's other fields");
        }

        [Test]
        public void B610SetOnAChartKeepsItsClickAndItsWidth()
        {
            using var s = B610("setflow", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'flow', { width = 420, nodes = { { id = 'a' } },
                  on_click = function(id) ffxu.log('clicked ' .. id) end }, id = 'x'} } })
                ffxu.menu.action('go', 'Go', function() ffxu.ui.set('w', 'x', { nodes = { { id = 'b' } } }) end)");
            s.Run("go");
            s.Views.ClickFlowNodeForTest(s.Window(), 0, "b");
            Assert.That(B610Said("setflow", "clicked b"), Is.EqualTo(1));
            Assert.That(s.Window().Items[0].FlowWidth, Is.EqualTo(420));
        }

        // ---- R4, R14: sections and cards -----------------------------------------------------------------------------

        [Test]
        public void B610ADisabledSectionDoesNotCallItsMod()
        {
            using var s = B610("dis", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'section', 'S', collapsed = true, disabled = true,
                  on_toggle = function() ffxu.log('toggled') end} } })");
            s.Host.ToggleSection(s.Window(), 0);
            Assert.That(B610Said("dis", "toggled"), Is.Zero);
            Assert.That(s.Window().Items[0].Collapsed, Is.True);
        }

        [Test]
        public void B610SectionsAndCardsActOnReleaseInside()
        {
            using var s = B610("release", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, items = {
                  {'section', 'S', on_toggle = function() ffxu.log('section') end},
                  {'cards', { { title = 'A' }, { title = 'B' } }, on_select = function(i) ffxu.log('card ' .. i) end} } })");
            var section = s.Item(0);
            var card = s.Item(1).Q("mod-card");
            foreach (var (e, said) in new[] { (section, "section"), (card, "card 1") })
            {
                Vector2 at = e.worldBound.center, away = new Vector2(900, 600);
                Pointer(e, EventType.MouseDown, at);
                Assert.That(B610Said("release", said), Is.Zero, said + ": the press alone does nothing");
                Pointer(e, EventType.MouseDrag, away);
                Pointer(e, EventType.MouseUp, away);
                Assert.That(B610Said("release", said), Is.Zero, said + ": let go outside it, nothing happens");
                Pointer(e, EventType.MouseDown, at);
                Pointer(e, EventType.MouseUp, at);
                Assert.That(B610Said("release", said), Is.EqualTo(1), said + ": let go inside it, it acts once");
            }
        }

        // ---- R9, R10, R11: place and size ------------------------------------------------------------------------------

        [Test]
        public void B610AWindowUnderTheMinimapStaysWhereThePlayerDropsIt()
        {
            using var s = B610("under", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', anchor = 'under_minimap', draggable = true, items = { {'text', 'one'} } })");
            s.Views.PlaceUnderMinimapForTest(s.Window(), 900, 200);
            s.Tick();
            Assert.That(s.Root().layout.x, Is.EqualTo(900f).Within(0.5f), "under the minimap first");
            Assert.That(s.Views.DragWindowForTest(s.Window(), -300, 100), Is.True);
            s.Tick();
            Assert.That((s.Root().layout.x, s.Root().layout.y), Is.EqualTo((s.Window().DragX, s.Window().DragY)).Within(0.5f));
            Assert.That(s.Window().DragX, Is.EqualTo(600f).Within(0.5f));
        }

        [Test]
        public void B610TheGripStaysUnderThePointerOnEveryAnchor([Values("top_left", "top", "top_right", "left", "center", "right",
            "bottom_left", "bottom", "bottom_right", "under_minimap")] string anchor)
        {
            using var s = B610("grip", "ffxu.ui.window('w', { title = 'W', show = 'always', anchor = '" + anchor + "', width = 300, height = 200,\n" +
                "  resizable = true, items = { {'text', 'one'} } })");
            var grip = s.Root().Q("mod-window-resize");
            Vector2 at = grip.worldBound.center, middle = s.Root().worldBound.center;
            foreach (float way in new[] { 1f, -1f })
            {
                at = grip.worldBound.center;
                var out_ = new Vector2(Mathf.Sign(at.x - middle.x) * 40f, Mathf.Sign(at.y - middle.y) * 24f) * way;
                float w0 = s.Root().layout.width, h0 = s.Root().layout.height;
                Pointer(grip, EventType.MouseDown, at);
                Pointer(grip, EventType.MouseDrag, at + out_);
                Pointer(grip, EventType.MouseUp, at + out_);
                s.Tick();
                Vector2 now = grip.worldBound.center;
                Assert.That((now.x, now.y), Is.EqualTo((at.x + out_.x, at.y + out_.y)).Within(1f), "the grip is where it was let go");
                Assert.That(Math.Sign(s.Root().layout.width - w0), Is.EqualTo((int)way), "pulled outwards it grows, pushed in it shrinks");
                Assert.That(Math.Sign(s.Root().layout.height - h0), Is.EqualTo((int)way));
            }
        }

        [Test]
        public void B610WindowsPlacedSideBySideStayWhereTheModPutThem()
        {
            using var s = B610("side", @"
                for i, x in ipairs({ 0, 300, 0 }) do
                  ffxu.ui.window('w' .. i, { title = 'W' .. i, show = 'always', anchor = 'top_left', x = x, width = 200, items = { {'text', 'one'} } })
                end");
            Assert.That(s.Root("w1").worldBound.x, Is.EqualTo(16f).Within(0.5f));
            Assert.That((s.Root("w2").worldBound.x, s.Root("w2").worldBound.y), Is.EqualTo((316f, 16f)).Within(0.5f), "beside the first: not moved");
            Assert.That(s.Root("w3").worldBound.y, Is.GreaterThan(40f), "on the first: still stepped clear of its title");
        }

        // ---- R6, R12: the pad ------------------------------------------------------------------------------------------

        private void B610WithPad(Action<Action<GamepadState>> body)
        {
            var behaviour = InputSystem.settings.backgroundBehavior;
            var pad = InputSystem.AddDevice<Gamepad>("B610WindowPad");
            try
            {
                pad.MakeCurrent();
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                ModWindows.PadScrollFrameForTest = 1f / 60f;
                body(state => { InputSystem.QueueStateEvent(pad, state); InputSystem.Update(); });
            }
            finally
            {
                ModWindows.PadScrollFrameForTest = null;
                ModWindowInput.Clear();
                InputSystem.RemoveDevice(pad);
                InputSystem.settings.backgroundBehavior = behaviour;
            }
        }

        private const string B610TallRows = "local rows = {}\nfor i = 1, 40 do rows[i] = { 'text', 'line ' .. i } end\n";

        [Test]
        public void B610ThePadScrollsAResizableWindowsBody() => B610WithPad(send =>
        {
            using var s = B610("padres", B610TallRows +
                "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, height = 200, resizable = true, items = rows })");
            send(new GamepadState { rightStick = new Vector2(0, -1) });
            s.Pad();
            Assert.That(s.Root().Q<ScrollView>(name: "mod-body-scroll").scrollOffset.y, Is.GreaterThan(0f));
        });

        [Test]
        public void B610AWindowSaysWhatOfThePadItTakes() => B610WithPad(send =>
        {
            using var s = B610("padsays", B610TallRows +
                "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, collapsible = true, items = rows })\n" +
                "ffxu.menu.action('short', 'Short', function()\n" +
                "  ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, items = { {'text', 'one'} } })\nend)");
            send(new GamepadState());
            s.Pad();
            Assert.That((ModWindowInput.RightStick, ModWindowInput.LeftTrigger, ModWindowInput.RightTrigger), Is.EqualTo((true, true, true)),
                "more than fits, and it folds: said before the player touches the pad");
            send(new GamepadState { leftTrigger = 1f });
            s.Pad();
            Assert.That(s.Window().Collapsed, Is.True, "L2 folds it");
            s.Tick();
            s.Pad();
            Assert.That((ModWindowInput.RightStick, ModWindowInput.LeftTrigger, ModWindowInput.RightTrigger), Is.EqualTo((false, true, false)),
                "folded it scrolls nothing: the stick is the camera's again, L2 still unfolds it");
            s.Run("short");
            s.Pad();
            Assert.That((ModWindowInput.RightStick, ModWindowInput.LeftTrigger, ModWindowInput.RightTrigger), Is.EqualTo((false, false, false)),
                "all of it fits and it does not fold: it takes nothing");
        });

        // ---- R7: a bound key over a window with on_key -----------------------------------------------------------------

        [Test]
        public void B610AKeyOverAWindowWithOnKeyIsHeardOnce()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>("B610WindowKeyboard");
            var focus = typeof(FfxuKeys).GetField("_assumeFocus", B610Any);
            var cached = typeof(FfxuKeys).GetField("_assumeFocusCached", B610Any);
            try
            {
                focus.SetValue(null, true); cached.SetValue(null, true);
                Write("other", "ffxu.on('key', function(name) ffxu.log('bound ' .. name) end)", Toml("other", BeforeApi66));
                using var s = B610("keys", @"
                    ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'text', 'one'} }, on_key = function(k) ffxu.log('window ' .. k) end })
                    ffxu.on('key', function(name) ffxu.log('bound ' .. name) end)");
                Assert.That(ModKeys.Bind(UserSettings.Current, "keys", "Keys", "toggle", "Y", "Toggle"), Is.Null);
                Assert.That(ModKeys.Bind(UserSettings.Current, "other", "Other", "theirs", "U", "Theirs"), Is.Null);
                var runtime = FrameCall_B610Runtime(s);
                void Press(Key key)
                {
                    PlayerFrame(keyboard);
                    PlayerFrame(keyboard, key);
                    Assert.That(keyboard[key].wasPressedThisFrame, Is.True);
                    typeof(ModRuntime).GetMethod("BoundKeys", B610Any).Invoke(runtime, null);
                    typeof(ModWindows).GetMethod("Keys", B610Any).Invoke(s.Views, null);
                }
                Press(Key.Y);
                Assert.That((B610Said("keys", "window Y"), B610Said("keys", "bound toggle")), Is.EqualTo((0, 1)), "off the window: the bound key");
                s.Hover();
                Press(Key.Y);
                Assert.That((B610Said("keys", "window Y"), B610Said("keys", "bound toggle")), Is.EqualTo((1, 1)), "over it: the window's alone");
                Press(Key.U);
                Assert.That((B610Said("keys", "window U"), B610Said("other", "bound theirs")), Is.EqualTo((1, 1)), "another mod's key still works there");
            }
            finally
            {
                focus.SetValue(null, false); cached.SetValue(null, false);
                ModKeys.ClearForTest();
                InputSystem.RemoveDevice(keyboard);
                InputSystem.Update();
            }
        }

        private static object FrameCall_B610Runtime(B610Stage s)
        {
            object runtime = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ModRuntime));
            typeof(ModRuntime).GetField("_host", B610Any).SetValue(runtime, s.Host);
            typeof(ModRuntime).GetField("_windows", B610Any).SetValue(runtime, s.Views);
            return runtime;
        }

        // ---- R13: caps ---------------------------------------------------------------------------------------------------

        [Test]
        public void B610EveryCapInAWindowSaysWhatItLeftOut()
        {
            using var s = B610("caps", @"
                local function many(n, make) local t = {} for i = 1, n do t[i] = make(i) end return t end
                local function word(i) return 'r' .. i end
                local function show(extra)
                  ffxu.ui.window('w', { title = 'W', show = 'always', width = 900, items = {
                    {'list', many(64 + extra, word)},
                    {'cards', many(128 + extra, function(i) return { title = word(i) } end)},
                    {'cards', { { title = 'chips', chips = many(6 + extra, word) } }},
                    {'tabs', many(12 + extra, function(i) return { id = word(i), label = word(i) } end)},
                    {'table', { 'Head' }, many(64 + extra, function(i) return { word(i) } end)},
                    {'table', many(8 + extra, word), { { 'a' } }},
                  } })
                end
                show(3)
                ffxu.menu.action('one', 'One', function() show(1) end)
                ffxu.menu.action('fits', 'Fits', function() show(0) end)");
            var said = new[] { "3 more rows are not shown", "3 more cards are not shown", "+3", "+3", "3 more rows are not shown", "3 more columns are not shown" };
            for (int i = 0; i < said.Length; i++)
                Assert.That(B610Look(s.Item(i)), Does.Contain(said[i]), "item " + (i + 1));
            s.Run("one");
            Assert.That(B610Look(s.Item(0)), Does.Contain("1 more row is not shown"));
            s.Run("fits");
            for (int i = 0; i < said.Length; i++)
                Assert.That(B610Look(s.Item(i)), Does.Not.Contain(" more ").And.Not.Contain("'+"), "item " + (i + 1) + " at its cap says nothing");
            Assert.That(((ScrollView)s.Item(0)).contentContainer.childCount, Is.EqualTo(64));
        }

        [Test]
        public void B610TheCapsOutsideWindowsSaySoToo()
        {
            Write("caps2", @"
                local rows = {}
                for i = 1, 18 do rows[i] = { text = 'r' .. i } end
                local defs = { { key = 'l', label = 'L', kind = 'list', rows = function() return rows end } }
                for i = 1, 33 do defs[#defs + 1] = { key = 'b' .. i, label = 'B' } end
                ffxu.ui.settings(defs)", Toml("caps2", BeforeApi66));
            var host = Load();
            Assert.That(host.Find("caps2").Running, Is.True, host.Find("caps2").Error);
            Assert.That(_services.Calls.Any(c => c.Contains("ffxu.ui.settings: 2 more rows are not shown")), Is.True, string.Join("\n", _services.Calls));
            Assert.That(host.ReadModSettingList("caps2", "l").Note, Does.StartWith("2 more rows are not shown"));
            host.UnloadAll();
        }

        // ---- the smaller ones ----------------------------------------------------------------------------------------------

        [Test]
        public void B610AWindowThatOnlyResizesTakesThePointer()
        {
            using var s = B610("overres", "ffxu.ui.window('w', { title = 'W', show = 'always', resizable = true, items = { {'text', 'one'} } })");
            s.Hover();
            Assert.That(s.Views.PointerOverForTest, Is.True);
        }

        [Test]
        public void B610CardsEndWhereTheOtherItemsDo()
        {
            using var s = B610("cardw", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, items = { {'button', 'B'}, {'cards', { { title = 'A' } }} } })");
            Assert.That(s.Item(1).Q("mod-card").worldBound.xMax, Is.EqualTo(s.Item(0).worldBound.xMax).Within(0.5f));
        }

        [Test]
        public void B610TheBodysScrollbarLeavesTheContentWhereItWas([Values("max_height = 200", "height = 200, resizable = true")] string how)
        {
            using var s = B610("bar", "local function show(n)\n  local rows = {}\n  for i = 1, n do rows[i] = { 'button', 'line ' .. i } end\n" +
                "  ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, " + how + ", items = rows })\nend\nshow(1)\n" +
                "ffxu.menu.action('go', 'Go', function() show(40) end)");
            Rect before = s.Item(0).worldBound;
            s.Run("go");
            var bar = s.Root().Q<ScrollView>(name: "mod-body-scroll").verticalScroller;
            Assert.That(bar.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the bar is there");
            Rect after = s.Item(0).worldBound;
            Assert.That((after.x, after.width), Is.EqualTo((before.x, before.width)).Within(0.5f));
            Assert.That(bar.worldBound.xMin, Is.GreaterThanOrEqualTo(after.xMax - 0.5f), "and not over the content");
            Assert.That(bar.worldBound.xMax, Is.LessThanOrEqualTo(s.Root().worldBound.xMax), "but inside the frame");
        }

        [Test]
        public void B610TheWheelOverAReadOnlyWindowThatScrollsIsItsOwn()
        {
            using var s = B610("wheelro", B610TallRows +
                "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, items = rows })\n" +
                "ffxu.menu.action('short', 'Short', function()\n" +
                "  ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, items = { {'text', 'one'} } })\nend)");
            try
            {
                s.Pad();
                Assert.That(ModWindowInput.Wheel, Is.False, "the pointer is elsewhere");
                s.Hover();
                s.Pad();
                Assert.That(s.Views.PointerOverForTest, Is.False, "nothing to click: clicks still go through it");
                Assert.That(ModWindowInput.Wheel, Is.True, "the wheel scrolls it, and nothing else");
                s.Run("short");
                s.Pad();
                Assert.That(ModWindowInput.Wheel, Is.False, "all of it fits: the wheel is the camera's");
            }
            finally { ModWindowInput.Clear(); }
        }

        [Test]
        public void B610ToastsStandClearOfTheModsWindows()
        {
            using var s = B610("toast", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', anchor = 'bottom', width = 400, height = 300, items = { {'text', 'one'} } })
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)");
            var feed = new PickupFeed(s.Panel.Root);
            feed.Add(1, 0, 1, "A toast of the mod's", 0);
            feed.Render(1);
            s.Panel.Layout();
            var box = s.Panel.Root.Q("pickup-feed");
            Rect own = box.worldBound, window = s.Root().worldBound;
            Assert.That(own.Overlaps(window), Is.True, "in the way at first");
            var windows = new List<HudKeepOut>();
            s.Views.CollectAnchoredKeepOuts(feed.Layer, windows);
            feed.KeepClear(windows);
            s.Panel.Layout();
            Assert.That(box.worldBound.Overlaps(window), Is.False, box.worldBound + " over " + window);
            Assert.That(s.Panel.Root.worldBound.Contains(box.worldBound.min) && s.Panel.Root.worldBound.Contains(box.worldBound.max), Is.True, "on the screen");
            s.Run("shut");
            windows.Clear();
            s.Views.CollectAnchoredKeepOuts(feed.Layer, windows);
            feed.KeepClear(windows);
            s.Panel.Layout();
            Assert.That((box.worldBound.x, box.worldBound.y), Is.EqualTo((own.x, own.y)).Within(0.5f), "back at its own place");
        }

        /// <summary>What this lane does each frame costs nothing: the windows' tick, what they say they take of the pad and the
        /// wheel, and the toasts' place, with a window in the way.</summary>
        [Test]
        public void B610AFrameWithWindowsAndAToastAllocatesNothing() => B610WithPad(send =>
        {
            if (!FFXU.Runtime.Allocation.AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            using var s = B610("alloc", B610TallRows + @"
                ffxu.ui.window('w', { title = 'W', show = 'always', anchor = 'bottom', width = 400, height = 300, resizable = true, collapsible = true, items = rows })
                ffxu.ui.window('x', { title = 'X', show = 'always', anchor = 'bottom_right', width = 200, max_height = 200, items = rows })");
            send(new GamepadState { rightStick = new Vector2(0, -0.5f) });
            s.Hover();
            var feed = new PickupFeed(s.Panel.Root);
            feed.Add(1, 0, 1, "A toast of the mod's", 0);
            feed.Render(1);
            s.Panel.Layout();
            var windows = new List<HudKeepOut>(16);
            var pad = FFXU.Tests.EditMode.FrameCall.Of<Action>(s.Views, "GamepadScroll");
            var snapshot = new Snapshot();
            double now = 2;
            long bytes = FFXU.Tests.EditMode.FrameCall.BytesOf(() =>
            {
                s.Views.TickAnchored(snapshot, hidden: false, battle: false, gameMenu: false, now: now += 1.0 / 60.0, paused: false);
                pad();
                windows.Clear();
                s.Views.CollectAnchoredKeepOuts(feed.Layer, windows);
                feed.KeepClear(windows);
            });
            Assert.That(ModWindowInput.RightStick, Is.True, "the windows were at work");
            Assert.That(feed.Moved, Is.Not.EqualTo(Vector2.zero), "and the toast stood aside");
            Assert.That(bytes, Is.Zero);
        });

        // ---- docs/modding.md ------------------------------------------------------------------------------------------------

        private static string B610Docs()
        {
            for (var up = new DirectoryInfo(Application.dataPath); up != null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) return File.ReadAllText(at).Replace("\r\n", "\n");
            }
            throw new FileNotFoundException("docs/modding.md above the project");
        }

        [Test]
        public void B610TheResizableExampleInTheDocsRuns()
        {
            string text = B610Docs();
            int from = text.IndexOf("### Resizable mod windows", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            using var s = B610("docres", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), 50);
            Assert.That(s.Window("fiends").Resizable, Is.True);
        }

        [Test]
        public void B610EveryLinkInsideTheDocsHasItsHeading()
        {
            string text = B610Docs();
            var headings = new HashSet<string>();
            string prose = System.Text.RegularExpressions.Regex.Replace(text, "(?ms)^```.*?^```", "");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(prose, "(?m)^#+ (.+)$"))
            {
                string slug = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value.Trim().ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');
                string name = slug;
                for (int n = 1; !headings.Add(name); n++) name = slug + "-" + n;
            }
            var dead = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(prose, @"\]\(#([^)]+)\)"))
                if (!headings.Contains(m.Groups[1].Value)) dead.Add(m.Groups[1].Value);
            Assert.That(dead, Is.Empty);
        }
    }
}
