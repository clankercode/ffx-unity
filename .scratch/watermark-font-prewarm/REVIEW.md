land with follow-ups

# Review of lane B494 watermark-font-prewarm (glm-5.4, medium)

Lane tip reviewed: `4b40f22e1` on `lane/watermark-font-prewarm`. Code after the review's fixes: `575a9f780`.
Lines below are at `575a9f780` unless they say "lane tip". Worktree: `watermark-font-prewarm`.

## Merge

`e69da95be` merges `ffxu-dev` (`6547d9b57`) into the lane. It was clean: no conflicts, nothing to resolve,
nothing dropped. `ffxu-dev` has no commit the branch lacks.

## Verdict

The lane does what the brief asks, and its live numbers agree with the code: the frame a watermark is placed
went from 20-23 ms to 6.6-14.3 ms of main-thread work, and the watermark's own draw costs 0.05 ms and 0 B.
The review found five defects. None is on the path the bundled boss bars take; each is an edge of the new
bookkeeping. All five are fixed here, in their own commits. Three were fixed after a failing test, one after a
failing test held back on purpose, and two have no EditMode test (said so below). What is left is follow-ups.

## The brief's questions

**Per-frame cost and allocations.**
- No mod declares a watermark: `WarmWatermarkFonts` (`ModHudView.WatermarkWarm.cs:100-149`) skips an empty
  text list, `StepProbes` returns at two field reads, and `PrepareWatermarkLabel` (`:176-241`) skips each
  non-watermark at `!t.Watermark`. That is a flag check per text, nothing allocated.
- Warm-up finished: each declared watermark costs a font lookup, two string compares (its case caches) and one
  character-table lookup per character of its text, upper and lower form. No allocation: the budget test below
  measures 120 calls at 0 B.
- Classic: the lane's code has no branch on the look, so the path and the cost are the same. By reading; no
  Classic run was made.
- LINQ, closures, boxing, string building: a search of the lane's 908 added lines finds none in the per-frame
  path. Strings are built for the warm report (once per font and warm-up), for a probe's report (once per probe)
  and in the self-test's report.

