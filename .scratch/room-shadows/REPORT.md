ready 53efc234

**Faults & causes (6 classes, 78 rebuilt rooms).**
1. *Clipped shadows / NPC islands* (`kami01` Wakka/Kimahri/Lulu, `hiku00`, `slik04`/`swin04`/`ptkl14`): collision-inset walk meshes.
2. *Boot darkening*: `_FloorPull=0.003` pulled `FfxuRoomFloor` 0.45–0.90 u ahead of boots/3D floors (layers sit 60–900+ u behind).
3. *SSAO depth-card grime* (`ptkl14`, `slik04`/`swin04`, `kami01`, `hiku00`): flat cards (63 pairs ≤5 u, 30/78 rooms) + `_ZWrite==0` planes wrote `DepthNormals`.
4. *Long wall/prop shadows*: 0°–25° fill lights clamped to 38° / 0.58.
5. *Blob spray (`Shadows Off`)*: `GroundShadowView` shared that 38° / 0.56 throw.
6. *Hybrid fallback (`slik04`, `swin04`, `hiku00`)*: prop-only 3D models kept `LayersOnly=false`.

**Rule (Classic untouched).**
- `RoomGeometry.Floor`: 2-ring mitered skirt (3.5 u α 1→0.85, 3.5–9 u α 0.85→0, `|y|≤0.35`). `FfxuRoomFloor`: `_FloorPull=0`, `Offset 1,1`, stencil bit `64`, `FloorDepth` clip `_DepthCut=0.85`.
- `RebuiltRoom`: disables `DepthOnly`/`DepthNormals` on `_ZWrite==0` planes, disables `DepthNormals` on undressed planes, suppresses SSAO (`AmbientOcclusionRuntime.SetRoomSuppressed`) while undressed rooms draw (`CopyDepth` keeps `znkd12` water).
- `ShadowRule`: rebuilt rooms clamp elevation 58°–72°, strength ≤0.42 (`ShadowView` + `GroundShadowView`).
- `ShadowSettings.Has3DFloorReceiver` (`StateView3D.HasShadowFloor`): ignores props/sky/thin walls so hybrid rooms receive on rebuilt floors and fall back to B57 if flat.
- **Lua:** stayed in C# (shader/mesh/render-pass layer).

**Evidence.**
- *Pictures* (`.scratch/room-shadows/pictures/`, 21 JPGs): before/after `kami01` (spawn/counter/door High/Low/Blob/Classic), `ptkl14`, `luca04`, `znkd12`, `slik04`, `swin04`, `hiku00`.
- *Census:* 78/78 rebuilt rooms `ok`, 0 failures (`x-left --headless` batches 39+29+10); post-merge `53efc234` 7-room check PASS.
- *Cost (`kami01`, `x-left --exclusive`, 1861×1024 Vulkan, 12 s × 2, mean/p95/p99 ms):*
  - Before (`GPU during the run: others 0.5% on average, 1.0% at most (19:17:46 gnome-shell:1.0), over 15 samples; GPU busy 50% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 23% at most`): main 3.160/3.624/3.962, render 0.735/0.956/1.228, GPU 2.373/3.383/3.404, gap 3.409/3.847/4.299.
  - After (`GPU during the run: others 0.7% on average, 1.7% at most (20:08:42 gnome-shell:1.7), over 15 samples; GPU busy 36% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 23% at most`): main 3.051/3.494/3.809, render 0.637/0.826/0.873, GPU 1.787/1.802/1.807, gap 3.222/3.623/4.053 (−0.59/−1.58 ms GPU).

**Files.** `Rooms3D/{RoomProjection,RebuiltRoom,RoomShadowSelfTest,FfxuRoomFloor,RoomFloorCommon,README}`, `Look/Shadows/{ShadowRule,ShadowSettings,ShadowView,README}`, `GroundShadowView`, `AmbientOcclusionRuntime`, `StateView3D`, tests `{Rooms3D,ShadowRule,AmbientOcclusion}Tests`.

**Checks.** `unity.sh check` ok; post-merge EditMode 79/79 (`Shadow|Rooms3D|BlobShadow|GroundShadow|AmbientOcclusion`); pre-merge full EditMode 2025/2035 (10 skipped); `--selftest-rooms-3d` 10/10 PASS; `sweep 7 15 27` 3/3 PASS (exact, 9.231/6.897/6.668); `check-privacy.py` clean; review fixed (`79f23485`).

**Owner check.** Remastered devsave 52 (`kami01`): walk room/counter/door with Shadows High/Low/Off and F7 Classic—bright boots, unclipped NPC shadows, no wall/prop spray or SSAO grime; also `ptkl14`, `hiku00`, `slik04`/`swin04`.

**Left in `.scratch/`.** `room-shadows/` (11 MB), `xleft/` (4.9 MB), `sweep/` (9.1 MB); remote boxes cleaned.
