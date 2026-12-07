review rooms-3d: land with follow-ups
f629402d

# R13 rooms-3d: independent review

Reviewed `lane/rooms-3d` from `e4af7efb` (code `124de0d9`), merged `ffxu-dev` (`e46920a3`, B138 `kernel-text-editor`, conflict-free at `97fde40c`), and applied 6 review fixes through `f629402d`.

## Findings and fixes

1. **High — Teardown `NullReferenceException` on quit (`RebuiltRoom.cs:212-233, 399-413`) — fixed (`cccac255`).**
   `RebuiltRoom.Dispose()` called `SetDrawing(false, "disposed")`, which accessed `p.Renderer.enabled`, `p.Flat.Renderer.gameObject.layer`, and `f.Renderer.enabled` without Unity null checks and matched floors via `f.Go.name.EndsWith("#" + Scene)`. On quit, Unity destroys scene `GameObject`s before `StateView3D.OnDestroy()`, throwing a `NullReferenceException` (reproduced live on pre-fix runs) that aborted `Dispose()` before freeing meshes/materials and aborted `StateView3D.OnDestroy()` before `_library?.Dispose()`. Guarded all renderer accesses, switched floor toggles to direct `kv.Key == Scene` checks (zero allocations), cleared `_pending` on failed/overlay rooms, and added `DisposeHandlesAlreadyDestroyedRenderersWithoutThrowing`.

2. **Medium — Per-frame O(N²) `Follow` scan, redundant native material reads, 1-frame texture-animation lag, and missing `MapPan` guard (`RebuiltRoom.cs:170-210`, `MapLayers.cs:60-61, 211-244`) — fixed (`21e4d0de`).**
   `Follow` linearly scanned `_planes` per layer every frame (`UnityEngine.Object.op_Inequality`) and queried `GetTexture`/`GetFloat` on both source and rebuilt materials even in static rooms; `MapLayers.Animate` ran after `MapLayers.Tick`, leaving animated 2D layers (`kami01`, `bsyt03`) 1 frame behind; `Tick` checked `Squeezed` but not `MapPan`. Added O(1) `_byFlat` lookup, cached `Shown`/`Textures`/`Cuts`/scene rotations/`_FfxuRoomPainting` (0 native calls in `Follow` at rest), synced animated textures in `MapLayers.Animate` via `SyncTextures()` and cuts on map change via `SyncCuts()`, guarded `MapPan` drift, and added `SyncTexturesSyncCutsAndMapPanGuardKeepPlanesInStep`.

3. **Low — First-room shader/material load spike (`RebuiltRoom.cs:81, 239, 369`) — partially mitigated (`54bb4d28`, `96fc1b46`).**
   Cached `ClassicProjectedLayer` and `FfxuRoomFloor` statically and prewarmed both shaders + material property sheets in `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]` (skipped in `ClassicOnly` and `--no-rooms-3d`). First-room `kami01` longest build step on x-boss dropped `5.65 -> 4.74 ms`; the remaining ~4.7 ms (x-boss) / ~7.2 ms (x-left `genk04`) on the first 2D room of a Mono run is first-call JIT + mesh/buffer init (subsequent rooms: `0.25–1.07 ms`).

4. **Low — `Rooms3DSelfTest` devsave/title race (`Rooms3DSelfTest.cs:106-135, 227-241`) — fixed (`d1bcfe4b`, `f629402d`).**
   `Settle` matched `/map/titl/titl02/` before `--devsave` loaded, and re-calling `RequestDevSave(save)` on the first map raced with `RequestMapJump`, causing sporadic `never arrived (at /map/bsil/bsil00/)` failures (10/10 on x-left before the fix; 10/10 PASS after).

## Audit summary

- **Classic & shared shaders:** `ClassicSurface.hlsl` and `ClassicProjectedLayer.shader` changes are strictly gated under `#if FFX_PROJECTEDLAYER`; `_LayerRect` defaults to `(0,0,512,448)` (old branch), `_ShadowReceive` defaults to `1`, `DepthOnly` `ZWrite [_ZWrite]` defaults to `1`. No existing material changes; `ClassicLayer`/`Map`/`Character`/`Cloth`/`Water` and `_FfxuWaterMirror` are untouched. Audited all 78 rebuilt map2d GLBs: 0 non-white `COLOR_0` layers. `ClassicOnly` and `--no-rooms-3d` never instantiate `RebuiltRoom`.
- **Census completeness (146 vs 129):** VBF has exactly 146 `*/2d/mdl/d3d11/*.dae.phyre` files: 129 in the map catalogue (`ffx-import maps`: 78 rebuilt / 806 layers, 27 overlay, 24 empty, 0 partial) + 17 outside it (**4 battle stages**: `bsil03_a`, `cdsp00_a`, `mtgz07_a`, `stbv00_a`; **13 unreferenced field folders** with no active catalogue event: `bltz00` [active events use `lchb08`/`slik11`], `hiku17`, `ikai07`, `kami08`, `hiku22..hiku30`). Zero catalogue levels without a 3D model were missed. Confirmed `kami00` (6 layers, `z=0.01..0.06`) and `bika01` (10 layers, `z=0.01..0.05`) are near-plane overlays over 3D rooms.
- **Scene & layer switches / occlusion / picking / window shapes / IL2CPP:** Verified `kami01` (`devsave 52`) `MapPartHide(2)` opens the back door cleanly in rebuilt vs flat (`diff8` black over doorway), foreground counter/shelf occlude shopkeeper/Kimahri/Rikku cleanly, `slik04` and `znkd00` draw scene 2 accurately (`mean 0.0008 / 0.1623`), `hiku00` (4 scenes, 29 planes) rebuilds cleanly. `ClickToMove` raycasts `WalkMeshNav` / `TalkTargetInfo` mathematically (no colliders added). Confirmed `ptkl14` (`devsave 14`) click-move stage-1 `ControlLost` (`dist=38.5` walking to `(-27.3, 20.1, -27.3)`) reproduces identically with `--no-rooms-3d` and 0 lines changed in `Runtime/Field/ClickToMove/` (pre-existing indoor trigger walk issue). Verified `kami01` at 4:3 (`1024x768`), 16:9 (`1280x720`), and 21:9 (`1920x810` with B51 `RoomSideFill`, zero floor bleed outside `_FfxuRoomPainting`). Zero reflection/dynamic code/native delegates in `Runtime/Rooms3D/` (IL2CPP-safe); `contact-look.jpg` and `contact-plain.jpg` show clean, grounded floor shadows and SSAO contacts.

