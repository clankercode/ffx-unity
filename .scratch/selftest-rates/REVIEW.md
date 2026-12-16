land with follow-ups
reviewed head dfabdf192

# B467 selftest-rates: review

Lane `selftest-rates` (branch `lane/selftest-rates`), reviewed by GLM (glm-5.4, medium), text only. The lane reported
ready at 995e22cd8 (report 51aad1103); `git diff ffxu-dev...51aad1103` is what was reviewed: `SelfTestRates.cs` (new),
one line in `SelfTestExit.cs`, `SelfTestRatesTests.cs` (11 tests), two tests more in `QuitCodesTests.cs`, one bullet in
`docs/dev-tools.md`.

The review's commits, on top of the lane's: 3cd698089 (fix 1 and its two fail-first tests), efca28b97 (five tests for
the meter's edges and a hostile log handler), 1824a7e31 (fix 2 and its fail-first test), dfabdf192 (one test comment
made exact). This file is the commit after them.

## Findings and fixes

### 1. Checks that start with a flag of their own kept no readings (fixed: 3cd698089)

The meter decided "this is a check run" by Boot's `SelfEndingFlags` and `--selftest-firstrun` only. Eight checks end the
player through `SelfTestExit.Quit` but start with another flag, so a failing run of each said
`ffx selftest rates: not measured (this run kept no readings)`: `--look-test`, `--screen-bench`, `--fx-sandbox`,
`--setup-sea-stills`, `--farplane-probe`, `--falling-water-probe`, `--shadow`, `--loading-check`. These are benches and
probes that run for minutes, where a starved box is most likely. The report's note 5 called them "runs that are not
self-ending"; they are.

