land with follow-ups
reviewed head 2c588fa5a

# B543 flakes-244 review

Merge of ffxu-dev first (75aa65ea5, clean, keeps both sides). Lane head at dispatch d5fec74fb / ready 712e406e0.

## Findings, by brief section

### 1. LeastBytes judge (Allocations.cs)
- Hold safety: `using (Collector.Held())` wraps every measurement in `LeastBytes` and `OnThisThread`, so release happens on throw/assert/timeout; no later test runs with the collector off. The lane's plain-int count raced if a hold crossed threads and a copied struct `Dispose` could double-release into negative, leaving the next hold never disabling (fixed, below).
- Re-ask bound: collected windows are re-asked at most `MostUnjudged = 3` times and consume no attempt; afterwards windows judge normally (`i` increments), so no infinite loop. Proven load-bearing in scratch: removing the skip turns `TheRuleOnPaper` red ("Expected: 0 But was: 4096").
- Planted per-call allocation: new `LeastBytesAnswersOneBytePerCallAsAllocating` plants 1 B/call beside a continuously allocating neighbour thread; the judge still answers allocating (goes red on regression). Existing `LeastBytesCountsTheBodysOwnAllocation` (65536 B) also passes.
- Warm-up exemption: `LeastBytesIsNotMovedByAnotherThreadsAllocations` discards only call 0 (still asserts the counter saw the neighbour, `raw > 0`); calls 1..50 must sum 0. Lane evidence `diag-alone-before.log` shows the cold-alone failure was 97776 B of the test's own first-window allocations in a cold editor — harness warm-up, not neighbour attribution. Remaining nuance: a first cold `LeastBytes` window in any *other* test has no such exemption; they warm up via their own loops. Recorded as follow-up.
- Other users keep what they prove: `AnotherThreadsAllocationsAreNotTheBodys` (500×), sampler counts (`ItCountsTheBodysOwnAllocations`, 10→11 pre-fix evidence in review history), and all of `None`/`Least` users pass in the final runs (below).

### 2. SelfTestSteps / SaveEditorRead
- Five end paths (throw, timeout, end-without-verdict, throwing fail callback, inactive host) each produce one FAIL line + exit 1: `Verdict` is once-only (`Done`), `Finish` in each converted test guards on `_done`, and a throwing callback still logs FAIL and quits via the `SelfTestExit.Quit` seam (tested). No double verdict, no hang: `Drive` + `Watch` both bounded by the same `until`.
- Nested enumerators are stepped in place by `SelfTestStepper`, so throws inside `WaitFieldReady` etc. are caught; `Where` names the first `FFXU.` frame outside the stepper.
- "Not yet" is bounded: `Reading` retries within 3.0/5.0 s, then hands null → converted callers `Finish(false, "... did not read")` with `SaveEditorRead.Why(_host)` appended (`LastStateRead` from `TryReadText`/`DescribeRead`/`NoteStateRead`). An always-half-built read FAILs with a reason; it cannot pass silently. Minor residual: later re-reads via `Read(...) ?? new JObject()` in Attributes/Blitz/Gear/Lists rely on `?? SaveEditorRead.None` walks plus value checks — acceptable, but noted.
- Seven conversions equivalent: script compared every `Finish(` call line old (ec6664d88) vs new per file — identical except additions (start-catch ×7; null-read FAILs: Attributes ×2, Blitz ×1, Gear ×2, Lists ×4, SelfTest partyAfter ×1). Steps/checks otherwise preserved.
- Source rule: `SaveEditorSelfTestRules` catches a new section-reading self-test that skips the runner, but originally censused only `Runtime/Modding`; widened to `Runtime/SelfTests` (fixed below; 70 files censused, no readers today).

### 3. Shared code / internals
- `FfxGame.AskText`: only used by `SaveEditorState` and `AbilityCuratorState` (cold, UI-driven reads; not per-update). `ArrayPool.Shared` is thread-safe; 16 MiB / 8-ask caps bound growth; growth slack is belt-and-braces (scratch: removing it keeps `SaveEditorStateReadTests` green — the 8-ask bound absorbs +1 B growth; the old bug was asking exactly twice). No reflection/Emit; P/Invoke signatures unchanged → IL2CPP-safe. First rents: save-editor 16384 B (was 4096), curator 8192 B (unchanged).
- `InternalsVisibleTo` additions (Interop → Tests + Modding; Runtime/Modding → Tests) are compile-time only; nothing widened at run time.

