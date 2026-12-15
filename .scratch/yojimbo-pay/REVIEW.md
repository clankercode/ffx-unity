land with follow-ups
reviewed head 9f5748b1d

# Review of B374 yojimbo-pay

## Summary

Merged `ffxu-dev` (`baf184359`), audited the native ABI/offsets and every C# confirm/input/layout path, verified the lane's tests fail on `ffxu-dev`'s runtime files, fixed three real issues (each in its own commit with fail-before-fix EditMode tests), verified live Pay 1 / mid / Max runs and screenshots in both Remastered and Classic looks, and passed the required native, EditMode and sweep checks.

## Native audit (`ffxu_battle_gil_input`)

- **Offsets verified against `upstream/ffx-rust`** (`ffx_system::tolib::bridge::gil`, `init_gil_input` `0x008a2030`, `wait_btl_win_input_gil` `0x008a87d0`, `btl::set_callback` `0x008a0de0`):
  - `TOP_DIGIT = 0x0134_0456` (`rec + 2`, `i16`), `DIGIT = 0x0134_0458` (`rec + 4`, `i16`), `OWNED = 0x0134_045c` (`+8`, `i32`), `MOST = 0x0134_0460` (`+0xc`, `i32`), `AMOUNT = 0x0134_0464` (`+0x10`, `i32`), `LEFT = 0x0134_0468` (`+0x14`, `i32`).
- **Safety when closed / out of range:** Outside battle (`STATUS == 0`) or battle ending (`STATUS >= 2`), `View.gil` is `None`. While open, `gil_input` requires `list.kind != 1`, `list.window` in `[0x15, 0x16]`, `0 <= top <= 8`, and `0 <= digit <= top`. `TOInitGilInput` runs synchronously inside `TOBtlSetNextAction -> TOBtlSetCommand -> TOBtlSetCallback`, and exit clears `BTL_ACTION_DEPTH` or advances to target pick (`kind == 1`) synchronously, so there is no uninitialized or lingering stale read.
- **ABI agreement:** `native/include/ffx_unity_battle.h`, `native/ffx-unity-core/src/abi/battle.rs`, and `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Battle.cs` agree on signature, calling convention, 8-word layout, return codes (`1` open, `0` closed/no game, `-1` bad buffer), `EntryPointNotFoundException` fallback, and IL2CPP safety. Kept separate from `"FXBV"` bytes so no `FXBV` layout/version change was needed. `nm -D` confirms `ffxu_battle_gil_input` is exported in the installed `libffx_unity_core.so`.

## Findings and fixes

1. **Confirm-in-flight double fire, ×2/×3 speed tap-queuing race, and Back-tab / stick cancellation (`c38642a10`):**
   - `GilPanel.Walk` called `Cancel()` immediately after queuing `Confirm`, leaving no lock against a double-click on `Pay`/`Bribe` before the game closed the gil window (for Bribe `0x15`, a second queued Confirm would immediately confirm the target pick).
   - `Walk` gated taps only on `unchecked(update - _sentAt) < 4`, without checking `GameInput.IsScanTapBusy`. At ×2/×3 speed or across a 4-update frame jump between `Ui.LateUpdate` and `GameHost.Update`, it could double-queue an arrow tap or queue `Confirm` while an arrow tap was still queued (and `TOWaitBtlWinInputGil` applies `Up`/`Down` before `0x20` Confirm in the same update, confirming a wrong amount).
   - Clicking `BattleMenuView`'s `‹ Back` tab did not cancel `_gil`, `GilPanel.Cancel()` did not reset `_aimPlace`/`_seen*`, and stick / mouse-back presses did not cancel a walk.
   - **Fix (`c38642a10`):** Added `ConfirmLocked` / `AnyConfirmLocked` (cleared on `Hide()`, command change, or 1.5 s timeout), `AnyWalkTapBusy` waiting on `host.IsScanTapBusy` for all walk keys plus `e.Amount == _shown.Amount` before confirming, `‹ Back` tab cancellation, and stick/mouse-back walk cancellation.
   - **Fail-before-fix tests (`GilEntryTests`):** `SecondConfirmWhileFirstIsInFlightIsIgnoredUntilReopen` (2 vs 1), `WalkDoesNotDoubleQueueArrowsWhenUpdatesJumpAtHighSpeed` (2 vs 1), `WalkDoesNotConfirmWhileAnArrowTapIsStillBusyInGameInput` (3 vs 2), plus `BribeAndSpareChangeWalkAndConfirmOnlyAboveZero` (Bribe `0x15` and Spare Change capped at 100,000). All failed before and pass after.

