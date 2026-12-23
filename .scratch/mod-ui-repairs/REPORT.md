ready d9743b8e5

# B610 mod-ui-repairs

All 14 faults were real and are fixed, with the smaller ones, the six doc errors and the two plugin faults. No API number,
call or field was added. `d9743b8e5` is the last code commit; it has ffxu-dev at `34592fe48` merged in.

## Faults

Tests named `B610...` are in `ModdingB610WindowTests.cs`. "Red" says where the test was seen to fail without the fix:
`red1.txt` and `red2-first.txt` ran before the fixes; `mutant.txt` ran with the named fixes taken out again.

| Fault | What was done | Commit | Test | Red |
|---|---|---|---|---|
| R1 chart blank | its view is no longer cleared after it is made | 7a8902200 | `B610AChartDrawnWhereAnotherKindStoodIsDrawn` | red2 |
| R2 `ui.set` on tabs, cards | sets the rows (a number selects a card); false for a value that is no table | 1119c3e0d | `B610SetAnswersFalse...`, `B610WhatSetSays...` | red2 (note 1) |
| R3 `ui.set` on a chart | worse than reported: it stopped the mod. Works now, and keeps `on_click` and `width` | 1119c3e0d | `B610SetOnAChart...`, `B610WhatSetSays...` | red2, mutant |
| R4 disabled section | does nothing and calls nothing | 07b3e341e | `B610ADisabledSection...` | red2 |
| R5 wheel | the cameras, airship map and game ask `ModWindowInput.Wheel` | 04434eabe, 7a5db3cf4 | `ModWindowInputTests`, `B610TheWheelOverAReadOnly...`, live | red1, red2, mutant |
| R6 stick, L2, R2 | the same, `ModWindowInput.SetPad` each frame | 04434eabe, 7a5db3cf4 | `ModWindowInputTests`, `B610AWindowSays...` | red1, red2 |
| R7 key handled twice | over a window with `on_key`, a key of the same mod goes to `on_key` alone | 266e741ea | `B610AKeyOverAWindow...` | mutant (note 2) |
| R8 keypad digits | the auto-run search reads `Numpad3`, `NumpadMinus`; its tests type real keys | 139c68efb | `AutoRunItemStopTests` | red1 |
| R9 drag under the minimap | a dragged window keeps its place | db335e64c | `B610AWindowUnderTheMinimap...` | red2 |
| R10 grip | follows the pointer; it sits in the corner that moves (upper left for `bottom_right`) | 04aafb901, db335e64c | `WindowResizeAnchorTests`, `B610TheGripStays...` (10 anchors), live | red2 |
| R11 cascade | only windows that overlap step aside | db335e64c | `B610WindowsPlacedSideBySide...` | red2 |
| R12 pad, resizable body | scrolls | 7a5db3cf4 | `B610ThePadScrolls...` | red2 |
| R13 caps | the last line says what is missing | f976ba280 | `B610EveryCapInAWindow...`, `B610TheCapsOutsideWindows...` | red2, mutant |
| R14 press or release | sections and cards act on release inside; a drag does nothing | 07b3e341e | `B610SectionsAndCards...` | red2 |
| `PointerOver`, card width, body scrollbar | fixed; the bar stands in the frame's padding | c63e76d75 | `B610AWindowThatOnlyResizes...`, `B610CardsEnd...`, `B610TheBodysScrollbar...` | red2 |
| Toasts over windows | the feed moves the shortest way clear | c63e76d75 | `B610ToastsStandClear...` | mutant |
| Six doc errors | fixed; what changed for mods is written under each call | 2e2e60e1f | `B610TheResizableExample...`, `B610EveryLink...` | red2 for the example and the two links; the other three are text |
| Completionist, all groups open | past 48 items each open group is one table | b2c394755 | `CompletionistOpensEveryGroupAtOnce` | red2 |
| Save Editor, old press | handlers act on the character or item drawn; the item steps had the same fault | e349b060c | `PressesBeforeARedraw...`, `AnItemStepBeforeARedraw...` | `red3-old-save-editor.txt`, note 3 |

1. The walk over every item kind stopped at the chart's error in red2, so it did not list tabs and cards itself. The
   false-answer test shows their fault: both answered true.
2. In red2 this test failed for a reason of its own (the key press did not register). The mutant run is its proof.
3. Its red2 failures came from a fixture without stats, so they prove nothing. `red3-old-save-editor.txt` ran the final
   tests on the old plugin file: all ten fail, with Tidus's edit sent to character 1 (or not sent at all).

`ModdingFoldViewTests` dragged a `top_right` window's grip to the right and expected growth. It pinned R10, so its two
drags now go left.

## Who reads the wheel, right stick and L2/R2

- Ask `ModWindowInput`: `GameInput` (mouse poll, pad poll, page keys), `CameraModes` (wheel, look, Free's up and down),
  `AirshipMapView`.
- Left alone, a screen that captures input or covers mod windows: `MapView`, `RoomGraphView`, `AtelView`, `AirshipUiScreen`
  (it gives way to panels above it), the stopped-game box in `Ui.cs`.
- Left alone, activity or hints only: `BackgroundPower`, `Ui.cs:522`, `IntroSkipHint`, `EquipmentPage`.
- `WheelEvent` handlers of the UI pages get only events over themselves.

## Choices

- **R7:** the review's section 7 says a bound key should win over the window. I did the opposite for the same mod, so that
  letters can be typed in the auto-run search. Another mod's key still raises its event.
- A trigger a window took stays from the game until it is let go.
- Caps outside windows: a settings list and a blitzball section say it in a last line, settings past 32 in the log.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `python3 -I tools/check-test-filter.py "<filter>"`: ok, selects all 7 changed classes.
- `tools/unity.sh test EditMode "<filter.txt>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  1438 total, 1437 passed, 0 failed, 1 skipped (`Api41EveryFieldResolves...`, needs `FFX_GAME_DIR`). See `full.txt`. It ran on
  the merged tree with the last test file not yet committed; that file was then committed unchanged.
- 0 bytes a frame: `B610AFrameWithWindowsAndAToastAllocatesNothing`, and the older zero-allocation tests pass.
- Live, hidden on x-left, muted: `--selftest-mod-window-input --devsave=7 --mods --assume-focus`: PASS, `live/live-pass.txt`.
  Over the window the wheel moved it 672 px, the view 0 degrees and sent the game 0 messages. Beside it the game got 8,
  or the Free view turned 29 and 44 degrees. The grip ended 0.0 px from the pointer.
- Two runs before that failed (`live/live-first-two-fails.txt`): the check's own steps were wrong about the locked cursor
  and the wheel's direction. No game code changed between them and the pass.
- Two pictures are in `live/` in the worktree. They show the game, so they are not in git.

## Not run, not verified

- No live run of the old code, so the wheel fault was never seen live. In the Free camera the cursor is locked; the virtual
  mouse can still be over a window there. Whether a real locked mouse can be, I do not know. At a choice it can.
- Live: the pad, toasts, Completionist, Save Editor and the other bundled plugins' windows.
- The commits were split from one tested tree. The commits between were not compiled one by one.
- No IL2CPP build, no Windows.

## For the lead

While a window that folds is up, L2 is that window's and neither the game nor a camera gets it; the same for the right
stick and R2 while one has more than it shows. That is what R6 asks, but Smarter Autobattle's and Mix Tracker's windows
stay up for long. If the owner misses L2 there, `GamepadScroll` is the one place to change.
