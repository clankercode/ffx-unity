land with follow-ups
reviewed head 377efd6d6

# B408 fps-ticks: review (glm-5.4, medium)

Branch `lane/fps-ticks`, worktree `fps-ticks`. The implementer's head is `7c1975f09` (work `5d1bbc46f`).
`ffxu-dev` was merged first (`1a0766a15`); seven review commits precede the merge and two follow, the last
code commit is `377efd6d6`, and this file is committed on top of it. Against the merge base the lane changes 21 files, +1340 and -46 lines.

## Verdict

Land with follow-ups. The tick counter export and the tick meter are right, and the card does what the brief
says. The review found five defects in the lane's code and one in its own screenshot flag; each is fixed in its
own commit with a test that failed first (the docs fix has none). Nothing open should hold the land.

## Check 1: native export `ffxu_snapshot_tick`. OK, one docs fix

- The header (`native/include/ffx_unity_core.h`), the export (`native/ffx-unity-core/src/abi/core.rs`), the C
  smoke test (`native/ffx-unity-core/tests/smoke.c`) and the C# import (`Interop/NativeMethods.cs`) agree on
  the name and the 64-bit integer type.
- A null game gives -1. `with_game` (`src/abi/mod.rs`) is a null check and a `catch_unwind`: no lock is taken.
- The export reads only `media::updates()`, one atomic load, and nothing else on the Unity main thread.
- The native README did not list the export beside `ffxu_snapshots`: fixed, `d1844c19c`.
- 24-36 ticks/s on a busy box: the meter's 1 s window test ran 10 times while the load average was 7 to 20 and
  stayed inside every time (30.00 eight times, 29.00 and 29.98 once each): `review/flake.out`.
- The plug-in built and installed from the reviewed code has 299 `T ffxu_` exports, `ffxu_snapshot_tick` among
  them; `NativeExportsTests` passes (1 of 1).

## Check 2: TickMeter. OK after fixes 1 to 3

- Windows are 0.25 s (`TickMath.WindowSeconds`), 240 of them in a ring, a minute at x1. The number is the rate
  over the half second before the latest reading.
- History at x1, x2, x4 and while paused: `FpsTicksTests` (36 tests, `RatesFollowTheGameSpeed` at 0 to 180
  ticks/s), and on screen at x1, x2 and x4 (check 4).
- Paused never red (`APausedGameNeverReadsRed`). A frozen counter while the game runs reads red
  (`AStallWhileRunningReadsRed`).
- The expected rate is `TickMath.ExpectedRate(speed) = 30 x max(0, speed)`. A bar is green at 80 % of it or
  more, amber from 50 %, red below.
- No per-frame allocation: the meter writes into arrays it allocates once, the plot into fixed-size buffers and
  the texts into caches; `AllocationWindowsRuleTests` passes. Not measured in a running player.

## Check 3: the card. OK after fixes 4 and 5

- 107x32 reference units: `FpsTicksCardTests` at three sizes (8 tests), and on screen 160x48 px at 1920x1080.
  The header's words stand at the same columns at interface scale 100 % and 150 %: the card's panel has no
  interface scale (as B9 built it).
- A press on the plot swaps rate and time for that tab, and each tab keeps its own view: card tests. Not
  clicked live, because a hidden run takes no input.
- A press on the tabs or the plot is withheld from the game and from click-to-move: card tests, and the mouse
  poll in `GameInput` asks `FpsHud.ClaimsPress` beside `RoomMap.MapView.ClaimsPress`. The number and the unit
  are not pickable, as the brief says.
- The F9 overlay: the lane changes no line of `FpsOverlay.cs`.

## Check 4: on screen. Ten stills, read as numbers

Hidden runs on the local runner (x-boss), developer save 7, 1920x1080, a 75 s limit each, the player built at
`377efd6d6`. Every run's log scan reports 0 exception or error lines. This reviewer cannot look at pictures, so
`review/stills-check2.py` finds the header's words (runs of columns with ink: width and brightest pixel) and
counts the bar colours row by row.

- `fps-rate-1080p.png`, `fps-rate-ui150.png`: unit "FPS" 21 px wide, the FPS tab bright and TK/S idle; bars
  over all 17 rows of the plot, 1139 and 1207 px green, 1326 and 1257 px amber. Above 160 fps every bar fills
  the plot; the colour is the frame time.
- `fps-time-1080p.png`, `fps-time-ui150.png`: unit "MS" 17 px. Short bars, 5 to 8 rows: 295 and 305 px green,
  440 and 418 px amber, 8 and 7 px red.
