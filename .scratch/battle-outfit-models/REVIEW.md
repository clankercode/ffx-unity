land with follow-ups
reviewed head b783fef1e

# B482 battle-outfit-models: review (Opus high)

Lane head at review start: ee554cd1b (report 29c51920c). Three review commits on top:

- 65b5073b8: off-hand grip eases between updates (fix 1).
- 08513bac5: relabel the socket-fallback test as a guard (check 1).
- b783fef1e: ragdolls size a collapsed hidden part (fix 2, a regression this lane caused).

## Findings

1. **The test that didn't fail first (check 1). Settled: the claim was wrong.**
   - `SwapWithNoWeaponSocketStillHoldsTheWeapon` tests the nearest-mapped-bone fallback in `RetargetState.ElementFrame`
     (B166/B169). That fallback predates B482, so the test passing on the old code was expected. It is a guard, not
     B482's red test.
   - The real cause of the missing FFX-2 Rikku weapon was the old gate
     `(mappedSeam || standIns || highDetail || AnyOutfitSwapActive)`, which didn't cover c102/c107 HD battle holders,
     plus B302's claw hide. `EverySwapHoldsItsWeaponOnItsSocket` covers that, and it failed on the old rule.
   - 08513bac5 rewrites the doc comment to say it is a guard and names the test that fails first.
2. **IK grip was decided once per game update, not per drawn frame (check 2). Fixed in 65b5073b8.**
   - `CloseOffHand` read the game's hand, and `HoldOnSwap` read the weapon's FieldTransform, at the current update
     only. The arm and socket they drive were blended between updates.
   - So the grip weight and the IK target stepped once per update. When the game's hand let go (cast, item use,
     victory), the weight popped from 1 to 0 in a single drawn frame. This was worst at ×1 (2 drawn frames per update
     at 60 fps; 4 at 120).
   - Now both blend with the retarget's `LastBlend`/`LastAlpha`: `GameBonePose(holder, FramePrevious, alpha, ...)` for
     the hand and forearm, and the root's pre-move place for the weapon.
   - "Only where the game's hand holds it" is decided per drawn frame. `GripWeight` is the blended game hand's distance
     to the blended weapon line, in forearm lengths: 1 up to 0.6, 0 from 1.0. The release is now a ramp, not a step.
   - Test `OffHandLetsGoOfTheStaffSmoothlyBetweenUpdates`: weight 1 while gripping, 0 when released, 1 at alpha 0,
     monotonic over 40 steps, and the largest step under 0.5. It failed on the old code.
   - Live census (`ffx hold:`, 90 frames each). Gripped frames: 87/90 (Rem ×2), 68/90 (Cla), 65/90 (wedding),
     74/90 and 54/90 (KO runs). The hand is never gripped on non-staff props (0/90). The shown distance after IK
     equals the game's own (0.551-0.577).
   - KO: the game's hand comes off the staff, and the weight follows it to 0 (54/90 gripped in the KO run).
   - Summon entry (aeon-ko run): the party leaves, so there is nothing to grip.
   - Overdrive: not run live; it takes the same per-frame rule as casting.
3. **Claw collapse hides only the forearm element's subtree (check 3).**
   - `HiddenPartElement(c007, bit 1)` is element 11. The collapse scales only the shown bone mapped to it, which is the
     right forearm and hand (c007 model part 1 is that forearm and the whole right hand, which the claw replaces).
   - Arm warmer, bows and other skin are kept. The victory and body pictures show the claw on the right forearm, the
     bows and arm warmer kept, and no missing skin.
   - Sockets are unaffected: `MappedFrame` reads the job's globals, not the collapsed transform.
   - **Green flare:** the picture behind it (`rem-yx2-ron-idle-c007-hand-l.png`) is Rikku's **left** forearm under the
     targe (w098, Item.L, element 43), not the claw. The same show-through is in Classic x2_c026 and in FFX c107, which
     have no collapse. So it is targe-over-sleeve geometry, not the collapse, and not small: kept as follow-up 2 with
     the corrected cause.
