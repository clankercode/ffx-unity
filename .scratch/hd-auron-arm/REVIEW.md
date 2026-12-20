land with follow-ups
reviewed head d2827a4e1 (fixes on top: d97c084fc)

# B570 hd-auron-arm: review (Opus, high)

## Findings

1. **The pose-set record is computed, not keyed on c103.**
   - How it works: from the low glb, it reads which elements each `ffx_model_id` primitive weighs.
   - A set's "own" bones are those only that set's models weigh.
   - The set counts as skinned when a high bone mapped from one of them has `Skinned`.
   - The parts come from `HiddenParts.PoseParts`/`BattleDefault`, the same masks B542/B568 use. There are no character IDs in the rule.
   - It runs once per (low, high, fingers, jaw) key inside the `ModelRetarget.Build` cache. `st.FixedSet` is read once per pose build, not per frame. The per-frame `WalkerClips` does the same `TryOwnRest`/`TryClip` lookups as before, with no new allocation.
   - Census on the hd-sleeves cache:
     - c003→c103: battle=False, field=True, fixed=Field.
     - c001/c002/c004-c008: no pose sets (null), so nothing changes for them.
   - A model with no pose sets is never read. A mod model whose skin the reader can't take used to throw inside `Build` and cache the **whole bone match as null**. Fixed in d97c084fc: the sets stay unknown and the map is kept.
2. **`TryOwnRest(set)`, `WalkerPoseSet` and `WalkerClips` give one rule for the walker.**
   - Standard c003 is unchanged: `FixedSet` is null when the shown model is the clip model, so the leader's motion still rests in the battle idle 0x1000, as B568 set it.
   - `WalkerHiddenParts` is consistent with this: c103 has no `PoseParts`, so it hides nothing.
   - A member with no field stand (stand 0, or an unreadable clip) gives `rest` = null: own bones keep the retargeted pose, as before B568.
   - Fixed in d97c084fc: `FixedSet` called `BuildModelRetarget` for any walker, including outfits (c002→c121 wedding dress). That built, logged and cached a meaningless bone match. It now uses the same-member guard as `SetWalkerOwnTracks`.
   - **Not one rule yet:** the menu figures do not follow it (B511/B542 `MenuFigure.PoseOf`, `PartyPickerStage.ResolveIdleModel`, the reserve portrait).
     - With a retarget they play the game model's `ReserveIdle.TryFor(c003)` battle idle on HD c103.
     - So HD Auron's tucked arm likely takes the battle idle there too.
     - This is a follow-up, not verified in a picture.
3. **The brief's premise was wrong, and the lane is right.**
   - The census dump (`DumpAuronArm`, `DumpUnmatchedSkinnedBones`) shows the tucked chain H163-168 mapped exact or chain.
   - Skinned fingers H175-198 are mapped by the finger pass to L105-109, and H200 is exact (L110).
   - The unmapped H169-174, H179/184/189/194/199 carry no skin.
   - I traced the parent chains in all 8 HD glbs: every unmatched skinned bone sits under a head or jaw bone (c103 under H45/H49). No arm or hand bone is among them.
   - The new tests pin behaviour:
     - the set truth table on synthetic maps, including "a set with no bones of its own is unknown";
     - a followed bone turning with its ancestor;
     - `TryOwnRest`/`WalkerClips` posing a real finger from the rest.
   - Only the census test names c003, which is right for a census.
4. **Pictures.**
   - `crop-arm-lead-x1-stand` and `crop-arm-lead-x4` show the problem and the fix:
     - before, the open glove hung below the belt;
     - after, the hand curls at the coat edge, as on the own-move reference.
   - The `after-sheet` and `after/hd-lead-side-x4` pictures show the same at the side and behind.
   - Standard c003 looks unchanged (0.06% / 0.18% pixel diff).
   - No other member's HD walker changes: their pose sets are null, so `FixedSet` is null and the path is byte-for-byte B568.
   - The 3 old-cache env failures the lane named predate it. The fail-first run was on the pre-lane code, and they are in ClothGarment, ClothChainCensus and ModelDetailCensus tests the lane never touched. Its only change there makes 3 private readers internal.
   - With the env set I now see 5 such failures, not 3 (list below). All come from the stale cache.
   - Without `FFXU_HD_CENSUS_DIR`, the census tests skip cleanly.
5. **The ReserveIdleTests rewrite weakens nothing.**
   - The 122 changed lines move the 5-bone rig setup into `OwnTrackRig` so it can be shared. The test's asserts are unchanged.
   - B568's idle check (`TheWalkersOwnBonesRestOnItsOwnBattleIdle`) is now `TheWalkersOwnBonesRestOnItsSetsRest`, a broader table test.
   - `WithoutItsOwnClipTheWalkersFingersTakeItsRest` checks the rest through `PoseOwnBones` on a real bone, not a return value.

## Fixes

- d97c084fc `ModelRetarget.Build`: the pose-set read is wrapped. A skin that throws gives null sets plus a warning, never a null bone match.
- d97c084fc `StateView3D.WalkPose`: `FixedSet` is computed only for the member's own HD model (same `PartyCharacter`), so no retarget build or log for outfits.
- Neither fix changes what is drawn (c003→c103 still reports fixed=Field), so no new player run was needed.

## Checks

- `tools/unity.sh check`: FFXU compile ok, twice (before and after the fixes).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "WalkModel|ReserveIdle|Retarget|ModelDetail|ClothChain|Hair|HdPoseSet"`: ok, selects all 4 changed test files.
- `tools/unity.sh test EditMode "WalkModel|ReserveIdle|Retarget|ModelDetail|ClothChain|Hair|HdPoseSet"` without `FFXU_HD_CENSUS_DIR`: **264 total, 237 passed, 0 failed, 27 skipped** (`.scratch/unity-EditMode.485FGfSv.xml`).
- `tools/unity.sh test EditMode "HdPoseSet|ModelDetailCensus|ClothChainCensus|ClothGarment"` with `FFXU_HD_CENSUS_DIR` set to the landed hd-sleeves cache: 24 total, 19 passed, 5 failed, 0 skipped.
  - All 5 HdPoseSet tests pass.
  - The 5 failures are all old-cache:
    - x2_c001.glb missing;
    - rig map format 2 vs 3, twice;
    - c008 garment worker 0;
    - c005 no-change cache 0.
- `check-privacy`: clean. ffxu-dev did not move (a826d580e), so no merge was needed.
- No player runs by the review, so there is nothing to clean on x-boss or x-left.

## Follow-ups

1. Re-export the hd-sleeves census cache (x2 models, rig map format 3) so the 5 env-only census failures go green.
2. Menu figures should use the same pose-set rule: party picker, reserve portrait, loading showcase, B511/B542.
   - With HD field models on, `ResolveIdleModel` hands HD c103 the c003 battle idle. The tucked arm likely leaves the coat there, as it did on the walker.
   - Fix: carry `FixedPoseSet` into `MenuFigure.PoseOf`, or have the figure's idle pick the field stand for a field-only model.
   - Check it first with one party-picker picture.
3. Nit: `HdAuronIsAFieldOnlyModelAndNoOtherPairHasAFixedSet` hard-codes the c001-c008 list. That is fine for a census, but it will need the outfits (c121, x2) once they get pose sets.

## Owner check

In Remastered with high-detail field models on, walk with Auron as the walking model (any field room). Let the leader run, turn and play scripted motions Auron has no own move for. His left hand should stay tucked in the coat, never hanging open at the hip. Standard Auron (HD off) should look as in build 269.
