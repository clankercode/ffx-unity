# B309 warp-settle: self-test warps settle on "room shown", not player control

## Why

The B296 review found that `WaterSelfTest`'s `Warp` (`Look/Water/WaterSelfTest.cs` ~594) waits for
`FallingWaterPlace.Settled`, which needs `World.PlayerControl` (or a battle). Rooms that open in a cutscene (znkd07,
bvyt10) never give control, so the self-test times out there. Build 164 fails the same way, so the bug predates B296.
`FallingWaterPlace` already has a `RoomShown` check, but only uses it on one path.

About 20 self-tests warp with `RequestMapJump` (`grep -rln RequestMapJump unity/FFXUnity/Assets/FFXU/Runtime`), and
each has its own "settled" wait. This is the class to fix, per RULES "Fix the class, not the instance".

## Do

1. **One shared helper.** Add a small static helper for self-tests, e.g. `SelfTests/WarpWait.cs`. It answers "the
   warped room is shown": the snapshot's map is the target, there is no map change, the room's view has loaded
   (`StateView3D` level equals the world level, the way `SkyToggleSelfTest` checks it), and the loading cover is
   gone. Add an optional "and the player has control" mode for tests that need to walk or open menus. Keep it
   allocation-free per frame.
2. **Use it in every warping self-test.**
   - A test that only looks at the room (water, fire, foliage, SSAO, shadows, sky, rooms-3d, missing geometry,
     model detail, HD faces/sleeves, look-switch, pose) waits for "room shown".
   - A test that needs input keeps the control mode (shop, arena, blitz, minigame, tutorial, autosave, room-warp).
   - List each test you changed, and each one you left alone and why, in the report.
   - Behaviour where control does come must not change: same waits, same extra settle time.
3. **WaterSelfTest and FallingWaterPlace** use the helper. The water self-test can then reach znkd07 and bvyt10.

## Tests

- EditMode tests for the helper's rule on plain snapshots, with no game: map mismatch, map change, view not loaded,
  cover up, control off with room shown, and control mode.
- Check that the new tests fail without the change: revert the helper to the control-only rule and note which tests
  fail.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "WarpWait|Water|FallingWater|SelfTest"`.

## Checks (live, on x-left)

Use the 165 player first (`tools/xleft.sh sync /data/progress/ffxu/165-mod-actions/linux64`) to show the timeout,
then your own build (`tools/unity.sh build`) to show the fix.

- The water self-test with a warp to znkd07 and to bvyt10 (read `WaterSelfTest.cs` for the flags): it times out
  on 165 and passes on yours.
- One control-mode test (shop or arena) and one look-only test that doesn't warp into a cutscene room (fire or
  foliage) still pass on yours.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/warp-settle tools/xleft.sh sweep 7 15 27` stays exact.

## Report

Write `.scratch/warp-settle/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the helper, the list of tests changed and left alone, the mutation, and the live runs.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/warp-settle`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Players only through `tools/xleft.sh`, with `--host x-left`. Developer saves only; never `.scratch/owner-*` saves
  or `~/.config/unity3d/`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; wait on the
  PID. Never end your turn to wait.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
