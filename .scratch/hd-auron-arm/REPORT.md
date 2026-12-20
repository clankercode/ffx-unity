ready 9c9ff77ce

# B570 hd-auron-arm: report

Branch `lane/hd-auron-arm` in /data/projects/ffx-unity-wt/hd-auron-arm. ffxu-dev (a826d580e) is merged in.

## What was wrong

Under `--walk-leader-motion`, with the high-detail field model c103, Auron's hand hung open below his coat.
In his own moves it is tucked into the coat.

c103 carries skin only for the tucked arm, which is c003's field set (model 2). Its free arm (H140-162, the battle set) is
bones with no skin. Without its own clip, the walker rested in the battle idle 0x1000, which is the free arm's pose. That
moved the tucked hand's bones out of the coat.

## Fix (4a85dc9ab)

- `ModelRetarget` now records `BattleSetSkinned` / `FieldSetSkinned` per pose set and computes `FixedPoseSet`.
  - The value comes from which low bones each set's models alone weigh, read per glTF primitive by `ffx_model_id`, and
    whether the high skin weighs a bone mapped onto them.
  - It is exactly one set when only that set is skinned, else null.
  - Built once per pose build (cached), so no per-frame cost.
  - The log line now ends `pose sets skinned battle=… field=… fixed=…`.
- `WalkModel.TryOwnRest(visual, PoseSet, …)`: the field set rests in the member's field stand; the battle set rests in the battle idle.
  The old overload stays and means Battle.
- `WalkModel.WalkerPoseSet(ownMove, fixedSet)` is a pure helper: the fixed set wins, otherwise the set of the clip being played.
- `WalkModel.WalkerClips(…, fixedSet, …)` is the one source for the walker's clip and rest.
  `StateView3D.WalkPose` passes the retarget map's `FixedPoseSet` for a swapped HD model.
- Computed, not special-cased: no character or model IDs in the rule.

## Brief premise corrected (no new follow code)

The brief assumed the tucked hand was unmapped. The census says otherwise:

- c003→c103: exact=148, chain=3, fingers=40, jaw=1, unmatched_skinned=35.
  - All 35 unmatched skinned bones are head/face (H48-86).
  - The tucked chain H163-168 is exact/chain mapped.
  - Its fingers H175-198 are mapped by the finger pass (L105-109), and H200 is exact (L110).
  - The unmapped H172/174/179/184/189/194/199 carry no skin.
- Other pairs (unmatched skinned): c001 35, c002 35, c004 33, c005 29, c006 32, c007 32, c008 33.
  All are face bones, and all have no pose sets (null).
- The safety net already exists: `RetargetRig.BindUnmappedHelpers` / `SolveUnmappedBone` keep an unmapped bone rigid under its
  nearest mapped ancestor. I pinned this with a test instead of adding code.

## Tests (81f73cf91)

- WalkModelTests:
  - `TheWalkersOwnBonesRestOnItsSetsRest`, which covers `TryOwnRest` field/battle;
  - `TheWalkersPoseSetIsTheMeshsOneSetElseTheClipsSet`, the truth table;
  - `WithoutItsOwnClipTheWalkersFingersTakeItsRest`;
  - B568 follow-up: `TheWalkersOwnBonesRestOnItsOwnBattleIdle` is now a behaviour test. It poses own bones from the rest
    via `PoseOwnBones` and checks the bone, not the return value.
- HdPoseSetTests (synthetic):
  - `APoseSetIsSkinnedWhenTheHighSkinWeighsABoneOnlyItsPartsWeigh`;
  - `AnUnmappedSkinnedBoneTurnsWithItsMappedAncestor`.
- HdPoseSetCensusTests (skipped without `FFXU_HD_CENSUS_DIR`):
  - `HdAuronIsAFieldOnlyModelAndNoOtherPairHasAFixedSet`, which pins c003;
  - `DumpUnmatchedSkinnedBones`;
  - `DumpAuronArm`.
