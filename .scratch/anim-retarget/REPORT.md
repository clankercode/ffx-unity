ready 204df8ce

# B168 anim-retarget (animation layer lane 4): report

Branch `lane/anim-retarget`, base ffxu-dev 73ed237a. Commits:
- 3347036d retarget job, stand-in humanoid, identity rig
- 1b8854c3 hips from the ankles, bare `--anim-report`, docs
- 204df8ce identity report measures against the spec's blend (nlerp, as the job does)

## What was built

- `Runtime/Animation/RetargetJob.cs`: Burst `IJobParallelFor` inside PoseBatch, one item per retargeted
  character. It decodes the game's element globals (row-major 4x4, y-down; identity matrix = not posed,
  zero determinant = hidden) for this update and the one before, blends them at Alpha (nlerp rotation, lerp place,
  spec §4.4), and retargets parents-first through the rig. It writes the NativePose arrays that ApplyBonesJob writes
  (into `_buf0`, with Blend off for retarget items, so the blend isn't done twice). Cuts snap (no blend across a cut, a
  hidden element or a different motion).
- `Runtime/Animation/RetargetRig.cs`: built once per model from RigMap FORMAT 2. Per bone: game element, rest
  rotations both sides, and the hips' place scale. Hips are scaled by leg length (hips−ankle, shown/game), anchored
  at the ankles: party maps (root on the floor) and NPC maps (root at the hips) both put their feet on the ground.
  `--anim-standin-hips=height` switches to whole height, kept for comparison only. `RetargetRig.Identity` is the
  identity rig that the seam uses.
- `Runtime/Animation/StandInHumanoid.cs`: a stand-in humanoid built in code (31 bones, 22 on the canonical rig),
  capsule limbs on one material. It needs no game data and works in either look. It is chosen with
  `--anim-standin=<model>[,model...]|all`, with no menu row.
- `Runtime/Animation/RetargetReport.cs`: `--anim-report` logs once a second per character. For identity rigs it
  gives the worst bone angle and distance against the game. For stand-ins it gives the foot slide: drawn foot travel
  along the ground while the game's foot is planted (under 2.5 u/s), per planted second and as a share of height.
- `PoseJobs.cs` / `StateView3D.cs`: the batch takes retarget items next to its usual items. Classic schedules no job
  and allocates nothing (the retarget path is skipped when no rig is attached). `--rig-seam=identity` attaches the
  identity rig in Remastered, so the game's pose comes through the whole new path.
- `docs/dev-tools.md`: new section "The retarget (lane B168)".
- Tests: `Tests/EditMode/RetargetTests.cs` (12), asmdef gets Unity.Mathematics.

## Checks (numbers)

- `tools/unity.sh check` at 204df8ce: compile ok, EXIT 0.
- EditMode `Retarget`: 12/12. Identity worst 0.00000°, 2.4e-6 units. Classic is bit-equal with the retarget pass
  in the batch, including the swapped BoneDriver case (`ClassicIsBitEqualWithTheRetargetPassInTheBatch`), and
  turning the retarget off gives the Classic pose back. Brief filter
  `Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion`: 228/229 pass, 0 fail, 1 skipped (at 3347036d).
  Later commits only touch RetargetRig hips, the report flag and the report's reference blend; the Retarget 12/12
  rerun covers them.
- Identity live (devsave 7, Remastered, `--rig-seam=identity`, x-left, build 204df8ce, 413 frames): c001, n172,
  n173, n174, n175, n176 all max 0.0000°, mean 0.0000°, maxDist ≤ 0.00007. Budget is < 0.05°. The selftest
  game-frames run passed: 60.2 fps, characters blended in 3809 of 3831.
- Stand-in live, all PASS in both looks:
  - field, devsave 7: c001 Tidus, c005, n172–n176 (22 mapped of 31 bones each).
  - battle, devsave 12 `--battle=34,0,0`: c001, c002 Yuna, c006 Lulu, n216–n218.
- Kimahri onto the stand-in: devsave 12 `--battle=34,0,0 --party=020305000104ff06` (Auron, Kimahri, Lulu),
  `--selftest-pose --anim-standin=all`, Classic. c004 is shown as the stand-in (22 mapped of 31, hips LegLength
  x0.0795), and so is c003 Auron (x0.0862). Pose PASS. He fights with his lance in hand: see the picture below.
- Classic exact: `tools/xleft.sh sweep 7 15 27` 3/3 PASS, 3 exact map/update matches, mean RGB 9.246 / 6.9 / 6.667
  (within 12/255).

## Foot slide (leg-length hips, slide per planted second)

| where | look | char | slide u/s | % height/s |
|---|---|---|---|---|
| field devsave 7 | Classic | c001 Tidus | 0.318 | 1.77 |
| field devsave 7 | Remastered | c001 Tidus | 0.232 | 1.29 |
| field devsave 7 | Classic, `hips=height` | c001 Tidus | 0.421 | 2.34 |
| battle devsave 12 | Classic | c001 Tidus | 0.641 | 3.56 |
| battle devsave 12 | Classic | c002 Yuna | 0.466 | 2.59 |
| battle devsave 12 | Classic | c006 Lulu | 0.213 | 1.18 |
| battle devsave 12, Kimahri party | Classic | c003 Auron | 0.278 | 1.54 |
| battle devsave 12, Kimahri party | Classic | c004 Kimahri | 0.645 | 3.58 |
| field devsave 7 | Classic | NPCs n172–n176 | 0.50–1.45 | — |
| field devsave 7 | Classic, `hips=height` | NPCs | 0.49–0.87 | — |

