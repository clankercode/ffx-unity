# B562 alloc-window-flakes: zero-allocation tests that a busy full run can't break

BACKLOG "Flaky tests from release 244" (a) and (d): `AllocationsTests.LeastBytesIsNotMovedByAnotherThreadsAllocations`
and `EffectAllocTests.EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures` fail in full EditMode runs under
load (another thread's allocations counted, 56-133 KB answered instead of 0) and pass alone. Releases 244, 257 and 258
each hit one. Fix the class, not by retrying.

## Read first

- `docs/lanes/BACKLOG.md` top section, and the B367 alloc-flake entry; `.scratch/release-258/flakes.txt`,
  `.scratch/release-257/flakes.txt` (main tree, read only).
- `Tests/EditMode/Allocations.cs` (`LeastBytes`, `AllocationsTests`), `Tests/EditMode/EffectAllocTests.cs`, and the
  other `Allocations.LeastBytes` callers (grep).

## Do

1. Find why `LeastBytes` still lets another thread's allocations through under load (which counter it reads: per
   thread or process-wide; what other threads allocate during EditMode: Unity's own workers, our workers, GC).
2. Make the measurement per-thread (e.g. `GC.GetAllocatedBytesForCurrentThread()` where the code under test runs on
   the calling thread) or otherwise immune to other threads, and keep it able to catch a real allocation: a planted
   1-byte-per-call allocation must still fail every affected test.
3. Prove it under load: run the two tests (and every LeastBytes caller) many times while a load generator allocates on
   other threads (a test-only helper), before (fails) and after (passes).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<every class that calls LeastBytes>"` with
  `tools/check-test-filter.py`; the full EditMode suite once (shared test helper).

## When done

`.scratch/alloc-window-flakes/REPORT.md`, first line `ready <sha>` or `blocked <sha>`: cause, fix, before/after
under load, planted-allocation proof, test counts. Then update the BACKLOG flake section in the lane (mark (a)/(d)).
