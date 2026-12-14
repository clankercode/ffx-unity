ready 215b52eb2

## Cause: (a) the game's own behaviour (Manual B camera-relative swimming)

Disassembly of `bltz0000`/`bltz0002` and `upstream/ffx-rust` (`Sg_ControlPlayer`) plus 32-direction live measurements confirm this is the original game's **Manual B** mode, not an FFXU bug:
- **Manual A** (`v215=1`, Triangle menu) calls `PlayerSetDirFix(1, 0)` (minimap/pool-relative: `chr.DIR = -atan2(R-L, U-D)`), producing exact 45° radar diagonals.
- **Manual B** (`v215=2`) calls `PlayerSetDirFix(0, 0)` (camera-relative: `chr.DIR = CAMERA_YAW - atan2(R-L, U-D)`). With `g_CameraFollow == 3`, `CAMERA_YAW` stays latched until stick direction turns >0.349 rad (~20°), so adding Up/Down to Left re-latches to the orbiting camera's yaw (in owner report `lchb08`, eye `(142.1,-540.8,371.3)` -> target `(52.9,-520.0,448.9)` gave `camYaw ≈ 139.0°`).
- **Disproved (b) input:** `GameInput` forwards all 8 arrow scan-code pairs (`0xc8/0xd0/0xcb/0xcd`), D-pad masks, and stick axes (`±23170`/`±32768`) with `Turn = Identity`, zero dropped axes.
- **Disproved (c) radar:** `BlitzRadar.PoolBounds.Map` and `ScreenHeading` share one non-mirrored frame, and `FacingSmoother` tracks `BlitzState.Yaw`; live arrow matched pool displacement to `0.0°`.

## Guidance, fix & proposals

- No game-rule or radar change needed; the radar arrow already shows true swim direction honestly. Tell the owner to press Triangle in-match and pick **Manual A** for minimap-relative 45° diagonals.
- **Opt-in proposals (not implemented):** (1) "radar follows camera" rotation in Manual B; (2) "always pool-relative controls" remap.
- **Added:** 5 EditMode tests (`BlitzDiagonalsTests.cs`), internal `GameInput` test accessors (`SentKeyForTest`, `SentPadForTest`), `--blitz-diagonals` live probe (`BlitzSelfTest.Diagonals.cs`), and `docs/dev-tools.md` recipe. Stayed in C# (diagnostic tests/probe only; no UI/mod feature).

## Live log (`.scratch/blitz-diagonals/live-diagonals.log`)

`x-boss` headless, devsave 24 (`--blitz-diagonals`, 1 s holds per direction): `PASS (diagonals probe: 32/32 directions measured)`, `log-scan: 0 errors`.
- **Manual A (16/16: 8 kb + 8 pad-stick):** `err(arrow-exp) = 0.0°` on all 16/16; `arrow-move = 0.0°` on 14/16 (`kb R` wall graze `+9.0°`, `pad L` `+0.9°`); `DL = 135.0°`, `UL = -135.0°`.
- **Manual B (16/16: 8 kb + 8 pad-stick):** `err(arrow-move) = 0.0°` on all 16/16; directions shifted by `-camYaw` (e.g. `kb DL 124.3°`, `kb UL -161.7°`, `pad DL 87.7°`, `pad UL -176.6°`).

## Checks & cleanup

- `tools/unity.sh check`: pass (15 projects, 0 errors).
- `tools/unity.sh test EditMode "Blitz|GameInput|Pad"`: `107/107` pass (`5/5` `BlitzDiagonalsTests`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 PASS`, 3 exact matches (`7: 9.301`, `15: 6.895`, `27: 6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Native checks: not run (no native changes).
- Both `x-boss` and `x-left` cleaned (`clean --all`). Left in `.scratch/blitz-diagonals/`: `PROMPT.md`, `REPORT.md`, `live-diagonals.log` (11.5 KB cited live excerpt).
