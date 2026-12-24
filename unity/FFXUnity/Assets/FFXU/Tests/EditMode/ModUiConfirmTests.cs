// FFXU (lane ui-api66-foundations): the host's question box (Runtime/Modding/ModUiConfirm.cs, ui.confirm at mod API 66):
// when a mod may ask, what the player can do with it, and that its keys never reach the game or the mod behind it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModUiConfirmTests
    {
        /// <summary>The box on a real panel, asked from Lua, with its seams recorded.</summary>
        private sealed class Stage : IDisposable
        {
            internal readonly BattleMenuListFitTests.LayoutHost Panel = new BattleMenuListFitTests.LayoutHost();
            internal readonly ModPlayerHandler Player = new ModPlayerHandler();
            internal readonly ModUiConfirm Box;
            internal readonly ModUiSpecCheck Check = new ModUiSpecCheck();
            internal readonly List<string> Log = new List<string>();
            internal readonly Script Lua = new Script(CoreModules.Preset_HardSandbox);
            internal ModUiConfirm.Keys Next;
            internal double Now = 100;
            internal int Frame = 1000;
            /// <summary>The mod whose Lua runs.</summary>
            internal string Mod = "rules";

            /// <param name="game">The box's own seams on this host, not recorded ones.</param>
            internal Stage(GameHost game = null)
            {
                ModKeys.FrameForTest = Frame;
                Box = new ModUiConfirm(Player, (mod, fn, what) => { Log.Add(mod + ":" + what); Lua.Call(fn); }) { Clock = () => Now, HostForTest = game };
                if (game == null)
                {
                    Box.HoldInput = on => Log.Add(on ? "hold" : "let go");
                    Box.BlockHeldInput = () => Log.Add("block held");
                    Box.ReadKeys = () => { var k = Next; Next = default; return k; };
                }
                var unknown = new ModUiUnknownFields(Log.Add);
                Lua.Globals.Set("confirm", DynValue.NewCallback((c, a) => Box.Call(Mod, "Rule Editor", a, Check, unknown), "confirm"));
                Lua.Globals.Set("say", DynValue.NewCallback((c, a) => { Log.Add(a[0].ToPrintString()); return DynValue.Nil; }, "say"));
                Box.Attach(Panel.Root);
                Panel.LayoutAt(1280, 720, 1f);
            }

            /// <summary>Lua as a handler the player caused runs it; its answers as text ("true", "nil, why").</summary>
            internal string Press(string lua) { using (Player.Enter(Mod)) return Run(lua); }
            internal string Run(string lua)
            {
                var answer = Lua.DoString(lua);
                return answer.Type == DataType.Tuple ? string.Join(", ", answer.Tuple.Select(v => v.ToPrintString())) : answer.ToPrintString();
            }

            /// <summary>A question that says what it is answered, and the frames until the box takes keys and presses.</summary>
            internal void Ask(string more = "")
            {
                Assert.That(Press("return confirm({ title = 'Delete Heal?', on_ok = function() say('yes') end, on_cancel = function() say('no') end" + more + " })"), Is.EqualTo("true"));
                Settle();
                Log.Clear();
            }

            internal void Settle() { Tick(); Now += 1; }
            internal void Tick(ModUiConfirm.Keys keys = default, bool hidden = false)
            {
                ModKeys.FrameForTest = ++Frame;
                Next = keys;
                Box.Tick(hidden);
                Panel.LayoutAt(1280, 720, 1f);
            }

            internal VisualElement Layer => Panel.Root.Q(ModUiConfirm.LayerName);
            internal Button Ok => Layer.Q<Button>("mod-question-ok");
            internal Button Cancel => Layer.Q<Button>("mod-question-cancel");
            internal string Label(string name) => Layer.Q<Label>(name).text;
            internal Focusable Focused => Panel.Root.panel.focusController.focusedElement;
            /// <summary>The button the keyboard and the pad press: the one with the gold frame.</summary>
            internal string Marked => string.Join("+", new[] { Cancel, Ok }
                .Where(b => ((Color32)b.style.borderTopColor.value).Equals((Color32)ModUiTheme.Current[ModUiColor.Gold])).Select(b => b.name.Substring("mod-question-".Length)));

            /// <summary>A left click as the button's Clickable delivers it.</summary>
            internal void Click(Button button)
            {
                var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
                Assert.That(invoke, Is.Not.Null, "Clickable.Invoke(EventBase)");
                using var click = ClickEvent.GetPooled();
                click.target = button;
                invoke.Invoke(button.clickable, new object[] { click });
            }

            internal void Down(VisualElement on, int button = 0)
            {
                using var e = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = button, clickCount = 1, mousePosition = on.worldBound.center });
                e.target = on;
                on.SendEvent(e);
                Panel.LayoutAt(1280, 720, 1f);
            }

            public void Dispose()
            {
                Box.Dispose();
                Panel.Dispose();
                ModKeys.ClearForTest();
            }
        }

        private static readonly ModUiConfirm.Keys Confirm = new ModUiConfirm.Keys { Confirm = true }, CancelKey = new ModUiConfirm.Keys { Cancel = true },
            Left = new ModUiConfirm.Keys { Left = true }, Right = new ModUiConfirm.Keys { Right = true }, Toggle = new ModUiConfirm.Keys { Toggle = true },
            Up = new ModUiConfirm.Keys { Up = true }, Down = new ModUiConfirm.Keys { Down = true };

        // ---- the handler the player caused ---------------------------------------------------------------------------------

        [Test]
        public void AHandlerIsThePlayersOnlyWhileItRunsAndOnlyForItsMod()
        {
            var player = new ModPlayerHandler();
            Assert.That(player.Inside("a"), Is.False);
            using (player.Enter("a"))
            {
                Assert.That((player.Inside("a"), player.Inside("b"), player.Inside(null)), Is.EqualTo((true, false, false)));
                using (player.Enter("b")) Assert.That((player.Inside("a"), player.Inside("b")), Is.EqualTo((false, true)), "another mod's, called from it");
                Assert.That(player.Inside("a"), Is.True, "and back in the first");
                using (player.Enter(null)) Assert.That(player.Inside("a"), Is.False, "an event the game caused meanwhile");
            }
            Assert.That(player.Inside("a"), Is.False);
            try { using (player.Enter("a")) throw new InvalidOperationException(); } catch (InvalidOperationException) { }
            Assert.That(player.Inside("a"), Is.False, "a handler that throws has ended too");
        }

        [Test]
        public void EnteringAHandlerAllocatesNothing()
        {
            var player = new ModPlayerHandler();
            int inside = 0;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 100; i++) using (player.Enter("a")) if (player.Inside("a")) inside++;
                return AllocCounter.Since(before);
            });
            Assert.That(inside, Is.GreaterThanOrEqualTo(100));
            Assert.That(bytes, Is.EqualTo(0));
        }

        // ---- when a mod may ask ----------------------------------------------------------------------------------------------

        [Test]
        public void AModAsksOnlyInsideAHandlerThePlayerCaused()
        {
            using var s = new Stage();
            const string Ask = "return confirm({ title = 'x', on_ok = function() end })";
            Assert.That(s.Run(Ask), Is.EqualTo("nil, only after the player's own press: in a click, a change, a key or a menu row"), "from update, or an event of the game");
            Assert.That((s.Box.Open, s.Log.Count), Is.EqualTo((false, 0)), "and nothing was held");
            using (s.Player.Enter("another")) Assert.That(s.Run(Ask), Does.StartWith("nil, only after"), "another mod's press is not this one's");
            Assert.That(s.Press(Ask), Is.EqualTo("true"));
            Assert.That(s.Box.Open, Is.True);
        }

        [Test]
        public void ThereIsOneQuestionAtATimeForAllMods()
        {
            using var s = new Stage();
            s.Ask();
            Assert.That(s.Press("return confirm({ title = 'Second', on_ok = function() end })"), Is.EqualTo("nil, a question is already open"));
            s.Mod = "another";
            Assert.That(s.Press("return confirm({ title = 'Second', on_ok = function() end })"), Is.EqualTo("nil, a question is already open"));
            Assert.That(s.Label("mod-question-title"), Is.EqualTo("Delete Heal?"), "the first is still the one asked");
            s.Tick(CancelKey);
            Assert.That(s.Log.Last(), Is.EqualTo("no"));
            Assert.That(s.Press("return confirm({ title = 'Second', on_ok = function() end })"), Is.EqualTo("true"));
        }

        [Test]
        public void ABadQuestionIsAnErrorAndOpensNothing()
        {
            using var s = new Stage();
            foreach (var (lua, error) in new[]
            {
                ("confirm({ on_ok = function() end })", "ffxu.ui.confirm: 'title' is missing"),
                ("confirm({ title = 'x' })", "ffxu.ui.confirm: 'on_ok' is missing"),
                ("confirm({ title = 'x', on_ok = function() end, danger = 1 })", "ffxu.ui.confirm: 'danger' must be true or false"),
            })
            {
                var e = Assert.Throws<ScriptRuntimeException>(() => s.Press(lua), lua);
                Assert.That(e.Message, Is.EqualTo(error));
            }
            Assert.Throws<ScriptRuntimeException>(() => s.Press("confirm('Delete?')"));
            Assert.That((s.Box.Open, s.Log.Count), Is.EqualTo((false, 0)));
            Assert.That(s.Press("return confirm({ title = 'x', on_ok = function() end, colour = 'red' })"), Is.EqualTo("true"));
            Assert.That(s.Log.First(), Is.EqualTo("ffxu.ui.confirm: unknown field 'colour'"));
        }

        [Test]
        public void WithNoScreenToAskOnTheModIsToldSo()
        {
            var player = new ModPlayerHandler();
            var box = new ModUiConfirm(player, (m, f, w) => { }) { HoldInput = _ => Assert.Fail("held"), BlockHeldInput = () => { } };
            using (player.Enter("a"))
                Assert.That(box.Ask("a", "A", new ModUiQuestion { Title = "x", Ok = "OK", Cancel = "Cancel" }), Is.EqualTo("there is no screen to ask on yet"));
            Assert.That(box.Open, Is.False);
        }

        [Test]
        public void AQuestionWithNoTitleToReadDoesNotOpen()
        {
            using var s = new Stage();
            foreach (string blank in new[] { null, "", " ", "\0", "\u200b", "\u200d", "\u3164", "\U000E0044\U000E0045" })
                using (s.Player.Enter("rules"))
                    Assert.That(s.Box.Ask("rules", "Rule Editor", new ModUiQuestion { Title = blank, Text = "Sure?" }), Is.EqualTo("the question has no title"));
            Assert.That((s.Box.Open, s.Log.Count), Is.EqualTo((false, 0)), "and nothing was held");
        }

        // ---- what it shows ---------------------------------------------------------------------------------------------------

        [Test]
        public void ItSaysWhatTheModAskedAndWhichModAsks()
        {
            using var s = new Stage();
            s.Ask(", text = 'This cannot be undone.', ok = 'Delete', cancel = 'Keep', danger = true");
            Assert.That((s.Label("mod-question-title"), s.Label("mod-question-text"), s.Label("mod-question-mod"), s.Ok.text, s.Cancel.text),
                Is.EqualTo(("Delete Heal?", "This cannot be undone.", "Mod: Rule Editor", "Delete", "Keep")));
            Assert.That((Color32)s.Ok.style.backgroundColor.value, Is.EqualTo((Color32)ModUiTheme.Remastered[ModUiColor.Danger]));
            s.Tick(CancelKey);
            s.Ask();
            Assert.That((s.Ok.text, s.Cancel.text), Is.EqualTo(("OK", "Cancel")), "the words when the mod gives none");
            Assert.That(s.Layer.Q("mod-question-text").style.display.value, Is.EqualTo(DisplayStyle.None), "and no empty line for a text it has not");
            Assert.That((Color32)s.Ok.style.backgroundColor.value, Is.EqualTo((Color32)ModUiTheme.Remastered[ModUiColor.Primary]), "the last one's danger is gone");
        }

        [Test]
        public void AModsWordsCannotDrawOverTheBoxOrTurnTextRound()
        {
            using var s = new Stage();
            s.Ask(", text = 'a\\nb\\0\\u{202e}c', ok = 'De\\nlete', cancel = '<b>Keep</b>'".Replace("\\u{202e}", "\u202e"));
            Assert.That((s.Label("mod-question-text"), s.Ok.text, s.Cancel.text), Is.EqualTo(("a\nbc", "De lete", "<b>Keep</b>")), "the text may have lines, the buttons not");
            var drawn = s.Layer.Query<TextElement>().Where(e => e.name.StartsWith("mod-question-", StringComparison.Ordinal)).ToList();
            Assert.That(drawn.Count, Is.EqualTo(5), "the mod, the title, the text and the two buttons");
            foreach (var words in drawn) Assert.That(words.enableRichText, Is.False, words.name + ": a tag is drawn as it is written");
            s.Tick(CancelKey);
            s.Ask(", text = ('x'):rep(5000), ok = ('y'):rep(90)");
            Assert.That((s.Label("mod-question-text").Length, s.Ok.text.Length), Is.EqualTo((ModUiSchema.LongText, 40)));
        }

        [Test]
        public void TheBoxAndBothButtonsAreOnTheScreenWhateverTheWords()
        {
            using var s = new Stage();
            foreach (string words in new[] { "", ", text = 'Short.'", ", text = ('many words '):rep(90), ok = ('Delete it '):rep(4), cancel = ('Keep it '):rep(5)", ", text = ('line\\n'):rep(200)" })
            {
                s.Ask(words);
                foreach (var (w, h, scale) in new[] { (1280, 720, 1f), (1280, 720, 1.62f), (3440, 1440, 1f), (1080, 1920, 1f) })
                {
                    s.Panel.LayoutAt(w, h, scale);
                    Rect screen = s.Panel.Root.worldBound, card = s.Layer.Q("mod-question-card").worldBound;
                    Assert.That(s.Layer.worldBound, Is.EqualTo(screen), "it covers the whole window, so no press goes past it");
                    foreach (var part in new VisualElement[] { s.Ok, s.Cancel, s.Layer.Q("mod-question-title") })
                    {
                        var r = part.worldBound;
                        Assert.That(r.width > 1f && r.height > 1f && r.xMin >= card.xMin && r.xMax <= card.xMax + 0.5f && r.yMin >= card.yMin && r.yMax <= card.yMax + 0.5f, Is.True,
                            $"{part.name} {r} in {card} at {w}x{h} x{scale}: {words}");
                    }
                    Assert.That(card.xMin >= 0 && card.yMin >= 0 && card.xMax <= screen.xMax && card.yMax <= screen.yMax, Is.True, $"{card} at {w}x{h} x{scale}: {words}");
                    Assert.That(s.Ok.worldBound.Overlaps(s.Cancel.worldBound), Is.False);
                    Assert.That(s.Ok.worldBound.xMin, Is.GreaterThan(s.Cancel.worldBound.xMin), "Left goes to Cancel, Right to the other");
                }
                s.Tick(CancelKey);
            }
        }

        [Test]
        public void ItFollowsTheLook()
        {
            using var s = new Stage();
            s.Ask();
            var card = s.Layer.Q("mod-question-card");
            Assert.That((Color32)card.style.backgroundColor.value, Is.EqualTo((Color32)ModUiTheme.Remastered[ModUiColor.Window]));
            LiveLook.ResetForTest(classic: true, pinned: false); // F7 while it is open
            s.Tick();
            Assert.That((Color32)card.style.backgroundColor.value, Is.EqualTo((Color32)ModUiTheme.Classic[ModUiColor.Window]));
            Assert.That(s.Marked, Is.EqualTo("cancel"));
        }

        [Test]
        public void ItSitsOverTheModsWindowsAndTheEscMenuAndUnderTheBugReport()
        {
            using var s = new Stage();
            VisualElement Layer(string name) => UiOrder.AddFront(s.Panel.Root, new VisualElement { name = name });
            var pause = Layer("pause-layer");
            var pc = Layer(UiOrder.PcOverlayLayerName);
            var report = Layer("pc-report-layer");
            s.Ask();
            int At(VisualElement e) => s.Panel.Root.IndexOf(e);
            Assert.That(At(s.Layer), Is.GreaterThan(At(pause)).And.GreaterThan(At(pc)).And.LessThan(At(report)));
            Assert.That(UiOrder.IsFront(s.Layer), Is.True, "so nothing that keeps the root's order moves it back");
        }

        // ---- answering ---------------------------------------------------------------------------------------------------------

        [Test]
        public void ItStartsOnCancelSoConfirmAloneDoesNothingBad()
        {
            using var s = new Stage();
            foreach (string kind in new[] { "", ", danger = true" })
            {
                s.Ask(kind);
                Assert.That(s.Marked, Is.EqualTo("cancel"));
                Assert.That(s.Focused, Is.SameAs(s.Cancel));
                s.Tick(Confirm);
                Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held", "rules:on_cancel", "no" }));
                Assert.That(s.Box.Open, Is.False);
            }
        }

        [Test]
        public void LeftRightAndTabPickAndConfirmPresses()
        {
            using var s = new Stage();
            s.Ask();
            foreach (var (keys, marked) in new[] { (Right, "ok"), (Right, "ok"), (Left, "cancel"), (Left, "cancel"), (Toggle, "ok"), (Toggle, "cancel"), (Toggle, "ok") })
            {
                s.Tick(keys);
                Assert.That(s.Marked, Is.EqualTo(marked));
                Assert.That(s.Focused, Is.SameAs(marked == "ok" ? s.Ok : s.Cancel));
            }
            Assert.That(s.Log, Is.Empty);
            s.Tick(Confirm);
            Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held", "rules:on_ok", "yes" }));
            s.Ask();
            Assert.That(s.Marked, Is.EqualTo("cancel"), "the next one starts on Cancel again");
        }

        [Test]
        public void CancelWinsWhateverIsMarkedAndWhateverElseIsPressed()
        {
            using var s = new Stage();
            s.Ask();
            s.Tick(Right);
            s.Tick(new ModUiConfirm.Keys { Cancel = true, Confirm = true });
            Assert.That(s.Log.Last(), Is.EqualTo("no"));
            s.Ask();
            s.Tick(new ModUiConfirm.Keys { Right = true, Confirm = true });
            Assert.That((s.Box.Open, s.Marked), Is.EqualTo((true, "ok")), "a move and a press in one frame: the move, so the press is not made on what was not seen");
            s.Tick(new ModUiConfirm.Keys { Left = true, Right = true });
            Assert.That(s.Marked, Is.EqualTo("cancel"));
        }

        [Test]
        public void AClickAnswers()
        {
            using var s = new Stage();
            s.Ask();
            s.Click(s.Ok);
            Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held", "rules:on_ok", "yes" }));
            s.Ask();
            s.Click(s.Cancel);
            Assert.That(s.Log.Last(), Is.EqualTo("no"));
            s.Click(s.Ok);
            Assert.That(s.Log.Last(), Is.EqualTo("no"), "a click that comes after the answer is none");
        }

        [Test]
        public void APressOutsideTheCardIsCancelAndOneOnItIsNot()
        {
            using var s = new Stage();
            s.Ask();
            s.Down(s.Layer.Q("mod-question-card"));
            Assert.That(s.Box.Open, Is.True);
            s.Down(s.Layer, button: 2);
            Assert.That(s.Box.Open, Is.True);
            s.Down(s.Layer);
            Assert.That(s.Log.Last(), Is.EqualTo("no"));
        }

        private const string LongWords = ", text = ('line\\n'):rep(150) .. 'the end'";
        private static ScrollView Scroll(Stage s) => s.Layer.Q<ScrollView>("mod-question-scroll");

        [Test]
        public void UpAndDownReadALongTextToItsEndBeforeAnyAnswer()
        {
            using var s = new Stage();
            s.Ask(LongWords);
            var scroll = Scroll(s);
            var text = s.Layer.Q("mod-question-text");
            Assert.That(text.worldBound.yMax, Is.GreaterThan(scroll.contentViewport.worldBound.yMax + 200f), "it does not fit");
            int Press(ModUiConfirm.Keys key)
            {
                int moved = 0;
                for (float before = float.NaN; !before.Equals(scroll.scrollOffset.y) && moved < 1000; moved++) { before = scroll.scrollOffset.y; s.Tick(key); }
                return moved - 1;
            }
            Assert.That(Press(Down), Is.InRange(5, 150), "presses to the end");
            Assert.That(text.worldBound.yMax, Is.LessThanOrEqualTo(scroll.contentViewport.worldBound.yMax + 1f), "the last line is in view");
            Assert.That((s.Box.Open, s.Marked, s.Log.Count), Is.EqualTo((true, "cancel", 0)), "reading answers nothing and moves no mark");
            Assert.That(Press(Up), Is.InRange(5, 150));
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(0f));
            s.Tick(new ModUiConfirm.Keys { Down = true, Up = true });
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(0f), "both are none");
            s.Tick(new ModUiConfirm.Keys { Down = true, Right = true });
            Assert.That((scroll.scrollOffset.y > 0f, s.Marked), Is.EqualTo((true, "ok")), "a stick held aslant does both");
            s.Tick(new ModUiConfirm.Keys { Down = true, Confirm = true });
            Assert.That(s.Log.Last(), Is.EqualTo("yes"), "a held Down does not swallow the answer");
            s.Ask(LongWords);
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(0f), "the next one starts at its top");
        }

        [Test]
        public void ATextThatFitsDoesNotScroll()
        {
            using var s = new Stage();
            foreach (string words in new[] { "", ", text = 'Short.'" })
            {
                s.Ask(words);
                for (int i = 0; i < 3; i++) s.Tick(Down);
                Assert.That((Scroll(s).scrollOffset.y, s.Box.Open, s.Marked), Is.EqualTo((0f, true, "cancel")));
                s.Tick(CancelKey);
            }
        }

        // a list acts on the press, so the second press of a double click on its row lands on the box
        [Test]
        public void TheSecondPressOfADoubleClickDoesNotAnswer()
        {
            using var s = new Stage();
            s.Press("return confirm({ title = 'x', on_ok = function() say('yes') end, on_cancel = function() say('no') end })");
            s.Tick();
            int onOk = 0;
            s.Ok.RegisterCallback<PointerDownEvent>(_ => onOk++, TrickleDown.TrickleDown);
            s.Now += 0.2;
            s.Down(s.Layer);
            s.Down(s.Ok);
            Assert.That((s.Box.Open, onOk), Is.EqualTo((true, 0)));
            s.Now += 0.2;
            s.Down(s.Ok);
            Assert.That(onOk, Is.EqualTo(1), "later presses reach the button");
        }

        [Test]
        public void ThePressThatOpenedItDoesNotAnswerIt()
        {
            using var s = new Stage();
            s.Press("return confirm({ title = 'x', on_ok = function() end })");
            s.Next = Confirm; // the same frame: the Enter that pressed the menu row
            s.Box.Tick(false);
            Assert.That(s.Box.Open, Is.True);
            s.Tick();
            s.Tick(Confirm);
            Assert.That(s.Box.Open, Is.False);
        }

        [Test]
        public void AnAnswerNobodyAskedForIsNotCalled()
        {
            using var s = new Stage();
            s.Press("return confirm({ title = 'x', on_ok = function() say('yes') end })");
            s.Settle();
            s.Log.Clear();
            s.Tick(CancelKey);
            Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held" }), "no on_cancel");
        }

        [Test]
        public void TheAnswerIsThePlayersOwnPressSoOnOkMayAskOnce()
        {
            using var s = new Stage();
            s.Ask(", on_ok = function() say(tostring(confirm({ title = 'Really?', on_ok = function() say('really') end }))) end");
            s.Tick(Right);
            s.Tick(Confirm);
            Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held", "rules:on_ok", "hold", "true" }));
            Assert.That((s.Box.Open, s.Label("mod-question-title"), s.Marked), Is.EqualTo((true, "Really?", "cancel")));
            s.Box.Tick(false);
            Assert.That(s.Box.Open, Is.True);
        }

        // 8.2: a mod can never keep the player in
        [Test]
        public void CancelAlwaysGetsOut()
        {
            using var s = new Stage();
            s.Press("function again() local ok, why = confirm({ title = 'Again?', on_ok = function() end, on_cancel = again }) say(tostring(ok) .. ': ' .. tostring(why)) end again()");
            Assert.That(s.Log.Last(), Is.EqualTo("true: nil"));
            s.Settle();
            s.Tick(CancelKey);
            Assert.That(s.Log.Last(), Is.EqualTo("nil: the player just cancelled a question"));
            Assert.That(s.Box.Open, Is.False);
            Assert.That(s.Press("return confirm({ title = 'Later', on_ok = function() end })"), Is.EqualTo("true"), "at the player's next press it may ask");
        }

        [Test]
        public void AHandlerThatThrowsLeavesTheBoxClosedAndUsable()
        {
            using var s = new Stage();
            s.Ask(", on_cancel = function() error('oops') end");
            Assert.Throws<ScriptRuntimeException>(() => s.Tick(CancelKey));
            Assert.That((s.Box.Open, s.Player.Inside("rules")), Is.EqualTo((false, false)));
            s.Ask();
            Assert.That(s.Box.Open, Is.True);
        }

        // ---- going away without an answer ----------------------------------------------------------------------------------------

        [Test]
        public void ItGoesWithoutAnAnswerWhenItsModStops()
        {
            using var s = new Stage();
            s.Ask();
            s.Box.ModStopped("another");
            Assert.That(s.Box.Open, Is.True, "not its mod");
            s.Box.ModStopped("rules"); // a stop, a reload, or a mod that failed
            Assert.That((s.Box.Open, s.Layer.style.display.value), Is.EqualTo((false, DisplayStyle.None)));
            Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held" }), "the input is the player's again and nothing was called");
            s.Tick(Confirm);
            s.Click(s.Ok);
            Assert.That(s.Log.Count, Is.EqualTo(2));
            s.Box.ModStopped("rules");
            Assert.That(s.Log.Count, Is.EqualTo(2), "nothing is let go twice");
        }

        [Test]
        public void ItNeverHoldsTheInputUnseen()
        {
            using (var s = new Stage())
            {
                s.Ask();
                s.Tick(Confirm, hidden: true); // a movie, the map: what hides the mods' windows
                Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held" }));
                s.Ask();
                s.Layer.RemoveFromHierarchy(); // the game UI's document was made again
                s.Next = Confirm;
                s.Box.Tick(false);
                Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held" }));
                s.Box.Attach(s.Panel.Root);
                s.Ask();
                s.Box.Dispose();
                Assert.That(s.Log, Is.EqualTo(new[] { "let go", "block held" }));
                Assert.That(s.Layer, Is.Null);
            }
        }

        // The Esc menu reads its keys itself, before or after the box does: it asks this, or one Enter would answer the
        // question and press the menu's row as well.
        [Test]
        public void TheKeysAreTheBoxesUntilTheFrameItClosedInIsOver()
        {
            using var s = new Stage();
            Assert.That(s.Box.HasKeys, Is.False);
            s.Ask();
            Assert.That(s.Box.HasKeys, Is.True);
            s.Tick(CancelKey);
            Assert.That((s.Box.Open, s.Box.HasKeys), Is.EqualTo((false, true)));
            s.Tick();
            Assert.That(s.Box.HasKeys, Is.False);
        }

        [Test]
        public void AttachingAgainKeepsOneLayer()
        {
            using var s = new Stage();
            s.Box.Attach(s.Panel.Root);
            Assert.That(s.Panel.Root.Query(ModUiConfirm.LayerName).ToList().Count, Is.EqualTo(1));
            Assert.That(s.Layer.style.display.value, Is.EqualTo(DisplayStyle.None), "closed, it takes no press");
        }

        // ---- the panel's own keys ---------------------------------------------------------------------------------------------------

        [Test]
        public void ThePanelsOwnNavigationNeitherPressesNorMoves()
        {
            using var s = new Stage();
            s.Ask();
            void Send(EventBase e, VisualElement at) { using (e) { e.target = at; at.SendEvent(e); } s.Panel.LayoutAt(1280, 720, 1f); }
            Send(NavigationSubmitEvent.GetPooled(EventModifiers.None), s.Cancel);
            Send(NavigationCancelEvent.GetPooled(EventModifiers.None), s.Cancel);
            Send(NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Right, EventModifiers.None), s.Cancel);
            Send(NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next, EventModifiers.None), s.Cancel);
            Send(KeyDownEvent.GetPooled('\t', KeyCode.Tab, EventModifiers.None), s.Cancel);
            Send(KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None), s.Cancel);
            Assert.That((s.Box.Open, s.Marked, s.Log.Count), Is.EqualTo((true, "cancel", 0)), "Tick reads the keys, so each press counts once");
            Assert.That(s.Focused, Is.SameAs(s.Cancel));
        }

        [Test]
        public void ATextFieldThatHadTheKeysLetsGo()
        {
            using var s = new Stage();
            var field = new TextField();
            s.Panel.Root.Insert(0, field);
            s.Panel.LayoutAt(1280, 720, 1f);
            int left = 0;
            field.RegisterCallback<FocusOutEvent>(_ => left++);
            field.Focus();
            s.Panel.LayoutAt(1280, 720, 1f);
            s.Ask();
            Assert.That((left, s.Focused), Is.EqualTo((1, (Focusable)s.Cancel)), "asked from on_submit: the player's typing goes nowhere else");
            s.Tick(CancelKey);
            Assert.That(s.Focused, Is.Null, "a closed box keeps no focus");
        }

        private static TextField FieldUnder(Stage s)
        {
            var field = new TextField { name = "password" };
            s.Panel.Root.Insert(0, field);
            s.Panel.LayoutAt(1280, 720, 1f);
            return field;
        }

        private static void GiveKeysTo(Stage s, TextField field)
        {
            field.Focus();
            s.Panel.LayoutAt(1280, 720, 1f);
            Assert.That(HasKeys(s, field), Is.True, "the field took the keys");
        }

        private static bool HasKeys(Stage s, TextField field) => s.Focused is VisualElement at && (at == field || field.Contains(at));

        [Test]
        public void TheFocusGoesBackToTheMarkedButtonButIsNotTakenFromTheBugReport()
        {
            using var s = new Stage();
            var field = FieldUnder(s);
            s.Ask();
            GiveKeysTo(s, field);
            s.Tick();
            Assert.That(s.Focused, Is.SameAs(s.Cancel));
            s.Tick(Right);
            GiveKeysTo(s, field);
            FfxuKeys.BugReportUpOverrideForTest = () => true; // its box is over this one, and the player types there
            s.Tick();
            Assert.That(HasKeys(s, field), Is.True);
            FfxuKeys.BugReportUpOverrideForTest = null;
            s.Tick();
            Assert.That((s.Focused, s.Marked), Is.EqualTo(((Focusable)s.Ok, "ok")), "the one that is marked, and the mark did not move");
            s.Focused.Blur();
            s.Tick();
            Assert.That(s.Focused, Is.SameAs(s.Ok), "nor may nothing at all have it");
            Assert.That(s.Log, Is.Empty);
        }

        [Test]
        public void AClosedBoxLeavesTheFocusWhereItIs()
        {
            using var s = new Stage();
            var field = FieldUnder(s);
            s.Ask();
            s.Tick(CancelKey);
            GiveKeysTo(s, field);
            s.Tick();
            Assert.That(HasKeys(s, field), Is.True);
        }

        // ---- the real keyboard, pad and game feed ---------------------------------------------------------------------------------------

        /// <summary>
        /// Real devices, a frame a call. In edit mode the Input System runs the editor's updates only, which do not stamp a
        /// device with the step its state changed in, so <c>wasPressedThisFrame</c> stays false (found by lane B569, whose
        /// <c>PlayerFrame</c> this follows): the stamp is put on here, and the state written to the device itself.
        /// </summary>
        private sealed class Devices : IDisposable
        {
            private static readonly FieldInfo UpdateStep = typeof(InputSystem).Assembly
                .GetType("UnityEngine.InputSystem.LowLevel.InputUpdate").GetField("s_UpdateStepCount", BindingFlags.Public | BindingFlags.Static);
            private static readonly FieldInfo DeviceStep = typeof(InputDevice).GetField("m_CurrentUpdateStepCount", BindingFlags.NonPublic | BindingFlags.Instance);
            private readonly InputSettings.BackgroundBehavior _background = InputSystem.settings.backgroundBehavior;
            private readonly GameObject _go = new GameObject("mod question test");
            private readonly Keyboard _keys;
            private readonly Gamepad _pad;
            private readonly FfxGame _native = new FfxGame(false);
            private readonly GameInput _feed = new GameInput();
            private long _update = 100;
            internal readonly GameHost Game;
            internal readonly Stage On;

            internal Devices()
            {
                FfxuKeys.ResetForTest();
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>("ModQuestionKb");
                _keys.MakeCurrent();
                _pad = InputSystem.AddDevice<Gamepad>("ModQuestionPad");
                _pad.MakeCurrent();
                Game = _go.AddComponent<GameHost>();
                Game.ForceFocusForTest(true);
                On = new Stage(Game);
            }

            private void Frame()
            {
                Assert.That((UpdateStep, DeviceStep), Is.Not.EqualTo(((FieldInfo)null, (FieldInfo)null)), "Input System 1.20.1's own fields");
                InputSystem.Update();
                foreach (var device in new InputDevice[] { _keys, _pad })
                {
                    device.MakeCurrent();
                    DeviceStep.SetValue(device, UpdateStep.GetValue(null));
                }
            }

            /// <summary>The keys that are down in the next frame.</summary>
            internal void Hold(params Key[] keys) { Frame(); InputState.Change(_keys, new KeyboardState(keys), InputUpdateType.Editor); }

            /// <summary>A frame with none and one with this: a press, and seen as one.</summary>
            internal void Press(Key key)
            {
                Hold();
                Hold(key);
                Assert.That(_keys[key].wasPressedThisFrame, Is.True, key + " went down in this frame");
            }

            internal void PressPad(GamepadButton button)
            {
                Frame();
                InputState.Change(_pad, new GamepadState(), InputUpdateType.Editor);
                Frame();
                InputState.Change(_pad, new GamepadState().WithButton(button), InputUpdateType.Editor);
                Assert.That(_pad[button].wasPressedThisFrame, Is.True, button + " went down in this frame");
            }

            /// <summary>The pad as it is in the next frame.</summary>
            internal void HoldPad(GamepadState state) { Frame(); InputState.Change(_pad, state, InputUpdateType.Editor); }

            internal void Poll() => _feed.Poll(_native, Game.Focused, Game.Captured, ++_update);
            internal bool GameHas(Key key) => _feed.SentKeyForTest(ScanCode.Of(key).Value);

            public void Dispose()
            {
                On.Dispose();
                Hold(); Poll();
                Hold(); Poll();
                GameHost.KeyPressedHereForTest = null;
                _feed.ReleaseHeld(_native);
                _feed.Dispose();
                _native.Dispose();
                InputSystem.RemoveDevice(_keys);
                InputSystem.RemoveDevice(_pad);
                InputSystem.settings.backgroundBehavior = _background;
                UnityEngine.Object.DestroyImmediate(_go);
                FfxuKeys.ResetForTest();
            }
        }

        [TestCase(Key.Enter, "cancel")]
        [TestCase(Key.NumpadEnter, "cancel")]
        [TestCase(Key.Space, "cancel")]
        [TestCase(Key.C, "cancel")]
        [TestCase(Key.Escape, "cancel")]
        [TestCase(Key.X, "cancel")]
        [TestCase(Key.Backspace, "cancel")]
        [TestCase(Key.RightArrow, "ok")]
        [TestCase(Key.Tab, "ok")]
        [TestCase(Key.LeftArrow, "stays")]
        [TestCase(Key.Y, "stays")]
        public void TheKeyboardsKeysAreTheMenusOwn(Key key, string does)
        {
            using var d = new Devices();
            d.On.Ask();
            d.Press(key);
            d.On.Box.Tick(false);
            Assert.That(d.On.Box.Open, Is.EqualTo(does != "cancel"));
            if (does != "cancel") Assert.That(d.On.Marked, Is.EqualTo(does == "ok" ? "ok" : "cancel"));
            else Assert.That(d.On.Log.Last(), Is.EqualTo("no"));
        }

        [TestCase(GamepadButton.South, "cancel")]
        [TestCase(GamepadButton.East, "cancel")]
        [TestCase(GamepadButton.DpadRight, "ok")]
        [TestCase(GamepadButton.DpadLeft, "stays")]
        [TestCase(GamepadButton.North, "stays")]
        public void ThePadsButtonsAreTheMenusOwn(GamepadButton button, string does)
        {
            using var d = new Devices();
            d.On.Ask();
            d.PressPad(button);
            d.On.Box.Tick(false);
            Assert.That(d.On.Box.Open, Is.EqualTo(does != "cancel"));
            if (does != "cancel") Assert.That(d.On.Marked, Is.EqualTo(does == "ok" ? "ok" : "cancel"));
        }

        [TestCase("arrow")]
        [TestCase("d-pad")]
        [TestCase("left stick")]
        [TestCase("right stick")]
        public void TheKeyboardAndThePadScrollAndHoldingGoesOn(string with)
        {
            using var d = new Devices();
            d.On.Ask(LongWords);
            var scroll = Scroll(d.On);
            void Frame(float y)
            {
                if (with == "arrow") { if (y == 0f) d.Hold(); else d.Hold(y < 0f ? Key.DownArrow : Key.UpArrow); }
                else if (with == "d-pad") d.HoldPad(y == 0f ? new GamepadState() : new GamepadState().WithButton(y < 0f ? GamepadButton.DpadDown : GamepadButton.DpadUp));
                else d.HoldPad(with == "left stick" ? new GamepadState { leftStick = new Vector2(0f, y) } : new GamepadState { rightStick = new Vector2(0f, y) });
                d.On.Now += 1.0 / 60;
                d.On.Box.Tick(false);
            }
            Frame(0f);
            Frame(-1f);
            float one = scroll.scrollOffset.y;
            Assert.That(one, Is.GreaterThan(10f), "a line or two at the press");
            for (int i = 0; i < 60; i++) Frame(-1f);
            float held = scroll.scrollOffset.y;
            Assert.That(held, Is.InRange(one * 5f, one * 40f), "held for a second it goes on, at the menus' own pace");
            for (int i = 0; i < 30; i++) Frame(0f);
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(held), "let go, it stops");
            Frame(1f);
            Assert.That(scroll.scrollOffset.y, Is.EqualTo(held - one).Within(0.01f), "and up again");
            Assert.That((d.On.Box.Open, d.On.Marked), Is.EqualTo((true, "cancel")));
        }

        [Test]
        public void KeysTypedElsewhereDoNotAnswer()
        {
            using var d = new Devices();
            d.On.Ask();
            FfxuKeys.BugReportUpOverrideForTest = () => true; // the bug report's box is over it
            d.Press(Key.Enter);
            d.On.Box.Tick(false);
            Assert.That(d.On.Box.Open, Is.True);
            FfxuKeys.BugReportUpOverrideForTest = null;
            GameHost.KeyPressedHereForTest = () => false; // another program has the keyboard
            d.Game.ForceFocusForTest(false);
            d.Press(Key.Enter);
            d.On.Box.Tick(false);
            Assert.That(d.On.Box.Open, Is.True);
            d.Game.ForceFocusForTest(true);
            d.Press(Key.Enter);
            d.On.Box.Tick(false);
            Assert.That(d.On.Box.Open, Is.False, "and here it answers");
        }

        // On the airship's password screen ModWindows.Clicked gives the screen's field the keys right after the handler that
        // asked (KeepNameEntryKeys). They stayed there: Enter sent the password off under the question (review 1).
        [TestCase(Key.Escape, KeyCode.Escape)]
        [TestCase(Key.Enter, KeyCode.Return)]
        public void AFieldThatTakesTheKeysWhileItIsOpenGetsNoneOfItsKeys(Key key, KeyCode code)
        {
            using var d = new Devices();
            var field = FieldUnder(d.On);
            int heard = 0;
            field.RegisterCallback<KeyDownEvent>(_ => heard++, TrickleDown.TrickleDown);
            FfxuKeys.TextFocusOverrideForTest = () => HasKeys(d.On, field); // the game asks its own documents, and this panel is none
            d.On.Ask();
            GiveKeysTo(d.On, field);
            d.On.Box.Tick(false);
            using (var e = KeyDownEvent.GetPooled('\0', code, EventModifiers.None)) // the panel sends a key to what has the focus
            {
                e.target = d.On.Focused as VisualElement;
                ((VisualElement)d.On.Focused).SendEvent(e);
            }
            d.On.Panel.LayoutAt(1280, 720, 1f);
            d.Press(key);
            d.On.Box.Tick(false);
            Assert.That((heard, d.On.Box.Open, d.On.Log.LastOrDefault()), Is.EqualTo((0, false, "no")), "keys the field heard, still open, answered");
        }

        // 8.2: "Leaving must also block keys still held. Otherwise the Confirm that pressed 'Close' also talks to someone."
        [Test]
        public void TheConfirmThatAnsweredNeverReachesTheGameUntilItIsLetGo()
        {
            using var d = new Devices();
            d.Poll();
            d.On.Ask();
            Assert.That(d.Game.Captured, Is.True, "the game gets nothing while it is open");
            d.Press(Key.C);
            d.Poll();
            Assert.That(d.GameHas(Key.C), Is.False);
            d.On.Box.Tick(false);
            Assert.That((d.On.Box.Open, d.Game.Captured), Is.EqualTo((false, false)));
            for (int i = 0; i < 3; i++)
            {
                d.Hold(Key.C);
                d.Poll();
                Assert.That(d.GameHas(Key.C), Is.False, "still held: not the game's");
            }
            d.Hold();
            d.Poll();
            d.Hold(Key.C);
            d.Poll();
            Assert.That(d.GameHas(Key.C), Is.True, "pressed anew it is");
        }

        [Test]
        public void AFrameWithOrWithoutTheBoxAllocatesNothing()
        {
            using var d = new Devices();
            long Frames() => Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 50; i++) d.On.Box.Tick(false);
                return AllocCounter.Since(before);
            });
            for (int i = 0; i < 3; i++) d.On.Box.Tick(false);
            long closed = Frames();
            d.On.Ask();
            for (int i = 0; i < 3; i++) d.On.Box.Tick(false);
            long open = Frames();
            Assert.That(d.On.Box.Open, Is.True);
            Assert.That((closed, open), Is.EqualTo((0L, 0L)));
        }
    }
}
