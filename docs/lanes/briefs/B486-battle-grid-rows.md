# B486 battle-grid-rows: battle command rows far too tall in build 220 (regression from B441)

Owner reports, build 220 and 219, Remastered, Omega Ruins battle (map 258 `omeg00_a`), speed ×2, UI scale 75 %. Read
only their text, screenshots and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17a/reports/2026-12-17_0022_omeg00_a/` (build 220, window 631×1343): "the menu (bottom
   left) has like way too big item heights. i'll try to find the version where it differes." Screenshot: Rikku's
   Special submenu as the game's 2-column grid (Flee/Steal, Use/Cheer). Each row is about 95 screen px tall, and
   the selected cell's highlight spills out of the panel.
2. `.scratch/owner-2026-12-17a/reports/2026-12-17_0023_omeg00_a/` (build 219, window 2005×1343): "okay, build 219 is
   fine, and 220 has the issue with menu entry heights/sizes." Screenshot: the main command list (Attack … Item) at
   normal heights.

## What is known

- Build 219 = `6fe3e03f1`, build 220 = `dcb204fdd`. The only code between them is B441 battle-small-4
  (`b0ce424c9`, review head `d00dbc436`): `MenuList.cs` (+240), `BattleMenuView.cs`, `ffxu-battle.uss`,
  `BattleStatusChipStrip.cs`, `KoFraming.cs`. Start with `git diff 6fe3e03f1 dcb204fdd -- unity/`.
- B441 changed the shared label fit (`FitLongLabels`) used by `#commands` (since B424) and `#targets`. Among the changes:
  - a hidden measuring label (`_measure`, `MakeMeasure`) is added as a child of every such list's `Root`;
  - names are now measured on that label (`BaseWidth`);
  - a fit floor (`FitFloor`) holds a size the layout found too wide;
  - after a layout, a name the layout cuts steps down one tier (`StepDown`), down to `TwoLine` (`.ui-row-label-fit-wrap`).

  Likely suspects:
  - the measure label taking part in the grid's flex-wrap layout (`SetColumns` makes `Root` a wrapping row);
  - rows stepped to the two-line tier because the grid cells are narrow (`GridWidth`, a 631 px window at UI 75 %);
  - a step-down loop.

  Prove which one; don't guess.
- The two reports differ in window size and in which list is open. First find out whether 219 also shows tall grid
  rows at 631×1343 (narrow window) and whether 220 shows them at 2005×1343 too: bisect by build *and* by window.
- `BattleMenuView` can stage a list (`StagedIds`, `StagedColumns`, `StagedCursor`) for self-tests; B441 added
  `BattleUiSmallSelfTest`.

## Do

1. Reproduce live on x-left or hidden x-boss (developer saves only; any battle with a grid submenu, e.g. a Special or
   Skill grid), at 631×1343 and 1920×1080, UI 75 % and 100 %, on `dcb204fdd` and `6fe3e03f1`. Pictures of each.
2. Fix the cause, and fix it for the whole class: every `MenuList` with `FitLongLabels`, in both list and grid layout,
   any window size and UI scale. Battle grids (Special, Skill, Black/White Magic, Items) must look as they did in 219.
   B441's target-name fix must stay working.
3. A test that fails first: an EditMode layout test of a `FitLongLabels` grid list (2 columns, short names, narrow
   width) whose row heights match a list without the fit; and one for the narrow-window case if it differs.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleMenu|MenuList|BattleUiSmall|LabelFit|BattleMenuListFit|BattleMenuTargetName|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-grid-rows`: before/after pictures of a battle grid and the
  Target list (a long name) at the sizes above, both looks.

## Not this lane

- Anything else B441 left as a follow-up (BACKLOG "B441 battle-small-4").