- `ticks-rate-1080p.png`, `ticks-rate-ui150.png`: unit "TK/S" 27 px, the TK/S tab bright and FPS idle; green
  bars over 4 rows (347 and 401 px), no amber. 30 ticks/s on a 120 top is 4.5 px of the plot's 18.
- `ticks-rate-x2-1080p.png`: green bars over 9 rows (808 px), the guide line at half height: 60 on 120.
- `ticks-rate-x4-1080p.png`: number three digits wide, green bars over all 17 rows (1670 px): 120 on 120.
- `ticks-time-1080p.png`, `ticks-time-ui150.png`: number 23 px wide ("33"), unit "MS/TK" 37 px, the TK/S tab
  bright; green bars over 9 rows (905 and 914 px) under a guide line at half height: 33 ms on a 67 ms top.
- The widest header, "33 MS/TK" beside both tabs, ends at column 163, inside the card.
- The tick bars cover 86 to 104 of the plot's 145 px, not all: the history takes a minute to fill at four
  bars a second, and the pictures were taken 20 to 45 s in.

The first round of stills is not evidence and is deleted. Fourteen pictures, taken with the player at
`1a0766a15`, all showed the FPS tab in the rate view whatever `--fps-card=` asked for: the same header words in
every one and full-height bars in every plot. The cause was finding 7.

## Findings and fixes

Each fix is one commit, and each test named failed before its fix. The seven tests of fixes 1 to 5 were added
in `d701e0c4d` (seams for the tests, no behaviour change): at that commit the filter has 39 tests, 32 pass and
7 fail.

1. The tick ring was read linearly after 240 windows, so the oldest bar came out of the middle, and a speed
   change recoloured the bars before it. `2e1bf0347`. `HistoryKeepsItsOrderPastTheWrap`,
   `ASpeedChangeKeepsTheOldBarsColour`.
2. The number was the mean of the last two closed windows: a frozen counter showed a quarter second late, and
   half a stall read as none. `8a4e1dd22`. `AStallShowsInTheNumberAtOnce`,
   `ASpeedChangeInsideAWindowIsNotAStall`.
3. A pause drew red bars: the meter was fed 30 ticks/s expected against a counter that stands still.
   `adc226656`. `APausedGameNeverReadsRed`; `AStallWhileRunningReadsRed` stays red.
4. The header lagged a click by up to a quarter second. `9b558a943`. `TheHeaderFollowsAClickAtOnce`. The same
   commit renames the static start-up method from `Reset` to `Initialize`: Unity sent it the editor's Reset
   message whenever a test added the component, and logged an error.
5. "33.3 MS/TK" pushed the TK/S tab 8 reference units off the card, where the clipped row cut it off.
   `289979131`. `TheHeaderFitsInEveryView`, `TickTimeIsWholeMsPerTick`. Tick time is whole ms: "33 MS/TK".
6. The native README lacked the export. `d1844c19c`. Docs only, no test.
7. `--fps-card=<tab>,<view>`, added for these stills (`659348bb8`), was never read in a dev build, which is
   every development player: `WantsCard` evaluated `dev || ApplyPreset(args)`. Found by the numbers of the
   first still round, not by a test. `377efd6d6`. `APresetAppliesInADevBuildToo`: before the fix 35 tests,
   34 pass and 1 fail ("Expected: Ticks"); after it the full filter passes.

## Tests

`tools/unity.sh test EditMode` with the review's filter unless said otherwise. Copies of each results file are
in `review/`.

- `d701e0c4d`, tests first: 39 total, 32 pass, 7 fail (`c1.xml`).
- After fixes 1 and 2: 39 total, 37 pass, 2 fail (`r1.xml`).
- After fixes 3 to 5, with a wider filter: 78 total, 78 pass (`r2.xml`).
- At `1a0766a15` (ffxu-dev merged), full filter: 137 total, 137 pass, 0 fail, 0 skipped (`final.xml`).
- At `377efd6d6`, full filter: 138 total, 138 pass, 0 fail, 0 skipped, and 0 `error CS` lines in the log
  (`f7-green.xml`). FpsHudTests 35, FpsTicksTests 36, FpsTicksCardTests 8, ClickToMoveTests 26,
  ClickToMoveNavReadTests 3, ClickToMoveEnsureNavTests 2, QuitCodesTests 7, SelfTestRetapGuardTests 8,
  UiOrderTests 9, FloatSortGuardTests 2, AllocationWindowsRuleTests 1, NativeExportsTests 1.
