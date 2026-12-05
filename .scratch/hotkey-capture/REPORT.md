# Lane B74 `hotkey-capture` report

## What was built

Added one shared hotkey gate in `FfxuKeys.cs` (`HotkeysFree`, `PressedFree`, `HeldFree`, `PadPressedFree`, `PadHeldFree`, `IsTextInput`, `TextFieldFocused`, `BlockHeld`, `TickBlocked`) and `GameHost.HotkeysFree` / `GameHost.PcCaptured`.

Hotkeys stay quiet when the window is unfocused, any view captures input (`GameHost.Capture` or `GameHost.CapturePcMenu`), the game's name entry is active (`Menus.MainMask & 0x4000`), any watched UI Toolkit panel (`Ui`, `StateOverlay`, `SetupFlow`) has keyboard focus on an editable text input (`TextField`, `IntegerField`, `FloatField`, or `TextInputBaseField`), or a key/pad button is still held across capture release or text-field blur (0 allocations per frame). `GameHost.Capture(..., false)` and `CapturePcMenu(false)` invoke `FfxuKeys.BlockHeld()` (and `GameInput.BlockHeldInput()` on capture release).

## Reader audit

| Reader | Key / Pad | Before | After |
|---|---|---|---|
| `Map/MapView.cs` | `RoomMap` (`M`), `R3` | Focused only (ignored capture/text) | `PressedFree` + `PadPressedFree` to open; own close keys (`!TextFieldFocused`) while `_state.HoldsGame` |
| `Debug/FpsHud.cs` | `FpsHud` (`-`) | Unchecked | `PressedFree` |
| `FpsOverlay.cs` | `FrameTimes` (`F9`) | Unchecked | `PressedFree` |
| `Media/AudioReplacementView.cs` | `SoundReplacements` (`F8`) | Unchecked | `PressedFree` |
| `Media/MovieView.cs` | `SkipMovie` (`End`) | Unchecked | `PressedFree` |
| `Look/LiveLook/LiveLook.cs` | `LookToggle` (`F7`) | Focused only | `PressedFree(..., allowPcMenu: true)` — quiet under capture, text focus, and Settings › Controls key bind |
| `Debug/StateOverlay.cs` | `DeveloperPanel` (`F12`, `Shift+F12`) | Unchecked | Exception: `host.Focused && Pressed` |
| `UI/PauseView.cs` | `Settings` (`F10`) | Checked `Claimed` only | `PressedFree` + `!Claimed` when closed; own `Pressed` while `_open` |
| `UI/PauseView.cs` | `SpeedDown`/`SpeedUp`/`SpeedChord`/`SkipScene` | Checked `Captured`, `Claimed`, `NameEntryMask` | `HotkeysFree` + `PressedFree` / `IsKeyBlocked` |
| `UI/PauseView.cs` | `Menu` (`Esc`, `Select`) | `PcMenuRouting.Route(s, Captured)` | Exception: backs out; route also checks `TextFieldFocused` and `!IsKeyBlocked(Escape)` |
| `UI/Ui.cs` | `QuickSave` (`F6`) | Checked `Focused`, `Captured`, `Claimed` | `!Claimed && PressedFree` |
| `UI/Battle/BattleCameraBar.cs` | `CameraNext` (`.`), `L3` | Checked `Focused`, `Captured` | `HotkeysFree` + `PressedFree` + `PadPressedFree` |
| `Cameras/CameraModes.cs` | `CameraLock` (`Tab`), Free move (`W/A/S/D/E/Q`, `L3`) | `HasInput` checked `Focused`, `Captured`, views | `HasInput` uses `HotkeysFree`; `PressedFree` / `HeldFree` / `PadHeldFree` |
| `UI/Cloister/CloisterView.cs` | `OwnCancel` (`Q`), `OwnConfirm` (`E`), `Esc` | Checked `Focused` only | `HotkeysFree && !Claimed` + `PressedFree` |
| `Operations/OperationsMenu.cs` | `OperationsMenu` (`\\`) | `TapCounts(Captured, ...)` | Closed requires `PressedFree` + `TapCounts`; open/capturing reads own key |
| `Debug/Launcher/DebugLauncher.cs` | `DebugLauncher` (`~`) | `Focused` + `MayOpen` | Closed requires `PressedFree` + `MayOpen`; `_open` closes on own `~` |
| `Debug/AtelView/AtelView.cs` | `DebugLauncher` (`~`) | Own view (`_open && !searchFocused`) | Unchanged (capturing view) |
| `Debug/RoomGraph/RoomGraphView.cs` | `DebugLauncher` (`~` held on release) | Own view (`_captured`) | Unchanged (capturing view) |
| `Debug/TestHelper/TestHelper.cs` | `DebugLauncher` (`~`) | Own view (`_open` / `_captured`) | Unchanged (capturing view) |
| `GameInput.cs` | `MoveForward/Left/Back/Right` | Checked `canSend` + `_blockedKeys` | Unchanged |

