# B169 anim-drawn-moment: retargeted characters smooth at every game speed and frame rate (animation layer, lane 5)

The owner approved the animation layer (2026-12-08 20:4x, all eight questions in §10 as recommended). This is §9
lane 5. Its inputs are lanes 1-4:
- B156 anim-rig-maps (`<model>.rig.json`);
- B157 anim-snapshot (the game's blend data in the snapshot);
- B166 anim-rig-seam (`Runtime/Animation/`, `IRigView`, sockets, `--rig-seam=identity`);
- B168 anim-retarget (landed 47ac84ea): the Burst `RetargetJob` in `PoseBatch`, `RetargetRig`, the code-built
  `StandInHumanoid` (`--anim-standin=<model>[,model...]|all`) and `--anim-report`.

Spec: `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. Read §1, §4.2, §4.4, §4.5, §4.8, §7 and §8
first. Then read the "Animation layer" entry in `docs/lanes/BACKLOG.md` (the B156, B157, B166 and B168 notes) and
`.scratch/landed/anim-retarget/REPORT.md` and `REVIEW.md` in the main tree (`/data/projects/ffx-unity`), especially
their follow-ups for lanes 5-8.

## What lane 4 already does

`RetargetJob` decodes the element globals of this update and the one before, blends them at `Alpha` (rotation nlerp,
position lerp) and retargets. A cut (`GameStateView.Cut`, a hidden element, a different motion) snaps. Classic keeps
`BoneDriver` exactly. What is not yet proven is that this stays smooth above ×1 and at high frame rates.

## What to build

1. **Smooth at every speed and frame rate** (§4.4, §7). Above ×1 the update cursor (`Effects/UpdateCursor.cs`, B27)
   shows updates in order and `GameStateView.Span` (`TicksBetween`) widens the cut limits. Make the retarget path
   use the same past/present pair and `Alpha` as the update cursor, so a retargeted character never steps, jumps
   back or freezes at ×1, ×2, ×4 and 60, 90, 120, 144 fps. Its timing must stay locked to the character's root,
   the camera and the classic props (the same one-update lag; owner answer 6: sample at `Alpha`).
2. **Cuts at speed.** A cut is a cut at every speed: a warp, a battle start or end, a motion change with no blend,
   a hidden element. A widened `Span` must not hide a real cut or turn a normal step into one. Use B157's hokan
   (blend frames) where the game blends motions, so a blended motion change is not snapped.
3. **Lane 4's follow-ups that belong here:**
   - Move the element decode into the job (read the snapshot's element block from a NativeArray), so the main thread
     only copies one block. `retarget.pack` p99 is up to 0.48 ms today.
   - Socket placement (about 15 µs a prop) reads the shown bones from the job output instead of Transforms, or
     caches each attach point's relation per update.
   - An identity test against an independent reference (slerp at small angles, not `RetargetJob.Blend` itself),
     and an explanation of the single-frame 0.48° / 0.52° identity peaks on NPCs n175/n176 (devsave 7).
4. **Classic does not change.** No job is scheduled, nothing is built and nothing is allocated for a character
   showing its classic model; `BoneDriver`, `ApplyBonesJob` and their timing keep their numbers.

Out of scope: IK and foot planting (lane 7's baseline is the slide report), B90 `c10x` (lane 6, waits for B158
hd-faces), clip overrides (lane 7), readers (lane 8), creatures (lane 9).

## Checks (spec §7)

- **Smoothness:** with `--anim-standin=all`, on devsave 7 (field) and devsave 12 `--battle=34,0,0` (battle), use
  `--selftest-game-frames` (see `docs/dev-tools.md`) at ×1, ×2, ×4 and 60 / 144 fps caps. Measure per drawn frame
  the stand-in's bone motion: no frame that repeats the last pose while the game moved, no backward step, no jump
  larger than the game's own motion over that interval. Report the worst frame per case, and keep 60 fps clips of
  ×1 and ×4 in `.scratch/`.
- **Cuts:** a warp (`--selftest-room-warp`), a battle start and end, and a motion change with hokan: snapped or
  blended as the game does, at ×1 and ×4.
- **Identity:** the new independent-reference EditMode test under 0.05°, and live `--rig-seam=identity` on devsave 7.
- **Classic exact:** `tools/xleft.sh sweep 7 15 27` exact.
- **Cost (§4.8):** one field and one battle bench scene before and after on x-left `--exclusive` (each run ≤300 s),
  Classic and all on the stand-in. Main-thread work, render thread and GPU: mean, p95 and p99, and GC. Budget:
  +0.25 ms mean, +0.5 ms p99, 0 B GC a frame against Classic. It is a guide; slightly over is fine.
- **Tests and build:**
  - Native: only if you touch it (`tools/native.sh clippy`, `build linux`, `install-unity linux`, `test`).
  - `tools/unity.sh check`.
  - `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion|UpdateCursor"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-drawn-moment`)
    and `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/`. Keep raw clip
  frames out of the report folder once the clips are made.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step; don't hold a day's work uncommitted.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/anim-drawn-moment/REPORT.md`:
- line 1: `ready <sha>`;
- then what was built, the smoothness table (case, worst frame, before/after), the cut cases, the identity numbers,
  the cost table, the pictures' and clips' paths, and follow-ups for lanes 6-8.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
