land with follow-ups
reviewed head 4871ef427

# Independent Review: B352 `sin-water`

## Findings

1. **`ffxu-dev` merge (`1d7a4fba1`)**: Lane was 46 commits behind `ffxu-dev` (including `native/ffx-unity-core/src/speed_up.rs`). Merged cleanly and rebuilt/installed `libffx_unity_core.so` before building the review player.
2. **Audit of every active-depth and `DepthOnly` reader in rebuilt 2D rooms**:
   - **SSAO & `DepthNormals`**: `PC_Renderer.asset` uses `ScreenSpaceAmbientOcclusion` `Source: 1` (`DepthNormals`) with `m_DepthPrimingMode: 0`. Undressed rebuilt rooms suppress SSAO (`AmbientOcclusionRuntime.SetRoomSuppressed`). When active (dressed rooms), URP's `DepthNormalPrepass` runs `FfxuRoomFloor`'s `DepthNormals` pass (`ZWrite On`, `ZTest LEqual`, `Offset 1, 1`), which writes both `_CameraNormalsTexture` and prepass `_CameraDepthTexture` without touching `activeDepthTexture`. Thus `DepthNormals` alone is sufficient for Remastered SSAO without `FloorDepth`/`DepthOnly` (only a manual `--ssao-source=Depth` override would miss the walk-mesh floor).
   - **Water scene depth copy & SSR (`WaterRuntime`, `Water.hlsl`)**: None of the 78 rebuilt 2D rooms contain `PhyreWaterShader` / `PhyreWaveShader` materials (all water rooms are 3D maps). In any future hybrid room, 3D map geometry still writes `activeDepthTexture` and `_CameraDepthTexture`.
   - **FXDR effects & soft particles (`EffectRenderPasses`, `PyreSmoke`, `FallingWaterRuntime`)**: Removing walk-mesh depth from `activeDepthTexture` restores Classic depth testing for `EffectRenderPasses.GeometryPass` (fixing all 12 clipped rooms) and `PyreSmoke` (`ZTest` only). `FallingWaterRuntime` runs only in 3D waterfall rooms.
   - **Firelight (`FireReplacement.LightPass`)**: Samples `activeDepthTexture` (`_FireSceneDepth`). In 2D-only rebuilt rooms it continues illuminating projected foreground layers and characters cleanly (matching flat 2D rooms rather than projecting onto invisible walk meshes).
   - **Fog**: Per-fragment analytic fog in `ClassicSurface.hlsl` (`Fog`), does not read scene depth. Unaffected.
   - **Depth of field**: `DefaultVolumeProfile.asset` has `DepthOfField` `mode = 0` (`Off`). Unaffected.
   - **See-through / fade circles (`SeeThroughFade`, `SeeThrough.hlsl`)**: Geometric world-space check active only in Third-Person camera mode (where `RebuiltRoom` is inactive because the camera leaves the scene camera). Does not read scene depth. Unaffected.
   - **Room shadows B149 (`FfxuRoomFloor`, `ShadowView`)**: `FloorShadow` (`SRPDefaultUnlit`, queue 2450, `ZWrite Off`, `ZTest LEqual`, `Offset 1, 1`, stencil bit 64) still receives real-time shadows cleanly against `activeDepthTexture` populated by characters, foreground planes, and 3D map geometry; `HasActiveFloor` / `HasShadowFloor` remain intact.
   - **Outlines (`BattleTargetOutline`, `TalkHoverOutline`)**: `BattleTargetOutline` is battle-only; `TalkHoverOutline` renders to a depthless mask (`DepthBits.None`). Unaffected.
   - **Click-to-move picking B70 (`ClickToMoveController`, `WalkMeshNav`, `WalkMarker`)**: Picking is CPU ray-triangle intersection against `WalkMesh`, not GPU depth readback. `FfxuWalkMarker.shader` (`ZTest LEqual`, `Offset -2, -2`) tests against characters and foreground planes cleanly without z-fighting a walk-mesh floor.
   - **Footstep effects (`SandFootsteps`, `Footprints`, `FfxuFootprint.shader`)**: `Footprints` samples `activeDepthTexture` (`_FfxuSceneDepth`) and would not land on a 2D-only rebuilt floor without floor depth; currently `FootSurfaces.Sand` (`GroundEffect == 2`) is only observed on 3D sand maps (e.g. `bsil00`). Noted as a low-priority follow-up if any 2D-only rebuilt room ever triggers sand prints.
   - **Underwater (`UnderwaterRuntime`)**: Dry 2D rooms (`ptkl08`/`ptkl14` etc.) remain dry; wet rooms are 3D/battle maps. Unaffected.
