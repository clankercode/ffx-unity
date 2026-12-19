land with follow-ups

# B567 bugreport-gate-flake: review (glm-5.4, medium)

Read every changed line of `5c8506def` and `93be44b71` (report `f249506c0`; 8 files, +395/-36). `ffxu-dev` had moved (17
commits, none touching the lane's files): merged as `66c5dfbac`. One bug found and fixed in its own commit, `ed2878e17`,
after a test failed on it. The gate itself is sound; what it no longer sees is listed under follow-ups.

## The lead's four questions

1. **Quiet quick save is report-only: yes.** `SaveController.QuietQuickSave` has one setter, `Ui.QuickSaveForReport`
   (`Ui.cs:1768`), which clears it if the save cannot start (`:1771`). `Save()` copies it into `_quietWrite` and clears it
   (`SaveController.cs:236-237`); the flag is cleared again when the pack is refused (`:484`) and when the write ends
   (`:495`). It changes two things only: the toast text (`SavedNotice`) and the picture beside it (`HasPicture`,
   `:498`). F6 / pad go through `StartQuickSave` untouched, so their toast and picture are as before. The write is the
   same `Save(...)`: same slot rules, Q-N name, notes, `preview.png` in the save list. `SaveRules`, autosave, undo and
   numbering are not in the diff.
2. **The CPU-time gate.** It measures what it says: `CLOCK_THREAD_CPUTIME_ID` of the main thread, between two readings
   one frame apart (`BugReports.cs:185`). It cannot always pass: a clock that was not read leaves `ThreadNs` at 0, the
   pair is not "known", and `OwnWork` (`:2280`) falls back to B140's strict figure (the profiler's work less the box's
   hold). That is the path on Windows and macOS, in their editors, and on a Linux box whose control group has no
   `cpu.pressure` (finding E). `ReportGateMs` is unchanged (`PcMenuBench.cs:31`, 18 ms) and the bench always has the
   loop, so every gated frame is bounded by whole frames. B140's hold is still taken out only where it was, and now only
   when the CPU time is unknown. **It is a loosening in one way, by design:** time the main thread *waits* inside a frame
   is no longer counted. For the job system's workers and a busy box that is the fix. For the report's own blocking calls
   it is a loss (follow-up 1). A waiting frame is still named by wall time: `raw_longest_ms`, `heavy=[...]`, and
   `the longest by the clock +N` on the `frames:` line when it is not the gated frame (`BugReports.cs:1655-1662`).
3. **Tests check something real, but only the rules.** Mutation 1 (gate reads wall time whatever the clock said; quiet
   save raises its toast and keeps its picture): 2 tests fail, `AFrameTheBoxStalledInCountsAsTheTimeTheMainThreadRan`
   and `ABugReportsQuickSaveIsToldByTheReportAlone`. Mutation 2 (the wiring only: `MakeCosts` adds the profiler's figure
   again, `Tick` never quiet): all 17 pass. Nothing drives `StartMeasuring`, `Sample`, `MakeCosts` or `SaveController.Tick`
   (follow-up 8). Both mutations were restored; the tree was clean after each.
4. **No per-frame allocation added.** In the bench and the report path the new work per frame is a `clock_gettime`, a
   fixed-buffer file read under a quota, and writes into existing lists; strings are made when a line is logged. The first
   reading allocates (it reads `/proc/self/cgroup`) and is taken in the run's first frame (`Update`, `BugReports.cs:360`).

## Findings

