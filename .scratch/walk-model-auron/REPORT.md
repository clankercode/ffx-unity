ready 128a46fb3

B568 walk-model-auron. Code commits: 02fd5d379, b311e307d, ddc5cb14e, 128a46fb3. `git merge ffxu-dev`: up to date.

## Causes and fixes (applies to every member, not just Auron)
- **Fast arm.** The walker's own stand was stretched over the leader's stand (Tidus's is 40 frames), so Auron's long
  idle ran several times too fast. Fix: `WalkModel.OwnClipTime` plays the stand on game time, at the clip's own rate.
- **Arm that changes place, hand by the hip.** The arm pair took the leader's hidden models. Fix:
  `WalkModel.WalkerHiddenParts` hides parts by the pose set being played. On its own field move the walker shows the
  tucked arm; on the leader's retargeted motion it shows the free arm.
- **Splayed glove, tucked hand, tail.** Fingers, Auron's tucked arm and Kimahri's tail have no bones in the canonical
  rig, so they stayed at bind rest. Fix: those bones now take the member's own battle idle (`TryOwnRest`,
  `RetargetClipPose.PoseOwnBones`). For HD models they go through the c10N rest offsets.
- **Tail.** `ClothChainSpec.RestFromPose` makes a tail spring toward its posed rotation, not toward the straight bind.

## Choices
- I used the battle idle for unmapped bones because it is the only clip every member has that matches the parts
  shown under the leader's motion.
- B534 (d): not reproduced on HEAD. Sub 3 "deep max" is 0.00 on the standard model and 0.03–0.13 on HD c104, against
  the 0.30–0.34 reported. Later B534 work already settled it, so I made no change.
- HD c103 (follow-up, not fixed): it plays Auron's field clip (log: tracks 64, own-move frames 218). Its single right
  arm hangs because c103 has no tucked-arm mesh. Behind-camera pictures look the same before and after. This needs
  a per-model arm pose or mesh work.

## Pictures (in .scratch, not committed)
- `.scratch/walk-model-auron/contact-sheet.png`: before/after for Auron std ×1/×4, HD ×1; Kimahri std ×1/×4, HD ×4.
- `before/`, `after/`: hair-{auron,kimahri}-x{1,4}.png, plus story in `before/`.
- `before-hd/`, `after-hd/`: hair-{auron,kimahri}-x{1,4}.png.
- All were taken on x-boss headless, devsave 7, with a close `--walk-cam`. x-left was used for the sweep only.

## Checks
- Fail-first: 3 of 4 new tests failed before the fix (`tests/failfirst.log`). The RetargetClipPose test passed
  first because its code was already written. The tail test was shown failing with RestFromPose=false.
- `tools/unity.sh check`: ok. Player build: 0 errors. `check-test-filter.py`: ok, selects all 3.
- Filtered EditMode: 351 passed, 0 failed, 28 skipped. Full EditMode: 6900 passed, 0 failed, 50 skipped.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact.
- Both boxes cleaned with `clean --all`.

## Left in .scratch
`walk-model-auron/` (pictures, run logs, `tests/`), `.scratch/xleft/*.log`, `.scratch/sweep/`.

## Lua
Nothing new exposed to Lua. This is internal posing, and the walk-model mod's existing choice API is unchanged.
