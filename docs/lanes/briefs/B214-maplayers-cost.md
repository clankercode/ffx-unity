# B214 maplayers-cost: 2D-room map layer reads and overlay leftovers

B164 `water-edges` follow-ups (a)-(c) and task #67 (`docs/lanes/BACKLOG.md`, B164 entry; room-animations review nit):

1. `Runtime/MapLayers.cs:303` reads layer states every tick in every 2D room, not only with an overlay up. Read
   them only when something uses them, and measure main-thread work before/after in a 2D room (bsil00 or kami00).
2. `MapLayers.cs:304`: an old plug-in (no layer-state export) draws the overlay rooms' layers always; make it fall
   back to the right default and log once.
3. The overlay pass sets ZWrite 0 on shared materials and never restores it (safe today); restore it, with a test.
4. Task #67: layers read but not shown outside the camera-valid Tick (`MapLayers.cs:87`): show them correctly when
   the camera isn't valid yet (first frames of a room), or explain in the report why that is right.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MapLayers|Water|Overlay|Room"`.
- Cost on x-left `--exclusive` (≤300 s) in bsil00 and one plain 2D room: main-thread work, render thread, GPU
  (mean + p95), GC per frame, before and after.
- `tools/xleft.sh sweep 7 15 27 18 45 52` stays exact (the 2D rooms in it).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, self-test lines, numbers and tests. If a
  picture must be judged, say so in the report and the lead will have it looked at.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/maplayers-cost`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/maplayers-cost/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each cause and fix (file:line), the evidence paths in `.scratch/`, the checks with numbers, the cost
     (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (or "nothing to
     try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
