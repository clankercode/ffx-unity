ready 2494ad8f2

# B537 arena-region-counts — report

**Fixed (the class).** `ModWindows.FitRoomItems` gives a `cards` list room as a `List`: in a resizable window the list takes the whole panel under the tabs at any size and scrolls inside it; what follows never takes the room of three rows; a mod's `max_height` stays its ceiling. arena-helper's `window.lua` drops its fixed cap (all three tabs share it). `docs/modding.md` says so.

**Red first** (`failfirst-layout.txt`, d9cd94484): 3 of 23 failed — the Regions list 178 px short of the panel's bottom at 260x420 (3 whole cards), 2 cards above unfolded fiends, 2 rows at the minimum size. Now `ArenaHelperTheCardsListFillsThePanelBelowTheTabs` holds at 260x420 and 380x820 on all three tabs: 2 px short (bound 8), 13 of 13 whole at 380x820, last card shown after a scroll. `CardsScrollRemain` is corrected.

**Checks on 2494ad8f2** (ffxu-dev ff435dbfc merged; filter and compile checks ok)
- `unity.sh test EditMode "<lane filter, in chain13.sh>"`: 691 run, 690 passed, 0 failed, 1 game-dependent skip; lane tests 23/23. One run failed `B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`, a wall-clock assert (59.6 ms on 50; 46.3 rerun).
- Native untouched since 5a015b0cd (clippy clean, 1148 native tests passed, 0 failed).
- Live, x-left, devsave 82, player 2494ad8f2 (`live/`): counter PASS; window PASS: Regions at 260x420 6 of 13 cards whole, 2 px short of the panel's content bottom; at 380x820 13 of 13; scrolled to its end, 'Omega Dungeon' whole, 0 left.

**Stills** (`stills/`; card rows measured by pixel)
- `window-window-regions-default.png` (1280x720 default size, panel y 60–391): cards run from y 125 to the panel's bottom edge, six whole then 20 px of a seventh; nothing empty under the list.
- `window-window-regions-bottom.png`: scrolled to its end; six whole cards, the last flush with the panel's bottom edge.
- `window-window-regions.png` (380x820): 13 cards, y 126–614, then the list's empty 96 px to the panel's bottom.
- `window-window-species.png`: 14 cards; `-creations.png`: 3; `-large.png`: as the default one.

**Known.** Where every card fits, the panel under the last one is empty: the list fills it, its rows do not stretch. The rule applies to every mod's `cards` lists (their tests are in the filter). At 380x820 nothing scrolls.

**Lua**: nothing new this round (API 52 stands). Completionist has no per-region arena count; its condition was not met.

**Not verified**: the owner's save; other languages live; the words on the stills.

**.scratch** (29 MB): stills, live logs, fail-first files, `chain15.log`, `editmode15*.xml`, `native-test6.log`.