**Budget.** `ModHudView.WatermarkWarm.cs:132-137`: the clock is read when a character is about to be added. The
first such read sets the deadline, each later one is compared with it, so a frame can run past 0.75 ms by one
character's add and no more. The first character is never timed, so every declared watermark gets warm. A
character the asset cannot take is remembered (`ModFontRegistry.cs:203-219`, `WatermarkMissing`) until
`ClearCache`, and the scan does not ask for it again (`WatermarkWarm.cs:131`).
Test: `TheWarmUpReadsItsClockForEveryCharacterAndStopsAtItsBudget`, with a clock that moves 1 ms per read: one
character a frame, 15-17 in all (the test's range); a clock that stands still adds all of them in one frame; '中'
in cinzel is tried once and 120 later calls add nothing at 0 B. The lane's own budget test allows any number of
slices from 1 to the character count (`BossBarsApi14Tests.cs:2379`), so it did not tell a per-character clock
from a per-frame one.

**The gate** (`ModHudView.WatermarkWarm.cs:416-479`, used at `:208-217`).
- It cannot wait for ever: `PatienceFrames` is 90.
- The player never sees the label: it is drawn once at opacity 0.0025 and put away (`display: none`) on the
  next frame. Test: `APreparedLabelIsDrawnOnceAtThePrepareOpacityThenPutAway`.
- It resets: a mod reload makes new models, so new word states, unprepared; the old label is released (fix 1b);
  a wait nobody holds is dropped (fix 2). A text, font or uppercase change is seen at `:187-189` and the word is
  prepared again. A language change is a text change. A room or battle change keeps only what is meant to be
  kept (one asset per font, the word's own label) and the gate looks at the last three frames only.
- The first real draw takes the prepared label: the word's own, and only while its text and font still equal
  the model's (`ModHudView.cs:2029-2033`). Size, spacing, colour, position and outline are written from the
  model when they differ, so no old size or colour is kept.

**Lifetime.** One font asset per font, destroyed in `ModFontRegistry.ClearCache()` (`ModFontRegistry.cs:131-153`),
which `ModHudView.Dispose()` calls; the player's caller is `ModRuntime.cs:673`. The unseen label is a pooled UI
Toolkit element with no render texture or material of its own: kept for its word, free when the word goes
(fix 1b), dropped with the pool on `Dispose()`. Ten reloads in a test make one label and one asset in all, and
`Dispose()` leaves no asset.

**Threading.** Everything runs from the view's tick: no Task, thread, async, Parallel or job in the lane's code.

**The lane's tests.** I read the seven (five in `BossBarsApi14Tests.cs`, two in `BossBarsHitchLineTests.cs`) and
did not run them against the tree without the lane. Each asserts a counter or a label state the lane added, so
each fails there by compiling or by its assertion; that is from reading, not a run. The gate test is a plain test
of the gate class and passes here.

## Findings and fixes

| # | Where at the lane tip | What was wrong | Test | Fix |
|---|---|---|---|---|
| 1a | `ModHudView.cs:2013-2030` | `PlaceLabel` took the first free label with the same text and font. Two watermark words with one text were prepared on one label: the second was marked prepared without a label of its own, so its first real draw made one on a visible frame. | `TwoWatermarksWithTheSameWordAreEachPreparedOnTheirOwnLabel` (red: 1 label, expected 2) | `7fccdd24e` |
| 1b | `ModHudView.cs:318-320`, `:2699` | With 1a's fix the link between a word and its label needed two more rules. A word that is gone (each reload makes new models) kept its label reserved: every reload made one more label that nothing used (about 61 KB each, by the preparation's own measure), up to the pool's 256. And after `Attach()` built new layers the old word states still said "prepared", so no word was prepared again. | `AReloadDoesNotKeepTheOldCopiesPreparedLabelFromTheNewCopy` (red: reload 1 made 2 labels, expected 1) | `575a9f780` for the reload; the re-attach half is in `7fccdd24e` (`ModHudView.cs:325-331`) with no test |
| 2 | `ModHudView.WatermarkWarm.cs:95`, `:414-435` | The gate counted its patience on every frame, whether or not a word still waited. A word drawn for real before its preparation left its count behind, so 90 frames later the next watermark was prepared at once, on any frame. | `AWaitNobodyHoldsIsDroppedAndTheNextWordWaitsAfresh` (red: waited 95, expected 0) | `b9d6a2800` |
| 3 | `ModHudView.WatermarkWarm.cs:172-176` | A watermark that counts (`use_count`) was prepared for its text, which is never drawn: one blurred draw and a label for nothing. | `ACountWatermarkIsNotPreparedAsItsTextButItsDigitsAreWarmed` (red: 1 prepared, expected 0) | `787999363` |
| 4 | `ModHudView.WatermarkWarm.cs:340-341` | The first-draw log line printed `\FINAL FORM"` for `"FINAL FORM"`. | None: a log line | `bd19e334f` |
| 5 | `ModHudView.cs:3451-3465` | `Dispose()` did not release the two probes' recorders, and a probe still counting went on after the view was gone. | None in EditMode: probes start only in play mode (`:282`) | `16fb9dfed` |

How fix 1 works (`ModHudView.cs:2026-2076`): a word state holds the label prepared for it, and the label holds its
word. `PlaceLabel` takes the word's own label first. Another watermark word leaves a reserved label alone unless
the pool is full. A label of any other kind takes any free label, as before, so the existing test of a label
switching between a watermark and a normal draw keeps its meaning.

## Evidence

All runs with the brief's filter (`check-test-filter`: ok, 2 classes). Logs in `.scratch/watermark-font-prewarm/review/`.

| Run | Tree | Result |
|---|---|---|
| Red | `b3cb6f473` | 423 tests, 419 passed, 4 failed: 1a, 2, 3 for their bugs, and the budget test for a fault of its own (it never ticked the view). `unity-EditMode.jO1USbgE.xml` |
| B: fix 1 without the reload half | `16fb9dfed` | 424 tests, 423 passed, 1 failed: the reload test, as meant. `unity-EditMode.I8R22K5s.xml` |
| Final | `575a9f780` | `tools/unity.sh check`: "FFXU compile ok". EditMode: 424 tests, 423 passed, 0 failed, 1 inconclusive. `unity-EditMode.vvMfX0jL.xml` |
| The inconclusive one alone | `575a9f780` | Passed. `unity-EditMode.YRAxFiAu.xml` |

The inconclusive test is `FFXU.Tests.ModdingTests.AModLoopingOnAHostCallIsStoppedOnceItsHostCreditIsSpent`. Its
body passed (0.77 s). Its after-test guard marked it because the real `settings.json` changed while a live FFXU
player was running (PID 1969613, started 22:01 AEDT, the file written 22:15). That player is not this lane's and
was not touched; the guard cannot tell a test's write from the player's own save, so it was rerun alone.

Review commits, oldest first: `a4d88bc1c` (red tests and seams), `b3cb6f473` (seams public: FFXU.Modding has no
`InternalsVisibleTo`), `fe0e632c6` (the budget test ticks the view; ten reloads), `7fccdd24e`, `b9d6a2800`,
`787999363`, `bd19e334f`, `16fb9dfed`, `575a9f780`.

## Follow-ups (not fixed here)

1. The re-attach half of fix 1 has no test. The player's `Attach()` is private and needs the live UI document;
   a test wants it split into "find the root" and "build the layers".
2. A watermark that counts now gets no prepared label at all (fix 3 stops only the wrong one). Its digits are
   warm, but its own label is still made on its first visible frame.
3. The probes and the per-watermark log lines are always on in the player: two recorders and a line of some 600
   characters per preparation and per first draw. Cheap, but it is diagnostics in a release build.
4. The preparation places the label at `x` (`ModHudView.WatermarkWarm.cs:224`); a text with a suffix is drawn at
   `drawX` (`ModHudView.cs`, the real draw's `PlaceLabel`). The first real draw then moves the label. Style
   writes only; not measured.
5. The gate's patience now counts only the frames in which a word asks (fix 2). A word that asks on and off in a
   game that never has three quiet frames waits until it does.
6. The warm scan is a table lookup per character per frame for as long as a watermark is declared. Fine for a
   few; a mod with many long watermark texts pays for each. A per-text "warm" flag would end the scan.
7. `private PrepareProbe _probe;` (`ModHudView.WatermarkWarm.cs:94`) is not used.
8. The lane's own: the blur's first draw costs some 10 ms wherever it falls; the ~64-67 KB and the 4.98 MB that
   are not the watermark's.

## Implementer quality

Good: the cause was measured and split (the font's glyphs against the label's first blurred draw), and the
report says plainly which allocations are not the watermark's. The design fits the game: mods declare before
they show, so a few characters a frame and one unseen draw on a quiet frame cost the player nothing visible.
The per-frame code allocates by construction, not by luck, and `--no-watermark-prepare` leaves an A/B switch.

Missed: the label was found again by "first free label with this text and font", which holds for one word and
one attach only, and nothing tracked the label across a reload or a re-attach. The gate counted time for words
that had stopped asking, and `use_count` was not considered. `Dispose()` forgot the probes. The budget test
could not tell a per-character clock from a per-frame one.

## Not verified

- No player run was made, and none is needed for this review: the gate, the probes and the A/B switch are
  play-mode code and were read; their live behaviour rests on the lane's logs.
- Classic has no run.
- Fixes 4 and 5, and the re-attach half of fix 1, have no test (reasons above).
