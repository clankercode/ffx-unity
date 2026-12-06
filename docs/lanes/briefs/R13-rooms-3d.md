# Lane R13 `rooms-3d`: the painted 2D rooms rebuilt in 3D, every one

REQUIREMENTS: "Any non-3d environments converted to 3d", and "FFX's level geometry is quite old now, and many
locations/rooms are not fully 3d and should be converted". The design calls this R10 (section 7.4, "2D rooms in
3D"): 146 maps are painted layers over a walk mesh with a fixed camera; each gets a 3D rebuild made on the player's
machine from the player's files, and the rooms that matter most get authored dressing on top later. Nothing has
been done for it yet. Today a 2D room is drawn as flat layers (`Runtime/MapLayers.cs`), gets no character shadows
(BACKLOG, R7 follow-ups: "2D prerendered rooms with no 3D floor depth get no shadow"), and Third and First person
fall back to the game's camera there (`Runtime/Cameras/CameraModes.cs`, the "2D room" suspend).

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Frame time is work, not the gap", "Test only what you touched" and "Lua first, grow the API".
- `REQUIREMENTS.md`, and the design `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, sections 7.4 and 7.5
  (what ships and what is made on the player's machine: a rebuild is derived from the game's files, so it is made
  at run time or import on the player's machine and never committed).
- gd-ffx's R7b (read-only, `upstream/gd-ffx/`, MIT OR Apache-2.0, fine to port): `docs/remake.md` "Rebuilt 2D
  rooms (R7b)", `docs/remaster-editor.md` "2D rooms rebuilt in 3D", `docs/remaster-plan.md` "R7b in detail",
  `godot/src/Remaster/RebuiltRoom.cs` and `RoomProxy.cs`, and `ClassicMaterials.ProjectedLayerShader`. Each layer
  becomes a plane over its pixel rectangle, its picture projected from its 2D scene's fixed camera, so from the
  game's camera the room is pixel for pixel the classic one; the floor is the walk mesh's walkable triangles with
  the farthest layer projected; the proxies follow the 2D scene and the layers the game shows.
- FFXU: `Runtime/MapLayers.cs` (today's layer pass, 2D scene changes and shown layers),
  `Shaders/Resources/ClassicProjectedLayer.shader` (already here), `Runtime/RoomSideFill.cs` and lane B51
  `room-aspect` (painted rooms at any window shape), `Runtime/Look/Shadows/README.md` (what receives shadows),
  the SSAO depth-normals pass (lane B124), and `Runtime/Cameras/CameraModes.cs`.

Write in English. One commit per step (or more).

## What to do

1. **Census.** List all 2D-layer maps (expect about 146): 2D scenes, layers, layer depths, the walk mesh's size and
   bounds, the fixed camera, and which ones change 2D scene or show/hide layers while played. Save it as a table in
   `docs/` (no pictures of the game in the repository).
2. **The rebuild at run time.** Port R7b into FFXU for the Remastered look: when a 2D room loads, build its planes
   and floor from the layers `MapLayers` already loaded and the map's game data, and draw that instead of the flat
   layers. Classic keeps today's layer pass exactly (the sweep stays exact). From the game's camera the rebuilt room
   must match today's Remastered picture (measure it: mean and max difference per room over the census, and say
   where and why any room differs); characters go behind nearer layers as they do now; 2D scene changes and shown
   layers follow the game. Keep B51's window-shape handling and the side fill working.
3. **What the rebuild gives the look.** The floor receives character shadows (the R7 follow-up), SSAO and the
   lighting see real depth, and water/underwater looks that read depth stay right. Show it in pictures on a few
   rooms (`kami01`, `ptkl14`, `slik04`, and two the census picks as hard: many layers, scene changes).
4. **Depth beyond flat planes, measured.** Today's planes sit at one depth per layer. Try placing each layer by the
   walk mesh where it touches the floor (and slanting floor-like layers along it), so a small camera move from the
   fixed camera stays believable. Measure how far the camera can move before holes or stretching show, per room, and
   propose a "free camera range" each room can declare (design 7.4). Turning Third/First person on inside that range
   is the next lane unless it fits here.
5. **Dressing hook.** The seam for authored dressing (design 7.5): content registered by the map's id can give a
   layer its own mesh (the layer's picture projected onto it, as gd-ffx's `ffx_layer` metadata does). Expose it to
   Lua content packs if the mod API can carry it within the sandbox rules; grow the API only as far as this needs.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` (plane placement, projection UVs, scene and
  layer changes, the census reader). If you change shared shaders or `MapLayers`, run the full EditMode suite once.
- On the boxes (`tools/xleft.sh`, x-left for pictures): the census rooms from the game's camera, rebuilt vs today
  (difference numbers per room, a contact sheet in `.scratch/rooms-3d/`); the developer saves that start in 2D
  rooms walk and talk as before; the sweep `tools/xleft.sh sweep 7 15 27` stays exact (Classic untouched).
- Cost on x-left `--exclusive`: main-thread work, render thread and GPU (mean, p95, p99) in a 2D room before and
  after, and the room-load time (the rebuild must not add a hitch: spread or move work off the load frame).

## When done

Write `.scratch/rooms-3d/REPORT.md` in the worktree, first line `ready <sha>`: the census, how the rebuild works,
the difference numbers, shadows/SSAO pictures, the depth experiment and the proposed free-camera ranges, the
dressing hook, the cost, and the next lanes. Commit it with `git add -f` as the last commit, clean your run
folders on both boxes, and stop.
