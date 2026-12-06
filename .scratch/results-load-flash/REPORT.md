ready ebd512e8

# Lane B106 `results-load-flash`

## Cause
During `TkBtlEnd` (results open and covering the screen), `AtelExecMenuCtrl` restores the field room in the background (`World.Level` switches from `/btlmap/...` to `/map/bsil/bsil00/` with `SceneLoading=1, MapLoading=1`). `StateView3D.MapLevel` stays on the battle map until `SceneLoading`/`MapLoading` clear (448–655 ms) and, when `0/0` field actors are drawn, until `IncomingReady`'s 600 ms `c.Placed == 0` settling window ends. Because `LoadingScreen.LateUpdate` only checked `!shown && IsMapLevel(level) && !SetupFlow.Covering && !MovieView.PictureVisible`, `waiting` stayed true for 466–655 ms — straddling `LoadingView.Delay` (500 ms). Whenever the restore crossed 500 ms, `LoadingView` (sort order 70) faded in over the open results screen, flashing the black screen and rotating showcase (`w041`) until `ShowMap` finished.

## Fix
- Added pure `LoadingWaitRule` (`Runtime/Setup/LoadingModel.cs`) and `BattleEndView.Covering` (`_open || _backdropOpen || _backdrop.GlassFade > 0f`, `Runtime/UI/BattleEndView.cs`), wired into `LoadingScreen.LateUpdate`.
- `LoadingScreen` never counts a wait while `BattleEnd.Open` or `BattleEndView.Covering` is true, or when returning from `/btlmap/...` back to the pre-battle `/map/...` room (victory, flee, or same-room cutscene), while keeping real room changes (doors, warps, loads, different-room story battle ends, game over) waiting once uncovered.
- Stayed in C# (engine-level `LoadingScreen`/`StateView3D` synchronization; IL2CPP-safe, zero `StateView3D` edits). Updated `Runtime/Setup/README.md` and added `--selftest-results-load-flash` (`Runtime/SelfTests/ResultsLoadFlashTest.cs`).

## Checks and results
- `tools/unity.sh check` → `FFXU compile ok`; `tools/unity.sh test EditMode "LoadingScreenTests|ResultsBackdropTests"` → **56/56 passed** (0 failed, 0.18 s; full suite not run since `StateView3D`/shared code was untouched).
- `python3 -I tools/check-privacy.py` → `privacy: clean`.
- Live on `x-left` (`--devsave=7 --battle=3,0,0 --selftest-results-load-flash --rlf-battles=10 --rlf-speeds=1,4 --rlf-always1x=both`):
  - **Before** (`before-win-10.csv`): **5/10 battles flashed**, **294 shown frames**, peak alpha **0.623** (×1: 1/5 flashed, 16 frames; ×4: 4/5 flashed, 278 frames).
  - **After** (`after-win-10.csv`): **0/10 flashed**, **0 waiting frames, 0 shown frames**, max alpha **0.000** (despite 6/10 restores taking 500–602 ms).
- 60 fps clips on `x-left` (`×4`, Always 1× on):
  - **Before**: `before-battle-end.mp4` (183 frames, 0 skipped; 7 shown frames, peak alpha 0.267, flash visible in `before-flash-frame-upright.jpg`).
  - **After**: `after-battle-end.mp4` (103 frames, 0 skipped; 815 ms restore, 0 shown frames, clean in `after-mid-restore-upright.jpg`).
- Additional live checks: Classic look ×2/×4 Always 1× on/off (`x-boss`, 4/4 battles, 0 shown frames); flee mode (`x-boss`, 2/2 battles ×1/×4, 0 shown frames); cold room change (`x-left --fresh`, `/map/bsil/bsil00/` → `/map/bsvr/bsvr00/`, wait 15.2 s, **203 shown frames**, alpha 1.000).

## Notes and leftovers
- Story-battle different-room and game-over transitions were verified in EditMode (`LoadingScreenTests`), not live.
- Merge note: trivial 1-line overlap with `lane/load-hold` in `LoadingScreen.Awake` (`_off` self-test flag).
- Remote run folders cleaned on `x-left` and `x-boss`. Kept in `.scratch/results-load-flash/`: `PROMPT.md`, `REPORT.md`, `before-win-10.csv`, `after-win-10.csv`, `before-battle-end.mp4`, `after-battle-end.mp4`, `before-flash-frame-upright.jpg`, `after-mid-restore-upright.jpg`.