- **A (fixed, `ed2878e17`). A report made without the loop mis-measured its key's frame.** Every ordinary report (Insert in
  play, `--selftest-bug-report`) has no `PcMenuMeasurements`. There `StartMeasuring` read the clock at the end of `Begin`,
  after the key's own work, and the first sample (`BugReports.cs:1579`) paired it with the next frame's reading, so the
  pair was "known" (`:185`). It left the key's work out of the frame and counted the next frame's head in it. Measured on
  x-left with the lane's build: `the key's frame: work 12.04 ms; the main thread's own CPU 8.75 ms (the gate's figure;
  the rest of the work it waited ...)` while 3.15 ms of the 12.04 was the key's own work before the reading (12.04 -
  8.75 = 3.29). Not a gate problem (the gate has the loop); a wrong line and a false "it waited" in every report a player
  files. Now the key's frame starts from no reading (`:210`, `:1544`): its CPU time is "not read", no hold is taken out,
  and its whole work stands, as before the lane. Frames after it are read from sample to sample, as the lane made them.
- **B. The probe is switched off under the collector.** `BugReports.cs:1620`: `if (_probeBorrowed) TelemetryProbe.Active
  = false`. If the frame-telemetry collector starts while a report is being measured, the report's stop turns the probe
  off under it (`FrameTelemetry.cs:1220-1225`), and the collector reads empty parts until it is toggled. The other way
  round, a collector that stops mid-report leaves the report's remaining frames without FFXU's parts. Rare: both start at
  run time. Fix: `if (_probeBorrowed && !FrameTelemetryCollector.Collecting) ...`.
- **C. The quiet save is not quiet on the Esc menu's Saves page.** `Ui.cs:1084-1089`: with `_menuSaves` up the
  `QuickSaveDone` handler builds its own notice without the quiet flag, so a report filed from that page raises the page's
  "Quick saved" toast, and the toast's frame is back in that report. Fix: the controller keeps whether the finished save
  was quiet; the page highlights the row but toasts only when it was not.
- **D. Without the loop the per-frame figures are approximate.** `BugReports.cs:1579-1594`: each frame's CPU window runs
  from this sample to the next, which leaves out the frame's head (everything before `BugReports.Update`, including
  `GameHost.Update`, script order -1000) and adds the next frame's head. The five loop phases and FFXU's parts are read at
  the sample too. Right while frames are alike (the game is held); wrong for the key's frame (finding A, now excluded).
- **E. The thread's clock is read only under a control group with `cpu.pressure`.** `BoxHold.Open` (`BugReports.cs:2321-
  2339`) sets `_tried = -1` when no group line has that file, and `Take` then reads no clock (`:2247` says "known on
  every Linux box"). The clock needs no control group. On such a box (cgroup v1, or PSI off) the gate keeps the strict
  figure, so this is not a loosening: the flake can still happen there. Fix: read the clock before the `_tried` gate.
- **F. Nothing in play says the quick save was made.** The report's toast is `Report saved: <folder>` (`BugReports.cs:1392`)
  and the box's help line does not mention a save. The lane's REPORT and `dev-tools.md` both said the toast did. I
  corrected `dev-tools.md:2732`; whether the toast should say `quick saved Q-N` is the lead's call (it rotates a slot).
- **G. The lane's wording.** `BugReports.cs:1685` prints "the box's hold X ms of it taken out" also when the gate reads
  the CPU figure and nothing was taken out. `Costs.Line` prints `key_ms` by the clock beside a `longest_ms` by CPU
  (`Costs.KeyFrame` is `_keyFrameMs`). `LongestCpu` and `KeyCpu` (`:282`) are stored and never read.

## Fixes

- `ed2878e17` finding A, with `AReportWithoutTheLoopDoesNotCountTheKeyFrameFromAfterTheKeysWork` (`BoxHoldTests.cs`).
  It builds the box as the editor does, calls `StartMeasuring`, and pairs the reading the key's frame starts from with the
  next frame's sample. Before the fix: 1 failed of 18 (`Expected: False But was: True`). After: 18 of 18. Same commit:
  `dev-tools.md` says what a report without the loop reads, and no longer says the toast tells of the quick save.

## Checks

- `python3 -I tools/check-test-filter.py "PcMenu|UiOrder|BugReport|BoxHold|QuickSave|SaveController"`: ok.
- `tools/unity.sh check`: `FFXU compile ok`, before and after the fix.
- `tools/unity.sh test EditMode "<that filter>"`: before the fix 210 passed, 0 failed; after `ed2878e17` 211 passed, 0
  failed, 0 skipped (`.scratch/unity-EditMode.93zDsnxI.xml`).
- Lane's own evidence, re-read: 10 untraced runs with the final player pass the 18 ms gate (x-boss longest 5.66-10.64 ms,
  x-left 10.84-14.22 ms, CPU read in all).
- Reviewer's player runs, build of `ed2878e17` on x-left, untraced as the release check
  (`--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6`, `--exclusive`):
  5 runs. The bug report's own gate passed in all 5 (`longest_ms` by CPU / `raw_longest_ms` by the clock): 11.15/11.53,
  12.72/13.74, 13.95/14.65, 10.71/13.40, 11.58/18.34 ms. The whole bench passed 4 of 5: run 3 failed on another gate,
  `open_cold menu_ms=7.26>6.0` (the known one, follow-up 4), and the two runs after it passed it (4.38, 4.70). Run 5
  shows both sides of the new gate: `the longest by the clock +12: work 18.34 ms; the main thread's own CPU 11.48 ms (the
  gate's figure; the rest of the work it waited, or was kept off its processor)`. That frame is over 18 ms by the clock
  and passes; the line names it. The fix changes nothing here (the bench has the loop).
