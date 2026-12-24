ready c57ba5224

# ui-api66-wire, fix round 1

All 13 findings of review 1 are fixed, and three related faults I found on the way.

| Commit | What |
|---|---|
| ac29f0e49 | Failing tests for the findings |
| 8f009a1d5 | The 13 fixes, docs |
| f9c8cad54 | M3's fault in `choice` too; sliders in many columns of a widthless window |
| 9675eeab9 | Seen live: Down, pressed to walk, also scrolled a window by its scrollbar |
| c57ba5224 | Docs: line wrap only |

## Red to green

Red on the code before each fix: 39 of 175, then 4 of 6, then 4 of 4. All 47 pass now.

| Finding | Red | Now |
|---|---|---|
| M1, M2 | 3, 2 | Nothing is squeezed; a window with a `height` scrolls |
| M3 | 15 | The number goes under its label, then drops its track |
| M4 | 2 | Columns ask for their own width |
| m1 | 2 | The field has the keys again |
| m2, m3 | 2, 1 | A resting mouse takes no key |
| m4 | 3 | Label and value belong to the control |
| m5 | 3 | Two units of slack, or one screen pixel if larger |
| m6 | 1 | A box without `h` grows to its words |
| m7, m8 | 1, 1 | Flush; told once |
| m9 | 2 | Long tabs wrap |

One more red: a window with a `height` over the HUD's room jumped between two heights.

## Checks at c57ba5224

- `tools/unity.sh check`: `FFXU compile ok`
- `check-test-filter.py`: ok. `check-privacy.py`: clean
- Brief's filter, widened: 1286 tests, 1285 passed, 0 failed, 1 skipped (needs the game)

## Live (hidden, muted, x-boss, 1280x720)

All 13 checked in Remastered; M1 to M4, m5 to m7 and m9 in Classic too. Five sessions, no exceptions or errors of ours.
Pictures are from f9c8cad54, the scrollbar fix from 9675eeab9. One session lost its window focus at the start and heard no
mouse; the other four did.

## Know before landing

- Merge: the same four files conflict as in m10. In `AfterQuestion` use `ffxu-dev`'s `BugReportUp`.
- `BugReportTests.EveryCapturingView...` passes now only because it looks for the text `BugReports.Active`. The fault it
  named is fixed on `ffxu-dev`, not here.
- A chart box with its own `h` can still be too small for its words.

Not checked: pad live, other resolutions live, Windows, bundled mods' windows by eye.

Left in `.scratch/`: `unity-mirror`, `fix1/` and `fix1-*` (evidence).
