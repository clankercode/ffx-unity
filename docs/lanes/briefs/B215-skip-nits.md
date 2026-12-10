# B215 cutscene-skip-nits and klyt00 setup cost

Two small items from reviews (`docs/lanes/BACKLOG.md`):

1. **Cutscene skip nits** (re-review of eb99f9f, landed 0a38773):
   - choosing ×8 by hand during a skip still restores the earlier speed when the skip ends: a hand-picked speed
     during a skip should stay;
   - while the window is unfocused, ×8 keeps running with no taps until control returns: follow the focus rules of
     B34 `focus-audio` / B61 `background-power` (look at how they pause or keep going).
   Fix both with EditMode tests.
2. **klyt00 room setup cost** (B100 kilika-flora follow-up 4): with the flora rules on, klyt00's first 0.6 s costs
   51.5-62.1 ms main-thread work vs 38.6-41.3 ms off (once per room; cause not isolated). Profile the room's set-up
   (BenchProbe spans or the profiler marker log), find what the rules add, and move it off the main thread or cut it,
   for every room, not just klyt00. Measure 5 rooms before/after.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "CutsceneSkip|Speed|Flora|Foliage"`.
- Cost on x-left `--exclusive` (≤300 s): set-up main-thread work in klyt00 and 4 other natural rooms, before/after;
  steady-state cost unchanged.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, self-test lines, numbers and tests. If a
  picture must be judged, say so in the report and the lead will have it looked at.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/skip-nits`).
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

1. Write `.scratch/skip-nits/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each cause and fix (file:line), the evidence paths in `.scratch/`, the checks with numbers, the cost
     (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (or "nothing to
     try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
