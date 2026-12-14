# B350 menu-chrome: mouse Back on the Triangle menu, nicer scroll bars, overdrive hover text

Owner bug reports (2026-12-14, build 179). Text copies with screenshots (no saves) under
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/`:
- 2121 (`2026-12-14_2121_hiku20/`): "the triangle menu needs a 'back' button that works with the mouse. maybe in
  bottom right, noninvasive."
- 2133 (`2026-12-14_2133_hiku20/`): "the scroll bars in all these menus are ugly."
- 2205 (`2026-12-14_2205_sins02/`): "on the overdrive menu, when we hover the overdrive modes, it should show their
  description. right now hovering does nothing, and you have to click them but that's not ideal."

## Do

1. A small Back button, lower right of the Triangle (field) menu and its pages, that does what Back/mouse-back does
   now (one level up; closes at the top). Out of the way, matches the menu's look in both looks.
2. One scroll bar style for every FFXU UI Toolkit menu (`UI/Resources/*.uss`: thin, rounded, the menu's colours,
   no default Unity arrows), defined once and used everywhere (fix the class: grep every ScrollView/Scroller).
3. Overdrive modes page: hovering a mode shows its description, the same text and place a click shows today;
   moving off returns to the selected mode's text. Fix the class: other pages whose rows show a description only on
   click should show it on hover too (list which ones you changed).
4. EditMode tests that fail first where it can be tested without the game (hover → description, Back button acts).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|StatusPage|PcMenu|Overdrive|Scroll"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome`), developer saves only, both looks:
  pictures of the Back button, three menus with scroll bars, and the overdrive page with a hovered mode.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/menu-chrome/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, tests, pictures,
and an owner-check line. Commit it last with `git add -f`.
