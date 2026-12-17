land with follow-ups
reviewed head efdf35e3f

# B514 walk-model-yuna: review (Opus high)

Lane ready at 8f25e29cc (report 72f37e001). I merged ffxu-dev at 8d7c3430c, and again at efdf35e3f for B507. Neither
merge had conflicts or needed manual edits.
I made one fix, 8115da3c2.

## Findings

1. **The wall self-test passed when the leader never moved. Fixed in 8115da3c2.**
   - `Runtime/Modding/WalkModelSelfTest.cs` Wall() judged each direction only by whether frames were "blocked"
     against the run's fastest frame.
   - In the lane's own run-walk-after, stick 0.35 sits inside the game's dead zone. Each direction moved 0.0 units
     and the run still printed PASS.
   - In run-room2d-after3, one room-entry snap at 6603 units/s became the "free speed". After that, 96 of 97 frames
     counted as blocked.
   - Fix: a new `Runtime/Modding/WallRunMeter.cs`.
     - A frame faster than 450 units/s is a jump. It is neither travel nor the free speed.
     - Bad frames (dt 0, NaN) are skipped.
     - Each direction must cover at least 2 units (the same as the walk mode) or the run fails with
       "the leader never moved 2 units going …".
   - `Tests/EditMode/WallRunMeterTests.cs` has 5 tests: the lane's 0.0-unit run and the 6603/s snap, taken from the
     lane's logs, plus blocked and bad-frame cases. They fail on the old judge (no meter, so no travel floor, and the
     snap is taken as the free speed).
   - Live check: stick 0.35 now fails with "never moved"; stick 0.55 passes (see Checks).
2. **The stick setting 0.55 is fine.**
   - The game's dead zone is 0x51..0xaf around 0x80, about ±0.37 (ff33 control-mod notes). So 0.55 walks and 0.35
     does not, which explains finding 1.
3. **Own moves (`Runtime/WalkModel.cs:280` MoveSets, `:312` TryOwnMotion) are safe for every model and every room.**
   - Covered: party c001/c101 Tidus, c002 Yuna, c003 Auron, c004 Kimahri, c005 Wakka, c006 Lulu and c007 Rikku.
     Rikku has no turns, so her turns stay on the retarget.
   - A non-party model, or a move the model doesn't have, returns false and falls back to the leader's motion through
     the retarget rig, so different bone counts are handled.
   - Cuts snap. A new instance resets state. Classic and `--no-walk-own-moves` skip it.
   - Nit: `StateView3D.WalkPose.cs:102` `RetargetClipPose.TryCreate` is retried every frame while it returns null. The
     library does not mark the pair as failed, but the retry is only cached dictionary lookups (follow-up).
4. **Body damping (`Runtime/Animation/ClothChains.cs:941`, AirDrag `:1109`, MaxOriginSpeed `:1117`).**
   - The link's own origin gives the body velocity.
   - It runs in 120 Hz substeps, stable at ×4.
   - Teleports are clamped to 200/s, and a jump larger than 10× the link length resets.
   - dt 0 skips the step, and non-finite values reset.
   - It changes every non-HairSpring chain, which is intended: the B469 wedding dress, B438 costumes, Lulu's belts
     and the B507 FFX-2 skirt. `--no-body-damping` switches it off.
   - SideOf `:1359` now uses radius² × 0.25. It also affects all chains; ClothSide tests pass.
5. **The 2D-room floor (`Runtime/Rooms3D/RoomUnderFloor.cs`, `Runtime/Shaders/ClassicSurface.hlsl:271`,
   `RebuiltRoom.cs:352` PublishFloor).**
   - Where it applies:
     - Remastered only, and the game camera only (`RoomUnderFloor.cs:133`). It is off in Classic, the map and our own
       cameras.
     - Hooked only while a rebuilt 2D room draws, and cleared otherwise.
   - What it hides:
     - Only character and cloth fragments (FFX_CHARACTER/FFX_CLOTH), more than 0.4 units under the nearest floor along
       the pixel's ray.
     - Effects, room layers, shadow casters and the target-ID pass are untouched.
     - When off, the cost is one uniform branch.
   - Levels: the test uses the nearest floor surface on each pixel's ray, so stacked levels and slopes work.
   - Holes: only the core walk-mesh triangles form holes.
   - Risk (follow-up): the floor pass clips the skirt at edge alpha 0.5 (`Rooms3D/Resources/FfxuRoomFloor.shader:133`).
     So the hiding floor reaches about 5.8 units past the walk mesh (FloorInnerMargin 3.5, FloorOuterMargin 9,
     `RoomProjection.cs:179`). That can hide a character standing just below a ledge. Hiding with the core (or the
     inner collar) only would be safer. I saw no case of it in the runs.
   - Cost risk (follow-up): `Rooms3D/WalkFloor.cs:61` TryPlaneUnder is an O(n) scan of the core triangles, run once
     per drape actor per Tick (`ClothChains.cs:765`). It is cheap in the measured rooms, but large walk meshes should
     get a grid.
