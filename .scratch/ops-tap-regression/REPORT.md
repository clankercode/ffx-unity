ready 4d1422725

# B343 ops-tap-regression

## Cause

### 1. Why release 180's `cameras` check failed twice on `x-left`
Inspecting both failing release-180 logs (`.scratch/ops-tap-regression/release-180-cameras.log` and the retry log) and reproducing on `HEAD` (`19389862e`) showed that neither B332 (`722087ebd`) nor B333 (`20786ae5e`) broke `\` at normal FPS: at `19389862e`, `--selftest-ops-cameras=quick --devsave=7 --assume-focus` passed on quiet `x-boss` (59.9 fps), quiet `x-left` (59.7 fps), and 3-way concurrent `release.sh` load on `x-left` (`cameras` + `smoke` + `overdrive`, 50.0 fps avg).

Both failing release-180 runs hit severe box contention on `x-left` right during room settle: `bsil00` foliage setup ran 31 frames in 3628.2 ms (**8.5 fps**, ~117 ms/frame) in run 1 and 26 frames in 5253.0 ms (**5.0 fps**, ~202 ms/frame) in run 2, timing out the 2.0 s foliage reveal hold right when `OpsCamerasQuickTest` ran `SelfTestInput.DoubleTapAndWait(Key.Backslash)`. Because `SelfTestInput.DoubleTap` required at least 4 frames between Tap 1 and Tap 2, any frame rate below **11.4 fps** (`4 * dt > 0.35 s`) pushed the two presses outside `DoubleTap.DefaultWindow` (0.35 s), causing `ffx selftest ops-cameras-quick: FAIL a double tap of \ opened the operations menu`.

Reproduced deterministically on `x-boss` at `19389862e`:
- `--selftest-ops-cameras=quick --devsave=7 --assume-focus --fps-cap=12`: PASS
- `--selftest-ops-cameras=quick --devsave=7 --assume-focus --fps-cap=10` (observed 9.2 fps): FAIL with the exact release-180 verdict `ffx selftest ops-cameras-quick: FAIL a double tap of \ opened the operations menu`.

### 2. Three real standalone bugs found in B333's `GameInput.cs` (`20786ae5e`)
Auditing B333's `InputSystem.onEvent` and key/pad withhold paths surfaced three real bugs (all verified RED before fixing in EditMode: 21 passed, 3 failed):
1. **Stale `_blockedKeys[source]` on same-frame release + re-press:** `GameInput.Poll` cleared `_blockedKeys[source]` only via `_blockedKeys[source] &= key.isPressed`. If a withheld/blocked key (`WithholdUntilReleased`, `WithholdConfirmPress`, `SpeedChord`, `BlockHeldInput`) was released and pressed again in the same frame, `key.isPressed` remained true at frame end and swallowed the fresh press.
2. **Same stale block bug on gamepad buttons (`GameInput.PadPoll`):** `_blockedPads[i].Buttons` did not clear bits that saw a release (`sawRel`) during the frame, and newly requested `withholdPad` bits were not excluded from `unblocked` for sub-frame presses.
3. **Dropped first event from a newly active keyboard (`GameInput.OnInputEvent`):** `if (kb != Keyboard.current) return;` dropped the first state/delta event from a newly active physical or virtual keyboard because `InputSystem.onEvent` fires *before* `InputManager.ProcessEvent` updates `Keyboard.current`.

## Fix

Per the owner's note (`.scratch/ops-tap-regression/NOTE-single-tap.md`), dropped the `\` double tap completely and switched `\` to a single-tap fixed FFXU key, while keeping the three standalone B333 `GameInput` bug fixes:

- **Single-tap `\` (`FfxuKeys.cs`, `OperationsMenu.cs`, `OperationRows.cs`):**
  - Made `Key.Backslash` (`0x2b`) a fixed withheld FFXU key in `FfxuKeys` (`Fixed`, `Reserved`, `FixedWithheld`, `FixedKeys`, display `"\\"`), so `\` never reaches the game and cannot be bound to Gameplay or mod actions.
  - Updated `OperationsMenu.Update()` to open/close on a single `FfxuKeys.Pressed(keys, FfxuAction.OperationsMenu)` press, keeping the same `TapCounts(...)` + `FfxuKeys.PressedFree(...)` guards (name entry, Esc menu, save screens, room map, F12, other captors, bug report box) and keeping Esc / pad B / mouse back / X close behavior and release-until-unheld capture intact.
  - Removed `DoubleTap` from `OperationRows.cs` and removed the now-unused `GameInput.WithholdUntilReleased(BackslashScan)` call.
  - Updated the debug launcher label to `"Operations menu (\\)"` and panel help line to `"[\\] or [Esc] Close"`.
- **Standalone `GameInput.cs` fixes (kept):**
  - Clear `_blockedKeys[source]` when `_eventKeySawRelease[source]` is true before applying `SpeedChord` or `WithholdPending` for the current frame.
  - Clear `_blockedPads[i].Buttons` on same-frame `sawRel` and exclude `withholdPad` from `unblocked` in `PadPoll`.
  - Track the active enabled keyboard (`_eventKeyboard`, cleared in `Dispose()`) in `OnInputEvent`, switching only when an unwithheld key actually changes state against `key.isPressed` (still the exact pre-event state when `onEvent` fires).
- **Self-tests, unit tests, and docs:**
  - Removed `SelfTestInput.DoubleTap` and `SelfTestInput.DoubleTapAndWait`.
  - Updated `OpsCamerasQuickTest`, `OpsCamerasTest` (merging stages 1 & 2 into single-tap open/close asserting `PressesSent[BackslashScan]` delta == 0), and `OpsLayoutTest` to use `TapAndWait(Key.Backslash, ...)`.
  - Updated `docs/dev-tools.md`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/README.md`, `DebugLauncher.cs`, and `ClickToMoveSelfTest.cs` to remove all stale double-tap / `\ \` text (`grep` verified zero remaining outside historical `docs/lanes/`).
  - Updated `OpsCamerasTests.cs`, `FfxuKeysTests.cs`, `SelfTestInputTests.cs`, and added 5 regression/census tests in `GameInputSpeedTests.cs`.

Why C# (not Lua): these changes live in `GameInput` (`InputSystem.onEvent` + per-frame 0-alloc poll), `FfxuKeys` (engine withhold/conflict table), `OperationsMenu`, and `SelfTestInput`; Lua mods have no access to `InputSystem.onEvent` or engine key withholding.

## Class Census

Checked all FFXU hotkeys and all `GameInput` withhold/block paths:
- **FFXU withheld hotkeys:** `Escape`, `Backslash` (`\`), `Backquote` (`~`), `LeftBracket` (`[`), `RightBracket` (`]`), `F6`, `F7`, `F8`, `F9`, `F10`, `F11`, `F12`, `Minus` (`-`), `M`, `Period` (`.`), `Insert`. All are skipped by `GameInput.OwnKey`, never reach the game, remain visible to FFXU readers regardless of `GameInput` event/block state, and unblock cleanly on a later-frame press in `FfxuKeys.IsKeyBlocked` (covered by `GameInputSpeedTests.FfxuHotkeysAreNeverSwallowedByGameInputEventPathOrStaleBlocks`).
- **Non-`OwnKey` withhold/block paths:** `WithholdUntilReleased` / `WithholdConfirmPress` / `WithholdPadButtonUntilReleased` / `SpeedChord` / `BlockHeldInput` (used by `OverdrivePage`, `PartyPickerView`, `CloisterView`, `IntroSkipHint`, `SphereGridView`, `PauseView` Ctrl+Shift+Arrows, and overlay close guards). All flow through `GameInput.Poll` / `PadPoll` and are covered by the `_blockedKeys` / `_blockedPads` same-frame release fixes and new EditMode tests.

## Tests

- **RED before `GameInput` fix:** `21 passed, 3 failed` on `GameInputSpeedTests` (new tests failed on same-frame withheld key re-press, same-frame withheld pad button re-press, and first tap on a non-current virtual keyboard).
- **GREEN after final edits:**
  - `tools/unity.sh check`: `FFXU compile ok`
  - `tools/unity.sh test EditMode "GameInput|SelfTestInput|SelfTestRetap|Operations|Ops|InputSpeed|AutoInput|FfxuKeys"`: **147 passed, 0 failed, 0 skipped**
  - `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`
  - `python3 -I tools/check-privacy.py`: `privacy: clean`

## Live Results

All live runs used the freshly built player (`4d1422725` working tree) synced to `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-regression`:

1. **`x-left` release check (`--headless --fresh -- --selftest-ops-cameras=quick --devsave=7 --assume-focus`):**
   - `exit 0`, `log-scan: ok` (0 exception/error lines)
   - `ffx selftest ops-cameras-quick: ok   a tap of \ opened the operations menu`
   - `ffx selftest ops-cameras-quick: ok   a second tap closed it`
   - `ffx selftest: PASS (selftest-ops-cameras=quick: the operations menu, Free, Third and First person, each once (9 s after the save settled, avg 59.3 fps))`
2. **`x-left` B333 input-speed check (`--headless -- --selftest-input-speed --devsave=7 --battle=34,0,0 --assume-focus`):**
   - `exit 0`, `log-scan: ok` (0 exception/error lines)
   - `ffx selftest: PASS (selftest-input-speed: 58 checks passed across speeds [1,4,8,16])`
3. **`x-left` resume-control check (`--headless -- --selftest-resume-control --devsave=7 --assume-focus`):**
   - `exit 0`, `log-scan: ok` (0 exception/error lines)
   - `ffx selftest: PASS (selftest-resume-control: the leader walked 44.6 units with Up held for 1 s in the game's camera)`
4. **`x-boss` slow-FPS verification (`--headless -- --selftest-ops-cameras=quick --devsave=7 --assume-focus --fps-cap=5`):**
   - `exit 0`, `log-scan: ok` (0 exception/error lines)
   - `ffx selftest: PASS (selftest-ops-cameras=quick: the operations menu, Free, Third and First person, each once (13 s after the save settled, avg 5.0 fps))` (observed 4.9 fps — proves the former 10 fps / 5 fps failure mode is gone)
5. **`x-left` exact sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-regression tools/xleft.sh --host x-left sweep 7 15 27`):**
   - `7: PASS, checkpoint matched=True, mean=9.367, 22.9 s`
   - `15: PASS, checkpoint matched=True, mean=6.889, 24.1 s`
   - `27: PASS, checkpoint matched=True, mean=6.681, 20.9 s`
   - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.889 / 9.367 (0–255).`

## Cleanup & Leftovers

- Cleaned both boxes: `tools/xleft.sh --host x-left clean --all` and `tools/xleft.sh --host x-boss clean --all` removed `/data/shared/ffxu-runs/ops-tap-regression` on both hosts.
- Restored Unity re-saved settings assets (`Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset`, `unity/FFXUnity/Packages/`).
- Removed temporary local scratch logs (`.scratch/xleft/`, `.scratch/sweep/`, `.scratch/unity-*.log*`, `.scratch/unity-EditMode.*.xml`).
- No background jobs left running; working tree clean after committing `REPORT.md`.
