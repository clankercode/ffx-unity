# Rooms3D: the painted 2D rooms rebuilt in 3D (lane R13)

A painted room (layers over a walk mesh, one fixed camera per 2D scene; census in `docs/rooms-3d-census.md`) is rebuilt
at run time for the Remastered look, from the layers `MapLayers` already loaded and the map's game data
(`FfxGame.ClassicMapGameData`). Nothing of it is stored: it is made on the player's machine each visit. Ported from
gd-ffx's R7b (`RebuiltRoom.cs`, MIT OR Apache-2.0).

## How it works

- **Planes.** Each layer mesh vertex (PS2 pixel x, y; depth 10 z, capped at the far plane) is unprojected from its
  2D scene's camera (`RoomProjector`: the 16:9 window's squeeze and the map's pan included), so each plane covers
  exactly the pixels the flat layer pass draws. UVs are projective (`u d, v d` and `d`, divided per pixel), so the
  picture is exact from the scene camera even where a layer's UVs are not affine. Shader: `ClassicProjectedLayer`
  with an empty `_LayerRect`; queues 2010+i (opaque, far first), so URP's depth copy sees solid planes. Lane B149:
  `MASK_DEPTH` / additive glow planes (`_ZWrite == 0`) disable `DepthOnly` and `DepthNormals`; undressed flat planes
  disable `DepthNormals` and never receive shadows (`_ShadowReceive = 0`), and URP's `DepthNormals` SSAO is suppressed
  while an undressed painted room draws (`AmbientOcclusionRuntime.SetRoomSuppressed`) so discrete depth cards never
  generate fake grime/halos over the painting while `CopyDepth` still feeds real floor depth to Remastered water.
- **Floor.** The walk page of the scene (walkable triangles plus a two-ring mitered boundary skirt: 3.5 u inner collar
  at alpha 1 → 0.85 to cover character collision inset and NPC island gaps, and a 3.5–9 u outer fade ring to alpha 0 so
  shadows never shear off at a razor edge, lane B149), drawn with `FfxuRoomFloor` (queue 2450) inside the painting's
  bounds (`_FfxuRoomPainting`): `FloorShadow` multiplies the real-time shadow into the painting with stencil
  deduplication (never double-darkening overlapping skirts) and `Offset 1, 1` (`_FloorPull = 0`, so characters' boots,
  foreground occluders, and coplanar 3D map floors win depth). Lane B352 removed the `FloorDepth` (`UniversalForward`)
  and `DepthOnly` depth-writing passes from `FfxuRoomFloor`: writing the invisible walk mesh into `activeDepthTexture`
  depth-clipped 3D FXDR floor/water/cloud/caustic effects at or below y 0 to the walk-mesh polygon (`sins00`, `mtgz03`,
  `znkd12`, `znkd13`, `bvyt03`, `bvyt04`, `guad03`, `bsvr06`, `azit00/05/06/07`, `mcyt04`). Soft ground shadows when
  Shadows are Off or falling back (`GroundShadowView`) now project directly onto the active walk-mesh floor via
  `FfxuGroundShadow`'s `GroundShadowFloor` pass (`ZTest LEqual`, `Offset 1, 1`, character stencil bit 128 rejected)
  without writing walk-mesh depth into `activeDepthTexture`.
- **When it draws.** Only in Remastered, once built, while the game's live camera is the scene camera
  (0.05 units, 0.02°, 0.02° of field of view). Otherwise the flat layers draw as before. While it draws, the
  flat renderers move to Unity layer 28 (`RebuiltRoom.FlatLayer`), which the camera culls; B51's side fill still
  captures them. `StateView3D.LayersOnly` turns false, so shadows, SSAO, water and horizon fill treat the room
  as 3D.
- **Classic.** A Classic-only run (`LiveLook.ClassicOnly`, the sweep) never makes a rebuild. `--no-rooms-3d` keeps
  every painted room flat.
- **Cost.** The game data parse off the main thread; planes, then each scene's floor, are built at most 1 ms a
  frame (`RebuiltRoom.BuildBudgetMs`; one plane or floor can overrun it), never on the frame the data arrive.
  Measured (`docs/rooms-3d-results.md`): kami01 +0.45 ms main, +0.42 ms GPU, render flat.
- **Following the game.** Scene changes pick the scene's floor (the planes follow `MapLayers`' shown layers
  through `Follow`, which also syncs animated textures and cut-outs).

## Dressing hook

`RoomDressing.Register(room, scene, layer, mesh, owner)` gives a layer its own mesh (world space). The rebuild
draws it in place of the plane, with the layer's picture projected onto it from the scene camera
(`_LayerRect`, shadows received). `Clear(owner)` takes a content pack's meshes back. It is C# only for now: mod
API 4 is taken by the kernel-text editor lane, and a Lua call needs a mesh file format read from the mod's folder
(planned: `ffxu.rooms.dress(room, scene, layer, "mesh.obj")`, cleared on reload, as `ffxu.data.override_file`).

## Checks

- EditMode: `Rooms3DTests` (reader, projector, planes on the flat pixels at five aspects, projective UVs, fit,
  floor, camera match, scenes/layers/look, dressing).
- Player: `--selftest-rooms-3d --rooms-3d-maps=263,152,... [--rooms-3d-pictures] [--rooms-3d-look=263]
  [--rooms-3d-cost=S --rooms-3d-cost-map=263] [--hide-actors]`: rebuilt vs flat in one held frame per room
  (`RebuiltRoom.ForceFlat`), `rooms.tsv` with the difference, build and load timings. Results:
  `docs/rooms-3d-results.md`.
- Room shadows (lane B149): `--selftest-room-shadows [--room-shadow-walk-kami01] [--room-shadow-rooms=...]
  [--room-shadow-census=all] [--room-shadow-cost=S]`: verifies the shadow rule across all 78 rebuilt rooms.
