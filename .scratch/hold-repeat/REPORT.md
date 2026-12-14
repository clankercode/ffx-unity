ready c389b285f

# B359 hold-repeat: unified menu directional hold-repeat pacing

## Summary

Holding Up/Down in menus felt sluggish after B333 (`20786ae5e`, `double-input-speed`) because moving FFX's repeat timers onto an unscaled wall clock eliminated the 4× speed-up players had been relying on at ×4, exposing FFX's slow vanilla field repeat (`400 ms` delay, `6.0 Hz`), native 5–10 frame list-scroll animations that dropped repeats at ×1, and FFXU's own menus having zero hold-repeat (Settings, Save/Load) or scattered per-menu constants.

This lane replaces every native and FFXU repeat timer with **one shared real-time rule** with long-hold acceleration, cuts short native 1-row list scroll animations when a vertical repeat arrives (real clock only), preserves B333's single-tap invariance across ×1–×16, and adds **Settings › Controls › Menu repeat speed** (`Normal` / `Fast` [default] / `Fastest`, button row, live-applied and persisted, `--menu-repeat=normal|fast|fastest`).

## Measured Table (2.0 s scripted Down hold)

All live runs used `--selftest-hold-repeat` on `devsave=82` (Monster Arena item shop `--shop-warp=307 --shop-actor=8241 --shop-choice=1`, Items, Abilities, Sphere Grid list, Settings › Graphics, Name entry grid, Battle `34,0,0`), plus `--selftest-input-speed` on `devsave=7` and native harness measurements for `Pad_RepeatButton`, `TOGetPadStatus`, `AbmapReadPad`, and `TkMenuListWindowCtrl`.

| Menu kind | Speed | Before B333 (`20786ae5e^1`) | HEAD (`2188b560d`) | After fix (`c389b285f`, default `Fast`) |
| --- | --- | --- | --- | --- |
| **Shop buy list** (12 items) | ×1 | `400 ms` delay · `6.0 Hz` · 11 rows in `1.96 s` | `400 ms` delay · `6.0 Hz` · 11 rows in `1.96 s` | **`200 ms` delay · `13.2 Hz` · 11 rows in `0.93 s`** |
| **Shop buy list** (12 items) | ×4 | `106 ms` delay · `22.7 Hz` · 11 rows in `0.57 s` *(×8 tap = 4 rows FAIL)* | `406 ms` delay · `6.0 Hz` · 11 rows in `1.96 s` *(×8 tap = 1 row OK)* | **`200 ms` delay · `13.3 Hz` · 11 rows in `0.90 s`** *(×8 tap = 1 row OK)* |
| **Items** (112 slots / 56 rows) | ×1 | `400 ms` delay · `5.8 Hz` · **11 rows** in 2.0 s | `402 ms` delay · `5.8 Hz` · **11 rows** in 2.0 s | **`200 ms` delay · `13.7 → 26.8 Hz` · 38 rows** in 2.0 s |
| **Items** (112 slots / 56 rows) | ×4 | `~100 ms` delay · `~23 Hz` (4× game-time) | `406 ms` delay · `5.8 Hz` · **11 rows** in 2.0 s | **`206 ms` delay · `14.0 → 26.9 Hz` · 39 rows** in 2.0 s *(×8 tap = 1 row OK)* |
| **Abilities** (17 entries / 9 rows) | ×1 | `400 ms` delay · `6.0 Hz` · 8 rows in `1.44 s` | `402 ms` delay · `6.0 Hz` · 8 rows in `1.44 s` | **`200 ms` delay · `13.3 Hz` · 8 rows in `0.70 s`** |
| **Abilities** (17 entries / 9 rows) | ×4 | `~100 ms` delay · `~23 Hz` (4× game-time) | `404 ms` delay · `5.9 Hz` · 8 rows in `1.46 s` | **`201 ms` delay · `13.3 Hz` · 8 rows in `0.68 s`** |
| **Equipment** (`TkMenuListWindowCtrl` + `Pad_RepeatButton`) | ×1 | `400 ms` delay · `3–6 Hz` (10-frame scroll drops `rep`; harness: 12 rows/2 s at 15 Hz input) | `400 ms` delay · `3–6 Hz` (same at ×1) | **`200 ms` delay · `13.3 → 26.7 Hz`** (scroll cut-short prevents dropped `rep`; harness: ≥26 rows) |
| **Equipment** (`TkMenuListWindowCtrl` + `Pad_RepeatButton`) | ×4 | `~100 ms` delay · `~22 Hz` (4× game-time) | `400 ms` delay · `6.0 Hz` (no accel) | **`200 ms` delay · `13.3 → 26.7 Hz`** (speed-invariant) |
| **Sphere Grid list** (14 items) | ×1 | `200 ms` delay · `10.0 Hz` · 13 rows in `1.37 s` | `232 ms` delay · `10.5 Hz` · 13 rows in `1.37 s` | **`200 ms` delay · `8.6 → 10.0 Hz` · 13 rows in `1.48 s`** *(native 3-frame slide at ×1)* |
| **Sphere Grid list** (14 items) | ×4 | `~50 ms` delay · `~40 Hz` (4× frame-counted) | `203 ms` delay · `10.0 Hz` · 13 rows in `1.32 s` | **`206 ms` delay · `13.9 Hz` · 13 rows in `1.03 s`** *(×8 tap = 1 row OK)* |
| **Settings** (`PauseView` / `OptionsPanel`, 24 rows) | ×1 / ×4 | **None** (`wasPressedThisFrame` only · 1 row in 2.0 s · `0 Hz`) | **None** (`wasPressedThisFrame` only · 1 row in 2.0 s · `0 Hz`) | **`201 ms` delay · `14.5 → 26.7 Hz` · 39 rows** in 2.0 s |
| **Name entry grid** (`NameEntryView`, 48 keys) | ×1 / ×4 | `350 ms` delay · `11.1 Hz` · ~19 rows in 2.0 s (no accel) | `350 ms` delay · `11.1 Hz` · ~19 rows in 2.0 s (no accel) | **`201 ms` delay · `14.5 → 26.7 Hz` · 39 rows** in 2.0 s |
| **Battle command / target lists** (`TOGetPadStatus`) | ×1 | `233 ms` delay · `10.0 Hz` (`7–9/s` in 1.0 s, no accel) | `233 ms` delay · `10.0 Hz` (`7–9/s` in 1.0 s, no accel) | **`200 ms` delay (`233 ms` 30 Hz quant) · `13.3 → 26.7 Hz`** (`13/s` in 1.0 s) |
| **Battle command / target lists** (`TOGetPadStatus`) | ×4 | `~58 ms` delay · `~40 Hz` (`35+/s` in 1.0 s) | `245 ms` delay · `10.0 Hz` (`7–9/s` in 1.0 s, no accel) | **`188 ms` delay · `13.3 → 26.7 Hz`** (`13/s` in 1.0 s; ×8/×16 tap = 1 row OK) |

