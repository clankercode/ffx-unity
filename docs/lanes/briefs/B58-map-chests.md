# Lane B58 `map-chests`: opened chests drawn as opened on the map

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner, 2026-12-04: opened chests should look opened on the map. The minimap and the room map mark chests by their
model (`f002`, `f170`: `MapMarkers.cs` around line 97) and draw every one the same, opened or not.

## What to do

1. **Find the flag.** Find what the game itself uses to remember an opened chest: the treasure flag in the save that
   the chest's script checks (lane B16's pickup work knows the grant path), or the chest model's opened motion.
   Use whichever the game uses, so an opened chest stays opened after a reload. Say which, and why, in the report.
2. **Draw it differently.** An opened chest gets an open or hollow icon, dimmer than a closed one, on both the
   minimap and the room map. Closed chests stay as they are.
3. **Check.** A developer save with a chest you open during the run: the map shows it closed before and opened
   after, and still opened after a reload. Pictures of both, on Besaid beach (devsave 7) or whichever save has a
   chest you can open.

## Checks

- The 3-save sweep (7, 15, 27) stays exact.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). An EditMode test for the opened and
  closed icon choice.
- No cost round: this draws a handful of icons.

## Files you own

`MapMarkers.cs`, the map's marker drawing, the native read if you need one (a new file, not `battle.rs`), and their
tests. Nothing else.
Other lanes now: underwater (R8, `battle.rs`), flora (R9), controls-extra (B54), upscale-check (B55),
battle-cameras (B52), menu-flash (B56), blob-shadows (B57), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/map-chests/REPORT.md`: which flag the game uses, the pictures before and after, and the checks with
their numbers. Commit on `lane/map-chests`.
