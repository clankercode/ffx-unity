land with follow-ups
reviewed head 645c76d2a

Lane code 6e4c79135 and report 214b1581a, on a merge of ffxu-dev (7940a49fd, clean, both sides kept).
Reviewer: glm-5.4. Two commits on top: 2f6b89327 (tests), 645c76d2a (fix + one docs line).

## Findings

**Sound, by reading and by the new tests.**
- Capture and release: the box takes the pointer on a press on a handle and lets it go on the release, wherever it
  is; the panel taking the capture ends the drag too. The mouse is 0, a touch is 1.. (`PointerId`, read from
  `UnityEngine.UIElementsModule.dll` with the editor's `monodis`), and both drag and end the same way.
- Esc, Save and Cancel mid-drag: all go through `Release()`, which ends the drag and lets the pointer go.
- Resize and UI scale: `GeometryChangedEvent` on the box and the layer puts the box back wholly on screen, while
  open and mid-drag, at 16:9, 21:9, 4:3 and 85% to 150%.
- Focus and typing: the press is read on the way down and the panel is told to leave the focus alone, so the field
  keeps its focus and caret; a press on the field's text or on a button is not a handle. The rule test pins that the
  drag code never moves the focus itself.
- A move allocates nothing (two rotating `Translate` objects); closed, the layer is off screen and no drag code runs.
- The lane's fail-first file is what the report says: `test-3-fail-first.xml` is 18 run, 1 passed, 17 failed. I did
  not re-run it against the old runtime.

**Fixed (645c76d2a).**
1. A cancelled pointer did not end the drag: the box read `PointerUpEvent` and `PointerCaptureOutEvent`, not
   `PointerCancelEvent`, which Unity's own `Clickable` and `ScrollView` read to end a press. Now it ends as on a
   release. I did not reproduce a stuck drag in the player; it is a missing path, closed.
2. "No pointer pressed" was `-1`. That is the panel's own `PointerId.invalidPointerId`. It worked, because the
   mouse is `0` and the panel does not dispatch an event with `-1` (`SendEvent` throws inside its pointer table on
   one, which is how I found it), so no player path reaches it. The box now names it `DragNoPointer`. A name for a
   fact the code leaned on, not a bug fix; say so if you would rather drop it.

**A theory of mine, wrong.** I first took `PointerId.mousePointerId` for `-1`, which would have meant a real mouse's
drag never ends. Wrong: the mouse is `0`, the invalid id is `-1`. Nothing in the lane is affected by it.

**Not fixed, as follow-ups.**
- No check drives a real OS mouse or a real touch. EditMode and the live self-check both send events made from a
  Unity `Event`, which carry the mouse's id but bypass the device, the window and focus. A lost window focus and a
  release outside the window are covered only by reading (`DragHeld` reads the mouse's button each frame).
- A window smaller than the box (a very small window at 150%) leaves the box at the window's corner, overflowing.
  That was so before the lane, and the clamp keeps it there.
- The cursor over the box while the pointer is captured is not verified: I cannot read pictures.

## Tests (BugReportDragTests, 21 from the lane, 26 now)

New, with a harness that sets an event's pointer id as the runtime panel does:
- `DragsOfThePanelsOwnMouseAndTouchEventsEndWithTheirRelease`: the mouse's drag and a touch's; release, lost
  capture and a cancelled pointer each end it.
- `NoPointerPressedIsNamedByTheBoxAndIsNoPointerThePanelNames`: the box's own name is no id of the panel's.
- `APressWhereThePanelPicksItDragsOnlyFromTheHandles`: what `panel.Pick` finds under a press, and that only the
  handles drag; the field takes typing after; Save and Cancel are asked for once by a click and never drag.
- `TheBoxClosedMidDragEndsTheDragAndTheNextOpenDoesNotFollowThePointer`: Esc mid-drag, resize while closed.
- `AWindowResizeOrAScaleChangeKeepsAMovedBoxOnScreenEvenMidDrag`: five window and scale changes, then mid-drag.

Before the fix (runtime at 7940a49fd, the tests as of 2f6b89327, 25 of them then): 23 passed, 2 failed
(`review-2-before.log`, `review-1-before.xml`). `a cancelled pointer ends the drag: Expected False, was True` is
real and is fixed by 645c76d2a. `Save was asked for once: But was 0` was my test's mistake (a press alone is not a
click). The no-pointer test was split out after that run, so it has no before-fix run: it reads a field that did
not exist until the fix.

Two more runs failed on my harness before it was right (`review-1-before.log`: the id field lives on each event's
own closed base type; `review-3-after.log`: `-1` cannot be dispatched, and a click on Save takes the focus from the
field, so nothing can be typed after it). Both are test mistakes, fixed in the tests.

After the fix: 91/91 on the brief's filter (`review-4-after.log`, `review-4-after.xml`): BugReportDragTests 26,
BugReportFrameTimesTests 21, BugReportTests 11, UiOrderTests 9, SelfTestRetapGuardTests 8, QuitCodesTests 7,
UiHitchesTests 3, PauseInfoTests 2, FloatSortGuardTests 2, AllocationWindowsRuleTests 1, IntroSkipHintTests 1.
`tools/unity.sh check`: `FFXU compile ok` (`review-3-check.log`), run after the runtime change.

**Live: not run.** No player was built and no box folder was made. The change is a handler for an event the
self-check does not send and a rename; the lane's four live PASS lines stand for the mouse's drag, and I did not
repeat them.

## B421's WindowDrag: share later, not in this lane

Yes, one drag helper is worth having, but the two are not the same drag yet. B409's is: handles only (a press on
the title row, the note or the padding, never the field or the buttons); the focus left where it is; the box moved
by a translate off its own layout place, clamped with no margin; the place kept as a fraction of the window's free
range for the next open; hooks for the dim's classes; a cancelled pointer; a per-frame check for a release that
never came. `WindowDrag` (mix-tracker, as read on 2026-12-16 while B421 is still moving) already has a handle
element, a threshold, a cancel handler and a `Dispose`. It stops propagation on its events, clamps with an 8 px
margin, writes the element's top and left (`ApplyTopLeft` clears a translate) and touches no focus: none of what
B409 needs beyond the bare drag.

For the follow-up: add to `WindowDrag` a keep-focus option, a zero-margin clamp, a move that leaves the layout's
own place alone, a kept place for the next open and a callback for the dim's classes; its handle is the right seam
for "handles only". Then B409's box and the mod windows can share it, and B409's 26 tests say at once if the box
changed.
