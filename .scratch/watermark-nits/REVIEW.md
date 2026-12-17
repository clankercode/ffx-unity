land with follow-ups
reviewed head 5b82658e5

# B521 watermark-nits: review (glm54, medium)

Lane head d3d7408f5 (report 38761092f), which had merged ffxu-dev as 1cc9eaee5. Reviewed the B494 follow-ups 1-7 and
then fixed what was wrong, one commit per fix. Evidence: `.scratch/watermark-nits/review/` (logs, XML copies, the
chain scripts `chain1.sh`/`chain2.sh`, `redA.patch`, `redb.py`); slot waits in `.scratch/build-waits/watermark-nits.md`.

## Findings

### 1. Items 1-7 against the B494 review

| item | what B494 asked | verdict |
|---|---|---|
| 1 | a re-attach after a mod reload rebuilds layers under the live root | does it; the test skipped that path (fixed) |
| 2 | a counting watermark prepares its digits, not its text | right; test added |
| 3 | the warm report logs only with `--watermark-probe` | right in code; test could not fail, docs stale (fixed) |
| 4 | a suffix label is placed where it is drawn | right; test added |
| 5 | warm-up patience capped; a word still draws after 90 frames | right; at any game speed (section 3) |
| 6 | the warm flag drops when the font cache is cleared | right; test added |
| 7 | a count's label is prepared for the number | right; test added |

