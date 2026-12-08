review graph-mouse: land
977374ea

# B147 graph-mouse review (Opus, high)

Reviewed at 894fa6fd (code fe721adc). Then two fixes, one commit each, then `ffxu-dev` merged (0706cb3c, B144
text-wrap, no conflict). All checks below were rerun on 0706cb3c.

## Checks before the fixes (894fa6fd)
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode RoomGraph`: 22/22 passed.

## What holds up (worked out from the code, not from the lane's tests)
- **Orbit sense.** `OffsetVector`: yaw 0 puts the camera south. Positive yaw moves the camera east (to the
  screen's right). Right-drag right gives `-dx*0.28`, so negative yaw: the camera goes left around the target and the
  world turns right. Drag up (dy<0) gives `+0.24*|dy|` pitch: the camera rises and looks more downward. `E` (-yaw),
  stick right (-yaw) and stick up (+pitch) agree with the mouse. Pad stick up was `-rs.y` before, now `+rs.y`: correct.
- **Pan by ray-plane hit.** `DesiredCanvasToRay` matches `WorldToCanvas`'s projection exactly (same fov/aspect/NDC).
  A hit needs `dir.y < -0.08` and `0 < t ≤ max(6·dist, 200)`, so there's no NaN and no huge jump near the horizon.
  Lowest pitch 16° with half-fov 21° puts the top edge about 5° above the horizon. There the move falls back to the
  aspect/pitch-scaled `PanGround`. Where both rays hit, it's exact. The first move past the 5 px threshold anchors
  from the press point, so nothing slips.
- **Zoom to pointer.** It works on the desired pose, so it's exact and has no drift. At a limit `nextDist ==
  DesiredDistance` returns early, so there's no jump. `ClampTarget` follows.
- **Click vs drag.** A left release under 5 px selects. Right-click never selects. A 2D right press returns false: no
  capture, no stop (no context menu exists in runtime UI Toolkit). Middle-drag in 2D pans. Release with another
  button: the first press owns the capture and the drag ends on any button's up. That's the same as before the lane,
  and harmless. Close/Tab release the capture.
- Hint line fits at 1280×720 (lane picture `.scratch/graph-mouse/room-graph-3d-spira.png`, checked).

## Findings and fixes
1. **Pan trailed the pointer (important) — fixed e4ba41f8.** `PanGroundDrag` moved only `DesiredTarget`, and the
   drawn camera eases toward it in `Tick` (λ = 11, so lag ≈ v/11). A 1000 px/s drag left the grabbed point about 90 px
   behind the pointer, and it slid into place only after the pointer stopped. That's not "stays under the pointer".
   The lane's test hid it by calling `SnapImmediate()` before checking. Now the drawn `Target` moves by the same step,
   and `ClampTarget` clamps both targets. Test `Mouse3DPanKeepsGrabbedPointUnderPointerWhileDraggingWithout
   WaitingForSmoothing`: the drawn point stays within 0.5 px at every move with no snap, and 40 long drags stay in
   bounds with no NaN.
2. **Stuck drag after a lost release (important) — fixed 977374ea.** If the button came up outside the window or
   after focus loss, no PointerUp arrived. `_dragging` stayed set, so plain mouse moves kept panning (now the default
   left-drag) until the next click. Now a move with `pressedButtons == 0` or a `PointerCaptureOutEvent` ends the drag
   (`CancelCanvasDrag`), with no click. Test `CanvasDragEndsWhenTheReleaseIsLost`.

## Checks after the fixes (0706cb3c)
- `tools/unity.sh check`: `FFXU compile ok`. `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/unity.sh test EditMode RoomGraph`: 24/24 passed (22 + 2 new; run before the merge, which touched no
  RoomGraph file).
- x-boss hidden, `--selftest-room-graph --devsave=7 --assume-focus --mute`, 0 exceptions each:
  - default: PASS (1280x720, 3D + Spira/Region/Room + Tab 2D, 329 rooms, 414 edges, 23 regions).
  - `--graph-keys`: PASS (70 → 354, zoom, Tab, card Warp, Esc x2).
  - `--graph-pad`: PASS (right-stick orbit, trigger zoom, X fit, RB current, LB, card Warp, B x2).
- `python3 -I tools/check-privacy.py`: `privacy: clean` (both commits).

## Owner check (lane text, unchanged in substance)
Open `~` › **Room graph** (3D). Left-drag pans, and the ground point stays under the pointer while you drag. Middle-
drag also pans. Right-drag orbits (drag right turns the world right, drag up tilts it more top-down). The wheel zooms
toward the pointer. A left click without moving selects a room. `Q`/`E` and the right stick orbit the same way.
Release a drag outside the window, then move back: nothing keeps panning. Press `Tab` for 2D: left/middle-drag pans,
the wheel zooms, right-drag does nothing.

## Follow-ups (not fixed)
- Near the horizon (pitch ≈ 16°, pointer on the top ~5% of the canvas) pan uses the screen-fraction fallback, so the
  grabbed point isn't pinned there exactly. Cosmetic.
- `GetGroundAxes` (current yaw) is now unused by pan; `PanGround` uses desired yaw. Harmless.
- No live mouse-drag self-test (the B137 self-test drives orbit via API); the EditMode tests cover the handlers.

Leftovers: `.scratch/graph-mouse/review/` (logs), lane's picture. Run folders cleaned on both boxes.
