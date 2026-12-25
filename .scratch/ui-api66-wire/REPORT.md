ready 1f4ef2008491a5d186a4c82a90d7740adf9912ef

# ui-api66-wire, fix round 3

P1 to P4 of review 3 are fixed. P5 was not in this brief and is still open.

## Red to green

30 of 37 new cases failed on the old code; all 37 pass now.

| | Red | Before | Fix |
|---|---|---|---|
| P1 | 16 of 16 | Field under 40 wide, or not clickable, at 5 to 55 of 101 widths | A field's least width is its label plus its own width (120 if none), at most the line, so it wraps |
| P2 | 4 of 4 | `+` past the line at 12 to 32 of 140 widths | `LineGap` comes off the room of an item that is not first |
| P3 | 6 of 12 | Long label on one line after the section opens | `FitsAgain` for checkboxes and text fields |
| P4 | 4 of 4 | `+` past the column at 8 or 9 of 16 widths | `EndNumber` redraws the number, also when the mod's own `ui.set` ended the edit |

Of the other 7, 6 are P3 inside a line. The seventh guards P1: with the trial fix alone, a field that left its line kept its least width and stood out of a column. Fixed too.

## Checks at 1f4ef2008

- `tools/unity.sh check`: `FFXU compile ok`
- `check-test-filter.py --base d71fcf605`: ok, all 9. `check-privacy.py`: clean
- `git merge-tree --write-tree ffxu-dev HEAD`: exit 0
- The brief's EditMode filter, run twice on the same commit, 1511 tests, 1 skipped (needs the game):
  - First: 1509 passed, **1 failed**, `TasksGoWithTheirModOverAHundredReloads` (one old mod not collected)
  - Second: 1510 passed, 0 failed
- That test failed the same way today at 06:03 in `mp-scene-actors`, which has no API 66 code. It looks like a flake; I did not find its cause.
- Review 3's probes: 326 of 336 pass. The 10 failures also failed for the reviewer: 6 are P5, 2 are a column 19 units wide, 2 never reach their value (real clock).

## Know before landing

- A line with a text field now wraps sooner.
- This worktree's native plug-in predates the merge. Run `tools/native.sh build linux` and `install-unity linux` before a player build here.

Not checked: anything live; Windows, IL2CPP, the pad; review 2's own probes were not run again.

Left in `.scratch/`: `unity-mirror`, and `fix3-*` here (evidence).
