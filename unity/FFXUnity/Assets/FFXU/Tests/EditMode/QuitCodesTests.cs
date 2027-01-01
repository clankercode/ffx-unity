// FFXU (lane B236, quit-codes): guard against raw Application.Quit and Environment.Exit in Runtime/.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class QuitCodesTests
    {
        private static readonly Regex RawApplicationQuit = new(
            @"(?:\b(?:global\s*::\s*)?UnityEngine\s*\.\s*)?@?\bApplication\s*\.\s*@?Quit\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex ApplicationAlias = new(
            @"\busing\s+@?([A-Za-z_]\w*)\s*=\s*(?:global\s*::\s*)?UnityEngine\s*\.\s*Application\s*;",
            RegexOptions.Compiled);

        private static readonly Regex ApplicationUsingStatic = new(
            @"\busing\s+static\s+(?:global\s*::\s*)?UnityEngine\s*\.\s*Application\s*;",
            RegexOptions.Compiled);

        private static readonly Regex RawEnvironmentExit = new(
            @"(?:\b(?:global\s*::\s*)?System\s*\.\s*)?@?\bEnvironment\s*\.\s*@?Exit\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex EnvironmentAlias = new(
            @"\busing\s+@?([A-Za-z_]\w*)\s*=\s*(?:global\s*::\s*)?System\s*\.\s*Environment\s*;",
            RegexOptions.Compiled);

        private static readonly Regex EnvironmentUsingStatic = new(
            @"\busing\s+static\s+(?:global\s*::\s*)?System\s*\.\s*Environment\s*;",
            RegexOptions.Compiled);

        // Lane B467: MovieView.Quit( with what it was asked, where another file calls it.
        private static readonly Regex MovieViewQuitCall = new(
            @"\bMovieView\s*\.\s*Quit\s*\(([^)]*)\)",
            RegexOptions.Compiled);

        // Every raw Application.Quit( allowed under Assets/FFXU/Runtime, with exact call count and reason.
        private static readonly Dictionary<string, (int Count, string Reason)> RawQuitAllowList =
            new(StringComparer.Ordinal)
            {
                ["Media/MovieView.cs"] = (2, "MovieView.Quit no-instance fallback and MovieView.QuitNow final quit call"),
                ["SelfTests/MovieCloseTest.cs"] = (1, "deliberate --movie-quit-raw test harness (lane B229) verifying MovieView.WantsToQuit"),
            };

        // Every Environment.Exit( allowed under Assets/FFXU/Runtime, with exact call count and reason.
        private static readonly Dictionary<string, (int Count, string Reason)> EnvironmentExitAllowList =
            new(StringComparer.Ordinal)
            {
                ["SelfTests/MediaSelfTest.cs"] = (1, "15 s off-main-thread fallback when Unity teardown stalls; passes code directly to OS exit status"),
            };

        [Test]
        public void EveryRuntimeQuitGoesThroughSelfTestExitOutsideTheAllowList()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            Assert.That(Directory.Exists(runtimeRoot), Is.True, runtimeRoot);

            var unexpected = new List<string>();
            var allowCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int scanned = 0;

            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                int matches = CountIn(file, "Application", CountRawApplicationQuits);
                if (RawQuitAllowList.ContainsKey(rel))
                {
                    allowCounts[rel] = matches;
                }
                else if (matches > 0)
                {
                    unexpected.Add($"{rel} ({matches} raw Application.Quit call(s))");
                }
            }

            Assert.That(scanned, Is.GreaterThan(200), "Runtime source files scanned");
            Assert.That(unexpected, Is.Empty,
                "Raw Application.Quit( in Runtime/ loses its exit code over a playing movie; use SelfTestExit.Quit(code) instead:\n  "
                + string.Join("\n  ", unexpected));

            foreach (var entry in RawQuitAllowList)
            {
                Assert.That(allowCounts.TryGetValue(entry.Key, out int actual), Is.True,
                    $"Allow-listed file missing: {entry.Key} ({entry.Value.Reason})");
                Assert.That(actual, Is.EqualTo(entry.Value.Count),
                    $"Allow-listed file {entry.Key} call count drifted ({entry.Value.Reason})");
            }
        }

        [Test]
        public void EveryRuntimeEnvironmentExitIsInTheAllowList()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var unexpected = new List<string>();
            var allowCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                int matches = CountIn(file, "Environment", CountRawEnvironmentExits);
                if (EnvironmentExitAllowList.ContainsKey(rel))
                    allowCounts[rel] = matches;
                else if (matches > 0)
                    unexpected.Add($"{rel} ({matches} Environment.Exit call(s))");
            }

            Assert.That(unexpected, Is.Empty,
                "Unexpected Environment.Exit( in Runtime/; use SelfTestExit.Quit(code) on the main thread:\n  "
                + string.Join("\n  ", unexpected));

            foreach (var entry in EnvironmentExitAllowList)
            {
                Assert.That(allowCounts.TryGetValue(entry.Key, out int actual), Is.True,
                    $"Allow-listed file missing: {entry.Key} ({entry.Value.Reason})");
                Assert.That(actual, Is.EqualTo(entry.Value.Count),
                    $"Allow-listed file {entry.Key} call count drifted ({entry.Value.Reason})");
            }
        }

        [Test]
        public void AFailingQuitLogsTheRatesBeforeItHandsTheCodeOn()
        {
            string exit = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests", "SelfTestExit.cs"));
            Assert.That(File.Exists(exit), Is.True, exit);
            // Lane B467: the guard, the line, then the hand-off, next to each other and in that order. A non-zero quit
            // that handed the code on without the line would end a failing check without saying how fast the player ran.
            Assert.That(StripCommentsAndStrings(File.ReadAllText(exit)), Does.Match(
                @"if\s*\(\s*exitCode\s*!=\s*0\s*\)\s*SelfTestRates\s*\.\s*LogFailingRun\s*\(\s*\)\s*;\s*Media\s*\.\s*MovieView\s*\.\s*Quit\s*\(\s*exitCode\s*\)\s*;"),
                "SelfTestExit.Quit must call SelfTestRates.LogFailingRun for a non-zero code, right before MovieView.Quit");
        }

        [Test]
        public void MovieViewQuitIsAskedNowhereElseWithAFailingCode()
        {
            // Lane B467: a failing check ends through SelfTestExit.Quit, where its rates line is logged. MovieView.Quit
            // is the player's own quit and that shared place's hand-off, so everywhere else its code is 0 or nothing.
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var others = new List<string>();
            int scanned = 0;
            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                if (rel == "Media/MovieView.cs" || rel == "SelfTests/SelfTestExit.cs") continue;
                scanned++;
                string source = File.ReadAllText(file);
                if (source.IndexOf("MovieView", StringComparison.Ordinal) < 0) continue;
                string code = StripCommentsAndStrings(source);
                foreach (Match m in MovieViewQuitCall.Matches(code))
                {
                    string asked = m.Groups[1].Value.Trim();
                    if (asked.Length > 0 && asked != "0") others.Add($"{rel} (MovieView.Quit({asked}))");
                }
            }

            Assert.That(scanned, Is.GreaterThan(200), "Runtime source files scanned");
            Assert.That(others, Is.Empty,
                "MovieView.Quit ends the player without SelfTestExit.Quit's rates line; a failing code goes through SelfTestExit.Quit:\n  "
                + string.Join("\n  ", others));
        }

        [Test]
        public void OutsideExitCodePreservesExplicitNonZeroProcessExitCode()
        {
            Assert.That(MovieView.OutsideExitCode(failed: false, processExitCode: 0), Is.EqualTo(0));
            Assert.That(MovieView.OutsideExitCode(failed: true, processExitCode: 0), Is.EqualTo(1));
            Assert.That(MovieView.OutsideExitCode(failed: false, processExitCode: 1), Is.EqualTo(1));
            Assert.That(MovieView.OutsideExitCode(failed: false, processExitCode: 2), Is.EqualTo(2));
            Assert.That(MovieView.OutsideExitCode(failed: true, processExitCode: 2), Is.EqualTo(2),
                "explicit non-zero Environment.ExitCode takes precedence over the generic 1 verdict fallback");
        }

        [Test]
        public void ShouldQuitAtOnceHandlesInactiveViewAndQuitUnderWay()
        {
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: false, settleLeft: 0, canWait: true, quitUnderWay: false), Is.True);
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: true, settleLeft: 0, canWait: true, quitUnderWay: false), Is.False);
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: false, settleLeft: 0.1, canWait: true, quitUnderWay: false), Is.False);
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: false, settleLeft: 0, canWait: true, quitUnderWay: true), Is.False,
                "a quit already under way is joined so its settle and exit code are preserved");
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: true, settleLeft: 0.2, canWait: false, quitUnderWay: false), Is.True,
                "an inactive MovieView cannot run QuitOverMovie and must quit directly");
            Assert.That(MovieView.ShouldQuitAtOnce(decoderBusy: false, settleLeft: 0, canWait: false, quitUnderWay: true), Is.True);
        }

        [Test]
        public void ResolveQuitCodePreservesNonZeroWhileUnderWay()
        {
            Assert.That(MovieView.ResolveQuitCode(current: 1, requested: 0, underWay: true), Is.EqualTo(1),
                "an inactive-view fallback while a non-zero quit is under way must not drop the non-zero exit code");
            Assert.That(MovieView.ResolveQuitCode(current: 1, requested: 2, underWay: true), Is.EqualTo(2));
            Assert.That(MovieView.ResolveQuitCode(current: 0, requested: 1, underWay: true), Is.EqualTo(1));
            Assert.That(MovieView.ResolveQuitCode(current: 1, requested: 0, underWay: false), Is.EqualTo(0),
                "when no quit is under way, a fresh 0 ask is not overridden by a prior _quitCode");
            Assert.That(MovieView.ResolveQuitCode(current: 0, requested: 0, underWay: false), Is.EqualTo(0));
        }

        [Test]
        public void StripCommentsAndStringsIgnoresNonCodeMentionsAndFindsRealCalls()
        {
            const string sample = @"
// Application.Quit(1);
/* UnityEngine.Application.Quit(1); */
#region Player's quit
#warning don't call Application.Quit(1)
string a = ""Application.Quit(1)"";
string b = @""Application.Quit(1) """"still string"""" "";
string c = $""{(ok ? ""Application.Quit(1)"" : ""ok"")} Application.Quit(1)"";
string d = $@""{(ok ? ""Application.Quit(1)"" : ""ok"")} """"Application.Quit(1)"""""";
Application.Quit(1);
UnityEngine.Application.Quit(2);
global::UnityEngine.Application.Quit(3);
@Application.@Quit(4);
#endregion
";
            string code = StripCommentsAndStrings(sample);
            Assert.That(CountRawApplicationQuits(code), Is.EqualTo(4));
        }

        [Test]
        public void StripCommentsAndStringsHandlesRawStringsAndUsingAliases()
        {
            // Raw string literal (C# 11+) containing unbalanced inner quotes must not hide calls after it.
            string rawStringSample =
                "string r = \"\"\"\n\"Application.Quit(1)\"\n\"\"\"\n"
                + "string r2 = $\"\"\"\n\"Application.Quit(1)\" {(ok ? \"Application.Quit(1)\" : \"ok\")}\n\"\"\"\n"
                + "Application.Quit(1);\n";
            Assert.That(CountRawApplicationQuits(StripCommentsAndStrings(rawStringSample)), Is.EqualTo(1));

            const string aliasSample = @"
using App = UnityEngine.Application;
using Env = System.Environment;
class C {
    void F() { App.Quit(1); Env.Exit(2); }
}
";
            string aliasCode = StripCommentsAndStrings(aliasSample);
            Assert.That(CountRawApplicationQuits(aliasCode), Is.EqualTo(1));
            Assert.That(CountRawEnvironmentExits(aliasCode), Is.EqualTo(1));

            const string staticSample = @"
using static UnityEngine.Application;
using static System.Environment;
class C { void F() { Quit(1); Exit(2); } }
";
            string staticCode = StripCommentsAndStrings(staticSample);
            Assert.That(CountRawApplicationQuits(staticCode), Is.GreaterThanOrEqualTo(1));
            Assert.That(CountRawEnvironmentExits(staticCode), Is.GreaterThanOrEqualTo(1));
        }

        /// <summary>What <paramref name="count"/> finds in a file's code. Every call, alias and using it counts names
        /// <paramref name="type"/>, and a file without the word (most of them) is not stripped.</summary>
        private static int CountIn(string file, string type, Func<string, int> count)
        {
            string source = File.ReadAllText(file);
            return source.IndexOf(type, StringComparison.Ordinal) < 0 ? 0 : count(StripCommentsAndStrings(source));
        }

        private static int CountRawApplicationQuits(string strippedCode)
            => CountRawCalls(strippedCode, RawApplicationQuit, ApplicationAlias, ApplicationUsingStatic, "Application", "Quit");

        private static int CountRawEnvironmentExits(string strippedCode)
            => CountRawCalls(strippedCode, RawEnvironmentExit, EnvironmentAlias, EnvironmentUsingStatic, "Environment", "Exit");

        private static int CountRawCalls(string strippedCode, Regex direct, Regex aliasDecl, Regex usingStatic, string ownType, string methodName)
        {
            int count = direct.Matches(strippedCode).Count + usingStatic.Matches(strippedCode).Count;
            var aliases = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in aliasDecl.Matches(strippedCode))
            {
                string alias = m.Groups[1].Value;
                if (alias != ownType && aliases.Add(alias))
                    count += Regex.Matches(strippedCode, $@"@?\b{Regex.Escape(alias)}\s*\.\s*@?{methodName}\s*\(").Count;
            }
            return count;
        }

        private static string StripCommentsAndStrings(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0;
            Scan(src, ref i, sb, stopAtBrace: false);
            return sb.ToString();
        }

        private static void Scan(string src, ref int i, StringBuilder sb, bool stopAtBrace)
        {
            int n = src.Length;
            int braceDepth = 0;
            bool lineStart = !stopAtBrace;
            while (i < n)
            {
                char c = src[i];
                if (stopAtBrace)
                {
                    if (c == '{') { braceDepth++; sb.Append(c); i++; continue; }
                    if (c == '}')
                    {
                        if (braceDepth == 0) return;
                        braceDepth--;
                        sb.Append(c);
                        i++;
                        continue;
                    }
                }
                // Preprocessor directive line (#if, #region, #warning, #error, #pragma, ...):
                // skip the directive line itself so apostrophes/quotes in #region/#warning text cannot desync scanning;
                // code lines inside #if/#else blocks are still scanned normally.
                if (lineStart && !stopAtBrace && c == '#')
                {
                    int nl = src.IndexOf('\n', i + 1);
                    i = nl < 0 ? n : nl;
                    continue;
                }
                // Line comment
                if (c == '/' && i + 1 < n && src[i + 1] == '/')
                {
                    int nl = src.IndexOf('\n', i + 2);
                    i = nl < 0 ? n : nl;
                    continue;
                }
                // Block comment
                if (c == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    int end = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    sb.Append(' ');
                    i = end < 0 ? n : end + 2;
                    continue;
                }
                // Raw string literal (C# 11+): """...""" or $+"""..."""
                if (TryScanRawString(src, ref i, sb))
                {
                    lineStart = false;
                    continue;
                }
                // Interpolated verbatim string: $@"..." or @$"..."
                if ((c == '$' && i + 2 < n && src[i + 1] == '@' && src[i + 2] == '"')
                    || (c == '@' && i + 2 < n && src[i + 1] == '$' && src[i + 2] == '"'))
                {
                    i += 3;
                    ScanInterpolatedString(src, ref i, sb, verbatim: true);
                    lineStart = false;
                    continue;
                }
                // Verbatim string: @"..."
                if (c == '@' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"')
                        {
                            if (i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    sb.Append(' ');
                    lineStart = false;
                    continue;
                }
                // Interpolated string: $"..."
                if (c == '$' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    ScanInterpolatedString(src, ref i, sb, verbatim: false);
                    lineStart = false;
                    continue;
                }
                // Regular string: "..."
                if (c == '"')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '"') { i++; break; }
                        i++;
                    }
                    sb.Append(' ');
                    lineStart = false;
                    continue;
                }
                // Char literal: '...'
                if (c == '\'')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '\'') { i++; break; }
                        i++;
                    }
                    sb.Append(' ');
                    lineStart = false;
                    continue;
                }
                if (c == '\n') lineStart = !stopAtBrace;
                else if (c != ' ' && c != '\t' && c != '\r') lineStart = false;
                sb.Append(c);
                i++;
            }
        }

        private static bool TryScanRawString(string src, ref int i, StringBuilder sb)
        {
            int n = src.Length;
            int p = i;
            int dollars = 0;
            while (p < n && src[p] == '$') { dollars++; p++; }
            int quotes = 0;
            while (p < n && src[p] == '"') { quotes++; p++; }
            if (quotes < 3) return false;

            i = p;
            sb.Append(' ');
            while (i < n)
            {
                if (src[i] == '"')
                {
                    int run = 0;
                    while (i + run < n && src[i + run] == '"') run++;
                    i += run;
                    if (run >= quotes) break;
                    continue;
                }
                if (dollars > 0 && src[i] == '{')
                {
                    int run = 0;
                    while (i + run < n && src[i + run] == '{') run++;
                    i += run;
                    if (run >= dollars)
                    {
                        sb.Append(' ');
                        Scan(src, ref i, sb, stopAtBrace: true);
                        int close = 0;
                        while (i < n && src[i] == '}' && close < dollars) { i++; close++; }
                        sb.Append(' ');
                    }
                    continue;
                }
                i++;
            }
            sb.Append(' ');
            return true;
        }

        private static void ScanInterpolatedString(string src, ref int i, StringBuilder sb, bool verbatim)
        {
            int n = src.Length;
            sb.Append(' ');
            while (i < n)
            {
                char c = src[i];
                if (!verbatim && c == '\\') { i += 2; continue; }
                if (c == '"')
                {
                    if (verbatim && i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                    i++;
                    break;
                }
                if (c == '{')
                {
                    if (i + 1 < n && src[i + 1] == '{') { i += 2; continue; }
                    i++;
                    sb.Append(' ');
                    Scan(src, ref i, sb, stopAtBrace: true);
                    if (i < n && src[i] == '}') i++;
                    sb.Append(' ');
                    continue;
                }
                if (c == '}' && i + 1 < n && src[i + 1] == '}') { i += 2; continue; }
                i++;
            }
        }
    }
}
