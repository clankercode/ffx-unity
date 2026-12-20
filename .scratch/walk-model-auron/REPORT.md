ready 03dc49175

B568 walk-model-auron. Code commits: 02fd5d379, b311e307d, ddc5cb14e, 128a46fb3. Merged ffxu-dev (B569) at 03dc49175; no lane file touched.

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
- Unmapped bones use the battle idle: every member has one, and it matches the parts shown under the leader's motion.
- B534 (d): not reproduced. Sub 3 deep max is 0.00 (std) and 0.03–0.13 (HD c104), not 0.30–0.34; no change.
- Follow-up: HD c103 plays its field clip (tracks 64, own-move frames 218) but has no tucked-arm mesh, so its right
  arm still hangs (before = after). Needs a per-model arm pose.

## Pictures (in .scratch, not committed)
- `.scratch/walk-model-auron/contact-sheet.png`: before/after for Auron std ×1/×4, HD ×1; Kimahri std ×1/×4, HD ×4.
- `before/`, `after/`: hair-{auron,kimahri}-x{1,4}.png, plus story in `before/`.
- `before-hd/`, `after-hd/`: hair-{auron,kimahri}-x{1,4}.png.
- x-boss headless, devsave 7, close `--walk-cam`; x-left ran the sweep.

## Checks
- Fail-first: 3 of 4 new tests failed (`tests/failfirst.log`); the RetargetClipPose one passed (code came first).
- `tools/unity.sh check`: ok. Player build: 0 errors. `check-test-filter.py`: ok, selects all 3.
- Filtered EditMode: 351 passed, 0 failed, 28 skipped. Full EditMode: 6900 passed, 0 failed, 50 skipped.
- After the merge: compile ok, filtered EditMode 351/0/28.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact.
- Both boxes cleaned with `clean --all`.

## Left in .scratch
`walk-model-auron/` (pictures, run logs, `tests/`), `.scratch/xleft/*.log`, `.scratch/sweep/`.

## Lua
Nothing new: internal posing; the walk-model mod's choice API is unchanged.
