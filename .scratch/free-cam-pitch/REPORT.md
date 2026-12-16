ready 1248c03bf

## What changed

`unity/FFXUnity/Assets/FFXU/Runtime/Cameras/CameraModes.cs`:

- New pure function `CameraModes.PitchLimits(CameraMode mode)` returns the pitch limits per mode: the free
  camera now gets (-89, 89) — nearly the full range, one degree short of vertical on both ends so the view
  never flips (Unity pitch is positive looking down, so -89 is 89 degrees up). First and Third keep the old
  shared (-35, 75); Third still narrows to (-10, 70) for its boom, unchanged.
- `Look(dt)` takes the mode's limits as a parameter instead of the old shared constants, and its three call
  sites (Free, Third, First) each pass `PitchLimits` for their own mode. Only the free camera's range grew;
  nothing else about First or Third changed.
- New test `Tests/EditMode/FreeCameraPitchTests.cs` pins the limits: free -89..89, never reaching ±90,
  first/third -35..75.

## Fails-first run

The test was written first and run once while `PitchLimits` still returned the old (-35, 75) for Free:

- `nice -n 15 tools/unity.sh test EditMode "FreeCameraPitch"` → FAILED as expected: 3 tests, 1 failed —
  `TheFreeCameraLooksNearlyVerticalBothWays` expected -89, was -35 (see .scratch/free-cam-pitch/test-fails-first.log
  and test-fails-first-results.xml). An earlier attempt wrapped the command in an outer `flock .scratch/unity.lock`,
  which deadlocked against unity.sh's own lock; the job was stopped and rerun without it (unity.sh takes the lock
  itself).

Then the Free branch was set to (-89, 89) and the full filter run below passed.

## Checks

- `tools/unity.sh check` → check OK ("CHECK OK", editor fallback, no error CS lines)
- `tools/unity.sh test EditMode "FreeCameraPitch|FirstPersonTurn|ThirdPersonView|CameraCull|PauseHolds|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` → exit 0, 90 tests: 90 passed / 0 failed / 0 skipped
  (TestResults in .scratch/free-cam-pitch/test-final-results.xml).

## Movement when looking nearly straight up or down (read from the code)

In `Free()` the three move directions split by rotation, which keeps the controls right at the new limits:

- Forward (`rotation * new Vector3(0, 0, move.z)`) uses the full look rotation, so W moves along the look —
  at -89 degrees that is nearly straight up, as wanted. `Quaternion.Euler(pitch, yaw, 0)` applies yaw about
  world up and pitch about the yawed axis with no roll, so 89 degrees cannot flip or roll the view.
- Strafe (`flat * new Vector3(move.x, 0, 0)`) uses the yaw-only rotation, so A/D stays flat at any pitch.
- Q/E up/down (`Vector3.up * move.y`) is world-vertical at any pitch.

One expected consequence: looking straight up, forward's horizontal component is only sin(1°) ≈ 1.7% of
speed, so holding W climbs almost in place. That is inherent to moving along the look; A/D and Q/E still
cover horizontal and vertical movement exactly.

## Follow-ups

- None blocking. If the owner wants an even bigger range (or a per-mode setting), `PitchLimits` is the one
  place to change.

## Left in .scratch/free-cam-pitch/

- `PROMPT.md`, `REPORT.md` (this file), `test-fails-first.log`, final test log `test-final.log`.
