ready 714d469f9

# B281 `always-sensor` Report

## Rule & change
- **Rule in native `native/ffx-unity-core/src/sensor.rs`** (`AtomicBool ALWAYS_SENSOR`, default `false`; C ABI `ffxu_set_always_sensor` / `ffxu_always_sensor` in `abi/sensor.rs`, `native/include/ffx_unity_battle.h`). Placed in native because `sensor.rs` gates reading monster HP, elements, statuses, and help on `show_info`/`show_help` so hidden info is never read or leaked when Off.
- `read_with_always_sensor`: `st.party_sensor = always || ms_menu_check_look(&mem) == -1`. Display-only (read-only `Overlay`, zero writes to game memory). Hidden-from-Sensor fiends (`+0x5b8` bit 3) stay hidden until Scanned; group targets (`0xff`), `LIBRA_AUTO`, battle help toggle (`0x400`), and Scan are unchanged.
- **Lua**: `ModRuntime.cs` reads `sensor.PartySensor`, so Lua mods see enemies as `revealed` automatically (matching a real Sensor weapon); no new Lua API needed.
- **Unity**: `UserSettings.AlwaysSensor` (default `false`), `UI/AlwaysSensor.cs` (`Off` / `Always on`, `--always-sensor=on|off` or bare `--always-sensor`), Settings › Game › `"Sensor"` right below `"AP share"` in `OptionsPanel.cs` (greys with `pc-binding-fixed` + `(command line)` when overridden), pushed on start (`GameHost.cs`, `OptionsPanel.ApplyStartedGame`) and live (`Ui.cs`). Zero per-frame allocations added. Docs: `Interop/README.md`, `Runtime/UI/README.md`, `docs/dev-tools.md`.

## Checks & tests (each fails without its change)
- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh test`: passed (568 unit + all integration, 0 skipped): `smoke.c` + 3 new `sensor::tests` (Off = vanilla & zero writes, On reveals without Sensor holder, On keeps hidden fiends hidden until Scanned, On respects group/`LIBRA_AUTO`/help/depth).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: `nm -D` verified `ffxu_always_sensor`, `ffxu_set_always_sensor`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Sensor|ApShare|OptionsPanel|UserSettings"`: 21/21 passed (defaults, Save/Load, CLI overrides, UI toggle/greying, live `Active`, zero steady-state allocations).
- `python3 -I tools/check-privacy.py`: clean.

## Live pictures & sweep
- Dev save 7 (`--battle=6,0,0`, Tidus & Wakka, no Sensor weapon), visually checked:
  - Off (`.scratch/always-sensor/sensor-off.png`, `live-off.log`): Dingo has no HP or Sensor box.
  - Always on (`.scratch/always-sensor/sensor-always-on.png`, `live-always-on.log`): Dingo shows `HP 125 / 125`, `Weak: Fire`, `Very nimble. Resistant to magic.`
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/always-sensor tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, median/worst RGB diff 6.889/9.301.

## Review & cleanup
- Independent review fixed CLI greying (`pc-binding-fixed`) and README wording (pre-existing note: `AP share` omits `pc-binding-fixed`).
- Cleaned `x-left` and `x-boss` (`clean --all`) and temporary player/logs. Left in `.scratch/always-sensor/`: `BRIEF.md`, `PROMPT.md`, `STATE.md`, `REPORT.md`, `sensor-off.png`, `sensor-always-on.png`, `live-off.log`, `live-always-on.log`.

## Owner check
In **Settings › Game**, verify **Sensor: Off / Always on** below **AP share**. In a battle without a Sensor weapon, aim with **Off** (nothing shown), pause mid-battle, switch **Sensor** to **Always on**, resume, and aim again: HP, elements, statuses, and Sensor hint appear while hidden-from-Sensor fiends still need Scan. With `--always-sensor=on`, the row locks and greys out with `(command line)`.
