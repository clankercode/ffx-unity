# B351 sins-speed: game speed has no effect in the sins02 field

Owner bug report 2026-12-14 22:11 (build 179, `sins02`, map 203, inside Sin, field, speed 2x): "for whatever reason,
game speed doesn't affect this room. (still works in battle)". Text copy (no saves):
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/`
`2026-12-14_2211_sins02/` (`report.md`, `snapshot.txt`, `player-log-tail.txt`, `screenshot.png`, `map.png`).

## What is known

- The only speed lines in the log tail are a battle's `ffx minigame: x1 for booster magic ... speed back to x3`, so
  the field case is not explained by a logged mini-game hold. The cause is not found yet.
- Speed paths: `native/ffx-unity-core/src/minigame.rs` (`reason()`: booster map table `map_excluded`, clocks,
  challenge, patrol, conveyor), `Runtime/UI/MinigameSpeed.cs`, the game's own speed control
  (`ffx_pcui::spdctrl`), and anything else that can pin a room to x1 or skip the speed-up silently.

## Do

1. Reproduce: a developer save or a warp into `sins02` (and its neighbours `sins00`-`sins07`) at x2/x4. Measure
   game updates per second against x1. Find the cause (a booster table entry, a story flag, a room script clock,
   a held reason never logged, or something else). Log every reason that holds x1, once per change.
2. Fix the class: whatever keeps this room at x1 must not keep any other room at x1 by mistake. Run a census over
   all field rooms (static, from the tables and rules) and list every room held at x1 and why; any hold without a
   real mini-game is a bug to fix.
3. Tests that fail first (native and/or EditMode) for the rule you change.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux` if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Minigame|Speed|GameRate"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins-speed`): `sins02` at x1/x2/x4 updates per second,
  before and after; one other mini-game room still held at x1 (e.g. a booster map); developer saves only.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins-speed tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/sins-speed/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, the census, the fix,
tests (fail before / pass after), live numbers, and an owner-check line. Commit it last with `git add -f`.
