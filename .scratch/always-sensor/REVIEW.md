land with follow-ups
reviewed head 0dcfd9e32

# Review of B281 `always-sensor`

## Findings

1. **The rule (`native/ffx-unity-core/src/sensor.rs`).**
   - `st.party_sensor = always || ms_menu_check_look(&mem) == -1;` matches upstream `ffx-rust` (`MsMenuCheckLook`, `MsMenuCheckChrLook`, `TOBtlCtrlInfoWin`, `TOBtlCtrlInfoWinMes`) in every case:
     - With Always on, a single fiend target (`0x14..=0x1b`) shows HP/MaxHP, elements, statuses (`show_info`), and Sensor help (`show_help`) as if a party member with Sensor were active.
     - Fiends hidden from Sensor (`+0x5b8` bit 3, `STAT_SP_SEE_THROUGH`) keep `show_info = false` (HP/elements/statuses zeroed) until Scanned (`+0x616` bit 0, `STAT_LIVE`), while `show_help` matches `TOBtlCtrlInfoWinMes` (same as a real Sensor weapon).
     - Group targets (`TARGET_CHR == 0xff`), `LIBRA_AUTO == 1`, battle help toggle (`SAVE_MENU & 0x400`), non-target-pick depth, and the Scan popup are completely unchanged.
     - Display-only: reads through `Overlay::new(source)` over read-only `&S`; zero writes to game memory.
     - Off (`always == false`) is bit-for-bit the old path.
   - Other readers audited: battle HUD (`BattleMenuView`, `SensorView`, `SensorModel`), Lua `ModRuntime` (`mb.Revealed` reads `data.Sensor.PartySensor`, matching a real Sensor weapon), CTB (`BattleData`/`BattleView`/`battle.rs`), enemy editor (`enemy_editor.rs`), and battle command help (`UiText.BattleHelp`, only called when `!targeting`). No other reader queries game memory directly for Sensor state or disagrees.

2. **The setting (`AlwaysSensor.cs`, `UserSettings.cs`, `OptionsPanel.cs`, `GameHost.cs`, `Ui.cs`).**
   - Defaults Off (`UserSettings.AlwaysSensor = false`, native `ALWAYS_SENSOR = false`).
   - Supports `--always-sensor=on|off` (plus `true`/`false`/`1`/`0`) and bare `--always-sensor`; explicit `=off` overrides the bare flag; unknown values leave the saved preference intact.
   - Under a CLI override, the Settings › Game › Sensor row displays `  (command line)`, adds `pc-binding-fixed` (greyed), and blocks mutating `_prefs.AlwaysSensor`, so the CLI never overwrites the user's saved choice.
   - Live toggle mutates `_prefs.AlwaysSensor` (`UserSettings.Current.AlwaysSensor`), pushed on the next `Ui.Update()` frame via `game.SetAlwaysSensor(...)` (even while paused), and applies on the next aim without a restart.
   - Pushed to native on start (`GameHost.cs:250`), after start/reattach (`OptionsPanel.ApplyStartedGame`, `GameHost.cs:283`), and on first frame + live changes (`Ui.cs:542-543`). Native `ALWAYS_SENSOR` is a process-lifetime `AtomicBool` never reset on new game, load, room change, or battle change.
   - Comparison with `ApShare.cs` / **AP share** row: identical structure, CLI parsing/precedence, `UserSettings` wiring, `FfxGame` P/Invoke wrapper, and native push points. Two differences:
     1. Enabled label is `"Always on"` vs `"On"` (per brief).
     2. `Sensor` adds `pc-binding-fixed` when CLI-overridden so the row greys out (matching `Pause while minimized` and `Frame limit when unfocused`); `AP share` omits `pc-binding-fixed` (pre-existing gap in `AP share`).

3. **Native ABI (`abi/sensor.rs`, `native/include/ffx_unity_battle.h`, `tests/smoke.c`, `FfxGame.Sensor.cs`).**
   - `ffxu_set_always_sensor(ffxu_game *g, int32_t enabled)` and `ffxu_always_sensor(void) -> int32_t` match across Rust, C header, `smoke.c` (unique return codes 33-35), and C# P/Invoke (`CallingConvention.Cdecl`, `ExactSpelling = true`, `EntryPointNotFoundException` fallback, IL2CPP-safe).
   - `AtomicBool` with `Ordering::Release` / `Ordering::Acquire` is sufficient for cross-thread publication from Unity's main thread to the game thread.
   - `nm -D` verified `ffxu_always_sensor` and `ffxu_set_always_sensor` in both the installed plugin (`Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so`) and the built player (`FFXUnity_Data/Plugins/x86_64/libffx_unity_core.so`).

4. **Cost.**
   - Zero per-frame allocation (`AlwaysSensor.Forced` cached once at static init, `UserSettings.Current` static; `AlwaysSensorSteadyFrameAllocatesNothing` and `OptionsPanelCategoriesAndRowsDoNotAllocate` pass).
   - Zero per-frame native calls when unchanged (`Ui.cs` guards `game.SetAlwaysSensor` with `if (_alwaysSensor != alwaysSensor)`).
   - Game thread: one `AtomicBool::load(Acquire)` per 30 Hz update; short-circuits the 18-actor loop in `ms_menu_check_look` when On.