## Checks

- `tools/unity.sh check` + `tools/unity.sh test EditMode 'Rooms3D|MapLayers|RoomSide|Shadow'`: compile ok; 65/65 passed (`Rooms3DTests` 12/12).
- Full EditMode suite (`f629402d`): **2011 total, 2001 passed, 0 failed, 10 skipped** (stamped).
- `python3 -I tools/check-privacy.py`: `privacy: clean`; `upstream/` submodules untouched.
- `tools/xleft.sh sweep 7 15 27` (`d1bcfe4b`): **3/3 PASS**, 3/3 exact map/update matches (`7: 9.247`, `15: 6.897`, `27: 6.667`).
- `x-left` `--selftest-rooms-3d --hide-actors` (`f629402d`, 1920×1080, 10 key/multi-scene rooms `genk04,lchb12,bsvr04,kami01,ptkl14,slik04,luca04,ikai01,hiku00,znkd12`): **10/10 PASS**, 0 exceptions (`mean` 0.0008–0.0416, `znkd12` 1.8292 from depth-aware water/reflections).
- `x-left --exclusive` cost (`kami01`, 1861×1024 Vulkan, 15 s × 4 segments, rebuilt/flat/rebuilt/flat):
  - **Before (`e4af7efb`, default Remastered):** GPU during the run: others 0.6% avg, 1.9% max, 30 samples; GPU busy 56% avg; shader 800–1675 MHz, mem 100–875 MHz; box CPU 17% avg, 24% max.
    - rebuilt: main `3.089/3.496/3.803 ms`, render `0.723/0.917/0.961 ms`, GPU `2.309/2.929/2.946 ms`
    - flat: main `2.645/3.005/3.336 ms`, render `0.708/0.942/0.980 ms`, GPU `1.886/1.912/1.919 ms` (+0.444 ms main, +0.423 ms GPU)
  - **After (`d1bcfe4b`, default Remastered):** GPU during the run: others 0.5% avg, 1.2% max, 30 samples; GPU busy 57% avg; shader 800–1810 MHz, mem 100–875 MHz; box CPU 17% avg, 21% max.
    - rebuilt: main `3.074/3.486/3.807 ms`, render `0.703/0.904/0.949 ms`, GPU `2.281/2.928/2.945 ms`
    - flat: main `2.615/2.974/3.259 ms`, render `0.700/0.922/0.964 ms`, GPU `1.884/1.916/1.923 ms` (+0.459 ms main, +0.397 ms GPU; 0 exceptions)
  - **After (`d1bcfe4b`, `--shadows=off`, isolating static planes + floor):** GPU during the run: others 0.6% avg, 2.0% max, 30 samples; GPU busy 56% avg; shader 800–1575 MHz, mem 100–875 MHz; box CPU 15% avg, 20% max.
    - rebuilt: main `2.710/3.073/3.348 ms`, render `0.666/0.899/0.940 ms`, GPU `2.041/2.733/2.748 ms`
    - flat: main `2.624/2.966/3.257 ms`, render `0.710/0.932/0.973 ms`, GPU `1.886/1.914/1.920 ms` (**+0.086 ms** main, **−0.044 ms** render, **+0.155 ms** GPU — confirming ~81% of the main delta and ~61% of the GPU delta are URP real-time shadows activating once `LayersOnly` flips false).
- `x-boss` checks: `devsave 52` (`kami01`) `--selftest-click-move` PASS (0 exceptions); `devsave 14` (`ptkl14`) `--selftest-click-move` fails stage 1 (`ControlLost`, `dist=38.5`) identically rebuilt and with `--no-rooms-3d`; 11-room consecutive load run PASS (0 exceptions); 4:3 / 16:9 / 21:9 stills kept in `.scratch/rooms-3d/review/`.

## Follow-ups

- **Free-camera lane:** enable Third/First-person rotation/zoom + ~0.2-unit sway within the measured per-room translation radius (`docs/rooms-3d-results.md`), and inpainting/authored layers for wider camera travel.
- **Lua dressing on API 5:** expose `ffxu.rooms.dress(room, scene, layer, "mesh.obj")` (cleared on reload) now that B138 claimed API 4.
- **Pre-existing click-move indoor trigger failure:** `ClickToMoveSelfTest` stage 1 walks into an exit/event trigger (`ControlLost`) in small indoor rooms (`ptkl14` devsave 14, `hiku00` devsave 68).
- **Optional IL2CPP / `ShaderVariantCollection` check:** verify first-room build step under IL2CPP (without Mono JIT) and add `ClassicProjectedLayer`/`FfxuRoomFloor` to `LiveLookWarmup` if a switchable F7 first-press budget needs GPU pipeline warmup.
