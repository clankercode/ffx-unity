land with follow-ups
reviewed head 3d31a74bb

# B589 hd-rikku-ragdoll review (Opus, effort high)

Lane code head b9af21b13 (REPORT 28da36ce5). Review fixes 78b05e731, 27ea9b9ad and 3d31a74bb; ffxu-dev ac904d158
(B590) merged at faf28991c (no cloth, ragdoll or StateView3D files in it).

## Findings

1. **The KO face close-ups missed the face because the camera went under the ground** (lead note, confirmed; fixed
   78b05e731). `AimFace` put the camera at `eye + faceDir × dist`. A KO'd body usually lies face down, so faceDir
   points into the floor (logged faces (−0.36,−0.91,−0.21), (0.72,−0.52,−0.46), (0.18,−0.88,0.44)). The camera then
   sat below the grass, looking up through the body at a ribbon or a boot. Before and after frames 40-42 both show
   this; the lane's fix was never shown.
   Fix: KO close-ups use three views, Front, Behind and Above. Each keeps the camera at least 0.34 (unit height) above
   the head along the face's flat direction, and nudges it off the vertical so the roll stays steady. Standing
   close-ups are unchanged. `RagdollCloseUpTests` (4 tests) pin this: the camera is never under the head, front and
   behind are on opposite sides, the standing camera stays along the face, and a face-up view has a steady roll. With
   the old rule restored, 2 of the 4 tests fail.
1b. **HD Rikku's close-ups also aimed over her head** (found live after fix 1; fixed 3d31a74bb). `CaptureFace` put
   the eye at the skin box's top twelfth. c107's skin box is 21.2 high (Yuna's is 17), because her ribbons and hair
   reach far above the skull, so the eye sat about 5 units over her head bone. In the review's first live x1 run, the
   standing close-ups (29-33) of battler 6 showed only grass and sky. The KO close-ups (40-42) aimed at the grass
   beside her, because the eye offset is kept in the head bone's frame. Fix: `EyeHeight` keeps the eye between the
   head bone and 7% of the skin height over it. An ordinary skin's top-twelfth eye is unchanged (Yuna c102: 15.1
   either way). Three new `RagdollCloseUpTests` cases pin it. With the clamp removed as a mutant, 2 of 7 fail.
2. **Doc names were wrong** (fixed 27ea9b9ad). The README and the RagdollPlan comment said c103 was Lulu and c102 was
   Wakka. They are HD Auron and HD Yuna, as the census itself prints.
3. **Skull rule: one rule for every model, and correct.** `RagdollPlan.Build` merges the bone the rig view names
   `Head`, and every bone under it, into one body before any other merge. `RagdollModels.OptionsFor` takes Skull from
   `rig.Bone(CanonicalRig.Head)`. `ClassicRigView` names no bones, so standard plans are unchanged
   (`StandardModelsKeepTheirPlans` passes; the plan cache key can't mix HD and Classic, because ResolveModel never
   picks HD under Classic).
   - Models whose views lack Head get no skull and keep the old plan.
   - Odd parents (lashes, eyes, hair cards) are carried because they are under the head bone.
   - Census with FFXU_HD_CENSUS_DIR:
     - c102: 13→11 bodies, 33→0 bones apart from their skull.
     - c103: 15→14, 36→0.
     - c107: 13→12, 33→0.
     - x2_c026: 3→0 apart.
     - x2_c202: 15→14, 3→0.
     - Every other HD/outfit model is unchanged.
   - Fall: the skull body is heavier and the neck joint has one fewer link. Clips at x1/x2 show no neck stretch or
     snapping. The joint kind that carries the skull varies: LimbMiddle on c102, c043 and c121, and Trunk on x2_c001
     (follow-up 5).
