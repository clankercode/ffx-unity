# B195 cutscene-smooth: stutter in Mushroom Rock cutscenes at ×2

Owner bug report (2026-12-10 01:59, build 105, Remastered, ×2, Mushroom Rock Ridge cutscene), read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0159_kino02/`:
"some framiness sometimes on some of these scenes".

Code: B27 game-frames (update cursor + effect blend above ×1), B36 smooth-3d, B146 follow-smooth, B169
anim-drawn-moment, B190 speed-fixes, the frame-time memory rule (cite work, not gaps). Read their notes first, and
the report's `player-log-tail.txt` and `snapshot.txt`.

## Do

1. Reproduce the kino02 cutscenes (the crusade gathering, Sinspawn Gui before and after) at ×1, ×2 and ×4 with a
   developer save, on x-left with `--exclusive` for timing. Measure what stutters: whole-frame hitches (main-thread
   work, render, GPU, loads), or one thing stepping (camera, a model, effects, the sky) at game rate instead of
   blending.
2. Fix the shared cause for every cutscene that has it: a census over at least 10 cutscenes (several areas) with a
   stepping/hitch metric before and after.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cutscene|Smooth|Frame|Camera|Anim"`.
- Before/after 60 fps clips at ×2 and the per-frame numbers (work, render, GPU: mean, p95, p99).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-smooth`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/cutscene-smooth/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
