# B458 free-cam-pitch: the free camera can look further up

Owner request, 2026-12-16 (build 209): "The free camera seems to have a locked maximum angle from horizontal. Whatever
it is, it's too conservative. I want to be able to point the free camera more 'up' than I can currently."

## What is known

- `unity/FFXUnity/Assets/FFXU/Runtime/Cameras/CameraModes.cs`: `Look(dt)` (about line 554) clamps the shared `_pitch` to
  `MinPitch = -35, MaxPitch = 75` (line 95). Unity pitch is positive looking down, so the free camera can only look
  35° up (and 75° down).
- `Look` is shared by the Free, Third and First views. Third clamps again for its boom (`Mathf.Clamp(_pitch, -10, 70)`,
  about line 623). First uses `_pitch` directly (about line 677).

## Do

1. Give the free camera nearly the full range: up to 89° up and 89° down (stop short of 90 so the view never flips).
   Change only the free camera; leave First and Third as they are (e.g. `Look` takes the mode's limits, or the
   limits come from a small pure function per mode).
2. A test that fails first: an EditMode test that pins the free camera's limits (e.g. the pure limits function says
   Free allows -89..89, First -35..75) and fails on the old code. Put it in a new
   `Tests/EditMode/FreeCameraPitchTests.cs`, comments read as prose.
3. Check the free camera's movement still feels right when looking nearly straight up or down (forward moves along
   the look; strafe stays flat): read the code and say so in the report.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "FreeCameraPitch|FirstPersonTurn|ThirdPersonView|CameraCull|PauseHolds|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- No live run is needed.

Runner: glm-5.3-flash (owner's pick: small).