5. **Tests & mutations.**
   - **EditMode mutation** (removed bare-flag fallback in `AlwaysSensor.ResolveOverride`): `tools/unity.sh test EditMode "SensorTests"` failed 2/11 (`AlwaysSensorDefaultsOffPersistsAndRespectsCommandLineOverride` and `GamePageHasSensorRowThatTogglesAndRespectsCommandLine`); reverted cleanly.
   - **Native mutation** (removed `always || ` in `native/ffx-unity-core/src/sensor.rs:319`): `tools/native.sh test -p ffx-unity-core --lib sensor::tests` failed 3/14 (all 3 new `always_sensor_*` unit tests failed; 11 existing Sensor tests stayed green); reverted cleanly and re-passed 14/14.
   - **Gap found and fixed for live verification**: the implementer's live check only tested `--always-sensor=on` via CLI, not toggling the Settings › Game › Sensor row live mid-battle. Added `--selftest-sensor=always-toggle` to `SensorSelfTest.cs` and ran it live.

## Fixes

- `0dcfd9e32` (`lane(always-sensor): add live Settings-row toggle self-test`): added `--selftest-sensor=always-toggle` in `Runtime/UI/Battle/SensorSelfTest.cs` and documented it in `docs/dev-tools.md` to verify Off -> cancel aim -> open Settings › Game -> step Sensor row from Off to Always on -> resume -> next aim shows HP, affinities, and Sensor help without any CLI override.

## Checks

- `tools/native.sh clippy`: passed, 0 warnings.
- `tools/native.sh test`: passed (568 `ffx-unity-core` unit incl. `smoke.c` + 69/1/4 `ffx-import` + 2 `ffx-state-cs` + all integration tests; 0 game-gated tests skipped).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: built and installed at `0dcfd9e32`; `nm -D` verified `ffxu_always_sensor` and `ffxu_set_always_sensor`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Sensor|ApShare|OptionsPanel|UserSettings"`: 21/21 passed (initial run clean `Passed` 21/21; post-revert rerun had all 21/21 test cases `Passed` with a concurrent-player `Player.log` `InconclusiveException` in `RealDataIsolation` assembly teardown).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- Live battle via Settings row (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/always-sensor-review tools/xleft.sh --host x-boss run --headless --timeout 180 -- --selftest-sensor=always-toggle --devsave=7 --battle=6,0,0 --language=en --assume-focus --sensor-shots=review-shots --sensor-tag=review`): exit 0, `log-scan: ok` (0 errors), `PASS`:
  - Off (`.scratch/always-sensor/sensor-review-off-remastered.png`): Dingo has no HP, no elemental pills, no Sensor help box (`partySensor=False showInfo=False showHelp=False`).
  - Settings › Game (`.scratch/always-sensor/sensor-review-settings-remastered.png`): `Sensor ‹ Always on ›` cleanly positioned below `AP share ‹ Off ›` with descriptive note, toggled live from `Off`.
  - Next aim after resume (`.scratch/always-sensor/sensor-review-on-remastered.png`, `.scratch/always-sensor/review-live-toggle.log`): Dingo shows `HP 125 / 125`, `Weak: Fire`, `Very nimble. Resistant to magic.` (`partySensor=True showInfo=True showHelp=True`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/always-sensor-review tools/xleft.sh sweep 7 15 27` (synced from `0dcfd9e32`): 3/3 PASS (`7: mean=9.262`, `15: mean=6.897`, `27: mean=6.681`), 3 exact map/update matches, median/worst RGB diff 6.897/9.262.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`), temporary player `.build/player/linux64`, and temporary scratch logs/XMLs/sweep. Left in `.scratch/always-sensor/`: implementer artifacts plus `REVIEW.md`, `review-live-toggle.log`, `sensor-review-off-remastered.png`, `sensor-review-settings-remastered.png`, `sensor-review-on-remastered.png`.

## Follow-ups

1. **AP share CLI greying (pre-existing, outside B281)**: `OptionsPanel.cs` adds `pc-binding-fixed` when `--always-sensor` overrides Sensor, whereas `AP share` omits `pc-binding-fixed` under `--ap-share`. Adding `pc-binding-fixed` to `AP share` (or handling `commandLine` greying uniformly in `Choice`) would keep both rows visually consistent.
2. **Native `sensor::read` -> `ALWAYS_SENSOR` unit coverage**: `sensor::tests` call `read_with_always_sensor` directly to avoid racing `smoke.c` in parallel unit tests, so the 1-line `read()` -> `always_sensor()` forwarder is exercised by the live self-test rather than a Rust unit test. A small `#[cfg(test)]` mutex shared between `c_header_calls_the_library` and a `sensor::tests` test would cover it deterministically.
3. **`Interop/README.md` symbol count**: line 131 still says `230 ffxu_* symbols` (`nm -D` now reports 252).

## Owner check

In **Settings › Game**, confirm **Sensor: Off / Always on** appears directly below **AP share** (default **Off**). Enter a battle without a Sensor weapon (e.g. Besaid with Tidus and Wakka), aim at a fiend to confirm no HP or Sensor box appears, cancel aim, pause and switch **Sensor** to **Always on**, resume, and aim again: HP, elemental affinities, active statuses, and the Sensor hint now appear immediately without restarting, while hidden-from-Sensor fiends still stay hidden until Scanned. Launch with `--always-sensor=on` (or bare `--always-sensor`) to confirm the row locks and greys out with `(command line)` without overwriting your saved setting.
