land with follow-ups
reviewed head efc8b465c
# B572 airship-map-fixes: review

Reviewer glm-5.4 (effort high). Reviewed `efc8b465c` (code `f9e437b51` + REPORT) against `ffxu-dev` `68657c2ae`, the
merge base (ffxu-dev had not moved). Review commits on the lane branch: `5a4117767`, `3a173ce05`, and this file.

## Verdict

Land. The lane's work holds on all six items. One real gap is fixed here: the key gate (item 2) sat only at each
screen's own keyboard and pad reads, while the same screens also read keys through the shared helpers, so a key typed
into the bug report's box still acted on the Aeons page, the Shop, the item and equipment lists and the battle menu.

## Fixes

| Commit | What | Why |
| --- | --- | --- |
| `5a4117767` | The shared key readers ask the gate: `GameInput.ConfirmPressedThisFrame`, `CancelPressedThisFrame`, `ReadShoulderPress`, `ReadPagePress`, `ReadHeldDirection`, and `FfxuKeys.Pressed(FfxuAction)` / `Held(FfxuAction)`. `AirshipMapView.ReadInput` reads its mouse through the gate (its keyboard and pad already did). The battle menu's two raw mouse-back reads (aim cancel, gil walk stop) too. Tests: `TheSharedKeyReadersAskTheScreenGateToo`; the census entry for `UI/BattleMenuView.cs` is dropped (its reason was wrong: the battle menu owns no text field), the file reads no device itself now. | Item 2: the same owner bug on screens the lane's gate did not reach. With no text field focused and the box shut the gate is open, so every screen reads the same devices as before. |
| `3a173ce05` | Test `TheCourseClipsOnTheScreenBoundaryAtFourThreeAndTwentyOneNine`. | Item 3: the lane's clip tests were 16:9 only. |

## Findings by item

### 1. Key gate (item 2)

- One gate. `FfxuKeys.ScreenInputFree()` is "no focused text field and the bug report not active" (plus the test
  overrides), and `ScreenKeyboard()` / `ScreenPad()` hand out `Keyboard.current` / `Gamepad.current` only through it. It
  keeps no state of its own, so it cannot stick: a room change, a sent report or an unfocused window only change what it
  reads. When the box closes, `BugReports.Release` blurs its field, drops the host capture, blocks the keys still held
  (`GameInput.BlockHeldInput`, `FfxuKeys.BlockHeld`) and stays active for two more frames.
- The box's own keys never meet the gate: `Debug/BugReports.cs` reads `Keyboard.current` itself (typing, Esc, Ctrl+Enter).
- The Settings key-capture row is not touched by the lane's diff and has its own capture.
- The screens the lane touched (ArenaPage, BattleEndView, BattleMenuView, AbilitiesPage, EquipmentPage, ItemsPage,
  OverdrivePage, StatusPage, FormationView, IntroSkipHint, PartyPickerView, ShopView, SphereGridView, the mod windows,
  the airship screens) read the same devices as before while the gate is open. 681 total / 680 passed / 0 failed / 1 skipped (EveryFiendNameInEveryLanguageFitsWholeInATargetRow, ignored).

Readers that still read a device raw (grep `Keyboard.current`, `Gamepad.current`, `Mouse.current` over `Runtime/`, self-tests
left out). Keyboard and pad: 25 files, each pinned with its reason by the lane's census test
(`EveryScreenThatReadsTheDevicesItselfIsListedWithItsReason`). Mouse, file by file:

