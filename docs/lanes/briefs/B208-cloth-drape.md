# B208 cloth-drape: FFXU's cloth hangs like the game's, and settles off the main thread

Follow-ups from B194 hd-sleeves (landed 2543274f). Read its report and review first:
`/data/projects/ffx-unity/.scratch/landed/hd-sleeves/REPORT.md` (Accuracy, Follow-ups) and `REVIEW.md` (lines 40-85).

FFXU runs its own position-based cloth (`ClothFallback.cs`, Burst step `ClothFallbackJob.cs`) for the parts the game
doesn't drive (culled characters in the Third and Free cameras, and 8 c10x parts with no c00x counterpart).

1. **Drape:** where the game's cloth barely moves (Yuna standing in bvyt09, Auron's and Seymour's short parts),
   FFXU's cloth hangs about 0.5 bind units looser than the game's, so the self-test's accuracy check fails in
   bvyt09 ×1 (mean 1.76 vs 1.43) and kino07 ×1 (p95 10.83 vs the 0.8× margin). Find the cause: the game's own cloth
   parameters (stiffness, bending, damping, gravity, the per-vertex pin weights) are readable from the model data
   or from the core's cloth step (read-only `upstream/` and ffx-rust); use them per part instead of one tuning. Fix
   it for every part and every character, not one sleeve. Show it: accuracy ×1/×2/×4 in kino07 and bvyt09, PASS.
2. **The accuracy self-test samples nothing at kino07 ×4**: the walk runs into a scene event. Lift the walk out of
   scene events (or reorder it) so every speed gets samples.
3. **`Start`'s 36-step settle runs managed on the main thread** on cuts, room changes and re-entries. Run it in the
   Burst job; show the main-thread spike before/after (cut and re-entry frames, mean + max).

Out of scope: chocobo/Shoopuf/airship rides (no developer save rides them), Wakka's hair.

## Checks

- `tools/unity.sh check`; then `tools/unity.sh test EditMode "Cloth|ClothFallback|ClothView|ModelDetail"`.
- The hd-sleeves self-test in kino07 (devsave 44) and bvyt09 (devsave 73), Third and Free camera, ×1/×2/×4:
  driven, bind-pose, stretch, slip and accuracy, before/after.
- Cost on x-left `--exclusive` (≤300 s), kino07 Third camera: main-thread work, render thread, GPU (mean + p95),
  0 B GC.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-drape`).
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
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID and keep working. Don't end
  your turn to wait.

## When done

Write `.scratch/cloth-drape/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after evidence paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95), and the owner-check text (what to try in the next
  build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