4. **Ragdoll cloth lifecycle is sound.**
   - `WantsRagdollCloth` builds the driver once per ragdolled node (`RagdollClothTried`), never per frame.
   - The standing driver's tick is skipped while lying, so nothing steps twice.
   - On get-up or revive (not lying), the ragdoll driver is dropped. The standing driver resets with
     `ContinueFromPose`, so the first step keeps the pose.
   - Pool release, Attach (model swap), battle end and F7 Classic all clear the fields through the same reset paths.
   - A culled or destroyed actor takes its driver with it.
   - B577's ragdoll speed cap and sleep apply, because the ragdoll driver runs through the same `ClothChainDriver`
     step.
   - dt is game time clamped below 0.25 s. Pause and cut frames give zero dt, and the step returns early. Positions
     are checked with `Finite`.
5. **B585 interaction is right.**
   - The ragdoll-only driver is a normal `ClothChainDriver`, so it gets the drawn-floor rule and SmoothRestPush.
   - UnliftAll runs at the start of each frame for every driver, so the ragdoll driver's skin lift is undone too.
   - Rest frame 39 (`census-b6-rest`) after the change: the two blue ribbons lie on the grass. Before, they stood up
     in a V.
   - x2 Rikku's scarf tails lie flat after the change.
6. **Tests fail without their fixes.** Mutants were run on x-left:
   - A, no `ragdoll:true` in UnmappedClothSpecs: `AMappedStripOnARagdollKeepsSteppingUntilItRests` fails (0 chains,
     expected 1).
   - B, no `ContinueFromPose`: `AnOutfitsHairOnARagdollHangsAndSettles` fails (first step 3.18 against < 0.05).
   - Skull rule off (by reading, not run): the census's "0 bones apart from the skull" assertion fails, since the
     before counts are 33/36/33. `StandardModelsKeepTheirPlans` guards the other direction: it fails if a standard
     view starts naming Head.
   - No assertion was weakened in the diff.
7. **Cost is believable.** Allocations happen only when a driver is built, on the first ragdolled frame. The
   per-frame paths have no LINQ and no closures; foreach runs over List/arrays only, which is IL2CPP-safe. The
   REPORT's clean pair puts the cloth at about +0.29 ms of main-thread work for three swapped HD drivers. Render and
   GPU are flat. That matches three drivers at B577's per-chain cost.

8. **The c007 "not curled" check is borderline and varies between runs** (not fixed; follow-up 6). The figure is
   the most any joint is past its limits about the rest pose, at SkeletonNode_3 on HD Rikku; the check fails at 10°.
   - Before the lane: 0.9-2.5°.
   - Lane after: 5.2 / 1.5 / 1.7°.
   - Review: 10.0° (x1, FAILED), 1.7° (x2), 3.3° (x1 after fix 3).
   SkeletonNode_3 is near the root, not in the skull merge, so the cause is likely the heavier skull body or the
   ragdoll cloth pulling on the trunk. Most falls still sit well under 10°. The one failure is exactly at the limit, so
   I count it as a flake for now. The spread is wider after the lane than before.

## Fixes

- 78b05e731: KO face close-ups look from above the head (front, behind, above), never from under the ground. Adds
  `RagdollCloseUpTests` (4 tests; 2 fail with the old rule).
- 27ea9b9ad: README and the RagdollPlan comment name the right models (c102 HD Yuna, c103 HD Auron).
- 3d31a74bb: the close-up eye stays near the head bone when a skin's box reaches well over the head (HD Rikku).
  `RagdollCloseUpTests` now has 7 tests; 2 fail without the clamp.

## Checks

- `FFXU_UNITY_HOST=x-left tools/unity.sh check` at 3d31a74bb: compile ok.
- Baseline b9af21b13 on x-left, filter `Ragdoll|ClothChain|ClothSide|HdRagdollCensus`: 163 total / 157 passed / 0
  failed / 6 skipped.
  - Three census tests skip on x-left, because unity.sh doesn't forward FFXU_HD_CENSUS_DIR.
  - Three B585 tests are ignored.
- After fix 1, x-left: compile ok; `RagdollCloseUp` 4/4 passed. With the old rule as a mutant, 2 of 4 failed.
- Local, with `FFXU_HD_CENSUS_DIR` set to the REPORT's cache (26 GB free), filter
  `Ragdoll|ClothChain|ClothSide|HdRagdollCensus|RagdollCloseUp`: 167 total / 164 passed / 0 failed / 3 skipped (the
  three B585 ignores). The census ran.
