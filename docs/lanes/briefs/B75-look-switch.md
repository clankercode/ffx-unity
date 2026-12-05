# Lane B75 `look-switch`: the first F7 switch to Classic under 16 ms, and honest Game rows

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane, small.

## Why

B67 `live-look` (landed f2ef9bb, owner check 69) made F7 switch Classic / Remastered while playing. Its brief's "done
when" said: **no frame over 16 ms of work at the press**. The review (`.scratch/landed/live-look/REVIEW.md` in the main
tree) measured the **first** switch to Classic at Kilika at **23.6 ms of player-loop work** on the press frame (once;
later presses 11.7 ms mean; render thread and GPU flat). The lane had blamed an unnamed wait because it read the
`CPU Main Thread Frame Time` counter, which runs 4 frames late. So something builds or loads on the first Classic
switch, on the main thread, and nobody has named it yet.

## What to do

1. **Name the work.** Profile the press frame itself. `LiveLookSelfTest.cs` has `--live-look-markers` (every main-thread
   marker near a press), but its trigger used the lagged counter: trigger on the player loop (`Main Thread`,
   `ProfilerCategory.Internal`, as `BenchTest.cs` reads it) over 12 ms, same frame. If the markers are too coarse, add
   `ProfilerMarker`s around each `LiveLook.Changed` subscriber (`RemasterRuntime.OnLook`, `FireRuntime.OnLook`,
   `OptionsPanel.OnLookChanged`, foliage, shadows, underwater, anti-aliasing, upscale, pyreflies, the field backdrop)
   and around `LiveLook.Set`. Kilika (developer save 15) and the opening campfire, `--exclusive` on x-left (at most
   300 s), 10 presses each with a fresh start before the first. Write down which subscriber costs what on press 1 vs
   press 2.
2. **Make the first press cheap.** Warm what press 1 builds (at load, off the main thread where Unity allows it, or
   spread over the frames before any press: shader variants with `FFXU_SHADOWS` off, a pipeline asset copy, a material
   swap list, a mesh, a GC spike from a one-time list). Keep the resident cost small: B67 measured +0.06 ms player loop
   and +25 MB in Classic; say what yours adds. Switching to Remastered first and back must be cheap too (both
   directions, press 1).
3. **Game rows say when Classic overrides them.** Settings › Game: "KO'd fighters" (`RagdollDirector.On` is false in
   Classic) and "Item pickups" (`PickupToasts.Active` is false in Classic) show "(Classic look)" while Classic is on,
   greyed and not changeable, the way the Graphics rows (Shadows, Anti-aliasing) already do. Back to the saved choice on
   Remastered. Check every other row on every Settings page for a remaster feature that Classic turns off and give it the
   same label; list them in the report.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- EditMode tests for the Game-row labels in both looks.
- `--selftest-live-look` (B67's) PASS, and the press cost re-run: Kilika and campfire, press 1 and presses 2..10, player
  loop work minus waits, render thread, GPU (mean and p95, `--exclusive`). Done when no press frame (and none of the 4
  after it) is over 16 ms of player-loop work. If something can't get under, name it with its number and why.
- The sweep `tools/xleft.sh sweep 7 15 27` exact; the press picture still matches `--look=classic` (B67's proof script
  in `.scratch/landed/live-look/proof.sh` shows how).

## Files you own

`Runtime/Look/LiveLook/` (except the F7 read in `LiveLookDriver.Update`, which lane B74 hotkey-capture guards: merge
`ffxu-dev` after B74 lands and keep its line), the `OnLook` handlers of the look features (`RemasterRuntime`,
`FireRuntime`, foliage, shadows, underwater, AA, upscale) for warm-up only, `OptionsPanel.cs`'s Game rows and their
label helpers. No change to what either look draws.

Other lanes now: B74 hotkey-capture (`FfxuKeys`, one guard line per hotkey reader, `LiveLookDriver`'s F7 read), B11
viewport (`Ui.cs` root, `StateView3D` projection), B70 click-to-move under review (`GameInput.cs`), B71 frame-audit
(bench code; it may profile the same frames, so share your markers' names in the report), C1 shadow-harness. R10
falling-water (waiting for the owner's pick) will subscribe to `LiveLook.Changed` later. Merge `ffxu-dev` before you
start and before you say ready.

## When done

Write `.scratch/look-switch/REPORT.md` in the worktree: what press 1 built and its cost before / after (per subscriber),
the warm-up and its resident cost, the press table (room × press 1 / 2..10 × player loop / render / GPU, mean and p95),
the rows that now say "(Classic look)", the checks with their numbers. Commit on `lane/look-switch` (REPORT.md with
`git add -f`; `.scratch` is ignored).
