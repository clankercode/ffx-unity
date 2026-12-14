land
reviewed head 17fe2bc7f

# B343 ops-tap-regression — Independent Review

## 1. Single-tap `\` audit

Verified line by line across `OperationsMenu.cs`, `FfxuKeys.cs`, `GameInput.cs`, `OptionsPanel.cs`, `PauseView.cs`, `StateOverlay.cs`, `Ui.cs`, `DebugLauncher.cs`, and self-tests (`OpsCamerasQuickTest.cs`, `OpsCamerasTest.cs`, `OpsLayoutTest.cs`, `SelfTestInput.cs`):

- **Open / close:** One press of `\` opens and one press closes `OperationsMenu` via `FfxuKeys.Pressed(keys, FfxuAction.OperationsMenu)` (`wasPressedThisFrame`). Esc, Backspace, pad B (`buttonEast`), pad Select (`selectButton`), mouse back (`PcMenuRouting.MouseBack`), and the top-right `×` button all close it cleanly while keeping `_captured` held until closing keys release so Esc/mouse-back/game keys never leak into `PauseView` or the game.
- **Withheld & non-rebindable:** `Key.Backslash` (DIK `0x2b`) is in `FfxuKeys` `Fixed`, `Reserved`, `FixedWithheld`, and `FixedKeys` (`Withheld = true`, `Rebindable = false`, display `"\\"`). Every keyboard loop in `GameInput` skips `OwnKey(Key.Backslash)`, so `\` never reaches `game.ScanInput` in any state (field, battle, menus, movies, name entry — even if an older `settings.json` bound a Gameplay key to `0x2b`). Rebinding is refused in Settings › Controls (`FfxuKeys.Bind`/`Conflict`/`GameConflict`), `--bind=operations:...` (`ParseBinds`), saved `FfxuKeyBindings` (`KeyOf`), and Lua mods (`ModConflict`).
- **Screen guards:** Cannot open over name entry (`NameEntry.Open` in `TapCounts`, plus `MainMask & 0x4000` and `TextFieldFocused()` in `FfxuKeys.HotkeysFree`), Esc menu (`Pause.Blocking` + `host.PcCaptured`), save screens (Esc › Saves via `Pause.Blocking`/`PcCaptured`, in-game save sphere via `host.Capture(_saves, true)`), room map (`RoomMap.MapView.Active`), F12 developer panel (`StateOverlay` `host.Capture(this, full)`), or the bug report box (`if (BugReports.Active) return;` + `host.Capture`).
- **No hold flicker:** `FfxuKeys.Pressed` checks `wasPressedThisFrame` (edge-triggered), and on close `_captured` stays true while `FfxuKeys.Held(keys, FfxuAction.OperationsMenu)` is true, so holding `\` produces one toggle per press with no flicker.

## 2. `GameInput.cs` standalone fixes and B333 / B332 audit

Line-by-line audit of all three standalone fixes kept in `4d1422725`:

1. **Same-frame release + re-press on `_blockedKeys[source]` (`GameInput.cs:753`):**
   - **Real bug?** Yes. Previously `_blockedKeys[source] &= key.isPressed` stayed `true` if a withheld/blocked key (`WithholdUntilReleased`, `WithholdConfirmPress`, `SpeedChord`, `BlockHeldInput`, `BlockDirectionalHeld`) was released and re-pressed in the same Unity frame, swallowing the fresh press.
   - **Failing-first test?** Yes (`GameInputSpeedTests.WithheldKeyReleasedAndRepressedSameFrameIsNotSwallowed`, `SpeedChordArrowReleasedAndRepressedSameFrameIsNotSwallowed`).
   - **Safety:** Line 753 runs *before* `chord && IsArrow` (line 755) and `WithholdPending[source]` (line 762), both of which re-block and clear `_eventKeySawPress`/`_eventKeySawRelease`; `BlockHeld()` and `BlockDirectionalHeld()` run earlier (lines 722, 728, 735) and clear `_eventKeySawRelease`. Because `_sentKeys[scan]` is `false` while blocked, `KeyThisFrame` emits exactly one rising edge with no double press or leak.
2. **Pad `sawRel` + `withholdPad` (`GameInput.cs:1275, 1278, 1287`):**
   - **Real bug?** Yes, two real bugs:
     - `_blockedPads[i].Buttons &= (ushort)~sawRel` (lines 1275, 1287): previously `FilterPad` only masked with `state.Buttons`, dropping a fresh same-frame release + re-press of a withheld pad button. **Failing-first test?** Yes (`WithheldPadButtonReleasedAndRepressedSameFrameIsNotSwallowed`).
     - `ushort unblocked = (ushort)~(_blockedPads[i].Buttons | withholdPad)` (line 1278): previously `unblocked = ~_blockedPads[i].Buttons` failed to block a sub-frame press+release when `WithholdPadButtonUntilReleased` was requested (since `raw.Buttons` bit is `0` at frame end), leaking the withheld press to `subframeRaw`. **Failing-first test?** Missing in `4d1422725`; added in review (`WithholdPadButtonUntilReleasedBlocksSubframePadPress`).
   - **Safety:** `sawRel` clears old blocks before applying new `withholdPad` and `FilterPad`; `unblocked` gates both `repressRaw` and `subframeRaw`; `BlockHeld()`/`BlockDirectionalHeld()` clear `_eventPadSawRelease` before `PadPoll`.
3. **New-keyboard first event (`_eventKeyboard` in `GameInput.OnInputEvent`, `GameInput.cs:72-93`):**
   - **Real bug?** Yes. `InputSystem.onEvent` runs before `InputManager.UpdateState` updates `Keyboard.current` and applies the event, so `if (kb != Keyboard.current) return;` dropped the first state/delta event from a newly active physical or virtual keyboard — losing a first sub-frame tap and leaving `_eventKeyLast` out of sync for a subsequent same-frame release + re-press.
   - **Failing-first test?** Yes (`NonCurrentVirtualKeyboardFirstSubframeTapIsNotDropped`).
   - **Safety:** Ignores disabled keyboards and `OwnKey`s (idle background keyboards and FFXU keys do not clobber `_eventKeyboard`), seeds `_eventKeyLast` from pre-event `key.isPressed` only on a real unwithheld state change, allocates 0 B/frame in steady state, and clears `_eventKeyboard` in `Dispose()`.

- **B333 (`double-input-speed`) & B332 (`auto-input-unfocused`):** All 21 original B333 `GameInputSpeedTests` (0 B/frame allocation, ×1–×16 single-edge counts, capture/HoldAll/PC-menu/chord/withhold gates, `HorizontalListNav`, `Dispose`), B332 `AutoInputRunTests` / `CutsceneSkipAutoInputTests` / `UnfocusedWithAutoInputCancelsInFlightSubframePlayerHold`, and live `--selftest-input-speed` (58/58 checks) remain green and intact.

## 3. Findings & fixes

1. **Stale double-tap text in `GLOSSARY.md` (`7e68966d4`):** `GLOSSARY.md:12` still read ``chosen in the operations menu (`\` twice)``. Updated to ``(`\)``. Re-ran `grep` outside `docs/lanes/`: zero remaining stale double-tap / `\ \` / `\` twice` references.
2. **Missing regression tests for `withholdPad` sub-frame blocking and legacy-bound `\` (`17fe2bc7f`):** Added `GameInputSpeedTests.WithholdPadButtonUntilReleasedBlocksSubframePadPress` (covering `GameInput.cs:1278` `| withholdPad`, which fails before `4d1422725`) and `BackslashNeverReachesGameEvenWithLegacyGameplayBinding` (verifying `\` stays withheld on held presses and sub-frame taps even with a legacy `0x2b` Gameplay binding).

## 4. Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "GameInput|FfxuKeys|OpsCameras|SelfTestInput|Operations|AutoInput"`: **136 passed, 0 failed, 0 skipped**.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-review`, player matching runtime code at `4d1422725`, developer saves only):
  1. `--selftest-ops-cameras=quick --devsave=7 --assume-focus`: **PASS** (`exit 0`, `log-scan: ok` 0 errors; `a tap of \ opened the operations menu`, `a second tap closed it`; `9 s after the save settled, avg 59.9 fps`).
  2. `--selftest-ops-cameras=quick --devsave=7 --assume-focus --fps-cap=8`: **PASS** (`exit 0`, `log-scan: ok` 0 errors; `12 s after the save settled, avg 8.0 fps`, observed `7.5 fps`).
  3. `--selftest-input-speed --devsave=7 --battle=34,0,0 --assume-focus`: **PASS** (`exit 0`, `log-scan: ok` 0 errors; `58 checks passed across speeds [1,4,8,16]`).
  4. `--selftest-resume-control --devsave=7 --assume-focus`: **PASS** (`exit 0`, `log-scan: ok` 0 errors; `the leader walked 44.6 units with Up held for 1 s in the game's camera`).
- Box cleanup: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-review tools/xleft.sh --host x-left clean --all` removed `/data/shared/ffxu-runs/ops-tap-review` (472M); temporary `.scratch/xleft/` and `.scratch/unity-*` logs removed.

## 5. Follow-ups

None.

## 6. Owner check

try in next build: press `\` once in the field to open the operations menu and once again (or Esc / pad B / mouse back / X) to close it, hold `\` to verify no flicker, verify `\` does not open over Esc menu / save screens / room map / F12 / name entry / bug report, and verify Settings › Controls shows Operations menu as fixed `\` and refuses binding `\` to Gameplay or other FFXU actions.
