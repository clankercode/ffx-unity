# Lane B50 `results-glass`: the battle results screen over glass, like the Esc menu

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner, 2026-12-05 21:01: "battle end screen has solid color bg atm but it'd be nice if it was like the pause menu
(glassy blur over overworld camera)."

## What FFXU does now (read it first)

- **The results screen:** `Runtime/UI/BattleEndView.cs`. Its `Backdrop` (about line 431) is a fixed sea-glass
  gradient, one quad with a colour per corner. The class comment says why: "The game fades the battle out before this
  screen and draws its menu background, so the layer is a backdrop of its own, not a window onto the battle."
- **The Esc menu's backdrop:** `Runtime/UI/PcMenuBackdrop.cs` captures the world once and shows it as the still, the
  caustic glass (lane R3) or the plain dim, by Settings › Interface › "Menu background" (Glass / Blur / Dim;
  `UserSettings.cs` about line 95, `--menu-background=`). `Runtime/UI/FieldMenuBackdrop.cs` (lane B30) reuses it for
  the game's own field menu; its comment lists "the battle results" as one that keeps its own look. Read both.
- **The blur:** `Runtime/Look/MaskedBlur/`.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **What to blur.** By the time the results show, the game has faded the battle out. Decide what's behind the glass
   and say why:
   - (a) the battle's last frame before the fade (capture it when the battle ends, before the fade starts); or
   - (b) the field the party returns to ("overworld camera", the owner's words), if the game has it loaded and drawable
     behind the results; or
   - (c) the battle scene drawn live without the game's fade.
   The owner asked for the overworld; prefer (b) if it's there to draw, else (a). Check what the game draws during the
   results (ffx-rust `upstream/ffx-rust/`, read-only: `TkBtlEndCtrl`, the battle end states) and what FFXU's world view
   holds then.
2. **The backdrop.** Replace the gradient with `PcMenuBackdrop` (or the same capture-and-glass path), following the
   "Menu background" setting: Glass, Blur or Dim, with the same fade in and out (0.2 s). The panel, its rows, the gear
   exchange and the text stay sharp on top. Classic keeps the game's own look, as the field menu does. Keep the
   gradient as the fallback when nothing can be captured (and on hardware where the glass isn't supported).
3. **Check it live.** A battle's results in both looks with each "Menu background" choice: developer save 7 with
   `--battle=6,0,0` (the walk to the results as `--selftest-overdrive` or the battle UI checks do), plus one with the
   gear exchange if a battle reaches it. Pictures before and after, and a 60 fps clip (muted) of the results opening and
   closing. The cost of the glass behind the results on x-left (`--exclusive`, at most 300 s): it should match the Esc
   menu's (about 0.43 ms).

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-overdrive --battle=6,0,0 --devsave=7` still passes, and the results self-check if there is one.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

- `BattleEndView.cs`'s backdrop, and the smallest change in `PcMenuBackdrop.cs` / `FieldMenuBackdrop.cs` needed to share
  them (update their comments too), your tests.
- Other lanes now: sensor (B48: `BattleMenuView.cs`'s target line and help box), target-axes (B49: `AimWalk.cs`,
  `BattleMenuView.cs`'s aim), ctb-portraits review (`BattlePortraits.cs`, `PortraitFraming.cs`), tutorial-text
  (`MessageView.cs`), always-1x (`Runtime/Effects/`), third-person-view (`Runtime/Cameras/`, `GameInput.cs`,
  `ClassicSurface.hlsl`'s see-through), resume-control (`MovieView.cs`), sword-tassels (`StateView3D.cs`,
  `ClothView.cs`), upscalers (`Runtime/Look/Upscale/`), the shadows review, foliage, the Kiro sphere-grid job. Don't
  edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/results-glass/REPORT.md` in the worktree: what's behind the glass and why, the pictures and clip
(paths), the cost, the checks with their numbers, and anything left. Commit on `lane/results-glass`.
