land
reviewed head d291e147c

## Merge check

- `ffxu-dev` (`6ba337da3`) is already an ancestor of `HEAD`; no merge needed.

## Findings

1. **Mode badge readability at 1280×720 (fixed in `1851932a4`).**
   Opened all 12 implementer PNGs in `.scratch/blitz-mode-badge/shots-720/` and `shots-1440/`. At 1280×720 (`0.8×` panel scale), `font-size: 14px` shrank to ~11.2 physical px and `rgb(190, 225, 255)` with no backing dropped to ~2.9:1 contrast (1.6:1 over bright stadium floor glow) in `shots-720/008-mode-manual-b-remastered.png` and `009-mode-manual-b-classic.png`. Raised `.blitz-radar-mode` to `16px` bold with high-contrast text on a dark pill matching the radar/card house style in both looks (Remastered: `rgb(240, 248, 255)` on `rgba(8, 20, 40, 0.80)`, `4px` radius; Classic: `rgb(255, 255, 255)` on `rgba(0, 0, 0, 0.80)`, square corners). Re-captured and visually verified all 12 updated PNGs (`review-shots-720/`, `review-shots-1440/`): crisp and readable over bright floor graphics in both looks and resolutions, sitting cleanly outside the pool circle and clear of swimmer dots.

2. **Manual B wedge angle, latched yaw vs live camera yaw, and axis/mirroring (verified; stale-yaw fix in `d291e147c`).**
   - Checked `upstream/ffx-rust/crates/ffx-sg/src/player.rs` (`Sg_ControlPlayer`) and `camera.rs` (`Sg_CameraGetYaw` / `MsVectorRect2Polar`). Reading `g_PlayerCameraYaw` (`0x0130_079c`), `g_Player` (`0x0130_0788`), and `g_PlayerStickDirTaken` (`0x0130_07a4`) natively would be cheap (a few read-only `Arena::read` calls), but would require an `FXBZ` wire-format bump (v3 -> v4) and cross-platform native rebuilds. Raw `g_PlayerCameraYaw` also goes stale whenever `g_Player == 0` or control is disabled (opponent possession, menus, passes) and immediately re-latches to live `Sg_CameraGetYaw()` on every fresh press from neutral or >20° turn (`0.349 rad`). Live `Snapshot.Camera` yaw is therefore more honest on fresh presses, turns, and possession changes and never points the wrong way before a press; keeping live camera yaw with zero native ABI change is the right trade-off.
   - Verified `BlitzRadar.ManualBForwardAngle` directly against `BlitzRadar.PoolBounds.Map` step displacement (`Map(cos(yaw)*step, sin(yaw)*step) - Map(0, 0)`) across both attack directions `(0, +1)` and `(0, -1)` — exact match with no axis or mirroring error. Live Manual B `pad-stick U` confirmed `camYaw 21.6°->22.0°`, `cueDeg -112.0°`, `arrowRadar = moveRadar = -111.9°` (`0.1°` diff).
   - Found that `BlitzState.Decode` did not reset runtime-only `CameraYaw`, leaving an earlier match's yaw on `BlitzState` when decoding a halftime team-menus record (`bltz0200`, `FlagSetUp`). Fixed in `d291e147c`.
   - Verified `DrawManualBCue` draws before the swimmer loop in `BlitzRadar.DrawNow`, so the translucent inner rim wedge and small outward rim tick never hide dots, arrows, rings, or the ball.

3. **Cost & gating (verified).**
   Mode strings are cached static literals (`ModeLabels`), updated only on `_modeKey` change (0 B/frame allocation). `ShowManualBCue` draws only in Manual B with a finite camera yaw, drawing nothing in Auto or Manual A. Tutorial (`FlagTutorial`) hides both the mode badge and the rim cue.

4. **Lua API & versioning (verified).**
   `movement` (`"auto"`, `"manual_a"`, `"manual_b"`, omitted in tutorial) and `camera_yaw` (radians, omitted when unavailable) on `ffxu.blitz.state()` are read-only (`ReadOnly` table wrapper), documented in `docs/modding.md`, omitted in team menus (`FlagSetUp`), and `ffxu.blitz.state()` returns `nil` outside a match and team menus. No API version bump (`CurrentApi` remains 17) is needed: both are purely additive optional read-only fields on an existing API 7 table, matching lane B362's `asleep`/`sleep` addition within API 7; existing API 7+ mods are unaffected and callers already nil-check optional fields.

## Fixes

- `1851932a4` `lane(blitz-mode-badge): boost radar mode badge size and contrast` — updated `.blitz-radar-mode` / `.blitz-radar-classic .blitz-radar-mode` in `ffxu.uss`; `BlitzModeBadgeTests.ModeBadgeStyleIsReadableAt720pInBothLooks` failed before (`14px` < `16px`) and passed after.
- `d291e147c` `lane(blitz-mode-badge): clear stale CameraYaw on BlitzState.Decode` — reset `CameraYaw = float.NaN` in `BlitzState.Decode`; `BlitzModeBadgeTests.DecodeClearsStaleCameraYaw` failed before and passed after; added non-tautological `ManualBForwardAngleMatchesPoolBoundsMapDisplacementInBothAttackDirections` and expanded `ModdingTests.Api7ExposesBlitzMovementModeAndCameraYawReadOnly` (`camera_yaw` read-only, `team_menus` nil, inactive nil).

## Checks (at `d291e147c`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "Blitz|Modding"`: `220/220` passed (`0` failed, `0` skipped).
- Live (`x-boss` headless, devsave 24, `--fresh`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge-review`):
  - 1280×720 `--blitz-diagonals --blitz-shots=review-shots-720`: `PASS (diagonals probe: 32/32 directions measured, 0 Manual A angle failure(s))`, `log-scan: ok: 0 exception/error line(s)`.
  - 3440×1440 `--size 3440x1440 --blitz-diagonals --blitz-diagonals-mode=shots --blitz-shots=review-shots-1440`: `PASS (diagonals mode shots captured)`, `log-scan: ok: 0 exception/error line(s)`.
  - Visually inspected all 12 review PNGs (`review-shots-720/`, `review-shots-1440/`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge-review tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 PASS`, `3/3` exact map/update matches (`7: 9.224`, `15: 6.896`, `27: 6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes (`--host x-boss clean --all`, `--host x-left clean --all`) and temporary `.build/player`, `.scratch/xleft`, `.scratch/sweep`.

## Follow-ups

- Optional low-priority test-harness hardening: in `BlitzSelfTest.Diagonals.cs`, `--blitz-diagonals-mode=shots` (`shotsOnly`) sets `total = 0` and does not assert that all 3 mode captures ran if a future regression broke mode switching.

## Owner check

In a blitzball match, press Triangle to switch between `Auto`, `Manual A`, and `Manual B` (and press F7 to check Remastered and Classic looks): confirm the bottom-left radar badge is crisp and readable over bright pool backgrounds, and the faint camera-forward rim wedge/tick appears only in Manual B and matches where pressing Up swims.
