# B446 mod-actions-scroll: the Save Editor list doesn't jump; a fixed-height description

Owner reports, build 203, Remastered, Esc › Mods › Save Editor. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0737_omeg00/`: "when mousing over "omega Ruins: Fixed Chests" then to "omeg00 Center Platform
   [Closed]", the description text at the bottom changes from 2 lines to 1 and the main scrollable area gets bigger,
   this causes it to change the UI in an unexpected way. This shouldn't happen. The description text should be
   smaller, too, and the status msg at the bottom or whatever that is."
2. `.scratch/owner-2026-12-16c/reports/2026-12-16_0744_omeg00/`: "when scrolling up/down using arrow keys, the selection jumps when the scroll bar
   moves. like i'll press down from thrust kick (in screenshot) 4 times, then stone breath will be selected and in
   the place of thrust kick."
3. `.scratch/owner-2026-12-16c/reports/2026-12-16_0745_omeg00/`: "that was 4x down presses. it went: thrust kick -> stone breath -> aqua breath ->
   doom -> stone breath [and also: scroll position moves, white wind now visible]"

## What is known

- `Runtime/UI/ModActionsView.cs` draws the page; B435 small-ui-fixes-3 last changed it (pad reach to the bar).
- Item 3 looks like the selection index and the scroll offset fighting: the list scrolls and a re-layout keeps the
  old row under the cursor, or a re-sort or re-measure moves rows under it.

## Do

1. The description and status area has a fixed height (enough for its longest text, smaller type), so the list
   never resizes when the hover changes.
2. Up/Down moves exactly one row, every time, whatever the scroll does; the selected row stays visible. Wheel and
   mouse hover keep working.
3. Tests that fail first: four Down presses from a mid-list row land four rows on; the list height is stable across
   descriptions.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModActions|MessagePages|SaveEditor|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- One picture before and after with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-actions-scroll`, developer saves only.

Runner: glm54 (small UI work).
