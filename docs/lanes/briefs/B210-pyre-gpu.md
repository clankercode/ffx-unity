# B210 pyre-gpu: a big fiend's death costs too much GPU in Remastered

B202 smoke-cost (landed 83c22cae) moved the pyrefly ribbons to Burst jobs, so the main-thread cost of a 64-fly death
fell from +2.96 to +0.18 ms. The GPU cost did not move: a 64-fly death still adds about +1.25 ms of GPU work and fails
B109's gate of 0.5 ms per burst (B202 follow-up 2). Read first:
- `/data/projects/ffx-unity/.scratch/landed/smoke-cost/REPORT.md` and `REVIEW.md` (cost tables, the death bench);
- `/data/projects/ffx-unity/.scratch/landed/pyrefly-count/REPORT.md` (B109: the gate, how the count follows body
  size, the Ochu and Geneaux runs);
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/PyreSmoke*.cs` and its shaders.

1. **Find where the GPU time goes** in a big death: overdraw of the additive ribbons and cores (screen area ×
   layers), vertex count, the number of draw calls and material/pass switches, blending or depth state, any extra
   pass (soft particles reading depth, the glow/bloom feed). Measure with the GPU timers we already use, not guesses.
2. **Cut it for every pyrefly** (battle deaths, field flies, the opening, cutscene flies), not one case: for example
   one batched draw for all flies, fewer overlapping layers where they add nothing visible, a cheaper core, LOD by
   screen size. The look must stay the same at ×1/×2/×4 and paused: compare same-frame pictures against `ffxu-dev`
   (crop the nearest fly at 3440×1440; mean |RGB| difference per crop) and keep `--pyre-smoke-managed` working.
3. **Pass the gate:** a 64-fly death within 0.5 ms GPU per burst on x-left, and Zanarkand's densest room (zkrn03) no
   worse than today.

## Checks

- `tools/unity.sh check`; then `tools/unity.sh test EditMode "Pyre|PyreSmoke|IntroPyreflies|FieldPyrefly|Effect"`.
- x-left `--exclusive` (≤300 s): the 64-fly death bench, a real big death (Ochu or Geneaux, B109's battles) and
  zkrn03: GPU mean + p95, main-thread work, render thread, 0 B GC, before and after.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pyre-gpu`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` reaches most fights). Never use an owner save and never open
    `~/.config/unity3d/`. Never touch windows on this machine's desktop.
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
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID and keep working. Don't end
  your turn to wait.

## When done

Write `.scratch/pyre-gpu/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures and crops in `.scratch/`, the checks with numbers,
  the cost table (GPU mean + p95, main-thread work, render thread, GC), and the owner-check text.

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
