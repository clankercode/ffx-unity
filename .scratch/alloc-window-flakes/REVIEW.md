land with follow-ups 9b7767282

# Review: lane B562 alloc-window-flakes (independent review-and-fix)

Branch `lane/alloc-window-flakes`, reviewed on the lane's `b94fcaf19` (its "ready" commit; `7fc4b33a0` after it is the
REPORT only). `ffxu-dev` was merged at `3bff52cbe` (no overlap with the lane's files). Test helper and tests only, no
game code.

## Verdict

The lane's fix is sound: `LeastBytes` answers another thread's bytes as this thread's only when the private per-thread
`GC.Alloc` recorder saw something in the window, and it still catches this thread's own allocation. Two things were
wrong around it, and this review fixes both on top of the lane:

1. The flake the brief names for (d) was not in the helper. `EffectAllocTests` lambdas built their object before they
   read the counter, and an `Assert.That` sat inside two windows; under four allocating threads that is this thread's
   work in the gate's eyes and the other threads' bytes are answered. Six windows failed 40/40 or nearly; all are 0/40
   under load now, and a source rule keeps it so.
2. The proof test's "private recorder" count was the shared recorder's: `Gate` does not open the private recorder, and
   no `LeastBytes` call was open around it. Measured that way the two gates let the same strays through (57 of 20,000
   each); with the recorder open the private gate reads 0 of 20,000 in every layout tried, and the test asserts it.

So: land, with the commits below.

## Findings

Checked in the code and with scratch diagnostics (temporary `ZzReviewDiagTests` and `ZzRulePlantTests`, removed, not
committed). Result XMLs are named by their run id under `.scratch/`.

1. **Private recorder answering 0 when it saw nothing: sound.** `ThreadAlloc.OpenRecorder` keeps a recorder only when
   a planted `new byte[24]` moves its count, and drops it on `Reset()`; a window it did not see has `Mine = 0` and
   `Judge` answers 0 while it keeps the process-wide bytes. Measured on 13 allocation kinds, 20 windows each: none
   missed, native-originated ones included (`oXL07l7B`): `new byte[1]`, `new object`, boxed int, `Assembly.FullName`,
   `AppDomain.FriendlyName`, `Type.GetMethods`, `Marshal.PtrToStructure`, `JsonUtility.ToJson`,
   `Encoding.GetString`, `string.Concat`, throw+catch, `new StringBuilder`; a closure allocates nothing after warm-up,
   so there was nothing to see.
2. **Wrap-around: as described.** `after Start + 300 allocs: count 0 -> 44 wrapped True capacity 256`, then
   `after a wrap, Reset+Start, one alloc: 0 -> 1 wrapped False`. A burst past the buffer turns the count over and
   `Reset` clears it. A new test (`ABurstLargerThanTheRecordersBufferIsStillThisThreads`, 1000 x `new byte[8]`) keeps
   it asserted.
3. **Plant probe bias: none.** `bias max over 20000 restarts: 0; one-byte plants read as nothing after the bias was
   taken off: 0`. The bias subtraction is dead code (follow-up, harmless).
4. **Recorder disposed on every path.** `using` in `OpenRecorder`; the open one lives in a struct whose `Dispose`
   runs at the end of the measurement; `TryKind` catches a rejected construction and disposes whatever came back.
5. **Planted-fault check for the private path: exists and bites.** Recorder made to answer 0 always (`ct2unM4V`):
   13 run, 8 passed, 5 failed, each `Expected: greater than 0 / But was: 0` (first-window-only, clean-middle,
   one-byte, `>= 65536`, one byte under load).
6. **`LeastBytesShared`: logging only.** Called from `Allocations.cs` only, in the "before" log line of the proof
   test. A source rule now fails any other file that calls it.
7. **The real hole, fixed: the byte window opens at the lambda's first counter read.** The gate covers the whole
   lambda, the byte window only what follows that read, so the lambda's own work before the read is this thread's
   allocation in the gate's eyes. On the lane's helper, under `AllocLoad.Start(4)` (`JBeKe3jz`):
   `BeginAndStarts failed 40/40 (But was: 212016); Match failed 32/40 (84112); FrameDecode failed 34/40 (50400);
   Grow failed 2/10 (4816)`. Alone the bytes after the read are 0 and the test passes; it needs other threads
   allocating in the window, as in a full run.
8. **A passing assert inside a window allocates 432 B** (`F0Mezi2B`: `ASSERT-WINDOW alone: [432 B, mine 7] ...`,
   the same under load). Alone that is harmless, the bytes come after the read and the window reads 0; under load the
   window is marked this thread's and the other threads' bytes are answered.
   - `FrameDecode…`: `Assert.That(ok, Is.True)` after the read. 18/20 failed with it, 0/20 without (`z47Ukxri`).
   - `FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate`: `Assert.That(shapes.Count, …)` after the read, not a
     test the lane touched. 20/20 failed under load, `375648 B`; 0/20 with the assert after the window (`F0Mezi2B`).
   - After both fixes, under load: `BeginAndStarts 0/40, Match 0/40, FrameDecode 0/40, Grow 0/10, LoopTurnover 0/20,
     SteadyStateBuild 0/20`; alone 0/20 for the two.
   - A census of the 105 windows found one more `Assert` inside a lambda, `Assert.Fail` in `BossBarsApi14Tests`,
     which only throws and is allowed by the rule.
9. **The proof test's private gate was the shared recorder.** `LeastBytes` closes the private recorder when it
   returns (`ThreadAlloc.Hold.Dispose` sets it to default) and `Gate` only restarts a recorder that is already open,
   so `Gate(…, true)` fell back to `Recorder.Get("GC.Alloc")`. The lane's block measured that recorder twice.
   `GateKinds` (`HmAyyXZz`), 20,000 empty windows per line, four allocating threads, collector held:
   - `H no private recorder open (the lane's proof layout): shared 71/20000, private 57/20000`. The two gates are
     one; this is the fail-first of the new assert.
   - `A open, shared closed in private windows: shared 19, private 0`; `B again: 33, 0`;
     `C open, shared open in private windows too (lane layout): 18, 0`; `D again: 35, 0`; `E after C and D: 31, 0`.
   - The private gate reads 0 with or without the shared recorder open beside it, so the helper's window is the
     lane's code, unchanged; an experiment of this review that closed the shared recorder inside private windows was
     dropped.
   - The proof test now goes through `Allocations.GatesUnderLoad`, which opens the recorder for the block, and
     asserts the private count is 0. On the final merge it reads `another thread's allocation counted as this
     thread's in 69 of 20000 empty windows by the shared recorder, in 0 by the private one` (`5bG3OcEE`).
   - The lane's REPORT reads its "private" gate line as the private recorder's; that number was the shared one's.
     Its other proof, the private recorder alone with a standalone probe (0 of 80,000), holds.
10. **Fail-first of `LeastBytesStaysZeroWhileOtherThreadsAllocate`:** against the pre-B562 helper it passes alone
    (B543: 0/3999), so the lane logs the `LeastBytesShared` hits and does not assert them. Acceptable: a test that
    fails one run in thousands would be a new flake. The private path is guarded by finding 5 and by finding 9's
    assert, which fails in the lane's own layout.
11. **Stray rule after `0cd51ec4d`: consistent.** A window the private recorder did not see keeps its bytes and
    gets `Mine = 0`; `Judge` counts it as another thread's and takes back a pending single count when the next
    window shows another thread's bytes with nothing of this thread's. The `JudgeOf` cases pin all three branches.
12. **Rule scanner:** a window lambda is found by its brace; `LeastBytesShared(` in `Allocations.cs` opens its own
    window, so no raw `TotalBytes` read slips past, and a read outside every window is still caught by the
    allow-list rule. Three rules now fail a file: work before the first counter read in a window lambda, an `Assert`
    inside one (`Assert.Fail` excepted), `LeastBytesShared` outside `Allocations.cs`. A planted file with a late
    window and a `LeastBytesShared` call fails it on both of its rules and nothing else does (`HmAyyXZz`: 5 run,
    4 passed, 1 failed).
13. **Docs:** RULES and BACKLOG were accurate for the lane's change. BACKLOG (d) called (d) "the same window as
    (a)"; it is not (finding 7), and its proof pointed at a REPORT that will not be kept. Both corrected.

Commits on the lane: `dd7470b7f` (helper, proof and rules), `ea37f303f` (the seven windows), `9943a4198`
(docs), then the merge of `ffxu-dev` (`9b7767282`).

## Fixes

- `Allocations.cs`
  - `LeastBytes(setup, measureOnce, attempts)`: the setup runs per attempt, before the gate opens. The
    two-argument call forwards to it.
  - `GatesUnderLoad(load, windows)`: the proof block, with the private recorder open and the collector held.
  - The proof test uses it and asserts the private gate's count is 0 over 20,000 windows.
  - New tests: `WhatAWindowNeedsBeforeItOpensIsNotTheBodysOwn` (work inside the lambda is answered, the same work
    in the setup argument is not, a plant inside still is: 21,840 B / 0 B / 160 B) and
    `ABurstLargerThanTheRecordersBufferIsStillThisThreads`.
  - `AllocationWindowsRuleTests`: the "opens first" and "no assert" rules, and the `LeastBytesShared` rule.
- `EffectAllocTests.cs`: four windows build their object in the setup argument; two asserts moved after the
  window. `ModHudFloatWordTests.cs`: three windows warm up in the setup argument. Behaviour unchanged otherwise.
- `docs/lanes/RULES.md`, `docs/lanes/BACKLOG.md`: (d)'s cause, the proof reference, the two rules.

## Checks run

- `tools/unity.sh check`: `FFXU compile ok`, exit 0 on the lane head before any edit, and again on the final merge
  (`review-final-check.log`).
- The lane's filter plus `BossBarsApi14Tests` on the final merge (`5bG3OcEE`): 1557 run, 1556 passed, 0 failed,
  1 skipped (the filter's own skip, not a test of this lane). A first attempt of the same run aborted before any
  test ran, with the editor's `Internal build system error. Request cancelled while reading the binlog` after a
  script recompile; no `error CS` in that log and the compile check passed on the same tree, so it was the build
  backend, and the rerun is the result above.
- Full EditMode suite on the final merge, once, because the helper changed (`y8FkMznI`, exit 0): 6847 run,
  6797 passed, 0 failed, 50 skipped. The proof line in it: `52 of 20000 empty windows by the shared recorder, in
  0 by the private one`.
- Planted faults, reverted, not committed:
  - Private recorder answering 0 always: `ct2unM4V`, 13 run, 8 passed, 5 failed (finding 5).
  - A late window and a `LeastBytesShared` call in a new test file: `vJaxiNh8`, 63 run, 61 passed, 2 failed; the
    rule test on both rules, and the proof test's private-gate assert, which failed then for finding 9's reason.
    Re-run after the fix: `HmAyyXZz`, 5 run, 4 passed, 1 failed (the rule test, on the plant only).
  - The lane's proof layout without the private recorder open: 57 of 20,000 (finding 9).

## Follow-ups

- `Allocations.OnThisThread` and `Least` (the block-count API, not `LeastBytes`) still gate on the shared recorder
  alone; the private recorder could back them the same way.
- The bias subtraction in `OpenRecorder` is dead (bias 0 over 20,000 restarts); remove it or keep it as a guard.
- `ThreadAlloc.Open()` is not exception-safe if `TryKind` itself throws outside its catch; `Dispose` does not
  throw, so no recorder is left running in practice.
- `Gate(…, true)` without an open private recorder silently reads the shared recorder. `GatesUnderLoad` is its only
  caller now; a `Gate` that refuses when no private recorder is open would close the trap.
- (a)'s full-run mechanism (the shared gate reporting another thread's allocation twice in a row) was not
  reproduced in isolation: 18-93 hits in 20,000-40,000 windows is one hit per window, and the judge needs two. The
  private gate reads 0 either way.
- `StatusTintTests` has lambdas with several sub-windows each; none does work before its first read or asserts
  inside today, and the rule will say if one starts to.
- A window-open hook in `AllocCounter` (another lane's file) would remove the need for the "opens first" rule.
