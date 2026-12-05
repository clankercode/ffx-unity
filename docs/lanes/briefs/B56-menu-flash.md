# Lane B56 `menu-flash`: no flash when the game's field menu closes

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane. A small change:
quick check only.

## Why

The review of lane B50 (results-glass) found that the field menu's backdrop may flash for one frame when it closes.
`FieldMenuBackdrop.cs:47` gives its layer the `.ui-dimmer` class; when the fade ends, `PcMenuBackdrop.SetDim(-1)`
clears the inline colour and the stylesheet's 0.68 dim shows for a frame before the layer goes. B50 fixed the same
flash on the battle results (3d27499: the layer positioned inline, no class dim).

## What to do

1. Open the game's field menu (V) on Besaid beach (devsave 7) and close it, capturing every frame at 60 fps. Look at
   the frames around the close. If the backdrop jumps brighter for a frame, fix it the way B50 fixed the results:
   the layer positioned inline, no class dim showing through.
2. One commit for the fix (or, if there is no flash, a report that says so with the frames).

## Checks

- The 60 fps clip of the menu opening and closing, with the frames around the close named in the report.
- `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). No sweep and no cost round: this is a small
  change.

## Files you own

`FieldMenuBackdrop.cs`, `PcMenuBackdrop.cs` and their tests. Nothing else.
Other lanes now: underwater (R8, `EffectRenderPasses`, `OptionsPanel` Graphics), controls-extra (B54, `OptionsPanel`
Controls page, `GameInput`), flora (R9, `Runtime/Look/Foliage/`), upscale-check (B55, `Runtime/Look/Upscale/`),
battle-cameras (B52), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/menu-flash/REPORT.md`: whether it flashed, the fix and its commit, and the clip. Commit on
`lane/menu-flash`.
