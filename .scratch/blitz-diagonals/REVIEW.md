land with follow-ups
reviewed head e7a057db2

## Findings

1. **Cause (a) independently confirmed (Manual B camera-relative swimming, not an FFXU bug):**
   - Disassembly of all shipped blitzball scripts (`bltz0000`, `bltz0001`, `bltz0002`, `bltz0004`, `bltz0005`, `bltz0006`, `bltz0009`, `bltz0200`, `bltz0201`) plus `upstream/ffx-rust` (`ffx-sg/src/{player.rs,camera.rs,state.rs}`, `ffx-battle/src/init.rs`) and ff33 blitzball notes confirms the exact mechanism:
     - `bltz0000` (room 62, story and exhibition matches) stores Movement in `v215` (st6 `+0x10d3`; `bltz0002` `v213` st6 `+0x107b`) and persists it to save block `0x440` (storage 0 `+0x254`, `bltz0000` `v1`):
       - `0` (Auto): AI swims for the player.
       - `1` (Manual A): sets `v215 = v1 = 1` and calls `Native_403e_PlayerSetDirFix(1, 0)` (`DIR_FIX_ON = 1, DIR_FIX = 0`), giving `chr.DIR = -atan2(R - L, U - D)` (fixed pool/minimap-relative).
       - `2` (Manual B): sets `v215 = v1 = 2` and calls `Native_403e_PlayerSetDirFix(0, 0)` (`DIR_FIX_ON = 0`), giving `chr.DIR = CAMERA_YAW - atan2(R - L, U - D)` (camera-relative, where `Sg_CameraGetYaw` is `atan2(target.z - eye.z, target.x - eye.x)`).
     - With `g_CameraFollow == 3` (`0x00c496d5`), `Sg_ControlPlayer` keeps `CAMERA_YAW` latched while the stick holds within `0.349 rad` (~20°) of `STICK_DIR_TAKEN` and re-latches on any turn > `0.349 rad`. Adding Up or Down to Left turns the stick by 45° (`0.785 rad > 0.349 rad`), re-latching to the orbiting blitz camera's yaw (e.g. `139.0°` in the owner's `lchb08` report).
     - `bltz0002` (room 352 stub) has the same `PlayerSetDirFix(1, 0)` / `(0, 0)` calls on `v213`. `bltz0005` (tutorial) only offers Auto and Manual A (`PlayerSetDirFix(1, 0)`).
   - **Default mode clarification:** **Auto** (`v1 = 0`, `v215 = 0`), not Manual B, is the game's factory default on a new save (`MsSetSaveStartGame` zeroes the save block including `0x440`; `bltz0000` loads `v215 = v1` at kickoff; map init clears `DIR_FIX_ON` to 0). Because Auto does not allow manual swimming and the Triangle menu lists `Auto / Manual A / Manual B` with no explanation, any player steering manually picked Manual A or Manual B and `bltz0000` persisted that pick in `v1` across matches — so the owner had Manual B selected, not by factory default.
