ready 124de0d9

# R13 rooms-3d: report

**What.** Painted 2D rooms are rebuilt in 3D at run time in Remastered (`Runtime/Rooms3D/`, ported from gd-ffx R7b):
- each layer becomes a plane unprojected from its scene camera, with projective UVs;
- the walk mesh becomes a depth floor that takes real-time shadows.

The rebuild draws only while the game's camera is the scene camera; otherwise, and in Classic or with
`--no-rooms-3d`, the flat pass draws as before. Nothing from the game is stored.

**Census.** 78 levels / 806 layers are rebuildable (`docs/rooms-3d-census.md`). 27 overlay levels have no scene
camera and stay flat.

**Rebuilt vs flat** (`--selftest-rooms-3d`, 78/78 drawn; `docs/rooms-3d-results.md`):
- Mean difference per room: median 0.0014/255, worst 1.76 (`znkd12`).
- The six rooms over 0.25 differ because water, reflections and glow now read real depth.
- With characters shown, their shadows now fall on the floor (`kami01` 0.72).

**Look.** Shadows High plus SSAO on five rooms: `contact-look.jpg`, `contact-plain.jpg`.

**Cost** (x-left `--exclusive`, `kami01`):
- Main thread +0.45 ms mean (p99 3.37 → 3.82).
- GPU +0.42 ms mean (p99 1.92 → 2.95).
- Render thread unchanged.
- Build median 0.55 ms; floors now fit inside the 1 ms step (cfa2dde2).
- No hitch on load: longest load frame rebuilt vs off was 27-43 vs 16-61 ms.

**Depth (step 4).** Free translation radius median 0.21 units (p10 0.07, p90 0.66); rotation is exact. Anchoring
layers on the walk mesh helps 7 scenes and hurts 16. Proposed free camera: rotation and zoom plus about 0.2 units of
sway. Walking the camera needs inpainted or authored layers.

**Lua.** Nothing exposed to Lua yet. The dressing hook
(`RoomDressing.Register(room, scene, layer, mesh, owner)`) stays C# for two reasons:
- mod API 4 is taken by the unlanded kernel-text-editor lane;
- a Lua call needs a mesh file format read from the mod's folder.

Planned: `ffxu.rooms.dress(room, scene, layer, "mesh.obj")`, cleared on reload.

**Checks.**
- EditMode `Rooms3DTests` 10/10 after the merge; full suite 1984/1976/0/8 for the shared shader.
- Sweep `7 15 27`: 3/3 exact.
- Devsave 52 (`kami01`) walks and talks.
- Devsave 14 (`ptkl14`) fails click-move stage 1 (`ControlLost`), also with `--no-rooms-3d`: this failure predates
  the lane.
- The ffxu-dev merge is clean; both boxes are cleaned.

**Follow-ups.**
- Lua dressing once API 5 opens.
- The first room of a run pays the shader load (5.7 ms step); prewarm the shader.
- The `ptkl14` click-move failure.
