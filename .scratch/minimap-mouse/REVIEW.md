land with follow-ups
reviewed head c3ab5eba3

# Review and fix: minimap-mouse (glm54, medium), 2026-12-15

Lane `minimap-mouse`, branch `lane/minimap-mouse`, reviewed at c3ab5eba3 (one commit on 2713519fe). Review commits:
588b8d156 (fix 1), 686ffb7f3 (fix 2), 6eec52b9f (docs). Read: `docs/lanes/RULES.md`, `git diff ffxu-dev...HEAD`
(`Runtime/Map/MapView.cs`, `Runtime/GameInput.cs`, `Runtime/Map/Resources/ffxu-map.uss`,
`Tests/EditMode/MinimapMouseTests.cs`) and the code it relies on (`FfxuKeys`, `GameHost`, `GameInput`,
`ClickToMoveController`, `DebugLauncher`, `OperationsMenu`, `BugReports`, `GameStoppedView`, `MapComposite.shader`, and
lane B386's editor-panel test helper).

## Verdict

The lane does what the owner asked and its six checks hold. Reading found two defects, both fixed here, each with a
test that failed first: the minimap's click did not follow the map key's own rule (it opened the room map under screens
that capture the input, and took clicks while it faded out), and its hit area was the whole square, not the circle that
is drawn.

## The six checks

1. **Opens exactly once.** Holds. The UI's PointerDown (dispatched after LateUpdate) only sets `_clickOpen`; the next
   Tick's `ReadInput` hands it to `Decide`, which opens once. `OutsideClick` needs a press and a release seen while the
   phase is `Open`: the opening press is counted while the map is still Closed, and from Opening on the minimap is
   unpickable (`MinimapClickable` needs `Closed`). Lane tests: `AClickOnTheMinimapOpensTheMapAndTheCloseClickClosesIt`,
   `ACloseClickOnAClosedMapDoesNothing`.
2. **Hidden, faded, under a menu: no clicks; click-to-move works there.** Held for hidden, for FFXU's blocking menus
   and for the Esc menu. It did not hold while the minimap fades out (about 90 ms, `_shown > .5`), nor with a screen
   that captures the input without being `menu`, nor with a text field focused: fix 1. The pass-through itself is
   right: both elements get `pickingMode = Ignore`, and click-to-move's `IsPointerOverUi` is `panel.Pick`.
3. **The press is kept from the game on its own frame.** Holds. `GameHost.Update` (order -1000) polls before `MapView`
   (150) and before UI Toolkit dispatches events, so on the press frame the game's poll sees the press first: the
   lane's `ClaimsPress` line in `MousePoll` blocks button 0 there, and the UI's `WithholdMouseButton(0)` keeps it
   blocked while the button is held (`Button`: `_blockedMouse[i] &= pressed`): the game sees neither press nor release.
4. **`OutsideClick` safety.** Holds. No panel: false, and the press is forgotten. A resized window and the UI scale:
   press, release and the panel rect are all panel points (`RuntimePanelUtils.ScreenToPanel`,
   `_root.worldBound.position`), the rect being the last Tick's. Bug-report overlay: `ReadInput` returns before
   `OutsideClick` and clears the click flags while `BugReports.Active`. Nits: follow-ups 3 and 4.
5. **No per-frame allocations.** Holds by reading: `SyncPicking` returns unless the value changed, and
   `MinimapClickable` is five comparisons. Fix 1 adds `FfxuKeys.HotkeysFree(host)` once per frame; it allocates
   nothing (field reads, and `TextFieldFocused`, which `FfxuKeys.TickBlocked` already runs every frame). Not measured
   in a player.
6. **Keyboard and pad unchanged.** Holds. With no click pending, `Decide(menu, available, toggle, back)` is the old
   three-line rule statement for statement; a click only adds `open` while the map is closed and `close` while it is up.

## Finding 1, fixed in 588b8d156: the click did not follow the map key's rule

`MinimapClickable` asked only: shown, map closed, no FFXU or Esc menu. The map key asks more (`FfxuKeys.PressedFree`):
the window focused, no view capturing the input, no text field focused. `Decide` also needs the player in control. So
at c3ab5eba3:

- With the debug launcher or the operations menu up (both capture the input; their full-screen layers are
  `pickingMode = Ignore`, only the box is pickable), a click on the minimap opened the room map under that screen.
- With a text field focused, the same, where typing M does nothing.
- While the minimap faded out after control was lost (a talk, a cutscene, a battle, the game's own menu), it stayed
  pickable for about 90 ms and took the click without opening anything.

Fix: `Tick` reads `_inputFree = FfxuKeys.HotkeysFree(host)` once per frame; `MinimapClickable` adds `_available &&
_inputFree`. `SyncPicking` and `ClaimsPress` follow it, so those clicks now go on as a click beside the minimap does
(click-to-move asks the same rule, so nothing moves under a capturing screen).

Test `TheMinimapTakesClicksOnlyWhereTheMapKeyWouldOpenTheMap`: red at c3ab5eba3 (`MapView._inputFree` did not exist:
`red.xml`), green at 588b8d156 (`green-a.xml`).

## Finding 2, fixed in 686ffb7f3: the square's corners took clicks

The minimap's picture is the circle inscribed in its square (`MapComposite.shader`: a rounded shape with half the
width as its radius, the ring inside the edge). The click target was the whole square, so each corner, up to 36 px
beyond the circle at the default size of 176, opened the room map, and the press there was withheld from the game and
from click-to-move, over the room.

Fix: the minimap's square is its own element, `MinimapTarget`, whose `ContainsPoint` answers for the circle. The UI's
pointer events and click-to-move's pointer-over-UI test both come from UI Toolkit's pick, so both get the circle;
`ClaimsPress` asks the same circle (`MapView.InCircle`). UI Toolkit asks `ContainsPoint` for a point in the element's
own space. My first control test assumed panel space and failed; `AnElementIsAskedAboutPointsInItsOwnSpace` now pins
the real rule, so an update that changes it fails there first.

Tests: `TheMinimapTakesClicksInsideItsCircleOnly` red at c3ab5eba3 (no round hit area), green at 686ffb7f3;
`AMinimapSquareTakesOnlyThePointsInsideItsCircle` and the control test pin the rule.

## Docs, 6eec52b9f

`Runtime/Map/README.md` and the `MapView` class summary still described the map as key and pad only. They now list
the mouse, when the minimap takes a click, the round hit area and the withheld press.

## Checks

- Red, c3ab5eba3's code with the new tests: `tools/unity.sh test EditMode "MinimapMouse"`: 9 tests, 6 passed, 3 failed
  (`red.log`, `red.xml`). The third failure was my wrong control test, since rewritten. An earlier attempt did not
  compile (CS0104, `Object` ambiguous in the test) and was fixed before the red run (`check-red.log`:
  `FFXU compile ok`).
- Fix 1 alone, 588b8d156: `tools/unity.sh test EditMode "MinimapMouse"`: 7/7 (`green-a.log`, `green-a.xml`).
- Fixes 1 and 2, the code of 686ffb7f3:
  `tools/unity.sh test EditMode "MinimapMouse|RoomMap|MinimapShown|MapViewLoadRoom|MapFog|ClickToMove|QuitCodes|\
SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  192 passed, 0 failed, 0 skipped, exit 0 (`green-b.log`, `green-b.xml`). MinimapMouse 10, RoomMap 86, MinimapShown 10,
  MapViewLoadRoom 6, MapFog 21, ClickToMove 31, QuitCodes 7, SelfTestRetapGuard 8, FloatSortGuard 2,
  AllocationWindowsRule 1, UiOrder 9, LoadAnywhere 1.
- Final code, 6eec52b9f: `tools/unity.sh check`: `FFXU compile ok`, exit 0 (`check-final.log`).
- Privacy check before each commit: clean. `ffxu-dev` has not touched the lane's files since the merge base
  2713519fe, so landing has no conflict there.

## Follow-ups (not fixed here)

1. **A real mouse in a player (owner check).** No run has clicked the minimap: the lead's live run was `--map-shots`.
   Try: click the minimap and its name (the map opens once); the Close button and a still click on the dimmed room (it
   closes); a drag on the dimmed room (it orbits); a click in a square's corner beside the circle (click-to-move walks,
   the map stays shut); the same with F12's launcher and with the operations menu up (nothing happens).
2. The class behind fix 1: a capturing screen whose layer lets clicks through (the launcher, the operations menu)
   relies on every pickable element behind it to check for itself. The minimap now does; the other pickable field
   elements were not censused.
3. The two "M" labels (the minimap's name, the Close button) are hard-coded. Show the bound key
   (`MapView.OpenKeyName`); names longer than one letter need a wider key box.
4. `ClickSlop = 6` is in UI units, not pixels as its comment says (12 px at 200% Interface scale, 3 px at 50%). Scale
   it by the panel scale, or fix the comment.
5. `OutsideClick` judges against the previous frame's panel rect (one frame after a resize), and watches the mouse
   only: a touch tap outside the panel does not close the map.
6. `Tick`'s early returns (game not started or stopped, no snapshot, renderer not ready) skip `Show`, so a pickable
   minimap stays pickable until the next full tick. After an abrupt stop the game-stopped screen's own pickable layer
   covers it: a note, not a defect seen.
7. Lua: nothing to expose. Opening and closing by click is C# input plumbing.

## Not verified

- No player run by me (the brief: none needed). The real pointer path (a runtime panel's PointerDown, `ClaimsPress`
  under a real panel scale and safe area) is verified by reading and by the editor-panel pick test, not by a live
  click.
- Not run: an IL2CPP build, HiDPI or a non-default Interface scale, a pad.

## Leftovers in `.scratch/minimap-mouse/`

`REVIEW-PROMPT.md`, this file, `red.log`, `red.xml`, `green-a.log`, `green-a.xml`, `green-b.log`, `green-b.xml`,
`check-red.log`, `check-final.log`.

The runs also wrote their result files into this worktree's `.scratch/` root. This review's three were the same
files as `red.xml`, `green-a.xml` and `green-b.xml` and are removed; the lane's own, from 21:05, is left.