4. **NEW: the collapse broke Rikku's KO ragdoll. Fixed in b783fef1e.**
   - The live KO run on the lane head logged
     `ffx ragdolls: c007#3 left to the game's own pose: PhysX can't take its rig (body 10 (bone SkeletonNode_41): a capsule of radius 0.0005280796 (no size))`.
   - `RagdollRig` sizes each capsule by its fit bone's world scale. The collapsed forearm (1e-3) and the bones under
     it gave capsules of about 0.0005, so `RagdollGuard` refused the whole rig.
   - Every Rikku weapon is a claw, so in Remastered a KO'd HD or FFX-2 Rikku never fell as a ragdoll.
   - Fix (the class): capsule size and centre undo any collapse at or above the fit bone (`RagdollRig.Unshrink`). This
     covers every collapsed hidden part, not only c007's. The bone stays collapsed, so the claw still hides it.
     `RestPlaces` already puts the bind scale back for its reading.
   - Test `ARigWithACollapsedHiddenPartStillFalls` collapses the humanoid's right forearm as `CollapseHiddenParts`
     does. It checks: the rig is not broken, every body fitted at or under the forearm keeps its radius and its
     distance from its bone, and every capsule is at least `LeastRadius`. Red on the old sizing (`Expected: null` /
     "... (no size)"), green after.
   - Live, after the fix: `ffx ragdolls: c007#3 (battler 6) falls at update 651: 15 bodies, size 17.6, floor 0.00 ...
     holding w062#10, w098#11`, with no "can't take its rig" line. In the picture
     (`live/rem-ko-x2b/rem-ko-x2b-transition-x2-c002-body.png`), Rikku falls with the claw still over her forearm.
5. **B302 and B438/B469 overlap (check 5).**
   - The collapse runs only when a swap is shown (`swapped`) and the game masks c007's part. B302's claw hide is
     replaced, not stacked.
   - Menus resolve through `ResolveMenuModel` (`MenuFiguresKeepTheirModelsWhileBattleTakesHd` passes).
   - Field model resolution is unchanged. The cloth filter (B438/B469 `Cloth`) passes in the gates.
6. **Cost (check 6).**
   - The report's +0.14 ms GPU was measured with both HD models (c102 + c107) on screen, so it is about 0.07 ms per
     HD character. It scales with their triangles (2.07× and 2.38× the low models).
   - 0 B per frame in steady state:
     - `_followScratch.ToArray()` runs once per holder/prop pair (cached).
     - The census `string.Format` runs once per pair, after 90 frames.
     - The bench GC column is flat: lane 1.09/0.99 KB per frame vs head 1.02/1.04.
   - Fix 1 adds one blended bone read per gripping holder per frame (no allocation). Fix 2 adds a parent walk per body
     at rig build and each `Place` (no allocation).
7. **Every outfit, both looks (check 4).** All live runs ended `STEP run OK`, except the KO setup artifact below.
   - Rem FFX-2 Yuna + FFX-2 Rikku.
   - Cla FFX-2 Yuna + FFX-2 Rikku.
   - Rem wedding Yuna (c121) + FFX Rikku (c107).
   - KO: FFX-2.
   - Summon: FFX-2 party, devsave 12.
   - Every swap holds its weapon on its socket. The claw follows on x2_c202, x2_c026 and c107 (3 joints each).
   - 0 exceptions in every run.
   - Self-test artifact: the model-detail self-test's low-HP setup KO'd Rikku
     (`FAIL (target KO'd during low-HP setup: Yuna=914/1875 Rikku=0/360)`). That is a self-test setup problem, not
     the lane's. It did give the real KO that found finding 4.

## Fixes

| Commit | What | Test (failed first) |
|---|---|---|
| 65b5073b8 | Off-hand grip weight and IK target blend between game updates (no 1→0 pop on let-go) | `OffHandLetsGoOfTheStaffSmoothlyBetweenUpdates` |
| 08513bac5 | Socket-fallback test relabelled as a guard, pointing at the test that fails first | (doc only) |
| b783fef1e | Ragdoll capsules ignore a collapsed hidden part's scale (KO'd HD/FFX-2 Rikku falls again) | `ARigWithACollapsedHiddenPartStillFalls` |

## Checks

