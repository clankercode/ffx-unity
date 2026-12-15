ready 110b8ce29

## Cause
No line of `MessageView` allocates. In the editor `AllocCounter` is Boehm's total for the whole process, and the
bytes are Mono's **finalizer thread**: about 15 small objects (1344 B most often, 1440 B seen 3 times) each time a
collection begins. A collection begins inside whichever allocation crosses the heap's limit, the test's own set-up
included, and the burst lands 0-130 us later, inside the window that follows. So it needs a collection just before
a window.

Confirmed:
- 144,000 bracketed frames (counter read before and after `Tick`): 0 moves with no collection nearby.
- The unchanged test beside a thread that allocates: FAILED, `But was: 218624`.
- The test's sequence 3000 times with garbage before each run: 90-100 of 9000 windows read 192-9360 B; with the
  sampler on this thread, 95 hit windows and 0 blocks on this thread in every one.
- Scheduler runtime over the hit windows: Finalizer +100.8 us, main thread +65.9 us, others <= 2.1 us.
- After the fix: the test ignored 1344 B of other threads in the final full run, `ModHostApi15OverkillTests`
  192 B in filter run 1; both failed before.
- A whole-suite census saw no spontaneous hit in 164 windows.
- Warm-up shorter than a lazy path, wall clock, state left by earlier tests: none in these windows.

## Fix (tests only)
`Allocations.LeastBytes`: the per-thread sampler runs beside the counter; bytes count only when this thread
allocated; least of 3 windows. Two tests cover both rules.
`AMessageLineIsTheSameInBothLooksThroughF7` uses it; the new `AMessageLineIsTheSameWhileAnotherThreadAllocates`
runs the same frames beside an allocating thread (fails first: 223744 B through the counter alone).
All other `AllocCounter.Since` windows converted: ArenaTests, AutoInputRunTests (2), CharacterPoseTests (3),
CharacterTextureAnimationTests, EffectAllocTests (7), FlickerLightRuleTests (2), FloatSortTests (2),
GameInputSpeedTests, IntroSkipHintTests (2), LocalizedAssetsTests (2), MirrorWindingAndAirshipPortraitTests (3),
ModHostApi15OverkillTests, RagdollTests (2), ResultsGearRowsTests, StatusTintTests (2), SubtitleScaleTests,
TutorialMachinesTests, WarpWaitTests (2). Planted checks stay (BlitzTests, WarpWaitTests, BattlePopLingerTests,
AllocCounterTests). `AllocCounter`'s sources are untouched.
Known limit: R1 saw a stray sampler 1 in 3 of 4500 empty windows beside a non-stop allocating thread; least of 3
covers it.

## Tests
Filter `"MessageView|Blitz|Subtitle|Alloc"` 5 times: 217 tests, 214 passed, 0 failed, 3 skipped each.
Full EditMode: 4241 tests, 4203 passed, 0 failed, 38 skipped.

## Live log
No player run: no product code changed.

## Checks
`tools/unity.sh check` ok; privacy clean; settings asset restored; nothing pushed.

## Left in `.scratch/alloc-flake/`
`evidence.txt`, `final-summary.txt`, `final/` (six results files), `final-check.log`, `PROMPT.md`.
