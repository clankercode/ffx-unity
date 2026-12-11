ready 4db202463

# B236 quit-codes

## Summary

Migrated **107** raw `Application.Quit(` call sites across **105** `Runtime/` files (self-tests, benches, `Boot`, `ClassicFrameTimes`, `GameHost.FailStartupPack`, `SetupFlow`, `SetupSea`, `ShadowHarness`) to `SelfTestExit.Quit(...)`, preserving `#if !UNITY_EDITOR` blocks and keeping the game's own Quit menu paths (`MovieView.Quit`) intact.

`SelfTestExit.Quit` and `MovieView.Quit`/`QuitNow` now also record non-zero exit codes in `Environment.ExitCode` in built players (`#if !UNITY_EDITOR`), `MovieView.OutsideExitCode` prefers a non-zero `Environment.ExitCode` over the generic `1` verdict fallback, and `MovieView.QuitFrom` quits directly when `!isActiveAndEnabled` (no coroutine possible) and joins an already-active `QuitOverMovie` so its settle and non-zero exit code are preserved. With `MovieView.Instance == null`, `MovieView.Quit` sets `Environment.ExitCode` (if non-zero) and calls `Application.Quit(exitCode)` directly.

## Allow-lists (`QuitCodesTests`)

`Tests/EditMode/QuitCodesTests.cs` strips C# comments and strings (verbatim and interpolated) across all `Runtime/**/*.cs` files and fails on any unallow-listed call or count drift:

- Raw `Application.Quit(`:
  - `Media/MovieView.cs` (2): `MovieView.Quit` no-instance fallback; `MovieView.QuitNow` final quit call.
  - `SelfTests/MovieCloseTest.cs` (1): deliberate `--movie-quit-raw` test harness (lane B229) exercising `MovieView.WantsToQuit`.
- `Environment.Exit(`:
  - `SelfTests/MediaSelfTest.cs` (1): 15 s off-main-thread fallback when Unity teardown stalls.

## Watchdog exits

- **Stall watchdog (`SelfTestProgress` / `PlantedStallSelfTest`):** `PlantedStallSelfTest` already uses `SelfTestExit.Quit(1)`; all 105 previously raw-quit files now route stall/failure exits through `SelfTestExit.Quit`, keeping their exit code and setting `Environment.ExitCode`.
- **`MediaSelfTest` 15 s fallback (`MediaSelfTest.cs:654-669`):** runs on a background thread only if Unity's main-thread quit stalls past 15 s (main-thread-only `MovieView`/`Application.Quit` cannot run there). It sets `Environment.ExitCode = code`, logs the code, and calls `Environment.Exit(code)`, which passes `code` directly to libc `exit(2)` without re-entering `Application.wantsToQuit`. By contrast, an external hard kill (`SIGKILL`) exits with `128 + 9 = 137` and cannot carry a custom exit code.

## Live proof (`x-boss`, hidden, `--devsave=22`, over `LCI_us.webm`, no `FAIL` line)

- **Before (`ffxu-dev` `fc0584384`):** `--selftest-movie-close --movie-slow-import=1 --movie-quit-after-picture=0.5 --movie-quit-raw=1` -> refused by hook (`Environment.ExitCode` 0, failing line `no`) -> **exit 0** (`before-live.log`, `before-player.log`).
- **After (`4db202463`):** `--selftest-movie-close --movie-slow-import=1 --movie-quit-after-picture=0.5 --movie-quit-code=1` -> `SelfTestExit.Quit(1)` closed `LCI_us.webm` cleanly -> **exit 1**, 0 error lines (`after-live.log`, `after-player.log`). Also verified `--movie-quit-code=0` -> **exit 0** and `--selftest-plant-stall --selftest-stall=1` -> **exit 1**.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode` (full): **2983 passed, 0 failed, 19 skipped** (3002 total; `QuitCodesTests` 5/5 passed).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/quit-codes tools/xleft.sh sweep 7 15 27`: **3/3 PASS, 3/3 exact** map/update matches, median/worst mean RGB diff 6.891 / 9.263.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Scope stays in C# (Unity player teardown / `Application.wantsToQuit` / C# self-test exits; no Lua API surface needed).
- Kept in `.scratch/quit-codes/`: `REPORT.md` and cited logs (`before-live.log`, `before-player.log`, `after-live.log`, `after-player.log`, `sweep.log`, `unity-check.log`, `unity-test-build.log`). Both box run folders cleaned.
