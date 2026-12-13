// FFXU (lane B313, selftest-retaps): unit tests for the shared idle re-tap guard and a source rule
// that fails when any self-test adds a raw timed re-tap skipping IsScanTapBusy / SelfTestInput.TapIfIdle.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class SelfTestRetapGuardTests
    {
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;

        private static readonly Regex RawTapUpdatesCall = new(@"\.\s*TapUpdates\s*\(", RegexOptions.Compiled);
        private static readonly Regex WallTimerCheck = new(
            @"(?:\bnow\s*(?:>=|<=|>|<|-)|\bt\s*>=|\bTime\s*\.\s*realtimeSinceStartupAsDouble\b)",
            RegexOptions.Compiled);
        private static readonly Regex UpdatePaceGuard = new(
            @"(?:\.Update\s*(?:-|>=|<=|>|<)|\bWaitUpdates\s*\(|\bTapGapUpdates\b|\bIsScanTapBusy\s*\()",
            RegexOptions.Compiled);
        private static readonly Regex TimeoutGuardLine = new(
            @"\bFinish\s*\(\s*false\b|\b(?:deadline|StallSeconds|timeout|DialogueMaxSeconds)\b",
            RegexOptions.Compiled);
        private static readonly Regex WallSleepCall = new(
            @"\b(?:WaitSeconds|WaitForSeconds|Seconds|Wait)\s*\(",
            RegexOptions.Compiled);
        private static readonly Regex LoopHeader = new(@"^\s*(?:for|while)\s*\(", RegexOptions.Compiled);
        private static readonly Regex TapUntilHeader = new(@"\bIEnumerator\s+TapUntil\s*\(", RegexOptions.Compiled);
        private static readonly Regex CaseHeader = new(@"^\s*case\b[^:]*:", RegexOptions.Compiled);
        private static readonly Regex ReturnGuard = new(@"(?<!\byield\s+)\breturn\b", RegexOptions.Compiled);
        private static readonly Regex BracedHeader = new(
            @"^\s*(?:if|else\s+if|for|while|foreach|do|switch|try|catch|finally|public|private|internal|protected)\b",
            RegexOptions.Compiled);

        // Deliberate raw TapUpdates calls that intentionally queue a second press without waiting for idle.
        private static readonly Dictionary<string, (int MaxFlagged, string Reason)> RawTimedAllowList =
            new(StringComparer.Ordinal)
            {
                ["SelfTests/MsgSkipTest.cs"] = (0, "DoublePressState (lines 287/296) paces via GameInput.PressesSent, not wall time"),
            };

        [Test]
        public void TapIfIdleQueuesWhenIdleAndSkipsWhileQueuedHeldOrReleasing()
        {
            var input = new GameInput();
            Assert.That(input.IsScanTapBusy(TriangleScan, 10.0), Is.False, "fresh scan starts idle");

            // Idle scan accepts the first tap and immediately becomes busy (queued).
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.0), Is.True, "idle scan must be tapped");
            Assert.That(input.IsScanTapBusy(TriangleScan, 10.0), Is.True, "queued tap marks scan busy");
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.01), Is.False, "already queued scan must not be re-tapped");

            // Frame 0 (update 100): tap is popped and held for 2 game updates (until 102).
            Assert.That(input.StepPacedTap(TriangleScan, 100, 10.05, focused: true, paused: false), Is.True);
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.10), Is.False, "held scan must not be re-tapped");

            // Slow-box hitch: 1.6 s of wall time elapses (> 1.5 s re-tap timer) while update is stuck at 100.
            // A raw timed re-tap would queue a second Triangle press here; TapIfIdle must refuse it.
            Assert.That(input.StepPacedTap(TriangleScan, 100, 11.65, focused: true, paused: false), Is.True);
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 11.65), Is.False,
                "slow-box hitch past re-tap timer must not queue a second tap while first tap is held");

            // Update 102: hold expires and enters the 2-update release gap (until 104). Still busy.
            Assert.That(input.StepPacedTap(TriangleScan, 102, 11.70, focused: true, paused: false), Is.False);
            Assert.That(input.IsScanTapBusy(TriangleScan, 11.70), Is.True, "release gap keeps scan busy");
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 11.70), Is.False, "scan in release gap must not be re-tapped");

            // Update 104: release gap finishes, scan is idle, and NO second press fires on subsequent updates.
            Assert.That(input.StepPacedTap(TriangleScan, 104, 11.75, focused: true, paused: false), Is.False);
            Assert.That(input.IsScanTapBusy(TriangleScan, 11.75), Is.False, "scan is idle after release gap");
            for (long u = 105; u <= 108; u++)
                Assert.That(input.StepPacedTap(TriangleScan, u, 11.75 + (u - 104) * 0.03, focused: true, paused: false), Is.False,
                    $"no stray second press may fire at update {u}");

            // Once idle again, TapIfIdle queues a fresh tap that plays cleanly.
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 12.0), Is.True, "idle scan accepts next tap");
            Assert.That(input.StepPacedTap(TriangleScan, 109, 12.02, focused: true, paused: false), Is.True);
        }

        [Test]
        public void TapIfIdleRespectsWallTimedTapAndKeepsOtherScansIndependent()
        {
            var input = new GameInput();
            input.Tap(TriangleScan, 10.5);

            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.2), Is.False,
                "active wall-timed tap blocks TapIfIdle on the same scan");
            Assert.That(SelfTestInput.TapIfIdle(input, ConfirmScan, 2, 10.2), Is.True,
                "busy Triangle scan must not block Confirm scan");
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.6), Is.True,
                "expired wall-timed tap allows TapIfIdle again");
        }

        [Test]
        public void TapIfIdleRejectsInvalidScans()
        {
            var input = new GameInput();
            Assert.That(SelfTestInput.TapIfIdle(input, -1, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 0, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 1, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 256, 2, 10.0), Is.False);
        }

        [Test]
        public void ScanTapRetryTryTapSkipsWhileBusyAcrossSlowBoxHitchAndRetriesOnceIdle()
        {
            var input = new GameInput();
            var retry = new SelfTestInput.ScanTapRetry();

            // First call fires immediately and queues 1 press (3 updates hold).
            Assert.That(retry.TryTap(input, 1, TriangleScan, 100, 10.0, holdUpdates: 3), Is.True);
            Assert.That(input.StepPacedTap(TriangleScan, 100, 10.02, focused: true, paused: false), Is.True);

            // Slow-box hitch: 0.80 s passes (> PausedRetrySeconds = 0.6 s) while update stays 100 (not paused).
            // Without the IsScanTapBusy guard, ScanTapRetry's deltaUpdates==0 branch would queue a second press!
            Assert.That(input.StepPacedTap(TriangleScan, 100, 10.80, focused: true, paused: false), Is.True);
            Assert.That(retry.TryTap(input, 1, TriangleScan, 100, 10.80, holdUpdates: 3), Is.False,
                "ScanTapRetry.TryTap must not double-queue during a slow-box hitch");

            // Update 103 releases into the 2-update gap (until 105). Still busy -> no re-tap.
            Assert.That(input.StepPacedTap(TriangleScan, 103, 10.85, focused: true, paused: false), Is.False);
            Assert.That(retry.TryTap(input, 1, TriangleScan, 104, 10.90, holdUpdates: 3), Is.False,
                "ScanTapRetry.TryTap must wait for release gap to finish");

            // Update 105 finishes release gap -> no second press fires from the earlier hitch.
            Assert.That(input.StepPacedTap(TriangleScan, 105, 10.95, focused: true, paused: false), Is.False);
            Assert.That(input.StepPacedTap(TriangleScan, 106, 11.00, focused: true, paused: false), Is.False);

            // Once idle AND retry window (12 updates + 0.35 s) is satisfied, TryTap fires the retry cleanly.
            Assert.That(retry.TryTap(input, 1, TriangleScan, 112, 11.20, holdUpdates: 3), Is.True);
            Assert.That(input.StepPacedTap(TriangleScan, 112, 11.22, focused: true, paused: false), Is.True);
        }

        [Test]
        public void ScanTapRetryTryTapStillRetriesWhilePausedAfterTapExpires()
        {
            var input = new GameInput();
            var retry = new SelfTestInput.ScanTapRetry();

            Assert.That(retry.TryTap(input, 18, 0x30, 200, 20.0, holdUpdates: 3), Is.True);
            Assert.That(input.StepPacedTap(0x30, 200, 20.02, focused: true, paused: true), Is.True);
            // Paused hold expires after HoldCapBase (0.25 s) -> release gap expires after UpCap (0.10 s).
            Assert.That(input.StepPacedTap(0x30, 200, 20.30, focused: true, paused: true), Is.False);
            Assert.That(input.StepPacedTap(0x30, 200, 20.42, focused: true, paused: true), Is.False);
            Assert.That(input.IsScanTapBusy(0x30, 20.42), Is.False);
            // At 20.65 (> PausedRetrySeconds 0.6 s), the tap is idle and paused retry still fires.
            Assert.That(retry.TryTap(input, 18, 0x30, 200, 20.65, holdUpdates: 3), Is.True);
        }

        [Test]
        public void RawTimedRetapDetectorCatchesUnguardedPatternsAndAllowsGuardedCalls()
        {
            const string badWallTimer = @"
                void Tick(GameHost host, double now) {
                    if (now - lastTriangle > 1.5) { host.TapUpdates(TriangleScan); lastTriangle = now; }
                }";
            Assert.That(FindUnguardedTimedRetaps(badWallTimer), Has.Count.EqualTo(1), "inline wall-timer re-tap");

            const string badNextTap = @"
                void Tick(GameHost host, double now) {
                    if (now >= nextTap)
                    {
                        host.TapUpdates(ConfirmScan, 2);
                        nextTap = now + 0.35;
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badNextTap), Has.Count.EqualTo(1), "multi-line wall-timer re-tap");

            const string badSleepLoop = @"
                IEnumerator Open(GameHost host) {
                    for (int i = 0; i < 4; i++)
                    {
                        host.TapUpdates(TriangleScan, 2);
                        yield return WaitSeconds(0.6);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badSleepLoop), Has.Count.EqualTo(1), "wall-sleep retry loop");

            const string badTapUntil = @"
                private IEnumerator TapUntil(GameHost host, int scan) {
                    while (!done())
                    {
                        host.TapUpdates(scan);
                        yield return WaitUpdates(host, 8);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badTapUntil), Has.Count.EqualTo(1), "unguarded TapUntil helper");

            const string goodTapIfIdle = @"
                void Tick(GameHost host, double now) {
                    if (now - lastTriangle > 1.5 && SelfTestInput.TapIfIdle(host, TriangleScan)) lastTriangle = now;
                }";
            Assert.That(FindUnguardedTimedRetaps(goodTapIfIdle), Is.Empty, "SelfTestInput.TapIfIdle is guarded");

            const string goodExplicitBusy = @"
                void Tick(GameHost host, double now) {
                    if (now - lastTriangle > 1.5 && !host.IsScanTapBusy(TriangleScan)) { host.TapUpdates(TriangleScan); lastTriangle = now; }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodExplicitBusy), Is.Empty, "explicit IsScanTapBusy is guarded");

            const string goodUpdatePaced = @"
                void Tick(GameHost host, Snapshot s, double now) {
                    if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
                    host.TapUpdates(Confirm, 1);
                }";
            Assert.That(FindUnguardedTimedRetaps(goodUpdatePaced), Is.Empty, "update-paced tap is safe");

            const string goodOneShot = @"
                IEnumerator Open(GameHost host) {
                    host.TapUpdates(TriangleScan);
                    yield return WaitUntil(() => open, ""open"");
                }";
            Assert.That(FindUnguardedTimedRetaps(goodOneShot), Is.Empty, "one-shot tap before WaitUntil is safe");
        }

        [Test]
        public void EveryTimedRetapInSelfTestsUsesSharedIdleGuard()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            string selfTestsDir = Path.Combine(runtimeRoot, "SelfTests");
            Assert.That(Directory.Exists(selfTestsDir), Is.True, selfTestsDir);

            var filesToScan = new List<string>(Directory.GetFiles(selfTestsDir, "*.cs", SearchOption.AllDirectories));
            string cloisterManual = Path.Combine(runtimeRoot, "UI", "Cloister", "CloisterManualSelfTest.cs");
            if (File.Exists(cloisterManual)) filesToScan.Add(cloisterManual);

            var violations = new List<string>();
            int scanned = 0;

            foreach (string file in filesToScan)
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                if (rel == "SelfTests/SelfTestInput.cs") continue;
                scanned++;

                var hits = FindUnguardedTimedRetaps(File.ReadAllText(file));
                int allowed = RawTimedAllowList.TryGetValue(rel, out var rule) ? rule.MaxFlagged : 0;
                if (hits.Count > allowed)
                {
                    foreach (var hit in hits)
                        violations.Add($"{rel}:{hit.Line} ({hit.Reason}): {hit.Code}");
                }
            }

            Assert.That(scanned, Is.GreaterThanOrEqualTo(40), "expected all SelfTests/*.cs files to be scanned");
            Assert.That(violations, Is.Empty,
                "Raw timed/looped TapUpdates re-tap(s) without IsScanTapBusy — use SelfTestInput.TapIfIdle(host, scan) "
                + "or SelfTestInput.ScanTapRetry.TryTap instead:\n  " + string.Join("\n  ", violations));
        }

        private readonly struct RetapHit
        {
            public readonly int Line;
            public readonly string Reason;
            public readonly string Code;
            public RetapHit(int line, string reason, string code) { Line = line; Reason = reason; Code = code; }
        }

        private readonly struct Block
        {
            public readonly int HeaderLine;
            public readonly int OpenLine;
            public readonly int CloseLine;
            public readonly string Header;
            public Block(int headerLine, int openLine, int closeLine, string header)
            {
                HeaderLine = headerLine; OpenLine = openLine; CloseLine = closeLine; Header = header;
            }
        }

        private static List<Block> ParseBlocks(string[] lines)
        {
            var blocks = new List<Block>();
            var stack = new Stack<(int HeaderLine, int OpenLine, string Header)>();
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                for (int c = 0; c < l.Length; c++)
                {
                    if (l[c] == '{')
                    {
                        // Walk back up to 3 lines to capture multi-line if/for/while/method headers.
                        int hdrLine = i;
                        string trimmed = l.Substring(0, c).Trim();
                        if (trimmed.Length == 0)
                        {
                            for (int back = i - 1; back >= Math.Max(0, i - 4); back--)
                            {
                                string prev = lines[back].Trim();
                                if (prev.Length == 0) continue;
                                hdrLine = back;
                                if (BracedHeader.IsMatch(prev) || prev.EndsWith("}", StringComparison.Ordinal)
                                    || prev.EndsWith(";", StringComparison.Ordinal))
                                    break;
                            }
                        }
                        var sb = new StringBuilder();
                        for (int h = hdrLine; h <= i; h++)
                        {
                            if (sb.Length > 0) sb.Append(' ');
                            sb.Append(lines[h].Trim());
                        }
                        stack.Push((hdrLine, i, sb.ToString()));
                    }
                    else if (l[c] == '}' && stack.Count > 0)
                    {
                        var open = stack.Pop();
                        blocks.Add(new Block(open.HeaderLine, open.OpenLine, i, open.Header));
                    }
                }
            }
            return blocks;
        }

        private static List<RetapHit> FindUnguardedTimedRetaps(string source)
        {
            string stripped = StripCommentsAndStringsPreservingLines(source);
            string[] lines = stripped.Split('\n');
            var blocks = ParseBlocks(lines);
            var hits = new List<RetapHit>();

            for (int i = 0; i < lines.Length; i++)
            {
                if (!RawTapUpdatesCall.IsMatch(lines[i])) continue;
                // Expression-bodied helper method (e.g. `private static void Tap(...) => host.TapUpdates(...)`).
                if (lines[i].Contains("=>") && BracedHeader.IsMatch(lines[i])) continue;

                // Gather blocks whose body strictly encloses line i, ordered innermost -> outermost.
                var enclosing = new List<Block>();
                for (int b = 0; b < blocks.Count; b++)
                {
                    var blk = blocks[b];
                    if (blk.OpenLine <= i && i <= blk.CloseLine)
                        enclosing.Add(blk);
                }
                enclosing.Sort((a, b) => (a.CloseLine - a.OpenLine).CompareTo(b.CloseLine - b.OpenLine));

                bool hasWallTimer = WallTimerCheck.IsMatch(lines[i]) && !TimeoutGuardLine.IsMatch(lines[i]);
                bool hasUpdatePace = UpdatePaceGuard.IsMatch(lines[i])
                    || (i + 1 < lines.Length && UpdatePaceGuard.IsMatch(lines[i + 1]));
                bool inTapUntil = false;
                bool inSleepLoop = false;

                // Immediate single-line prefix (`if (now >= nextTap)\n    host.TapUpdates(...)`).
                if (i > 0 && !lines[i - 1].TrimEnd().EndsWith(";", StringComparison.Ordinal)
                    && !lines[i - 1].TrimEnd().EndsWith("}", StringComparison.Ordinal)
                    && !lines[i - 1].TrimEnd().EndsWith("{", StringComparison.Ordinal))
                {
                    string prev = lines[i - 1];
                    if (UpdatePaceGuard.IsMatch(prev)) hasUpdatePace = true;
                    if (!TimeoutGuardLine.IsMatch(prev) && WallTimerCheck.IsMatch(prev)) hasWallTimer = true;
                }

                // Walk enclosing blocks innermost -> outermost, stopping at the enclosing method.
                for (int e = 0; e < enclosing.Count; e++)
                {
                    var blk = enclosing[e];
                    if (TapUntilHeader.IsMatch(blk.Header))
                    {
                        inTapUntil = true;
                        break;
                    }
                    if (UpdatePaceGuard.IsMatch(blk.Header)) hasUpdatePace = true;
                    if (!TimeoutGuardLine.IsMatch(blk.Header) && WallTimerCheck.IsMatch(blk.Header))
                        hasWallTimer = true;

                    // Check same-block top-level early-return guards (`if (now < _nextTap) return;`) and enclosing
                    // switch `case ... when ...:` headers inside this block before line i. Inside a `switch` block,
                    // start at the most recent top-level `case` label so earlier cases do not bleed into later ones.
                    int scanStart = blk.OpenLine + 1;
                    if (Regex.IsMatch(blk.Header, @"^\s*switch\b"))
                    {
                        int sdepth = 0;
                        for (int k = blk.OpenLine + 1; k < i; k++)
                        {
                            string l = lines[k];
                            if (sdepth == 0 && CaseHeader.IsMatch(l)) scanStart = k;
                            for (int c = 0; c < l.Length; c++)
                            {
                                if (l[c] == '{') sdepth++;
                                else if (l[c] == '}') sdepth--;
                            }
                        }
                    }
                    int depth = 0;
                    for (int k = scanStart; k < i; k++)
                    {
                        string l = lines[k];
                        if (depth == 0)
                        {
                            if (ReturnGuard.IsMatch(l) || CaseHeader.IsMatch(l))
                            {
                                if (UpdatePaceGuard.IsMatch(l)) hasUpdatePace = true;
                                if (!TimeoutGuardLine.IsMatch(l) && WallTimerCheck.IsMatch(l))
                                    hasWallTimer = true;
                            }
                        }
                        for (int c = 0; c < l.Length; c++)
                        {
                            if (l[c] == '{') depth++;
                            else if (l[c] == '}') depth--;
                        }
                    }

                    // If this enclosing block is a loop, check if its body sleeps on wall time.
                    if (LoopHeader.IsMatch(blk.Header))
                    {
                        int ldepth = 0;
                        for (int k = blk.OpenLine + 1; k < blk.CloseLine; k++)
                        {
                            string fl = lines[k];
                            if (ldepth == 0)
                            {
                                if (UpdatePaceGuard.IsMatch(fl)) hasUpdatePace = true;
                                if (WallSleepCall.IsMatch(fl)) inSleepLoop = true;
                            }
                            for (int c = 0; c < fl.Length; c++)
                            {
                                if (fl[c] == '{') ldepth++;
                                else if (fl[c] == '}') ldepth--;
                            }
                        }
                    }

                    // Stop once we reach the enclosing method (a member header with `(` that isn't a control statement).
                    if (Regex.IsMatch(blk.Header, @"^\s*(?:public|private|internal|protected)\b")
                        && blk.Header.Contains("("))
                        break;
                }

                if (inTapUntil && !lines[i].Contains("IsScanTapBusy"))
                {
                    hits.Add(new RetapHit(i + 1, "raw TapUpdates inside TapUntil", lines[i].Trim()));
                }
                else if (inSleepLoop && !hasUpdatePace)
                {
                    hits.Add(new RetapHit(i + 1, "raw TapUpdates in wall-sleep retry loop", lines[i].Trim()));
                }
                else if (hasWallTimer && !hasUpdatePace)
                {
                    hits.Add(new RetapHit(i + 1, "raw TapUpdates under wall-clock timer", lines[i].Trim()));
                }
            }

            return hits;
        }

        /// <summary>Strips comments and string/char literals while preserving newline count so reported line numbers are exact.</summary>
        private static string StripCommentsAndStringsPreservingLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0, n = src.Length;
            while (i < n)
            {
                char c = src[i];
                if (c == '/' && i + 1 < n && src[i + 1] == '/')
                {
                    i += 2;
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/'))
                    {
                        if (src[i] == '\n') sb.Append('\n');
                        i++;
                    }
                    i = Math.Min(n, i + 2);
                    sb.Append(' ');
                    continue;
                }
                if ((c == '$' && i + 2 < n && src[i + 1] == '@' && src[i + 2] == '"')
                    || (c == '@' && i + 2 < n && src[i + 1] == '$' && src[i + 2] == '"'))
                {
                    i += 3;
                    SkipString(src, ref i, sb, verbatim: true);
                    continue;
                }
                if (c == '@' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    SkipString(src, ref i, sb, verbatim: true);
                    continue;
                }
                if (c == '$' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    SkipString(src, ref i, sb, verbatim: false);
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    SkipString(src, ref i, sb, verbatim: false);
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '\'') { i++; break; }
                        if (src[i] == '\n') sb.Append('\n');
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static void SkipString(string src, ref int i, StringBuilder sb, bool verbatim)
        {
            int n = src.Length;
            sb.Append(' ');
            while (i < n)
            {
                char c = src[i];
                if (c == '\n') { sb.Append('\n'); i++; continue; }
                if (!verbatim && c == '\\') { i += 2; continue; }
                if (c == '"')
                {
                    if (verbatim && i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                    i++;
                    break;
                }
                i++;
            }
        }
    }
}
