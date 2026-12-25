// FFXU (lane ui-api66-wire): mod API 66: ffxu.ui.confirm and ffxu.clipboard.set on the real host: which handlers may call them,
// that the question's keys reach nothing under it, and that it goes with its mod.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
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
        private readonly List<string> _copied = new List<string>();

        /// <summary>The host's clipboard writes into a list, never the machine's.</summary>
        private ModHost Api66Load()
        {
            var host = new ModHost(_services, _state, null, () => 0);
            _copied.Clear();
            host.Clipboard = new ModClipboardGate(host.Player, _copied.Add);
            host.LoadAll(_dir);
            return host;
        }

        private string[] Api66Said(string mod, string start) => OwnLogs(_services, mod).Where(l => l.StartsWith(start, StringComparison.Ordinal)).ToArray();

        /// <summary>A mod's windows and the host's question on one panel, as <c>ModRuntime</c> puts them.</summary>
        private sealed class AskStage : IDisposable
        {
            internal readonly TypeStage On;
            internal double Now = 100;
            internal ModUiConfirm Box => On.Mods.Question;

            internal AskStage(ModHost host)
            {
                On = new TypeStage(host);
                Box.HostForTest = On.Game;
                Box.Clock = () => Now;
                Box.Attach(On.Panel.Root);
                Frame();
            }

            /// <summary>One frame: the windows' passes, and the question's.</summary>
            internal void Frame(bool hidden = false)
            {
                On.Tick();
                Now += 1.0 / 60;
                Box.Tick(hidden);
                On.Panel.LayoutAt(1280, 720, 1f);
            }

            /// <summary>Until the box takes presses.</summary>
            internal void Settle() { Frame(); Now += 1; Frame(); }

            internal Button Button(string name) => On.Panel.Root.Q(ModUiConfirm.LayerName).Q<Button>("mod-question-" + name);

            public void Dispose() { Box.Dispose(); On.Dispose(); }
        }

        private const string Api66Asks = @"
            local function ask(what)
              local ok, why = ffxu.ui.confirm({ title = what, on_ok = function() ffxu.log('ok ' .. what) end, on_cancel = function() ffxu.log('cancel ' .. what) end })
              ffxu.log('ask ' .. what .. ' ' .. tostring(ok) .. ' ' .. tostring(why))
            end
            ffxu.menu.action('ask', 'Ask', function() ask('menu') end)
            ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, on_key = function(k) ffxu.log('key ' .. k) end, items = {
              { 'button', 'Ask', on_click = function() ask('click') end } } })
            ";

        private AskStage Api66Stage(string more = "", string toml = "")
        {
            Write("asks", Api66Asks + more, Toml("asks", 66, toml));
            var host = Api66Load();
            Assert.That(host.Find("asks").Running, Is.True, host.Find("asks").Error);
            return new AskStage(host);
        }

        // ---- who may call them ---------------------------------------------------------------------------------------------

        [Test]
        public void Api66AMenuRowsHandlerAsksAndTheAnswerRunsItsHandler()
        {
            using var s = Api66Stage();
            Assert.That(s.On.Mods.RunAction("asks", "ask"), Is.Null);
            Assert.That(Api66Said("asks", "ask "), Is.EqualTo(new[] { "ask menu true nil" }));
            Assert.That((s.Box.Open, s.On.Game.Captured, ModKeys.QuestionHasKeys), Is.EqualTo((true, true, true)));
            s.Settle();
            s.Box.ReadKeys = () => new ModUiConfirm.Keys { Cancel = true };
            s.Frame();
            Assert.That((s.Box.Open, s.On.Game.Captured), Is.EqualTo((false, false)));
            Assert.That(ModKeys.QuestionHasKeys, Is.True, "the rest of the frame it closed in is still its own");
            s.Box.ReadKeys = () => default;
            s.Frame();
            Assert.That(ModKeys.QuestionHasKeys, Is.False);
            Assert.That(Api66Said("asks", "cancel "), Is.EqualTo(new[] { "cancel menu" }));
        }

        private const string Api66Copies = @"
            local n = 0
            local function copy(what) n = n + 1 ffxu.log('copy ' .. what .. ' ' .. tostring((ffxu.clipboard.set(what .. n)))) end
            local function on(what) return function() copy(what) end end
            local nodes = { nodes = { { id = 'a' } }, on_click = on('flow') }
            ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, collapsible = true, draggable = true, closable = true,
              on_key = on('on_key'), on_fold = on('on_fold'), on_move = on('on_move'), on_close = on('on_close'), items = {
                { 'button', 'B', on_click = on('button') },
                { 'list', { 'a' }, on_select = on('list') },
                { 'tabs', { { id = 'a', label = 'A' } }, on_click = on('tabs') },
                { 'section', 'S', on_toggle = on('section') },
                { 'cards', { { title = 'A' } }, on_select = on('cards') },
                { 'flow', nodes },
                { 'text_input', id = 't', on_change = on('on_change'), on_submit = on('on_submit') } } })
            ffxu.menu.action('row', 'Row', on('row'))
            ffxu.menu.toggle('tick', 'Tick', on('toggle'))
            ffxu.menu.row('btns', 'Buttons', { { id = 'one', label = 'One', fn = on('row button') } })
            ffxu.ui.settings({ { key = 'flag', kind = 'bool', label = 'Flag', default = false, on_change = on('setting') } })
            ffxu.on('key', on('bound key'))
            for _, e in ipairs({ 'update', 'frame', 'map_loaded', 'room_enter', 'battle_start', 'battle_end', 'menu_open' }) do ffxu.on(e, on('event ' .. e)) end
            copy('load')
            ffxu.task(function() copy('task') end)
            ";

        [Test]
        public void Api66EveryHandlerThePlayerCausesMayCopyAndNoEventOfTheGameMay()
        {
            Write("copies", Api66Copies, Toml("copies", 66));
            var host = Api66Load();
            var mod = host.Find("copies");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            host.Click(w, 0);
            host.Click(w, 1, 1);
            host.ClickTab(w, 2, "a");
            host.ToggleSection(w, 3);
            host.ClickCard(w, 4, 1);
            host.ClickNode(w, 5, "a");
            host.InputChanged(w, w.Inputs[0], "x");
            host.InputSubmitted(w, w.Inputs[0]);
            host.WindowKey(w, "H");
            host.ToggleFold(w);
            host.WindowMoved(w, 5, 5);
            host.RunAction("copies", "row");
            host.RunAction("copies", "tick");
            host.RunActionButton("copies", "btns", "one");
            host.StepModSetting("copies", "flag", 1);
            host.BoundKey("copies", "any");
            host.CloseByPlayer(w);
            Assert.That(mod.Running, Is.True, mod.Error);
            string[] players = { "button", "list", "tabs", "section", "cards", "flow", "on_change", "on_submit", "on_key", "on_fold", "on_move", "row",
                "toggle", "row button", "setting", "bound key", "on_close" };
            Assert.That(Api66Said("copies", "copy ").Where(l => !l.StartsWith("copy load", StringComparison.Ordinal)),
                Is.EqualTo(players.Select(p => "copy " + p + " true")));
            Assert.That(_copied.Count, Is.EqualTo(players.Length));

            foreach (var e in new[] { ModEvent.Update, ModEvent.Frame, ModEvent.MapLoaded, ModEvent.RoomEnter, ModEvent.BattleStart, ModEvent.BattleEnd, ModEvent.MenuOpen })
                host.Fire(e, 1.0, 2.0, "x");
            host.ResumeTasks();
            string[] games = { "load", "event update", "event frame", "event map_loaded", "event room_enter", "event battle_start", "event battle_end", "event menu_open", "task" };
            Assert.That(Api66Said("copies", "copy ").Where(l => l.EndsWith("nil", StringComparison.Ordinal)), Is.EqualTo(games.Select(g => "copy " + g + " nil")));
            Assert.That(_copied.Count, Is.EqualTo(players.Length), "none of the game's");
        }

        // A click may set an event off (ffxu.loop's, a setting's): that event is still the game's, and the click goes on after it.
        [Test]
        public void Api66AnEventRaisedInsideAClickIsNotThePlayers()
        {
            Write("inside", @"
                ffxu.on('update', function() ffxu.log('event ' .. tostring((ffxu.clipboard.set('e')))) end)
                ffxu.menu.action('go', 'Go', function() ffxu.request.pause(true) ffxu.log('click ' .. tostring((ffxu.clipboard.set('c')))) end)", Toml("inside", 66));
            var host = Api66Load();
            using (host.Player.Enter("inside")) host.Fire(ModEvent.Update);
            host.RunAction("inside", "go");
            Assert.That(OwnLogs(_services, "inside").Where(l => l.StartsWith("event") || l.StartsWith("click")), Is.EqualTo(new[] { "event nil", "click true" }));
            Assert.That(_copied, Is.EqualTo(new[] { "c" }));
        }

        [Test]
        public void Api66ConfirmFromAnEventIsRefusedAndHoldsNothing()
        {
            using var s = Api66Stage("ffxu.on('frame', function() ask('frame') end) ffxu.on('map_loaded', function() ask('map') end)");
            s.On.Mods.Fire(ModEvent.Frame, 0.016);
            s.On.Mods.Fire(ModEvent.MapLoaded, 5, "x");
            const string Why = " nil only after the player's own press: in a click, a change, a key or a menu row";
            Assert.That(Api66Said("asks", "ask "), Is.EqualTo(new[] { "ask frame" + Why, "ask map" + Why }));
            Assert.That((s.Box.Open, s.On.Game.Captured, ModKeys.QuestionHasKeys), Is.EqualTo((false, false, false)));
        }

        [Test]
        public void Api66TheCallsAreApi66()
        {
            const string Lua = "ffxu.log(tostring(ffxu.ui.confirm) .. ' ' .. tostring(ffxu.clipboard))";
            Write("old", Lua, Toml("old", 65));
            Write("new", "ffxu.log(type(ffxu.ui.confirm) .. ' ' .. type(ffxu.clipboard.set) .. ' ' .. tostring(pcall(function() ffxu.clipboard.set = 1 end)))", Toml("new", 66));
            Api66Load();
            Assert.That(OwnLogs(_services, "old"), Does.Contain("nil nil"));
            Assert.That(OwnLogs(_services, "new"), Does.Contain("function function false"));
        }

        [Test]
        public void Api66AConfirmIsAUiCallAndACopyIsPaidByItsLength()
        {
            Write("many", "ffxu.menu.action('go', 'Go', function() for i = 1, 400 do ffxu.ui.confirm({ title = 'x', on_ok = print }) end end)", Toml("many", 66));
            Write("long", "ffxu.menu.action('go', 'Go', function() ffxu.clipboard.set(string.rep('x', 4000)) end)\n" +
                "ffxu.menu.action('short', 'Short', function() ffxu.clipboard.set('x') end)", Toml("long", 66));
            var host = Api66Load();
            Assert.That(host.RunAction("many", "go"), Does.Contain("UI calls this frame"));
            var mod = host.Find("long");
            host.RunAction("long", "short");
            long few = mod.BudgetSteps;
            host.RunAction("long", "go");
            Assert.That(mod.BudgetSteps - few, Is.GreaterThanOrEqualTo(4000 / 8 - 10), "the mod's own budget pays");
        }

        // ---- it goes with its mod ------------------------------------------------------------------------------------------

        [TestCase("error")]
        [TestCase("reload")]
        [TestCase("off")]
        [TestCase("unload")]
        public void Api66TheQuestionGoesWhenItsModStops(string how)
        {
            using var s = Api66Stage("ffxu.on('update', function() error('broken') end)");
            s.On.Mods.RunAction("asks", "ask");
            s.Settle();
            Assert.That(s.Box.Open, Is.True);
            switch (how)
            {
                case "error": s.On.Mods.Fire(ModEvent.Update); break;
                case "reload": s.On.Mods.Reload("asks"); break;
                case "off": s.On.Mods.SetEnabled("asks", false); break;
                default: s.On.Mods.UnloadAll(); break;
            }
            Assert.That((s.Box.Open, s.On.Game.Captured), Is.EqualTo((false, false)));
            Assert.That(Api66Said("asks", "ok ").Concat(Api66Said("asks", "cancel ")), Is.Empty, "and none of its handlers ran");
        }

        [Test]
        public void Api66AnotherModsStopLeavesTheQuestion()
        {
            Write("other", "", Toml("other", 66));
            using var s = Api66Stage();
            s.On.Mods.RunAction("asks", "ask");
            s.On.Mods.Reload("other");
            Assert.That(s.Box.Open, Is.True);
        }

        // ---- its keys reach nothing under it -------------------------------------------------------------------------------

        [Test]
        public void Api66AnOpenQuestionClosesEveryScreensOwnKeyGate()
        {
            using var s = Api66Stage();
            Assert.That((FfxuKeys.ScreenInputFree(), FfxuKeys.ScreenKeyboard() != null, FfxuKeys.ScreenPad() != null, ModKeys.TextInputFocused), Is.EqualTo((true, true, true, false)));
            s.On.Mods.RunAction("asks", "ask");
            Assert.That((FfxuKeys.ScreenInputFree(), FfxuKeys.ScreenKeyboard() == null, FfxuKeys.ScreenPad() == null, FfxuKeys.HotkeysFree(s.On.Game)),
                Is.EqualTo((false, true, true, false)));
            Assert.That(ModKeys.TextInputFocused, Is.True, "what the readers of the raw devices ask (the Esc menu, the stopped screen, the tools)");
            s.Settle();
            using var edges = new PlayerUpdates();
            s.On.Hold(Key.X);
            s.Frame();
            Assert.That(s.Box.Open, Is.False, "the control: the question itself hears the keyboard");
            s.On.Hold();
            s.Frame();
            Assert.That(FfxuKeys.ScreenInputFree(), Is.True);
        }

        [Test]
        public void Api66OnKeyHearsNothingUnderAQuestion()
        {
            using var s = Api66Stage();
            using var edges = new PlayerUpdates();
            var views = (System.Collections.IDictionary)typeof(ModWindows).GetField("_views", B610Any).GetValue(s.On.Views);
            typeof(ModWindows).GetField("_hover", B610Any).SetValue(s.On.Views, views[s.On.Window("asks")]);
            s.On.Hold(Key.H);
            s.Frame();
            Assert.That(Api66Said("asks", "key "), Is.EqualTo(new[] { "key H" }), "the control");
            s.On.Hold();
            s.Frame();
            s.Box.ReadKeys = () => default; // none of them answers it
            s.On.Mods.RunAction("asks", "ask");
            s.Settle();
            foreach (var key in new[] { Key.J, Key.Space, Key.Enter })
            {
                s.On.Hold(key);
                s.Frame();
                s.On.Hold();
                s.Frame();
            }
            Assert.That(Api66Said("asks", "key "), Is.EqualTo(new[] { "key H" }));
        }

        // Two keys in one frame: the first asks, and the second is the question's already.
        [Test]
        public void Api66TheKeyThatAskedIsTheLastOneTheWindowHears()
        {
            using var s = Api66Stage("ffxu.ui.window('w', { title = 'W', show = 'always', on_key = function(k) ffxu.log('key ' .. k) ask('key') end, items = { { 'text', 'x' } } })");
            using var edges = new PlayerUpdates();
            var views = (System.Collections.IDictionary)typeof(ModWindows).GetField("_views", B610Any).GetValue(s.On.Views);
            typeof(ModWindows).GetField("_hover", B610Any).SetValue(s.On.Views, views[s.On.Window("asks")]);
            s.On.Hold(Key.H, Key.J);
            s.Frame();
            Assert.That(Api66Said("asks", "key ").Length, Is.EqualTo(1));
            Assert.That(s.Box.Open, Is.True);
        }

        [Test]
        public void Api66ThePadScrollsAndFoldsNoWindowUnderAQuestion() => B610WithPad(send =>
        {
            using var s = B610("padask", B610TallRows +
                "ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, max_height = 200, collapsible = true, on_fold = function() ffxu.log('fold') end, items = rows })\n" +
                "ffxu.menu.action('ask', 'Ask', function() ffxu.ui.confirm({ title = 'Sure?', on_ok = print }) end)", 66);
            var scroll = s.Root().Q<ScrollView>(name: "mod-body-scroll");
            send(new GamepadState());
            s.Pad();
            s.Host.Question.HoldInput = _ => { };
            s.Host.Question.BlockHeldInput = () => { };
            s.Host.Question.ReadKeys = () => default;
            s.Host.Question.Attach(s.Panel.Root);
            s.Run("ask");
            Assert.That(s.Host.Question.Open, Is.True);
            send(new GamepadState { rightStick = new Vector2(0, -1), leftTrigger = 1f, rightTrigger = 1f });
            for (int i = 0; i < 5; i++) s.Pad();
            Assert.That((scroll.scrollOffset.y, s.Window().Collapsed), Is.EqualTo((0f, false)));
            Assert.That((ModWindowInput.RightStick, ModWindowInput.LeftTrigger, ModWindowInput.RightTrigger), Is.EqualTo((false, false, false)));
            s.Host.Question.ReadKeys = () => new ModUiConfirm.Keys { Cancel = true };
            ModKeys.FrameForTest = ModKeys.Frame + 1;
            s.Host.Question.Tick(false);
            Assert.That(s.Host.Question.Open, Is.False);
            s.Pad();
            ModKeys.FrameForTest = ModKeys.Frame + 1;
            for (int i = 0; i < 3; i++) s.Pad();
            Assert.That(s.Window().Collapsed, Is.False, "an L2 held since the question was up is no press");
            Assert.That(scroll.scrollOffset.y, Is.GreaterThan(0f), "the control: the stick is the window's again");
            s.Host.Question.Dispose();
            ModKeys.ClearForTest();
        });

        // The Esc menu's Mods page is where the player is asked from: the Enter that answers must not press its row again.
        [Test]
        public void Api66TheEscMenuReadsNoKeysUnderAQuestion()
        {
            using var s = Api66Stage();
            var go = new GameObject("Esc menu under a question");
            var pause = new PauseView(new VisualElement(), go.AddComponent<Ui>());
            try
            {
                int asked = 0;
                PauseView.EscapePressedForTest = _ => { asked++; return false; };
                s.On.Game.View.SetStateForTest(null, new Snapshot(), 1f, 0);
                pause.OpenForTest();
                pause.ReadOpenInput(s.On.Game, null);
                Assert.That(asked, Is.EqualTo(1), "the control: it reads its keys");
                s.On.Mods.RunAction("asks", "ask");
                pause.ReadOpenInput(s.On.Game, null);
                Assert.That(asked, Is.EqualTo(1));
            }
            finally
            {
                PauseView.EscapePressedForTest = null;
                pause.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---- the field the player was typing in ----------------------------------------------------------------------------------

        private AskStage Api66Chat(string answered = "")
        {
            Write("chat66", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', width = 300, items = {
                  { 'text_input', 'Say', id = 't', on_submit = function()
                    ffxu.ui.confirm({ title = 'Send?', on_ok = function() ffxu.log('sent') " + answered + @" end, on_cancel = function() ffxu.log('kept') end }) end },
                  { 'text_input', 'To', id = 'u' } } })", Toml("chat66", 66));
            var s = new AskStage(Api66Load());
            s.On.Click(s.On.Box("chat66", "t"));
            s.On.Type("hi");
            s.On.Key(KeyCode.Return, '\n');
            s.Settle();
            Assert.That((s.Box.Open, s.On.FocusedId), Is.EqualTo((true, (string)null)), string.Join(" | ", Api66Log("chat66")));
            return s;
        }

        private static void Api66Answer(AskStage s, bool ok)
        {
            s.Box.ReadKeys = () => new ModUiConfirm.Keys { Right = ok, Cancel = !ok };
            s.Frame();
            s.Box.ReadKeys = () => new ModUiConfirm.Keys { Confirm = ok };
            if (ok) s.Frame();
            s.Box.ReadKeys = () => default;
            Assert.That(s.Box.Open, Is.False);
            for (int i = 0; i < 3; i++) s.Frame();
        }

        // Review 1 of ui-api66-wire, m1: after the answer nothing had the keys, and the next letter walked.
        [TestCase(true), TestCase(false)]
        public void Api66AFieldHasTheKeysAgainAfterTheQuestionItsHandlerAsked(bool ok)
        {
            using var s = Api66Chat();
            Api66Answer(s, ok);
            Assert.That(Api66Log("chat66"), Is.EqualTo(new[] { ok ? "sent" : "kept" }));
            Assert.That((s.On.FocusedId, s.On.Game.Captured), Is.EqualTo(("t", true)));
            s.On.Type("!");
            Assert.That(s.On.Input("chat66", "t").Text, Is.EqualTo("hi!"), "typed on at its end");
            s.On.Key(KeyCode.Escape);
            for (int i = 0; i < 3; i++) s.Frame();
            Assert.That((s.On.FocusedId, s.On.Game.Captured), Is.EqualTo(((string)null, false)), "and the player leaves it as ever");
        }

        [TestCase("ffxu.ui.close('w')", null)]
        [TestCase("ffxu.ui.set('w', 't', { disabled = true })", null)]
        [TestCase("ffxu.ui.focus('w', 'u')", "u")]
        [TestCase("ffxu.ui.focus('w', nil)", null)]
        public void Api66TheAnswersHandlerSaysWhereTheKeysGo(string answered, string focused)
        {
            using var s = Api66Chat(answered);
            Api66Answer(s, true);
            Assert.That((s.On.Mods.Find("chat66").Running, s.On.FocusedId, s.On.Game.Captured), Is.EqualTo((true, focused, focused != null)), s.On.Mods.Find("chat66").Error);
        }

        [Test]
        public void Api66AFieldThePlayerLeftBeforeTheQuestionStaysLeft()
        {
            using var s = Api66Stage("ffxu.ui.window('x', { title = 'X', show = 'always', anchor = 'bottom_left', width = 300, items = { { 'text_input', 'T', id = 't' } } })");
            s.On.Click(s.On.Box("asks", "t", "x"));
            Assert.That(s.On.FocusedId, Is.EqualTo("t"));
            s.On.MouseAt(new Vector2(640, 700));
            s.On.Mods.RunAction("asks", "ask");
            s.Settle();
            Assert.That(s.Box.Open, Is.True);
            Api66Answer(s, false);
            Assert.That((s.On.FocusedId, s.On.Game.Captured), Is.EqualTo(((string)null, false)));
        }

        // Review 2 of ui-api66-foundations, N2: the box takes the keys from the password screen's field, and it has them back after.
        [Test]
        public void Api66ThePasswordScreenIsHeldUnderAQuestionAndTypesAgainAfterIt()
        {
            using var s = Api66Stage();
            var screen = new NameEntryView(s.On.Panel.Root);
            int submitted = 0;
            bool Submit(uint seq, string name, out string error) { submitted++; error = ""; return false; }
            screen.OpenManual(s.On.Game, new NameEntrySession
            {
                seq = 1, target = -1, max_chars = 10, max_bytes = 31, language = "us", prompt = "Please enter password.", default_name = "", current_name = "",
                pages = new[] { new NameEntryPage { label = "ABC", chars = "ABCDEFGHIJ".Select(c => c.ToString()).ToArray() } },
            }, Submit);
            // EditMode stays in the frame it opened in, whose keys (and whose Enter, by a mark of its own) it drops
            FrameCall.Set(screen, "_openedFrame", -1);
            FrameCall.Set(screen, "_enterHandledFrame", -1);
            void Screen() => screen.Tick(s.On.Game, s.On.Native, Ui.NameEntryBlocked(pauseBlocking: false, manual: false), s.Now); // as Ui does each frame
            using var edges = new PlayerUpdates();
            Screen();
            screen.RestoreFocusAfterOverlayClick();
            s.On.Type("AB");
            Assert.That(screen.CurrentText, Is.EqualTo("AB"), "the control: the screen's field has the keys");

            s.On.Mods.RunAction("asks", "ask");
            Screen();
            s.Settle();
            Assert.That(s.Box.Open, Is.True);
            s.On.Type("C");
            s.On.Key(KeyCode.Return, '\n');
            s.On.Hold(Key.Enter);
            Screen();
            Assert.That((screen.CurrentText, submitted), Is.EqualTo(("AB", 0)), "the letters and the Enter are the question's");
            s.Frame();
            Assert.That(s.Box.Open, Is.False, "and Enter answers it");
            Screen();
            Assert.That(submitted, Is.Zero, "in the frame it closed in as well");
            s.On.Hold();
            s.Frame();
            Screen();
            s.On.Type("D");
            Assert.That(screen.CurrentText, Is.EqualTo("ABD"), "the field has the keys again, without a click");
            s.On.Hold(Key.Enter);
            Screen();
            Assert.That(submitted, Is.EqualTo(1), "the control: a new Enter is the screen's");
        }

        [TestCase(false, false, false, false)]
        [TestCase(true, false, false, true)]
        [TestCase(true, true, false, false)] // the rename over the Esc menu is the player's own
        [TestCase(false, false, true, true)]
        [TestCase(true, true, true, true)]
        public void Api66NameEntryWaitsForTheMenuAndForAQuestion(bool pause, bool manual, bool question, bool blocked)
        {
            ModKeys.ClearForTest();
            try
            {
                ModKeys.SetQuestion(question);
                Assert.That(Ui.NameEntryBlocked(pause, manual), Is.EqualTo(blocked));
            }
            finally { ModKeys.ClearForTest(); }
        }

        // The stopped game's screen covers everything: the question goes without an answer, and meanwhile neither has the other's keys.
        [Test]
        public void Api66TheStoppedScreenReadsNoKeysUnderAQuestionAndTheQuestionGoes()
        {
            using var s = Api66Stage();
            s.On.Mods.RunAction("asks", "ask");
            s.Settle();
            FrameCall.Set(s.On.Game, "<GameStopped>k__BackingField", true);
            using var edges = new PlayerUpdates();
            var go = new GameObject("stopped screen under a question");
            PauseView pause = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                var stopped = new GameStoppedView();
                pause = new PauseView(s.On.Panel.Root, ui);
                FrameCall.Set(ui, "<Stopped>k__BackingField", stopped);
                FrameCall.Set(ui, "<Pause>k__BackingField", pause);
                stopped.ShowStopped("test", "", false);
                Action frame = () => ui.TickStoppedInput(s.On.Game, s.On.Native);
                PressOver(s.On, frame, Key.DownArrow);
                Assert.That(stopped.Cursor, Is.Zero, "the arrow is the question's");
                Assert.That(ModRuntime.QuestionHidden(s.On.Game, null, sphereOpen: false), Is.True);
                s.Frame(hidden: true);
                Assert.That((s.Box.Open, Api66Said("asks", "cancel ").Length), Is.EqualTo((false, 0)));
                s.Frame();
                PressOver(s.On, frame, Key.DownArrow);
                Assert.That(stopped.Cursor, Is.Not.Zero, "and then the arrows are the screen's");
            }
            finally
            {
                pause?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
