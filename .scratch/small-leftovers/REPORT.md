ready e3e0a5b2

# B207 small-leftovers

Commits: 291faf05 (stage clips), 7c924ecb (paused pyreflies), e3e0a5b2 (docs).

## 1. Stage draws ran the room's scenery and see-through clips

- **Cause:** `RoomSceneryClip` and `SeeThroughClip` read `_FfxuSceneryBounds` and `_ffxu_see_from` through screen UV. Since B204, an offscreen pass's screen is the atlas, so these room globals clipped stage cells. Only some stages zeroed `_ffxu_see_from`, and none zeroed the scenery bounds.
- **Fix:** a new `Runtime/OffscreenRoomClip.cs`. `Begin` saves both globals and sets them to zero in the pass's command buffer; `End` restores them. Every `OffscreenCameraGlobals.Apply` caller now uses it:
  - SpoilsModelStage.cs:539/573
  - PartyPickerStage.cs:1445/1456 (Begin/EndStudioGlobals)
  - BattlePortraits.cs:714/736
  - LoadingView.cs:603/617
  - EnemyModelPreview.cs:389/411
  - FireScreenProbe.cs:364/367
  - MapRenderer.cs:821/856
- The water mirror stays exempt; it keeps its own `_FfxuWaterMirror` skip.
- **Tests** (OffscreenStageTests):
  - `EveryOffscreenPassIsImmuneToTheRoomsScreenClips` is a census: every caller must pair Begin/End.
  - `TheRoomClipIsOffForTheStageAndGivenBackAfter` runs a real command buffer and checks the globals are zero during the stage and restored after.
- **Pictures** (`.scratch/small-leftovers/{before,after}/{results,picker}`, `cmp-results-glass.png`): zkrn03 (devsave 96) at 1680×720, results glass plus 12 party-picker shots. Before and after look the same; differences are 0.00–0.7% scattered pixels from animation timing. In these runs the scenery clip did not reach a stage cell, so the pictures show no regression but cannot show the fix. The tests are the proof.

## 2. Burst-only pyrefly meshes rebuilt on paused frames

- **Cause:** in `PyreSmoke.TickInner`, the burst-only path (no placed flies) called `Build` every frame.
- **Fix** (PyreSmoke.cs:843): when `Dt <= 0`, the mesh is not dirty, the jobs path is unchanged and `CameraChanged` is false, the frame keeps the mesh (`PausedBuildsSkipped`). `CameraChanged` now also compares pixel width, pixel height and aspect (1038/1052), which catches a resize or render-scale change. A gamma flip (F7), a new burst (Play/Kill) and a jobs switch still rebuild. Burst ages don't move while paused, so a speed change has nothing to rebuild.
- **Test:** `BurstOnlyPausedFramesKeepTheMeshButRebuildWhenSomethingChanged`. It checks 11 paused frames are skipped with an identical mesh and 0 B allocated, and that a camera turn, resize, F7, jobs toggle, new burst or running frame each rebuilds once.

## Checks

- `unity.sh check`: compile ok.
- EditMode filter `Pyre|PyreSmoke|Spoils|PartyPicker|Portrait|LoadingView|EnemyModel|SeeThrough|OffscreenStage`: 220/220 passed.
- `xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, mean difference median 6.888, worst 9.247.

## Paused cost

x-left, exclusive, RX 5700 XT, 1861×1024, 8 bursts held while paused, 5 segments with bursts and 5 without.

| | before | after |
|---|---|---|
| main-thread work with bursts, mean / p95 | 3.068 / 3.524 ms | 2.793 / 3.158 ms |
| bursts' own main-thread cost (with − without, mean) | +0.373 ms | +0.033 ms |
| render thread, mean / p95 | 1.062 / 1.221 ms | 0.848 / 1.040 ms |
| GPU, mean / p95 | 5.780 / 6.127 ms | 5.846 / 6.162 ms |
| allocations a frame, with / without bursts | 213 / 209 B | 218 / 218 B |

- GPU is flat: the same draw.
- Allocations are the player's baseline; the bursts add nothing, and the skipped frame is 0 B in EditMode.
- Logs: `.scratch/xleft/20261210-104714-1812582.log` (before), `.scratch/xleft/20261210-105418-1946813.log` (after).

## Owner check

Win a battle in a wide 2D room (21:9) on Remastered and open the results. The 3D spoils and portraits should show whole, with no cut edges. Pause during a battle with pyreflies rising, then press F7, resize the window and change ×1/×2/×4. The flies should stay put and redraw right after each change.
