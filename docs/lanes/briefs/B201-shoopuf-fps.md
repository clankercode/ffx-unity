# B201 shoopuf-fps: the Shoopuf ride cutscene can't hold 120 fps

Owner bug report (2026-12-10 03:38, build 105, Remastered, ×1.5, cutscene "Riding the Shoopuf" `genk10`, map 291),
read-only copy: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0338_genk10/`:
"can't sustain 120fps in this cutscene, not sure why". The owner plays at 3440×1440 FullScreenWindow, render scale
1.00, upscaler 2, anti-aliasing 1, UI scale 0.80, on the Radeon 8060S (the same GPU as x-boss).

## Do

1. **Measure on HEAD first** (build 105 is old; later lanes changed water, flora, reflections and fire): reach
   `genk10` with a developer save or `--warp`/room tools and play the ride cutscene, at ×1 and ×1.5, at 3440×1440
   on x-boss (the owner's GPU) and on x-left. Report main-thread work (minus sleeps and waits), render thread and
   GPU, mean + p95/p99 (memory rule "frame time is work, not the gap"), per FFXU system (F12 frame audit, B71) and
   per render pass, and which ones are over the 8.3 ms budget.
2. **Find the cause:** the Moonflow water (B127/B142/B186 reflections and refraction), flora/grass (B199 is working
   on genk rooms' flora at the same time; don't touch flora code, report numbers to the lead), pyreflies, the
   Shoopuf and its riders, shadows, SSAO, or the upscaler at 3440×1440. Say which with numbers.
3. **Fix the class, not the instance:** whatever is slow here is slow in other big water rooms too; fix the shared
   cause and give a census of the other big outdoor/water rooms before and after.
4. Nothing may look worse: before/after pictures at the same frame.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode <filter for what you touched>`.
- 120 fps held (p95 under 8.3 ms of work) through the ride on x-boss at 3440×1440, or the reason it can't with the
  numbers and the next step.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/shoopuf-fps`).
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

Write `.scratch/shoopuf-fps/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
