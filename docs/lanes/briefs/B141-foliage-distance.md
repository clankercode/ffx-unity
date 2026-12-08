# B141 foliage-distance: grass that appears with the room and stays visible further

Owner bug (2026-12-08 16:1x): "remastered grass/foliage pops in on loading a frame or two late. eg i noticed it
exiting besaid huts (any of the 3 on RHS). also the plants shrink away when far from the camera, but that threshold
is a bit too close. they should stay visible further away, maybe 2x the distance."

## What is known

- `Look/Foliage/FoliageRuntime.cs` sets a room up over several frames (`SetupPhase`: worker compute, Unity assets
  through `FoliageBudgetSplitter`, then `Reveal`), and `RevealRoom` shows every layer in one frame (B83
  `frame-leftovers` made it staged, to remove a 61 ms frame). Until then the room draws without grass or plants.
- `RoomLoadHold.cs` holds the game and the room cover while the map and characters load; it does not wait for
  foliage. B95 `load-hold` and B106 `results-load-flash` own that hold.
- Each layer shrinks to nothing over the last 25-30% of its `MaxDistance`: `FoliageGrass` 400, `FloraGroundCover`
  300, `FloraJointPlants` 240, `FloraDetail` 175, `FloraBushes` 420, `FloraVines` 380, `FloraUnderwater` 460 (the
  import's units; the shaders in `Look/Foliage/Resources` and `Look/Flora/Resources` read `_MaxDistance`).
- Besaid village is `bsvr00` (map 17); the huts on its right side are the rooms to leave from. `--devsave=7` starts on
  Besaid beach; `--selftest-room-warp` and the room warp can reach map 17.

## Do

1. **Pop-in, every room.** Measure, from leaving a hut into `bsvr00` and on at least five other Remastered rooms with
   grass (Besaid beach and falls, Kilika woods, Mi'ihen, Djose road), how many frames the room shows before the
   foliage reveal. Then make the room's first visible picture include its foliage: keep the room cover (or the
   game hold) until `FoliageRuntime` has revealed, or finish the set-up while the cover is still up. Don't bring
   back a long single frame: the set-up stays spread over frames. Keep a time cap so a broken set-up never holds a
   room for long. Classic and rooms without foliage must not wait at all.
2. **Distance, every layer.** Double each layer's visible distance (the owner's "maybe 2x"), keeping the shrink at
   the far end so nothing pops. Measure GPU and main-thread cost before and after on x-left (`--exclusive`) at
   Besaid beach and Kilika woods, and say if any layer needs a cheaper far form (fewer blades, lower density) to stay
   within a few tenths of a millisecond (cost budgets are guides, not hard gates).
3. **Prove it.** A self-test or extended existing test that counts frames between the room appearing and the foliage
   reveal (0 after the fix) on room changes; pictures before/after at the far distance on Besaid beach (x-left);
   `tools/unity.sh check` and `tools/unity.sh test EditMode "Foliage|Flora|LoadHold"` (plus filters for code you
   touch); the sweep on the saves your change can touch (RULES).

## When done

`.scratch/foliage-distance/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the cause, the fix, frames of
pop-in before/after per room, the distances before/after, cost before/after (main thread work, GPU, mean and
p95/p99), pictures (paths in your run folder, copied under `.scratch/foliage-distance/`), files changed, tests run.