- Native (`tools/native.sh`, at 29c51920c; the review commits are C# only):
  - `STEP clippy OK`
  - `test result: ok. 919 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 66.04s`
  - `Installed .../libffx_unity_core.so, built at 29c51920c`
  - `STEP native ALL OK`
- Unity at b783fef1e, filter `Ragdoll|KoBody|HeldGear|ModelDetail|Retarget|BattleModel|HdHair|Cloth|AnimReaders|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests`
  (`.scratch/unity-EditMode.dnXVUCfg.xml`):
  - `STEP check OK`
  - `total="316" passed="308" failed="0" inconclusive="0" skipped="8"`
  - `FFXU build linux64: Succeeded (0 errors)`
- Red/green:
  - Fix 1: red on the old `CloseOffHand`; green in gates2 at 08513bac5
    (`total="246" passed="238" failed="0" skipped="8"`).
  - Fix 2: red with the old sizing line (`Expected: null`, "no size"); green with `Ragdoll|KoBody`
    (`total="75" passed="74" failed="0"`, 1 skipped).
- Live on x-boss (hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-outfit-models-review`, developer saves 105 and
  12):
  - rem-yx2-ron: `ffx selftest model-detail: PASS (victory pose captured (prefix rem-yx2-ron))`
  - cla-yx2-ron: `ffx selftest model-detail: PASS (victory pose captured (prefix cla-yx2-ron))`
  - rem-ywed-rffx: `ffx selftest model-detail: PASS (victory pose captured (prefix rem-ywed-rffx))`
  - rem-summon-x2: `ffx selftest aeon-ko: PASS — dissolveFrames=315, visibleDuringDissolve=305, fadedFrames=95, hiddenFrames=10, shots=24`
  - rem-ko-x2b (b783fef1e): `ffx ragdolls: c007#3 (battler 6) falls at update 651: 15 bodies, size 17.6`
    (self-test FAIL is the low-HP setup artifact above).
  - Every run: `log-scan: ok: ... 0 exception/error line(s)`.
- Sweep on x-left at b783fef1e:
  - `7: PASS, checkpoint matched=True, mean=9.221`
  - `15: PASS, checkpoint matched=True, mean=6.895`
  - `27: PASS, checkpoint matched=True, mean=6.681`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255`
- Pictures looked at:
  - Idle, hands (L/R) and victory body for each run.
  - The KO transition (Rikku falling, claw on).
  - The targe crop behind the "flare".

## Follow-ups (the report's, with review notes)

1. Finger curl on the grip. The off hand lands on the line, but the fingers keep the shown pose.
2. Green show-through at Rikku's forearm. The review found it is the **left** forearm under the targe (w098, Item.L),
   not the claw edge. It is the same in Classic x2_c026 and FFX c107, so it is not caused by the collapse. Fix it in the
   targe/sleeve geometry (a sleeve-cut mask under the targe, or a small push-out), not in the claw.
3. HD battle for the other characters.
4. Classic stays on low models by design. The FFX-2 swaps in Classic hold and grip the same way.
5. Bench noise: a third round would tighten the main-work number.
6. (review) The model-detail self-test's `--md-low-hp` setup can KO the target (Rikku 0/360). Give the setup an HP
   floor, so the low-HP pose is measured and the KO run is its own step.
7. (review) Overdrive with the off-hand grip was not run live. It takes the same per-drawn-frame rule as casting; check
   it when a devsave with a full Overdrive gauge exists.

## Owner check

In Remastered, start a battle with Yuna and Rikku (any outfit: FFX, FFX-2, wedding).
- Both should be the high-detail models, as the wedding dress already was.
- Yuna's two hands are on the staff where the game holds it, with no gap on the pole. When she casts or uses an item,
  her off hand eases off the staff instead of snapping.
- FFX-2 Rikku has her claw on her forearm, not missing, and keeps her shield.
- Let Rikku be KO'd: she falls as a ragdoll, with the claw still on her forearm.
- Switch to Classic (F7): the battle models are the game's own, and the FFX-2 swaps still hold their weapons.
- Look at Rikku's **left** forearm under the shield: a little of the green sleeve shows through (follow-up 2).