2. **1-frame stale `GuardGilInput`, leaked `SuppressGameMouse`, and held-Confirm / in-flight-tap guard (`ba8a50152`):**
   - `GameHost.Update` (`DefaultExecutionOrder(-1000)`) called `BattleMenuView.GuardGilInput()` before `Ui.LateUpdate` (`DefaultExecutionOrder(100)`) refreshed `BattleData.Shared`. On the exact frame the gil window opened or stepped `1 -> 0`, `GuardGilInput` read the previous frame's state, letting a same-frame Confirm hit 0 gil.
   - `GuardGilInput` set `GameInput.SuppressGameMouse = true` while open and returned `false` without clearing it on close, battle end, flee, or blocked input (relying on `FieldMenuView.SyncHorizontalNav` to clear it).
   - `GuardGilInput` did not withhold a player key/pad Confirm while a mouse Confirm or walk tap was in flight, nor a Confirm held across an unpause/open boundary or pressed on a non-current gamepad.
   - **Fix (`ba8a50152`):** `GuardGilInput(game, View.Current, inputBlocked, _input.IsScanTapBusy)` now reads native `ffxu_battle_gil_input` directly (zero 1-frame lag), tracks its own `_gilSuppressedMouse` flag so it clears `SuppressGameMouse` immediately on close / battle end / flee / `inputBlocked` without clobbering Sphere Grid's suppression outside battle, and withholds pressed/held Confirm across keyboard and all connected gamepads (`GameInput.WithholdHeldConfirm`) at 0 gil or while a walk/Confirm tap is in flight.
   - **Holding Confirm at 0 does not trap the player:** Only the Confirm key/pad button is blocked until released (`_blockedKeys[source]` / `_blockedPads`); Up/Down/Left/Right arrows, Cancel (`X`/East/Back), and panel buttons all continue to reach the game while Confirm is held.
   - **Fail-before-fix tests (`GilEntryTests`):** `GuardGilInputClearsMouseSuppressionWhenWindowClosesOrBattleEnds` and `GuardGilInputWithholdsConfirmAtZeroAndWhileConfirmLockedWithoutTrappingPlayer` (failed before; pass after).

3. **1-frame `"How much?"` help-box overlap on gil entry open/reopen (`9f5748b1d`):**
   - When the panel switched to the taller gil entry, `PlaceHelp()` read the pre-layout command-menu height and painted `"How much?"` over `"Yojimbo / Gil"` for one frame (noted in `REPORT.md` as `shots7/gil-04`).
   - **Fix (`9f5748b1d`):** Hide `_helpBox` on the gil entry's opening frame (`_gilHelpWaitLayout`) until `_panel`'s `GeometryChangedEvent` (`OnPanelGeometryChanged`) or next frame's `Place()` lays it out cleanly above the panel.
   - **Fail-before-fix test (`GilEntryTests`):** `GilOpenHidesHelpBoxUntilPanelLayoutSettles` (failed with `Visible` vs `Hidden` before; passes after). Verified visually on live `reopen-0.png` in both looks: zero overlap.

## Class & field number entry

- **Bribe (`0x15`, `0x3121`) & Spare Change (`0x15`, `0x3121`, `Most = 100_000`):** Verified in native unit test (`the_gil_window_carries_its_digits_amount_and_most`) and EditMode (`BribeAndSpareChangeWalkAndConfirmOnlyAboveZero`). No front-line party member in developer save 109 knows Bribe, so live Bribe remains a follow-up (see below).
- **Field number entry (`TOFuncPadMessageInputValue`):** Lane does not touch `MessageView` or field input; `GuardGilInput` checks `s.World.Battle` and is a no-op on the field, so field number entry (keys/pad via B47) is unaffected.

