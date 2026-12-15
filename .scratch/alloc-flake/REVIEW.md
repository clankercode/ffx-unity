land with follow-ups
reviewed head aedf58782

# Review of lane B367 alloc-flake (review and fix, glm-5.4, medium)

The lane was 28 commits behind, so ffxu-dev was merged first (dc9a4e57d; no file was touched by both sides).
Everything below is under `unity/FFXUnity/Assets/FFXU/Tests/EditMode/`. No product code changed, no player run.

## Verdict in one paragraph

The helper works for the message line and it can fail, but as committed `LeastBytes` hid a real allocation on the
test's own thread whenever it happened in fewer than all three windows, and eight other windows still read the
whole-process counter raw. Both are fixed here, each with a test that failed before it. The reported cause is half
right: the bytes are not `MessageView`'s, and that is proven. The finalizer thread is the likely source, but the
lane's evidence does not prove it, and "at the start of a collection" is wrong as stated.

## Findings

### 1. Least of three windows hid allocations of the test's own thread (important, fixed in 01759e06a)

`Allocations.LeastBytes` passed when any of its three windows read 0, and answered the least of the others. Every
window is a fresh run of the same body on the same objects, so whatever this thread allocates once (a lazy path
first taken inside the window, a static set up once, a list that grows once) is in the first window only, and the
clean second window answers 0. The old single window failed exactly these tests. That is the question of item 4,
and the answer is yes for every converted test that runs on continuing state.

Evidence. A plant of 15 x `byte[80]` (1440 B, the flake's figure) was put at the start of each of the lane's 37
windows in 19 files, two ways: in every window, and in the first window only.

- Committed helper (30 of the 37 sites ran): every-window plants failed 16 of 16 tests; first-window-only plants
  passed 12 of 14.
- Fixed helper (four runs, for the sites the first one did not reach): every planted window that ran failed its
  test, 18 with the plant in every window and 18 with it in the first window only.
  The last site (`AutoInputRunTests` 580, a plant in every window) failed on its own run too (2048 B), so all
  37 windows have failed a plant under the fixed helper: 19 with the plant in every window, 18 with it in the
  first window only.
- Diagnostic on the committed helper: "this thread allocates in the first window only (a lazy path first used
  inside the window): answered 0 B after 2 windows".

A site is not reached when an earlier planted window of the same test fails first. The file
`MirrorWindingAndAirshipPortraitTests.cs` holds two classes named after neither part of its name,
`MirroredPartWindingTests` and `AirshipPortraitTests`, which the first filters did not select. The eight windows
this review converted were not planted.

No converted test failed for a real allocation under the strict rule (see Checks).

### 2. Can the helper fail? (item 3: yes)

The plant runs above are the answer: every one of the 37 windows failed its test with a plant under the fixed
helper, in every style the lane converted (`Is.EqualTo(0)` on a long, `Assert.AreEqual(0L, ..)`, a best-of-several
loop, a threshold). The per-thread sampler is exact on the test thread: 0 misses in 75,000 measurements, including
after 72 MB of same-frame garbage and beside a thread that allocates without pause. Its stray count (1 on an empty
body) was 0 in 20,000 quiet windows and 5 in 20,000 beside that thread. The lane covers the stray with least-of-3,
which is what hid the allocations of finding 1; the fix covers it with a two-in-a-row rule.

### 3. The claim: "the 1440 B is Mono's finalizer thread at the start of a collection, not `MessageView`"

It proves the half the fix rests on. It does not prove the rest.

- Proven: the bytes are not `MessageView`'s and not the test thread's. In the editor `AllocCounter` is Boehm's
  `GC_get_total_bytes` for the whole process, every thread included (read from the disassembly; the brief's
  premise is wrong: `GC.GetAllocatedBytesForCurrentThread` reads 0 in the editor). The sampler read 0 blocks on the
  test thread in all 95 hit windows of the lane's run, and the frames pass beside a thread that allocates without
  pause.
- Supported, not proven: "the finalizer thread". The lane's proof is scheduler runtime per thread over the hit
  windows, but the raw files are gone, the lines in `evidence.txt` are transcriptions, and the units are ambiguous
  ("Finalizer +100.8 us" over 95 windows of about 100 us each). My own experiment supports it causally: right after
  a collection the hit windows hold exactly k x 4048 B in k moves, k being the number of finalizers I gave a
  4000 B allocation each, and the Finalizer thread was running inside 15 of 17 hit windows. In the other 2 the
  Timer-Scheduler and a thread pool worker were: other threads of the editor land bytes too.
- Wrong as stated: "at the start of a collection". Incremental collection is on in the editor (3 ms per slice, no
  parallel mark). The burst comes when a collection has finished and the finalizer thread is woken, not when it
  begins. The lane's own lines agree: "a collection began inside 0 hit windows".
- Not verified: "about 15 small objects, 1344 B most often, 1440 B seen 3 times". Only the transcriptions carry the
  count and the sizes. My attempt to count the baseline bursts (explicit collections for 12 s) saw too few, 41 and
  38 collections with 1 to 2 hits from other threads, to confirm or refute it.