2. **Causes (b) and (c) independently disproved:**
   - **Input (b):** `GameInput.Poll` does not convert keyboard arrows to a pad stick; it forwards all held arrow DirectInput scan codes independently via `ffxu_scan_input` (`0xc8` U, `0xd0` D, `0xcb` L, `0xcd` R) with `GameInput.Turn == TurnIdentity` in Game camera mode. Inside FFX.exe, held arrow keys drive `PAD_HELD & 0xf000`, ramping each held axis independently to `256` (`(±256, ±256)` -> exact ±45°/±135°, speed clamped to `256`). Pad left stick (`GameInput.ReadPad`) reads `leftStick.ReadUnprocessedValue()` and scales each axis independently to `[-32768, 32767]` (unit diagonal `±23170`, full-corner `±32768/32767`), giving exact 45° diagonals for both.
   - **Radar (c):** `BlitzRadar.PoolBounds.Map` and `BlitzRadar.ScreenHeading` share the same non-mirrored linear map `(-(dx*a.x + dz*a.y), -(dx*a.y - dz*a.x))` with `attack = (0, +1)` (`+z` left toward opponents' goal, `+x` up). `FacingSmoother` tracks `BlitzState.Yaw` (`chr + 0x158` = `ROT`, mapped via `CameraMath.HeadingDirection(yaw) = (cos, sin)`). Verified in Manual A, Manual B, and swapped `attack = (0, -1)`.
3. **Test accessors (`GameInput.cs:180,182`):** `SentKeyForTest(int scan)` and `SentPadForTest(int slot)` are `internal`, read-only, bounds-checked, called only by `BlitzDiagonalsTests.cs` and `BlitzSelfTest.Diagonals.cs`, with zero per-frame work, zero allocation, and zero player cost.
4. **Minor non-blocking notes on `BlitzSelfTest.Diagonals.cs`:**
   - `DiagonalsDrill` checks `measured == total` rather than asserting `|errArrowVsExpected| <= 2°` in Manual A (angle invariants are asserted in `BlitzDiagonalsTests.cs`; the live probe is currently a measurement probe).
   - `moveGameDeg` (line 314) and `DirSpec.Dpad` / `MakeDpadState` (lines 23, 69–74, 261) are unused in the probe (no compiler warning, no runtime cost).

## Fixes

- Merged `ffxu-dev` (`aa67101c6`) into `lane/blitz-diagonals`: commit `e7a057db2` (clean merge; brings in `StaticTablesGuard` from B363).
- No product or test defects required code fixes.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (0 errors, 0 warnings in lane files).
- `tools/unity.sh test EditMode "Blitz|GameInput|Pad"`: `107/107` passed (`0` failed, `0` skipped; includes `5/5` `BlitzDiagonalsTests` under `RealDataIsolation` + `StaticTablesGuard`).
- Live `--blitz-diagonals` rerun on `x-boss` headless (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals-review`, devsave 24, `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-diagonals --blitz-drill=0 --blitz-warp=62,0 --blitz-warp-story=440 --blitz-speed=8 --blitz-match-speed=1 --blitz-seconds=240`; excerpt saved to `.scratch/blitz-diagonals/review-live-diagonals.log`):
  - `PASS (diagonals probe: 32/32 directions measured)`, exit 0, `log-scan: ok: 0 exception/error line(s)`.
  - **Manual A (16/16: 8 kb + 8 pad-stick):** `err(arrow-exp) = 0.0°` on `16/16`; `err(arrow-move) = 0.0°` on `15/16` (`kb R` pool-rim graze `-8.5°`); exact 45° diagonals (`UR -45.0°`, `DR 45.0°`, `DL 135.0°`, `UL -135.0°`) on both keyboard (`keys:UR/DR/DL/UL`) and pad stick (`±23170`), `turn = (1,0,0,1)`.
  - **Manual B (16/16: 8 kb + 8 pad-stick):** `err(arrow-move) = 0.0°` on `15/16` (`kb DR` rim graze `-1.2°`); directions shifted by latched `-camYaw` (e.g. `kb UR` latched `camYaw 13.7°` while camera orbited to `-62.5°` -> `arrowRadar = moveRadar = -58.7°`; next `kb R` re-latched `-58.4°` -> `arrowRadar = moveRadar = 58.3°`; `kb UL -157.2°`; `pad-stick DR 130.0°` (+85.0° shift); `pad-stick UL -158.7°`). Crossed halftime cleanly (`movement 0 -> 2` restored).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals-review tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 PASS`, 3 exact map/update matches (`7: 9.338`, `15: 6.895`, `27: 6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`) and removed temporary `.scratch/` logs/XML/sweep outputs.

## For the owner

Yes — in blitzball's **Manual B** mode, the original game steers relative to the orbiting camera (and re-locks to the camera's current angle whenever you change direction by more than ~20°, such as adding Up or Down to Left), so diagonals rarely line up with 45° on the fixed minimap. **Manual A** steers relative to the fixed pool/minimap instead and gives exact 45° diagonals on both keyboard and gamepad. To switch, press **Triangle** (`V` on keyboard, North button on gamepad) during open play when your team has the ball, and choose **Manual A** in the Movement menu (the game saves your choice for future matches).

## Follow-ups

1. **Blitz radar mode badge + Manual B camera-forward cue (recommended, small):** FFX's HUD never shows whether Auto, Manual A, or Manual B is active, and in Manual B nothing on the fixed pool radar shows which way "Up" (camera forward) currently points. Adding a compact `Auto` / `Manual A` / `Manual B` label on `BlitzRadar` (reading `BlitzState.Movement`, already decoded at byte 18 of `FXBZ`) plus a faint camera-forward tick/wedge on the radar only when `Movement == 2` would make Manual B legible without changing game rules. Cost: ~40–60 lines in `BlitzRadar.cs`, zero native changes, zero per-frame allocations (<0.02 ms), ~3–4 EditMode tests; optionally also expose `movement` on `ffxu.blitz.state()` in `ModHost.Api7.cs` (or next API version) so Lua mods can read it.
2. **Tighten `--blitz-diagonals` into a regression gate (optional, tiny):** Assert `|errArrowVsExpected| <= 2°` on all Manual A directions and remove unused `moveGameDeg` / `DirSpec.Dpad` / `MakeDpadState` in `BlitzSelfTest.Diagonals.cs` (~15 lines).
