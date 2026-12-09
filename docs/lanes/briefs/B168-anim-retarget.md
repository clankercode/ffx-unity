# B168 anim-retarget: the game's pose on any shown model (animation layer, lane 4)

The owner approved the animation layer (2026-12-08 20:4x, all eight questions in §10 as recommended). This is §9
lane 4. Its inputs are lanes 1-3:
- B156 anim-rig-maps (`<model>.rig.json`);
- B157 anim-snapshot (the game's blend data in the snapshot);
- B166 anim-rig-seam (landed f3dbe987): `Runtime/Animation/`, with `IRigView`, `ClassicRigView`, `RigMappedView`,
  the `RigRetarget` global-rotation helpers and `--rig-seam=identity`.

Spec: `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. Read §1, §4.1, §4.2, §4.4, §4.5, §4.7, §4.8, §7
and §8 first. Then read the "Animation layer" entry in `docs/lanes/BACKLOG.md` (the B156, B157 and B166 notes and their
follow-ups) and `.scratch/landed/anim-rig-seam/REPORT.md` and `REVIEW.md` in the main tree.

## What to build

1. **`RetargetJob`** (Burst, `IJobParallelFor` over characters, in the `PoseBatch` pipeline of `PoseJobs.cs`), §4.2:
   - **Per update:** decode the game's element globals to a rotation and a position (the prototype's "B update").
   - **Per drawn frame:**
     - blend the globals at `Alpha` (rotation nlerp, position lerp), §4.4;
     - retarget onto the shown rig parents first: a mapped bone takes `K⁻¹ R(G_e) O` and is then swung so its mapped
       child points where the game has that child's element;
     - an unmapped bone keeps its rest;
     - the `Hips` take the game's joint scaled by the alignment.
   - Write the result into the same `NativePose` arrays `ApplyBonesJob` already writes to transforms. Reuse
     `ApplyBonesJob`, the `TransformAccessArray` and the change-only writes.
   - A cut (`GameStateView.Cut`, a warp, a motion change with no blend) snaps, as today.
   - Use B166's `RigRetarget` global-rotation helpers, with the static Chest and Neck helpers.
2. **Hips scaling by leg length, not total height** (§8 risk; B166 follow-up). Measure foot slide on the stand-in and
   report it.
3. **The stand-in humanoid, made in code.** It is original, has no game data, uses the canonical bone names, and is
   built like gd-ffx's `StandInHumanoid`. A dev switch shows it in place of a chosen character in either look, e.g.
   `--anim-standin=<model>`, with no menu row yet. It gives lanes 5-8 a replacement to test on until the content-pack
   loader exists.
4. **Classic does not change.** No job is scheduled, nothing is built and nothing is allocated for a character
   showing its classic model. `BoneDriver` and `ApplyBonesJob` keep their numbers. `--rig-seam=identity` keeps
   working, and through the retarget an identity rig must reproduce the game's pose.

Out of scope: lane 5 (drawn-moment smoothing at speed beyond the plain `Alpha` blend), lane 6 (B90 `c10x` onto the
layer, waiting on B158 hd-faces), lanes 7-10.

## Checks (spec §7)

- **Identity:** an identity rig reproduces the game's pose to under 0.05°, as an EditMode test on recorded globals
  and live with `--rig-seam=identity` on devsave 7.
- **Stand-in:**
  - Tidus driven onto the stand-in in field devsave 7 and battle devsave 12 `--battle=34,0,0`. Devsave 7
    `--battle=8,0,4` stalls (B166).
  - Kimahri onto the stand-in.
  - Both looks, with pictures and a short clip in `.scratch/`, plus a foot-slide number.
- **Classic exact:** `tools/xleft.sh sweep 7 15 27` exact. The seam's bit-equal EditMode test gains the
  swapped-BoneDriver (retarget) case that the B166 review asked for.
- **Cost (§4.8):**
  - The four bench scenes before and after, on x-left `--exclusive`, each run ≤300 s.
  - Main-thread work, render thread and GPU: mean, p95 and p99, and GC.
  - Once Classic, once with every character on the stand-in.
  - Budget: +0.25 ms mean, +0.5 ms p99 and 0 B GC a frame. It is a guide; slightly over is fine.
- **Tests and build:**
  - Native: only if you touch it (`tools/native.sh clippy` and `test`).
  - `tools/unity.sh check`.
  - `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-retarget`)
    and `--mute`.
  - Developer saves only. Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/anim-retarget/REPORT.md`:
- line 1: `ready <sha>`;
- then what was built, the checks with their numbers, the cost table, the foot slide, the pictures' paths, and
  follow-ups for lanes 5-8.

Commit it last with `git add -f`. Clean your run folders on both boxes. Send the lead (team-lead) line 1 and a
five-line summary.
