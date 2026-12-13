# B280 ui-scale-2 review (1afc4bbed, 82d23e382)

Verdict: range math, ScaledBox and tests are sound. One brief requirement fails on the lane's own measurement.

## High

1. **A live drag hitches and allocates on each stop.** xleft log 20261213-230735, `drag_each_frame`: work p95 92 ms,
   max 106 ms; heap +36.7 MB in 241 frames. The brief asks for no hitch and no allocation. Each stop also redraws the
   Esc menu's map still at a new size (MapView.cs:711, "still kept at WxH" once per stop). Fix: hold the still while
   `Dragging` and redraw on release, then find the remaining relayout cost (the uncommitted `ProbeDrag` is the right
   aid). If it can't be fixed, the owner has to accept it.

## Medium

2. **The bench drag isn't one stop per frame** (PcMenuBench.cs:376-383). It moves 1/120 of the track per frame, and
   1080p has about 40 stops, so about two thirds of the frames change nothing and the mean is diluted. Step
   `InterfaceScale.Step` once per frame, or report stop frames separately.
3. **`drag_hold` includes the jump back** (386-388). `Dragged(_dragFrom)` (162% to 100%) and `BeginWindow` run in the
   same frame, and the still redraw follows. That gives the 87.8 ms max and 24 KB. Settle a few frames first.
4. **The bench overwrites the user's saved setting.** Each stop goes through OptionsPanel's write, which calls
   `Persist`. The save guard is editor-only. The drag ends on a snapped value, so an old 115% saves as 120%, and a
   stored 10% saves as 27% on 1080p. `ui.SetScale(_restoreScale)` doesn't undo it. Restore `UiScale` or suppress the
   save.
5. **The pointer path is untested.** `TheTrackIsReadInScreenPixels...` only checks one division. The drag test calls
   `Dragged` directly. Making OnMove use `e.position` (the swing bug) would pass every test, and capture and the Tick
   release are untested too. The brief's "layout at the smallest size, no overlap" test is missing; only the box math
   is tested.

## Low

6. Release only checks the mouse button (OptionsPanel.cs:1628), so a touch or pen drag ends after one frame.
7. The mapping is frozen at press, so after the first stop the knob drifts away from the pointer. It is stable but
   looks detached. The drag container also includes the dragger's width, so the mapping is off by half a knob.
8. Possible one-frame mismatch per stop: `SetScale` runs in the event, and `FitShell` runs in `TickOpen`, which may
   already have run that frame. Not verified.
9. The loading screen now scales its text, but its boxes are in window percent with `overflow: hidden`. At 162% the
   list can clip, and there are no pictures of it. Its fixed 1280×720 reference differs from `Ui`'s in portrait
   (this predates the lane).
10. Docs: `Reset()` says "or R on the row", but confirm resets, not R. Two `<summary>` blocks stack on
    `PressForTest` (PcMenuScaleRow.cs:137-139).
11. About 60 added lines are over 120 characters (PauseView.cs:923-930, OptionsPanel.cs, InterfaceScale.cs,
    tests, bench).
12. Owner check: Enter or South on the row now resets to 100%, so one stray press loses the user's size.

## Checked and fine

- **Range.** Floor and top match the brief at 720p, 1080p, 3440, 4K and 9:16. The 0×0 window, NaN, ±Inf and Parse
  edge cases are safe. Clamping to 5-162% keeps the user's choice. Snap and Step are right at the 20, 50, 100 and top
  boundaries.
- **100% layout.** Unchanged for the Esc shell and compact box, the corner boxes, the status line (30/30) and the
  dialogue cap (68%).
- **Still boxes.** No style writes, no allocation. The page switch refits in `Present`.
- **Coverage.** No other box sized in window percent was missed: Triangle, items and shop are capped in px.
- **Refresh.** The loading screen and Skip buttons refresh each frame. A resize while open refreshes the row.
- **Code.** IL2CPP-safe. Zero allocation within a stop.
