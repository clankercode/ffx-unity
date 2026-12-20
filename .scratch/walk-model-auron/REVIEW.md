land with follow-ups
reviewed head ccd12784b

# Review: B568 walk-model-auron (Opus, high)

Reviewed `git diff ffxu-dev...ccd12784b`: code 02fd5d379, b311e307d, ddc5cb14e, 128a46fb3, merge 03dc49175, REPORT.
I also read the brief, the REPORT and the contact sheet. After the fixes the head is ec82a2bfa, which merges
ffxu-dev 0c6dcf26f (the B570 brief, docs only).

## Findings

1. **Clip time is correct; the test was weak (fixed).** The own stand is `gameTime % ownClipLen`, with drawnTime
   being GameTime interpolated between snapshots. GameTime advances speed/30 s per update, so the stand runs at
   game speed × the clip's own rate, as the real leader's stand does. The leader's frame is ignored for the stand,
   so there is no double speed-up. A pause holds the clock, a loop wrap is a modulo, and walk/turn keep the
   leader's timing as before (B514). A switch between the own clip and the leader's motion goes through the
   existing fade. The rest (battle-idle) pose is a different clip, so its time differs by design. A battle return
   rebuilds the walker and starts from the game clock, so nothing jumps. The test's loop `speed *= 4` ran ×1 and
   ×4 only (no ×2), its asserts did not depend on speed, and it checked one step. It is now rewritten (see fixes).
2. **Part sets follow one rule, but the mask was set from a guess (fixed).** `WalkerHiddenParts` calls
   `HiddenParts.ForPose`, the same rule B542's MenuFigure uses. That is one rule in the right owner, not two copies,
   and it covers every model with pose parts. Today only c003 has them; HD and outfit models return 0. Bug: the
   actor pass chose the mask from `TryOwnMotion` alone, before the own clip or idle pose had loaded. On those frames
   (the first after a room load or a cache clear) the walker shows the leader's retargeted motion with the battle
   parts, so Auron's tucked field arm showed unposed: the "hand by the hip" the brief complains of. The pose pass now
   re-applies the mask from the source it actually posed, in the same frame before drawing. There is no flicker, and
   it is a no-op when the guess was right.
3. **Own bones: no per-frame allocation; safe fallbacks.** `SetWalkerOwnTracks` allocates once per pose change.
   `PoseOwnBones` and `OwnLocal` allocate nothing. Each frame the rest clip is a lookup in the cached
   `ReserveIdle.TryClip` (64-entry cache, async load, false until loaded). HD c10N gets pre = inverse(parent
   offset) and post = own offset from `BuildModelRetarget`, and its positions use the rest lengths. A member with
   no battle idle gets false from `TryOwnRest`, which leaves things as before. A mod or outfit model has
   `PartyCharacter` 0, so nothing matches and no own tracks are set.
4. **`RestFromPose` is tail only.** It is set only in `TailSpec`, so hair, coat and sleeve chains are unchanged.
   `CapturePoseRest` skips links still holding the last written value, and `MarkWritten` runs after `StepPhysics`.
   B534's tail tests pose nothing, so `PoseRest` stays at `RestLocalRot` and they still mean what they said.
5. **HD Auron (c103): an improvement with a named follow-up.** The owner's log shows `retarget c001 -> c103`, so
   the owner sees HD. On HD the fast arm is fixed too (own-move frames 218 in the c103 run). In the HD
   before/after pictures the free right glove still hangs, as the REPORT says. The finger curl changes slightly
   (crop mean diff ~16), the sash hand is unchanged, and there is no regression. The HD arm and the HD tail are
   B570 hd-auron-arm (brief already on ffxu-dev).
6. **Fail-first.** failfirst.xml: 64 total / 59 passed / 3 failed. The tail-rest, own-stand and part-set tests
   failed first and check behaviour. `TheWalkersOwnBonesRestOnItsOwnBattleIdle` passed before the code; it is a
   mapping/constants check. `TheOwnClipPosesTheBones…` also passed; it checks behaviour, but its code came
   first. Five tests are new, not four as the REPORT says ("3 of 4"). The own-stand test still passed weakly
   until this review's rewrite.

## Fixes

- ea33e6897 `lane(walk-model-auron): parts follow the source posed this frame`
  (StateView3D.WalkPose.cs `PoseWalkerOwnMove`, docs/dev-tools.md "Parts by pose set").
- d597858cd `lane(walk-model-auron): own-stand clock test steps at x1, x2 and x4`. 1800 drawn frames at each
  speed with the leader's frame moving: each step is speed/60 s, the wrap count is right, the leader's frame
  never changes the stand, and a pause holds it.
- ec82a2bfa merges ffxu-dev 0c6dcf26f (docs only).

## Checks

- `tools/unity.sh check`: FFXU compile ok, with the fixes.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, selects ClothChainRulesTests,
  ReserveIdleTests and WalkModelTests.
- `tools/unity.sh test EditMode "WalkModel|ReserveIdle|ClothChain|MenuFigure|Hair|Cloth|Retarget|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (local): **425 total / 397 passed / 0 failed / 28 skipped** (.scratch/unity-EditMode.hUr53c4L.xml). The
  rewritten own-stand test and the part-set test pass.
- The lane's own numbers (REPORT): filtered 351/0/28, full EditMode 6900/0/50, sweep 3/3, x-boss runs exit 0 with
  log-scan ok.
- Pictures: no new run. The fix changes drawing only on the frames where the own clip or idle is still loading
  (no change in steady state), and a still would not reliably catch those frames. The lane's x-boss std + HD
  pictures stand. No shared drawing code changed, so no sweep.

## Follow-ups

- B570 hd-auron-arm: HD c103 tucked right arm/free hand on the walker (no tucked-arm mesh), and Kimahri's tail check
  on HD.
- `TheWalkersOwnBonesRestOnItsOwnBattleIdle` is a mapping check. A behaviour test would pose a model with an own
  clip missing and assert that the fingers take the idle.
- REPORT's fail-first count ("3 of 4") should say 3 of 5.

## Owner check

In a build with Remastered and walk-model Auron, at ×4 in nagi05: Auron's stand plays at its own slow pace (not
sped up twice), his tucked hand stays in the coat even on the first frames after a room load, the std fingers are
not splayed, and Kimahri's tail hangs and curls. Known: HD Auron's right arm still hangs (B570).
