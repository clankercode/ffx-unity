// FFXU (lane B313, selftest-retaps): unit tests for the shared idle re-tap guard and a source rule
// that fails when any self-test adds a raw timed re-tap skipping IsScanTapBusy / SelfTestInput.TapIfIdle.
// The rule reads the text of Runtime/SelfTests/*.cs and of CloisterManualSelfTest.cs. A raw `.TapUpdates(` call
// is a violation when it sits under a wall-clock timer, in a loop that waits on wall time, or in a loop that waits
// nothing between two taps, and nothing on its own path paces it by game updates (`WaitUpdates(...)`, an
// `x.Update - y` comparison, `TapGapUpdates`). A deliberate raw press (a test of pressing twice) is marked with a
// `// deliberate-retap: <why>` comment on its line or the line above; the scan test fails when a marker is not on a
// raw tap. The rule reads call sites only: a helper, lambda or local function that wraps TapUpdates keeps the call
// from it.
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

        /// <summary>
        /// The comment that marks a deliberate raw press, on its line or the line above it; the scan test checks that
        /// each one sits on a raw tap.
        /// </summary>
        private const string DeliberateRetap = "deliberate-retap:";

        /// <summary>
        /// At most this many deliberate raw presses among the scanned self-tests: the marker is for a test of pressing
        /// twice, not a way around the rule.
        /// </summary>
        private const int MaxDeliberateRetaps = 5; // +1 B502: AeonKoSelfTest's body mode clears stuck battle dialogue with Confirm (3 marked there, MsgSkipTest 2)

        private static readonly Regex RawTapUpdatesCall = new(@"\.\s*TapUpdates\s*\(", RegexOptions.Compiled);
        // A wall-clock comparison (`now >= x`, `now - x > y`, the same with `t` or `elapsed`) or a Unity wall clock.
        private static readonly Regex WallTimerCheck = new(
            @"(?:\b(?:now|t)\s*(?:>=|<=|>|<|-)|\belapsed\s*(?:>=|>)"
            + @"|\bTime\s*\.\s*(?:realtimeSinceStartup\w*|unscaledTime\w*|timeAsDouble|time)\b)",
            RegexOptions.Compiled);
        private static readonly Regex UpdatePaceGuard = new(
            @"(?:\.Update\s*(?:-|>=|<=|>|<)|\bWaitUpdates\s*\(|\bTapGapUpdates\b|\bIsScanTapBusy\s*\()",
            RegexOptions.Compiled);
        private static readonly Regex TimeoutGuardLine = new(
            @"\bFinish\s*\(\s*false\b|\b(?:deadline|StallSeconds|timeout|DialogueMaxSeconds)\b",
            RegexOptions.Compiled);
        // A wait on wall time: WaitSeconds, WaitForSeconds (the realtime one too), a test's own `Seconds(...)` or
        // `Wait(...)`.
        private static readonly Regex WallSleepCall = new(
            @"\b(?:WaitSeconds|WaitForSeconds\w*|Seconds|Wait)\s*\(", RegexOptions.Compiled);
        // Any wait but a single frame (`yield return null` is one frame, shorter than a press held for two game
        // updates).
        private static readonly Regex AnyWaitCall = new(
            @"\byield\s+return\s+(?!null\b)|\b(?:Wait\w*|Seconds)\s*\(", RegexOptions.Compiled);
        private static readonly Regex LoopHeader = new(
            @"^\s*(?:(?:for|foreach|while)\s*\(|do\b)", RegexOptions.Compiled);
        private static readonly Regex TapUntilHeader = new(@"\bIEnumerator\s+TapUntil\s*\(", RegexOptions.Compiled);
        private static readonly Regex CaseHeader = new(@"^\s*case\b[^:]*:", RegexOptions.Compiled);
        private static readonly Regex ReturnGuard = new(@"(?<!\byield\s+)\breturn\b", RegexOptions.Compiled);
        private static readonly Regex BracedHeader = new(
            @"^\s*(?:if|else\s+if|for|while|foreach|do|switch|try|catch|finally|public|private|internal|protected)\b",
            RegexOptions.Compiled);
        // `continue` starts the next pass of the loop: the body after it never runs before the next tap.
        private static readonly Regex SkipRest = new(@"\bcontinue\b", RegexOptions.Compiled);
        // The next `case` of the switch the tap is in: another path.
        private static readonly Regex NewLabel = new(@"^\s*(?:case\b[^:]*:|default\s*:)", RegexOptions.Compiled);
        // A statement after the tap that leaves the loop for good (a `continue` does not: the next pass follows).
        private static readonly Regex LeavesLoop = new(
            @"^\s*(?:return|break|throw|goto|yield\s+break)\b", RegexOptions.Compiled);
        private static readonly Regex SwitchHeader = new(@"^\s*switch\b", RegexOptions.Compiled);
        private static readonly Regex MemberHeader = new(
            @"^\s*(?:public|private|internal|protected)\b", RegexOptions.Compiled);

        [Test]
        public void TapIfIdleQueuesWhenIdleAndSkipsWhileQueuedHeldOrReleasing()
        {
            using var input = new GameInput();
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
            using var input = new GameInput();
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
            using var input = new GameInput();
            Assert.That(SelfTestInput.TapIfIdle(input, -1, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 0, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 1, 2, 10.0), Is.False);
            Assert.That(SelfTestInput.TapIfIdle(input, 256, 2, 10.0), Is.False);
        }

        [Test]
        public void TapIfIdleSaysSoWhenThePressIsDropped()
        {
            // The planted-stall scan (--skip-plant-stall, lane B213): GameInput drops its presses, so none is queued,
            // and a caller that advances its retry clock only on a queued press must not hear that one went out. A
            // caller that read `true` here would wait on a press that never existed.
            using var input = new GameInput();
            int dropped = GameInput.DroppedTapScan;
            try
            {
                GameInput.DroppedTapScan = TriangleScan;
                Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.0), Is.False,
                    "a dropped press was not queued");
                Assert.That(input.IsScanTapBusy(TriangleScan, 10.0), Is.False,
                    "nothing is in flight for the dropped scan");
                Assert.That(SelfTestInput.TapIfIdle(input, ConfirmScan, 2, 10.0), Is.True,
                    "other scans are queued as before");
            }
            finally { GameInput.DroppedTapScan = dropped; }
            Assert.That(SelfTestInput.TapIfIdle(input, TriangleScan, 2, 10.0), Is.True,
                "with the plant off the taps go through again");
        }

        [Test]
        public void ScanTapRetryTryTapSkipsWhileBusyAcrossSlowBoxHitchAndRetriesOnceIdle()
        {
            using var input = new GameInput();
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
            using var input = new GameInput();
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

            // Other clocks are the same wall timer.
            const string badOtherClocks = @"
                void Tick(GameHost host) {
                    if (Time.timeAsDouble - _at > 0.5) host.TapUpdates(ConfirmScan);
                    if (elapsed > 0.4) host.TapUpdates(CancelScan);
                    if (t - last > 0.3) host.TapUpdates(TriangleScan);
                }";
            Assert.That(FindUnguardedTimedRetaps(badOtherClocks), Has.Count.EqualTo(3),
                "Time.timeAsDouble, elapsed and t all time a re-tap");

            const string badSleepLoop = @"
                IEnumerator Open(GameHost host) {
                    for (int i = 0; i < 4; i++)
                    {
                        host.TapUpdates(TriangleScan, 2);
                        yield return WaitSeconds(0.6);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badSleepLoop), Has.Count.EqualTo(1), "wall-sleep retry loop");

            const string badForeachSleepLoop = @"
                IEnumerator Close(GameHost host) {
                    foreach (var k in steps)
                    {
                        host.TapUpdates(CancelScan);
                        yield return WaitSeconds(0.35);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badForeachSleepLoop), Has.Count.EqualTo(1),
                "foreach wall-sleep retry loop");

            const string badDoWhileSleepLoop = @"
                IEnumerator Close(GameHost host) {
                    do
                    {
                        host.TapUpdates(TriangleScan, 2);
                        yield return new WaitForSeconds(0.6);
                    } while (!open);
                }";
            Assert.That(FindUnguardedTimedRetaps(badDoWhileSleepLoop), Has.Count.EqualTo(1),
                "do-while wall-sleep retry loop");

            const string badRealtimeSleepLoop = @"
                IEnumerator Open(GameHost host) {
                    while (!open)
                    {
                        host.TapUpdates(Confirm, 2);
                        yield return new WaitForSecondsRealtime(0.5);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badRealtimeSleepLoop), Has.Count.EqualTo(1),
                "WaitForSecondsRealtime is wall time too");

            const string badOneLineSleep = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        if (ready()) { host.TapUpdates(Confirm, 2); yield return WaitSeconds(0.4); }
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badOneLineSleep), Has.Count.EqualTo(1),
                "a sleep after the tap on its own line");

            // The sleep and the `continue` sit in a nested block: the loop's own WaitUpdates, further down, is skipped
            // by that continue and does not pace this tap.
            const string badNestedSleepLoop = @"
                IEnumerator Reopen(GameHost host) {
                    while (!_done)
                    {
                        var s = host.View.Current;
                        if (s == null || (s.Menus.MainMask & 2) == 0)
                        {
                            host.TapUpdates(TriangleScan);
                            yield return WaitSeconds(0.4);
                            continue;
                        }
                        if (s.Menus.MainCursor == row) break;
                        host.TapUpdates(DownScan);
                        yield return WaitUpdates(host, 6);
                    }
                }";
            var nested = FindUnguardedTimedRetaps(badNestedSleepLoop);
            Assert.That(nested, Has.Count.EqualTo(1), "a sleep and a continue in a nested block");
            Assert.That(nested[0].Line, Is.EqualTo(8),
                "the Triangle tap inside the nested block, not the update-paced Down");

            const string badContinueSkipsTheWait = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        if (ready()) { host.TapUpdates(Confirm, 2); }
                        if (skipped()) continue;
                        yield return WaitUpdates(host, 8);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badContinueSkipsTheWait), Has.Count.EqualTo(1),
                "a continue can skip the wait after the tap, so that wait does not pace the tap");

            const string badSiblingWait = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        host.TapUpdates(Confirm, 2);
                        if (later()) { yield return WaitUpdates(host, 8); }
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badSiblingWait), Has.Count.EqualTo(1),
                "a wait in a sibling block paces nothing");

            const string badElseBranch = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        if (ready())
                        {
                            host.TapUpdates(Confirm, 2);
                        }
                        else
                        {
                            yield return WaitUpdates(host, 10);
                        }
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badElseBranch), Has.Count.EqualTo(1),
                "the else branch is another path");

            const string badEveryFrame = @"
                IEnumerator Open(GameHost host) {
                    while (!open)
                    {
                        host.TapUpdates(Confirm, 2);
                        yield return null;
                    }
                }";
            var everyFrame = FindUnguardedTimedRetaps(badEveryFrame);
            Assert.That(everyFrame, Has.Count.EqualTo(1), "a loop that taps every frame queues presses without end");
            Assert.That(everyFrame[0].Reason, Does.Contain("no wait"));

            const string goodOneShotInSearchLoop = @"
                void Drive(GameHost host, Ui ui, double now) {
                    foreach (var m in ui.Messages)
                    {
                        if (m.State != 2) continue;
                        if (m.Window == 7 && _stage == 0)
                        {
                            host.TapUpdates(Left, 2);
                            _stage = 1;
                            return;
                        }
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodOneShotInSearchLoop), Is.Empty,
                "a search loop whose tap leaves the loop sends one press");

            const string badConditionalBreak = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        host.TapUpdates(Confirm, 2);
                        yield return null;
                        if (x) break;
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(badConditionalBreak), Has.Count.EqualTo(1),
                "a break under a condition does not keep the loop from tapping again without a wait");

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
                    if (now - lastTriangle > 1.5 && !host.Input.IsScanTapBusy(TriangleScan)) { host.TapUpdates(TriangleScan); }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodExplicitBusy), Is.Empty, "an explicit IsScanTapBusy is a guard");

            const string goodUpdatePaced = @"
                void Tick(GameHost host, Snapshot s, double now) {
                    if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
                    host.TapUpdates(Confirm, 1);
                }";
            Assert.That(FindUnguardedTimedRetaps(goodUpdatePaced), Is.Empty, "an update-paced tap is safe");

            const string goodOneShot = @"
                IEnumerator Open(GameHost host) {
                    host.TapUpdates(TriangleScan);
                    yield return WaitUntil(() => open, ""open"");
                }";
            Assert.That(FindUnguardedTimedRetaps(goodOneShot), Is.Empty, "a one-shot tap before a wait is safe");

            const string goodPacedLoops = @"
                IEnumerator Walk(GameHost host) {
                    while (!done())
                    {
                        yield return WaitUpdates(host, 6);
                        if (ready()) { host.TapUpdates(scan); }
                        yield return WaitUpdates(host, 6);
                    }
                    while (!done())
                    {
                        yield return WaitUntil(() => ready(), ""ready"");
                        host.TapUpdates(scan);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodPacedLoops), Is.Empty,
                "a wait before the tap in the loop, or after it on its own path, paces the tap");

            const string goodOneLineWaits = @"
                IEnumerator Open(GameHost host) {
                    while (!_done)
                    {
                        if (ready()) { yield return WaitUpdates(host, 10); host.TapUpdates(Confirm, 2); }
                        else { yield return WaitUntil(() => open, ""open""); host.TapUpdates(Cancel); }
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodOneLineWaits), Is.Empty,
                "a wait before the tap inside its one-line block paces it");

            const string goodDeliberate = @"
                void Tick(GameHost host, double now) {
                    if (now >= _nextPressAt) host.TapUpdates(ConfirmScan, 2); // deliberate-retap: a test of the double press
                }";
            Assert.That(FindUnguardedTimedRetaps(goodDeliberate), Is.Empty, "a marked deliberate press is left alone");

            const string badUnmarked = @"
                void Tick(GameHost host, double now) {
                    if (now >= _nextPressAt) host.TapUpdates(ConfirmScan, 2); // just a comment
                }";
            Assert.That(FindUnguardedTimedRetaps(badUnmarked), Has.Count.EqualTo(1),
                "without the marker the same line is a violation");

            const string goodDeliberateAbove = @"
                void Tick(GameHost host, double now) {
                    if (now >= _nextPressAt)
                    {
                        // deliberate-retap: the double press under test
                        host.TapUpdates(ConfirmScan, 2);
                    }
                }";
            Assert.That(FindUnguardedTimedRetaps(goodDeliberateAbove), Is.Empty,
                "a marker on the line above the press marks it too");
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
            var marked = new List<string>();
            var staleMarkers = new List<string>();
            int scanned = 0;

            foreach (string file in filesToScan)
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                if (rel == "SelfTests/SelfTestInput.cs") continue;
                scanned++;

                string text = File.ReadAllText(file);
                foreach (var hit in FindUnguardedTimedRetaps(text))
                    violations.Add($"{rel}:{hit.Line} ({hit.Reason}): {hit.Code}");
                string[] rawLines = text.Split('\n');
                for (int i = 0; i < rawLines.Length; i++)
                {
                    if (!rawLines[i].Contains(DeliberateRetap)) continue;
                    string where = $"{rel}:{i + 1}";
                    bool onTap = RawTapUpdatesCall.IsMatch(rawLines[i]);
                    bool aboveTap = i + 1 < rawLines.Length && RawTapUpdatesCall.IsMatch(rawLines[i + 1]);
                    if (onTap || aboveTap) marked.Add(where);
                    else staleMarkers.Add(where);
                }
            }

            Assert.That(scanned, Is.GreaterThanOrEqualTo(40), "expected all SelfTests/*.cs files to be scanned");
            Assert.That(staleMarkers, Is.Empty,
                "a deliberate-retap marker sits on a raw TapUpdates call, or right above one "
                + "(delete it when the call is gone):\n  "
                + string.Join("\n  ", staleMarkers));
            Assert.That(marked, Has.Count.LessThanOrEqualTo(MaxDeliberateRetaps),
                "a deliberate raw press is rare (MsgSkipTest's double press); raise MaxDeliberateRetaps, with the "
                + "reason, for one more:\n  " + string.Join("\n  ", marked));
            Assert.That(violations, Is.Empty,
                "Raw timed/looped TapUpdates re-tap(s) without IsScanTapBusy: use SelfTestInput.TapIfIdle(host, scan) "
                + "or SelfTestInput.ScanTapRetry.TryTap instead, or mark a deliberate press with "
                + "`// deliberate-retap: why`:\n  " + string.Join("\n  ", violations));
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
            string[] rawLines = source.Split('\n');
            var blocks = ParseBlocks(lines);

            // The innermost block open at the start of each line (a block that opens and closes on one line owns none).
            var owner = new Block?[lines.Length];
            for (int b = 0; b < blocks.Count; b++)
            {
                var blk = blocks[b];
                for (int k = blk.OpenLine + 1; k <= blk.CloseLine && k < lines.Length; k++)
                {
                    int span = blk.CloseLine - blk.OpenLine;
                    if (!owner[k].HasValue || span < owner[k].Value.CloseLine - owner[k].Value.OpenLine)
                        owner[k] = blk;
                }
            }

            var hits = new List<RetapHit>();

            for (int i = 0; i < lines.Length; i++)
            {
                var call = RawTapUpdatesCall.Match(lines[i]);
                if (!call.Success) continue;
                // A deliberate raw press says so in a comment on its line or the one above.
                if (i < rawLines.Length && (rawLines[i].Contains(DeliberateRetap)
                    || (i > 0 && rawLines[i - 1].Contains(DeliberateRetap)))) continue;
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

                // The call's own line before it, and the next line at the call's level, pace it or time it
                // (`if (now >= nextTap) { host.TapUpdates(scan); }`,
                // `host.TapUpdates(scan); yield return WaitUpdates(host, 8);`).
                bool hasWallTimer = false;
                bool hasUpdatePace = false;
                foreach (string run in RunsBeforeCall(lines[i], call.Index))
                {
                    if (UpdatePaceGuard.IsMatch(run)) hasUpdatePace = true;
                    if (WallTimerCheck.IsMatch(run) && !TimeoutGuardLine.IsMatch(run)) hasWallTimer = true;
                }
                if (i + 1 < lines.Length)
                {
                    int next = DepthAt(lines[i], lines[i].Length);
                    foreach (string run in RunsOnPath(lines[i + 1], 0, lines[i + 1].Length, next))
                        if (UpdatePaceGuard.IsMatch(run)) hasUpdatePace = true;
                }
                bool inTapUntil = false;
                bool inSleepLoop = false;
                bool inLoop = false;
                bool hasAnyWait = false;
                bool leavesLoop = false;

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
                    if (SwitchHeader.IsMatch(blk.Header))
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

                    // A loop: what paces the tap along the loop's own body, before the tap and after it on its path.
                    if (LoopHeader.IsMatch(blk.Header))
                    {
                        inLoop = true;
                        leavesLoop |= PaceOfLoop(
                            lines, owner, i, call.Index, blk, ref hasUpdatePace, ref inSleepLoop, ref hasAnyWait);
                    }

                    // Stop once we reach the enclosing method (a member header with `(` that isn't a control
                    // statement).
                    if (MemberHeader.IsMatch(blk.Header) && blk.Header.Contains("("))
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
                else if (inLoop && !hasUpdatePace && !hasAnyWait && !leavesLoop)
                {
                    hits.Add(new RetapHit(i + 1, "raw TapUpdates in a loop with no wait between presses",
                        lines[i].Trim()));
                }
                else if (hasWallTimer && !hasUpdatePace)
                {
                    hits.Add(new RetapHit(i + 1, "raw TapUpdates under wall-clock timer", lines[i].Trim()));
                }
            }

            return hits;
        }

        /// <summary>
        /// What paces a raw tap (the call at column <paramref name="tapCol"/> of line <paramref name="tap"/>) inside
        /// <paramref name="loop"/>, and returns whether what follows the tap on its path leaves the loop for good.
        /// Before the tap: the loop's body and the bodies of the blocks around the tap. After it: only what stays on
        /// the tap's own path, the rest of the blocks around it, since a block opened after the tap (an <c>else</c>,
        /// a sibling <c>if</c>) is another path. A <c>continue</c> or the next <c>case</c> on the path ends it there,
        /// so the body after that does not pace the next tap. <paramref name="owner"/> is the innermost block open at
        /// the start of each line; a block that holds the tap holds its path.
        /// </summary>
        private static bool PaceOfLoop(string[] lines, Block?[] owner, int tap, int tapCol, Block loop,
            ref bool hasUpdatePace, ref bool inSleepLoop, ref bool hasAnyWait)
        {
            for (int k = loop.OpenLine + 1; k < tap; k++)
            {
                if (!HoldsTap(owner[k], tap)) continue;
                Note(RunsOnPath(lines[k], 0, lines[k].Length, 0),
                    ref hasUpdatePace, ref inSleepLoop, ref hasAnyWait);
            }

            string own = lines[tap];
            Note(RunsBeforeCall(own, tapCol), ref hasUpdatePace, ref inSleepLoop, ref hasAnyWait);
            if (SkipRest.IsMatch(own.Substring(tapCol))) return false;
            int ownDepth = DepthAt(own, tapCol);
            foreach (string run in RunsOnPath(own, tapCol, own.Length, ownDepth))
            {
                if (LeavesLoop.IsMatch(run)) return true;
                Note(new[] { run }, ref hasUpdatePace, ref inSleepLoop, ref hasAnyWait);
            }

            for (int k = tap + 1; k < loop.CloseLine; k++)
            {
                if (!HoldsTap(owner[k], tap)) continue;
                string l = lines[k];
                if (SkipRest.IsMatch(l) || NewLabel.IsMatch(l)) return false;
                foreach (string run in RunsOnPath(l, 0, l.Length, 0))
                {
                    if (LeavesLoop.IsMatch(run)) return true;
                    Note(new[] { run }, ref hasUpdatePace, ref inSleepLoop, ref hasAnyWait);
                }
            }
            return false;
        }

        private static bool HoldsTap(Block? block, int tap) =>
            !block.HasValue || (block.Value.OpenLine <= tap && tap <= block.Value.CloseLine);

        private static int DepthAt(string line, int to)
        {
            int depth = 0;
            for (int c = 0; c < to; c++)
            {
                if (line[c] == '{') depth++;
                else if (line[c] == '}') depth--;
            }
            return depth;
        }

        private static void Note(IEnumerable<string> runs, ref bool hasUpdatePace, ref bool inSleepLoop,
            ref bool hasAnyWait)
        {
            foreach (string run in runs)
            {
                if (UpdatePaceGuard.IsMatch(run)) hasUpdatePace = true;
                if (WallSleepCall.IsMatch(run)) inSleepLoop = true;
                if (AnyWaitCall.IsMatch(run)) hasAnyWait = true;
            }
        }

        /// <summary>
        /// The runs of text between the braces of <paramref name="text"/>[<paramref name="from"/>,
        /// <paramref name="to"/>) that a statement at brace depth <paramref name="level"/> reaches: those at that
        /// level and, once a brace closes below it, at that lower level. Never one inside a brace opened in the range:
        /// that block is another path.
        /// </summary>
        private static IEnumerable<string> RunsOnPath(string text, int from, int to, int level)
        {
            int path = level, run = from;
            for (int c = from; c <= to; c++)
            {
                if (c < to && text[c] != '{' && text[c] != '}') continue;
                if (c > run && level <= path) yield return text.Substring(run, c - run);
                if (c >= to) break;
                if (text[c] == '}') { level--; if (level < path) path = level; }
                else level++;
                run = c + 1;
            }
        }

        /// <summary>
        /// The runs of text before column <paramref name="to"/> that run before a call there: those outside every block
        /// opened in the range, and those inside a block that is still open at the call (the call's own block).
        /// </summary>
        private static IEnumerable<string> RunsBeforeCall(string text, int to)
        {
            var over = new HashSet<int>();   // the braces of the range that close again before the call
            var open = new Stack<int>();
            for (int c = 0; c < to; c++)
            {
                if (text[c] == '{') open.Push(c);
                else if (text[c] == '}' && open.Count > 0) over.Add(open.Pop());
            }
            open.Clear();
            int run = 0;
            for (int c = 0; c <= to; c++)
            {
                if (c < to && text[c] != '{' && text[c] != '}') continue;
                if (c > run && (open.Count == 0 || !over.Contains(open.Peek())))
                    yield return text.Substring(run, c - run);
                if (c >= to) break;
                if (text[c] == '{') open.Push(c);
                else if (open.Count > 0) open.Pop();
                run = c + 1;
            }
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
