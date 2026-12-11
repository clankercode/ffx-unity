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
            @"(?:\bUnityEngine\s*\.\s*)?\bApplication\s*\.\s*Quit\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex RawEnvironmentExit = new(
            @"(?:\bSystem\s*\.\s*)?\bEnvironment\s*\.\s*Exit\s*\(",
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
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                int matches = RawApplicationQuit.Matches(code).Count;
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
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                int matches = RawEnvironmentExit.Matches(code).Count;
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
        public void StripCommentsAndStringsIgnoresNonCodeMentionsAndFindsRealCalls()
        {
            const string sample = @"
// Application.Quit(1);
/* UnityEngine.Application.Quit(1); */
string a = ""Application.Quit(1)"";
string b = @""Application.Quit(1) """"still string"""" "";
string c = $""{(ok ? ""Application.Quit(1)"" : ""ok"")} Application.Quit(1)"";
string d = $@""{(ok ? ""Application.Quit(1)"" : ""ok"")} """"Application.Quit(1)"""""";
Application.Quit(1);
UnityEngine.Application.Quit(2);
";
            string code = StripCommentsAndStrings(sample);
            Assert.That(RawApplicationQuit.Matches(code).Count, Is.EqualTo(2));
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
                // Interpolated verbatim string: $@"..." or @$"..."
                if ((c == '$' && i + 2 < n && src[i + 1] == '@' && src[i + 2] == '"')
                    || (c == '@' && i + 2 < n && src[i + 1] == '$' && src[i + 2] == '"'))
                {
                    i += 3;
                    ScanInterpolatedString(src, ref i, sb, verbatim: true);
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
                    continue;
                }
                // Interpolated string: $"..."
                if (c == '$' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    ScanInterpolatedString(src, ref i, sb, verbatim: false);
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
                    continue;
                }
                sb.Append(c);
                i++;
            }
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