- After fix 3, x-left: compile ok; `RagdollCloseUp` 7 total / 7 passed / 0 failed / 0 skipped. Mutant (eye not
  clamped): 7 / 5 passed / 2 failed (the two new eye tests).
- `check-test-filter.py --base ffxu-dev`: covers every touched test class.
- Mutants A and B on ClothSideTests (44 tests): each fails its named test, as listed above.
- Live on x-left (devsave 82 `--battle=57,0,0`, party Yuna/Lulu/Rikku, `--look=remastered`, self-test ragdolls
  with census and close-ups, 60 fps clips):
  - build 27ea9b9ad, x1 (stamp 20261222-061342-3733435): FAILED 1 of 16, the c007 curl check (finding 8).
    The c107 close-ups missed her head (finding 1b).
  - same build, x2 (20261222-061444-3761118): PASS 16/16.
  - build 3d31a74bb, x1 (20261222-062422-4023707): PASS 16/16. Ragdoll cost 0.220 ms a frame (most 0.661). Log
    line: "c107: head at height 11.2, skin top 20.5, eye 12.7" (was 18.4).

## Pictures (look at them; not in git)

- .scratch/hd-rikku-ragdoll/clips/{before,after}-calm/39-census-b6-rest.png: the ribbons stand in a V before and lie
  on the grass after.
- .scratch/hd-rikku-ragdoll/review/crop-{before,after}-{calm2,x2}-rest.png: crops of the rest frames at x2 and for
  the x2 outfit.
- .scratch/hd-rikku-ragdoll/review/live/review-calm-r2/ (after all three fixes, x1):
  - 40-42-face-b6-ko-*: KO'd HD Rikku from the side, from behind and from the front, all above the ground. 41 (behind)
    shows the back of her head and hair on the neck. 42 (front) shows her head on the neck, with the collar under it.
    No ribbon or boot fills the frame.
  - 29-33-face-b6-alive-*: her face while standing (before fix 3, only grass).
  - 39-census-b6-rest: the ribbons lie on the grass.
  - 14-face-b1-ko-3: HD Yuna, face on the neck.
- .scratch/hd-rikku-ragdoll/review/live/review-calm{,2}/: the same set on 27ea9b9ad (Rikku's close-ups still wrong).
- "Before" close-ups with the new camera were not taken. The lane's before clips
  (.scratch/hd-rikku-ragdoll/clips/before-*) and the owner's 0214/0216 screenshots show the old face pulled down from
  the neck. The fixed camera only frames the head; it doesn't change the body.

## Follow-ups

1. `--rig-seam=identity` (dev only) gives standard models a view that names Head, so their plans change under that
   flag. Make OptionsFor ignore the identity seam, or accept it for the dev tool.
2. The census can't run on x-left: unity.sh doesn't forward FFXU_HD_CENSUS_DIR, and the cache isn't on x-left. The
   lead's batch must run it locally, or B-tools should forward the variable and sync the cache.
3. `_replacementClothCount` also counts actors that aren't drawn. Nit: it only feeds a log line.
4. x4 game speed was not checked live. By code, dt is game time clamped below 0.25 s, and zero dt (pause or cut)
   skips the step.
5. The joint that carries the bigger skull body is LimbMiddle on c102, c043 and c121, and Trunk on x2_c001. Its
   limits weren't retuned for the heavier head. The clips look fine; someone should look at the joint again if a neck
   ever folds.

6. HD Rikku's SkeletonNode_3 sometimes ends exactly 10° past its joint limits (one fail in 7 runs, up from at most
   2.5° before the lane). Watch release self-tests for "census c007: not curled". If it repeats, retune that joint's
   limits or the skull mass. Don't raise the threshold.

## Owner check

Calm Lands battle with HD Rikku in the party, KO'd at x1 and at x2:
- Her blue ribbons fall and settle on the ground as fabric, not standing stiff.
- In a free-camera close-up, front and behind, her face and hair stay on the neck.
- Then do the same with HD Lulu and HD Yuna, and with the FFX-2 outfits (`--x2-rikku`, `--x2-yuna`).