- Results:
  - **Fail-first** (logs/failfirst.log, failfirst-summary.txt): 264 tests, 8 failed. 5 were the new tests. The other 3 are
    pre-existing and fail only with the census env on the old hd-sleeves cache: x2_c001 missing, rig map format 2 vs 3, and
    the c008 garment worker timing. They fail the same way before and after this lane and skip without the env.
  - **After, with env** (logs/after.log): 258/4/2. The 3 pre-existing env failures, plus a tuple-assert that compared
    `(bool?,bool?)` with `(bool,bool)`. I fixed it with separate asserts before committing; it passes in the full suite.
  - **After, filtered** `WalkModel|ReserveIdle|Retarget|ModelDetail|ClothChain|Hair|HdPoseSet`, no env
    (logs/after-noenv.log): 264 total, 237 passed, 0 failed, 27 skipped.
  - **Full EditMode** (logs/full.log): 6966 total, 6913 passed, **0 failed**, 53 skipped. The known ModdingTests flake did not show.
  - `tools/unity.sh check` OK; `check-test-filter.py` OK.

## Live check

The player was built at 81f73cf91 and synced to x-boss as 9c9ff77ce. The merge changed docs only.

All 6 HD player logs say `retarget c003->c103: … unmatched_skinned=35, pose sets skinned battle=False field=True fixed=Field`.
Every run used devsave 7, x-boss headless, close `--walk-cam`, Auron at ×1 stand and ×4 walk, and exited 0 (logs/after-runs.status).

Pixel diff, before → after, ×1 stand:

| view | pixels changed |
|---|---|
| std leader motion | 0.06% |
| std own moves | 0.18% |
| HD own moves | 0.43% |
| HD leader motion | 1.33% |

The std and HD own-move changes are noise (idle phase and foliage). The HD leader-motion change is concentrated on the arm.

## Pictures (all under /data/projects/ffx-unity-wt/hd-auron-arm/.scratch/hd-auron-arm/pics/)

- Before/after arm crops, each laid out as before, after, and the own-move reference:
  - `crop-arm-lead-x1-stand.png`: before, the hand hung open below the coat. After, it curls in the coat like the reference.
  - `crop-arm-lead-x4.png`: the same at ×4 walk.
- `compare-lead-stand-full.png`: full frames, before / after / reference.
- `after-sheet.png`: side, behind and std, ×1 stand.
- After, HD under the leader's motion (`--walk-leader-motion --high-detail-field-models`), each as -x1-stand, -x1, -x4-stand and -x4:
  - `after/hd-lead-front-*.png`
  - `after/hd-lead-side-*.png`
  - `after/hd-lead-behind-*.png`
- After, HD own moves (`--high-detail-field-models`):
  - `after/hd-front-*.png`
  - `after/hd-side-*.png`
  - `after/hd-behind-*.png`
- After, std c003: `after/std-front-*.png` (own moves) and `after/std-lead-front-*.png` (leader motion).
- Before: `before1/{hd,std}-{front,lead}-x{1,4}[-stand].png`; the first round is in `before0/`.

## Decisions (made without asking, per the owner's rule)

- **No new follower code.** The census shows the tucked hand is mapped, and the existing unmapped-bone solve already follows
  the nearest mapped ancestor. A test pins that behaviour.
- **No sweep `7 15 27`.** The change is walker posing only (WalkModel and StateView3D.WalkPose) plus a cached retarget-map
  field. No shared drawing code changed.
- **Stale-player rerun.** The first after-runs used the player from 6ff6e37a1, because the new build had not been synced. I
  caught it because the log lacked the pose-set suffix. I synced, deleted those pictures and reran all 8.
- **Both boxes cleaned** (x-left empty; x-boss run folder removed, 2.5 GB).

## Follow-ups (not in scope)

- The census cache at `.scratch/landed/hd-sleeves/cache/chr` is old: no x2_c001, rig map format 2. Re-export it so the 3
  env-only census failures go green.
