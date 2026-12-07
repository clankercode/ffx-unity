# B140 bugreport-frame: the bug report's occasional 20 ms frame

Owner request (2026-12-07 15:4x): fix the long frame when filing a bug report ("a 20 ms frame once on loading
something is fine IMO; but even better if we can fix it too"). Model: glm-5.4 (the owner's pick for this one).

## What is known

- The release check `menu-open` (`--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus
  --pc-menu-gate-ms=6`, x-boss hidden) files one bug report and gates its longest main-thread frame (work minus
  waits) from the key to the toast at 18 ms (`PcMenuBench.ReportBugReport`, `ReportGateMs`).
- The longest frame swings between runs of the same player: build 085 23.2 ms, 087 8.4, 088 11.1, 089 20.0 and 20.6
  (both tries of the release), then four reruns of the same 089 player 9.6, 8.9, 14.1, 8.7 ms. Mean ~3-5 ms, p95
  7-9 ms. So it is an occasional spike, not a regression of one lane.
- In 089's failing run the heavy frame was **+25 frames after the key**: `heavy=[+25: 21] stages=[box +5, map +6,
  submit +8, toast +32]`. That is after the box closed and the game resumed (submit +8), while `FinishAsync` waits for
  the report's quick save, the last-save copy, the map and screenshot PNGs, then writes the files on a worker, before
  `Done` shows the toast (+32). The key's, box's and map's frames are traced already and are fine (`ffx pc-menu slow:
  report key|box|map`, 4-7 ms).
- Candidates on the main thread in that window (check, don't assume): the quick save itself
  (`Ui.QuickSaveForReport`: the game's save, its thumbnail, the saves list and its "saved" notice), `await`
  continuations resuming on the main thread (`SetPlace`, `PlaceName`, string building), the game resuming after the
  hold (first frames after `HoldPause` release), a GC or first-call JIT, a texture read-back or encode.

## Do

1. Make the trace say what the heavy frame was. Today `--pc-menu-alloc-trace` names player-loop systems only for the
   key, box and map frames, and `heavy +N` only marks a frame over 20 ms. Extend it (self-test/diagnostic code only)
   to log the player-loop systems over 0.5 ms for every frame from the submit to the toast whose work is over, say,
   8 ms, plus the report's own stage timings in that frame. Keep it off unless the flag is given.
2. Reproduce: run the check until a frame over ~15 ms appears (x-boss hidden; also x-left; alongside the walk check
   as the release does: `--selftest-resume-control --devsave=7 --assume-focus` started 4 s earlier). Note how often.
3. Find the cause and fix it for every report (RULES: the class, not the instance): move the work off the main
   thread, split it over frames, or warm it before the key. Don't change what the report contains.
4. Prove it: 10 runs in a row on x-boss (and 3 on x-left `--exclusive`) with the longest frame under 12 ms, the gate
   passing, the report's files all present; `tools/unity.sh check` and `tools/unity.sh test EditMode BugReport`
   (plus any filter for code you touch).

If after a widened trace and ~15 runs the spike never shows, or its cause is outside FFXU (the game's own save, the
driver), stop and report what you measured and what you think it is: don't spend long rounds (the owner: cost
budgets are guides).

## When done

`.scratch/bugreport-frame/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the cause, the fix, the before
and after numbers per run (longest, mean, p95, the heavy frame's systems), files changed, tests run.
