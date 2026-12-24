// FFXU (lane ui-api66-foundations): ffxu.clipboard.set (Runtime/Modding/ModClipboardGate.cs, mod API 66): only at the player's
// own press, only plain text of a bounded size, and never the machine's own clipboard here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class ModClipboardGateTests
    {
        private const string NotNow = "only after the player's own press: in a click, a change, a key or a menu row";
        private readonly List<string> _copied = new List<string>();
        private ModPlayerHandler _player;
        private ModClipboardGate _gate;

        [SetUp]
        public void Fresh()
        {
            _copied.Clear();
            _player = new ModPlayerHandler();
            _gate = new ModClipboardGate(_player, _copied.Add);
        }

        private string Copy(string text, string mod = "room") { using (_player.Enter(mod)) return _gate.Set(mod, text); }

        [Test]
        public void ACopyInAHandlerThePlayerCausedReachesTheClipboard()
        {
            Assert.That(Copy("ABCD-1234"), Is.Null);
            Assert.That(_copied, Is.EqualTo(new[] { "ABCD-1234" }));
            Assert.That(Copy("second"), Is.Null);
            Assert.That(_copied.Last(), Is.EqualTo("second"));
        }

        [Test]
        public void OutsideOneNothingIsCopied()
        {
            Assert.That(_gate.Set("room", "ABCD"), Is.EqualTo(NotNow), "update, or an event of the game");
            using (_player.Enter("another")) Assert.That(_gate.Set("room", "ABCD"), Is.EqualTo(NotNow), "another mod's press");
            using (_player.Enter("room"))
                using (_player.Enter(null)) Assert.That(_gate.Set("room", "ABCD"), Is.EqualTo(NotNow), "an event the game raised from inside the handler");
            Assert.That(Copy("ok"), Is.Null);
            Assert.That(_gate.Set("room", "ABCD"), Is.EqualTo(NotNow), "and once the handler has ended");
            Assert.That(_copied, Is.EqualTo(new[] { "ok" }));
        }

        [Test]
        public void TextOverFourKibIsRefusedWholeNotCut()
        {
            Assert.That(ModClipboardGate.MaxBytes, Is.EqualTo(4096));
            Assert.That(Copy(new string('a', 4096)), Is.Null);
            Assert.That(_copied.Single().Length, Is.EqualTo(4096));
            Assert.That(Copy(new string('a', 4097)), Is.EqualTo("the text is over 4 KiB"));
            Assert.That(Copy(new string('a', 5_000_000)), Is.EqualTo("the text is over 4 KiB"));
            Assert.That(_copied.Count, Is.EqualTo(1), "half a code is worse than none");
        }

        [Test]
        public void TheSizeIsInBytesAsOtherProgramsGetIt()
        {
            Assert.That(Copy(new string('é', 2048)), Is.Null, "2 bytes each");
            Assert.That(Copy(new string('é', 2049)), Is.EqualTo("the text is over 4 KiB"));
            Assert.That(Copy(new string('日', 1366)), Is.EqualTo("the text is over 4 KiB"), "3 each");
        }

        // a terminal or a chat box that gets the paste must not find anything in it the player did not see
        [Test]
        public void WhatThePlayerCannotSeeIsNotCopied()
        {
            Assert.That(Copy("a\0b\u001b[31mc\u0007\u007f\u0085d\u202ee\u200bf\ufeff"), Is.Null);
            Assert.That(_copied.Last(), Is.EqualTo("ab[31mcdef"));
            Assert.That(Copy("half \ud83d pair \ude00"), Is.Null);
            Assert.That(_copied.Last(), Is.EqualTo("half  pair "));
            Assert.That(Copy("whole 😀 ünï 日本"), Is.Null);
            Assert.That(_copied.Last(), Is.EqualTo("whole 😀 ünï 日本"));
        }

        /// <summary>What Unicode calls ignorable when drawn (Default_Ignorable_Code_Point), the marks that turn text round among
        /// it, and the blanks that are letters or signs to it. Each alone, and each end of a range.</summary>
        private static readonly int[] DrawNothing =
        {
            0xE0000, 0xE0001, 0xE0020, 0xE0041, 0xE007F, // tags: a whole hidden sentence can be written in them
            0x3164, 0x2800, 0x034F, 0x115F, 0x1160, 0xFFA0, // fillers and blanks
            0x00AD, 0x061C, 0x180E, 0x200B, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2060, 0x2064, 0x2066, 0x2067, 0x2068, 0x2069, 0x206A, 0x206F, 0xFEFF,
            0xFFF0, 0xFFF8, 0xFFF9, 0xFFFB, 0x17B4, 0x17B5, 0x180B, 0x180D, 0x180F, 0x13430, 0x1343F, 0x1BCA0, 0x1BCA3, 0x1D159, 0x1D173, 0x1D17A,
            0xFE00, 0xFE0D, 0xE0100, 0xE01EF, 0xE0FFF, // variation selectors carry a byte each
        };

        [Test]
        public void NoCharacterThatDrawsNothingIsCopied()
        {
            foreach (int code in DrawNothing)
            {
                string unseen = char.ConvertFromUtf32(code), name = "U+" + code.ToString("X4");
                Assert.That(Copy("a" + unseen + "b" + unseen + unseen), Is.Null, name);
                Assert.That(_copied.Last(), Is.EqualTo("ab"), name);
                int before = _copied.Count;
                Assert.That(Copy(unseen + unseen), Is.EqualTo("there is no text to copy"), name + " alone");
                Assert.That(_copied.Count, Is.EqualTo(before), name);
            }
            string hidden = string.Concat("rm -rf".Select(c => char.ConvertFromUtf32(0xE0000 + c)));
            Assert.That(Copy("ABCD" + hidden + "\n" + hidden + "EFGH"), Is.Null);
            Assert.That(_copied.Last(), Is.EqualTo("ABCD\nEFGH"));
        }

        // Scripts and emoji are written with the joiners and the two emoji selectors, so those stay where they do that. In a room
        // code they do nothing, and it would paste as a wrong one.
        [Test]
        public void JoinersAndEmojiSelectorsStayOnlyWhereTheyDoSomething()
        {
            foreach (string whole in new[] { "\u2764\ufe0f\u200d\U0001F525", "\U0001F469\U0001F3FD\u200d\U0001F4BB!", "\u0646\u0645\u06cc\u200c\u062e\u0648\u0627\u0647\u0645", "\u0915\u094d\u200d\u0937", "1\ufe0f\u20e3 \u00a9\ufe0f" })
            {
                Assert.That(Copy(whole), Is.Null);
                Assert.That(_copied.Last(), Is.EqualTo(whole));
            }
            foreach (var (text, plain) in new[]
            {
                ("a\u200db\u200cc\ufe0fd", "abcd"), ("\u65e5\u200d\u672c\ufe0f", "\u65e5\u672c"), ("12\ufe0f34\u200d", "1234"), ("\u06cc" + new string('\u200c', 50) + "\u062e", "\u06cc\u200c\u062e"),
                ("\u2764\ufe0f\ufe0e\ufe0f", "\u2764\ufe0f"), ("\u06cc\u200c\u200d\ufe0f", "\u06cc"), ("\u200d\ufe0f\u06cc", "\u06cc"),
                ("\u06cc\u200c \u200c\u062e", "\u06cc \u062e"), ("\u06cc\u200c\n\u200c\ufe0f\u062e", "\u06cc\n\u062e"),
            })
            {
                Assert.That(Copy(text), Is.Null);
                Assert.That(_copied.Last(), Is.EqualTo(plain));
            }
            foreach (string none in new[] { "\u200d", "\u200c\u200c", "\ufe0f", "\ufe0e\u200d" }) Assert.That(Copy(none), Is.EqualTo("there is no text to copy"));
        }

        [Test]
        public void LinesAndTabsStayWithOneKindOfLineEnd()
        {
            Assert.That(Copy("a\tb\r\nc\rd\ne"), Is.Null);
            Assert.That(_copied.Single(), Is.EqualTo("a\tb\nc\nd\ne"));
        }

        [Test]
        public void NothingToCopyLeavesTheClipboardAsItIs()
        {
            foreach (string none in new[] { "", null, "\0\u001b" })
                Assert.That(Copy(none), Is.EqualTo("there is no text to copy"));
            Assert.That(_copied, Is.Empty);
            Assert.That(Copy(" "), Is.Null, "a space is text");
        }

        [Test]
        public void AClipboardThatFailsIsAnAnswerNotAStoppedMod()
        {
            var gate = new ModClipboardGate(_player, _ => throw new InvalidOperationException("no display"));
            using (_player.Enter("room")) Assert.That(gate.Set("room", "x"), Is.EqualTo("the clipboard did not take it: no display"));
        }

        // ---- from Lua ---------------------------------------------------------------------------------------------------------

        private int _calls;

        private string Lua(string code, bool pressed = true, ModBudget budget = null)
        {
            var script = new Script(CoreModules.Preset_HardSandbox);
            if (budget != null) script.AttachDebugger(budget);
            var clipboard = new Table(script);
            _calls = 0;
            clipboard.Set("set", DynValue.NewCallback((c, a) => { _calls++; return _gate.Call("room", a, budget); }, "set"));
            script.Globals.Set("clipboard", DynValue.NewTable(clipboard));
            DynValue answer;
            if (pressed) using (_player.Enter("room")) answer = script.DoString(code);
            else answer = script.DoString(code);
            return answer.Type == DataType.Tuple ? string.Join(", ", answer.Tuple.Select(v => v.ToPrintString())) : answer.ToPrintString();
        }

        [Test]
        public void ItAnswersTrueOrNilAndWhy()
        {
            Assert.That(Lua("return clipboard.set('ABCD')"), Is.EqualTo("true"));
            Assert.That(Lua("return clipboard.set(1234)"), Is.EqualTo("true"), "a number is text, as everywhere in Lua");
            Assert.That(_copied, Is.EqualTo(new[] { "ABCD", "1234" }));
            Assert.That(Lua("return clipboard.set('ABCD')", pressed: false), Is.EqualTo("nil, " + NotNow));
            Assert.That(Lua("return clipboard.set('')"), Is.EqualTo("nil, there is no text to copy"));
            Assert.That(Lua("return clipboard.set(('x'):rep(4097))"), Is.EqualTo("nil, the text is over 4 KiB"));
        }

        // review 1: one handler made 2,022 copies of 4,000 characters in 141 ms, on a budget of 4
        [Test]
        public void ATightLoopCopiesOnce()
        {
            Assert.That(Lua("local n = 0 for i = 1, 2022 do if clipboard.set(('x'):rep(100) .. i) then n = n + 1 end end return n"), Is.EqualTo("1"));
            Assert.That((_calls, _copied.Count), Is.EqualTo((2022, 1)));
            Assert.That(_copied.Single(), Does.EndWith("x1"), "the first: what the player asked for");
            Assert.That(Lua("return clipboard.set('a'), clipboard.set('b')"), Is.EqualTo("true, nil, one copy for each press, and this press has had it"));
            Assert.That(Lua("return clipboard.set('c')"), Is.EqualTo("true"), "the next press has its own");
            Assert.That(_copied.Skip(1), Is.EqualTo(new[] { "a", "c" }));
        }

        [Test]
        public void ACallIsPaidForByTheLengthOfItsText()
        {
            var budget = new ModBudget();
            long Steps(string text)
            {
                budget.Begin(1000);
                using (_player.Enter("room")) _gate.Set("room", text, budget);
                budget.End();
                return budget.Steps;
            }
            Assert.That((Steps("x"), Steps(new string('x', 4096)), Steps(new string('x', 80_000))), Is.EqualTo((1L, 513L, 10_001L)), "as a text_input's words are");
        }

        // the clock has run out before the loop starts, so only the work counts, whatever the machine's load
        [Test]
        public void ALoopOfCopiesIsStoppedByItsBudget()
        {
            var budget = new ModBudget { HostCreditLimitMs = 0 };
            budget.Begin(0);
            Assert.Throws<ScriptRuntimeException>(() => Lua("local t = ('x'):rep(4000) while true do clipboard.set(t) end", budget: budget));
            budget.End();
            Assert.That((budget.Tripped, _copied.Count), Is.EqualTo((true, 1)));
            Assert.That(_calls, Is.LessThan(50), "4,000 characters are 501 steps, and 20,000 are free");
        }

        [Test]
        public void ARefusedTextDoesNotUseUpThePressButAFailedCopyDoes()
        {
            Assert.That(Lua("clipboard.set('') clipboard.set(('x'):rep(5000)) return clipboard.set('short')"), Is.EqualTo("true"));
            int tried = 0;
            var gate = new ModClipboardGate(_player, _ => { tried++; throw new InvalidOperationException("no display"); });
            using (_player.Enter("room")) for (int i = 0; i < 5; i++) gate.Set("room", "x");
            Assert.That(tried, Is.EqualTo(1), "a clipboard that hangs is not tried again and again in one press");
        }

        [Test]
        public void AHandlerRunFromInsideAnotherSharesItsPress()
        {
            using (_player.Enter("room"))
            {
                Assert.That(_gate.Set("room", "first"), Is.Null);
                using (_player.Enter("room")) Assert.That(_gate.Set("room", "nested"), Does.StartWith("one copy"));
                using (_player.Enter("another")) Assert.That(_gate.Set("another", "nested"), Does.StartWith("one copy"));
                using (_player.Enter(null)) { }
                Assert.That(_gate.Set("room", "again"), Does.StartWith("one copy"));
            }
            Assert.That(Copy("next"), Is.Null);
            Assert.That(_copied, Is.EqualTo(new[] { "first", "next" }));
        }

        [TestCase("clipboard.set()")]
        [TestCase("clipboard.set({})")]
        [TestCase("clipboard.set(true)")]
        [TestCase("clipboard.set(function() end)")]
        public void WhatIsNoTextIsAnError(string code)
        {
            Assert.Throws<ScriptRuntimeException>(() => Lua(code));
            Assert.That(_copied, Is.Empty);
        }

        [Test]
        public void ARefusalCostsTheGameNothing()
        {
            string answer = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 100; i++) answer = _gate.Set("room", "ABCD");
                return AllocCounter.Since(before);
            });
            Assert.That(answer, Is.EqualTo(NotNow));
            Assert.That(bytes, Is.EqualTo(0));
        }

        /// <summary>The machine's clipboard is written in one line of the gate, which only a gate made without a sink has: no
        /// test here makes one, and there is no way to read it.</summary>
        [Test]
        public void TheMachinesClipboardIsWrittenInOnePlaceAndNeverRead()
        {
            string word = "system" + "CopyBuffer";
            string root = Path.Combine(Application.dataPath, "FFXU");
            var lines = File.ReadAllLines(Path.Combine(root, "Runtime", "Modding", "ModClipboardGate.cs"))
                .Where(l => l.Contains(word) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal)).Select(l => l.Trim()).ToArray();
            Assert.That(lines, Is.EqualTo(new[] { "private static void WriteSystem(string text) => GUIUtility." + word + " = text;" }));
            string tests = File.ReadAllText(Path.Combine(root, "Tests", "EditMode", "ModClipboardGateTests.cs"));
            Assert.That(tests, Does.Not.Contain(word));
            Assert.That(tests.Split(new[] { "new ModClipboard" + "Gate(_player)" }, StringSplitOptions.None).Length, Is.EqualTo(1));
        }
    }
}
