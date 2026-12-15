# B408 fps-ticks: a ticks/s tab on the FPS card, and a click to swap rate ↔ time

Owner request 2026-12-15: "FPS graph enhancement: add a ticks/s (tk/s) that measures how many ticks per second the game
is doing. The user should be able to click between them like tabs. keep the design minimal. clicking the graph should
swap each from fps to frame time, and similarly for ticks."

## What is known

- The card is `Runtime/Debug/FpsHud.cs` (the `-` key; top left, 107×32 reference units, a bold number + small unit
  label, then a 240-bar plot). It is built non-pickable (`PickingMode.Ignore` everywhere) and costs ~0 B/frame: keep
  both (lane B9, B101, B349 `CardElement` keep-out).
- Display frames come from `FpsOverlay.History` (`FrameHistory`, 240 samples in ms, `FpsOver(0.5f)`).
- Game ticks: `GameHost.Instance.Game.State.SnapshotTicks` (a `long[]` of cumulative ticks; the last is newest; see
  `SelfTests/HostCostTest.cs` `LastTicks`). The game runs 30 ticks/s at ×1, ~60 at ×2, ~120 at ×4. Self-tests already
  print "ticks/s" from it (`CameraCutsceneSelfTest`). Updates are `SnapshotUpdates` / `Snapshot.Update`.
- Mouse over UI: `ClickToMoveController.IsPointerOverUi` uses `panel.Pick`; a pickable element blocks click-to-move.
  The game's mouse poll runs before UI events: see the minimap-mouse lane (`GameInput.WithholdMouseButton(0)` in a
  TrickleDown PointerDown) for keeping a click from the game.

## Do

1. **Two tabs in the header row:** `FPS` and `TK/S`, small text; the active one bright, the other dim. Clicking a tab
   switches what the card shows. Minimal: no boxes or borders, same card size (107 wide; grow the height only if
   unavoidable, and then keep `BottomRef` right).
2. **Ticks/s:** the game's ticks per second over the last ~0.5 s (same smoothing as FPS), and a 240-sample history of
   ticks per display frame (or per short window) for its plot. Colour bars against the expected rate for the current
   speed (×1 = 30) so a stall reads red.
3. **Click the plot to swap the view of the active tab:** FPS ↔ frame time (ms), ticks/s ↔ tick time (ms per tick).
   The big number and unit follow (`144 FPS` ↔ `6.9 MS`, `30 TK/S` ↔ `33.3 MS/TK`). Remember both choices for the
   session (a setting in `GameSettings` is fine if cheap).
4. Only the tabs and plot are pickable, only while the card shows; a click on them never reaches the game or
   click-to-move. Nothing changes when the card is hidden.
5. Keep it allocation-free per frame (cached strings like `TextCache`, fixed mesh size) and keep the measure probe
   (`fps-hud-measure`) working.

## Checks

- `tools/unity.sh check`
- `tools/unity.sh test EditMode "FpsHud|FrameHistory|FpsOverlay|ClickToMove|HudOverlap"` plus new tests: tick-rate
  maths (30/60/120 at ×1/×2/×4, a stall, a counter reset on load), view toggles, text cache, no per-frame alloc.
- Live picture: the lead takes them (this runner can't read images).

## Not this lane

- Changing F9's big frame-time panel (`FpsOverlay`).
