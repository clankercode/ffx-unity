# Lane B57 `blob-shadows`: draw the game's blob shadows in Classic

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

Lane R7 found that FFXU draws no blob shadows at all, in either look. The game's shadow quads go to
`SceneInputs.chars.dyn_geo`, which nothing in FFXU reads, so Classic is missing the game's blobs. Real-time shadows
landed for Remastered (1458816). Classic, and Remastered with Shadows set to Off, should show the game's own blobs.

## What to do

One commit per step.

1. **Read.** Find how the game fills `SceneInputs.chars.dyn_geo` (ffx-rust and the native snapshot) and how it draws
   those quads: the texture, the blend and the depth bias. Write it in the report.
2. **Draw them.** A read-only native read of the quads (a new file, not `battle.rs`: lane R8 `underwater` owns that
   and `ffx_unity_battle.h`), and a draw in FFXU that matches the game's: texture, blend, depth bias. Shown in
   Classic, and in Remastered only while Shadows is Off. Remastered with Shadows on keeps the real-time shadows and
   draws no blobs.
3. **Check.** On Besaid beach (devsave 7), a character standing: Classic with the blobs against the reference
   picture, and Remastered with Shadows Off showing the same blobs and Shadows High showing none of them. A 60 fps
   clip of the character walking, so the blob follows the feet.

## Checks

- The 3-save sweep (7, 15, 27) stays exact.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). EditMode tests for the draw rule
  (which look and which setting shows blobs).
- Cost: one measurement on x-left with `--exclusive`, the per-frame work (RULES: main thread minus waits, render
  thread, GPU; mean and p95), Classic with and without the blobs. Report it; don't spend rounds cutting it.

## Files you own

New files for the read and the draw, their tests, and the one registration line each needs. Don't edit
`Runtime/Look/Shadows/` (landed) or `Runtime/Look/Foliage/` (lane R9 `flora` owns it), and don't edit `battle.rs`.
Other lanes now: underwater (R8, `battle.rs`, `ffx_unity_battle.h`), flora (R9, `Foliage/`), controls-extra (B54),
upscale-check (B55), battle-cameras (B52), menu-flash (B56), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/blob-shadows/REPORT.md`: how the game draws the quads, the read and the draw, the pictures and the
clip, the cost, and the checks with their numbers. Commit on `lane/blob-shadows`.
