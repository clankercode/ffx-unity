# B543 flakes-244: the three flakes release 244 hit, fixed at their cause

From BACKLOG "Flaky tests from release 244" (`.scratch/release-244/flakes.txt`). Code-only lane.

1. `AllocationsTests.LeastBytesIsNotMovedByAnotherThreadsAllocations`: failed in a full run, its rerun, and 2 of 4
   alone runs under load ~12 (56-133 KB, not 0). B367's `LeastBytes` judge still lets another thread's allocations
   through under load. Fix the judge (per-thread counters, or a window the other thread can't reach), not a retry.
2. Live check save-editor: `SaveEditorAttributesSelfTest.Learned` threw NullReferenceException right after the
   "forget" edit (the `abilities:` read returned a tab without `abilities`, or null), then waited out the 300 s run
   limit. Treat a half-built read as "not yet", retry within a bound, and fail fast with a FAIL line; never hang.
   Census every save-editor self-test step for the same pattern.
3. `BossBarsApi14Tests.PlateNamesFitAndDrawWithZeroBytesPerUpdateAfterTheFirst` and
   `ModdingTests.TasksGoWithTheirModOverAHundredReloads`: one failure each in a full run. Find why (warm-up, GC, a
   timing threshold) and make them robust to a loaded machine without weakening what they prove.

## Checks

- Reproduce each under load first (e.g. `stress-ng` is not installed; run two EditMode filters in parallel on two
  worktrees is NOT allowed: use a CPU-burn loop of your own, by exact PID, while one test run goes). Note the red rate
  before and after in REPORT.md (e.g. 4/10 → 0/20).
- `tools/unity.sh check`; check-test-filter; EditMode with `Allocations|SaveEditor|BossBars|Modding|AllocationWindowsRuleTests|UiOrderTests`.
- One live save-editor self-test run on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flakes-244`.
