ready f0aef7933

# Lane B446 mod-actions-scroll: report

Owner (build 203): the Mods list grew and shrank as the pointer went from a two-line description to a one-line one;
Up/Down jumped back to the row under the pointer.

## What changed
- `pc-menu.uss`: the description keeps one height (38 px, two lines of 13 px type), the status line one line
  (18 px, 12 px type); what does not fit is cut with an ellipsis.
- `ModActionsView.cs`: rich rows and inline buttons pick on a mouse `PointerMoveEvent` only. UI Toolkit also sends an
  enter, with no move, to each row that scrolls under a pointer standing still: that was the jump. A list rebuilt on
  row 0 now scrolls there.
- `ModActionsViewTests.cs`: 6 tests. Stayed in C# (UI Toolkit events).

## Tests (logs beside this report)
- Before the fix, `tools/unity.sh test EditMode "FourDownPresses|TheListKeepsItsHeight|TheDescriptionAndStatusLines|AListRebuiltWith|ARebuildKeeps"`
  (`tests-before2.log`): 6 run, 1 passed, 5 failed: rich FourDown ("Down press 1 of 4: expected 6, was 3"), the style
  rules, the list's box; two failed on test setup; re-run with the change reversed (`tests-rev2.log`):
  `AListRebuilt…` fails (row 0 at y −5375 after a filter), the plain-rows FourDown passes before and after.
- On the commit tree: the same command 6/6 (`tests-new-final.log`), `tools/unity.sh check` compile ok
  (`check-final.log`), the brief's filter 83/83 (`tests-brief-final.log`).

## Live (x-boss hidden, 1280x720, developer save 108)
- Before, build 210's player: `--selftest-mod-actions --devsave=108 --mods --assume-focus --mute --mod-actions-shots=shots`: PASS.
- After, this lane's player, same command: PASS; a temporary log: pointer resting on
  row 1, four Down presses: cursor 3 → 7, list scrolled 166 px. List 216 px (Esc) / 361 px (Settings › Mods) for every text; the
  longest description found (155 chars) is one line.
- `--selftest-save-editor --devsave=108 --mods --language=en --assume-focus --mute`: FAIL on both players at the same
  step ("MapView did not become ready in omeg00"). Not this lane's.

## Stills for the lead (I cannot view pictures)
`.scratch/mod-actions-scroll/stills/before/` and `stills/after/`: `05c-cheats-on-spheres.png` is the rich
page like the owner's; `05-granted.png` and `05d-spheres-granted.png` carry a long status line.

## Known not to work
- A description over two lines, or a status line over one, is cut with an ellipsis.
- The status line stays under the description; "at the bottom" was not read as a move.

## Follow-ups
- Tooltip for a cut text.
- B454 follow-up (a) is not the cause (`ARebuildKeepsTheSelectedRowInViewAndTheScrollStill` passes before and after).
- Other views that still pick on `PointerEnterEvent` (the mod logs bar).