6. **Hair only where it should be.**
   - `HairSurface.cs:256`: the own-hair fallback runs only when no sheet gave a strand.
   - Census probe over the chr models:
     - c002 gets 5 strands, c004 1, c007 1, c102 4, c104 1, c107 2, c121 5.
     - c001/3/5/6 and c101/3/5/6 get none, as before.
     - c008/c108 get nothing.
   - Monsters, helmets, fur and bald models are not touched, because PartyHairProfile limits hair to party models.
7. **Walking model off is a flag check.** `StateView3D.cs:2327` is `_walkSlot >= 0`, with no allocation.
8. **Tests guard what they claim.**
   - The lane's failfirst logs show its new tests red on the parent.
   - The wall self-test was the only check that could pass without moving, and finding 1 fixes it.

## Checks

Unity checks ran at 8115da3c2 and again on the merge efdf35e3f. Player runs used a build of 8115da3c2.


- `tools/unity.sh check`: FFXU compile ok.
- `check-test-filter`: ok, selects all 7 new or changed test classes (WalkModel*, WallRunMeter, …).
- Filtered EditMode + WallRunMeter (includes RealDataIsolation, so the full suite): 5945 total, 5902 passed, 0 failed, 43 skipped (exit 0, `.scratch/unity-EditMode.WKRXiPdg.xml`).
- Sweep `7 15 27` on x-left (player built at 8115da3c2): 3/3 PASS, checkpoints matched, 3 exact map/update matches,
  mean RGB difference 6.9 / 9.3 worst (within 12/255).
