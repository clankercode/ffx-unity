// FFXU (lane B597, mp-text-input): the "text_input" window item (mod API 58): what it reads, what the player types into
// it, and that nothing else acts on those keys.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Tests.EditMode;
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
            /// <summary>Something of FFXU's or the game's hides the mods' windows (a movie, the Esc menu).</summary>
            internal bool Hidden;
            /// <summary>FFXU's Esc menu is open: "pc_menu" windows are over it.</summary>
            internal bool PcMenu;

            internal TypeStage(ModHost mods, Action<TypeStage> before = null)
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
                before?.Invoke(this);
                Tick();
            }

            /// <summary>One frame: the windows' two passes, then layout.</summary>
            internal void Tick()
            {
                ModKeys.FrameForTest = ++Frame;
                var snap = new FFXU.Api.Snapshot();
                Views.SetPcMenu(PcMenu, otherHidden: false);
                Views.TickAnchored(snap, hidden: Hidden, battle: false, gameMenu: false, now: Frame / 60.0, paused: false);
                Views.TickFollow(snap, hidden: Hidden, battle: false, gameMenu: false, hudView: null);
                Panel.LayoutAt(1280, 720, 1f);
            }

            /// <summary>Long enough without an ask for a mod to be heard again after the player left its field.</summary>
            internal void Quiet() { Frame += 61; Tick(); }

            internal ModWindow Window(string mod, string id = "w") => Mods.Find(mod).OpenWindows.First(w => w.Id == id);
            internal ModTextInput Input(string mod, string id, string window = "w") => Window(mod, window).Inputs.First(i => i.Id == id);
            internal TextField Box(string mod, string id, string window = "w") => Views.TextsForTest.BoxOf(Input(mod, id, window));
            internal string FocusedId => Views.TextsForTest.Focused?.Id;

            internal void Press(VisualElement on) => PressAt(on, on.worldBound.center);

            internal void PressAt(VisualElement on, Vector2 at)
            {
                using var e = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = at });
                e.target = on;
                on.SendEvent(e);
            }

            internal void Release(VisualElement on)
            {
                using var e = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = on.worldBound.center });
                e.target = on;
                on.SendEvent(e);
            }

            /// <summary>A click on a field (the button down and up again), and the frame after it.</summary>
            internal void Click(TextField box) { Press(box.Q<TextElement>()); Release(box.Q<TextElement>()); Tick(); }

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
        [TestCase("\ufeffK7\u200bQ2\u2060\u00ad", 64, "K7Q2")]
        [TestCase("a\u202eb\u202ac\u2066d\u2069e\u200ef\u200fg\u061c", 64, "abcdefg")]
        [TestCase("\u0645\u06cc\u200c\u062e", 64, "\u0645\u06cc\u200c\u062e")]
        [TestCase("\u2764\u200d", 64, "\u2764\u200d")]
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

        private const string ChatMod =
            "ffxu.ui.window('w', { items = { { 'text_input', id = 'line', value = 'x', on_submit = function() ffxu.log('sent') end },\n" +
            "  { 'text_input', id = 'to' } } })\n" +
            "ffxu.on('key', function() ffxu.ui.focus('w', 'line') end)\n";

        /// <summary>The mod's bound T goes down and opens its field, as the runtime raises it.</summary>
        private static void OpenChat(TypeStage s, params Key[] held)
        {
            s.Hold(held);
            s.Mods.BoundKey("chat", "open");
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("line"));
        }

        // Lane B610 (B597's follow-up b): the key that opened the field is still down, and the keyboard repeats it.
        [Test]
        public void ModTextInputTheKeyThatOpenedTheFieldTypesNothingUntilItIsUp()
        {
            Write("chat", ChatMod, Toml("chat", 58));
            using var s = new TypeStage(Load());
            OpenChat(s, Key.T);
            for (int i = 0; i < 3; i++) { s.Key(KeyCode.T, 't'); s.Tick(); }
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("x"), "held, it repeats into nothing");

            s.Hold(); // a repeat may come in the very frame the key goes up in
            s.Key(KeyCode.T, 't');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("x"), "the last repeat");
            s.Tick();
            s.Hold(Key.T);
            s.Key(KeyCode.T, 't');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("xt"), "pressed anew it is a letter");
            s.Tick();
            s.Key(KeyCode.T, 't');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("xtt"), "and held anew it repeats");
        }

        // Quick typing: the next letter is down before the key that opened the field is up.
        [Test]
        public void ModTextInputTheNextKeyTypesWhileTheOneThatOpenedTheFieldIsDown()
        {
            Write("chat", ChatMod, Toml("chat", 58));
            using var s = new TypeStage(Load());
            OpenChat(s, Key.LeftShift, Key.Slash);
            s.Key(KeyCode.Slash, '?');
            s.Tick();
            s.Hold(Key.RightShift, Key.Slash);
            s.Key(KeyCode.Slash, '?');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("x"), "Shift is no letter: the held key goes on repeating");
            s.Hold(Key.H, Key.Slash);
            s.Key(KeyCode.H, 'h');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("xh"));
        }

        [Test]
        public void ModTextInputAKeyUpAndDownAgainInOneFrameTypes()
        {
            Write("chat", ChatMod, Toml("chat", 58));
            using var s = new TypeStage(Load());
            using var edges = new PlayerUpdates();
            OpenChat(s, Key.T);
            s.Tick();
            s.Hold(Key.T);
            s.Key(KeyCode.T, 't');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("x"));
            s.Tick();
            InputSystem.QueueStateEvent(s.Keys, new KeyboardState());
            s.Hold(Key.T);
            s.Key(KeyCode.T, 't');
            Assert.That(s.Input("chat", "line").Text, Is.EqualTo("xt"));
        }

        // The other keys that do something in a field repeat too.
        [TestCase(Key.Backspace, KeyCode.Backspace, '\b')]
        [TestCase(Key.Enter, KeyCode.Return, '\n')]
        [TestCase(Key.Tab, KeyCode.Tab, '\t')]
        [TestCase(Key.Escape, KeyCode.Escape, '\u001b')]
        public void ModTextInputAKeyHeldFromTheGameDoesNothingInTheField(Key key, KeyCode code, char c)
        {
            Write("chat", ChatMod, Toml("chat", 58));
            using var s = new TypeStage(Load());
            OpenChat(s, key);
            s.Key(code, c);
            s.Tick();
            int Sent() => _services.Calls.Count(l => l.Contains("sent"));
            Assert.That((s.FocusedId, s.Input("chat", "line").Text, Sent()), Is.EqualTo(("line", "x", 0)));
            s.Hold();
            s.Tick();
            s.Hold(key);
            s.Key(code, c);
            s.Tick();
            Assert.That((s.FocusedId, s.Input("chat", "line").Text, Sent()), Is.Not.EqualTo(("line", "x", 0)), "the control: pressed anew it acts");
        }

        // A click while the player walks, and Tab from one field to the next with the last letter still down.
        [Test]
        public void ModTextInputOnlyKeysHeldFromTheGameAreDropped()
        {
            using var s = Room();
            s.Hold(Key.W);
            s.Click(s.Box("room", "code"));
            s.Key(KeyCode.W, 'w');
            Assert.That(s.Input("room", "code").Text, Is.EqualTo(""), "W was pressed to walk, not to type");
            s.Hold();
            s.Tick();

            s.Hold(Key.A);
            s.Key(KeyCode.A, 'a');
            s.Hold(Key.A, Key.Tab);
            s.Key(KeyCode.Tab, '\t');
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("pass"));
            s.Key(KeyCode.A, 'a');
            Assert.That((s.Input("room", "code").Text, s.Input("room", "pass").Text), Is.EqualTo(("a", "a")), "typing goes on in the next field");
        }

        // What the held keys rest on: in a frame the keyboard is read, then the panel hands out its key events, then the mods'
        // windows are drawn (LateUpdate).
        [Test]
        public void ModTextInputKeyEventsComeBetweenTheKeyboardAndTheWindows()
        {
            var order = UnityEngine.LowLevel.PlayerLoop.GetDefaultPlayerLoop().subSystemList.SelectMany(p => p.subSystemList).Select(p => p.type).ToList();
            var steps = new[]
            {
                typeof(UnityEngine.PlayerLoop.PreUpdate.NewInputUpdate), typeof(UnityEngine.PlayerLoop.PreUpdate.InputForUIUpdate),
                typeof(UnityEngine.PlayerLoop.PreLateUpdate.UIElementsUpdatePanels), typeof(UnityEngine.PlayerLoop.PreLateUpdate.ScriptRunBehaviourLateUpdate),
            };
            Assert.That(steps.Select(t => order.IndexOf(t)), Is.Ordered.Ascending.And.All.GreaterThanOrEqualTo(0));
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

        // ---- the mod's side: value, focus, charset (item 3) -----------------------------------------------------------

        /// <summary>A window drawn again by its mod on every room_enter, with the Lua <paramref name="item"/>.</summary>
        private TypeStage Redrawn(string item, string setup = "")
        {
            Write("re", setup + "\nfunction draw() ffxu.ui.window('w', { items = { " + item + " } }) end\ndraw()\n" +
                "ffxu.on('room_enter', draw)", Toml("re", 58));
            return new TypeStage(Load());
        }

        private static void Redraw(TypeStage s)
        {
            s.Mods.Fire(ModEvent.RoomEnter, 1, 0, "x");
            Assert.That(s.Mods.Mods.Where(m => m.Error.Length != 0).Select(m => m.Id + ": " + m.Error), Is.Empty);
            s.Tick();
        }

        [Test]
        public void ModTextInputARepeatedValueLeavesTheTypingAlone()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', value = 'start' }");
            var box = s.Box("re", "a");
            Assert.That(box.value, Is.EqualTo("start"));
            s.Click(box);
            box.SelectRange(0, 0);
            s.Type("X");
            Redraw(s);
            Assert.That((box.value, box.cursorIndex), Is.EqualTo(("Xstart", 1)), "the same value again: text and caret stay");
            s.Type("Y");
            Assert.That(box.value, Is.EqualTo("XYstart"));
            Assert.That(s.FocusedId, Is.EqualTo("a"));
        }

        // The usual shape: on_change keeps the text, every redraw passes it back.
        [Test]
        public void ModTextInputAMirroredValueNeverMovesTheCaret()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', value = text, on_change = function(t) text = t draw() end }", "text = 'abc'");
            var box = s.Box("re", "a");
            s.Click(box);
            box.SelectRange(1, 1);
            foreach (char c in "XYZ") { s.Type(c.ToString()); Redraw(s); }
            Assert.That((box.value, box.cursorIndex), Is.EqualTo(("aXYZbc", 4)));
        }

        // A filter of the same length (a code in capitals) keeps the caret where the player types.
        [Test]
        public void ModTextInputAFilteredValueKeepsTheCaret()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', value = text, on_change = function(t) text = string.upper(t) draw() end }", "text = 'AC'");
            var box = s.Box("re", "a");
            s.Click(box);
            box.SelectRange(1, 1);
            s.Type("b");
            s.Tick();
            Assert.That((box.value, box.cursorIndex), Is.EqualTo(("ABC", 2)));
        }

        [Test]
        public void ModTextInputANewValueReplacesTheTyping()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', value = 'n' .. n }", "n = 0\nffxu.on('room_enter', function() n = n + 1 end)");
            s.Click(s.Box("re", "a"));
            s.Type("zz");
            Redraw(s);
            Assert.That(s.Box("re", "a").value, Is.EqualTo("n1"));
            Assert.That(s.FocusedId, Is.EqualTo("a"), "it keeps the keys");
        }

        // A chat adds its line above the field: the field is another item then, with the same keys, text and caret.
        [Test]
        public void ModTextInputKeepsTheKeysWhenItsPlaceChanges()
        {
            Write("grow", "lines = {}\nfunction draw()\n  local items = {}\n  for _, l in ipairs(lines) do items[#items + 1] = l end\n" +
                "  items[#items + 1] = { 'text_input', id = 'line' }\n  ffxu.ui.window('w', { items = items })\nend\ndraw()\n" +
                "ffxu.on('room_enter', function() lines[#lines + 1] = { 'text', 'someone: hi' } draw() end)", Toml("grow", 58));
            using var s = new TypeStage(Load());
            s.Click(s.Box("grow", "line"));
            s.Type("abc");
            s.Box("grow", "line").SelectRange(1, 1);
            for (int i = 0; i < 3; i++) Redraw(s);
            Assert.That(s.Window("grow").Count, Is.EqualTo(4));
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(("line", true)));
            s.Type("X");
            Assert.That(s.Input("grow", "line").Text, Is.EqualTo("aXbc"));
        }

        [Test]
        public void ModTextInputTakesUnicodeAndKeepsToItsMax()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', max = 6 }");
            s.Click(s.Box("re", "a"));
            s.Type("é日한\u0007ß");
            Assert.That(s.Input("re", "a").Text, Is.EqualTo("é日한ß"));
            s.Type("abcdef");
            s.Tick();
            Assert.That((s.Input("re", "a").Text, s.Box("re", "a").value), Is.EqualTo(("é日한ßab", "é日한ßab")));
        }

        private const string FocusMod =
            "ffxu.ui.window('w', { items = { { 'text_input', id = 'a' }, { 'text_input', id = 'b' }, { 'text', 'plain' } } })\n" +
            "ffxu.on('room_enter', function() ffxu.ui.focus('w', 'b') end)\n" +
            "ffxu.on('battle_start', function() ffxu.ui.focus('w') end)\n";

        [Test]
        public void ModTextInputFocusByCode()
        {
            Write("f", FocusMod, Toml("f", 58));
            using var s = new TypeStage(Load());
            Assert.That(s.FocusedId, Is.Null);
            Redraw(s);
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(("b", true)));
            s.Type("x");
            Assert.That(s.Input("f", "b").Text, Is.EqualTo("x"));
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "focus(window) lets go");
        }

        [Test]
        public void ModTextInputFocusAnswers()
        {
            Write("ans", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a' }, { 'button', 'B', id = 'b', on_click = function() end } } })\n" +
                "local function say(ok, why) ffxu.log('ans:' .. tostring(ok) .. ':' .. tostring(why)) end\n" +
                "say(ffxu.ui.focus('w', 'a')) say(ffxu.ui.focus('w')) say(ffxu.ui.focus('none', 'a')) say(ffxu.ui.focus('w', 'b'))", Toml("ans", 58));
            Write("old", "ffxu.log('ans:' .. tostring(ffxu.ui.focus))", Toml("old", 55));
            foreach (var m in Load().Mods) Assert.That(m.Error, Is.Empty);
            Assert.That(_services.Calls.Where(c => c.StartsWith("log ans: ans:", StringComparison.Ordinal)).Select(c => c.Substring(9)), Is.EqualTo(new[]
                { "ans:true:nil", "ans:true:nil", "ans:false:no window 'none'", "ans:false:no text_input 'b' in window 'w'" }));
            Assert.That(_services.Calls.Any(c => c.Contains("log old: ans:nil")), Is.True, "not there before API 58");
        }

        // focus = true in the item: when it appears or turns true, not on every redraw (Esc must be able to leave).
        [Test]
        public void ModTextInputFocusInTheItemAsksOnce()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', focus = on }", "on = true\nffxu.on('battle_start', function() on = not on draw() end)");
            Assert.That(s.FocusedId, Is.EqualTo("a"), "with its window");
            s.Key(KeyCode.Escape);
            s.Tick();
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null);
            s.Quiet();
            for (int i = 0; i < 2; i++) { s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x"); s.Tick(); }
            Assert.That(s.FocusedId, Is.EqualTo("a"), "off and on again asks anew");
        }

        // A mod may draw its window under the loading screen, which holds the input.
        [Test]
        public void ModTextInputFocusInTheItemWaitsUntilTheInputIsFree()
        {
            Write("re", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a', focus = true } } })", Toml("re", 58));
            using var s = new TypeStage(Load(), stage => stage.Game.Capture(this, true));
            for (int i = 0; i < 3; i++) s.Tick();
            Assert.That(s.FocusedId, Is.Null, "the loading screen has the input");
            s.Game.Capture(this, false);
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("a"));
            s.Key(KeyCode.Escape);
            for (int i = 0; i < 5; i++) s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "answered once: Esc is not undone");
        }

        [Test]
        public void ModTextInputFocusInTheItemWaitsForItsWindow()
        {
            Write("re", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a', focus = true } } })", Toml("re", 58));
            using var s = new TypeStage(Load(), stage => stage.Hidden = true); // its field is not even made yet
            for (int i = 0; i < 3; i++) s.Tick();
            Assert.That(s.FocusedId, Is.Null, "a movie or the Esc menu hides it");
            s.Hidden = false;
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("a"));

            s.Hidden = true;
            s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "hidden: it lets go");
            s.Hidden = false;
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("a"), "taken from it by the hiding, not left by the player: it has the keys again");

            s.Key(KeyCode.Escape);
            s.Tick();
            s.Hidden = true;
            s.Tick();
            s.Hidden = false;
            s.Tick();
            Assert.That(s.FocusedId, Is.Null, "the player left it");
        }

        [Test]
        public void ModTextInputFocusInTheItemDoesNotQueueBehindAnotherField()
        {
            Write("mine", "ffxu.ui.window('w', { items = { { 'text_input', id = 'm' } } })", Toml("mine", 58));
            using var s = Redrawn("{ 'text_input', id = 'a', focus = on }", "on = false\nffxu.on('battle_start', function() on = true draw() end)");
            s.Click(s.Box("mine", "m"));
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("m"));
            s.Key(KeyCode.Escape);
            for (int i = 0; i < 3; i++) s.Tick();
            Assert.That(s.FocusedId, Is.Null, "leaving one field is not entering another mod's");
        }

        // Seen in the player: the Esc menu's practice run at boot took the keys from the field that had just got them.
        [Test]
        public void ModTextInputKeepsTheKeysThroughTheEscMenusWarmUp()
        {
            Write("re", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a', focus = true } } })", Toml("re", 58));
            using var s = new TypeStage(Load());
            Assert.That(s.FocusedId, Is.EqualTo("a"));
            var go = new GameObject("mod text input menu");
            PauseView menu = null;
            try
            {
                menu = new PauseView(s.Panel.Root, go.AddComponent<Ui>());
                menu.DryOpenForTest(s.Game);
                s.Tick();
                Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(("a", true)), "the practice run changes nothing the player sees");
            }
            finally
            {
                menu?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // The mods' "update" is about 30 a second: at 60 fps and more its asks are frames apart.
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(10)]
        public void ModTextInputFocusAskedAgainAndAgainCannotHoldThePlayer(int framesApart)
        {
            Write("f", FocusMod, Toml("f", 58));
            using var s = new TypeStage(Load());
            void Asks(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    for (int n = 1; n < framesApart; n++) s.Tick();
                    Redraw(s);
                    Assert.That((s.FocusedId, s.Game.Captured), Is.EqualTo(((string)null, false)), "ask " + i);
                }
            }
            Redraw(s);
            Assert.That(s.FocusedId, Is.EqualTo("b"));
            s.Key(KeyCode.Escape);
            Asks(130 / framesApart); // over two seconds: each ask starts the wait again
            s.Quiet();
            Redraw(s);
            Assert.That(s.FocusedId, Is.EqualTo("b"), "after a quiet second an ask is heard again");

            s.MouseAt(new Vector2(1200, 700));
            Asks(4);
            s.Quiet();
            Redraw(s);
            s.PadPress(default, cancel: true);
            Asks(4);
        }

        [Test]
        public void ModTextInputFocusTurnedOnAndOffCannotHoldThePlayer()
        {
            using var s = Redrawn("{ 'text_input', id = 'a', focus = on }", "on = true\nffxu.on('battle_start', function() on = not on draw() end)");
            Assert.That(s.FocusedId, Is.EqualTo("a"));
            s.Key(KeyCode.Escape);
            for (int i = 0; i < 130; i++)
            {
                s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
                s.Tick();
                Assert.That(s.FocusedId, Is.Null, "frame " + i);
            }
        }

        // What the player does with the mod is an ask of the player's own: its button or its key opens the field at once.
        [Test]
        public void ModTextInputFocusFromThePlayersOwnActionIsHeardAtOnce()
        {
            Write("f", "ffxu.ui.window('w', { items = { { 'text_input', id = 'a' }, { 'button', 'Chat', on_click = function() ffxu.ui.focus('w', 'a') end } } })\n" +
                "ffxu.on('key', function() ffxu.ui.focus('w', 'a') end)\n" +
                "ffxu.on('room_enter', function() ffxu.ui.focus('w', 'a') end)\n", Toml("f", 58));
            using var s = new TypeStage(Load());
            Redraw(s);
            s.Key(KeyCode.Escape);
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null);
            s.Mods.Click(s.Window("f"), 1);
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("a"), "its button");
            s.Key(KeyCode.Escape);
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null);
            s.Mods.BoundKey("f", "chat");
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("a"), "its key");
        }

        // FFXU's Esc menu holds the input in its own way (PcCaptured), and "pc_menu" windows are on the screen over it.
        [Test]
        public void ModTextInputFocusByCodeLeavesTheEscMenuItsKeys()
        {
            Write("f", "function draw(on) ffxu.ui.window('w', { show = 'pc_menu', items = { { 'text_input', id = 'a', focus = on } } }) end\ndraw(false)\n" +
                "ffxu.on('room_enter', function() ffxu.ui.focus('w', 'a') end)\n" +
                "ffxu.on('battle_start', function() draw(true) end)", Toml("f", 58));
            using var s = new TypeStage(Load(), stage => { stage.PcMenu = stage.Hidden = true; stage.Game.CapturePcMenu(true); });
            Assert.That(s.Views.IsShown(s.Window("f")), Is.True, "over the menu");
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null, "ffxu.ui.focus");
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            for (int i = 0; i < 3; i++) s.Tick();
            Assert.That(s.FocusedId, Is.Null, "focus = true");
            s.Click(s.Box("f", "a"));
            Assert.That(s.FocusedId, Is.EqualTo("a"), "the player's click");
        }

        [Test]
        public void ModTextInputFocusOfOneModKeepsAnothersWaiting()
        {
            Write("a", "ffxu.ui.window('w', { items = { { 'text_input', id = 'chat', focus = true } } })", Toml("a", 58));
            Write("f", FocusMod, Toml("f", 58));
            using var s = new TypeStage(Load(), stage => stage.Game.Capture(this, true));
            Redraw(s);
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            s.Tick();
            Assert.That(s.FocusedId, Is.Null);
            s.Game.Capture(this, false);
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("chat"), "the other mod's asks were its own");
        }

        // A mod may catch the refusal: the window then goes on with what it had, never with half a field.
        [TestCase("{ 'text_input' }")]
        [TestCase("{ 'text_input', id = 'a', on_change = 3 }")]
        [TestCase("{ 'text_input', id = 'a', color = 'no colour' }")]
        [TestCase("{ 'text_input', id = 'a', align = 'up' }")]
        [TestCase("{ 'text_input', id = 'a', width = 'wide' }")]
        [TestCase("{ 'text_input', id = 'a', max = 'many' }")]
        [TestCase("{ 'text_input', id = 'a' }, { 'text_input', id = 'a' }")]
        public void ModTextInputARefusedItemLeavesTheWindowsDrawing(string items)
        {
            Write("bad", "ffxu.ui.window('w', { items = { { 'text', 'x' }, { 'text', 'y', id = 'y' } } })\n" +
                "ffxu.on('room_enter', function() ffxu.log('ok:' .. tostring(pcall(ffxu.ui.window, 'w', { items = { " + items + " } }))) end)\n" +
                "ffxu.on('battle_start', function() ffxu.ui.window('w', { items = { { 'text_input', id = 'now' } } }) end)", Toml("bad", 58));
            Write("other", "ffxu.on('room_enter', function() ffxu.ui.window('w', { items = { { 'text_input', id = 'o' } } }) end)", Toml("other", 58));
            using var s = new TypeStage(Load());
            Redraw(s);
            Assert.That(_services.Calls.Any(c => c.Contains("ok:false")), Is.True, "it is refused");
            Assert.That(s.Window("bad").Items.Where(i => i.Kind == ModItemKind.TextInput && i.Input == null), Is.Empty, "no item is half a field");
            Assert.That(s.Box("other", "o"), Is.Not.Null, "every mod's windows are drawn");
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            s.Tick();
            Assert.That(s.Box("bad", "now")?.panel, Is.Not.Null, "and the window takes a good item after it");
        }

        // An empty field must not look filled in.
        [Test]
        public void ModTextInputPlaceholderIsDimmerThanTyping()
        {
            using var s = Room();
            var box = s.Box("room", "code");
            var text = box.Q<TextElement>();
            Color placeholder = text.resolvedStyle.color, ground = box.Q(className: TextField.inputUssClassName).resolvedStyle.backgroundColor;
            s.Click(box);
            Assert.That(text.resolvedStyle.color, Is.EqualTo(placeholder), "it is still there, and dim, while the empty field has the keys");
            s.Type("abc");
            s.Tick();
            Color typed = text.resolvedStyle.color;
            TestContext.WriteLine($"placeholder {placeholder} typed {typed} on {ground}; classes {string.Join(" ", text.GetClasses())} / {string.Join(" ", text.parent.GetClasses())}");
            Assert.That(ground.a, Is.EqualTo(1f));
            Assert.That(Luminance(placeholder) / Luminance(typed), Is.InRange(0.5f, 0.62f), "dimmer than typed text");
            Assert.That((Luminance(placeholder) + 0.05f) / (Luminance(ground) + 0.05f), Is.GreaterThanOrEqualTo(3f), "and still easy to read");
        }

        /// <summary>WCAG's relative luminance.</summary>
        private static float Luminance(Color c) => 0.2126f * Mathf.GammaToLinearSpace(c.r) + 0.7152f * Mathf.GammaToLinearSpace(c.g) + 0.0722f * Mathf.GammaToLinearSpace(c.b);

        [TestCase("click")]
        [TestCase("code")]
        [TestCase("item")]
        public void ModTextInputTakesTheKeysWithTheCaretAtTheEnd(string how)
        {
            Write("f", "on = false\nfunction draw() ffxu.ui.window('w', { width = 320, items = { { 'text_input', id = 'a', value = 'hello', focus = on } } }) end\ndraw()\n" +
                "ffxu.on('room_enter', function() " + (how == "item" ? "on = true draw()" : "ffxu.ui.focus('w', 'a')") + " end)", Toml("f", 58));
            using var s = new TypeStage(Load());
            var box = s.Box("f", "a");
            box.SelectRange(0, 0);
            if (how == "click")
            {
                var at = box.Q<TextElement>().worldBound;
                s.PressAt(box.Q<TextElement>(), new Vector2(at.xMin + 1, at.center.y));
                s.Tick();
            }
            else Redraw(s);
            Assert.That((s.FocusedId, box.cursorIndex, box.selectIndex), Is.EqualTo(("a", 5, 5)));
            s.Type("!");
            Assert.That(s.Input("f", "a").Text, Is.EqualTo("hello!"));

            // a click in the field that has the keys is the player's own choice of a place, and no frame moves it
            box.SelectRange(2, 2);
            s.Tick();
            s.Tick();
            Assert.That(box.cursorIndex, Is.EqualTo(2));
        }

        // The player who left the field and then clicks its window, on no control of it, is back with the mod.
        [Test]
        public void ModTextInputAClickOnItsWindowEndsTheWait()
        {
            Write("f", "ffxu.ui.window('w', { width = 320, items = { { 'text', 'plain' }, { 'text_input', id = 'b' } } })\n" +
                "ffxu.on('room_enter', function() ffxu.ui.focus('w', 'b') end)", Toml("f", 58));
            using var s = new TypeStage(Load());
            Redraw(s);
            Assert.That(s.FocusedId, Is.EqualTo("b"));
            var window = s.Box("f", "b").parent.parent;

            // leaving by that same click is leaving: the mod does not take the keys back
            var plain = window.worldBound.min + new Vector2(2, 2);
            s.PressAt(window, plain);
            s.MouseAt(plain);
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null, "the click that leaves the field does not call it back");

            s.PressAt(window, plain);
            s.MouseAt(plain);
            Redraw(s);
            Assert.That(s.FocusedId, Is.EqualTo("b"), "the next one is the player's wish");
        }

        [Test]
        public void ModTextInputRefusesTheCopyCommandsOnAPassword()
        {
            using var s = Room();
            foreach (string id in new[] { "code", "pass" })
            {
                var box = s.Box("room", id);
                s.Click(box);
                s.Type("secret");
                foreach (string command in new[] { "Copy", "Cut" })
                {
                    GUIUtility.systemCopyBuffer = "before";
                    box.SelectAll();
                    using (var e = ValidateCommandEvent.GetPooled(command)) { e.target = box.Q<TextElement>(); box.SendEvent(e); }
                    using (var e = ExecuteCommandEvent.GetPooled(command)) { e.target = box.Q<TextElement>(); box.SendEvent(e); }
                    if (id == "pass") Assert.That((GUIUtility.systemCopyBuffer, s.Input("room", id).Text), Is.EqualTo(("before", "secret")), command);
                    else if (command == "Copy") Assert.That(GUIUtility.systemCopyBuffer, Is.EqualTo("secret"), "the control: a plain field copies");
                }
            }
        }

        // An input method in the middle of a character has Enter, Tab and Esc, but not a password's text.
        [Test]
        public void ModTextInputRefusesTheCopyKeysOnAPasswordWhileComposing()
        {
            using var s = Room();
            foreach (string id in new[] { "code", "pass" })
            {
                var box = s.Box("room", id);
                s.Click(box);
                s.Type("secret");
                s.Views.TextsForTest.ComposingForTest = true;
                foreach (var key in new[] { KeyCode.C, KeyCode.X })
                {
                    GUIUtility.systemCopyBuffer = "before";
                    box.SelectAll();
                    s.Key(key, '\0', EventModifiers.Control);
                    if (id == "pass") Assert.That((GUIUtility.systemCopyBuffer, s.Input("room", id).Text), Is.EqualTo(("before", "secret")), key.ToString());
                    else if (key == KeyCode.C) Assert.That(GUIUtility.systemCopyBuffer, Is.EqualTo("secret"), "the control: a plain field copies");
                }
                s.Key(KeyCode.Escape);
                Assert.That(s.FocusedId, Is.EqualTo(id), "Esc is the input method's");
                s.Views.TextsForTest.ComposingForTest = false;
            }
        }

        // A field with something in it looks filled in, whoever put it there and whoever has the keys.
        [Test]
        public void ModTextInputOnlyAnEmptyFieldLooksEmpty()
        {
            Write("v", "local step = 0\n" +
                "local function draw(v) ffxu.ui.window('w', { width = 320, items = { { 'text_input', id = 'a', placeholder = 'Name', max = 8, value = v }, { 'text_input', id = 'b' } } }) end\n" +
                "draw('Player')\n" +
                "local steps = { function() draw('') end, function() draw('Rikku') end, function() ffxu.ui.set('w', 'a', '') end,\n" +
                "  function() ffxu.ui.set('w', 'a', 'Yuna') end, function() ffxu.ui.set('w', 'a', '\\t\\n') end, function() ffxu.ui.set('w', 'a', 'abcdefghijkl') end, function() draw('') ffxu.ui.set('w', 'a', '') end }\n" +
                "ffxu.on('room_enter', function() step = step + 1 steps[step]() end)", Toml("v", 58));
            using var s = new TypeStage(Load());
            var box = s.Box("v", "a");
            void Looks(string text, string when)
            {
                s.Tick();
                s.Tick();
                Assert.That(box.value, Is.EqualTo(text), when);
                Color32 color = box.Q<TextElement>().resolvedStyle.color;
                Assert.That((color.r, color.g, color.b), Is.EqualTo(text.Length == 0 ? ((byte)176, (byte)195, (byte)196) : ((byte)244, (byte)245, (byte)236)), when);
            }
            var texts = new[] { "Player", "", "Rikku", "", "Yuna", "", "abcdefgh", "" };
            for (int i = 0; i < texts.Length; i++)
            {
                if (i > 0) Redraw(s);
                Looks(texts[i], $"step {i}, without the keys");
                s.Click(box);
                Looks(texts[i], $"step {i}, with the keys");
                s.Key(KeyCode.Escape);
                Looks(texts[i], $"step {i}, after them");
            }
            s.Click(box);
            s.Type("xy");
            Looks("xy", "typed into the empty field");
            s.Key(KeyCode.Backspace);
            s.Key(KeyCode.Backspace);
            Looks("", "emptied by the player");
            s.Type("x");
            Looks("x", "typed");
            s.Click(s.Box("v", "b"));
            Looks("x", "typed, and left");
        }

        // The airship's password screen has a text box of its own, which a click on a window beside it gives the keys back to.
        [Test]
        public void ModTextInputAClickBesideThePasswordScreenKeepsTheKeys()
        {
            Write("air", "ffxu.ui.window('w', { width = 320, show = { 'field', 'password' }, items = {\n" +
                "  { 'text_input', id = 'a', password = true }, { 'button', 'Go', on_click = function() end } } })", Toml("air", 58));
            using var s = new TypeStage(Load());
            var screen = new NameEntryView(s.Panel.Root);
            screen.Layer.style.height = 200; // its layer beside the window, not over it
            s.Layer.BringToFront();
            s.Views.NameEntryForTest = screen;
            screen.OpenForTest(new NameEntrySession
            {
                seq = 1, target = -1, max_chars = 10, max_bytes = 31, language = "us", prompt = "Please enter password.", default_name = "", current_name = "",
                pages = new[] { new NameEntryPage { label = "ABC", chars = "ABCDEFGHIJ".Select(c => c.ToString()).ToArray() } },
            });
            FrameCall.Set(screen, "_openedFrame", -1); // EditMode stays in the frame it opened in, whose keys it drops
            s.Views.SetNameEntry(true, true);
            s.Tick();
            screen.RestoreFocusAfterOverlayClick();
            s.Type("A");
            Assert.That(screen.CurrentText, Is.EqualTo("A"), "the control: the screen's own box has the keys");

            for (int click = 1; click <= 2; click++)
            {
                s.Click(s.Box("air", "a"));
                Assert.That(s.FocusedId, Is.EqualTo("a"), "click " + click);
                s.Type("B");
                Assert.That((s.Input("air", "a").Text, screen.CurrentText), Is.EqualTo((new string('B', click), "A")), "click " + click);
            }

            s.Key(KeyCode.Escape);
            s.Tick();
            s.Tick();
            s.Type("C");
            Assert.That((s.FocusedId, s.Input("air", "a").Text, screen.CurrentText), Is.EqualTo(((string)null, "BB", "AC")), "the field let go: the screen's box types again");

            s.Click(s.Box("air", "a"));
            var button = s.Views.RootOfForTest(s.Window("air")).Q<Button>();
            s.Press(button);
            s.Release(button);
            s.MouseAt(button.worldBound.center);
            s.Tick();
            s.Type("D");
            Assert.That((s.FocusedId, s.Input("air", "a").Text, screen.CurrentText), Is.EqualTo(((string)null, "BB", "ACD")), "and after a click on the window's button");
        }

        [Test]
        public void ModTextInputCostsNoAllocationsWhileNothingIsTyped()
        {
            using var s = Room();
            var texts = s.Views.TextsForTest;
            void Still(string what)
            {
                s.Tick();
                s.Tick();
                long bytes = Allocations.LeastBytes(() =>
                {
                    long at = AllocCounter.TotalBytes();
                    for (int i = 0; i < 100; i++) { texts.BeginMoves(); texts.EndMoves(); texts.Settle(s.Views); }
                    return AllocCounter.Since(at);
                });
                Assert.That(bytes, Is.Zero, what);
            }
            Still("an idle field");
            s.Click(s.Box("room", "code"));
            Still("a field with the keys");
            texts.Leave();
            s.Tick();
            s.Hold(Key.W);
            s.Click(s.Box("room", "code"));
            Still("with a key held since before");
            s.Key(KeyCode.W, 'w');
            Assert.That(s.Input("room", "code").Text, Is.Empty, "the check itself: W is held still");
        }

        [Test]
        public void ModTextInputFocusByCodeTakesNobodysKeys()
        {
            Write("f", FocusMod, Toml("f", 58));
            Write("mine", "ffxu.ui.window('w', { items = { { 'text_input', id = 'm' } } })", Toml("mine", 58));
            using var s = new TypeStage(Load());
            s.Click(s.Box("mine", "m"));
            Redraw(s);
            Assert.That(s.FocusedId, Is.EqualTo("m"), "another mod's field keeps the keys");
            s.Mods.Fire(ModEvent.BattleStart, 1, 0, "x");
            s.Tick();
            Assert.That(s.FocusedId, Is.EqualTo("m"), "and focus(window) lets go of its own window's only");
            s.Views.TextsForTest.Leave();
            s.Tick();

            s.Game.Capture(this, true); // FFXU's own dialog or launcher has the input
            Redraw(s);
            Assert.That(s.FocusedId, Is.Null);
            s.Game.Capture(this, false);
            for (int i = 0; i < 4; i++) s.Tick();
            Assert.That(s.FocusedId, Is.Null, "and the ask is not kept for later");
        }
    }
}
