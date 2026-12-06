# Lane B101 `dev-panel-scale`: the F12 developer panel back to a readable size on big windows

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/Debug/StateOverlay.cs` (the F12 / Shift+F12 panel) and `Runtime/Debug/FpsHud.cs`, and
  `Runtime/UI/SafeArea.cs` (lane B11 viewport: `Reference`, `SyncReference`, `Create`, the 1280×720 reference with
  Expand, the 960×1280 portrait reference).

Write in English. One commit per step (or more).

## The bug (owner, 2026-12-06)

> "somewhere between 060 and 062 builds, the f12 state thing like increased its scale by 2x and now it's way too
> big."

The cause (found by the lead): lane B11 viewport (landed 7819de01, in 062) moved the developer panel from a
fixed-pixel `PanelSettings` to `ScaleWithScreenSize` against `SafeArea.Reference` (1280×720, Expand). The owner's
window is 2580-2811×1343, so the panel's scale went from 1 to about 1.87. Its text and its rows are now twice the
size they were in 060, and the panel covers much of the game. The game's UI is meant to scale with the window;
the developer panel is a dense tool and is not.

## What to do

1. Give the developer panel (and the FPS HUD, if it grew the same way: compare with 060) its own scale: the 060
   size at 1080p-1440p heights (1.0 at 1080 high), growing slowly with the window (for example the square root of
   the height ratio, or a step at 2160), never larger than 1.25 at 1440p, and with a Settings › Developer row
   ("Developer panel size": 75% / 100% / 125% / 150%, default 100%) if it fits. Keep it inside the B11 safe area.
2. Keep its click targets working (the full F12 panel takes clicks) and its text sharp.
3. Small task: quick check (RULES): compile, EditMode, and pictures.

## Checks

- An EditMode test for the scale rule (1920×1080 → 1.0, 2580×1343 → about 1.1, 3840×2160 → no more than 1.5,
  the setting multiplies it).
- Pictures of F12 and Shift+F12 at 1920×1080, 2580×1343 and 3840×2160 (x-left windowed or x-boss hidden), before
  (062) and after, beside a 060 picture at 2580×1343 if the 060 player is still on the box (`/data/progress/ffxu/`).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` (RULES: test only what you touched).

## When done

Write `.scratch/dev-panel-scale/REPORT.md` in the worktree, first line `ready <sha>`: the rule, the pictures, the
EditMode totals. Commit it with `git add -f` as the last commit, and stop.
