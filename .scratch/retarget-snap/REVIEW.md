review retarget-snap: land with follow-ups
3ece46aa

Reviewer: Opus (high), 2026-12-10. Lane head reviewed 33830e1f (REPORT 41675f1e); ffxu-dev did not move (merge
base 403a1493 = ffxu-dev), so no merge was needed.

## Findings and fixes

1. **Fixed, cc289cb4: bones past index 256 stepped at the update rate under a hidden or tiny parent.**
   `Runtime/Animation/RetargetJob.cs` (lane version, the `transSnap0..3` register set) kept "an ancestor crossed a
   hand flip or collapse this frame" for the first 256 bones only; a bone whose parent index was 256 or more fell
   back to the parent's `SnapOnly` flag. `SnapOnly` is also set for a parent that is hidden on both updates or whose
   drawn scale product is under 1e-6, so every bone past 256 under such a parent snapped to the nearer update every
   frame (30 Hz steps at ×2/×4) instead of blending, which breaks "all 3D animation smooth" for any big rig.
   Now a per-batch `NativeArray<byte> TransSnap` (`RetargetJob.cs:152`, read at `:172`, written once per bone) owned by
   `PoseJobs` (`PoseJobs.cs:476`, sized with the other retarget arrays at `:1113`, disposed at `:1282`). Each task
   writes only its own bones, so it is race-free under the parallel-for; no per-frame allocation.
   Test `MirroredBoneBlendTests.RetargetJobBlendsSolidBonesPast256UnderAHiddenRootAndStillPropagatesATransition`
   (302-bone chain): red on the old rule (`Expected 1.5, But was 1.0`, `.scratch/unity-EditMode.86Qo0uTX.xml`),
   green after.
   Today's rigs are below 256 (Ipiria 240, largest HD party rig 183), so this was latent in the rooms I ran.
2. **Review tooling, 3ece46aa: the spike census counts held steps.** `SelfTests/SpikeCensus.cs` now counts, per bone
   and game update, a bone drawn still on one frame and moved on another (a step, not a blend) and splits them into
   steps the game causes (a hand switch or collapse on the bone or an ancestor) and any other. The summary gains
   `steps X in Y moving bone-update(s) (G game hand/collapse, O other), largest skeleton N bones`. Doc line in
   `docs/dev-tools.md` (census section). This is how the over-snap numbers below were measured.

Checked, no change needed:

