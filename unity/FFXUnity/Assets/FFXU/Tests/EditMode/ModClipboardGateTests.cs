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

        private string Lua(string code, bool pressed = true)
        {
            var script = new Script(CoreModules.Preset_HardSandbox);
            var clipboard = new Table(script);
            clipboard.Set("set", DynValue.NewCallback((c, a) => _gate.Call("room", a), "set"));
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