*Note on Equipment & Battle target live runs*: `devsave=82`'s Tidus had fewer than 3 weapons in Equipment and `battle=34,0,0` had 1 enemy (0 target cursor steps); Equipment (`TkMenuListWindowCtrl` + `Pad_RepeatButton`) and Battle (`TOGetPadStatus`) were verified both in native unit tests (`tk_menu_list_window_ctrl_does_not_drop_repeats_during_scroll`, `held_to_get_pad_status_accelerates_on_long_hold`) and live via `--selftest-input-speed` (`58/58` checks across ×1, ×4, ×8, ×16).

## Root Cause

1. **B333 (`20786ae5e`) moved FFX's repeat timers onto real wall time**, which fixed double-taps at ×4–×16 but returned every native menu at ×4 to FFX's true ×1 repeat cadence:
   - `Pad_RepeatButton` (`0x0088_9980`, field menus: Shop, Items, Abilities, Equipment, Triangle): `12/30 s = 400 ms` initial delay, `5/30 s = 166.7 ms` (`6.0 Hz`), zero acceleration.
   - `TOMenuGetPadStatus` (`0x008b_e500`, field menus analog stick): `14/30 s = 467 ms` delay, `5/30 s = 166.7 ms` (`6.0 Hz`).
   - `TOGetPadStatus` (`0x008b_7cd0`, battle command/target lists): `7/30 s = 233 ms` delay, `3/30 s = 100 ms` (`10.0 Hz`), zero acceleration.
   - `AbmapReadPad` (`0x00a5_7520`, Sphere Grid): `200 ms` delay, `100 ms` (`10.0 Hz`), zero acceleration.
   - `Virtuos::InputManager::isRepButton` (`0x0063_13a0`): `233 ms` delay, `100 ms` (`10.0 Hz`).
