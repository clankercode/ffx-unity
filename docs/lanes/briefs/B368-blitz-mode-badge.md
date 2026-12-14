# B368 blitz-mode-badge: show Auto / Manual A / Manual B on the blitz radar, and Manual B's "up"

Follow-up of B366 blitz-diagonals (owner report 2026-12-14 17:28 `lchb08`: diagonals don't move at 45° on the radar).
B366 found the cause is the game's own **Manual B** movement mode, which steers relative to the orbiting blitz camera
and re-locks to the camera's yaw whenever the stick turns more than about 20°. **Manual A** steers relative to the
pool and gives exact 45° diagonals. The game's HUD never says which mode is active. See
`.scratch/landed/blitz-diagonals/REVIEW.md` (main tree) and `docs/dev-tools.md` (`--blitz-diagonals`).

## What is known

- `BlitzState.Movement` (0 Auto, 1 Manual A, 2 Manual B) is already decoded from the native `FXBZ` record (byte 18).
- The radar: `Runtime/UI/Blitz/BlitzRadar.cs` (`PoolBounds.Map`, `ScreenHeading`, `FacingSmoother`); the blitz
  camera's yaw is the game's `atan2(target.z - eye.z, target.x - eye.x)` (read it the way B366's probe does).
- Lua: `ffxu.blitz.state()` in `ModHost.Api7.cs` (or the newest API file) does not expose the mode yet.

## Do

1. A small mode label on the radar (`Auto`, `Manual A`, `Manual B`), in the radar's own style, both looks, readable
   at 1280x720 and 3440x1440, not over the dots. Lua first if the radar's HUD hooks allow it; otherwise C#.
2. In Manual B only: a faint camera-forward tick or wedge on the radar's rim showing which way "Up" steers right
   now (the latched yaw if the game exposes it, else the camera's yaw; say which and why). Hidden in Auto and A.
3. Expose `movement` (and the camera-forward angle if cheap) on `ffxu.blitz.state()` for Lua mods; document it.
4. No per-frame allocation or string building (label strings cached per mode), no native changes unless the latched
   yaw needs one (then read-only, bounds-checked, refuses with no match).
5. Tests that fail first: label per mode, wedge only in Manual B, wedge angle from a given camera yaw, Lua field.
6. Tighten B366's probe: in `BlitzSelfTest.Diagonals.cs` assert `|err(arrow-exp)| <= 2°` on every Manual A direction
   and remove the unused `moveGameDeg` / `DirSpec.Dpad` / `MakeDpadState`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|Modding"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge` (developer saves only): `--blitz-diagonals` and a
  picture of the radar in each mode, both looks; look at them yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Changing the game's steering rules or the Triangle menu; remapping controls.