## Exceptions (live under capture and why)

- **`F12` / `Shift+F12` (`StateOverlay`):** toggles its own developer panel over any view (now requires `host.Focused`).
- **`Esc`:** backs out of capturing views and game menus; only opens the PC menu when uncaptured, no text field is focused, and `Escape` is not blocked from a capture release.
- **`~` (`DebugLauncher`, `AtelView`, `TestHelper`):** opens only when free (`PressedFree` + `MayOpen`), and closes whichever launcher view holds input (in `AtelView`, only when search is unfocused).
- **Capturing views' own keys (`MapView`, `PauseView`, `OperationsMenu`, `RoomGraphView`, `AtelView`, `DebugLauncher`, `TestHelper`):** each view reads its own keys while holding input.
- **`F7` (`LiveLookDriver`) on Settings › Graphics:** allowed while `PauseView` is open (`allowPcMenu: true`) so players and `--live-look-awkward` can preview Classic/Remastered live in Settings, but blocked while Settings › Controls is waiting for a key bind (`OptionsPanel.Editing`), while any other view captures input, or while any text field has focus.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test`: **1272 passed, 0 failed, 7 skipped** (1279 total, 7.44 s; EditMode stamped at clean HEAD).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-hotkey-capture --devsave=7 --assume-focus --mute`: **PASS** (opened Room Graph via `~`/arrows/Enter, focused search via `/`, typed `m-` and pressed R3/F7/F8/F9; search held `m-` while room map/FPS/F7/F8/F9 stayed quiet; held `M` across graph close stayed blocked; fresh `M` opened room map; F7 stayed quiet during Settings › Controls key bind and toggled look after closing Settings).
- `tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-room-graph --graph-keys --devsave=7 --assume-focus --mute`: **PASS**.
- `tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-room-graph --graph-pad --devsave=7 --assume-focus --mute`: **PASS**.
- `tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-controls --devsave=7 --assume-focus --mute`: **PASS**.
- `tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-live-look=live-look-awkward --live-look-awkward --devsave=7 --assume-focus --mute`: **PASS**.
- `tools/xleft.sh sweep 7 15 27` (x-left): **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255** (save 7: mean 9.205, save 15: 6.910, save 27: 6.669; median 6.910, worst 9.205).

## Known limitations & notes for next lanes

- Any new interactive `UIDocument` with text inputs should call `FfxuKeys.WatchTextFocus(doc)` once at creation so `TextFieldFocused()` sees it.
- Any new non-capturing hotkey reader should use `FfxuKeys.PressedFree` / `HeldFree` / `PadPressedFree` / `PadHeldFree`.
- Clean-up: removed run folders and players on both `x-boss` (240M) and `x-left` (277M), temporary `.scratch/` logs/sweep output, and `.build/player`. Left in `.scratch/`: `.scratch/hotkey-capture/PROMPT.md`, `.scratch/hotkey-capture/REPORT.md`, `.scratch/unity.lock`, and the tracked `.scratch/live-look/REPORT.md` from `ffxu-dev`.