Red check (question 1). The lane showed red at compile level only. I ran the section's tests against the pre-lane
behaviour in the two runtime files, as a commit on a scratch branch (`review-red-a`: the base 1cc9eaee5 plus the
runtime half of `redA.patch`, with the lane head's tests):

- 14 run, 11 failed at their assertions, 3 passed (redA3.log, redA3.xml). Failing:
  `ACountWatermarkGetsItsCountLabelPrepared` (prepared once, unseen: 1 expected, 0),
  `ACountWatermarkIsPreparedAsItsCountNeverItsTextAndItsDigitsAreWarmed` (1 expected, 0),
  `ACountWatermarkWhoseCountChangedIsStillFirstDrawnOnItsPreparedLabel` (prepared once: null),
  `AReattachedViewBuildsItsLayersAgainAndPreparesItsWatermarksAgain` (prepared
  again on the new layers: 2 expected, 1),
  `AWatermarkWithASuffixIsPreparedWhereItIsDrawn` (the first real draw does
  not move the label: x 472.28 expected, 404.95), `TheWatermarkDiagnosticsComeOnlyWithTheProbeFlag` (a "ffx
  mod-hud: ... watermark font warmed" line without the flag), `TheGatesPatienceIsBoundedSinceTheFirstAsk` (gate open:
  true expected, false), `AWordThatStopsAskingForThreeFramesDropsTheGateSAge` (age < 90 expected, 90),
  `AWarmWatermarkTextIsNotScannedAgain` (5314 B expected under 1714), `AWarmTextIsWarmedAgainOnceTheFontCacheIs
  Cleared` (6986 B expected under 3386), `AWarmWatermarkFlagAndTheGateAllocateNothingPerFrame` (1978 B expected under
  1678).

So eleven of the twelve B521 tests fail on the old code, each at its own assertion. The twelfth
(`AWarmUpThatHasGoneQuietKeepsNoFontBehind`) passes there for the wrong reason (the old code had no `_warmFonts`), so
it has its own red state: `review-red-b`, the lane head with only the lane's `WatermarkProbeEnabled &&` gating put
back and no `EndWarmUp`: 14 run, 1 failed, `AWarmUpThatHasGoneQuietKeepsNoFontBehind` (0 expected, 1 font
held; redB2.log, redB2.xml). The two older tests in the filter pass in both, as they should.

The first run of red A was hand-applied in the working tree (redA.log) before the lead asked for git-made states; it
was redone on the scratch branch with the same outcome (redA2.log; states made by `redA.patch` and `redb.py`), and
again after the test fixes (redA3.log).

### 2. Item 1 side effect: AttachForTest no longer disposes

- The lane's seam (`ReattachForTest()` with no root) built the layers a second time on a view already in a panel and
  skipped what `Attach()` does: the "already attached" check and `UiOrder.AddUnderGameUi`. The test passed without
  running the player's path.
- Fixed (dcd00407a): `Attach()` is `Attached ? true : FindHudRoot(out root) && AttachTo(root)`, and
  `ReattachForTest(root)` is the same `AttachTo(root)` behind the same `Attached` check. The test puts the layers
  under a real editor panel (`ModdingTests.ToastPanel`), removes them, and checks they are rebuilt under a second
  panel, placed by UiOrder, with the first draw on a freshly prepared label.
- Stale state, by reading and by that test: a real re-attach never disposed before this lane either (room change,
  mod reload and look switch all go through `Attach()`), so nothing changed for the player. `BuildLayers` resets
  `PreparedLabel`/`PreparedSrc` on every text and empties the label pools, so `_texts` keeps its per-text state and
  nothing points at an old label. The font cache is static and cleared by `ModFontRegistry.ClearCache()` (view
  dispose, Ui teardown), which also bumps the generation, so no stale warm flag.
- Not covered: `FindHudRoot` needs a live Ui; EditMode cannot run it.

### 3. Item 5 patience at x2/x4 and paused

- The cap counts rendered frames (`Time.frameCount`), not game updates: 90 frames = 1.5 s at 60 fps at x1, x2 and
  x4 alike. On a slow machine it is longer in wall time and still bounded. Paused frames count, so a pause cannot
  stretch it.
- Nothing is held back forever: the gate never delays a draw. A word that is not warm draws unprepared (as before
  B494); a warm one draws prepared. The cap only ends the warming.
- None shown before prepared: no change. The watermark was never hidden while it waited.
- A word that stops asking for three frames drops its age, so a word shown one frame in 90 is not starved
  (927e551bd, red in red A).
- Edge (follow-up): a word whose asking stops exactly at its 90th frame keeps `_age >= 90` for three frames.

### 4. Item 6 warm flag on font reload

- The flag is keyed `(font, text, useCount, generation)`; the generation bumps in `ModFontRegistry.ClearCache()`, the
  only path that replaces the watermark font assets (view dispose, Ui teardown). Test e969399c8, red in red A.
- Follow-up (a) was real: with probes off `_warmBusy` stayed true and `_warmFonts` kept one entry per font until the
  view was rebuilt. Small, but the report's "cleared on Dispose" was false. Fixed (0fd268510): `EndWarmUp()` clears
  both once the warm-up has gone quiet, and `Dispose()` clears them too.

### 5. Allocation

- `AWarmWatermarkFlagAndTheGateAllocateNothingPerFrame` (B133 `AllocCounter`, `Allocations.LeastBytes`): 120 warm calls
  0 B; the gate's note/arm/disarm over four patiences 0 B. `AllocationWindowsRuleTests` is in the green filter.

## Fixes (one commit each)

All on `lane/watermark-nits` after 1cc9eaee5. Runtime changes are in 1 and 5; 2-4 and 6-8 are tests and docs.

1. dcd00407a the re-attach test runs the player's attach (item 1; section 2): `Attach()` and
   `ReattachForTest(root)` share `AttachTo`, behind the same `Attached` check.
2. bd8987a77 a count that changes is first drawn on its prepared label (items 2 and 7; test).
3. 6a696f0e9 the suffix test checks that the suffix is drawn too (item 4; test).
4. 1121d3a44 the diagnostics gate gets a test that can fail (item 3): the identity `WatermarkProbeEnabledForTest`
   is gone; the test reads the log; `docs/dev-tools.md` says the lines come with `--watermark-probe`
   only, and how the gate counts its patience.
5. 0fd268510 a warm-up's bookkeeping ends with the probes off too (section 4): `EndWarmUp()` and
   `Dispose()` clear it; the file's header comments say the report is a diagnostic.
6. 927e551bd a word that stops asking drops the gate's age (item 5; test).
7. e969399c8 the warm flag drops with the font cache's generation (item 6; test).
8. b967cda64 the warm flag and the gate allocate nothing per frame (section 5; test).
9. 5b82658e5 three of the review's own tests were wrong (see Implementer quality, last paragraph).

## Checks

- `tools/unity.sh check`: check1 EXIT 1 (three typos in my new tests, fixed before any commit); check2
  `FFXU compile ok`, EXIT 0; check3 at 5b82658e5 `FFXU compile ok`, EXIT 0 (after a 23.5 min slot wait).
- `python3 -I tools/check-test-filter.py "BossBars|ModHud|ModFont|Watermark|Modding|QuitCodes|SelfTestRetapGuard|
  FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: ok, selects `BossBarsApi14Tests` (+524 lines, 63 tests).
- `tools/unity.sh test EditMode "<that filter>"` at 5b82658e5 (green2.log, green2.xml): 437 run, 437 passed,
  0 failed, 0 skipped, EXIT 0. The run before the test fixes (b967cda64, green.xml) was 437 / 434 / 3 failed.
- Red A and red B as in section 1 (scratch branches, deleted afterwards).
- Live (x-boss, hidden, player built from 5b82658e5 with `tools/unity.sh build linux64`, `tools/xleft.sh --host
  x-boss sync`; developer save only):
  - Run 1, `--selftest-boss-bars=boss --devsave=100 --battle=72,0,0 --mods --assume-focus`, no `--mute` flag,
    timeout 180 (live1-run.log): `ffx selftest: PASS (selftest-boss-bars: boss ok (classic=False, groups=1, bars=1,
    plates=0))`, exit 0, log-scan ok, and 0 `ffx mod-hud` lines in its 1,859 lines.
  - Run 2, the same with `--watermark-probe --boss-bars-phases` (live2-run.log): PASS through phases 2/3 and 3/3,
    exit 0, log-scan ok; 3 `ffx mod-hud` lines: "frame 542: watermark font warmed: Cinzel-Bold: 17 characters in
    17 slices (8.50 ms of glyphs, largest slice 1.00 ms); the asset took 0.38 ms and 40552 B", "frame 544: watermark
    label prepared: "FINAL FORM": 1.83 ms ..., 61392 B" and "frame 17457: watermark label first drawn after its
    preparation: "FINAL FORM": 0.03 ms ..., 0 B". Both hitch lines end their count with "watermark glyphs added by
    draws since the capture began 0"; phase 3/3 placed the word on +99 (7.3 ms of main work on that frame).
  - `tools/xleft.sh --host x-boss clean` emptied the run folder (345 MB).
- Slot waits (build-waits file): check1 28 min, chain1 check 11 min, check3 23.5 min, build about 55 min
  (02:29:56-03:25); the red and green runs under 3 min each.

## Implementer quality (muse-ember-1.1 trial)

Well:
- Items 2, 4, 5, 6 and 7 are compact and correct: the gate class is ~40 lines, the suffix x uses the draw's width
  formula, the generation check is one key field.
- Caught that the brief's test filter missed `BossBars` and said so.
- The report says what it did not test (probe lines live only, item 5 by reading) and that it made one commit.
- Three EditMode runs and one live run, with numbers.

Badly:
- One commit for seven items, against the brief; red at compile level only, so its tests were never seen failing on
  the old code.
- The item 1 seam tested neither `Attach()` nor UiOrder.
- The item 3 test asserted on an identity function (`WatermarkProbeEnabledForTest(asked) => asked`): it could not
  fail. Header comments and `docs/dev-tools.md` still said the report was always on.
- A B494 test was renamed to the opposite of what it checks ("IsNotPreparedAsItsText" now that the label is
  prepared).
- Its own follow-up (a) came with a wrong claim ("cleared on Dispose").

The review's own first green run failed three of its new tests, all test bugs (5b82658e5): the re-attach test
asked for the top of the panel tree, not for the layer root; the warm-held test expected quiet after three calls
where a call adds one frame's budget; the suffix assertion sat before the real draw that places the suffix.

## Follow-ups

1. `FindHudRoot` (live Ui only) has no EditMode test; the live run covers it.
2. The warm report and the probe lines can only be verified live: run 2 above shows all three, run 1 shows none.
   The "on" half of the `--boss-bars-phases` recorders is live-only too.
3. Gate edge: age >= 90 kept for three frames when a word stops asking exactly at its cap (harmless).
4. B494 review item 8 (outside this brief) is untouched.
5. A count that changes while its group is hidden is re-prepared on the same label; a per-second count costs one
   `TryAddCharacters` per change.
6. Later real draws may shift a word by the measured suffix width (within 60% of the estimate), by design.
7. The review's commits 1-7 were compiled at their end state only, not one by one.