### 4. Eight windows were not converted (important, fixed in aedf58782)

`REPORT.md` says "All other `AllocCounter.Since` windows converted". That is true only for the `Since` form. Five
windows in `BossBarsApi14Tests` and three in `HudAnimAvoidanceTests` still read `AllocCounter.TotalBytes()` before
and after (`TotalBytes() - before`), so the flake the lane fixed for the message line can still fail them in the
same way. They were written before the counter had `Since`.

### 5. Cosmetic (fixed in 7a15aaf6f)

In three files the conversion kept the old indent on the first statements of a window, four columns too deep.

### 6. Notes, no change

- Recorder facts for whoever touches the helper: `sampleBlockCount` is readable only after `enabled = false`
  (reads while enabled are stale), and `CollectFromAllThreads()` before enabling floods the count (17,752 of
  20,000 windows read 1).
- `LookTests` has three tests on Unity's `Is.Not.AllocatingGCMemory()`, which counts every thread as well. They
  are skipped in batch runs, so they did not flake here.
- One editor crash in this review was caused by my own diagnostic (a call into a Boehm data symbol), not by
  anything in the tree.

## Fixes (each its own commit)

- dc9a4e57d lane(alloc-flake): merge ffxu-dev (item 1).
- 01759e06a lane(alloc-flake): LeastBytes answers an allocation in any window. New rule: a window in which this
  thread allocated is the answer, the least of two in a row; a window with nothing on this thread does not count; a
  clean window ends the run; one extra window judges an allocation in the last ordinary window. A single count is
  forgiven only when the next window shows another thread's bytes and none of this thread's. Tests: a lazy path
  first used inside a window, and an allocation in two of three windows (both fail on the old helper), plus
  `TheRuleOnPaper` for every case of the rule. Fails before: finding 1's plants.
- 7a15aaf6f lane(alloc-flake): dedent over-deep LeastBytes bodies (finding 5).
- aedf58782 lane(alloc-flake): last raw allocation windows use LeastBytes. The eight windows converted. New rule
  test `AllocationWindowsRuleTests.EveryZeroAllocationWindowGoesThroughLeastBytes` reads every EditMode source:
  a read of `AllocCounter.TotalBytes()` outside a `LeastBytes` window is allowed only for eight listed files, each
  with a count and its reason (an availability probe or a planted allocation). Fails before: it listed the sixteen
  raw reads of finding 4.

## Checks at aedf58782

- `tools/unity.sh check`: FFXU compile ok (quick compile unavailable after the merge, so through the editor).
- `tools/unity.sh test EditMode "MessageView|Blitz|Subtitle|Alloc"` twice: 236 tests, 233 passed, 0 failed,
  3 skipped (the three `LookTests`), both times.
- One run over the classes that use the helper: 580 tests, 577 passed, 0 failed, 3 skipped. Its filter missed the
  two classes of `MirrorWindingAndAirshipPortraitTests.cs`; on their own they are 17 tests, 17 passed.
- Privacy check clean before each commit; settings assets and `Packages/` had nothing to restore.
- Not run by this review: the full EditMode suite (the lead's post-land check covers it). The lane's full run was
  on 110b8ce29, without these changes.

## Follow-ups

1. `LookTests`: three `Is.Not.AllocatingGCMemory()` tests are the same flake class when they run. Convert them or
   leave them skipped.
2. The test-writing notes should say that in the editor `AllocCounter` counts every thread, and that a window that
   must allocate nothing goes through `Allocations.LeastBytes` (the rule test now enforces it). The brief of this
   lane says "this thread only".
3. `Allocations.LeastBytes` and `OnThisThread` leave the `GC.Alloc` recorder disabled and filtered to the calling
   thread when they return (R1 behaviour). Restore what was there before.
4. A test whose body has a one-time allocation must warm it before the window; under the strict rule the first
   window answers it. `SubtitleScaleTests` keeps an outer `before` that is now only an availability probe.
5. Two cases the rule still gets wrong, both needing another thread's bytes right next to the window: a real
   one-block allocation in one window is forgiven when the next shows other threads' bytes and none of this
   thread's; a stray single count beside other threads' bytes, then a clean window, fails the test (the message
   names the bytes). A count of two or more always stands.

## Left in `.scratch/alloc-flake/review/` (never committed)

`diag-A.txt` to `diag-D.txt` and `diag-run*.log` (the diagnostics of finding 3), `plants-S.log`, `plants-H.log`,
`plants-R1` to `plants-R4` and `plain-R3` with their results files (the plant runs of findings 1 and 2), `plant.py`
(37 sites, `apply` / `revert`) and `trim.py`, `class-run1.xml`, `final-run1.xml`, `final-run2.xml`,
`final-check.log`, the diagnostic test's source `ReviewDiagB367Tests.cs` (deleted from `Assets`), and the helper
scripts `quickc.sh`, `csync.py`, `run.sh`, `report.py`, `scan.py`.
