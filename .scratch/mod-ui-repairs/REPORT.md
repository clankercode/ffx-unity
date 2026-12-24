ready b408caf20

# B610 mod-ui-repairs

All 14 faults were real and are fixed, with the smaller ones, the six doc errors and the two plugin faults. No API number,
call or field was added. The two follow-ups of B597's text fields are fixed too, and so are the 2 majors and 11 minors of
review 1. `b408caf20` is the last code commit; the branch has ffxu-dev at `34592fe48` merged in.

## Review 1

`fix-1.txt` has each finding with its commit, test and red run, and five places where I did something other than asked.
The ones to know:

- **M1, M2:** both fixed as the review proposed, `fcf291809` and `a1831f1bc`. Tested with 17, 18 and 24 windows on one
  anchor, and with a second press at each of the redraw's four stages.
- **m2:** the title, `[x]`, grip, scrollbar and chart nodes took the keys from the password box too, and are fixed with the
  rest. The box also selected all when it got the keys back, so the next letter replaced the password. That is fixed in
  `NameEntryView`, which the character rename screen shares.
- **m8:** both the stepped and the unstepped place are tested. With the stepped one alone, a third low window landed on the
  second.
- **m10:** the windows give up the pad under the Room graph and the ATEL view, not whenever `GameHost` is captured: the
  airship board captures too, and mods' windows use the pad there.
- **m6, m7** changed what two older tests pinned (`Api35ATableReads...`, `PanelsAndLogsAreKeptSmall`); both now expect the
  new behaviour.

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

## Text fields (B597's follow-ups a and b), `1942dbd99`

`red4-text-fields.txt` has both runs: 13 of the new cases fail on the old `ModTextFields.cs`, and all pass with the fixes.

| Fault | What was done | Tests (`ModTextInput...`) | Red |
|---|---|---|---|
| (a) after the game stops, a field let go under a held Backspace | every key but Esc, Enter and Tab counts as typing, and so does a paste | `EveryEditingKeyKeepsTheField...` (9 keys), `APasteKeepsTheField...` | 5 cases |
| (b) the bound key that opened a field typed into it ("ttt") | keys down when a field gets the keys from the game do nothing in it until they are up | `TheKeyThatOpenedTheField...`, `TheNextKeyTypes...`, `AKeyUpAndDownAgain...`, `AKeyHeldFromTheGame...` (4 keys), `OnlyKeysHeldFromTheGame...` | 8 cases |

- (b) ends early when another key goes down (Shift and its like do not count), since a keyboard repeats only the last one.
  So quick typing over a key still held loses nothing. Going from field to field drops nothing either.
- (b) holds for Backspace, Enter, Tab and Esc too, and for a field opened by a click while a key is held.
- My first version of (b) compared frame numbers and dropped a key released and pressed again within one frame. It now
  compares the Input System's update count; `AKeyUpAndDownAgain...` caught it.
- (b) needs the keyboard to be read before the panel hands out its key events, and those before the mods' windows are
  drawn. `KeyEventsComeBetweenTheKeyboardAndTheWindows` pins that order in Unity's player loop.
- `CostsNoAllocationsWhileNothingIsTyped` now also covers a field with a key held since before: 0 bytes.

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

## Checks after review 1

- `tools/unity.sh check`: `FFXU compile ok`. `tools/check-test-filter.py`: ok, all 13 changed files' classes are selected.
- `tools/unity.sh test EditMode` with the filter and guards below, on `b408caf20`: 1493 total, 1492 passed, 0 failed, 1 skipped. See `full.txt`. The one skipped is
  `Api41EveryFieldResolves...` again. All zero-allocation tests pass.
- An earlier full run had five failures (`fix1-first-fail.txt`): the two older tests above, and three cases of the new
  two-button test, because an earlier test had left a mouse button pressed. The test now lets go of them first.
- The run just before the final one had one failure, on the same code: `SmartAutobattle2ReviewDefaultProfileNoResume...`,
  "over its 500 ms budget", with the machine's load near 200. `docs/lanes/BACKLOG.md` lists that test for the same error.
- No player was built or run after review 1. The live runs below are of `1942dbd99`, before these fixes.

## Checks before review 1

- `tools/unity.sh check`: `FFXU compile ok`.
- `python3 -I tools/check-test-filter.py "<filter>"`: ok, selects all 10 changed files' classes.
- `tools/unity.sh test EditMode "<filter.txt>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  1457 total, 1456 passed, 0 failed, 1 skipped (`Api41EveryFieldResolves...`, needs `FFX_GAME_DIR`). See `full.txt`. All 103
  `ModTextInput` cases pass (`full.txt` held it then; it now has the run above). It ran with the one line of `e870f0e87`
  not yet committed; that was then committed unchanged.
- The full run before it had one failure (`full-first-fail.txt`): the census of files that read the keyboard themselves did
  not list `ModTextFields.cs`. `e870f0e87` lists it with its reason. That commit changes a test file only, so the live runs
  below, on `1942dbd99`, are of the final code.
- 0 bytes a frame: `B610AFrameWithWindowsAndAToastAllocatesNothing`, and the older zero-allocation tests pass.
- Native plug-in rebuilt and installed (`tools/native.sh build linux`, `install-unity linux`), then the player
  (`tools/unity.sh build linux64`), both at `1942dbd99`. The installed plug-in and the player's have the same sha256
  (`f469208d149d...`). The build stamp says `dirty yes`: Unity re-saved three `Settings` assets while it built.
- Live on that player, hidden on x-left, muted: `--selftest-mod-window-input --devsave=7 --mods --assume-focus`: PASS,
  `live/live-pass-current-native.txt`. Every number is the same as on the older plug-in (`live/live-pass.txt`). Over the
  window the wheel moved it 672 px, the view 0 degrees and sent the game 0 messages. Beside it the game got 8, or the Free
  view turned 29 and 44 degrees. The grip ended 0.0 px from the pointer.
- The same player, `--selftest-text-input`: PASS, 27 checks, `live/live-text-input-pass.txt`. It has no step for (a) or (b).
- Two runs before the first pass failed (`live/live-first-two-fails.txt`): the check's own steps were wrong about the
  locked cursor and the wheel's direction. No game code changed between them and that pass.
- Two pictures are in `live/` in the worktree. They show the game, so they are not in git.

## Not run, not verified

- None of review 1's fixes was seen in a player: not the two-button press with a real mouse, the password box, the toasts'
  place or the developer screens with a real pad.
- No live run of the old code, so the wheel fault was never seen live. In the Free camera the cursor is locked; the virtual
  mouse can still be over a window there. Whether a real locked mouse can be, I do not know. At a choice it can.
- Live: the pad, toasts, Completionist, Save Editor and the other bundled plugins' windows.
- The commits were split from one tested tree. The commits between were not compiled one by one.
- (a) and (b) are proven in EditMode only, with a virtual keyboard and key events sent to the panel. Nobody held a real
  key; B597's owner check on a real keyboard should include "hold T to open the chat".
- No IL2CPP build, no Windows.

## For the lead

- B597's follow-ups (a) and (b) in `docs/lanes/BACKLOG.md` are done here; I left that file to you. (c), the owner's check on a
  real keyboard, stays open.
- The synced player is still on x-left (`/data/shared/ffxu-runs/mod-ui-repairs/player`); its run folders are deleted.

While a window that folds is up, L2 is that window's and neither the game nor a camera gets it; the same for the right
stick and R2 while one has more than it shows. That is what R6 asks, but Smarter Autobattle's and Mix Tracker's windows
stay up for long. If the owner misses L2 there, `GamepadScroll` is the one place to change.
