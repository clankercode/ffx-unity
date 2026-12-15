# B409 report-drag: drag the bug report box to see what the screenshot shows

Owner request 2026-12-15 (in chat): "allow the bug report window to be draggable so i can move it around and see
what's underneath that will be in the screenshot."

## What is known

- The box is built in `Runtime/Debug/BugReports.cs` (`Build(VisualElement? root)`, `Show()`): a full-screen layer
  `pc-report-layer` (dimmed, `rgba(6, 21, 28, 0.55)`, picking Position while shown) holding the panel `pc-report`
  (title, note, multiline field, help line + Save/Cancel). Styles in `Runtime/UI/Resources/pc-menu.uss` (`.pc-report*`).
- The screenshot is taken before the box is drawn (lane B140, `Capture(true)`), so the box and the dim are never in
  it; what the player wants is to see the game under the box.
- Lane B135: only the text field may take the focus while the box is up; Save/Cancel are `focusable = false`.
  Keep that. Lane B123/B183: the layer is a front layer (`UiOrder.AddFront` / `Forward`).
- `BuildForTest(root)` builds the box on a test root for EditMode checks (lane B387, `BugReportTests.cs`).

## Do

1. **Drag:** press on the box's title row (and the note / empty panel area, not the field, Save or Cancel) and drag
   to move the box; it follows the pointer 1:1 (UI scale and SafeArea respected) and stays fully on screen (clamp
   on every move and on window resize). Use pointer capture; a lost capture or a release outside ends the drag. A
   short click without movement does nothing (the field keeps the focus and the caret). Show a move cursor or a
   small grip on the title row so the drag is discoverable.
2. **See underneath:** while dragging, the dim fades to clear (about 0.15 s) so the game shows as it will be in the
   screenshot; once the box has been moved it stays at a light dim (at most 0.2 alpha) until the box closes. The
   field keeps its text and focus throughout; typing works right after a drag.
3. The position is kept while the game runs (next open starts where the box was left, clamped); a new run starts
   at the old centred place.
4. No press on the box or layer reaches the game or click-to-move (it doesn't today; keep it so during a drag).
5. 0 B/frame while idle and while dragging (no per-move allocations: reuse style values); no work while the box is
   closed.
6. Tests that fail first: drag moves the box by the pointer delta (in panel units); clamp at all four edges and
   after a smaller window; a still click doesn't move it; dim alpha while dragging/after; field still focused and
   its text unchanged after a drag; position kept for the next open; allocation check.

## Checks

- `tools/unity.sh check`
- `tools/unity.sh test EditMode "BugReport|UiHitches|UiOrder|BoxHold|PauseInfo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
- Live, developer saves only: extend the bug-report self-test (`Runtime/SelfTests/BugReportOverlaysTest.cs` or the
  `--selftest` in `BugReports.cs`) with a drag step that moves the box by a known offset and saves a still before
  and after the drag (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/report-drag`), at 16:9 and 21:9 and UI scale 100% and
  150%. Report the box rectangles from the log; the lead looks at the stills.

## Not this lane

- Resizing the box, or hiding it with a key (a later idea if the owner wants it).