Two censuses of the source found it; both are kept (Evidence).
- Start-up hooks (`review/census.py`): 171 `[RuntimeInitializeOnLoadMethod]` hooks add a component that can end the
  player through `SelfTestExit.Quit(` (the hook's file, or the file of the component it adds, says the call). The red
  run of the new guard test, on the lane's rule, listed five that read no flag the meter knew: LookTest, FarplaneProbe,
  SetupSea, ShadowHarness, FallingWaterProbe.
- Quitting files (`review/quitters.py`): 190 files call `SelfTestExit.Quit(`. On the lane's rule 8 of them read no flag
  the meter knew: the files of six of the checks above (all but the FX sandbox and the loading check) and two that are
  no check of their own (`Boot.cs`, `BootSelfTest.cs`). The FX sandbox and the loading check did not show there,
  because their files also read a flag the old rule took for a check (`shot-dir` in the FX sandbox,
  `selftest-load-hold` and its kind in the loading screen): the blind spot of a file-level census, and the reason the
  guard test looks at what starts a check.

Fix: `SelfTestRates.IsCheckRun` now takes `BackgroundPolicy.IsCheckRun` (Boot's list, `BackgroundPolicy.CheckFlags`,
`LoadingScreen.PictureFlags`: the rule the background-power policy already has for "a check run") and five flags of
their own. A player's own launch has none of them. The bullet in `docs/dev-tools.md` says so.

Tests that failed first, on the lane's code (`red-review`: 19 ran, 17 passed, 2 failed):
- `ChecksThatStartWithAFlagOfTheirOwnKeepReadingsToo`: nine flags that start a check are check runs (`--look-test`
  was the first to fail), five that do not are not.
- `EveryCheckAStartUpHookStartsIsMeasured`: a source scan that keeps the class whole. Every start-up hook that adds a
  component, where the hook's file or the added type's file calls `SelfTestExit.Quit(`, must read a flag the meter
  knows. It failed listing the five hooks. It also asserts that the scan saw more than 150 hooks.

### 2. Fix 1's prefix match ran the meter in an ordinary run (fixed: 1824a7e31)

Fix 1 matched the five own flags by prefix, like Boot's list. `--shadow` then took every flag that begins with it:
`--shadows-keep-cards`, `--shadows-sun=...`, `--shadows-batch`, `--shadows-hair-casts` (developer options for an
ordinary run) and `--shadow-cost`, `--shadow-walk` (options of the shadow self-test, which `--selftest-shadows`
starts). Such a run is no check, but the meter ran in it: against "never in a normal player", and nothing visible,
since only a failing `SelfTestExit.Quit` writes the line. The five are now read whole, alone or with a value, which is
how the player reads a flag (`GameSettings.Flag` matches `--shadow` exactly; `GameSettings.Arg` reads
`--loading-check=DIR`).

Test that failed first (`red-review-2`: 19 ran, 18 passed, 1 failed):
`AFlagThatOnlyBeginsWithAProbeSNameIsNoCheck`, on `--shadows-keep-cards` (expected False, was True).

## The four checks

1. **Only in check runs; nothing allocated per sample; never throws or delays the quit.**
   - Read: `Install()` runs after scene load in every player and starts the coroutine only when `IsCheckRun` is true and
     `GameHost.Instance` exists. Tests: `OnlyACheckKeepsReadings` (no arguments, `--look=classic`) and the negatives of
     the two rule tests.
   - Allocation: one coroutine wake a second with one reused `WaitForSecondsRealtime`, into a fixed ring of 12 readings.
     `ASampleAndItsQueriesAllocateNothing` passes: the `Allocations.None` recorder over 40 samples (three turns of the
     ring) and the two queries.
   - Never throws or delays: `SelfTestExit.Quit` sets `Environment.ExitCode`, then calls `SelfTestRates.LogFailingRun()`
     for a non-zero code, then `Media.MovieView.Quit(exitCode)`. The code is fixed before the line, and the check's own
     FAIL line is written before that. `LogFailingRun()` wraps the clock, frame and update reads and the formatting in
     one try/catch, and notes `_logged` before logging: a failure is said in the line (`not measured (<exception>)`),
     once per process. The lane's `QuitCodesTests` guard this order, and that `MovieView.Quit(` with a failing code is
     asked nowhere else under `Runtime/`.
   - What could throw inside the catch: a log handler. Measured in EditMode: an exception thrown by an
     `Application.logMessageReceived` handler does not come out of `Debug.Log`.
     `AHostileLogHandlerDoesNotKeepTheFailingLineFromBeingWritten` holds that. Not measured in a built player.
   - Delay: one native call, `ffxu_snapshot_update`, which takes the snapshot's short pair mutex to read the newest
     update number (-1 without a game, -1 on a poisoned lock). Once a second, and once more at the quit.
2. **The prefix is no verdict.** `ffx selftest rates: ` matches none of the tools' patterns: `tools/release.sh` (lines
   375, 376, 404, 411, 446 anchor `^ffx selftest: PASS|FAIL`; line 398 `^ffx selftest(: | ops-cameras(-quick)?: FAIL)`),
   `tools/refs.sh`, `tools/refs-manifest.py`, `tools/repeat-run.sh`, `tools/sweep.py` (all `ffx selftest:` with the
   colon), `tools/xleft.sh` (no verdict grep), `tools/log-scan.py` (an exception head must start the line), and the
   player's own `MovieView.IsFailVerdict` (it needs `FAIL` as a word; the lane's test says the line is no verdict).
   `tools/land-batch.sh` is not in the tree. The line comes after the check's FAIL line, so "the first
   `ffx selftest: ` line of the log" is still the check's.
