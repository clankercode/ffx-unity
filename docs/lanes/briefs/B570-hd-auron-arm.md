# B570 hd-auron-arm: HD Auron's tucked arm and hand on the walking model

Follow-up to B568 walk-model-auron (owner reports, build 246, Remastered, `nagi05`; see that brief). B568 fixed the
standard models; HD Auron (c103) still shows the tucked hand hanging at the hip, before = after. Read only the
reports' text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

## What is known

B568's read-only investigation (copied to `.scratch/hd-auron-arm/HD-ARM.md` in the worktree; scripts and crops
in `.scratch/landed/walk-model-auron/hd-arm/` once B568 lands):
- c103 is modelled only in the field look: the free-left chain (137-162) has 0 skin weight, the tucked chain
  (163-200, = c003's 98-110) carries the arm. `RemapHiddenPartsMask` rightly hides nothing.
- The retarget (`ModelRetarget.BuildFromBones`, log `exact=148, chain=3, fingers=40, jaw=1, unmatched_skinned=35`)
  maps the tucked upper arm (163-171, 200) but not the tucked hand (172, 174-199), so it stays at glb bind.
- Under the leader's motion, B568's `TryOwnRest` gives unmapped bones the battle idle: for c103's field-set arm
  that is a pose set the game never shows on it.

## Do

Fix the class: choose the pose set from what the shown mesh carries, computed, not a c103 case.
1. `ModelRetarget`: record per `PoseParts` set whether the HD bones mapped from that set carry skin
   (`PoseSetSkinned`); exactly one skinned → that model's fixed set; else today's behaviour.
2. Map the tucked hand (finger pass accepts a wrist under a palm hub when the std side has the same shape); as the
   safety net for every model, any still-unmatched skinned bone follows its nearest mapped ancestor rigidly.
3. `WalkModel.TryOwnRest(..., fieldSet)` returns the member's field stand for a field-only model; a small pure
   `WalkerPoseSet` helper; `StateView3D.WalkPose` passes the fixed set in. Standard models unchanged.
4. Tests that fail first: `TryOwnRest` field/battle, `WalkerPoseSet` truth table, a followed bone turns with its
   ancestor, and an HD census (skips without `FFXU_HD_CENSUS_DIR`) that pins c103's skinned sets and dumps the
   unmatched-skinned list for every c10N.

## Checks

`tools/unity.sh check`; `tools/check-test-filter.py` then `tools/unity.sh test EditMode
"WalkModel|ReserveIdle|Retarget|ModelDetail|ClothChain|Hair"` (adjust). Pictures: x-boss headless, devsave 7, close
`--walk-cam`, HD Auron ×1 standing, ×4 walking and one leader-motion shot, front/side/behind, before/after crops of
the arm and hand, plus one standard c003 shot to show it unchanged; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hd-auron-arm`,
developer saves only. Sweep `7 15 27` if shared drawing code changes.
