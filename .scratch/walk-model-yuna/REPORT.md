ready 8f25e29cc

# B514 walk-model-yuna: report

Code HEAD 8f25e29cc (lane commits + `git merge ffxu-dev`, clean); the report commits after it change no code. Live
runs on x-left used the player built from e3e5c46ec; the room2d pair was synced again from the same build. The commits after it are a doc line (5b9ef8f63) and the merge, which touches none of this
lane's files.

## Changes

- e08bf04aa: the walking model plays its own character's field moves (stand, walk, run, turns) on the leader's
  timing, with fades between them (owner 1607/1611/1612 gait). `--no-walk-own-moves` keeps the old retargeted motion.
- e8ef0dc6d: draped cloth damps against the body, not the air: `-(v - v_body)*c - v*AirDrag`. When the body is
  blocked and the run animation keeps going, the cloth follows the body's real motion and does not stream out
  (owner 1625 hiku20). `--no-body-damping` turns it off for before/after runs.
- 2401cdbd3: 2D rooms' walk floor (`WalkFloor`, `RoomUnderFloor`, `FfxuRoomFloor.shader`) hides what goes below the
  floor and cloth rests on it (owner 1617).
- a98467b2e: a model whose head sheets hang nothing takes strands from its own hair; wedding c121 now has 5 strands
  (owner 1615).
- 3c6bee5ad, e3e5c46ec: wall self-test `--selftest-walk-model=wall`:
  - re-asks a room jump while the game refuses it or drops it;
  - `--walk-choice/--walk-stick/--walk-rest` for idle, walk and run clips;
  - logs the dress's mean swing over all links, blocked p95 and frames on the floor.
- 5b9ef8f63: docs. `--walk-stick=0.35` sat inside the game's own stick dead zone (`Sg_ControlPlayer`: ±96 on the
  doubled offset, about stick 0.375), so the leader stood still. 0.55 walks at about half speed (61.6/s vs 113/s run).
- docs/dev-tools.md: wall self-test, own moves, 2D-room floor, cloth against walls, hair on any model.

## Tests

- `tools/unity.sh check` after the merge: compile ok.
- `check-test-filter.py` on the committed tree: ok, selects all 6 changed test files.
- Filtered EditMode after the merge: 333 total, 308 passed, 0 failed, 25 skipped (the real-model census tests skip
  without FFXU_HD_CENSUS_DIR).
- Same filter with FFXU_HD_CENSUS_DIR (hd-sleeves cache + c121): 333 total, 329 passed, 3 failed, 1 skipped.
  - The 3 failures are ClothGarmentTests (NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync,
    NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses, PartyModelsHangFromTheirPinsCensus).
  - They are cache-environment failures from the mixed census folder and fail the same way without this lane's change.
  - TheFfx2WeddingYunasLocksHang passes.
- Full EditMode once, before the merge: 5913 total, 5869 passed, 1 failed, 43 skipped. The one failure is
  NativeExportsTests.TheInstalledPluginExportsEveryImportedEntryPoint (stale installed plug-in). It passed after a
  native rebuild in the filtered run.
- Fail-first tests: ClothSideTests (body-relative damping), WalkModelTests, WalkModelHairTests,
  WalkModelFloorShaderTests, Rooms3DTests.

## Live (x-left, devsave 67 hiku20 unless said, same player)

- Wall run (owner 1625), dress mean swing while blocked, before (`--no-body-damping`) → after:

  | Direction | Before | After |
  |---|---|---|
  | up | 50.9° | 33.5° |
  | right | 56.5° | 37.4° |
  | down | 27.1° | 15.1° |
  | left | 41.6° | 32.9° |

  - Blocked p95 drops from about 59° to 39–46°.
  - Free-running mean drops from 40–52° to 28–38°.
  - The single-link max stays at 85–96°. The cone clamp runs before the body and floor pushes, so the max is a poor
    metric.
  - Clips: `live/wall-{before,after}2.mp4` with sheets. The hiku20 top-down camera keeps Yuna near the bottom edge,
    so the stills are weak; the numbers are the evidence.
- 2D room, owner 1617 (devsave 67, `--walk-jump=351,0` hiku02, wedding Yuna, 60 fps). Before
  (`--no-under-floor`) and after ran on the same player:
  - The pictures use the room's fixed game camera, which is the owner's angle (their report had camera mode Game).
  - Clips: `live/room2d-{before3,after3}.mp4` with `-sheet.jpg`.
  - Stills: `live/room2d-{before3,after3}-still.jpg`.
  - Feet and hem crops, before on the left, after on the right, frames 0/20/60/80: `live/room2d-hem-crops.jpg`
    (one per frame: `room2d-hem-f*.jpg`).
  - Before: the dress hangs straight down through the invisible floor and off the bottom of the picture.
  - After: the hem stops at the floor and spreads into a train behind her while she walks away.
  - Frames with the dress on the floor, before → after: up 0 → 126, right 0 → 96, down 0 → 79, left 0 → 71.
  - The mean swing goes from about 14° to about 35°. The floor lifts the hem, so a larger swing is expected
    here.
  - Both runs PASS.
  - A small dark hole at the back of the skirt shows in both runs (frame 20). It comes from the mesh and is not
    new.
- Walk and run clips (Yuna, own moves before/after):
  - `live/walk2-{before,after}.mp4` at stick 0.55, top speed 61.6/s.
  - `live/run-{before,after}.mp4` at stick 1, top speed 113/s.
  - The run-after sheet shows Yuna's own run.
  - The first walk runs (stick 0.35) did not move; see the docs fix above.
- Hair: c121 has 5 strands in the census and the log. No separate close-up clip: `--selftest-hair-roots` cannot pick
  the walk-model choice. The wall clips show the hair moving.
- Cost, devsave 7, Auron walking vs none, 1861×1024 Vulkan:
  - Main-thread work: +0.03 to +0.26 ms mean, p99 up to 4.6 ms.
  - Render thread: flat (±0.05 ms).
  - GPU: +0.05 ms.
  - Before (`--no-walk-own-moves --no-under-floor`) and after are within noise.
- Sweep 7 15 27: 3/3 PASS, exact map/update matches, worst mean 9.3/255.

## Follow-ups

- In wall-after, the "down" leg's top speed was 210.6/s, and room2d had 741 and 4360/s outliers. These look like
  teleports in the speed sample, not cloth; the self-test could skip speeds above 2× the run speed.
- A side camera for the wall self-test would give a clean still of the dress at the wall.
- `--selftest-hair-roots` could take a walk-model choice (`--hair-roots-walk-choice`) for close-ups of swapped
  models.
- The wall self-test passes even when the leader does not move. It could fail when total travel is 0.
