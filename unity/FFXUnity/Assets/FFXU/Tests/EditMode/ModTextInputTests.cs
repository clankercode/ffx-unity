// FFXU (lane B597, mp-text-input): the "text_input" window item (mod API 58): what it reads, what the player types into
// it, and that nothing else acts on those keys.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>A mod's windows on a real panel, with a keyboard, a pad and the game's own input feed beside them.</summary>
        private sealed class TypeStage : IDisposable
        {
            private readonly InputSettings.BackgroundBehavior _background;
            private readonly GameObject _go = new GameObject("mod text input test");
            private long _update = 100;
            internal readonly BattleMenuListFitTests.LayoutHost Panel = new BattleMenuListFitTests.LayoutHost();
            internal readonly VisualElement Layer = new VisualElement { name = "layer" };
            internal readonly ModHost Mods;
            internal readonly ModWindows Views;
            internal readonly GameHost Game;
            internal readonly Keyboard Keys;
            internal readonly Gamepad Pad;
            internal readonly FfxGame Native = new FfxGame(false);
            internal readonly GameInput Feed = new GameInput();
            internal int Frame = 1000;

            internal TypeStage(ModHost mods)
            {
                ModKeys.ClearForTest();
                FfxuKeys.ResetForTest();
                ModKeys.FrameForTest = Frame;
                _background = InputSystem.settings.backgroundBehavior;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                Keys = InputSystem.AddDevice<Keyboard>("ModTextInputKb");
                Keys.MakeCurrent();
                Pad = InputSystem.AddDevice<Gamepad>("ModTextInputPad");
                Pad.MakeCurrent();
                Game = _go.AddComponent<GameHost>();
                Game.ForceFocusForTest(true);
                Layer.style.width = 1280; Layer.style.height = 720;
                Panel.Root.Add(Layer);
                Mods = mods;
                Views = new ModWindows(mods);
                Views.AttachForTest(Layer);
                Views.TextsForTest.HostForTest = Game;
                Tick();
            }

            /// <summary>One frame: the windows' two passes, then layout.</summary>
            internal void Tick()
            {
                ModKeys.FrameForTest = ++Frame;
                var snap = new FFXU.Api.Snapshot();
                Views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: Frame / 60.0, paused: false);
                Views.TickFollow(snap, hidden: false, battle: false, gameMenu: false, hudView: null);
                Panel.LayoutAt(1280, 720, 1f);
            }

            internal ModWindow Window(string mod, string id = "w") => Mods.Find(mod).OpenWindows.First(w => w.Id == id);
            internal ModTextInput Input(string mod, string id, string window = "w") => Window(mod, window).Inputs.First(i => i.Id == id);
            internal TextField Box(string mod, string id, string window = "w") => Views.TextsForTest.BoxOf(Input(mod, id, window));
            internal string FocusedId => Views.TextsForTest.Focused?.Id;

            internal void Press(VisualElement on)
            {
                using var e = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = on.worldBound.center });
                e.target = on;
                on.SendEvent(e);
            }

            /// <summary>A click on a field, and the frame after it.</summary>
            internal void Click(TextField box) { Press(box.Q<TextElement>()); Tick(); }

            /// <summary>A key as the player's window sends it to the panel: its code, then its character.</summary>
            internal void Key(KeyCode code, char character = '\0', EventModifiers modifiers = EventModifiers.None)
            {
                Down(code, '\0', modifiers);
                if (character != '\0') Down(KeyCode.None, character, modifiers);
            }

            private void Down(KeyCode code, char character, EventModifiers modifiers)
            {
                if (Panel.Root.panel.focusController.focusedElement is not VisualElement at) return;
                var target = at.Q<TextElement>() ?? at;
                // as the player's window marks the editing keys: UI Toolkit's key table wants it
                if (code == KeyCode.Backspace || code == KeyCode.Delete || code == KeyCode.LeftArrow || code == KeyCode.Home) modifiers |= EventModifiers.FunctionKey;
                using var e = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, keyCode = code, character = character, modifiers = modifiers });
                e.target = target;
                target.SendEvent(e);
            }

            /// <summary>A mouse button went down there: what the end of that frame makes of it.</summary>
            internal void MouseAt(Vector2 at) { Views.TextsForTest.Pressed(at); Tick(); }

            /// <summary>The pad's presses as the host reads them before the game's input goes out.</summary>
            internal void PadPress(Vector2 pointer, bool confirm = false, bool cancel = false, bool used = true) =>
                Views.TextsForTest.ReadPad(confirm, cancel, pointer, used);

            internal void Type(string text) { foreach (char c in text) Key(KeyCode.None, c); }

            /// <summary>The device's keys down now, and the game's feed for that update.</summary>
            internal void Hold(params Key[] keys)
            {
                InputSystem.QueueStateEvent(Keys, new KeyboardState(keys));
                InputSystem.Update();
                Poll();
            }

            internal void Poll() => Feed.Poll(Native, Game.Focused, Game.Captured, ++_update);

            internal bool GameHas(Key key) => Feed.SentKeyForTest(ScanCode.Of(key).Value);

            public void Dispose()
            {
                Views.Dispose();
                Hold();
                Hold();
                Feed.ReleaseHeld(Native);
                Feed.Dispose();
                Native.Dispose();
                InputSystem.RemoveDevice(Keys);
                InputSystem.RemoveDevice(Pad);
                InputSystem.settings.backgroundBehavior = _background;
                Panel.Dispose();
                UnityEngine.Object.DestroyImmediate(_go);
                ModKeys.ClearForTest();
                FfxuKeys.ResetForTest();
            }
        }

        private const string RoomWindow =
            "function draw()\n" +
            "  ffxu.ui.window('w', { title = 'Room', width = 320, show = 'always', on_key = function(k) ffxu.log('onkey:' .. k) end, items = {\n" +
            "    { 'text_input', id = 'code', placeholder = 'Room code', max = 12,\n" +
            "      on_change = function(t) ffxu.log('change:' .. t) end, on_submit = function(t) ffxu.log('submit:' .. t) end },\n" +
            "    { 'text_input', id = 'pass', password = true, on_change = function(t) ffxu.log('pass:' .. #t) end },\n" +
            "    { 'button', 'Join', on_click = function() end } } })\n" +
            "end\n" +
            "draw()\n";

        private TypeStage Room(string extra = "")
        {
            Write("room", RoomWindow + extra, Toml("room", 58));
            var stage = new TypeStage(Load());
            Assert.That(OwnLogs(_services, "room").Where(l => l.Contains("Exception") || l.Contains("error")), Is.Empty);
            return stage;
        }

        private string[] RoomLogs(string start) =>
            _services.Calls.Where(c => c.StartsWith("log room: " + start, StringComparison.Ordinal)).Select(c => c.Substring(10)).ToArray();

        [Test]
        public void ModTextInputIsApi58()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(58));
            const string lua = "ffxu.ui.window('w', { items = { { 'text_input', id = 'a' } } })";
            Write("old", lua, Toml("old", 55));
            Write("new", lua, Toml("new", 58));
            var host = Load();
            Assert.That(host.Find("old").Error, Does.Contain("'text_input' is mod API 58 (mod.toml says api = 55)"));
            Assert.That(host.Find("new").Error, Is.Empty);
            Assert.That(host.Find("new").OpenWindows[0].Interactive, Is.True, "it takes the mouse");
        }

        [Test]
        public void ModTextInputReadsItsFields()
        {
            Write("read", "ffxu.ui.window('w', { items = {\n" +
                "  { 'text_input', id = 'plain' },\n" +
                "  { 'text_input', id = 'full', value = 'a\\tb\\nc', placeholder = 'Say\\nit', max = 4, password = true, width = 200 },\n" +
                "  { 'text_input', id = 'big', max = 9999 }, { 'text_input', id = 'small', max = 0 },\n" +
                "  { 'text_input', id = 'cut', value = 'abcdef', max = 3 } } })", Toml("read", 58));
            var w = Load().Find("read").OpenWindows[0];
            Assert.That(w.Inputs.Select(i => i.Id), Is.EqualTo(new[] { "plain", "full", "big", "small", "cut" }));
            Assert.That((w.Inputs[0].Text, w.Inputs[0].Max, w.Inputs[0].Password), Is.EqualTo(("", 64, false)));
            Assert.That((w.Inputs[1].Text, w.Inputs[1].Max, w.Inputs[1].Password), Is.EqualTo(("abc", 4, true)), "control characters go");
            Assert.That(w.Inputs[1].Placeholder, Is.EqualTo("Sayit"));
            Assert.That(w.Items[1].Width, Is.EqualTo(200));
            Assert.That((w.Inputs[2].Max, w.Inputs[3].Max), Is.EqualTo((256, 1)));
            Assert.That(w.Inputs[4].Text, Is.EqualTo("abc"), "cut at max, with no mark of it");
        }

        [TestCase("{ 'text_input' }", "needs an id")]
        [TestCase("{ 'text_input', id = 'a', on_change = 3 }", "on_change must be a function")]
        [TestCase("{ 'text_input', id = 'a' }, { 'text_input', id = 'a' }", "two text_inputs have the id 'a'")]
        public void ModTextInputRefusesABadItem(string items, string why)
        {
            Write("bad", "ffxu.ui.window('w', { items = { " + items + " } })", Toml("bad", 58));
            Assert.That(Load().Find("bad").Error, Does.Contain(why));
        }

        [Test]
        public void ModTextInputHasNoPlaceInABareWindow()
        {
            Write("bare", "ffxu.ui.window('w', { bare = true, items = { { 'text_input', id = 'a' } } })", Toml("bare", 58));
            Assert.That(Load().Find("bare").Error, Does.Contain("a bare window takes no"));
        }

        [TestCase("plain", 64, "plain")]
        [TestCase("a\u0000b\u001b\u007fc\u0085d", 64, "abcd")]
        [TestCase("a\u2028b\u2029c", 64, "abc")]
        [TestCase("ab😀", 3, "ab")]
        [TestCase("ab😀", 4, "ab😀")]
        [TestCase("é日本 한", 64, "é日本 한")]
        [TestCase("abcdef", 2, "ab")]
        [TestCase(null, 5, "")]
        public void ModTextInputCleansText(string text, int max, string expected) =>
            Assert.That(ModTextInput.Clean(text, max), Is.EqualTo(expected));

        [Test] // (halves of a pair do not survive in a TestCase attribute)
        public void ModTextInputDropsHalvesOfAPair() =>
            Assert.That(ModTextInput.Clean("a\ud83db\ude00c\ud83d", 64), Is.EqualTo("abc"));

        // The lane's first rule: while a field has the keys, none reaches the game, FFXU's shortcuts, a mod's bound keys
        // or the window's own on_key.
        [Test]
        public void ModTextInputTakesTheKeysAndNothingElseDoes()
        {
            using var s = Room();
            s.Hold(Key.W);
            Assert.That(s.GameHas(Key.W), Is.True, "the check itself: W reaches the game with no field focused");
            s.Hold();
            Assert.That(FfxuKeys.HotkeysFree(s.Game), Is.True);
            Assert.That(s.FocusedId, Is.Null, "a field takes no keys before it is asked");

            s.Click(s.Box("room", "code"));
            Assert.That(s.FocusedId, Is.EqualTo("code"));
            // the pointer over the window, as on_key wants it
            var root = s.Views.RootOfForTest(s.Window("room"));
            using (var over = PointerEnterEvent.GetPooled()) { over.target = root; root.SendEvent(over); }

            var typed = new (Key key, KeyCode code, char c)[]
            {
                (Key.W, KeyCode.W, 'w'), (Key.A, KeyCode.A, 'a'), (Key.S, KeyCode.S, 's'), (Key.D, KeyCode.D, 'd'),
                (Key.Space, KeyCode.Space, ' '), (Key.Digit1, KeyCode.Alpha1, '1'), (Key.Digit9, KeyCode.Alpha9, '9'),
                (Key.Backspace, KeyCode.Backspace, '\b'),
            };
            foreach (var (key, code, c) in typed)
            {
                s.Key(code, c);
                s.Hold(key);
                Assert.That(s.GameHas(key), Is.False, key + " must not reach the game");
                Assert.That(FfxuKeys.HotkeysFree(s.Game), Is.False, key + ": no shortcut, no mod's bound key");
                Assert.That(FfxuKeys.ScreenKeyboard(), Is.Null, key + ": no screen reads it");
                Assert.That(FfxuKeys.TextFieldFocused(), Is.True);
                s.Tick();
                s.Hold();
            }
            Assert.That(s.Input("room", "code").Text, Is.EqualTo("wasd 1"));
            Assert.That(s.Box("room", "code").value, Is.EqualTo("wasd 1"));
            Assert.That(RoomLogs("onkey"), Is.Empty, "the window's own on_key hears none of it");
            Assert.That(RoomLogs("change").Last(), Is.EqualTo("change:wasd 1"));
            Assert.That(RoomLogs("change").Length, Is.EqualTo(8), "on_change once a change");
        }

        [Test]
        public void ModTextInputHoldsF11AndF12()
        {
            using var s = Room();
            Assert.That(FfxuKeys.FullscreenKeyFree(s.Game), Is.True, "the check itself");
            s.Click(s.Box("room", "code"));
            Assert.That(FfxuKeys.FullscreenKeyFree(s.Game), Is.False);
            // F12 and the open Esc menu read their keys themselves: each asks the same flag first
            string F(string rel) => System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", rel));
            Assert.That(F("Debug/StateOverlay.cs"), Does.Contain("!ModKeys.TextInputFocused && host.Focused && FfxuKeys.Pressed(keys, FfxuAction.DeveloperPanel)"));
            Assert.That(F("UI/PauseView.cs"), Does.Contain("if (ModKeys.TextInputFocused) return;"));
            Assert.That(F("UI/NameEntryView.cs"), Does.Contain("if (ModKeys.TextInputFocused) return;"));
        }

        // A key still down when the field lets go is nobody's until it is released.
        [Test]
        public void ModTextInputKeepsAHeldKeyFromTheGameAfterItLetsGo()
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Hold(Key.W);
            s.Views.TextsForTest.Leave();
            Assert.That(s.Game.Captured, Is.False);
            Assert.That(ModKeys.TextInputFocused, Is.True, "for the rest of the frame it let go in");
            s.Tick();
            Assert.That(ModKeys.TextInputFocused, Is.False);
            s.Hold(Key.W);
            Assert.That(s.GameHas(Key.W), Is.False, "W is still down from the typing");
            s.Hold();
            s.Hold(Key.W);
            Assert.That(s.GameHas(Key.W), Is.True, "pressed anew it walks");
        }

        [Test]
        public void ModTextInputLetsGoWhenItsWindowGoes()
        {
            using var s = Room("ffxu.on('room_enter', function() ffxu.ui.close('w') end)\n");
            s.Click(s.Box("room", "code"));
            Assert.That(s.Game.Captured, Is.True);
            s.Mods.Fire(ModEvent.RoomEnter, 1, 0, "x");
            s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "closed");

            s.Mods.Reload("room");
            s.Tick();
            s.Click(s.Box("room", "code"));
            Assert.That(s.Game.Captured, Is.True);
            s.Mods.UnloadAll();
            s.Tick();
            Assert.That(s.Game.Captured, Is.False, "the mod stopped");
        }

        [Test]
        public void ModTextInputHidesAPassword()
        {
            using var s = Room();
            var box = s.Box("room", "pass");
            Assert.That(box.isPasswordField, Is.True);
            s.Click(box);
            s.Type("secret");
            Assert.That(s.Input("room", "pass").Text, Is.EqualTo("secret"));
            Assert.That(RoomLogs("pass").Last(), Is.EqualTo("pass:6"));
            GUIUtility.systemCopyBuffer = "before";
            box.SelectAll();
            s.Key(KeyCode.C, '\0', EventModifiers.Control);
            s.Key(KeyCode.X, '\0', EventModifiers.Control);
            Assert.That(GUIUtility.systemCopyBuffer, Is.EqualTo("before"), "never on the clipboard");
            Assert.That(s.Input("room", "pass").Text, Is.EqualTo("secret"));
        }

        // ---- leaving, sending and moving on (item 2) ------------------------------------------------------------------

        [Test]
        public void ModTextInputEscLeavesTheFieldAndNothingElse()
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Type("ab");
            s.Key(KeyCode.Escape, '\u001b');
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)));
            Assert.That(ModKeys.TextInputFocused, Is.True, "the Esc menu's key read asks this: not in this frame");
            s.Tick();
            Assert.That(ModKeys.TextInputFocused, Is.False);
            Assert.That(s.Mods.Find("room").OpenWindows.Count, Is.EqualTo(1), "the window stays");
            Assert.That(s.Views.IsShown(s.Window("room")), Is.True);
            Assert.That(s.Input("room", "code").Text, Is.EqualTo("ab"), "and so does the text");
            Assert.That(RoomLogs("submit"), Is.Empty);
        }

        [TestCase(KeyCode.Return)]
        [TestCase(KeyCode.KeypadEnter)]
        public void ModTextInputEnterSubmitsAndKeepsTheKeys(KeyCode enter)
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Type("ABC");
            s.Key(enter, '\n');
            Assert.That(RoomLogs("submit"), Is.EqualTo(new[] { "submit:ABC" }), "once, though the key comes as two events");
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("code"));
            s.Type("D");
            Assert.That(s.Input("room", "code").Text, Is.EqualTo("ABCD"), "it types on");
        }

        [Test]
        public void ModTextInputEnterHeldSubmitsOnce()
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Hold(Key.Enter);
            for (int i = 0; i < 4; i++) { s.Key(KeyCode.Return, '\n'); s.Tick(); }
            Assert.That(RoomLogs("submit").Length, Is.EqualTo(1), "the keyboard's repeats are not more presses");
            s.Hold();
            s.Tick();
            s.Key(KeyCode.Return, '\n');
            Assert.That(RoomLogs("submit").Length, Is.EqualTo(2));
        }

        // A chat: on_submit sends the line and empties the field; the next key types into the empty field.
        [Test]
        public void ModTextInputSubmitMayEmptyTheField()
        {
            Write("chat", "ffxu.ui.window('w', { items = { { 'text_input', id = 'line', on_submit = function(t)\n" +
                "  ffxu.log('say:' .. t) ffxu.ui.set('w', 'line', '') end } } })", Toml("chat", 58));
            using var s = new TypeStage(Load());
            s.Click(s.Box("chat", "line"));
            s.Type("hi");
            s.Key(KeyCode.Return, '\n');
            Assert.That(s.Box("chat", "line").value, Is.EqualTo(""));
            s.Type("yo");
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("yo"));
            Assert.That(_services.Calls.Count(c => c.Contains("say:hi")), Is.EqualTo(1));
        }

        [Test]
        public void ModTextInputEnterMayCloseItsWindow()
        {
            Write("once", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a', on_submit = function() ffxu.ui.close('w') end } } })",
                Toml("once", 58));
            using var s = new TypeStage(Load());
            s.Click(s.Box("once", "a"));
            s.Key(KeyCode.Return, '\n');
            s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)));
            Assert.That(s.Mods.Find("once").Error, Is.Empty);
        }

        [Test]
        public void ModTextInputTabGoesRoundTheWindowsFields()
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Key(KeyCode.Tab, '\t');
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("pass"));
            Assert.That(s.Game.Captured, Is.True, "never let go between the two");
            s.Type("x");
            Assert.That((s.Input("room", "code").Text, s.Input("room", "pass").Text), Is.EqualTo(("", "x")), "no tab in either");
            s.Key(KeyCode.Tab, '\t');
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("code"), "round");
            s.Key(KeyCode.Tab, '\t', EventModifiers.Shift);
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("pass"), "and back");
        }

        // In the order they are drawn, and never into another window.
        [Test]
        public void ModTextInputTabFollowsTheItemsOrder()
        {
            Write("two", "function draw(a, b)\n" +
                "  ffxu.ui.window('w', { items = { { 'text_input', id = a }, { 'text_input', id = 'm' }, { 'text_input', id = b } } })\nend\n" +
                "draw('x', 'y') draw('y', 'x')\n" +
                "ffxu.ui.window('other', { items = { { 'text_input', id = 'lone' } } })", Toml("two", 58));
            using var s = new TypeStage(Load());
            s.Click(s.Box("two", "y"));
            var seen = new List<string>();
            for (int i = 0; i < 3; i++) { s.Key(KeyCode.Tab, '\t'); s.Tick(); seen.Add(s.FocusedId); }
            Assert.That(seen, Is.EqualTo(new[] { "m", "x", "y" }));
            s.Click(s.Box("two", "lone", "other"));
            s.Key(KeyCode.Tab, '\t');
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("lone"), "alone in its window it keeps the keys");
        }

        [Test]
        public void ModTextInputAClickElsewhereLeaves()
        {
            using var s = Room();
            var code = s.Box("room", "code");
            var pass = s.Box("room", "pass");
            var button = s.Layer.Q<Button>() ?? (VisualElement)s.Layer.Query<Label>().Where(l => l.text == "Join").First();

            s.Click(code);
            s.MouseAt(code.worldBound.center);
            Assert.That(s.FocusedId, Is.EqualTo("code"), "on itself");
            s.Click(pass);
            s.MouseAt(pass.worldBound.center);
            Assert.That(s.FocusedId, Is.EqualTo("pass"), "on another field: that one has them");
            s.MouseAt(button.worldBound.center);
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "on a button");
            s.Click(code);
            s.MouseAt(new Vector2(1270, 710));
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "on the game");
        }

        [Test]
        public void ModTextInputPadConfirmsTheFieldUnderThePointer()
        {
            using var s = Room();
            var at = s.Box("room", "code").worldBound.center;
            s.PadPress(new Vector2(1270, 710), confirm: true);
            Assert.That(s.FocusedId, Is.Null, "the pointer is not on a field");
            s.PadPress(at, confirm: true, used: false);
            Assert.That(s.FocusedId, Is.Null, "a mouse left lying there does not take the player's Confirm");
            s.PadPress(at, cancel: true);
            Assert.That(s.FocusedId, Is.Null);

            s.PadPress(at, confirm: true);
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(("code", true)), "before the game's input goes out: it never has the press");
            s.Tick();
            s.Type("hi");
            Assert.That(s.Input("room", "code").Text, Is.EqualTo("hi"));
            s.PadPress(at, confirm: true);
            Assert.That(RoomLogs("submit"), Is.Empty, "Confirm on a focused field sends nothing");
            s.PadPress(at, cancel: true);
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "Cancel leaves");

            string host = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "GameHost.cs"));
            int read = host.IndexOf("ReadTextInputPad(this)", StringComparison.Ordinal);
            Assert.That(read, Is.GreaterThan(host.IndexOf("FfxuKeys.TickBlocked();\n                    ", StringComparison.Ordinal)));
            Assert.That(read, Is.LessThan(host.IndexOf("Pause?.ReadOpenInput(this, game)", StringComparison.Ordinal)));
        }
    }
}
