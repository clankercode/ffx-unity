# Lane B60 `skip-fmv`: a Skip FMV button while a movie plays

Read `docs/lanes/RULES.md` first. An agy lane. A small change: quick check only. One commit.

## Why

The owner, 2026-12-05: a "Skip FMV" button in the lower left while a movie plays. Settings can turn it off.
A click skips the movie the way Ctrl+Shift+Right does, only where the game lets it be skipped. Hidden until the
mouse moves. Both looks.

## What to do

1. While a movie is on screen (`MovieView.IsActive`), show "Skip FMV" in the lower left. Hidden until the mouse
   moves, then hidden again after it has sat still. A click calls `MovieView.Skip()`, which already asks the game
   and refuses when the movie cannot be skipped. If the game refuses, the button stays and the movie stays.
2. A setting, on by default. `--skip-fmv=off` hides it. Don't edit `OptionsPanel.cs` (lane B54 `controls-extra`
   owns that file). Put the setting on `UserSettings` and say in the report the one row to add on the Graphics
   page once that file is free.
3. Both looks. One picture of the button on a movie, and one run where the click skips it.

## Checks

- `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). An EditMode test for: hidden until the
  mouse moves, hidden when the setting is off, a click calls skip, a refused skip leaves the movie up.
- No sweep and no cost round.

## Files you own

A new file for the button, the `UserSettings` field, and their tests. Don't edit `CutsceneSkip.cs` (the Kiro
sphere-grid job owns it, including the movie skip path) or `MovieView.cs` (lane B55 `upscale-check` may need it).
`MovieView.Skip()` is already public. Don't edit `GameInput` or the Controls page.

Other lanes now: upscale-check (B55, `MovieView.cs`), sphere-grid (Kiro, `CutsceneSkip.cs`), controls-extra (B54,
`OptionsPanel`, `GameInput`), intro-fire (B59), flora (R9), blob-shadows (B57), map-chests (B58), the underwater
review.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing.

## When done

Write `.scratch/skip-fmv/REPORT.md`: the picture, whether the click skipped, and the checks with their numbers.
Commit on `lane/skip-fmv`.