| Reader | What it does with the mouse | Right? |
| --- | --- | --- |
| `GameInput.cs` (4 reads) | The game's mouse feed, sent only while the host is not captured (the box captures it); the rest only withholds presses from the game (held-key bookkeeping, minimap, FPS card, frame telemetry, mod windows). | Yes |
| `Debug/BugReports.cs` | The box itself (ends its drag). | Yes |
| Developer tools: `GameEditorWindow`, `AtelView`, `DebugLauncher`, `TestHelper`, `RoomGraphView`, `MapDev` | Developer tools; the lane's census has each under `BugReports.Active` or its own capture. | Yes (not opened one by one) |
| `BackgroundPower.cs` | Activity detection (the lane's census reason). | Yes (not opened) |
| `Cameras/CameraModes.cs` | Free-camera look, only while the pointer is locked; the box has the pointer. | Yes |
| `Field/ClickToMove/ClickToMoveController.cs` | One read runs inside the game's mouse poll (not run under the box's capture) and only withholds the game's button there; a walk starts from a click off the UI. | Yes (not opened past its idle early-out) |
| `UI/IntroSkipHint.cs` | Keys and pad through the gate; the mouse only sorts a click for the hint's label, no action. | Yes |
| `UI/SkipFmvButton.cs`, `UI/SkipCutsceneButton.cs` | Pointer motion, to show the button. | Yes |
| `UI/Cloister/CloisterView.cs` | Only blocks the game's button when the click is on its panel. | Yes |
| `UI/OptionsPanel.cs` | `PointerHeld`: a slider drag's bookkeeping. | Yes |
| `Map/MapView.cs`, `Operations/OperationsMenu.cs`, `UI/Ui.cs` | Their own `BugReports.Active` / host-capture checks (the lane's census). | Yes (not opened) |
| `UI/PcMenuRouting.cs` (`MouseBack`) | Tells FFXU's Back from the game's menu key. The screens that act on it stand down under the box (the Esc menu checks `BugReports.Active`; the airship screen's mouse is gated). | Left as is |
| `UI/BattleMenuView.cs` (hover pointer, `OnInputEvent`) | Hover highlight, and the body pick, which takes presses from `InputSystem.onEvent` with no bug-report check. A click in the box over a battler can still pick it (older than this lane). | Follow-up 1 |

### 2. Game route marks (item 1)

Right. `GameModelHolds` maps an owner to model names (`Set`, `Hidden`, `Any`; test `AHeldModelIsHiddenUntilItsLastOwnerLetsGo`),
and `StateView3D` skips a held actor by its model name in the one actor loop every look uses: no screen position, no look
branch, so Classic and Remastered both (checked in code; not run in both looks). The board host calls `HoldGameUi(phase)`
every Update with `RouteMarkModels`, the game's own names `f110` (ball trail) and `f176` (red arrow);
`RouteMarksHidden(phase)` is `HoldsGameUi(phase)`, false for `BoardPhase.Off`, which is also what `OnDestroy` passes. So
"The game's" releases the hold, and leaving the map, a room change or quit ends the host; Glass to Minimal keeps it.
Nothing is written to the game: the hold only changes what FFXU draws. Evidence: the lane's before run logged 21
`ffx airship-map probe` lines naming `f110` / `f176`; its after run and this review's run logged none.

### 3. Off-screen route (item 3)

Right. `AirshipUiCourse` (in `AirshipUiShip.cs`): `Control` puts the control point 0.16 of the chord off its middle,
toward the screen's top; `Clip` samples the arc 257 times, takes the first and the last sample on screen and bisects each
crossing 20 times (the inside side), so an end on screen keeps t = 0 or 1 and an end off screen stops on the boundary;
`Exit` is the straight ray to the screen's edge; `Wanted` refuses an unknown or behind-the-camera end before anything is
divided. The rect is 1080 tall and 1080 x aspect wide (`PanelSize`), so 21:9 and 4:3 get their own. The sample arrays are
static; no per-frame allocation in the course's draw path as far as the review read it. Tests: the lane's at 16:9 and
`3a173ce05` at 4:3 and 21:9 (one end off, both ends off, edge arrows; every value finite, every clipped end within 0.5 px of the
boundary).
One property to know: with both ends off screen the arc can leave over the top edge and come back. `Clip` spans the first
to the last on-screen sample, so 21:9 draws it across; at 4:3 the course of the test leaves over the top edge and never
comes back (its bow is above the screen from x = 230 to 1670, the screen ends at 1428): only the first stretch is drawn.
The edge arrows still point to both ends. Follow-up 5.

### 4. Wrap and held-key beat, Back and Confirm (items 4, 4b)

Right. `AirshipUiCursor.Step` is `Move(delta, wrap: true)`; the wheel never wraps. After a step that wrapped
(`Cursor.LastStepWrapped`) the screen calls `_repeat.Pause(now)`, so a held key stops one beat at the wrap
(`AHeldKeyPausesABeatAtTheWrap`, `StepsScrollWithARowOfRoomAndWrapBothWays`, `TheWheelStopsAtTheEnds`). Back and Confirm
come from `GameInput.CancelPressedThisFrame()` / `ConfirmPressedThisFrame()`, the player's bindings (keyboard X, a rebind,
the pad), and the mouse back button is read in the gated mouse block: no second list
(`TheAirshipScreenReadsItsKeysThroughTheGate` asserts the screen has no `cKey`, `buttonSouth`, `buttonEast`). The bare C#
view `AirshipMapView` keeps its own Esc / Enter / C and pad list: follow-up 2.

### 5. navmap() overlay (item 5)

Right. `ModHost.ProgressNavMapCall` reads the game's record into the mod's own buffer, lays `AirshipMapSelection.Overlay`
over it (row, last row, destination, map), then stamps: the game's record is never written. A shut or short record is left
alone and a selection out of range is refused (`CompletionistNavmapSelectionNeverOpensAShutNavMap`,
`CompletionistNavmapSelectionRefusesRowsOutOfRange`). The board screen publishes every frame it is open and clears on
`Close()` and `OnDestroy` (`CompletionistBoardScreenPublishesItsCursorAndClearsItOnClose`), so a later navmap() call
reports the game's row again. "The game's" publishes nothing (`OnChoiceChanged` returns for `AirshipMapChoiceKind.Game`).
`docs/modding.md` says whose cursor the call reports now; API 52 only adds (`ffxu.area_completion`, `area_names`).

### 6. Completionist (item 6)

Right, with one note. The area table in `main.lua` matches the census line the mod logged on devsave 108, area by area:
2 Besaid, 3 Mi'ihen Highroad, 4 Djose Road, 5 Macalania, 6 Calm Lands, 7 Mushroom Rock Road, 8 Thunder Plains,
9 Stolen Fayth Cavern (listed under the Calm Lands row), 10 Bikanel, 11 Mt. Gagazet, 12 Kilika, 13 Inside Sin,
14 Omega Dungeon. The names are the running game's own; this review had no second source for them.
"Nothing left in this region." is not said while the arena list is read and one of the region's areas is unfinished
(`CompletionistSinWithAnUnfinishedCaptureAreaListsIt`). An area the game names nowhere reads "Area N". The card sits at
`NAV_Y = -200` with `NAV_MAX_HEIGHT = 440`, clear of the Destination panel and the look chip in both looks from 4:3 to
32:9 by the placement test; the pictures are 16:9 only (follow-up 3).
Note: while the arena list is unread (`ffxu.state.arena.known == false`, before the game's state is read) a region with
capture areas does read "Nothing left in this region."; the lane's test pins that. This review tried "captures not counted
yet" and put it back: it changes the setup of three of the lane's card tests, and the state should not occur on the
NavMap. Follow-up 4.

### 7. Tests (item 7)

Fail-first, re-run by this review in one EditMode run (`review-failfirst.xml`): the lane head's code with the lane's two
behaviour lines undone (`AirshipUiCursor.Step` back to `wrap: false`; the `AirshipMapSelection.Overlay(` call commented
out) and this review's four runtime files also at the lane head, the new and the lane's tests on top.
6 total / 0 passed / 6 failed:

- `StepsScrollWithARowOfRoomAndWrapBothWays`, `AHeldKeyPausesABeatAtTheWrap` (lane, wrap)
- `CompletionistNavCardFollowsOurAirshipSelectorNotTheGamesHiddenRow`, `CompletionistNavmapKeepsItsFieldsUnderOurSelector`
  (lane, navmap)
- `TheSharedKeyReadersAskTheScreenGateToo` (this review)

Files put back afterwards from git (the lane's two) and from copies (this review's), checked with `git diff --quiet` and
`cmp`. The REPORT's other two fail-first claims (the card's arena rows against the old mod, the area table) were not
re-run. No assertion weakened: the lane's three test files are byte-identical to `efc8b465c`; `AirshipFixesB572Tests.cs`
gained two tests and lost the census entry named above.

### 8. Pictures (item 8)

Read by glm53-flash subagents (this reviewer cannot see images). Paths under `.scratch/airship-map-fixes/`.

- Board, chosen: `runs/before/shots-board-glass/glass-board-chosen-1920x1080.png` has the game's yellow ball trail and
  the red cone at the ship and no course of ours. The after shot has neither, and our course stops at the screen edge
  with an arrow and the place's name.
- Board, hover: two reads disagreed. The second, with positions and a pixel scan, found no red pixel in the after shot
  and no game trail: what it saw is our own dotted course from the ship down to "Besaid Island" on the bottom edge, with
  an edge chevron and the name (item 3 in the hover state). The red cone and the game's trail are in the before shot
  only. The logs agree (21 probe lines before, 0 after).
- Census 4 (`runs/census4/shots-108-game/`): row 0 "Inside Sin captures 1/10"; row 20 "Dark Yojimbo", every fiend, every
  Creation, "Calm Lands 6/9", "Stolen Fayth Cavern 0/9". The card text is the REPORT's and the card is clear of the panel
  (the game's look, 16:9).
- This review's run at the fix: `runs/review/shots-board-glass/` (the same self-test, PASS), not read.

## Checks

Numbers from the result XMLs under `.scratch/airship-map-fixes/`.

| Check | Tree | Result |
| --- | --- | --- |
| `tools/unity.sh check` | `efc8b465c`, and the fix | `FFXU compile ok` both |
| `check-test-filter.py --base ffxu-dev` | the fix | ok (selects all 4 classes) |
| EditMode filter (below) | the content of `5a4117767` + `3a173ce05` | 681 total / 680 passed / 0 failed / 1 skipped (EveryFiendNameInEveryLanguageFitsWholeInATargetRow, ignored) |
| Fail-first | the lane head's code | 6 / 0 passed / 6 failed (item 7) |
| `tools/unity.sh build linux64` | the fix | Succeeded (0 errors) |
| x-left, hidden, `--selftest-airship-ui-board`, glass, 1920x1080, developer save 108 | the fix | PASS; the run's own lines: |

- `ffx selftest airship-ui-board PASS: glass: rows = the game's list (24); 6 of 6 picks brought the game's own cursor to their destination (each asked, each answered No; held still while driven 5x; pointer picks 2 on map marks, 2 on list rows); Back un-chose, then left the list; recents 3 picked by key and pointer, the airship tagged, the course shown, the look switched to readout and back keeping row and choice; hidden: no marks placed in 1 s (the game's camera moved)`

Filter: `AirshipMap|AirshipUi|AirshipFixes|AirshipLook|FfxuKeys|BugReport|Completionist|ArenaHelper|AreaCompletion|Shop|SphereGrid|PartyPicker|Formation|BattleMenu|GameInput|Hotkey|ScreenKeyRule|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`

The first pass of the filter had 5 failures, all made by this review's own edits (the Completionist line, a stale census
entry, a wrong 4:3 expectation in the new test); they were put back or corrected before the second pass. Full EditMode
was not re-run (the lane: 6992 / 6939 passed / 0 failed / 53 skipped at `9ac173f7b`); the gate now sits in helpers many
screens use, so the full run after landing is the one to watch.

## Follow-ups

1. Battle menu: the body pick (`BattleMenuView.OnInputEvent`, presses from `InputSystem.onEvent`) has no bug-report
   check; a click in the box over a battler can still pick it. Older than this lane.
2. `AirshipMapView` (the bare C# airship view) keeps its own Esc / Enter / C and pad list: 4b is not applied there.
3. Completionist card at 21:9: clear of the panel by the placement test only; no 21:9 picture was taken in either look.
4. Completionist while the arena list is unread: a region with capture areas reads "Nothing left in this region.";
   "captures not counted yet" would be true to what the card knows.
5. Off-screen course at 4:3 with both ends off: only the first stretch is drawn when the arc leaves over the top edge
   (the edge arrows still point to both ends).
6. `PcMenuRouting.MouseBack` reads the mouse raw; harmless behind the box today.

## Owner check (what to try in a build)

- Airship destination list, Glass and Minimal: hold Down past the last row, it wraps to the first and pauses a beat;
  keyboard X, the pad's circle and the mouse back button go Back.
- Open the bug report box on the airship screen, on the Aeons page, in the Shop and in battle: type, press Enter, Esc and
  X, click inside the box. Nothing behind it moves.
- Pick a far place: the course stops at the screen edge with an arrow and the place's name. No yellow ball trail and no
  red cone under Glass or Minimal; "The game's" shows them again.
- Completionist (mods on): Sin and the Calm Lands list their captures; the card sits clear of the Destination panel.
