ready dd5095df2

# B537 arena-region-counts — report

**Built**
- One rule wherever a region's progress shows: done only when every fiend is at the arena max; badge `done/total`, plus `N unknown` while some fiends were never met. Cards dim only at `done = total`; the gold `0` only while every fiend is unknown. Places: Regions cards, counter chip.
- Areas 11, 13, 14 named from the game's own data (keeper-grid cells bound through the room census), per language. English reads "Mt. Gagazet", "Inside Sin", "Omega Dungeon" — the game's label, not the owner's "Omega Ruins" (owner's call).
- An unknown line makes a card taller: list cap three rows unfolded, minimum height 320 (else 260); 4 rows fit at the minimum.
- Also fixed e0c142572: dangling `else` in `ModWindows.DrawnRows` (a text-only window read as no rows).

**Lua**: API 52 adds `ffxu.area_completion(area)` → `done, total, unknown`; `ffxu.state.arena.area_names` fills 11, 13, 14.

**Fail first** (`failfirst.txt`): new tests on ffxu-dev's Lua, `ArenaHelper`: 20 run, 3 failed — "8/10" expected, "10/10" drawn; "1/2" expected, "2/2" drawn twice; cap 135 expected, 90.

**Checks** (248de6c2b; dd5095df2 differs only in docs)
- `tools/unity.sh check`: compile ok.
- `python3 -I tools/check-test-filter.py --base ffxu-dev`: ok.
- `tools/unity.sh test EditMode "<filter>"` (ArenaHelper|ArenaRegion|CaptureHelper|CaptureFloat|AbilitiesUnlearn|Completion|Modding|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard): 537 run, 536 passed, 0 failed, 1 skipped; lane tests 21/21.
- Native on 5a015b0cd (unchanged since): `tools/native.sh clippy` clean; `build linux`, `install-unity linux`, `test linux` 1148 passed, 0 failed, 4 ignored.
- Live, x-left headless, devsave 82 (`live/`), player 248de6c2b. Counter PASS: "Calm Lands", "Mi'ihen Highroad" `0/8 · 8 unknown`, hidden at the agency and the Monster Arena. Window PASS: 4 rows at the minimum, fold and reopen, 13 of 13 region cards at 380x820, the census names among them.

**Completionist (Sin report)**: no per-region arena count (three whole-game rows), so the condition was not met: "Left in Sin" is empty because no arena member has a region. Follow-up: a destination → arena-area map; `ffxu.area_completion` is ready.

**Not verified**: the owner's save (their figures are EditMode cases); other languages live; conquest-group titles stay structural English.

**Stills** (`stills/`): `window-window-regions.png`: 13 cards with names and `0/N · N unknown`, no row cut. `counter-counter-start.png`, `-region.png`: chip "Calm Lands" / "Mi'ihen Highroad" over its count; `-agency.png`, `-arena.png`: no chip. `window-window-small.png`: 3 whole rows; `-small2.png`: 4; `-expanded.png`: 9.

**.scratch** (26 MB): stills, live logs, failfirst.txt, chain logs, native-test6.log, PROMPT.md, this report.
