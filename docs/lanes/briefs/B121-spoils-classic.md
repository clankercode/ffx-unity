# Lane B121 `spoils-classic`: 3D spoils in Classic too, and the game's 2D item icons

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree).
- Lane B107's brief `docs/lanes/briefs/B107-drops-3d.md`, its review `.scratch/landed/drops-3d/REVIEW.md` (main
  tree), and its code: `SpoilsModel.cs` (`SpoilsModelRules.Enabled` and `Label`, lines ~176-190),
  `SpoilsModelStage.cs`, `BattleEndView`, the Settings row in `OptionsPanel.cs` (locked in Classic, ~341-343), the
  three tests that pin Classic off, the README.
- `docs/lanes/BACKLOG.md`, the entry "B107 drops-3d, owner 2026-12-06 22:05".

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06 22:05)

Asked "3D spoils: also show them in Classic? Add the game's 2D item icons beside items (option B)?", the owner
answered "Yes".

## What to do

1. **3D spoils in Classic too.** The turning 3D spoils on the results screen show in both looks. Classic is not one
   flag: change `SpoilsModelRules.Enabled` and `Label`, unlock the Settings row in Classic, update the three tests,
   the README and B107's brief notes. Classic's results screen otherwise stays the game's.
2. **The game's own 2D item icons beside item rows** on the results screen (and anywhere FFXU draws an item list
   that the game draws with icons). Read the icons at run time from the player's own game files, never ship them,
   never commit them. Cache them per session; no per-frame decode.
3. **B107's review follow-ups:**
   - the results screen allocates about 1.4 KB per rendered frame, spoils on or off (`BattleEndView` or the host's
     frame); find it and get it to 0 (`--drops-3d-cost` measures it);
   - captions cut short on tiles under 64 px (six members and six pieces at 16:9 give 52 px): shorter labels or none
     under a size;
   - the resting-camera fallback never ran live (`SpoilsModelStage.cs:246-260`): delete it or force it once in the
     self-test.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>` (the spoils and options tests).
- Live on x-boss hidden or x-left: a won battle with item and equipment drops, both looks, 16:9 and 4:3; pictures of
  the results screen with icons and models.
- Cost on x-left `--exclusive`: the results screen in both looks (main-thread work, render thread, GPU, mean and
  p95/p99; bytes allocated per frame).
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/spoils-classic/REPORT.md` in the worktree, first line `ready <sha>`: what changed, pictures, cost,
test totals. Commit it with `git add -f` as the last commit, and stop.
