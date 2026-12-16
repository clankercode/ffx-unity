ready 5093d4aa4
(5093d4aa4 is the last code/doc commit on lane/battle-grid-rows; the report commit after it only adds this file.)

# B486 battle-grid-rows: report

## Cause (proven live and in EditMode)
B441 (battle-small-4) added a hidden measuring label (`MenuList._measure`, class `ui-copy ui-row-label`,
`position: Absolute`, `visibility: Hidden`) and added it as a child of the list's `Root`. The 2-column grid is
`Root` with `flexDirection Row` + `flexWrap Wrap`. In this Unity version an absolute child of a wrapping flex
container still takes part in the wrap layout, so every row became as tall as the whole grid (row height = sum
of both rows).

Evidence (LayoutHost, fit vs plain rows of the same 4-name grid):
- 631x1343, UI 75 %: fit rows 98.9 x4, plain 48.2 48.2 50.7 50.7.
- 2005x1343, UI 75 %: 91.5 vs 45.8.
- 1920x1080, UI 100 %: 88.3 vs 44.2.
It is not a narrow-window problem; the window size only changes the numbers.
Hiding the label (`display: none`), moving it to the parent or removing it restores the heights; changing its
class or the root's `alignContent` does not. The 1-column list is not affected (test passes before and after).
Live "before" pictures (the code of build 220) show the same tall rows.

## Fix (`dfaf224c6`)
`MenuList.MakeMeasure` no longer adds the label to `Root`. A new `HomeMeasure()` keeps it in `Root.parent`
(the panel) so it still inherits the rows' font and `BaseWidth` measures the same as before. B441's target-name
fix is unchanged. C# only; nothing is exposed to Lua.
`5093d4aa4` adds a note in `Runtime/UI/README.md` about where the measure must live.

## Tests that failed first (`2ca678462`, `BattleMenuGridRowHeightTests`)
- `TwoColumnGridRowsWithFitLongLabelsAreAsTallAsWithout`: FAILED before the fix (rows 98.9 vs 48.2 etc.), passes
  after. Windows: 631x1343 at 0.75 and 1, 2005x1343 at 0.75, 1920x1080 at 0.75 and 1, 1280x720 at 1.5.
- `TheMeasuringLabelNeverJoinsTheLayoutOfTheRows`: FAILED before (label found in `Root`), passes after.
- `ListRowsWithFitLongLabelsAreAsTallAsWithout`: passes before and after (guards the list case).

## Checks
- `tools/unity.sh check`: `FFXU compile ok` (exit 0), run after the last commit's README edit.
- EditMode, filter `BattleMenuGridRowHeightTests|BattleMenu|MenuList|BattleUiSmall|LabelFit|BattleMenuListFit|`
  `BattleMenuTargetName|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  total 64, passed 63, failed 0, skipped 1 (`EveryFiendNameInEveryLanguageFitsWholeInATargetRow`, needs
  `FFX_GAME_DIR`). Logs: `test5.log` (after), `test1.log` (first failing run, exit code 2).
- Live, `BattleUiSmallSelfTest` on x-boss, hidden, Mono build:
  - 1920x1080 UI 100 %: PASS ("all 5 battle-ui-small stills captured and verified").
  - 631x1343 UI 75 %: FAIL in the Target-rows check (B441's `CheckStagedTargetNames`: "rows of different heights
    (43.1 and 45.6 px)"). Identical before and after the fix, so not caused by it (see follow-ups).
  Logs: `run-before-631.log`, `run-before-1080.log`, `run-after-631.log`, `run-after-1080.log`;
  build logs `build-before.log`, `build-after.log`.

## Live before/after pictures (`.scratch/battle-grid-rows/pics/`)
- before: `before-631x1343-ui75-items.png`, `before-1920x1080-ui100-04-battle-items.png` (rows tall, highlight
  spills out of the panel)
- after: `after-631-04-battle-items.png`, `after-1080-04-battle-items.png` (normal rows, highlight inside)
I looked at all four. The Target list at 1920x1080 after the fix shows its names whole (B441 intact).

## Follow-ups
1. `CheckStagedTargetNames` fails at 631x1343 UI 75 % (rows 43.1 vs 45.6 px), with and without this fix. A
   separate narrow-window issue in the Target `WrapUnderName` layout. I did not check build 219 or B441's own
   review sizes.
2. Other lists that add children to a wrapping `Root` could have the same mechanism. `SetColumns` is also used by
   `ShopView`; the shop was not checked live.
3. `tools/unity.sh check` was not a separate early step; compile happened in the test and build runs and again at
   the end.

## Owner check (try in a build)
In a battle at a narrow window (about 631x1343) and at UI 75 %, then at a normal window: open the Special, Skill
and Item grids and the main command list. Rows should be normal height with the highlight inside the panel. Then
pick a target: long names should show whole.

## Cleanup
x-boss run folder `/data/shared/ffxu-runs/battle-grid-rows` removed (723M). Left in `.scratch/battle-grid-rows/`:
this report, PROMPT.md, `pics/`, and the cited logs (`test1.log`, `test5.log`, `check.log`, build and run logs).
