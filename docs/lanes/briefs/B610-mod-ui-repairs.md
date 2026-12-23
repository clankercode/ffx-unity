# B610 mod-ui-repairs: the plugin windows' 14 faults and 6 doc errors, no new API

Owner request, 2026-12-23: "please fix the 14 bugs found. and docs errors." They come from the review of the plugin UI
against Dear ImGui: `.scratch/ui-review/REPORT.md` in the main tree, section 3 (R1 to R14, its notes and the smaller
ones) with file and line for each, read at `40888fd90`. Every fault was found by reading. None was reproduced, so prove
each one first; if one is not real, say so with the evidence and leave the code alone.

## What is known

- Short paths are explained at the top of the report (`MW` is `Runtime/Modding/ModWindows.cs`, `A2` is `ModHost.Api2.cs`).
- `ModKeys.PointerOverWindow` is already true while the pointer is over a window that takes it; `GameInput` uses it for
  the mouse buttons only. `CameraModes.Wheel()` and `Look()` read the devices themselves.
- `ModWindows.Keys()` sends `KeyCode` names (`Alpha3`, `Keypad3`, `KeypadMinus` are KeyCode's; the Input System's own
  names are `Digit3`, `Numpad3`, `NumpadMinus`). Find out what `control.keyCode` really prints for a digit, a keypad digit
  and the keypad's minus before you change R8, and write it in the docs. Bundled mods that match key names:
  `smart-autobattle/lib/autorun.lua:48,380` and `lib/ui.lua:138`.
- API 58 (`mp-text-input`), 65 (`mp-place`) and 62 (`mp-world-marks`) are landing now and change `ModWindows.cs`, `ModUi.cs`,
  `ModHost.Api2.cs` and `GameInput.cs`. A text field that has the keys already blocks them (`ModTextFields`): keep that.

## Do

1. **First, files no open lane touches:** R5 and R6 in `Runtime/Cameras/CameraModes.cs`, R8 in smart-autobattle with its
   test (`AutoRunItemStopTests.cs:595,629` types a name the host never sends: drive it through the host's own naming),
   and the arithmetic of R10 in `Runtime/UI/WindowResize.cs`.
2. **Then `git merge ffxu-dev`** once the lead says the API lanes have landed, and do the rest: R1 to R4, R7, R9, R10's
   call site, R11 to R14, the game's half of R5, and the smaller items (`PointerOver` and resizable windows, cards 4 to
   5 units short of the other items, the scrollbar pushing the content sideways, toasts over mod windows).
3. **Fix the class.** R5 and R6: list every reader of the wheel, the right stick and L2/R2 in `Runtime/`, and give them one
   shared answer to "does a mod window have this input now", not a check per camera. R2 and R3: go through every item kind
   and every field `ui.set` accepts, with one test that walks them all. R13: every cap says what it left out.
4. **R14:** sections and cards act on release inside the element, as buttons do. A drag that starts on one does nothing.
5. **The six doc errors** in `docs/modding.md` (report, "Smaller ones"; the line numbers have moved). The example that
   throws gets a test that runs it, as `Api60TheExampleInTheDocsRuns` does.
6. **The two plugin faults** the report names: Completionist stops with every group open (83 members, cap 48), and Save
   Editor can apply an old press to the new character.

Keep behaviour that mods rely on: no API number changes, no new call or field, no changed default. Where a fix changes
what a mod sees (`ui.set` answering false, a cap that now reports), say so in `docs/modding.md` under the call.

## Checks

- One commit per fault or small group, test first: the test fails before the fix, and REPORT.md says so.
- `tools/unity.sh check`, `tools/check-test-filter.py`, then `tools/unity.sh test EditMode "<filter>"` with the mod window,
  `ModdingTests`, camera, smart-autobattle, completionist and save-editor classes and the source-scan guards of RULES.
- Zero-allocation tests stay green: a collapsed or steady window costs 0 bytes a tick.
- One hidden live run (`tools/xleft.sh`, developer saves only): the wheel over a scrolling mod window in the Free camera
  changes neither the view nor the game, and off the window it does; a window anchored bottom right resizes with the
  pointer. Keep the log lines and two pictures.

## Not this lane

The new API of the report's sections 5 to 9 (checkbox, choice, number, `ui.confirm`, raise and enter by pad). The
multiplayer mod's files. `native/`.