3. **Ring and rate arithmetic.** Zero samples: `WithoutReadingsTheLineSaysSo`. One sample:
   `ARunThatEndsInItsFirstSecondNamesThatSecond`. Wrap-around: the lane's 960-step test and the 40-sample allocation
   test. Time going backwards: `AClockThatGoesBackwardsKeepsNothingAndNamesNoNegativeRate` (a reading before the last
   is not kept; a query before the first reading says zero over zero seconds). Paused game:
   `APausedGameShowsItsFramesAndNoUpdates` (the wait is real time, so readings go on under `Time.timeScale` 0). Also
   NaN, infinity and counts past their range (`OddReadingsThrowNothing`), and an update number that begins again at a
   load (the lane's two tests). All held on the lane's code as delivered: the five new tests passed on their first
   run; no fix was needed.
4. **IL2CPP-safe.** By reading; no IL2CPP build was made. No reflection (the one `GetType()` is on a caught exception,
   for its name), no generic method and no generic virtual call (the meter is a sealed class with a plain struct), the
   coroutine is a non-generic iterator, the start-up hook is a private static method as other hooks in the tree are,
   `FormattableString.Invariant` and `string.StartsWith(string, StringComparison)` only.

## Checks run

`tools/unity.sh check`: `FFXU compile ok`, no `error CS`, on the last three heads (efca28b97, 1824a7e31, dfabdf192).

`tools/unity.sh test EditMode "SelfTestRates|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`,
one Unity job at a time:

| Run | Tree | Result |
| --- | --- | --- |
| red-review | the lane's code and fix 1's two tests | 19 ran, 17 passed, 2 failed |
| green-a | and fix 1 | 42 ran, 42 passed |
| green-b | and the five edge tests | 47 ran, 47 passed |
| red-review-2 | and fix 2's test, the rule still by prefix | 19 ran, 18 passed, 1 failed |
| green-c | and fix 2 (the tree of 1824a7e31) | 48 ran, 48 passed |

green-c by fixture: SelfTestRatesTests 19, QuitCodesTests 9, SelfTestRetapGuardTests 8, FloatSortGuardTests 2,
AllocationWindowsRuleTests 1, UiOrderTests 9. The last commit (dfabdf192) changes one test comment after green-c; the
compile check ran on it.

One compile error in the review's own first green run, before any commit: `BackgroundPower.IsCheckRun` does not exist
(the rule is in `BackgroundPolicy`, a static class in the same file). Fixed, rerun.

## Follow-ups

The report's three, kept:

1. A run that the run tool ends at its limit (`tools/xleft.sh --timeout`, exit 124) has no FAIL line and no rates
   line, because the player never quits itself: that is where a starved box is worst. The tool could print the last
   frame count of the log, or ask the player to quit. Not this lane's tool.
2. "Since start" begins at the after-scene-load callback, about 0.3 s after the self-test's own start, so a 5 s
   timeout reads "over 4.7 s". The line states the real window. B456 follow-up 2 (timeouts that count game updates) is
   the fix for the class.
3. At 2 fps the once-a-second wake waits for the next frame, so readings space out to about 1.5 s and the recent window
   read 10.5 s. The window is printed.

The report's notes, kept: a flag given with a space (`--selftest-timeout 5`) is not read, the player reads
`--flag=value` only (a "no value read for this flag" warning would save the next lane a wasted run); `updates/s` is 0
until the game runs. Its note 5 is corrected by fix 1; the runs that still keep no readings are a plain launch and the
boot check, next.

The review's:

4. The boot check (`-batchmode -quit` without a self-ending flag, `Runtime/Boot.cs`) quits through `SelfTestExit.Quit`
   two frames in when the game host never started, with 1 when the game failed to start. It keeps no readings, and its
   line says `not measured (this run kept no readings)`. As it should be; said so the next census knows it.
5. The guard test sees a check that a start-up hook starts by adding a component. A check started another way (the
   loading check, from the loading screen) is on the list by hand. A check whose files also read a `--selftest...` or
   `--shot...` flag passes the guard by that flag, whether or not the flag starts it (the FX sandbox reads `shot-dir`).
   After adding a check, run `review/quitters.py` beside the tests: today, of the 190 files that call
   `SelfTestExit.Quit(`, two read no flag the meter knows (`Boot.cs`, and `BootSelfTest.cs`, which GameHost starts on
   `--selftest`), both as they should be.
6. No player ran the widened rule (the prompt asked for none), and no IL2CPP build was made. The first build that ships
   it should be tried with one failing check that starts with a flag of its own, and show its rates line after its FAIL
   line. The first IL2CPP build should show the line for any failing check.
7. The three shared lists (Boot's `SelfEndingFlags`, `BackgroundPolicy.CheckFlags`, `LoadingScreen.PictureFlags`) match
   by prefix inside `BackgroundPolicy.IsCheckRun`. That is their rule, not this lane's; the flags that share a prefix
   are the checks' own options.

## Evidence

Not tracked, in this worktree's `.scratch/selftest-rates/review/`: `steps.sh` (each step OK or FAIL, the results XML
copied), `census.py` and `quitters.py` with their outputs for the lane's rule and the final one (`*-lane.txt`,
`*-final.txt`), and per run `.log`, `.xml`, `.txt`, `.pid`: `red-review`, `green-a`, `green-b`, `red-review-2`,
`green-c`, `final-check`, `final-check-2`, `final-check-3`. Removed: a temporary copy of the test file, the one-off
experiment test (its result is held by the hostile-handler test), and two census outputs in `/tmp`.