- The fix commits in between were not each run alone with the whole filter; the runs above are the ones made.

## Other checks

At `1a0766a15`, with the build lock taken once for the chain (`review/final2.sh`, `review/final.out`):

- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh test linux`: 27 suites, 874 passed, 0 failed, 4 ignored.
- `tools/native.sh build linux`, then `install-unity linux`: OK.
- `tools/unity.sh check`: "FFXU compile ok".
- `tools/unity.sh build linux64`: the wrapper was stopped by a SIGTERM from outside 34 s in (rc 143; the sender
  was not found). The editor it started ran on to "Build Finished, Result: Success".

After `377efd6d6`, C# only: `tools/unity.sh build linux64` prints "Succeeded (0 errors)" (115 s). The build
record says `dirty yes` because the editor re-saves three settings assets while it builds; they are restored
before each commit. The native checks were not repeated: no native file changed after `1a0766a15`.

## Build-lock waits

The numbers and three ideas are in `.scratch/build-waits/fps-ticks.md` of the main tree. This review's waits:
`tools/native.sh clippy` queued at 00:13:30 and was given up after 32 minutes; one native test waited 530 s.
With the lock taken once for the chain of six checks: queued 00:45:37, held 00:48:35 (178 s), given back
01:00:19 after 11 min 44 s of work. Later the same night the queue took 42 s and 51 s.

## Stills

`.scratch/fps-ticks/review/stills/` in this worktree, ten PNGs of 1920x1080:

- `fps-rate-1080p.png`, `fps-time-1080p.png`, `ticks-rate-1080p.png`, `ticks-time-1080p.png`: interface
  scale 100 % (the default).
- `fps-rate-ui150.png`, `fps-time-ui150.png`, `ticks-rate-ui150.png`, `ticks-time-ui150.png`:
  `--ui-scale=150%`.
- `ticks-rate-x2-1080p.png` (`--speed=2`), `ticks-rate-x4-1080p.png` (`--speed=4`).

Run stamps 20261216-020102 to 20261216-021332; the run and shot logs are `review/still-<name>.run.log` and
`.shot.log`, the numbers `review/stills2.out`.

## Follow-ups for the lead

1. `ffxu-dev` is 56 commits ahead of the merge and was not merged again, so every count above is at the lane
   head without them. `git merge-tree` reports the merge clean; some of the lane's 21 files changed on
   `ffxu-dev` since (the docs among them), so the land batch's combined check should include this filter.
2. The review prompt and REPORT line 5 say `TK-S`. The brief and the shipped tab and unit say `TK/S`.
3. Only the tabs and the plot take a press (brief, item 4). A press on the number or the unit goes through to
   the game and to click-to-move, while the review prompt says clicks on the card never reach the game. Left
   as the brief has it.
4. Paused in the time view, the card reads "99 MS/TK" over full-height green bars: a zero rate clamps to 99
   and draws a full bar. Nothing ticks while paused, so it is true, but it looks like a stall in height.
5. A room load reads red: the counter stands still while the game is not paused. If loads should read like
   pauses, the HUD can end the window at a room change as it does at a pause.
6. Tick time is whole ms ("33 MS/TK"), not the brief's example "33.3 MS/TK": tenths do not fit beside the
   tabs.
7. The bars are 0.25 s windows; the 0.5 s of the review prompt holds for the number.
8. The click paths (tab, plot swap, withheld press) are covered by the card tests only. A hidden run takes no
   input, and `--fps-card=` sets the tab and view at start, so it cannot stand in for a click.
9. The mouse poll in `GameInput` has two separate claim lines (`RoomMap.MapView.ClaimsPress`,
   `FpsHud.ClaimsPress`); a third overlay would need a third line.

## Left in .scratch

Of this worktree:

- `.scratch/fps-ticks/REVIEW.md` (this file) and the implementer's files (PROMPT.md, REPORT.md,
  REVIEW-PROMPT.md and their logs).
- `.scratch/fps-ticks/review/` (about 33 of the lane's 43 MB): `stills/`, copies of the six results files and
  their summaries, the step logs, `flake.out`, and the scripts (`final2.sh`, `fix7.sh`, `after.sh`,
  `stills.sh`, `stills-check2.py`, `edit/`).
- `.build/player/linux64` (254 MB, ignored): the player built at `377efd6d6`.

Removed: this review's run folders and both player copies on the local runner (`ffxu-runs/fps-ticks-review`,
`ffxu-runs/fps-ticks`), the native test folders, the editor's temporary logs and result files in `.scratch/`,
and the fourteen stills of the first round.