2. **Native 1-row list scroll animations dropped repeats at ×1**: `TkMenuListWindowCtrl` (`0x008b_44b0`, Shop & Equipment) runs a 10-frame (`333 ms` at ×1) scroll animation in states `9`/`0xd`, and `TkMn2CtrlSelItemsWindow` (`0x008d_0eb0`) / `MenuItem_ListWindowCtrl` (`0x008c_6dd0`, Items & Abilities) run a 5-frame (`167 ms` at ×1) animation in states `5`/`9` and `0xb`/`0xf`. All three only cut short on fresh `trg`, ignoring `rep`, hard-capping ×1 scrolling to 3–6 rows/s regardless of repeat speed.
3. **FFXU's own menus had no shared rule**: `PauseView` (Settings, Esc menu, Saves, Rename, Mods) and `Ui.NavigateSaves` / `ReadStoppedKeys` only checked `wasPressedThisFrame` (zero hold-repeat), while `MenuNavRepeat` (`0.30/0.11`), `NameEntryView` (`0.35/0.09`), `StatusPage` (`0.24/0.14`), `OperationsMenu`/`DebugLauncher`/`TestHelper` (`0.40/0.11`), `AtelView` (`0.36/0.08`), and `RoomGraphView` (`0.36/0.11` & `0.25/0.08`) each hardcoded separate non-accelerating timers.
4. **Bridge latch (`KeyLatch` / `PadSlot` in `platform.rs`)** was verified NOT to be a slowdown: continuous holds add `0` polls, and release+repress between two polls adds at most `1` poll.

## Shared Rule & Setting

One identical profile table lives in `unity/FFXUnity/Assets/FFXU/Runtime/MenuRepeat.cs` and `native/ffx-unity-core/src/input_timing.rs` (synced live via `ffxu_set_menu_repeat_speed(int32_t preset)`):

| Preset | Value | Initial delay | Base interval (rate) | Accel after | Accel interval (rate) |
| --- | --- | --- | --- | --- | --- |
| **Normal** | `0` | `233 ms` | `100 ms` (`10.0 Hz`) | `1.00 s` | `50.0 ms` (`20.0 Hz`, 2.0×) |
| **Fast** *(default)* | `1` | `200 ms` | `75 ms` (`13.3 Hz`) | `0.90 s` | `37.5 ms` (`26.7 Hz`, 2.0×) |
| **Fastest** | `2` | `170 ms` | `50 ms` (`20.0 Hz`) | `0.75 s` | `33.3 ms` (`30.0 Hz`, 1.5×) |

