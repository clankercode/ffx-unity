ready e65970301

## Built

- **Radar mode badge (`BlitzRadar.cs`, `ffxu.uss`):** Added `Auto` / `Manual A` / `Manual B` label (`.blitz-radar-foot` / `.blitz-radar-mode`) in the empty bottom-left corner of the radar box outside the pool circle (hidden in tutorial). Cached static string table (`ModeLabels`), updated only on mode change (0 B/frame allocation), styled for both Remastered and Classic looks. Stayed in C# because `BlitzRadar` has no Lua HUD hooks for its dynamic `ComputeLayout` box or `Painter2D` plot.
- **Manual B camera-forward rim cue (`BlitzRadar.cs`, `BlitzState.cs`):** In Manual B only (`ShowManualBCue`, hidden in Auto, Manual A, tutorial, or degenerate camera), draws a faint translucent inner rim wedge (`±0.24 rad`) and crisp outward rim pointer tick under the swimmer dots (`DrawManualBCue`).
  - **Angle source:** Live camera yaw `atan2(target.z - eye.z, target.x - eye.x)` from `Snapshot.Camera` (`BlitzRadar.CameraFlatYaw`), zero native changes. Chosen over `g_PlayerCameraYaw` (`0x0130_079c`) because the latched global is not exposed across the ABI, goes stale while `g_Player == 0` on opponent possessions, and re-latches to live camera yaw from neutral or on any >20° turn (caveat: while holding one steady direction within 20° during an orbit, latched yaw lags until turning >20° or releasing).
  - **Live confirmation:** In `--blitz-diagonals` Manual B, `kb U` showed `camYaw 10.4°`, `cueDeg -100.4°`, and `arrowRadar = moveRadar = -100.4°` (0.0° diff); `pad-stick U` showed `camYaw 29.4°`, `cueDeg -119.3°`, `arrowRadar = moveRadar = -119.4°` (0.1° diff).
- **Lua API (`ModHost.Api7.cs`, `docs/modding.md`):** Exposed read-only `movement` (`"auto"`, `"manual_a"`, `"manual_b"`, cached `DynValue`s, omitted in tutorial) and `camera_yaw` (radians, same frame as `swimmers[i].facing`, omitted when unavailable) on `ffxu.blitz.state()` within API 7.
- **Probe gate (`BlitzSelfTest.Diagonals.cs`, `docs/dev-tools.md`):** Tightened Manual A to assert `|err(arrow-exp)| <= 2°` (`ManualAArrowWithinTolerance`), removed unused `moveGameDeg` / `DirSpec.Dpad` / `MakeDpadState`, logged radar label and cue angle, and added `--blitz-shots` capture of all three modes in both looks.

## Tests & Checks

- **Tests written first:** `BlitzModeBadgeTests.cs` (5 tests: cached labels + 0 B alloc, label per mode & tutorial hide, cue Manual B only, wedge angle across cardinal/owner-report/swapped-axis yaws, Manual A 2° gate) and `ModdingTests.Api7ExposesBlitzMovementModeAndCameraYawReadOnly`. Confirmed compile fail before implementation.
- `tools/unity.sh check`: `FFXU compile ok` (0 errors, 0 warnings in lane files).
- `tools/unity.sh test EditMode "Blitz|Modding"`: `217/217` passed (`0` failed, `0` skipped).
- **Live (`x-boss` headless, devsave 24, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge`):**
  - 1280×720 `--blitz-diagonals --blitz-shots=mode-shots-720`: `PASS (diagonals probe: 32/32 directions measured, 0 Manual A angle failure(s))`, Manual A `err(arrow-exp) = 0.0°` on `16/16`, `log-scan: ok: 0 exception/error line(s)`.
  - 3440×1440 `--size 3440x1440 --blitz-diagonals --blitz-diagonals-mode=shots`: `PASS (diagonals mode shots captured)`, `0` errors.
  - Visually inspected all 12 PNGs (Auto / Manual A / Manual B × Remastered / Classic × 1280×720 and 3440×1440): badge crisp and clear of dots/TIME box; rim wedge visible only in Manual B.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 PASS`, 3 exact map/update matches (`7: 9.184`, `15: 6.889`, `27: 6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`) and temporary `.build/player` / logs.

## Left in `.scratch/blitz-mode-badge/`

- `PROMPT.md`, `REPORT.md`, `live-diagonals.log` (extracted `diag:` + `mode-shot` lines), `shots-720/` (6 PNGs), `shots-1440/` (6 PNGs).
