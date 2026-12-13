ready 77b26a294

## Writers to the real data folder

- `settings.json`: `UserSettings.Save(Paths.Data)` via `OptionsPanel.FlushSave()` (**silent — zero `Player.log` lines**; triggered by Settings row edits, `SettingsPage` tab switches, audio/UI/subtitle sliders, `Hide()`, speed hotkeys `BuiltInRows.StepSpeed`, Lua `ModRuntime.RequestSpeed`, and `F7` `LiveLook` via 0.5 s debounced `Persist(false)`), `OptionsPanel.ObserveWindow` / `SaveDisplaySize` / `ToggleFullscreenCore` (`F11`) and `ModRuntime.Toggle` (all save *before* `Debug.Log`), and `UserSettings.Load` legacy `ui-settings.json` migration (silent). `FfxuKeys`, `LiveLook`, and `GameInput` do not write files directly.
- `setup.json` (`SetupChoice.Save`), `dev-autosave-copies.json` (`AutosaveKeeper.WriteSetting`), `mod-stores/<id>.json` (`ModHost.KeepStore` on stop/reload/quit): all **silent**.
- `documents/.../GameSetting.ini` (`GameSettings.PrepareGameSettings`): no log line of its own; saves (`anywhere/*`, `documents/.../ffx_000`, `locks/*`) via `SaveLibrary` / native `abi/saves/guard.rs` can write without a same-second `Player.log` line. `prefs` (`WriteSavedScreenPrefs`/`WriteSavedOnQuit`) is silent and already ignored.

## What the two runs show

- **B272** (`battle-info.log`, `unity-EditMode.wotSP9cC.xml`, rerun `gDQF0I8z.xml`): `ModdingTests.NativeCapsStopPatternDos` (pure MoonSharp test, never touches `UserSettings`/`Paths.RealData`) failed in `AfterTest` at `12:04:18Z` when `settings.json` SHA-256 changed (`WqAE...` -> `ABaS...`) with no `Player.log` write in `[12:04:17Z, 12:04:18Z]`; rerun passed 185/185. Cannot tell from the log/XML which field changed, old/new sizes/mtimes, or `Player.log`'s last write time.
- **B282+B285** (`subtitle-small.log`, `unity-EditMode.gF6R8Zno.xml`): 158/158 passed; `OneTimeTearDown` (`12:47:03Z`–`12:47:09Z`) went Inconclusive (`Player.log written at 12:47:04 UTC`, exit 0). Real folder metadata shows `mod-stores/` modified `12:47:03.692Z` and `Player-prev.log` rotated `12:47:04.256Z` (player exit/restart). Cannot tell from the XML which file(s) changed.

## Change

Updated `Tests/EditMode/RealDataIsolation.cs`:
- `RealDataSnapshot.Entry` / `Diff` / `DescribeChanges` / `EvaluateChange` capture and report every changed file's name, old/new byte size, old/new UTC mtime, short fingerprint, and live-player + `Player.log` status on both hard failures and Inconclusive results (keeping hard `Assert.Fail` when no live player is active). Added `GameSetting.ini` to per-test `SettingsFiles` and moved `_testStartUtc` before `Settings()`.
- `CheckLivePlayer` adds Linux `/proc` detection (`FindRunningPlayersInProc`: checks `comm` for `FFXUnity*`, then `Uid:` against current UID without reading other users' `cmdline`/`environ`, resolves `--data-dir=`/`FFXU_DATA_DIR`/default so isolated `tmc` players do not match, and requires start time <= earliest change mtime + 1 s), `Player-prev.log` rotation detection, and a non-Linux fallback.
- Lua: editor-only test guard in C#; nothing to expose to Lua.

## Checks and tests

- Red phase (`tools/unity.sh test EditMode RealDataIsolationTests` with new behavior disabled): 7 passed, 4 failed (all 4 new tests failed on their exact assertions).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "RealData|Isolation|UserSettings|Modding"`: 3315 passed, 0 failed, 0 inconclusive, 37 skipped (all 11 `RealDataIsolationTests` passed, including fake-data-folder silent write with no fresh log line, negative controls, rotated `Player-prev.log`, and message formatting).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Boxes cleaned (`tools/xleft.sh clean --all`, `--host x-boss clean --all`): nothing on either box. Left in `.scratch/settings-guard/`: `PROMPT.md`, `STATE.md`, `REPORT.md`.

## Note for the owner

A live `./linux64/FFXUnity.x86_64 --language=en` using the default real data folder was running during the 2026-12-13 post-land runs (tripping 4 runs) and can save `settings.json` / `mod-stores/` without writing `Player.log`. The guard now detects that live process and reports Inconclusive with file/size/mtime/PID details instead of falsely failing a test; launching personal play with `--data-dir=...` avoids Inconclusive runs altogether.