- Every preset keeps `InitialDelay >= 170 ms` (well above normal 80–120 ms single taps across ×1–×16) and `AccelInterval >= 1/30 s` (deliverable at ×1 30 Hz without saturation).
- **Native hooks** (real clock only; virtual-clock sweep/replays untouched): `Pad_RepeatButton`, `TOMenuGetPadStatus`, `TOGetPadStatus` (preserving B333's `ToPadTracker` edge continuity across `ctrl == 0`), `AbmapReadPad`, `InputManager_UpdateHoldTimers` + `Virtuos_InputManager_isRepButton`, plus pre-hooks on `TkMenuListWindowCtrl`, `TkMn2CtrlSelItemsWindow`, and `MenuItem_ListWindowCtrl` that snap the 1-row scroll timer (`w + 0x46`) to land when `TOMenuGetControlPadRep() & 0x5000 != 0`.
- **FFXU menus**: migrated `PauseView`, `Ui` (Saves & Stopped), `MenuListWindow` (`MenuNavRepeat` used by `OverdrivePage` and `PartyPickerView`), `StatusPage`, `NameEntryView`, `OperationsMenu`, `DebugLauncher`, `TestHelper`, `AtelView`, and `RoomGraphView` onto zero-allocation `MenuRepeatState`.
- **Setting**: Settings › Controls › **Menu repeat speed** (`PcMenuChoiceRow` button group `Normal / Fast / Fastest`, default `Fast`), applied live, persisted in `UserSettings.MenuRepeatSpeed`, overridable via `--menu-repeat=normal|fast|fastest`.
- **Lua mods audit**: grepped `mods/`, `Assets/StreamingAssets/`, and `Runtime/Modding/` — no Lua mod keeps a custom directional repeat timer, and `ModActionsView` inherits `PauseView`'s shared `MenuRepeatState`.

## Tests (Fail Before / Pass After)

### Failed before the fix
- **Native (`tools/native.sh test linux`)**: 4 new tests failed before the fix (672 passed, 4 failed):
  - `input_timing::tests::held_pad_repeat_button_meets_fast_rate_and_accelerates_on_long_hold` — failed: `x1: first repeat delay 0.433s should be in 0.16..=0.25s`
  - `input_timing::tests::held_to_get_pad_status_accelerates_on_long_hold` — failed: `x1: TOGetPadStatus must accelerate on long hold (sec1=7, sec2=8)`
  - `input_timing::tests::held_abmap_read_pad_accelerates_on_long_hold` — failed: `x1: AbmapReadPad first cursor must accelerate on long hold (sec1=9, sec2=10)`
  - `input_timing::tests::tk_menu_list_window_ctrl_does_not_drop_repeats_during_scroll` — failed: `cursor=12, expected >= 22`
- **EditMode (`tools/unity.sh test EditMode MenuHoldRepeatTests`)**: 2 failed before the fix (1 passed, 2 failed):
  - `MenuHoldRepeatTests.ControlsPageHasMenuRepeatSpeedButtonRowWithDefaultFast` — failed: `Expected: True, But was: False`
  - `MenuHoldRepeatTests.MenuLayoutNavRepeatMeetsX1RateAndAcceleratesOverTwoSecondsIn50RowList` — failed: `first repeat delay (0.300s) should match the shared Fast profile (0.16..0.25s)`

### Passed after the fix
- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS** (all 677 unit tests + all integration tests, 0 failed, 0 game-gated skipped), including `platform::tests::bridge_key_and_pad_latches_add_at_most_one_poll_to_first_repeat` and `input_timing::tests::input_manager_pacer_and_presets_order_cleanly`.
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Input|Menu|Shop|FieldMenu|Options|Repeat|Operations|FfxuKeysTests"`: **PASS** (**391/391 passed**, 0 failed, 0 skipped), including all 6 tests in `MenuHoldRepeatTests` (50-row 2 s hold with acceleration, preset monotonicity, single-tap 1 row on all presets, Controls button row live apply + persistence, CLI `--menu-repeat` override, `PauseView` Settings hold-repeat + 0-byte allocation).
- Live `--selftest-hold-repeat`: **PASS** (19 measurements, 0 errors, single taps at ×8 exact 1 row).
- Live `--selftest-input-speed --devsave=7 --assume-focus`: **PASS** (**58/58 checks passed** across ×1, ×4, ×8, ×16; single tap = exact 1 step on kb/pad/stick/tap/click).
- Live `--selftest-controls --devsave=7 --assume-focus`: **PASS**; captured and visually inspected Settings › Controls screenshot (`.scratch/hold-repeat/controls-page.png`) confirming clean single-line `Menu repeat speed [ Normal ] [ Fast ] [ Fastest ]` button row layout.
- Live 60 fps shop hold clip (`--selftest-hold-repeat=clip --hold-repeat-clip-speed=4`): **PASS** (`360 frames, 0 skipped`, 0→11 in `0.91 s` at `13.1 Hz`, 11→0 in `0.90 s` at `13.3 Hz`); encoded right-side-up (`-vf vflip`) at 60 fps to `.scratch/hold-repeat/shop-hold.mp4` and visually verified.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat tools/xleft.sh --host x-left sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 exact map/update matches; median/worst mean RGB diff 6.893 / 9.101`).
- Cleaned remote run folders on both `x-left` and `x-boss` (`clean --all`).

## Artifacts (local, untracked under `.scratch/hold-repeat/`)

- `.scratch/hold-repeat/shop-hold.mp4` — 60 fps MP4 clip of holding Down/Up in the Item Shop Buy list at ×4 after the fix.
- `.scratch/hold-repeat/controls-page.png` — live screenshot of Settings › Controls showing the `Menu repeat speed` button row (`Normal` / `Fast` / `Fastest`).

## Owner-check line

**Holding Up/Down in menus scrolls smoothly and accelerates** (B359 hold-repeat, `c389b285f`). Open a shop, Items, or Settings at ×1 and ×4, hold Down for 2 s (cursor starts repeating at ~200 ms, accelerates after ~0.9 s, and matches across ×1 and ×4), tap Down once at ×8 (moves exactly 1 row), and toggle Settings › Controls › **Menu repeat speed** (`Normal` / `Fast` / `Fastest`) live.
