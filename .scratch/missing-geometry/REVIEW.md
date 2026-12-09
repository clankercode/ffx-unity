review missing-geometry: land with follow-ups
7d317dd9

# Review of lane B159 missing-geometry (Opus medium, trial 1)

Reviewed the report commit f71e1898 (ready 5bd43f47) after merging ffxu-dev at 7d317dd9 (B169 and the briefs; no
conflicts). No code fixes were needed, so this file is the only review commit.

## Findings

### 1. The water rule (`WaterRules.IsBakedReflection`, WaterRules.cs:395; WaterRuntime.cs:444)
- **The thresholds are general, not tuned to rooms.** The rule that decides is "the whole renderer stays at or below
  the water plane + 2" (`MaxReflectionAboveWater`). Every one of the 18 old false hides in the census was a mesh that
  reaches far above the water: the ptkl02 hut up to 85, the ship up to 147, the znkd03 bridge up to 87. The genuine
  reflections top out at the water: klyt00 at 11.2 against water 11.5, znkd10 at 0.0 against 0.0. No room sits near
  the 2-unit line in either direction. The 0.6 share is B65's old `MirroredAt`. The 8-triangle floor only drops
  bika00's 3-triangle coincidence.
- **Genuine reflections still hide.** My x-boss case runs show klyt00 (devsave 15) with `forceOff=2 waterMir=2` and
  bika00 (devsave 62) with `forceOff=2 waterMir=2`. Classic draws 48/48 and 37/37 objects. Nothing else in either room
  is missing. Pictures: `review/shots`, `.scratch/xleft/klyt00_rem.png`.
- **Follow-up (owner-visible, minor).** A baked reflection merged into the same mesh as real scenery is now always
  drawn. The znkd03/znkd04 bridge mesh holds 76/76 mirrored seabed triangles. With the planar mirror on, it can show a
  doubled reflection under the bridge. That beats a missing bridge. The real fix is to hide by submesh or triangle
  range, not by whole renderer.
- **Nit.** The `max.y` test appears twice: WaterRuntime.cs:410 skips early, then `IsBakedReflection` checks again.
  Harmless.