3. **Character & prop sorting on rebuilt floors**: Verified live across `sins00`, `mtgz03`, `znkd12`, `luca04`, and `kami01` (walking near camera around counter, foreground bottles, and open doorway) in both Classic and Remastered, Shadows Off / Low / High, and SSAO on / off. Because opaque characters/props write `activeDepthTexture` at queue 2000, projected layers at `2010+`, and `FfxuRoomFloor` (`FloorShadow`) draws at queue 2450 with `ZWrite Off`, `ZTest LEqual`, `Offset 1, 1`, boots and hems never clip through the floor and the floor never draws over feet.
4. **`GroundShadowFloor` review & bug found (fixed in `4871ef427`)**:
   - **Found**: `GroundShadowFloor` only tested character stencil bit 7 (`Ref 0, ReadMask 128, Comp Equal`) with no stencil deduplication. Because `RoomGeometry.Floor` emits core triangles followed by two overlapping mitered boundary skirt rings, overlapping skirts multiplied the ground shadow 2–3× at concave corners/doorways/island gaps. In addition, hybrid 3D+2D rebuilt rooms (`luca04`, `mtgz03`, `lchb10`, `slik04`, where `ProjectionTargets` enables both `drawBoxes` and `drawFloorMesh`) could double-blob wherever the coarse walk mesh sat slightly above 3D map geometry (beating `Offset 1, 1`). `FragFloor` also ran `ndc` division, `smoothstep`, and `normalize` across the entire room floor per caster before clipping to `_GSWorldToBox`, and `RecordRenderGraph` dropped `drawFloorMesh` in the rare no-`cameraDepthTexture` hybrid fallback.
   - **Stencil audit**: `activeDepthTexture` uses bit 7 (`128`: `ClassicCharacter`/`ClassicCloth` set, `ClassicMap` clears) and bit 6 (`64`: `FfxuRoomFloor.FloorShadow`, mutually exclusive with `GroundShadowView`). Bits 0–5 (`1..63`) are unused (`MaxCasters = 24 <= 63`). `FfxuSmaa` uses its own private stencil texture.
   - **Fixed (`4871ef427`)**: Added per-caster stencil deduplication in bits 0–5 (`Ref [_GSStencilRef]` `1..24`, `ReadMask 191`, `WriteMask 63`, `Comp Greater`, `Pass Replace`) on `GroundShadowFloor` and a new `GroundShadowHybridBox` pass (pass 3, used only in hybrid 3D+2D rooms; pure 3D rooms keep pass 0 with `AccessFlags.Read` unchanged). Character bit 128 stays strictly rejected (`ref <= 24 < 128 <= (stencil & 191)`), `FloorShadow` bit 64 is masked out and preserved, overlapping skirts and hybrid box+floor overlaps shade at most once per caster, and `VertFloor` pre-transforms box-local `positionDS` so `FragFloor` clips outside the caster box on line 1.
5. **Census audit (78 rooms & the 5 "animation noise" rooms)**:
   - The `rebuilt vs flat` metric accurately isolates walk-mesh depth clipping (all 12 clipped rooms drop cleanly to noise with 0 regressions; caveat: default census covers Scene 0 per room, though the shader rule is global across all scenes).
   - Live inspection of `diff8.png` for the 5 rooms the report called "animation noise" (`azit06`, `guad03`, `bsvr06`, `mcyt04`, `bsyt04`) plus `azit07`'s residual `0.11` shows they are **not** generic particle/candle animation noise: `azit06`, `guad03`, `bsvr06`, `bsyt04`, and `azit07` are pre-existing rebuilt-vs-flat `FireReplacement.LightPass` differences on foreground painted layers (crates, brazier, table, arch pillar, hull), and `mcyt04` (`0.0934`, identical `share8 = 0.00340–0.00342`) is a static foreground-layer sort difference on the central crystal pedestal petals. None are caused or regressed by B352.
   - Minor doc drift: `Rooms3D/README.md`, `FfxuRoomFloor.shader`, and `WaterRulesTests.cs` still cite `guad03`, `bsvr06`, `azit06`, `mcyt04` instead of the 12 actual fixed rooms (`sins00`, `mtgz03`, `znkd12`, `znkd13`, `bvyt01–04`, `azit00/05/07`, `djyt05`).
6. **`sins00` reflectivity vs Classic (F7)**: Inspected both Scene 0 (save sphere, true Classic via `LiveLook.Set(true)` vs Remastered Shadows High & Off) and Scene 1 (overhead, walked to `(139.4, -85.3)`). Nothing in `sins00` is shinier or more reflective than Classic; the owner's "too reflective" report was entirely the walk-mesh cutout exposing bright sky and Airship hull through the clipped FXDR water/clouds.