## Fail-before-fix check against `ffxu-dev`

- Reverted the lane's Unity runtime files to `ffxu-dev` in a scratch commit and ran `tools/unity.sh test EditMode GilEntryTests`: failed to compile with `error CS0246: The type or namespace name 'GilEntry' could not be found` (exit 6); restored branch afterward.

## Checks

- `tools/native.sh clippy`: ok (0 warnings).
- `tools/native.sh test linux -p ffx-unity-core battle`: 70 unit tests + integration battle tests passed, 0 failed, 0 skipped.
- `tools/native.sh build linux` + `tools/native.sh install-unity linux`: built and installed `libffx_unity_core.so` (`nm -D` confirms `ffxu_battle_gil_input`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "GilEntry|BattleMenu|MessageView|NumberEntry|Bribe|Battle"`: 327/327 passed, 0 failed, 0 skipped (20/20 in `GilEntryTests`).
- `tools/unity.sh test EditMode "GameInputSpeedTests|FieldMenuPagesTests"`: passed (exit 0).
- `tools/unity.sh test EditMode SelfTestRetapGuard` (in earlier wider run): passed.
- Live `--selftest-gil` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay-review`, devsave 109, `--battle=34,0,0 --party=01000405ff020306 --assume-focus`):
  - **Remastered (`x-boss --headless`, `--look=remastered`):**
    - `Stray`: PASS (stray Enter at 0 held back, entry stayed open at 0).
    - `Keys`: PASS (shown 1, game took 1: `464275 -> 464274`).
    - `Mouse`: PASS (shown 1234, game took 1234: `464274 -> 463040`).
    - `Max` (`--gil-start=Max`): PASS (shown 464275, game took 464275: `464275 -> 0`, 6 walk taps, exit 0, 0 log errors).
  - **Classic (`x-left --headless`, `--look=classic`):**
    - `Stray`: PASS (stray Enter at 0 held back).
    - `Keys`: PASS (shown 1, game took 1: `464275 -> 464274`).
    - `Mouse`: PASS (shown 1234, game took 1234: `464274 -> 463040`).
    - `Max` (`--gil-start=Max`): PASS (shown 464275, game took 464275: `464275 -> 0`, 6 walk taps, exit 0, 0 log errors).
- **Pictures inspected** (kept in `.scratch/yojimbo-pay/review-shots/{remastered,classic}/`, 9.4 MB):
  - `pay-1.png` (`0 0 0 0 0 [1] gil`, `After 464274`), `reopen-0.png` (`0 0 0 0 0 [0] gil`, dimmed `Pay`, 0-gil warning, `"How much?"` cleanly above panel with zero overlap), `mid-1234.png` (`0 0 1 2 3 [4] gil`, `After 463040`), `max-464275.png` (`[4] 6 4 2 7 5 gil`, `After 0`) in both Remastered and Classic styles.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay-review tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, exact map/update matches, worst mean RGB diff 9.225/255 (`7: 9.225`, `15: 6.893`, `27: 6.681`).
- `python3 -I tools/check-privacy.py`: clean.
- Cleaned `/data/shared/ffxu-runs/yojimbo-pay-review` on both `x-left` and `x-boss` (`clean --all`).

## Follow-ups

1. **Field number entry mouse controls:** `TOFuncPadMessageInputValue` (O'aka, Yojimbo hire at `nagi0600`) works via keyboard/pad (B47) and is unaffected by this lane, but still lacks mouse digit controls.
2. **Live Bribe (`0x15`) / Spare Change (`0x3024`) verification & Spare Change button label:** Tested in native and EditMode; no developer save currently has Bribe learned on a front-line party member for a live run, and Spare Change shares `0x3121` so its Confirm button currently reads `"Bribe"` (distinguishing parent command `w+0xc == 0x3024` would let it read `"Spare Change"` / `"Throw"`).
3. **`GilSelfTest` post-win battle reload:** When Yojimbo wins the battle on the `Mouse` round, reloading devsave 109 and requesting a second battle in the same room hits `err no battle after 600 updates`, requiring `--gil-start=Max` to run `Max` separately.