- One report without the loop (`--selftest-bug-report --devsave=7 --language=en --assume-focus`) on the same build:
  PASS, and the line is now honest: `the key's frame: work 11.01 ms; the main thread's own CPU not read (the gate read
  the work)`. Same run on the lane's build, before the fix: `work 12.04 ms; the main thread's own CPU 8.75 ms (the gate's
  figure; the rest of the work it waited, or was kept off its processor)`. The frames after the key are still read
  sample to sample there (`the longest frame +238: work 25.82 ms; ... own CPU 25.71 ms (... it worked)`: the
  self-check's picture of the box, not a report's frame).
- Logs: `.scratch/bugreport-gate-flake/review/` (`mut-*.log`, `red-1.log`, `green-1.log`, `test-2.log`, `build-1.log`,
  `run-20261220-0416..0420-*.log` for the six player runs, `noloop-1.log` before the fix).

## Follow-ups

1. **The report's own waits are no longer gated.** The quick save's marks-file copy is one blocking call on the main
   thread (the lane measured 1.9-7.9 ms a report, up to 6 ms of flush wait); the screenshot read-back can wait too. The
   old gate counted them; now a slow disk passes the check and is only named. The lane's own follow-up stands: a span
   around `SaveCopyTo` that adds its off-CPU time to the gated frame (about 20 lines). Beside it a wall cap would close
   the gap for everything else: fail or warn when `raw_longest_ms` is far over the CPU figure (the lane's traced run had
   20.29 ms by the clock with 5.94 of CPU).
2. The lane's own: the marks-file copy on the main thread.
3. The lane's own: the player's F6 quick-save toast frame is 16-21 ms on x-left (10-14 on x-boss), untouched by B567.
4. The lane's own: `open_cold` / `open_warm` failed 7 of 20 runs (`open_cold` 6, `open_warm` 1), which `menu_open_verdict`
   retries; not looked at here.
5. Finding B: the probe and the collector.
6. Finding C: the Saves page toast for a report's save.
7. Finding E: read the thread's clock without a `cpu.pressure` file.
8. Finding G's tests: no test drives `MakeCosts`, `StartMeasuring`/`Sample` beyond the key frame, or `SaveController.Tick`;
   mutation 2 passes. A small harness that runs one save through `Tick` would cover the quiet wiring and finding C.
9. Finding D: a frame-start reading for reports without the loop (the way the loop's `FrameStart` does it) would make
   every frame's CPU figure exact there, the key's included.
10. Findings F and G: the toast's wording; "taken out" printed when nothing was; `key_ms` and `longest_ms` in different
    units on one line.
