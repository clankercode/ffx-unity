ready 53b6f1876

# ui-api66-wire, fix round 2

N1 to N6 of review 2 are fixed (`bb79e61c7`), and `ffxu-dev` `d71fcf605` is merged in (`53b6f1876`).

## Red to green

51 of 73 new cases failed on the old code. All pass now, with 15 added later that were not run on the old code.

| | Red | Fix |
|---|---|---|
| N1 | 4 of 5 | A section's room is counted as if its scrollbar were always up |
| N2 | 15 of 30 | A control in a line gives up width, at 190 to 400 wide |
| N3 | 5 of 5 | The plain body is back before the scroll area goes round it |
| N4 | 6 of 6 | The value gives up its padding; in the narrowest, `+` and `−` stand over and under it |
| N5 | 2 of 3 | A button down counts as use of the mouse, and so does the wheel |
| N6 | 19 of 24 | A label gets at most 45% of the widest its window can be, and wraps |

Also fixed: a text field was never under 120 wide, so it stood out of narrow lines and columns.

Review 2's own probes, merged code: 0 of 1392 combinations flicker (81 before). Their one failure is the API 65 window over the HUD, which the review lists as not this lane's.

## Merge

- `CurrentApi` 68, both comments. `ModHost` loads and stops 63, 66 and 67.
- `ModTextFields`: both rules in `InputFree` and `Settle`; `AfterQuestion` asks `BugReportUp`.
- `docs/modding.md`: 66 before 67 and 68, all code fences close.

## Checks at 53b6f1876

- `tools/unity.sh check`: `FFXU compile ok`
- `check-test-filter.py`: ok. `check-privacy.py`: clean
- The brief's EditMode filter: 1474 tests, 1473 passed, 0 failed, 1 skipped (needs the game)

## Know before landing

- In a section with a `max_height`, a control may go under its label up to 14 units early, even with no scrollbar showing.
- This worktree's native plug-in predates the merge and lacks 14 functions the C# calls. Run `tools/native.sh build linux` and `install-unity linux` before a player build here.
- `docs/modding.md` has two `## Live reload` sections, on `ffxu-dev` too.

Not checked: anything live, so nobody has seen N4's stacked buttons; Windows, IL2CPP, the pad.

Left in `.scratch/`: `unity-mirror`, and `fix2-*` and `merge-dev.py` here (evidence).
