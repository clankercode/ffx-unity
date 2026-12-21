# B592 endless-loop-flake: `ModdingTests.AnEndlessLoopIsStoppedWithinItsBudget` fails under load

Release check, not an owner report. The test failed releases 277, 283 and 284, both in the full EditMode run and in its
rerun alone, on x-boss at load 11-22. The release gate retries once; each time the build waited for a quieter machine.
Logs: `.scratch/release-283/flakes.txt`, `.scratch/release-284/flakes.txt`, `.scratch/release-284.log` and
`.scratch/release-284-modding-rerun.log` (main tree, read only). BACKLOG flakes entry (e) has the first diagnosis.

## What is known

- Test: `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModdingTests.cs`, `AnEndlessLoopIsStoppedWithinItsBudget`. The
  failing line is the last one: `pcall-loop`'s `BudgetSteps` `Is.LessThan(ModBudget.MostInstructions)`. It got
  exactly 50,000,000. Both loops were stopped with "budget" in the error, and `zz-fine` kept running. So the stop
  itself works; the clock didn't stop the call before the instruction cap did.
- Budget: `Runtime/Modding/ModBudget.cs`. It reads the clock every 256 instructions. `FreeSteps` is 20,000.
  `MostInstructions` is 50,000,000. Host time is credited up to `MostHostCreditMs` (50 ms). The first calls after
  loading get `ModHost.LoadBudgetMs` (100 ms, `WarmUpCalls` = 3), not the 4 ms event budget.
- `pcall-loop` is `while true do pcall(function() while true do end end) end`. Find out how 50M instructions fit
  inside a 100 ms (+ credit) budget, or why the deadline never passes. Candidates:
  - host credit or the deadline moved on each `pcall` (BeginHost/EndHost around the pcall wrapper?);
  - `_untilClock` reset so the clock is never read;
  - `Steps` counted differently from `_instructions` after a caught throw;
  - the deadline taken before a long JIT/GC pause and then extended.
  Measure first: print `BudgetMs`, `HostCreditMs`, `TrippedByLimit`, `OverrunMs` and the wall time of the call,
  quiet and under load (e.g. `stress-ng --cpu 16` or a few busy loops, all killed by exact PID).

## Do

1. Find the real cause from those numbers. If the budget code has a bug (a deadline that keeps moving, a clock that
   isn't read), fix that in `ModBudget`/`ModHost` for every call, not just this test. Never raise `MostInstructions`.
2. If the code is right and only a starved clock is to blame, change the test so it accepts either stop (time or
   limit), as long as the mod is stopped with "budget" and `zz-fine` keeps running. Say in a comment why it's not a
   step count. Keep a step-count check only where the code guarantees it.
3. Show it holds: run the test 20 times under the same load that broke it, and 20 times quiet; give both counts.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "ModdingTests|ModBudget"`, then
  `tools/unity.sh test EditMode "ModdingTests|ModBudget"` (plus any test class you add or touch).
- No player runs are needed.

Runner: glm54 medium (code-only, no pictures).
