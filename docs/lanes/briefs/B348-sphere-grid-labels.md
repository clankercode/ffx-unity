# B348 sphere-grid-labels: sphere grid text never wraps; drop the floating node box

Owner bug reports, build 179, Sphere Grid (2026-12-14). Text copies with screenshots:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/`
`2026-12-14_2214_sins02/`, `_2218_sins02/`, `_2227_sins02/` (`report.md`, `screenshot.png`; no saves).

- 2214: "the 'unlocked by' in bottom left shouldn't split the names over multiple lines like that. and if the list
  of names gets too long it should expand the box rightwards."
- 2218: "The characters in status box 'defense +3' showing next to Kimahri's position ... shouldn't be split over
  multiple lines either."
- 2227: "the passive floating box 'Defense +3' next to rikku's position is kind of annoying ... get rid of it. the
  one in the lower left is fine. the ones on hover are also fine."

## Do

1. Remove the passive floating node box that sits next to the current character's position. Keep the lower-left
   details box and the hover boxes.
2. No word or name in any Sphere Grid box splits over lines: the "Unlocked by" list and every node/status label
   (fix the class: find every box in `UI/SphereGridView.cs` whose text can wrap mid-name). Boxes grow to the right
   to fit their text, up to a cap at the screen edge; past the cap, wrap only between whole names.
3. EditMode tests that fail first (layout rules without the game: long name lists, 7 names, JP text).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels`) with the Sphere Grid self-test
  (`--selftest-sphere-grid` or what `SelfTests/SphereGridSelfTest.cs` takes), developer saves only: pictures of
  the lower-left box with a node unlocked by several characters, and the grid with no floating box. Both looks.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/sphere-grid-labels/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, tests (fail
before / pass after), pictures, and an owner-check line. Commit it last with `git add -f`.