In the EditMode squat test, foot error is 0.2787 by leg length vs 0.4592 by height. Leg length is the default.

## Cost (x-left `--exclusive`, each run ≤ 150 s; before = progress build 100, after = 204df8ce's build)

Main-thread work minus present wait, render thread and GPU, in ms (mean / p95 / p99), plus GC per frame:

| scene | run | main work | render thread | GPU | GC KB/frame |
|---|---|---|---|---|---|
| luca | before | 2.398 / 3.744 / 4.213 | 0.574 / 0.781 / 0.854 | 1.225 / 1.310 / 1.321 | 9.698 |
| luca | after (Classic) | 2.409 / 3.750 / 4.211 | 0.568 / 0.775 / 0.847 | 1.225 / 1.306 / 1.330 | 9.754 |
| luca | all stand-in | 2.053 / 3.445 / 3.881 | 0.557 / 0.785 / 0.854 | 1.283 / 1.404 / 1.419 | 9.304 |
| luca-rem | before | 3.069 / 4.320 / 5.164 | 0.800 / 1.079 / 1.180 | 2.314 / 3.306 / 3.765 | 20.813 |
| luca-rem | after | 3.046 / 4.264 / 4.899 | 0.818 / 1.116 / 1.201 | 2.314 / 3.317 / 3.780 | 20.853 |
| luca-rem | all stand-in | 2.678 / 3.969 / 4.544 | 0.772 / 1.074 / 1.184 | 2.074 / 3.145 / 3.530 | 19.638 |
| kami01 | before | 2.874 / 5.379 / 5.743 | 0.541 / 0.743 / 0.798 | 0.910 / 0.946 / 0.952 | 0.567 |
| kami01 | after | 2.926 / 5.425 / 5.818 | 0.541 / 0.737 / 0.798 | 0.918 / 0.946 / 0.958 | 0.477 |
| kami01 | all stand-in | 1.708 / 2.910 / 3.417 | 0.467 / 0.650 / 0.768 | 0.863 / 0.882 / 0.886 | 0.438 |
| battle | before | 2.882 / 4.376 / 4.877 | 0.985 / 1.281 / 1.498 | 1.462 / 1.503 / 1.523 | 0.870 |
| battle | after | 2.837 / 4.229 / 4.694 | 0.982 / 1.313 / 1.450 | 1.466 / 1.504 / 1.518 | 1.129 |
| battle | all stand-in | 2.313 / 3.152 / 3.627 | 0.761 / 1.057 / 1.198 | 1.423 / 1.459 / 1.476 | 0.877 |

- Classic after vs before (mean / p99 main work): luca +0.010 / −0.002, luca-rem −0.023 / −0.265, kami01
  +0.052 / +0.075, battle −0.045 / −0.183. That is within budget (+0.25 / +0.5). Render thread and GPU are flat.
- GC: the baseline is not zero (the scenes allocate before this lane), and Classic allocates nothing new by design:
  no job, no arrays. The deltas (+0.06, +0.04, −0.09, +0.26 KB/frame) are run-to-run noise around the baseline.
  The battle +0.258 is the largest, and the stand-in battle run is +0.007.
- All on the stand-in: main work is lower in every scene (−0.35 to −1.17 ms mean). The stand-in has fewer
  draws and no cloth, so this is not a like-for-like retarget cost. The retarget's own probe
  (`probe/pose/retarget`) is 0.035–0.080 ms mean and 0.15–0.48 ms p99. Most of the p99 is `retarget.pack`, the
  main-thread decode/pack.
- GPU during the run (every run): others 0.4–0.6% on average, ≤ 1.4% at most (gnome-shell).

## Pictures and clips (`.scratch/anim-retarget/pics/`, not in git)

- `standin-field-classic.jpg`, `standin-field-remastered.jpg`: devsave 7, Tidus + NPCs on the stand-in.
- `standin-field-classic-devsave7.mp4`: a 5 s clip at 60 fps.
- `standin-battle-classic.jpg`, `standin-battle-classic-devsave12.mp4`: devsave 12 battle 34,0,0.
- `standin-battle-kimahri-classic.jpg`: Kimahri, Auron and Lulu on the stand-in, with Kimahri's lance in hand.
- Live logs: `.scratch/anim-retarget/live/*/player.log`; summary in `live/summary.txt`; benches in
  `bench-{before,after,standin}/`; `cost.md`; `sweep.log`.

## Follow-ups for lanes 5–8

1. `retarget.pack` p99 (up to 0.48 ms with all characters on the stand-in): move the element decode into the job
   (read the snapshot's element block from a NativeArray), so the main thread only copies one block.
2. NPC foot slide (0.5–1.45 u/s) is higher than for the party. NPC maps hang from the root at the hips, and their
   ankle/leg proportions differ more from the stand-in. Foot IK (planting) belongs to the IK lane; it should read
   the report's planted flag.
3. Battle slide is about 2× field slide (Tidus 0.64, Kimahri 0.65 u/s). Battle motions step in place with wide
   stances. Stride scaling by leg length alone doesn't hide that; IK foot locks would.
4. The stand-in has no blink, cloth, face, or weapon-to-hand offsets of its own. Weapons follow the hand element
   (Kimahri's lance looks right). Unmapped helpers (9 of 31 stand-in bones, the game's extra elements such as
   Kimahri's tail and the hair and cloth chains) are not driven. A real replacement model needs a map for them, or
   they need to follow their parent.
5. The game-frames self-test ignores `--party`. Kimahri was checked with `--selftest-pose`, which honours it.
