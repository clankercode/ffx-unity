land
reviewed head 97696613b

# Review of B359 hold-repeat

Merged `ffxu-dev` into `lane/hold-repeat` (`a95d26e2d`), audited all native hooks against `upstream/ffx-rust` and B333 (`20786ae5e`), audited `MenuRepeat.cs`, every migrated FFXU menu, settings/CLI/defaults, allocations, and virtual-clock isolation, fixed three real bugs found during review (each in its own commit with a test that failed before the fix), and ran all native, EditMode, live, and sweep checks.

## Findings & Fixes

1. **`InputManagerPacer` stale initial-press double-trigger & missing `InputManager_ClearHoldTimers` hook** — fixed in `75669ed3a`
   - *Finding*: `InputManagerPacer::on_update` latched fresh press edges (`trg`) into `pending_rep`. Callers that short-circuit `inputIsRepButton` on frame 0 (such as `TOBtlGetChangePad` when `repeat_at & 0x4000 != 0`) left the bit pending, causing `Virtuos::InputManager::isRepButton` (`0x0063_13a0`) to return `true` ~33 ms later on frame 1 (double step on a single tap). Also `InputManager_ClearHoldTimers` (`0x0063_1270`) was not hooked when the game resets hold timers.
   - *Fix*: Evaluate due repeats on demand inside `consume_is_rep` (matching FFX's original `InputManager_UpdateHoldTimers` / `isRepButton` split) and hook `InputManager_ClearHoldTimers` (`0x0063_1270`, real clock only) to reset `InputManagerPacer`.
   - *Test (failed before, passes after)*: `input_timing::tests::input_manager_pacer_does_not_double_fire_when_press_tick_was_short_circuited`.

2. **`TOGetPadStatus` hold timer advanced across `ctrl == 0` gaps & dummy controller guard** — fixed in `9240af10e`
   - *Finding*: B333's `ToPadTracker::record_inactive` froze `TO_PAD_ACC` while `g_TOPadGetCtrl == 0` so holding Confirm/Down across a ≥200 ms menu transition or animation would not fire `rep` on the first active tick. B359's `RepeatPacer16::note_inactive` kept `started_at`/`next_at` unshifted, causing `rep` to fire immediately on return to `ctrl == 1`. Also `to_menu_get_pad_status_hook` and `cut_short_list_scroll` ran without resetting/skipping under `TkMenuGetDummyControlerFlag == 1` (scripted tutorials).
   - *Fix*: Shift active `RepeatPacer16` channels across `ctrl == 0` gaps inside `note_inactive`/`step_mask`, reset `to_menu_pacer` when dummy controller owns input, and skip `cut_short_list_scroll` during dummy-controller playback. Added native tests for orthogonal multi-axis taps (`RepeatPacer16` + `InputManagerPacer`) and `TkMenuListWindowCtrl` scroll cut-short bounds, reversal, and short lists (`count < visible`).
   - *Test (failed before, passes after)*: `input_timing::tests::confirm_held_across_long_ctrl_zero_gap_does_not_fire_repeat_on_return`.

3. **C# `PauseView` / `Ui.NavigateSaves` / `Ui.ReadStoppedKeys` swallowed orthogonal taps and same-frame release+repress** — fixed in `11fa41528`
   - *Finding*: Collapsing 4-way input to one scalar `heldDir` and gating `wasPressedThisFrame` on `heldDir == 0` swallowed a tap on another axis while holding a direction (e.g., tapping Right while holding Down in Settings), and ignored a release+repress of the same key within one poll.
   - *Fix*: Added zero-allocation `MenuRepeatDirections` (4 orthogonal inline `MenuRepeatState` channels) plus `GameInput.HeldPadDirMask` / `FreshPadDirMask`, migrated `PauseView`, `Ui.NavigateSaves`, and `Ui.ReadStoppedKeys`, and added EditMode tests for orthogonal taps, releasing the tapped axis without re-triggering the held axis, same-frame release+repress, active-tick 0 B allocations, and old `settings.json` defaulting to `Fast`.
   - *Test (failed before, passes after)*: `MenuHoldRepeatTests.PauseViewTapOnOtherAxisWhileHoldingDirectionIsNotSwallowed`.

4. **Multi-enemy battle targets and ×4 field walk coverage in `HoldRepeatSelfTest`** — committed in `97696613b`
   - *Finding*: `HoldRepeatSelfTest` hardcoded battle `34,0,0` (1 enemy), leaving `battle-target` with 0 cursor steps.
   - *Fix*: Defaulted to `3,0,0` (3 enemies) with `--battle=F,G,N` override and camera-axis detection (`Down` vs `Right` per `TOBtlGetTargetPad` kind), and added `--hold-repeat-walk` to verify continuous field walking at ×4.

## Audit Checklist Summary

- **Root cause & non-menu callers**: Verified against B333 (`20786ae5e`) and `upstream/ffx-rust`. Every hooked function (`Pad_RepeatButton`, `TOMenuGetPadStatus`, `TOGetPadStatus`, `AbmapReadPad`, `InputManager_*`, and the 3 list controllers) only governs repeat words / menu list scroll timers; field walking (held/stick), battle CTB timing, mini-games, blitzball play, airship search map, and Name Entry keyboard typing are unaffected.
- **`TkMenuListWindowCtrl` scroll cut-short**: Verified across all 3 list controllers (`TkMenuListWindowCtrl`, `TkMn2CtrlSelItemsWindow`, `MenuItem_ListWindowCtrl`). In 1-row scroll states (`9`/`0xd`, `5`/`9`, `0xb`/`0xf`), `top == target` is already updated and `cursor` is already updated; snapping `w + 0x46` settles inside the same call before returning so rendering never sees a desynced row, never skips an item, clamps cleanly at top/bottom, and is a no-op on short lists (`count < visible`).
- **Virtual clock / sweep / replays**: Every hook checks `exec.shared().clock.is_real()` and passes straight through on the virtual clock.
- **Setting & thread safety**: `Settings › Controls › Menu repeat speed` (`Normal` / `Fast` [default] / `Fastest`, `PcMenuChoiceRow`) looks clean in `.scratch/hold-repeat/controls-page.png`, defaults to `Fast` on both new and old `settings.json`, applies live, is beaten by `--menu-repeat=` without overwriting saved prefs, and uses lock-free `AtomicU8` (`Ordering::Relaxed`) across native threads.
- **Cost**: `MenuRepeatState` and `MenuRepeatDirections` are 0 B/frame (proven by `Allocations.Least` on both idle and repeating ticks); native hooks use fixed-size arrays with zero heap allocation and negligible per-frame overhead.

## Checks Run

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS** (`ffx-unity-core`: 681 unit tests passed, 0 failed; `ffx-import`: 72 passed; all integration tests passed; 0 game-gated skipped).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Input|Menu|Shop|FieldMenu|Options|Repeat|Operations|FfxuKeysTests"`: **PASS** (**394/394 passed**, 0 failed, 0 skipped).
- `tools/unity.sh build linux64`: **PASS** (`Succeeded (0 errors)`, SHA-256 verified matching installed `libffx_unity_core.so`).
- Live `--selftest-hold-repeat --hold-repeat-walk --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1 --battle=3,0,0 --assume-focus` on `x-boss`: **PASS** (20 measurements, 0 exceptions):
  - `field-walk x4 1.2s`: `dist=55.29`, `moved_frames=94` (`OK`, walking unchanged).
  - `shop-buy`: ×1 `200.0 ms`, `13.14 Hz` (11 rows in `0.92 s`); ×4 `200.3 ms`, `13.39 Hz` (11 rows in `0.90 s`); ×8 tap `delta=1 OK`.
  - `items`: ×1 `196.4 ms`, `13.74 → 26.74 Hz` (38 steps); ×4 `206.6 ms`, `14.08 → 26.61 Hz` (39 steps); ×8 tap `delta=2 OK`.
  - `abilities`: ×1 `200.0 ms`, `13.33 Hz`; ×4 `200.7 ms`, `13.28 Hz`.
  - `sphere-grid-list`: ×1 `200.2 ms`, `8.57 → 10.00 Hz` (13 rows); ×4 `212.5 ms`, `14.08 Hz` (13 rows).
  - `settings` & `name-entry`: ×1/×4 `~200–206 ms`, `14.5 → 26.7 Hz` (39 steps).
  - `battle-cmd`: ×1/×4 `200.0 ms`, ×8 tap `delta=1 OK`.
  - `battle-target` (3 enemies, `3,0,0`): ×1 `202.9 ms`, `13.67 → 26.87 Hz` (38 steps); ×4 `206.7 ms`, `13.95 → 26.78 Hz` (39 steps).
- Live `--selftest-input-speed --devsave=7 --assume-focus` on `x-boss`: **PASS** (**58/58 checks passed** across ×1/×4/×8/×16, kb/pad/stick/tap/click, 0 exceptions).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat-review tools/xleft.sh --host x-left sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 exact map/update matches; median/worst mean RGB diff 6.891 / 9.372`).
- Cleaned remote boxes (`--host x-left clean --all`, `--host x-boss clean --all`) and temporary `.scratch/` logs; kept `.scratch/hold-repeat/{controls-page.png,shop-hold.mp4}` cited by `REPORT.md`.

## Follow-ups

None blocking.

## Owner-check line

**Holding Up/Down in menus scrolls smoothly and accelerates without breaking single taps or walking** (B359 hold-repeat, `97696613b`). Open a shop, Items, Settings, or a multi-enemy battle at ×1 and ×4, hold a direction for 2 s (repeats start at ~200 ms, accelerate to ×2 after ~0.9 s, and match across ×1 and ×4), tap once at ×8 (moves exact 1 row even while holding another axis), walk on the field at ×4, and toggle Settings › Controls › **Menu repeat speed** (`Normal` / `Fast` / `Fastest`) live.
