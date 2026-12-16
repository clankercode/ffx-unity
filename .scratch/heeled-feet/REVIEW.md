land with follow-ups — code head d8507c9f7 (lane 324d9840a + ffxu-dev merge 66ead0f06 + 2 review commits)

# B481 heeled-feet: review (Opus, medium)

## Findings

1. **`FootAimLocal` maths: right.** It returns rotate(inv(gRot[b]), rotate(inv(rA), gameC)), which is
   inv(rA·gRot[b])·gameC = inv(boneC)·gameC: the game's rest ankle→toe line (C space) in the shown foot's
   rest frame. It uses the same boneC as `Offset` = inv(restC)·boneC. At the game's rest the drawn rot is
   kInv·restC·Offset = kInv·boneC, so `have` = kInv·gameC = `want` and the aim does nothing. It is
   computed once in `Build`, never per frame. Left and right feet both go through `IsFoot`. A mirrored
   rig goes through the same rA and gRot as `Offset`, so it stays consistent.
2. **Motion: no flips.** The game's toe is a rigid child of its foot, so away from rest `want` still
   equals `have`. The Arc stays near identity, and the shown foot turns exactly as the game's foot does
   (the 30° test checks this). There is no near-180° case and no jitter. A degenerate toe vector is
   skipped by the existing `lengthsq < 1e-12` guard. With a missing toe joint, the aim loop `continue`s:
   the foot gets no aim and follows the game's foot rotation × Offset, as before.
3. **Same shoes unchanged.** On one skeleton the new AimLocal equals the old one exactly. The flat-foot
   test checks 3 poses (rest and two turns), now on both rigs.
4. **Scope.** The change is only in `RetargetRig.Build`'s aim loop, for the Person maps' feet. It
   reaches canonical swaps (`TryBuildCanonical`: both maps must be `RigKind.Person`) and the dev-only
   stand-in humanoid (B168, same `Build`). Monsters, aeons, c10x `BuildFromMatch` and non-swapped models
   are untouched.
5. **Allocation/cost:** nothing new per frame (build-time only).
6. **Tests: overclaimed, then fixed.** Against the old aim, only 1 of the lane's 3 tests failed
   (`AHeeledSwapKeepsItsShoesPitchAtTheGamesRest`), not the 2 the lane reported.
   `AHeeledSwapsFootStillFollowsTheGamesFoot` also passes on the old aim: it guards against a
   regression and does not prove the fix. The test rig was weak: identity bone rests under a half-turn
   root, which is its own inverse. With that rig, dropping or misordering the alignment in
   `FootAimLocal` still passed.
7. **ModelDetailSelfTest battle rule.** It refused any c10x in battle, but B482 shows c102/c107 in
   Remastered battle. Fixed (trivial).

## Fixes

- e28c41d11: each HeeledFeet test now also runs on a turned rig (its own rest frame per bone, a yawed
  root). Mutation check: with `FootAimLocal` changed to rotate(inv(gRot·rA), gameC), all 3 turned cases
  fail and all 3 plain cases still pass. The code was restored after the check.
- d8507c9f7: in battle, ModelDetailSelfTest allows a swap that is what
  `ResolveModel(model, inBattle: true)` picks (B482's c102/c107), next to outfit swaps.

Neither fix changes what is drawn, so no new live picture was taken. The lead's look at
`pair-battle-x2-feet.png` stands.

## Tests

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Retarget|WeddingOutfit|ModelDetail|HeeledFeet|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`:
  108 total, 105 passed, 0 failed, 3 skipped (the `EverySwappedPair*` census tests need
  `FFXU_HD_CENSUS_DIR`). HeeledFeet: 6/6.
- Old aim (ffxu-dev's RetargetRig.cs) with the lane's tests: 3 run, 2 passed, 1 failed.

## Follow-ups

1. `soleGap` sees only the lowest vertex (the heel). A heel + toe-tip gap would have caught this bug
   (the lane's follow-up 2).
2. No live walk or run clip of the heeled feet: only idle stances were pictured. The 30° turn test is a
   unit check.
3. Omega Ruins / nagi00_a were not reached with dev saves. The battle pictures are kami00_a.
4. Optional mesh-measured sole anchor, if an outfit's own rest ever stands off its floor. None does
   today (all within 0.04).

## Owner check (paste)

In a build with B481, put Yuna in her wedding dress, then in an FFX-2 outfit. Look at her feet up close
in battle (Omega Ruins if you can) and in the field, standing, then walking and running. A heel should
stand on the heel with the toe on the floor, not lie flat with the toe in the air. Boots should sit
flat on their soles. Tidus's, Rikku's (FFX and FFX-2) and the others' feet should look exactly as
before.
