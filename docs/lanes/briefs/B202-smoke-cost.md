# B202 smoke-cost: PyreSmoke's build costs 3.6 ms of main-thread work with 70+ flies

Found by B197 field-pyreflies' review (2026-12-10). In Zanarkand's densest pyrefly room (`zkrn03`, 74 visible flies,
Remastered) the flies add +4.08 ms of main-thread work over Classic (x-left `--exclusive`, mean), and 3.64 ms of
that is `PyreSmoke.Build` (span `smoke.build`, mean 3.637 / p95 5.230 ms). The tracker itself is under 0.1 ms. The
same `PyreSmoke` draws the opening's pyreflies (B79), death bursts (B109) and field/cutscene flies (B197), so any
room or battle with many flies pays it. The target is 120 fps with room to spare (8.3 ms of work per frame).

Code: `unity/FFXUnity/Assets/FFXU/Runtime/Effects/Remaster/PyreSmoke.cs` (`Build` `:877`, `PlacedInView` `:1023`,
`BuildPlacedTrail` `:1053`). B197's review notes are in
`/data/projects/ffx-unity/.scratch/landed/field-pyreflies/REVIEW.md` (cost table and follow-up 1).

## Do

1. **Measure first** on x-left `--exclusive` (≤300 s): `zkrn03` and `maca04` (developer saves or `--warp`), plus a
   big death burst in battle (B109's Ochu or Geneaux check) and the opening (B79). Main-thread work, render thread
   and GPU, mean + p95/p99, and GC per frame. Profile inside `Build`: where do the 3.6 ms go (ribbon samples per
   fly, per-vertex maths, mesh upload, culling, allocations)?
2. **Make it cheap without changing the look:**
   - Move the per-fly ribbon build into a Burst-compiled `IJobParallelFor` writing a `NativeArray` mesh buffer
     (`Mesh.SetVertexBufferData` / `MeshDataArray`), scheduled early and completed late, or
   - fewer ribbon samples for far or small flies (screen-size based LOD), or both.
   - Keep ×1/×2/×4 smoothness (memory rule "all 3D animation smooth") and paused-frame behaviour as they are.
   - IL2CPP-safe: no reflection, no capturing lambdas on the hot path; zero GC per frame.
3. **Nothing may look worse:** before/after pictures at the same frame in `zkrn03`, `maca04`, the opening and a
   death burst (mean RGB difference per picture, and a crop of the closest fly).
4. Fix the class: every PyreSmoke user (opening, deaths, field) gets the faster path.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Pyre|IntroPyreflies|PyreSmoke|Effect"`.
- Before/after cost table (x-left `--exclusive`): `zkrn03` main-thread work should drop by at least half of
  `smoke.build`; say the new mean/p95.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smoke-cost`).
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

Write `.scratch/smoke-cost/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
