// FFXU (lane ui-api66-wire): mod API 66: the keyboard and the pad on the control under the pointer, the keys a window names, and
// that neither the game nor anything else of FFXU's gets such a press too.
using System;
using System.Linq;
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
        /// <summary>A window under the pointer, and the frames as the game has them: the windows' keys are read before the game's input goes out.</summary>
        private sealed class KeyStage : IDisposable
        {
            internal readonly TypeStage On;
            private readonly PlayerUpdates _edges = new PlayerUpdates();
            private readonly string _mod;

            internal KeyStage(ModHost host, string mod)
            {
                _mod = mod;
                On = new TypeStage(host);
                On.Views.PointerInUseForTest = true;
                On.Tick();
            }

            internal ModItem Item(string id) => On.Window(_mod).Items.First(i => i.Id == id);
            internal VisualElement Part(string name, int nth = 0) => On.Views.RootOfForTest(On.Window(_mod)).Query(name).ToList()[nth];

            /// <summary>The pointer goes onto an element.</summary>
            internal void Over(VisualElement e)
            {
                var root = On.Views.RootOfForTest(On.Window(_mod));
                using (var n = PointerEnterEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = e.worldBound.center })) { n.target = root; root.SendEvent(n); }
                using (var o = PointerOverEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = e.worldBound.center })) { o.target = e; e.SendEvent(o); }
            }

            /// <summary>One frame with these keys (and pad buttons) down.</summary>
            internal void Frame(GamepadState pad = default, params Key[] keys)
            {
                InputSystem.QueueStateEvent(On.Keys, new KeyboardState(keys));
                InputSystem.QueueStateEvent(On.Pad, pad);
                InputSystem.Update();
                ModKeys.FrameForTest = On.Frame + 1; // the frame the windows' tick below is in too
                ModKeys.ReadTextInputPad(On.Game);
                ModKeys.ReadWindowKeys(On.Game);
                On.Poll();
                On.Tick();
            }

            internal void Press(Key key) { Frame(default, key); Frame(); }
            internal void Press(GamepadButton button) { Frame(new GamepadState().WithButton(button)); Frame(); }

            public void Dispose() { On.Dispose(); _edges.Dispose(); }
        }

        private KeyStage Api66Keys(string id, string items, string window = "", string more = "")
        {
            Write(id, Api66Lua + "draw({ " + items + " }, { " + window + " })\n" + more, Toml(id, 66));
            var host = Load();
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            return new KeyStage(host, id);
        }

        private const string Api66Controls = "{ 'checkbox', 'C', id = 'c', on_change = said('c') }, { 'choice', 'O', id = 'o', options = { 'x', 'y', 'z' }, value = 'x', on_change = said('o') }, "
            + "{ 'number', 'N', id = 'n', value = 5, max = 7, on_change = said('n') }, { 'text', 'words', id = 't' }";

        [Test]
        public void Api66TheControlUnderThePointerIsWorkedByTheKeysAndTheGameGetsNone()
        {
            using var s = Api66Keys("keys66", Api66Controls);
            s.Over(s.Part("mod-check"));
            s.Frame(default, Key.Enter);
            Assert.That((s.Item("c").Checked, s.On.GameHas(Key.Enter)), Is.EqualTo((true, false)));
            Assert.That(FfxuKeys.ScreenKeyboard(), Is.Null, "nor does a screen of FFXU's, for the rest of that frame");
            s.Frame(default, Key.Enter);
            Assert.That((s.Item("c").Checked, s.On.GameHas(Key.Enter)), Is.EqualTo((true, false)), "held, it is neither a second press nor the game's");
            s.Frame();

            s.Over(s.Part("mod-choice-box"));
            s.Press(Key.RightArrow);
            Assert.That(s.Item("o").Selected, Is.EqualTo(2), "a step without opening it");
            s.Press(Key.Enter);
            Assert.That(s.Item("o").Open, Is.True);
            s.Over(s.Part("mod-option", 2));
            s.Press(Key.Enter);
            Assert.That((s.Item("o").Open, s.Item("o").Selected), Is.EqualTo((false, 3)));

            s.Over(s.Part("mod-number-value"));
            s.Frame(default, Key.LeftArrow);
            Assert.That((s.Item("n").Number, s.On.GameHas(Key.LeftArrow)), Is.EqualTo((4d, false)));
            s.Frame();
            Assert.That(Api66Log("keys66"), Is.EqualTo(new[] { "c(true,c)", "o(y,o)", "o(z,o)", "n(4,n)" }));
        }

        [Test]
        public void Api66TheControlUnderThePointerIsWorkedByThePad()
        {
            using var s = Api66Keys("pad66", Api66Controls);
            s.Over(s.Part("mod-check"));
            s.Press(GamepadButton.South);
            s.Over(s.Part("mod-choice-box"));
            s.Press(GamepadButton.DpadLeft);
            s.Press(GamepadButton.South);
            Assert.That(s.Item("o").Open, Is.True);
            s.Press(GamepadButton.South);
            Assert.That(s.Item("o").Open, Is.False, "and shut again");
            s.Over(s.Part("mod-number-value"));
            s.Press(GamepadButton.DpadRight);
            Assert.That(Api66Log("pad66"), Is.EqualTo(new[] { "c(true,c)", "o(z,o)", "n(6,n)" }));
        }

        [Test]
        public void Api66KeysAreTheGamesOffAControlAndWhenTheMouseIsNotInUse()
        {
            using var s = Api66Keys("off66", Api66Controls + ", { 'checkbox', 'D', id = 'd', disabled = true, on_change = said('d') }");
            foreach (var at in new[] { s.Part("mod-check", 1), s.On.Views.RootOfForTest(s.On.Window("off66")).Q<Label>(className: "ui-title") })
            {
                s.Over(at);
                s.Frame(default, Key.Enter);
                Assert.That(s.On.GameHas(Key.Enter), Is.True, at.name);
                s.Frame();
            }
            s.On.Views.PointerInUseForTest = false;
            s.Over(s.Part("mod-check"));
            s.Frame(default, Key.Enter);
            Assert.That((s.On.GameHas(Key.Enter), s.Item("c").Checked), Is.EqualTo((true, false)), "a mouse left lying on a window");
            s.Frame();
            s.On.Views.PointerInUseForTest = true;
            s.On.Game.Capture(this, true);
            s.Press(Key.Enter);
            Assert.That(s.Item("c").Checked, Is.False, "a screen of FFXU's has the input");
            s.On.Game.Capture(this, false);
            Assert.That(Api66Log("off66"), Is.Empty);
        }

        [Test]
        public void Api66ADirectionHeldOnANumberRepeatsAndTellsOnce()
        {
            using var s = Api66Keys("rep66", "{ 'number', 'N', id = 'n', on_change = said('n') }");
            s.Over(s.Part("mod-number-value"));
            var until = System.Diagnostics.Stopwatch.StartNew();
            s.Frame(default, Key.RightArrow);
            Assert.That(s.Item("n").Number, Is.EqualTo(1));
            // the repeat runs on the real clock: frames until it came, not a time it must come in
            while (s.Item("n").Number < 4 && until.Elapsed.TotalSeconds < 30) { System.Threading.Thread.Sleep(5); s.Frame(default, Key.RightArrow); }
            Assert.That((s.Item("n").Number, s.On.GameHas(Key.RightArrow)), Is.EqualTo((4d, false)));
            Assert.That(Api66Log("rep66"), Is.Empty);
            s.Frame();
            Assert.That(Api66Log("rep66"), Is.EqualTo(new[] { "n(4,n)" }));
        }

        // Review 3, P4: a number is not fitted again while the player has it, and nothing did it when he let the key go. (The mod's own
        // word ends the edit under his hand.)
        [Test]
        public void Api66AValueThatGotLongerUnderAHeldKeyIsInItsColumnOnceLetGo([Values(true, false)] bool slider, [Values(false, true)] bool modEnds)
        {
            string number = "{ 'number', 'Gil', id = 'n', value = 1, min = 0, max = 1000000, step = 250000, slider = " + (slider ? "true" : "false") + " }";
            using var s = Api66Keys("grow66", "{ 'text', 'start' }", "", "n = -1\naction('next', function() n = n + 1; ffxu.ui.close('w'); draw({ " + Api66InTheLeftColumn(number)
                + " }, { width = 240 + 16 * n }) end)\naction('set', function() ffxu.ui.set('w', 'n', 1000000) end)");
            var bad = new System.Collections.Generic.List<string>();
            double now = 1000;
            void Frames(int count, params Key[] keys) { for (int i = 0; i < count; i++) { s.On.Views.NowForTest = now += 0.05; s.Frame(default, keys); } }
            for (int width = 240; width <= 480; width += 16)
            {
                s.On.Mods.RunAction("grow66", "next");
                Frames(8);
                s.Over(s.Part("mod-number-value"));
                Frames(60, Key.RightArrow);
                Assert.That((s.Item("n").Number, s.Item("n").Editing), Is.EqualTo((1000000d, true)), "held to its end");
                if (modEnds)
                {
                    s.On.Mods.RunAction("grow66", "set");
                    Assert.That(s.Item("n").Editing, Is.False);
                }
                Frames(10);
                var column = s.Part("mod-section");
                foreach (string part in new[] { "minus", "track", "value", "plus" })
                    if (s.Part("mod-number-" + part) is var e && Api66Seen(e) && e.worldBound.xMax > column.worldBound.xMax + 0.6f) bad.Add($"{width} wide: {Api66Place(e)} is past {Api66Place(column)}");
            }
            Assert.That(bad, Is.Empty);
        }

        [Test]
        public void Api66ReadingTheKeysOfAControlEachFrameAllocatesNothing()
        {
            if (!FFXU.Runtime.Allocation.AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            using var s = Api66Keys("alloc66", Api66Controls, "keys = { J = said('J') }");
            foreach (string part in new[] { "mod-check", "mod-choice-box", "mod-number-value" })
            {
                s.Over(s.Part(part));
                s.Frame();
                Assert.That(FFXU.Tests.EditMode.FrameCall.BytesOf(() => ModKeys.ReadWindowKeys(s.On.Game)), Is.Zero, part);
            }
        }

        [Test]
        public void Api66AKeyAWindowNamesIsItsOwnWhileThePointerIsOnIt()
        {
            using var s = Api66Keys("named66", "{ 'text', 'words', id = 't' }", "keys = { J = said('J') }");
            s.Frame(default, Key.J);
            Assert.That(s.On.GameHas(Key.J), Is.True, "the pointer is elsewhere");
            s.Frame();
            s.Over(s.On.Views.RootOfForTest(s.On.Window("named66")).Q<Label>(className: "ui-title"));
            s.Frame(default, Key.J, Key.K);
            Assert.That((s.On.GameHas(Key.J), s.On.GameHas(Key.K)), Is.EqualTo((false, true)), "only the key it names");
            Assert.That(FfxuKeys.HotkeysFree(s.On.Game), Is.False, "nor is it a shortcut of FFXU's, or a key a mod bound");
            Assert.That((s.On.Views.TakesKeysOf("named66", Key.J), s.On.Views.TakesKeysOf("named66", Key.K)), Is.EqualTo((true, false)), "the mod's other bound keys stay its own");
            s.Frame(default, Key.J);
            Assert.That(s.On.GameHas(Key.J), Is.False, "until it is let go");
            s.Frame();
            Assert.That(Api66Log("named66"), Is.EqualTo(new[] { "J(J)" }), "once");
        }

        // ---- a mouse left lying, and what of a control is under the pointer ----------------------------------------------------

        [Test]
        public void Api66AMouseLeftOnAControlWhileThePlayerTypedTakesNoKeyAfterIt()
        {
            using var s = Api66Keys("still66", "{ 'text_input', 'T', id = 't' }, { 'checkbox', 'C', id = 'c', on_change = said('c') }");
            var mouse = InputSystem.AddDevice<Mouse>("Api66Mouse");
            try
            {
                double now = 1000;
                void Wait(double seconds) { for (int i = 0; i < 4; i++) { now += seconds / 4; s.On.Views.NowForTest = now; s.Frame(); } }
                void MoveTo(Vector2 at) => InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
                mouse.MakeCurrent();
                s.On.Views.PointerInUseForTest = null;
                MoveTo(new Vector2(300, 300));
                Wait(1);
                s.On.Click(s.On.Box("still66", "t"));
                Assert.That(s.On.FocusedId, Is.EqualTo("t"));
                MoveTo(new Vector2(200, 200));
                s.Over(s.Part("mod-check"));
                Wait(4);
                s.On.Views.TextsForTest.Leave();
                Wait(0.1);
                s.Frame(default, Key.Enter);
                Assert.That((s.Item("c").Checked, s.On.GameHas(Key.Enter)), Is.EqualTo((false, true)), "it lay there for four seconds");
                s.Frame();
                MoveTo(new Vector2(203, 200));
                Wait(0.1);
                s.Frame(default, Key.Enter);
                Assert.That((s.Item("c").Checked, s.On.GameHas(Key.Enter)), Is.EqualTo((true, false)), "the control: moved, it is in use");
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        [Test]
        public void Api66WhereTheMouseIsFirstSeenIsNoMove()
        {
            var mouse = InputSystem.AddDevice<Mouse>("Api66Mouse");
            try
            {
                mouse.MakeCurrent();
                using var s = Api66Keys("first66", "{ 'checkbox', 'C', id = 'c' }");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(300, 300) });
                s.On.Views.PointerInUseForTest = null;
                s.Over(s.Part("mod-check")); // the window opened under it
                s.Frame(default, Key.Enter);
                Assert.That((s.Item("c").Checked, s.On.GameHas(Key.Enter)), Is.EqualTo((false, true)));
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        [Test]
        public void Api66AMouseLeftOnAWindowTakesNoneOfTheKeysItNames()
        {
            using var s = Api66Keys("walk66", "{ 'text', 'words', id = 't' }", "keys = { W = said('W') }");
            s.On.Views.PointerInUseForTest = false;
            s.Over(s.On.Views.RootOfForTest(s.On.Window("walk66")).Q<Label>(className: "ui-title"));
            s.Frame(default, Key.W);
            Assert.That(s.On.GameHas(Key.W), Is.True, "the player walks");
            Assert.That(s.On.Views.TakesKeysOf("walk66", Key.W), Is.False, "and a key the mod bound itself is raised");
            Assert.That(Api66Log("walk66"), Is.Empty);
            s.Frame();
            s.On.Views.PointerInUseForTest = true;
            s.Frame(default, Key.W);
            Assert.That((s.On.GameHas(Key.W), s.On.Views.TakesKeysOf("walk66", Key.W)), Is.EqualTo((false, true)));
            Assert.That(Api66Log("walk66"), Is.EqualTo(new[] { "W(W)" }));
        }

        [Test]
        public void Api66AKeyAWindowNamesKeepsTheMouseInUse()
        {
            using var s = Api66Keys("often66", "{ 'text', 'words', id = 't' }", "keys = { J = said('J') }");
            var mouse = InputSystem.AddDevice<Mouse>("Api66Mouse");
            try
            {
                double now = 1000;
                void At(double t) { s.On.Views.NowForTest = now = t; s.Frame(); }
                mouse.MakeCurrent();
                s.On.Views.PointerInUseForTest = null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(300, 300) });
                At(1000);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(310, 300) });
                At(1001);
                s.Over(s.On.Views.RootOfForTest(s.On.Window("often66")).Q<Label>(className: "ui-title"));
                foreach (double t in new[] { 1003d, 1005d, 1007d }) { At(t); s.Press(Key.J); }
                Assert.That(Api66Log("often66").Length, Is.EqualTo(3), "pressed every two seconds, the mouse still");
                At(1010);
                s.Frame(default, Key.J);
                Assert.That((Api66Log("often66").Length, s.On.GameHas(Key.J)), Is.EqualTo((3, true)), "three seconds after the last it is the game's");
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        // Review 2, N5: the cursor shows again at a press and at the wheel too (CursorPolicy).
        [TestCase("a press"), TestCase("the wheel"), TestCase("nothing")]
        public void Api66AMouseThatIsUsedWithoutBeingMovedIsInUse(string use)
        {
            using var s = Api66Keys("click66", "{ 'choice', 'O', id = 'o', options = { 'x', 'y', 'z' }, value = 'x', on_change = said('o') }");
            var mouse = InputSystem.AddDevice<Mouse>("Api66Mouse");
            try
            {
                void At(double t, MouseState now)
                {
                    now.position = new Vector2(300, 300);
                    InputSystem.QueueStateEvent(mouse, now);
                    s.On.Views.NowForTest = t;
                    s.Frame();
                }
                mouse.MakeCurrent();
                s.On.Views.PointerInUseForTest = null;
                s.Over(s.Part("mod-choice-box"));
                At(1000, default);
                At(1004, use == "a press" ? new MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left) : use == "the wheel" ? new MouseState { scroll = new Vector2(0, 120) } : default);
                At(1004.1, default);
                s.On.Views.NowForTest = 1004.3;
                s.Frame(default, Key.RightArrow);
                Assert.That((s.On.GameHas(Key.RightArrow), s.Item("o").Selected), Is.EqualTo(use == "nothing" ? (true, 1) : (false, 2)));
                s.Frame();
                At(1008, default);
                s.Frame(default, Key.RightArrow);
                Assert.That(s.On.GameHas(Key.RightArrow), Is.True, "and left alone again, it is not");
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        // The element under the pointer is asked of the panel here, as the game's pointer finds it.
        [TestCase("mod-choice", "mod-label")]
        [TestCase("mod-number", "mod-label")]
        [TestCase("mod-number", "mod-number-value")]
        [TestCase("mod-check", "mod-label")]
        public void Api66AnyPartOfAControlUnderThePointerIsTheControl(string control, string part)
        {
            using var s = Api66Keys("any66", Api66Controls);
            var on = s.Part(control).Q(part);
            var hit = s.On.Panel.Root.panel.Pick(on.worldBound.center);
            Assert.That(hit, Is.Not.Null);
            s.Over(hit);
            var key = control == "mod-check" ? Key.Enter : Key.RightArrow;
            s.Frame(default, key);
            Assert.That(s.On.GameHas(key), Is.False, "the pointer is on " + hit.name);
            s.Frame();
            Assert.That(Api66Log("any66"), Is.EqualTo(new[] { control switch { "mod-check" => "c(true,c)", "mod-choice" => "o(y,o)", _ => "n(6,n)" } }));
        }
    }
}