- Live, x-left, developer saves (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-walk-model-yuna`):
  - `--selftest-walk-model=wall --devsave=67 --walk-jump=375,1 --walk-choice=yuna --walk-stick=0.35`: FAIL as it
    should, "the leader never moved 2 units going up (stick inside the dead zone …)". The same run passed before the fix.
  - Same with `--walk-stick=0.55`: PASS, 18.5 / 32.8 / 65.7 / 15.3 units up/right/down/left, top speed 67-77/s.
    Plain Yuna has no drape, so its drape counts are 0.
  - Walk self-test (`--selftest-walk-model=walk`) PASS on devsave 7 and 52: all 12 model × look pairs drawn and
    walked, kept through a room change, Tidus back when Story and the mod are off.
  - The lane's own dress run (`--walk-jump=375,1`, default choice = wedding Yuna, drape on) with the new judge: PASS.
    - Travel 19.6 / 33.6 / 119.7 / 60.3 units; one snap skipped (right).
    - Blocked mean swing 34.8 / 36.5 / 26.3 / 33.4 deg; the lane's run had 33.5 / 37.4 / 15.1 / 32.9.
    - "Down" moves because the old judge took a 210.6/s snap as the free speed, so different frames counted as
      blocked.
    - The lane's dress numbers otherwise hold.
- Nothing drawn changed in the review, so I took no new pictures.

## Cost

x-left, 1861×1024 Vulkan, `--exclusive`, `--walk-cost=8`; Auron as the walking model vs none, two rounds each,
about 476 frames per row. "Before" = this player with `--no-walk-own-moves --no-under-floor --no-body-damping` (B514's
three parts off), "after" = all on. Main work excludes sleeps and waits.

| Room | Run | main work mean / p95 (ms) | render mean / p95 | GPU mean / p95 |
|---|---|---|---|---|
| 3D, devsave 7 | before, none | 0.029 / 0.000, 0.025 / 0.000 | 1.43 / 1.86, 1.38 / 1.79 | 5.08 / 5.29, 5.11 / 5.27 |
| 3D, devsave 7 | before, Auron | 0.085 / 0.651, 0.104 / 0.954 | 1.35 / 1.75, 1.35 / 1.82 | 5.10 / 5.28, 5.13 / 5.30 |
| 3D, devsave 7 | after, none | 0.079 / 0.218, 0.040 / 0.321 | 1.43 / 1.83, 1.35 / 1.67 | 4.94 / 5.25, 5.01 / 5.25 |
| 3D, devsave 7 | after, Auron | 0.031 / 0.000, 0.065 / 0.000 | 1.37 / 1.75, 1.37 / 1.74 | 4.99 / 5.27, 5.09 / 5.28 |
| 2D kami01, devsave 52 | before, none | 0.019 / 0.000, 0.019 / 0.000 | 0.81 / 0.96, 0.83 / 0.99 | 3.11 / 3.19, 3.08 / 3.19 |
| 2D kami01, devsave 52 | before, Auron | 0.052 / 0.000, 0.041 / 0.000 | 0.84 / 0.99, 0.86 / 1.07 | 3.12 / 3.19, 3.07 / 3.19 |
| 2D kami01, devsave 52 | after, none | 0.046 / 0.000, 0.031 / 0.000 | 0.90 / 1.12, 0.88 / 1.04 | 3.10 / 3.39, 3.20 / 3.29 |
| 2D kami01, devsave 52 | after, Auron | 0.089 / 0.333, 0.127 / 0.728 | 0.86 / 1.03, 0.89 / 1.09 | 3.21 / 3.28, 3.21 / 3.29 |

- 3D room: no measurable cost. B514 is within round-to-round noise on all three clocks.
- 2D room: about +0.1 ms GPU (p95 3.19 → 3.28-3.29). That is the under-floor depth pass, which draws in every
  rebuilt 2D room whether or not a walking model is on. Main work with Auron rises by about +0.06 ms mean (p95 up to
  0.73 ms), and render by about +0.04 ms.
- p99 main work stays under 3 ms in every row.

## B507 conflict note

- B507 (x2-yuna) landed in ffxu-dev at 343408ada during this review. I merged ffxu-dev into the lane at efdf35e3f:
  no conflicts, no hand edits.
- Both lanes edit `ClothChains.cs` in many hunks:
  - B507 adds skin collision, leg regions, and the ClothChainCensusTests and ClothChainRulesTests files.
  - B514's body damping and SideOf × 0.25 change every non-hair chain, B507's FFX-2 skirt included.
- On the merged head:
  - `tools/unity.sh check`: compile ok.
  - The filter plus `ClothChain|X2Yuna`: 6048 total, 6003 passed, 0 failed, 45 skipped
    (`.scratch/unity-EditMode.TrL96eLg.xml`). ClothChain* is 10 passed, 1 skipped (real-model census without
    FFXU_HD_CENSUS_DIR).
- Still open: a live look at the FFX-2 skirt walking with damping on, on a build that has both lanes. The player
  runs above are at 8115da3c2, before the merge.

## Follow-ups

- The floor pass hides with the 0.5-alpha skirt, about 5.8 units past the walk mesh. Hide with the core or inner
  collar only, or check one ledge room.
- WalkFloor.TryPlaneUnder is an O(n) triangle scan per drape actor per Tick; add a grid for big walk meshes.
- RetargetClipPose.TryCreate is retried every frame for a pair that can't be made; remember the failure.
- Watch the FFX-2 skirt (B507) walking with body damping in the next build; tests pass on the merge.

## Owner check

Walking model (Yuna or any party member) in a 3D room and a rebuilt 2D room:
- The model uses its own walk, run and turn moves, Rikku's turns excepted.
- Skirts and belts trail back a little when running and settle when stopping.
- In 2D rooms, legs no longer show through the painted floor.
- Feet on the floor and characters on upper or lower levels are still drawn.
- Hair moves only on models that have hair.

## Implementer quality

Careful, well-measured work: fail-first logs, census probes, flags to switch each part off, and clear notes on
cost. The one miss was the wall self-test's own judge. It accepted a run that never moved, and the lane's evidence
shows exactly that PASS, so the lane didn't read its own self-test output closely.
