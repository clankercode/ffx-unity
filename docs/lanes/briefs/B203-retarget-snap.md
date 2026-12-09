# B203 retarget-snap: retargeted models still lerp a mirrored bone's scale through zero

Found by B191 battle-models' review (2026-12-10, follow-up 3). The game mirrors some bones between updates (the
sign of a scale axis flips). B191 made `StateView3D`/`PoseJobs` snap such a pose to the nearer hand instead of
lerping the signed scale through zero (commit 4640ad46; tests `MirroredBoneBlendTests.cs`), which fixed Ipiria's
mouth spike and the lizard family's tongues. But `RetargetJob.Blend`
(`unity/FFXUnity/Assets/FFXU/Runtime/Animation/RetargetJob.cs:331`, used at `:277` and from
`StateView3D.cs:854`) still lerps signed scale, so retargeted models (HD field models, B172 animation clip
overrides, high-detail swaps) can still collapse or flip for a frame when the game mirrors a bone.

## Do

1. **Find the class:** list every blend of bone transforms between updates (`RetargetJob.Blend`, `PoseJobs`,
   `StateView3D`, ragdoll hand-off, cloth/hair roots, anything else) and which ones still lerp signed scale or
   quaternions across a hand flip. Use B191's rule (same-hand lerp, opposite-hand snap to the nearer update, and
   collapsed bones snap together with their children) in one shared helper, not copies.
2. **Prove it live:** a retargeted model whose bones mirror: find one with the census tooling B191 added
   (`SpikeCensus.cs`, `PoseSelfTest.cs`) in HD field models and clip overrides; record before/after at ×1, ×2 and ×4
   in both looks. 0 drawn faults after.
3. Add EditMode tests for the retarget path beside `MirroredBoneBlendTests.cs`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Retarget|Mirrored|Pose|Anim|ModelDetail|Hair|Cloth"`.
- The census before/after with numbers; cost flat (main-thread work mean/p95 in a busy HD room).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/retarget-snap`).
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

Write `.scratch/retarget-snap/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
