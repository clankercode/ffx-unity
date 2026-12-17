// FFXU (lane B520, free-cam-nits item 1): no hand-rolled take-back of a refused pause hold.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B520 item 1: <see cref="FFXU.Runtime.GameHost.HoldPause(object, bool, out bool)"/> takes a refused hold
    /// back itself, in that one place. This reads every C# file under <c>Assets/FFXU/Runtime</c> (outside the tests
    /// and self-tests, which may release held pauses however they like) and fails on a <c>HoldPause(..., false)</c>
    /// inside an <c>if (refused ...)</c> block — the hand-rolled take-back every holder used to copy. A plain release
    /// (not under a refused check) is fine, as is GameHost's own.
    /// </summary>
    public sealed class PauseHoldTakeBackGuardTests
    {
        private static bool IsTest(string relativePath) =>
            relativePath.StartsWith("SelfTests/", StringComparison.Ordinal) || relativePath.Contains("/SelfTests/")
            || relativePath.EndsWith("Test.cs", StringComparison.Ordinal);

        /// <summary>Every "if ( ... refused ... )" in this code, with the brace span of its block (or its single
        /// statement): "line N: HoldPause(..., false) under if (refused...)".</summary>
        private static List<string> HandRolledTakeBacks(string code)
        {
            var hits = new List<string>();
            foreach (Match m in Regex.Matches(code, @"\bif\s*\((?<cond>[^()]*(?:\([^()]*\)[^()]*)*)\)"))
            {
                string cond = m.Groups["cond"].Value;
                if (cond.IndexOf("refused", StringComparison.Ordinal) < 0) continue;
                int i = m.Index + m.Length;
                while (i < code.Length && char.IsWhiteSpace(code[i])) i++;
                int end;
                if (i < code.Length && code[i] == '{')
                {
                    int depth = 0; end = i;
                    for (; end < code.Length; end++)
                    {
                        if (code[end] == '{') depth++;
                        else if (code[end] == '}' && --depth == 0) { end++; break; }
                    }
                }
                else { int semi = code.IndexOf(';', i); end = semi < 0 ? code.Length : semi + 1; }
                string block = code.Substring(i, Math.Min(end, code.Length) - i);
                foreach (Match call in Regex.Matches(block, @"\bHoldPause\s*\([^;]*?,\s*false\b"))
                {
                    int at = i + call.Index, line = 1;
                    for (int k = 0; k < at; k++) if (code[k] == '\n') line++;
                    hits.Add($"line {line}: HoldPause(..., false) under if ({cond.Trim()})");
                }
            }
            return hits;
        }

        [Test]
        public void NoHolderTakesARefusedHoldBackItself()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            Assert.That(Directory.Exists(runtimeRoot), Is.True, runtimeRoot);

            var unexpected = new List<string>();
            int scanned = 0;
            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                if (IsTest(rel) || rel == "GameHost.cs") continue;
                scanned++;
                string source = File.ReadAllText(file);
                if (source.IndexOf("HoldPause", StringComparison.Ordinal) < 0) continue;
                foreach (string hit in HandRolledTakeBacks(CodeOnly(source)))
                    unexpected.Add($"{rel}:{hit}");
            }

            Assert.That(scanned, Is.GreaterThan(200), "the whole of Assets/FFXU/Runtime outside the tests was read");
            Assert.That(unexpected, Is.Empty,
                "GameHost.HoldPause takes a refused hold back itself (lane B520 item 1): a HoldPause(..., false) " +
                "under if (refused...) is the hand-rolled copy every holder used to keep; drop it and let the " +
                "refused answer alone drive the status and the rest");
        }

        [Test]
        public void TheRuleSeesTheTakeBackAndNothingElse()
        {
            const string sample = @"
host.HoldPause(owner, true, out bool refused);
if (refused) { host.HoldPause(owner, false); return; }
if (on && refused) host.HoldPause(owner, false, out _);
if (refused)
{
    host.HoldPause(owner, false);
    SetStatus(why);
}
host.HoldPause(owner, false, out bool releaseRefused);
if (releaseRefused) Note(why);
if (_held) host.HoldPause(owner, false);
else if (refused) SetStatus(why);
""";
            Assert.That(HandRolledTakeBacks(CodeOnly(sample)), Is.EqualTo(new[]
            {
                "line 3: HoldPause(..., false) under if (refused)",
                "line 4: HoldPause(..., false) under if (on && refused)",
                "line 7: HoldPause(..., false) under if (refused)",
            }));
        }

        /// <summary>GameHost takes a refused hold back itself (lane B520 item 1): the owner the game would not pause
        /// for is not counted, and a second owner holding still keeps the game held.</summary>
        [Test]
        public void GameHostTakesARefusedHoldBack()
        {
            var holds = new FFXU.Runtime.PauseHolds();
            var owner = new object();
            holds.Set(owner, true, out bool flip);
            Assert.That(flip, Is.True, "the first hold would flip the native flag");
            holds.Set(owner, false, out _); // what GameHost does on refused, beside the SetPaused call
            Assert.That(holds.Held, Is.False, "nothing is counted after the take-back");
            var other = new object();
            holds.Set(other, true, out _);
            holds.Set(owner, true, out bool flip2);
            Assert.That(flip2, Is.False, "a second owner does not flip");
            holds.Set(owner, false, out _);
            Assert.That(holds.HeldBy(other), Is.True, "the other owner's hold stands");
        }

        /// <summary>
        /// Review of lane B520: the take-back through the real <see cref="FFXU.Runtime.GameHost.HoldPause(object, bool, out
        /// bool)"/>, not a re-play of it. The host is a bare component whose game is not running (no native game: every
        /// pause is refused). Before the lane the refused owner stayed counted until its holder let go by itself, so a
        /// holder that forgot left FFXU believing the game was held; now the host drops it in the same call, the answer
        /// still says refused, and a hold taken again is asked of the game again.
        /// </summary>
        [Test]
        public void TheHostDropsARefusedHoldInTheSameCall()
        {
            var game = new FFXU.Interop.FfxGame(false);
            try
            {
                var host = FrameCall.Bare<FFXU.Runtime.GameHost>();
                FrameCall.Set(host, "_pausers", new FFXU.Runtime.PauseHolds());
                FrameCall.Set(host, "<Game>k__BackingField", game);
                FrameCall.Set(host, "<Started>k__BackingField", true);
                var owner = new object();

                Assert.That(game.SetPaused(true), Is.False, "the control: a game that is not running refuses to pause");
                bool changed = host.HoldPause(owner, true, out bool refused);
                Assert.That(refused, Is.True, "the game refused the hold");
                Assert.That(changed, Is.True, "the ask is answered as a change (the take-back is the host's own doing)");
                Assert.That(host.PauseHolds.HeldBy(owner), Is.False, "the refused owner is not left counted");
                Assert.That(host.PauseHolds.Held, Is.False, "nothing is held");
                Assert.That(host.PauseHolds.Others(null), Is.Empty, "the status line would name nobody");

                // asked again (P once more): a fresh ask of the game, refused and dropped the same way
                Assert.That(host.HoldPause(owner, true, out refused), Is.True, "a second ask is a change again");
                Assert.That(refused, Is.True, "and refused again");
                Assert.That(host.PauseHolds.Held, Is.False, "and not counted");

                // letting go of what is not held changes nothing and is no error
                Assert.That(host.HoldPause(owner, false, out refused), Is.False, "nothing to let go");
                Assert.That(refused, Is.False, "the game is not asked");
            }
            finally { game.Dispose(); }
        }

        /// <summary>The code of a C# file: comments, strings and character literals blanked, line for line the same
        /// (the braces of an interpolated string's holes are code and stay). Copied from FloatSortGuardTests.</summary>
        private static string CodeOnly(string source) => new Lexer(source).Run();

        private sealed class Lexer
        {
            private readonly string _s;
            private readonly StringBuilder _out;
            private int _i;

            internal Lexer(string source) { _s = source; _out = new StringBuilder(source.Length); }

            internal string Run()
            {
                Code(until: '\0');
                return _out.ToString();
            }

            private void Code(char until)
            {
                int depth = 0;
                while (_i < _s.Length)
                {
                    char c = _s[_i], d = _i + 1 < _s.Length ? _s[_i + 1] : '\0';
                    if (until != '\0' && depth == 0 && c == until) { Put(c); return; }
                    if (c == '{') depth++;
                    else if (c == '}' && depth > 0) depth--;
                    if (c == '/' && d == '/') { while (_i < _s.Length && _s[_i] != '\n') Blank(); }
                    else if (c == '/' && d == '*')
                    {
                        int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                        end = end < 0 ? _s.Length : end + 2;
                        while (_i < end) Blank();
                    }
                    else if (c == '$' && d == '"') Interpolated(verbatim: false);
                    else if (c == '$' && d == '@' && At(_i + 2) == '"') Interpolated(verbatim: true);
                    else if (c == '@' && d == '$' && At(_i + 2) == '"') Interpolated(verbatim: true);
                    else if (c == '"') String(verbatim: false);
                    else if (c == '@' && d == '"') String(verbatim: true);
                    else if (c == '\'') Char();
                    else Put(c);
                }
            }

            private char At(int at) => at < _s.Length ? _s[at] : '\0';

            private void Put(char c) { _out.Append(c); _i++; }

            private void Blank()
            {
                _out.Append(_s[_i] == '\n' ? '\n' : ' ');
                _i++;
            }

            private bool StringText(bool verbatim)
            {
                char c = _s[_i];
                if (c == '\n') { Put(c); return false; }
                Blank();
                if (!verbatim)
                {
                    if (c == '\\' && _i < _s.Length) Blank();
                    return c == '"';
                }
                if (c != '"') return false;
                if (At(_i) == '"') { Blank(); return false; }
                return true;
            }

            private void String(bool verbatim)
            {
                if (verbatim) Blank();
                Blank();
                while (_i < _s.Length && !StringText(verbatim)) { }
            }

            private void Interpolated(bool verbatim)
            {
                while (_i < _s.Length && _s[_i] != '"') Blank();
                if (_i >= _s.Length) return;
                Blank();
                while (_i < _s.Length)
                {
                    char c = _s[_i], d = _i + 1 < _s.Length ? _s[_i + 1] : '\0';
                    if (c == '{' && d == '{') { Blank(); Blank(); continue; }
                    if (c == '}' && d == '}') { Blank(); Blank(); continue; }
                    if (c == '{') { Put(c); Code(until: '}'); continue; }
                    if (StringText(verbatim)) return;
                }
            }

            private void Char()
            {
                Blank();
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    Blank();
                    if (c == '\\' && _i < _s.Length) Blank();
                    else if (c == '\'') return;
                }
            }
        }
    }
}