### 2. Rigid parts on skinned models (StateView3D.cs:2403, 2426, 2517)
- **Classic stays exact.** Sweep 3/3, details below. For the mixed models the sweep saves don't cover:
  - stbv01 `m126` (devsave 78): rigid 8/8 posed in both looks, 16:9 and 21:9 (the lane's census had 0/2 before).
  - cdsp02 battle (`--battle=15,0,0`): every actor present and rigid 4/4 at 16:9, both looks. The crane and engine
    pictures in the lane's `shots` match Classic.
  - sins03 `m131`: my battle 8:78,0,0 run was refused at 16:9 (an unported `_CIatan` import, not this lane). At 21:9
    it loaded bsvr02 instead. Not re-checked.
- **Smooth.** `TickRigid` blends the previous and current bone matrix by alpha, so rigid parts move as smoothly as the
  skinned bones (MEMORY "All 3D animation smooth"). ×4 was not run live; it uses the same blend as ×1.
- **Cost.** `BuildRigid` runs once per BoneDriver. Models with no rigid part have `_rigid.Length == 0` and skip
  `TickRigid`. The only per-frame allocation is `AuditSceneGeometry` calling `BuildRigid`, and that runs only in the
  self-test.
- **No conflict with B169 or B173.** A `--anim-standin=all` run of cdsp02 shows all actors with rigid 3/3 in both
  looks. In one run `m110` was missing for a frame; the repeat run had it, which matches the lane's transient `w066`.
  `PosedPart` (used by ragdolls) now falls through to rigid parts when no skinned bone is solid. That is correct for
  mixed models.

### 3. The widescreen frustum (GameStateView.cs:555, 615, 645)
- **No story hide can leak.** In ffx-rust `ffx-chara/src/parts.rs`, `Ch_CullByDistance` clears bits 0x08 and 0x20
  every frame. It sets 0x08 only when `graphicCharacterInstanceIsVisible` fails, and only when no other hide bit is
  set and `F_CLIP` (0x800) is on. Script hides (`Ch_SetResHide`: 1, 0x12 and others) are other values, and the cull
  returns early when one is present. So a hide byte of exactly 0x08 always means "outside the game's frustum".
  `CulledByGameFrustum` also needs `F_CLIP` and keeps every magic/id exception from B35.
- **16:9 is unchanged.** `ViewWiderThanGame` is false when the window aspect matches the room camera's.
  - Rooms with a 4:3 camera in a 16:9 window now get the extra actors. That is the intent.
  - x-left's 1861×1024 window (1.817) is just wider than 16:9 (1.778), so benchmarks there run the new path.
- **First/third person and behind the camera.** The own-camera path is untouched. The test
  `PaddedFrustumIncludesWidescreenSideActorsAndExcludesBehindCamera` covers an actor behind the camera.
  - The padded box is large (half 35, centred +12). An actor just off-screen may be drawn but is still outside the
    view.
- **Live.** lchb01 at 2520×1080: 8 game actors + 4 wider-frustum actors = 12 drawn in both looks. At 1280×720: 8/8,
  0 extra.

### 4. Cost
The new work only exists when the view is wider than the game's: 6 frustum planes per actor-list rebuild, plus one
AABB test for each actor culled only by 0x08. That is microseconds. The report's +0.09 ms main / +0.09 ms GPU on
Besaid has the same draw count (568 vs 568) and is within run-to-run noise. Luca differs by 0.01. I did not re-bench.

### 5. Owner saves
`/data/shared/ffxu-runs/missing-geometry*` did not exist on x-left or x-boss when the review started. The lane cleaned
both. The review used developer saves only.

### 6. Tests
Each fix has a test:
- `WaterRulesTests.BakedReflectionNeverHidesAboveWaterBuildingsOrShips`: the ptkl02 hut/ship and znkd03 bridge stay
  shown; klyt00/znkd10 stay hidden.
- `CharacterPoseTests.MixedSkinnedAndRigidModelPosesBothSkinBonesAndRigidParts`: fails with
  `LegacySkipMixedRigid = true`, since RigidCount would be 0.
- `CameraCullTests` (2 tests): 0x08 shows only on wider views; 0x20 and event hides never show.

The water test exercises the new rule, not the old scan, so it can't fail "without the fix" in the strict sense. It
pins the rule's decisions for the real rooms, which is enough.

## Checks
- `tools/unity.sh check` at 7d317dd9: `FFXU compile ok`.
- `tools/unity.sh test EditMode "WaterRules|CharacterPose|CameraCull|Viewport|GameStateView|Retarget|Water"`: 148/148
  passed, 0 failed.
- `tools/xleft.sh sweep 7 15 27` (x-left, 7d317dd9): 3/3 PASS, exact map/update. Means 9.279 / 6.896 / 6.666 (the
  lane had 9.165 / 6.896 / 6.666).
- Live hidden x-boss census runs (7d317dd9), 0 exceptions in every log:
  - 2520×1080: stbv01 rigid 8/8. lchb01 12/12 actors (4 wider-frustum). cdsp02 battle Classic 4/4 (Remastered missed
    `w066` for one frame, which the lane also saw). bsvr02 battle 5/5.
  - 1280×720 with `--anim-standin=all`: stbv01 8/8. lchb01 8/8. cdsp02 4/4 + rigid 3/3 on the repeat run.
  - ptkl02 warp (8:16) timed out at bsvr02 in both runs, which is a self-test reach issue. The lane's before/after
    pictures cover ptkl02.
- Case runs klyt00 (devsave 15) and bika00 (devsave 62): PASS, genuine reflections still hidden (see 1).

## Follow-ups
1. Hide baked reflections by submesh or triangle range, so mixed meshes (znkd03/znkd04 bridge, ptkl02 hut skirt)
   don't double the planar mirror.
2. The census warp to ptkl02 (8:16) timed out at bsvr02. Give the self-test a direct ptkl02 save or a longer jump
   wait.
3. sins03 `m131` not re-checked live: battle 8:78,0,0 is refused by an unported `_CIatan` import (MsGetDirDivide)
   on that path.
4. A ×4 live check of a mixed model (cdsp02 crane) for smoothness, folded into the next animation lane's run.