- **Census calibration (33830e1f).** `SpikeCensus.cs:201/:266` now calibrate a bone's probe unit only on a frame with
  `|det| >= 1e-6`. Before, a bone first seen collapsed (`HiddenScale` 1e-3, det 1e-9) calibrated a probe unit
  ~1000× too long and reported a false turn when it reappeared; after, calibration waits for a solid frame and the
  bone is still followed for hand switches, jumps and determinants (those paths don't read the unit). It doesn't
  hide real faults: the lane's before-numbers (41/107/181) were taken with it, and my run below still sees 332 game
  hand switches and 248 game-caused steps on the Ipiria.
- **Propagation rules.** `ShrinkHidden == 0` keeps a hidden element's bone on its rest under the parent and its
  children blend (test above, first half); a transition (hidden ↔ shown, hand flip) snaps the whole subtree in
  lockstep (second half). Followers take `SnapOnly` from the follow bone and the parent; rest-only children under a
  `SnapOnly` parent are marked too. `AimDirection` never slerps across a snapped element (`forceSnap`/`aimSnapped`).
- **Other blends.** `NativePose.Interpolate`, `StateView3D.Pose.Interpolate`, `AnimClip` (`MixRotation`),
  `ReserveIdle` (`BlendTRS` with `NeedsSnapDet` on the scale product) and `RetargetRig` attach points all go through
  `PoseBlend`; for same-hand, non-degenerate poses the result is the old lerp/nlerp-slerp bit for bit
  (`MixRotation` = the old `SlerpLikeUnity`). The one widening is `ScaleAxisFlips` (any axis sign change, not only
  an odd count): an even two-axis flip is a 180° turn written as scale; in the decomposed paths scale signs are all
  equal (`FromColumns` multiplies all three by the det sign), so it can only trigger on raw TRS clips (ReserveIdle,
  AnimClip), which is the intent.
- **BodyOverride (ragdoll hand-back) on retargeted bones.** Output can now be `SnapOnly`, and
  `NativePose.Interpolate(Output, override, w)` then pops at w = 0.5 instead of blending. This only happens on bones
  under a hidden, collapsed or mirrored element, which already snap. Live: ragdoll self-test 17/17 PASS, hand-back
  jump 0.38 (frame before 1.04), weapon far-end jumps 0.21/0.14 (limits 1.5/1.0).
- **Burst/IL2CPP/GC.** The new code is blittable structs, static `PoseBlend` helpers with `AggressiveInlining`, no
  managed types in jobs; `TransSnap` is a persistent NativeArray resized with the roster. Bench GC 0.5 KB/frame,
  the same as the lane's before (0.6 KB).
- **B194 hd-sleeves overlap.** B194 hasn't landed on ffxu-dev; this lane doesn't touch ClothView/ClothFallback. The
  shared files are `StateView3D.cs` (62 lines changed) and `PoseJobs.cs`: whoever lands second merges, keeping both sides.

## Live results (player 3ece46aa)

Snap counts are the census's held steps (a bone drawn still on one frame and moved on another within one update):

| run | box | actors | moving bone-updates | steps (game / other) | faults |
| --- | --- | --- | --- | --- | --- |
| Ipiria ×2 Remastered, `--devsave=37 --battle=22,1,0 --rig-seam=identity --pose-idle`, 15 s (lane head 41675f1e) | x-boss | m059 m023 m017 (240-bone rig) | 340,351 | 248 / 0 | 0 drawn, 332 game hand switches |
| Ipiria ×2 Classic, same (41675f1e) | x-boss | same | 316,034 | 0 / 0 | 0 drawn |
| Ipiria ×2 Remastered, same + `--pose-spikes-all` (3ece46aa) | x-boss | 12 models: m059 m023 m017, party c001 c002 c006, weapons | 544,554 | 260 / 0 | 0 drawn, 332 game hand switches |
| Ipiria ×4 Remastered, same + `--pose-spikes-all` (3ece46aa) | x-boss | same 12 | 601,106 | 16 / 0 | 36 drawn, all on game-hidden elements (game det 0 → -0.00146, m023 bones 107-110), 0 other; 35 game faults, 644 game hand switches |
| HD field ×2, `--devsave=15 --pose-watch=25 --pose-spikes-all --high-detail-field-models=on` (klyt00) | x-boss | c001 c002 c004 c005 c006 (HD c1xx, up to 183 bones) + f001 | 408,943 | 0 / 0 | 0 drawn |

Every Ipiria step (248, 260, 16) is a game hand switch or collapse on the bone or an ancestor (the bones the lane must snap); FFXU-own steps are 0 in
every run, so the rule does not over-snap thin, small or far-scaled bones on these rigs, and same-hand poses blend.
The ×4 drawn faults are the class the lane's own ×4 x-boss run reported (40 game-hidden): the game hides the element
for one update and FFXU draws it hidden for that frame. The party steps (c001 at update 367, ≤0.6 % of its size) are
classed game-caused by the census (an ancestor element hidden or collapsed that update).

- Ragdoll death (`--devsave=12 --selftest-ragdolls --battle=34,0,0 --party=01000405ff020306 --speed=2`): PASS 17
  checks, 4 falls, 1 hand-back (bones moved at most 0.38 into the game's pose), 0.092 ms a frame (most 0.297), 0 B.
- Sweep (`tools/xleft.sh sweep 7 15 27`, x-left): 3/3 PASS, 3 exact map/update matches, mean RGB 9.169 / 6.897 /
  6.681 (median 6.897, worst 9.169).

## Cost (x-left `--exclusive`, `--bench=field --devsave=15 --high-detail-field-models=on --look=remastered`, klyt00)

| | work mean/p95 | render mean/p95 | GPU mean/p95 | GC/frame |
| --- | --- | --- | --- | --- |
| lane before (REPORT) | 4.35 / 6.45 ms | 1.17 / 1.69 | 3.43 / 5.13 | 0.6 KB |
| lane after (REPORT) | 4.36 / 6.49 | 1.14 / 1.68 | 3.44 / 5.11 | 0.6 KB |
| review head 3ece46aa | 4.40 / 6.57 | 1.11 / 1.63 | 3.44 / 5.13 | 0.5 KB |

205.5 fps, p99 7.40 ms, 870 draws, RX 5700 XT (RADV, Vulkan), 1861×1024. Flat within run-to-run noise
(work +0.05/+0.12 ms is inside the spread between the lane's own two runs).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (3 runs: lane head, after the fix, after the census counter).
- `tools/unity.sh test EditMode "Retarget|Mirrored|Pose|Anim|ModelDetail|Hair|Cloth|Ragdoll|ReserveIdle"`: lane head
  187/182/0/5; with the fix 188/183/0/5 (the new test added); red run of the new test alone on the old rule 13/12/1.
- log-scan on every player run: 0 exception/error lines.

## Owner check

"Battle with the Ipiria (or any monster that flips a limb) at ×2 and ×4 in both looks, and walk a room with
high-detail field models on: limbs move smoothly, with no one-frame collapse or tongue spike, and nothing steps at
30 Hz."

## Follow-ups

1. Census calibration uses an absolute `|det| >= 1e-6` in game units and in drawn root space; a model drawn at a very
   small root scale (det of a normal bone near 1e-6) would never calibrate its probes. Make it relative to the
   track's first solid det or the root scale.
2. The retarget job's `parentSnapOnly` also reads `NeedsSnapDet(ps.x*ps.y*ps.z)` on the drawn rig's global scale: a
   shown rig whose armature is authored at ~0.01 scale would have every bone `SnapOnly`. None of today's rigs does
   (0 steps on the HD party rigs), but a rig-scale-relative test would be safer.
3. A test with a rig over 256 bones from a real model (none exists yet) once one ships.
