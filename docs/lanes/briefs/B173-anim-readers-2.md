# B173 anim-readers-2: every bone reader works on a replacement model (animation layer, lane 8)

The owner approved the animation layer (2026-12-08 20:4x, all eight questions in §10 as recommended). This is §9
lane 8. Its inputs are lanes 1-5:
- B156 anim-rig-maps (`<model>.rig.json`);
- B157 anim-snapshot (the game's blend data);
- B166 anim-rig-seam (`Runtime/Animation/`: `IRigView`, `ClassicRigView`, sockets; camera eye, shadows and blink
  already read through it);
- B168 anim-retarget (`RetargetJob`, `RetargetRig`, `StandInHumanoid`, `--anim-standin`);
- B169 anim-drawn-moment (landed 9eccc13e): sockets from job globals.

Spec: `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. Read §1, §2.3 (who reads bones), §4.5, §4.7,
§7 and §8 first. Then read the "Animation layer" entry in `docs/lanes/BACKLOG.md` (the B156-B169 notes) and
`.scratch/landed/anim-drawn-moment/REPORT.md` and `REVIEW.md` in the main tree (`/data/projects/ffx-unity`),
especially their follow-ups for lane 8.

## What to build

Move the remaining readers in §2.3 off classic element numbers, `SkeletonNode_` names and classic transforms onto
`IRigView` (bone by canonical name, socket frame, shown skinned renderers). Classic implements the seam with today's
numbers.

1. **Ragdolls** (`Battle/Ragdolls/`).
   - `RagdollModels`/`RagdollPlan` build bodies and joints from the shown model through the rig.
   - `RagdollDirector`'s weapon grip, nearest bone and get-up run cycle (`GamePose`, `GameBonePose`) read through the
     rig, so the run cycle feeds the retarget on a replacement.
   - Lane 5's follow-up: sockets read pre-override job globals. When a `BodyOverride` (ragdoll) is active, blend the
     override before socket reads, so a held prop follows a falling replacement.
2. **Cloth modes.** Cloth and hair on a replacement follow the shown bones. Lane 5's follow-up: unmapped helpers
   (tail, hair, cloth chains) still sit at rest on the stand-in. Drive them from the nearest mapped bone, or from
   cloth.
3. **Portraits.** `BattlePortraits`, `PortraitFraming` and `PortraitBody.Sample` frame the `Head`/`Neck` bones and
   sockets of the shown model, not `"SkeletonNode_<element>"`.
4. **`BodySampler`** samples the shown model's skinned renderers (pyreflies and effects on a replacement body).
   `LoopSubdivider` stays classic-only and is skipped on replacements.
5. **The non-uniform root scale** in `RetargetRig.cs:510` (lane 5 review): handle it or guard it with a test.
6. **The nit** at `StateView3D.cs:2008`: `ElementFrame` gets `holder.FramePrevious` without the
   `prop.FramePrevious` guard.

Out of scope: IK (lane 7's follow-up), clip overrides (lane 7, B172, running at the same time), B90 `c10x` (lane 6),
creature rigs (lane 9).

## Classic does not change

Every reader on Classic gives the same numbers as now (an EditMode test per reader through `ClassicRigView`), and no
new work runs for a classic character.

## Checks (spec §7)

- **Replacement readers:** with `--anim-standin=all`:
  - devsave 12 `--battle=34,0,0`: a ragdoll death and get-up with a held weapon, the CTB portraits framing the
    stand-ins' heads, and pyreflies on a stand-in body;
  - devsave 7: cloth and hair.
  Pictures for each. A self-test or log line that shows every reader in §2.3 used the rig.
- **Classic exact:** `tools/xleft.sh sweep 7 15 27` exact, and a Classic ragdoll battle as before (R5's self-test).
- **Cost:** one battle bench on x-left `--exclusive` (≤300 s), Classic and the stand-in. Main-thread work, render
  thread and GPU (mean, p95, p99), and GC. Classic must not change; on the stand-in, +0.25 ms mean is the guide.
- **Tests and build:**
  - Native: only if you touch it.
  - `tools/unity.sh check`.
  - `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Ragdoll|Cloth|Portrait|BodySampler|GroundShadow|Camera"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-readers-2`)
    and `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- B158 hd-faces (cloth transfer, `ModelRetarget`) is in review and may land while you work. Merge `ffxu-dev` when the
  lead says so, and resolve cloth conflicts in favour of both.

## When done

Write `.scratch/anim-readers-2/REPORT.md`:
- line 1: `ready <sha>`;
- then each reader moved (file:line, before and after), the Classic-equal tests, the replacement pictures, the cost
  table, and follow-ups for lanes 9-10.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
