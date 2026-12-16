ready 995e22cd8

# B467 selftest-rates: report

Lane `selftest-rates` (branch `lane/selftest-rates`), GLM, text only. Commits: e515e4a8d (the change), 62f54139e and
995e22cd8 (merges of `ffxu-dev`: the first brought 28 commits with no overlap with the lane's files and compile +
EditMode were run again on it; the second brought seven `docs/lanes/briefs/*.md` files and nothing else, so the checks
at 62f54139e stand for 995e22cd8).

## What changed

One shared place: `SelfTestExit.Quit` with a non-zero exit code. Every self-test, bench and shot ends through it, so
every failing check now says how fast the player was running, right after its FAIL line:

    ffx selftest rates: updates/s 8.9, fps 64.9, over the last 4.7 s (and since start: updates/s 8.9, fps 64.9 over 4.7 s)

- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/SelfTestRates.cs` (new)
  - `RateMeter`: the arithmetic of the line, no Unity in it. A fixed ring of 12 readings, at most one a second;
    nothing is allocated after construction. The line gives the rates over the last 10 s (a run younger than that:
    over what it has, and says how long) and since start. A reading is the player's wall clock, Unity's frame count
    and the game's update number; an update number that begins again at a load is counted on, so no negative rate.
  - `SelfTestRates`: the meter of a check run. A callback after scene load starts one coroutine on `GameHost.Instance`
    with one reused wait object; it samples once a second. Only in a check run: `IsCheckRun(args)` is Boot's
    self-ending flags plus `--selftest-firstrun`, so a player's own launch runs nothing of this. `LogFailingRun()`
    writes the line once per process (a fallback's second failing quit does not repeat it) and never throws: what goes
    wrong there is said in the line.
  - The prefix `ffx selftest rates: ` is not `ffx selftest: `, so the release and sweep tools that grep for PASS and
    FAIL verdicts do not take it for one.
- `Runtime/SelfTests/SelfTestExit.cs`: `if (exitCode != 0) SelfTestRates.LogFailingRun();` right before
  `Media.MovieView.Quit(exitCode)`, plus the doc sentence.
- `Tests/EditMode/SelfTestRatesTests.cs` (new, 11 tests): the line for given readings (recent and whole, a short run,
  a run that ends in its first second, no readings, a culture with a comma decimal), the readings (once a second at
  most, ten seconds stay within reach, an update number that begins again), and when it is written (one line that is
  no verdict; only a check keeps readings).
- `Tests/EditMode/QuitCodesTests.cs` (2 tests more): a source guard that `Quit` writes the rates for a non-zero code,
  right before the hand-off to `MovieView.Quit`; and that `MovieView.Quit(` is asked nowhere else under `Runtime/`
  with a failing code (so no failing check can skip the line).
- `docs/dev-tools.md`: one bullet, "The rates line of a failing check", after the self-test stall rule.

Cheap, as asked: no allocation per frame (one coroutine wake a second into a fixed ring), no new MonoBehaviour, and
nothing runs outside a check run.

## Tests

- Fails first: against an empty stub with the same shape, filter `SelfTestRates|QuitCodes`: 20 ran, 8 passed, 12
  failed (all 11 `SelfTestRatesTests` and `AFailingQuitLogsTheRatesBeforeItHandsTheCodeOn`). The 7 existing
  `QuitCodesTests` and `MovieViewQuitIsAskedNowhereElseWithAFailingCode` passed there: they guard what already held.
- Green, before the merge (e515e4a8d): `tools/unity.sh check` says `FFXU compile ok`; the brief's EditMode filter
  (`SelfTest|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`): 111 ran, 111
  passed, 0 failed, 0 skipped.
- After the first merge (62f54139e): compile ok, no `error CS`; same filter: 111 ran, 111 passed, 0 failed, 0 skipped
  (`SelfTestRatesTests` 11/11, `QuitCodesTests` 9/9).

## Live runs

x-boss, hidden, one at a time, developer saves only; the player built from e515e4a8d.

| Run | Arguments | Exit | Lines |
| --- | --- | --- | --- |
| A | `--selftest-cutscene-skip --devsave=72 --selftest-timeout=5` | 1 | FAIL (timed out in phase 2), then the rates line above (8.9 updates/s, 64.9 fps over 4.7 s) |
| B | same, `--selftest-timeout=14 --fps-cap=2` | 1 | `updates/s 4.0, fps 2.0, over the last 10.5 s (and since start: updates/s 3.7, fps 1.9 over 14.6 s)`; the player's own cap check agrees: `fps cap 2 observed 2.0 fps (28 frames in 13.9 s)` |
| C | `--selftest-devsave --devsave=7 --assume-focus` | 0 | PASS, 0 rates lines: a passing run says nothing |

Run B is the case of the B456 review (a starved box, few frames a second): its line tells that apart from a hang at
once. Each of A and B has exactly one rates line, right after the FAIL line.

## Pictures

None: a text-only lane (logs above), and GLM reads no images.

## Cost

About 80 minutes of wall time (17:30 to 18:50): about 11 minutes waiting for the player build slot behind other lanes'
jobs, about 1.5 minutes to build the player, about 3.5 minutes of editor check and tests per tree, about 1.5 minutes
of live runs, and one wasted 90 s run (follow-up 4). Waits are in the main tree's `.scratch/build-waits/`. Tokens: not
measured here.

## Follow-ups and notes

1. A run that the run tool ends at its limit (`tools/xleft.sh --timeout`, exit 124) has no FAIL line and no rates
   line, because the player never quits itself. That is where a starved box is worst; the tool could print the last
   frame count of the log, or ask the player to quit. Not this lane's tool.
2. "Since start" begins at the after-scene-load callback, about 0.3 s after the self-test component's own start, so a
   5 s timeout reads "over 4.7 s". The line states the real window. B456 follow-up 2 (timeouts that count game
   updates) is the fix for the class and stays out of this lane, as the brief says.
3. At 2 fps the once-a-second wake waits for the next frame, so readings space out to about 1.5 s and the recent window
   read 10.5 s (run B). Right for reading; the window is printed.
4. The brief writes `--selftest-timeout 5` with a space; the player reads `--flag=value` only, so the first live run
   took the test's default timeout and ran to the tool's 90 s limit without a FAIL line. The same is true of any flag
   given with a space: a "no value read for this flag" warning would save the next lane the same 90 s.
5. Runs that are not self-ending (a plain `--devsave=N` launch, the boot check) keep no readings; if one fails it says
   `ffx selftest rates: not measured (this run kept no readings)`.
6. `updates/s` is 0 until the game runs (boot, a room load); `fps` still says whether the player draws.

## Owner check

Nothing to check: the player looks and plays the same, and the line appears only in the log of a failing check.

## Evidence

Not tracked, in this worktree's `.scratch/selftest-rates/`: `red-run.log/.xml/.txt` (fails first), `check.log` and
`green-run.log/.xml` (green before the merge), `build.log` and `sync.log`, `live-a.log/.out`, `live-b.log/.out`,
`live-c.log/.out`, `merge.log`, `merged-check.log`, `merged-run.log/.xml`, `merge2.log`. Run folders on x-boss and
x-left: removed (`tools/xleft.sh --host <box> clean --all` answers "Nothing on the box" on both). x-left was never
used.