## Fixes

- `1d7a4fba1`: `Merge branch 'ffxu-dev' into lane/sin-water`
- `4871ef427`: `lane(sin-water): deduplicate GroundShadowFloor and hybrid blobs in stencil`
  - **Fail-first test** (`.scratch/unity-EditMode.xymU9rQJ.xml`): `tools/unity.sh test EditMode "GroundShadowRuleTests"` -> 12 total, 11 passed, **1 failed** (`GroundShadowFloorAndHybridPassesDeduplicateOverlapsWithoutTouchingFloorShadowOrCharacterBits`).
  - **Pass after**: added `GroundShadowRule.CasterStencilRef` / `StencilPasses` + shader pass/stencil checks in `GroundShadowRuleTests.cs`; all pass.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "Water|FallingWater|Underwater|Rooms3D|GroundShadow|Ssao"` (`.scratch/unity-EditMode.uck6o46T.xml`): **188/188 passed** (0 failed, 0 skipped).
- `tools/unity.sh build linux64 --full`: `FFXU build linux64: Succeeded (0 errors)`.
- Live hidden GPU runs (`x-boss`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-review`, developer saves only, synced from `4871ef427`, all exit 0 with 0 errors):
  - `sins00` Scene 0, `mtgz03`, `znkd12`, `luca04` (`--devsave=108` & `--devsave=52`, `--selftest-room-shadows`, Logs `20261215-022223-796865.log` & `20261215-022739-939040.log`): verified Classic vs Remastered Shadows High/Low/Off + SSAO on/off, single clean blobs on hybrid 3D+2D `luca04` (16 actors) and `mtgz03` (stills in `.scratch/sin-water/review/`).
  - `sins00` Scene 1 overhead (`--devsave=108 --selftest-rooms-3d --rooms-3d-maps=322 --rooms-3d-walk=139.4,-85.3 --rooms-3d-look=322 --rooms-3d-pictures`, `20261215-022309-823351.log`): smooth clouds and dark water matching flat/Classic.
  - `mtgz03` & `znkd12` (`--devsave=108 --selftest-rooms-3d --rooms-3d-maps=309,370 --rooms-3d-look=309,370 --rooms-3d-pictures`, `20261215-023010-1009012.log`): Fayth ice glow and Zanarkand water splashes intact in both Shadows Off and High.
  - `kami01` walk near camera (`--devsave=52 --selftest-room-shadows --room-shadow-walk-kami01`, `20261215-022224-797584.log`, 9 actors): clean character/prop sorting and single deduplicated blobs around counter and doorway under Shadows Off/Low/High, SSAO on/off, and Classic.
  - 5-room census check + `azit07` (`--devsave=108 --hide-actors --selftest-rooms-3d --rooms-3d-maps=286,173,144,179,147,275 --rooms-3d-pictures`, `20261215-022336-835163.log`): inspected all 6 `diff8.png` files.
- Exact sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-review tools/xleft.sh --host x-left sweep 7 15 27`): **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff `6.895 / 9.184` (`7: 9.184`, `15: 6.895`, `27: 6.681`).
- Box cleanup: `tools/xleft.sh --host x-left clean --all` (removed 295M) and `tools/xleft.sh --host x-boss clean --all` (removed 798M).
- Privacy: `python3 -I tools/check-privacy.py` -> `privacy: clean`.

## Follow-ups

- Update the room list in `Runtime/Rooms3D/README.md`, `FfxuRoomFloor.shader`, and `WaterRulesTests.cs` to name the 12 actual fixed rooms (dropping `guad03`/`bsvr06`/`azit06`/`mcyt04`) and refresh stale floor-depth comments in `RebuiltRoom.cs` and `AmbientOcclusionRuntime.cs`.
- If any 2D-only rebuilt room is ever found to trigger `SandFootsteps`, give `Footprints` a direct walk-mesh floor pass analogous to `GroundShadowFloor`.
- Track `mcyt04`'s static foreground crystal-pedestal layer diff (`mean 0.0934`) and foreground-layer `FireReplacement.LightPass` rebuilt-vs-flat differences separately under `Rooms3D`.

## Owner check

In Sin - Near Airship (`sins00`, both the low save-sphere camera and the overhead camera after walking forward onto Sin's back), toggle Remastered and Classic (F7) and try Shadows High and Shadows Off: confirm the water and rolling clouds match Classic with no polygonal cutouts or bright sky/Airship mirror patch, and confirm character shadows stay clean and single-strength under feet in rebuilt rooms (including `kami01` and `luca04`) with no double blobs or feet clipping through the floor.
