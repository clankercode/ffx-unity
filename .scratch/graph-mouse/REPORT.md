ready 43b62aa9

# B147 graph-mouse

**Bindings & directions** (map-viewer "grab the world" convention):
- **3D mouse**: left-drag and middle-drag pan on the ground plane (`y = DesiredTarget.y`) via ray-plane intersection (`PanGroundDrag`, with aspect/pitch-corrected `PanGround` fallback near the horizon) so the grabbed ground point stays pinned under the pointer; right-drag orbits (`OrbitBy(-dx * 0.28, -dy * 0.24)`); scroll wheel zooms toward the pointer (`ZoomTowardCanvasPos`), keeping the ground point under the cursor pinned; left-click without drag selects the room under the pointer.
- **3D orbit sense**: dragging right (+X) turns the world right under the pointer (camera orbits left, negative yaw); dragging up (-Y canvas) tilts the far side away (camera rises and looks more downward, positive pitch). Keyboard `Q`/`E` (`ApplyKeyboardOrbit3D`) and gamepad right stick (`ApplyRightStickOrbit3D`) match the same sense (`E` / stick right => negative yaw; stick up => positive pitch).
- **2D mouse**: left-drag and middle-drag pan, wheel zooms around pointer, left-click selects; right-drag is ignored harmlessly.
- **Hint line**: 3D keyboard hint now reads `L-drag: pan    R-drag/Q/E: orbit    Wheel/PgUp/PgDn: zoom` (verified in live 1280×720 capture).

**Files changed.**
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/RoomGraph/RoomGraphLayout3D.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/RoomGraph/RoomGraphView.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/RoomGraph/RoomGraphNavigation.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/RoomGraph/README.md`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/RoomGraphTests.cs`
- `docs/dev-tools.md`

**Checks run.**
- `tools/unity.sh check` — `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode RoomGraph` — 22/22 passed (0 failed), including `Mouse3DLeftDragPansGroundRightDragOrbitsWheelZoomsTowardPointerAndClickSelects` and `KeyboardAndPadOrbitMatchMouseGrabWorldConventionAnd2DRightDragIsHarmless`.
- `tools/unity.sh build linux64` — `Succeeded (0 errors)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/graph-mouse tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 -- --selftest-room-graph --devsave=7 --assume-focus --mute`:
  - default (with shots): PASS (329 rooms, 414 edges, 23 regions, 3D/2D Tab switch, 0 exceptions).
  - `--graph-keys`: PASS (3D arrows, zoom, updated hint string verified, card/Warp, Esc x2, 0 exceptions).
  - `--graph-pad`: PASS (3D pad selection, right-stick orbit, trigger zoom, Fit/Current/LB toggle, card/Warp, B x2, 0 exceptions).
- `python3 -I tools/check-privacy.py` — `privacy: clean`.
- Merged `ffxu-dev` (`43b62aa9`, disjoint).

**Suggested OWNER-CHECKS text.**
- Open `~` › **Room graph** (3D): left-drag pans with the ground point staying under the pointer; middle-drag also pans; right-drag orbits (drag right turns the world right, drag up tilts more top-down); wheel zooms toward the pointer; left-click without moving selects a room. `Q`/`E` and right stick orbit in the same direction. Press `Tab` for 2D: left-drag pans, wheel zooms, right-drag does nothing.

**Lua.** Stayed in C#: low-level UI Toolkit pointer capture and 3D ray-plane orbit camera math in the dev-only room graph.

**Leftovers.** `.scratch/graph-mouse/room-graph-3d-spira.png` (1280×720 3D hint-strip verification picture, untracked) and `PROMPT.md`. Temporary Unity/xleft logs removed; `xleft.sh clean --all` run on both `x-boss` and `x-left`.
