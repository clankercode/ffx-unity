# B147 graph-mouse: room graph mouse controls like a map viewer (small task)

Owner change (2026-12-08 17:5x): "room graph: make left mouse pan, scroll zoom, right mouse move orbital camera, and
often the camera rotation movements for the mouse (currently) feel backwards." In `docs/lanes/BACKLOG.md`.

## What is known

- `Debug/RoomGraph/RoomGraphView.cs`: `OnCanvasPointerDown` (about line 2150) sets `_dragPan3D = _is3D && (button 1
  or 2 or Shift)`, so in 3D plain left-drag orbits and right/middle-drag pans; `OnCanvasPointerMove` (about line
  2180) calls `_orbit.OrbitBy(stepDelta.x * 0.28f, stepDelta.y * 0.24f)` or `_orbit.PanGround(...)`. In 2D left-drag
  pans. `OnCanvasPointerUp` selects a room on a left click without movement (keep that).
- `OnCanvasWheel` (about line 2148) zooms (keep scroll = zoom; check it zooms toward the pointer, not the centre, if
  that's cheap and feels right).
- `RoomGraphOrbitCamera` is in `RoomGraphLayout3D.cs` (about line 388): yaw 0 = camera south looking north, pitch
  16-82°.
- Keyboard and pad orbit (`KeyOrbitSpeedDeg`, `RightStickOrbitSpeedDeg`, lane B72 `graph-keys`) should agree with the
  mouse's direction after the change.

## Do

1. **Bindings, in 3D:** left-drag pans on the ground plane, right-drag orbits, wheel zooms; middle-drag pans too.
   A left click without a drag still selects a room. 2D keeps left-drag pan and wheel zoom; right-drag in 2D does
   nothing harmful.
2. **Directions:** make the orbit feel like grabbing the world: drag right turns the world right under the pointer
   (the camera goes left around the target), drag up tilts the far side away (the camera looks more downward), the
   way Google Earth / Blender's turntable / most map viewers do. Pan: the ground point under the pointer stays under
   it while dragging. Make keyboard/pad orbit match the same sense. Write the convention in the code comment and in
   the graph's hint line.
3. **Prove it:** an EditMode test of the drag-to-camera mapping (left drag moves the target the right way, right drag
   changes yaw/pitch with the right signs, click without drag selects); `--selftest-room-graph` (or the B137
   self-test) still PASS on x-boss hidden; `tools/unity.sh check`, `tools/unity.sh test EditMode RoomGraph`. Update
   owner check text in your report (the lead updates OWNER-CHECKS).

## When done

`.scratch/graph-mouse/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the new bindings and directions,
files changed, tests run.