### 4. Garbage.AliveAfter / reload test
- Proof unchanged: a rooted reference surviving N rounds is a real leak; breath is ≤ (rounds−1) × 20 ms (`Thread.Sleep` only between rounds; caller rounds=4 → ≤60 ms).

### 5. Tests
- New tests call the real classes (`FfxGame.AskText`/`DescribeRead`, `SaveEditorRead.*`, `SelfTestStepper`, `SelfTestSteps.Verdict`/`Where`), no copies.
- Scratch red experiments (applied, run, reverted): disabling the collected-window skip → `TheRuleOnPaper` red (above). Removing `AskText` growth slack → still green (bound is the load-bearing part).
- Red-rate note: the REPORT's 0/3999 etc. came from temporary diagnostic classes looping the judge in one editor — same API and stress shape, but NOT release shape (release runs the full EditMode suite once per editor process). Shipped-test evidence: cold-alone before fix FAIL (97776 B, `diag-alone-before.log`); after fix PASS. Harsher-loop residual disclosed in REPORT (1/20000, 1/40000 with a 17 s allocating thread) — follow-up below.

## Fixes (review commits)
- edaeb324c — collector hold atomic/floored; planted-one-byte test; planted double-dispose test (as first written against a class `Hold`); source-rule census widened to `Runtime/SelfTests`; duplicated doc line removed from `SelfTestSteps.Start`.
- 2c588fa5a — `Hold` back to a struct (a class `Hold` allocated inside every sampler window: 15 tests went exactly +1 block) with a floored compare-exchange decrement; the double-dispose test now proves release-by-effect (collection resumes after double dispose, and a fresh hold suppresses it again).

## Checks (this review, head 2c588fa5a)
- `tools/unity.sh check`: "FFXU compile ok".
- `check-test-filter`: ok on the final filter (below).
- Filtered EditMode: 650 total / 649 passed / 0 failed / 1 skipped, exit 0. (One earlier pre-fix run failed `B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast` on wall-clock under heavy machine load — 127.9d vs 50d budget; code untouched by this lane; passed in the final filtered run.)
- Full EditMode suite (shared `FfxGame.cs` changed): 6739 total / 6689 passed / 0 failed / 50 skipped, exit 0.
- Live: player built (`FFXU build linux64: Succeeded`), synced, one hidden save-editor run on x-boss (`--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus`): `ffx selftest save-editor-attributes: PASS (...)`, exit 0, log-scan clean. Run folder removed from x-boss; no run folder on x-left. Protected PIDs untouched; gallery server PID 4036530 still up.
- `git diff --name-only ffxu-dev...HEAD`: no picture/frame/clip/dump.

## Implementer quality (glm-5.4)
Strong lane. Root-cause work was real (process-wide counter vs per-thread sampler; one-byte growth → empty object → silent coroutine death), and the fixes keep proofs (planted allocations, collected-window re-asks, bounded retries with reasons). Gaps were narrow: the collector-hold count was not thread-safe, the source rule censused only one of two self-test homes, and one duplicated doc line. The REPORT is honest about what remains (harsher-loop residual, explicit-collection-under-hold unverified, 131 self-tests still on their own coroutines) — that candour matches the evidence I could reproduce.

## Follow-ups
- Harsher neighbour loop still turns ~1/20000–1/40000 red when two stray single counts land in consecutive windows; the judge cannot tell them from one object per call (already in REPORT "Not solved").
- Explicit `GC.Collect()` under the hold is unverified (REPORT).
- 131 other `Runtime/SelfTests` still start their own coroutine (REPORT); the widened census will catch new section readers there.
- First cold `LeastBytes` window in tests other than the hostile one has no warm-up exemption.
- `B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`: wall-clock budget flakes under machine load (127.9d vs 50d); pre-existing, untouched by this lane — rerun-alone rule applies at release time.

## Owner checks
none: test and tooling only
