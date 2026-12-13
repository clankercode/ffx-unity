ready 13c1790b1

# B287 load-followups

1. **`LoadingScreen` clears on `host.GameStopped` (`fde2dea29`).**
   - *Change:* `LoadingScreen.LateUpdate` now delegates to `LoadingScreen.Tick`, which calls `Clear(host)` whenever `host` is null, `!host.Started`, `host.GameStopped`, or `host.Game is { IsRunning: false }`. `Clear` releases `LoadCover.Rule` (`Fail`), clears `GameAudio.LoadDucked`, resets `LoadingWaitRule.Reset()` (`LoadingModel.cs`), clears and hides `LoadingView` (`LoadingView.Clear()`, same cleanup as reaching opacity 0 on a finished load), and releases `host.Capture(this, false)` + `Shown = false`. `OnDestroy` reuses `Clear` and uses `DestroyImmediate` in EditMode.
   - *Tests (`LoadingScreenTests.cs`):* `GameStoppedClearsShownScreenAndAllHolds` (active immediate `LoadCover` + `LoadDucked` + `host.Capture`), `GameStoppedClearsPlainRoomChangeScreenWithoutLoadCover`, and `StoppedHostClearsShownScreenAndCaptureHold`. Reverting the guard/clear fails **3/3** (`loading screen must clear on host.GameStopped Expected: False But was: True`).

2. **`ResultsLoadFlashTest` waits for foliage reveals over 1 s (`13c1790b1`).**
   - *Change:* Added `RevealSettleWait` in `Runtime/SelfTests/ResultsLoadFlashTest.cs` waiting for `FoliageRuntime.Instance`'s own done signals (`!RevealHolding && Ready`, plus `!screen.Shown` on initial settle and `--rlf-mode=room`) with a 6.0 s cap before running the post-reveal settle window (1.0 s room mode, 1.2 s battle return, 0 s initial field). Replaced the fixed 1.0 s wait in `RunRoomChange` and gated battle-end field return and initial field settle.
   - *Tests (`ResultsLoadFlashTests.cs`):* 5 tests covering >1 s foliage reveals, visibility deferral (`!Ready` before hold), 6 s cap timeout, immediate/Classic settle, and `Reset`. Mutating `pending = false` fails **4/5** (all reveal-waiting tests, including `must not finish at 1.0 s while foliage reveal still holds`).

## Checks & live runs
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "LoadingScreen|ResultsLoadFlash|LoadAudio|Foliage"`: **112/112 passed** (`LoadingScreenTests` 37, `ResultsLoadFlashTests` 5, `Foliage*` 64, others 6).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live on `x-boss` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-followups tools/xleft.sh --host x-boss run --headless --fresh --timeout 180 -- --devsave=7 --selftest-results-load-flash --rlf-mode=room --rlf-room-devsave=33 --rlf-music-gaps`):
  - Run 1 (`rlf-room-1.log`): `/map/mihn/mihn00/` reveal hold **1,006 ms** -> `wait=1250ms, revealWait=1240ms, shownFrames=208, pauses=0, underruns=0`, **PASS**, `log-scan: ok`.
  - Run 2 (`rlf-room-2.log`): `/map/mihn/mihn00/` reveal hold **1,031 ms** -> `wait=1329ms, revealWait=1248ms, shownFrames=237, pauses=0, underruns=0`, **PASS**, `log-scan: ok`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Lua-first: stayed in C# (`LoadingScreen` owns the native `LoadCover`/input-capture/UI panel lifecycle; `ResultsLoadFlashTest` is a C# self-test).
- Cleanup: cleaned both `x-left` and `x-boss` (`clean --all`); deleted temporary player and scratch logs. Left in `.scratch/load-followups/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and cited live logs `rlf-room-1.log`, `rlf-room-2.log`.

## Owner-check
- If the native game ever stops unexpectedly mid-load (`--stop-game-at=...` during a room load), the loading screen should vanish immediately rather than covering the "The game stopped" recovery screen or blocking input.
