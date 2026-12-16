land with follow-ups (1d966bea2, no code changes by the review)

# B486 battle-grid-rows review (Sonnet, medium)

## Findings (no fixes needed)
1. Cause and class: the fix keeps the measure label out of every `FitLongLabels` list's `Root`
   (`MenuList.HomeMeasure`, label in `Root.parent`). `BattleMenuView` `_commands` and `_targets` share one code
   path, so both are covered, in list and grid layout. `MakeMeasure`/`BaseWidth` are the only places that add it.
2. Side effects of the label in `Root.parent` (the battle panel), read from the code:
   - Nothing walks the panel's children: `BattleMenuView` has no `childCount`/`IndexOf`/`ElementAt` on `_panel`
     (its `childCount` uses are on row parts); `UiOrderTests` index the UI root, not the panel.
   - The panel is not a wrapping container, and the lane's layout tests show unchanged heights.
   - Two lists share the panel: `_measure` is a per-list field, so each keeps its own label.
   - `HomeMeasure` runs on every `BaseWidth`, so a re-parented list's label follows; a null parent falls back to
     `Root` until it has one. Hiding `Root` no longer hides the label's style source.
   - Minor, no action: a list whose `Root` is removed for good leaves its label in the old parent. Lists live as
     long as the view, so nothing leaks in practice.
3. B441's target-name tests (`BattleMenuTargetName`, `BattleMenuListFit`) pass.
4. Tests fail without the fix: I reverted `dfaf224c6` locally (not committed) and ran `BattleMenuGridRowHeight`:
   3 run, 1 passed, 2 failed (`TwoColumnGridRows...`, `TheMeasuringLabelNeverJoinsTheLayoutOfTheRows`); the list
   test passes both ways, as the lane said. Restored; the tree is clean.
5. Follow-up 1 (631x1343 UI 75 %, rows 43.1 vs 45.6 px): it is B441's, not 219's. The failing check
   (`CheckStagedTargetNames`, "rows of different heights") and the wrapping Target row body (`WrapUnderName`,
   `#targets .ui-row-body`) both arrived with B441 (`6fe3e03f1`..`dcb204fdd` adds 129 lines to the self-test; the
   219 stylesheet has no `ui-row-body`). The lane showed it is identical before and after this fix, so it is not
   from the measure label. Not fixed here (not a one-line part of the same cause). Keep it as a follow-up.
6. `ShopView` also calls `SetColumns`, but never sets `FitLongLabels`, so it creates no measure label and adds no
   child to its wrapping `Root`. Not affected.

## Checks
- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- EditMode, the lane's filter: 64 total, 63 passed, 0 failed, 1 skipped (the fiend-names test, needs `FFX_GAME_DIR`).
  Logs: `review-check.log`, `review-test.log`, `review-revert.log`.
- No live pictures rerun (no drawing change). I did not open the lane's four PNGs.

## Follow-ups
- B441's Target-row height check at 631x1343 UI 75 % (43.1 vs 45.6 px) still fails; own lane.
- The shop was never checked live (not needed by this cause).
