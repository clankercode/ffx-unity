ready b94fcaf19

# B562 alloc-window-flakes

## Cause

`LeastBytes` reads Boehm `GC_get_total_bytes` through `AllocCounter.TotalBytes()`. In the editor that counter is process-wide, every thread. The gate was `Recorder.Get("GC.Alloc")`, one shared recorder. `FilterToCurrentThread()` still reports another thread's allocation as this thread's under a full EditMode run. Two such counts in a row make `Judge` return the process-wide delta: release 244 and 258, and batch 228, answered 56-133 KB (batch 228: 56000 B) for a window that allocated nothing. B543 holds the collector off and re-asks a window a collection ran in; that does not stop the shared sampler.

`GC.GetAllocatedBytesForCurrentThread` cannot replace the total. Unity's editor Mono leaves it at 0 (lane B133), so a planted allocation would pass.

Other threads during EditMode: the proof's allocator threads, the Mono finalizer, Unity job workers, and the collector. The byte counter does not say which.

## Fix

A private `ProfilerRecorder` for the marker `GC.Alloc`, options `CollectOnlyOnCurrentThread | WrapAroundWhenCapacityReached | StartImmediately` (not `SumAllSamplesInFrame`: an EditMode window does not end a frame, so that sum stays 0). A window that recorder did not see is answered 0, whatever the shared recorder and the process-wide total say. A wrap keeps the process-wide bytes and a count of at least 1, so a burst larger than the buffer (256) is not hidden.

The recorder is opened only if a planted `new byte[24]` moves its count by more than a count-read's own bias. Three constructions are tried, in order, until one sees that plant: the name `GC.Alloc`, `ProfilerCategory.Memory` plus that name, and `new ProfilerMarker("GC.Alloc")` (that constructor returns the existing marker when the name is already registered; a name lookup may not find a marker). A construction the editor rejects is the same miss, not a failed test. If none see the plant, the window stays on the shared recorder. Answering 0 from a recorder that cannot see this thread's own allocation would hide a real one. `AllocCounter.TotalBytes()` is unchanged: the HUD and self-tests still want the process-wide total in the editor.

## Choices

- Same-run before is `LeastBytesShared` (the pre-B562 path), logged, not asserted greater than 0. Asserting that would be a new flake: the old gate often passes in isolation (B543 saw 0/3999). Historical before is release 244, 257, 258 and batch 228.
- After is `LeastBytes` answering 0 over 80 windows beside four threads allocating `new byte[64]`, plus a planted `new byte[1]` still greater than 0 under that load. The load is in-process. Another process's collector does not move this editor's Boehm counter.
- `EffectAllocTests` is in the filter, not given a second load loop. The shared helper is the class being fixed; the named test calls `LeastBytes`.
- The filter is every test class whose source calls `LeastBytes`, plus the RULES guards `QuitCodes|SelfTestRetapGuard|FloatSortGuard|UiOrderTests`. Nested helpers are covered by their outer test class.
- A window the private recorder did not see keeps the process-wide bytes and sets mine to 0. Zeroing the bytes made the next window look clean, so `Judge` kept one false count (1376 B, a finalizer-sized burst, in the full suite). Leaving the bytes lets the existing stray rule drop that count.
- A probe miss is this call only. Latching "none" for the session would put every later window back on the shared recorder, which is the flake the full suite hit.

## Proof

Compile: `tools/unity.sh check` exit 0, `FFXU compile ok`.

Under load, in the LeastBytes filter (`unity-EditMode.ZTWwrIfj.xml`, 1555 tests, 71 s): `LeastBytesStaysZeroWhileOtherThreadsAllocate` passed. Log line:

`alloc-load: process-wide 1813280 B over 80 windows; shared-recorder hits 0; private-recorder hits 0; made 138168; recorder GC.Alloc by name`

The private path engaged (`GC.Alloc by name`, not `recorder none`). Four allocator threads made 138168 `new byte[64]` while this thread's 80 windows answered 0. The process-wide counter moved 1,813,280 B in those windows (about 67 KB a window). The old path also answered 0 this run (shared-recorder hits 0): its judge logged each of those ~67 KB as another thread's and discarded them, because the shared recorder's count on this thread was 0. That is why the hit count is logged and not asserted. The flake is the shared recorder reporting another thread's allocation as this thread's, twice in a row; that did not happen in this filter run. Historical before remains release 244, 257, 258 and batch 228 (56-133 KB, batch 228: 56000 B).

Planted allocation: the same test's `new byte[1]` under that load was greater than 0 (the test passed, and that assert is in it). `LeastBytesCountsTheBodysOwnAllocation` passed (`new byte[65536]` not answered 0). `LeastBytesAnswersOneBytePerCallAsAllocating` passed beside one allocator thread. `LeastBytesIsNotMovedByAnotherThreadsAllocations` passed. `EffectAllocTests.EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures` passed.

The first filter run's one failure was `AllocationWindowsRuleTests.EveryZeroAllocationWindowGoesThroughLeastBytes`: the comparison window opens `LeastBytesShared(`, and the scanner only treated `LeastBytes(` as a window, so the old path's `TotalBytes` read looked raw. That read opens the comparison window; it is logged, not asserted. The scanner now treats `LeastBytesShared(` as a window too (`aad808bd0`).

Filter re-run after that commit (`unity-EditMode.kW1znW3u.xml`): 1554 passed, 0 failed, 1 skipped.

Full EditMode suite (`unity-EditMode.Izc1Esaw.xml`): 6791 passed, 1 failed, 50 skipped, of 6842. The failure was `BossBarsApi14Tests.HoldsAndPoolsDoNotLeakAcrossBattleEndReloadClearOrMissedPromote`, which calls `LeastBytes` and answered 1376 B (a finalizer-sized burst) instead of 0. It had passed in the filter. Zeroing a window the private recorder did not see made the next window look clean, so `Judge` kept that one false count and the process-wide bytes. The bytes are left in place now, and a probe miss is this call only (`0cd51ec4d`).

Narrow re-run after that commit (`unity-EditMode.FMniobqp.xml`): 14 passed, 0 failed. That includes `LeastBytesStaysZeroWhileOtherThreadsAllocate`, `ALazyPathFirstUsedInsideTheWindowIsNotHiddenByTheNextWindow`, and `BossBarsApi14Tests.HoldsAndPoolsDoNotLeakAcrossBattleEndReloadClearOrMissedPromote`. Unity logged exit 0.

Full EditMode suite after `0cd51ec4d` (`unity-EditMode.755qveOT.xml`): 6793 passed, 0 failed, 50 skipped, of 6843, 161 s. Unity exited 0. The boss-bars test that answered 1376 B in the earlier suite passed. `ffxu-dev` was merged first (`b94fcaf19`, lake-polish only); nothing further to merge.
