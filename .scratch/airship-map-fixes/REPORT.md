ready f9e437b51
# B572 airship-map-fixes: report

Lane branch `lane/airship-map-fixes`. Brief `docs/lanes/briefs/B572-airship-map-fixes.md`.

## Commits (one per step)

| Item | Commit | What |
| --- | --- | --- |
| 4 list wrap | 88e7fcd77 | destination list wraps both ways; a held key stops one beat at the wrap |
| 1 game marks | c10358185 | game's route marks (ball trail, red cone) hidden under Glass/Minimal via `GameModelHolds`; The game's keeps them |
| 2 + 4b keys | f9e0d37a9 | one shared screen key gate in `FfxuKeys` (refuses keys and the mouse while a text field has focus); airship Back/Confirm read from the shared bindings |
| 3 off-screen route | 6a5448560 | route clipped at the screen edge with an edge arrow and the off-screen place's name |
| 5 navmap + card | 542238022 | `ffxu.progress.navmap()` follows our selector (`AirshipMapSelection`); Completionist card placed clear of our panel and chip |
| 6 arena by region | 1cd9e4ca0 | Completionist card lists each region's unfinished capture areas from `ffxu.area_completion` (mod at API 52) |
| 6 area table | 9ac173f7b | area ids → regions follow the game's own keeper grid (live census on devsave 108: 6 is Calm Lands, 9 the Cavern, 12 Kilika) |

## Decisions (small things decided in-lane)

- **Off-screen route (item 3): clipped at the edge with an arrow and the name**, not "keep both in view". Zooming
  out to fit Besaid Falls ↔ Baaj style hops shrinks every name and mark on the map; the clip keeps the map the
  player chose and still says where the far end is.
- **Keys (item 2): one gate in `FfxuKeys`**, which every screen-local `Keyboard.current` reader now asks. It also
  refuses the mouse while a text field has focus (a click through the bug report box moved the list). The list
  wheel does not wrap (only keys and pad step wrap), so a fast wheel never spins round.
- **Back/Confirm (item 4b): from the shared bindings** (`FfxuKeys`/Controls), so keyboard X, any rebinding, pad
  East and the mouse back button all go Back; no second hard-coded list.
- **navmap() (item 5): overlay, no API break.** The documented meaning is "the destination the player is looking
  at"; with Glass/Minimal on, `AirshipMapSelection` lays our cursor over the game's record (row, last row, dest,
  map) in `ModHost.ProgressNavMapCall`. "The game's" publishes nothing, so the game's cursor stands. The board's
  own lock-step still reads the game's untouched record.
- **Card (item 5): moved, not merged into our panel.** The card is the mod's own window (mods own their UI); our
  panel would have to grow a mod slot. It now sits clear of the Destination panel and chip in both looks.
- **Arena area → region table (item 6)**: hard-coded in the mod, from the game's own Area Conquest names as the
  live census read them (`arena areas:` line, devsave 108): 2 Besaid, 3 Mi'ihen, 4 Djose, 5 Macalania, 6 Calm Lands,
  7 Mushroom Rock, 8 Thunder Plains, 9 Stolen Fayth Cavern, 10 Bikanel, 11 Gagazet, 12 Kilika, 13 Inside Sin,
  14 Omega. My first table (from memory of the arena's order) was wrong for 3-10 and 12; the census caught it (row 20
  Calm Lands listed Bikanel captures), and 9ac173f7b fixes it with a test that fails on the old table. The Cavern (9)
  is listed under the Calm Lands row (the API files the Cavern's members there) and Djose Road (4) under Djose
  Highroad. Rows appear only while the arena list is known; an unread name reads "Area N". The mod logs one
  `arena areas: ...` line (table beside the game's names) so any run checks it. Manifest `api = 52` (additive).
- **Census in the game's look (item 6 live check)**: `--selftest-airship-lang --airship-completionist` taps Down
  into the game's own list. Under Glass/Minimal, item 5 makes navmap() follow OUR selector, which those taps don't
  move, so the card rightly stays on our row; the per-row census therefore runs with `--airship-ui=off`. Our
  board's own navigation is covered by `--selftest-airship-ui-board` (PASS in both looks, below).
- **`--mods` in automated runs**: mods are off in automated runs unless `--mods` is passed (docs/modding.md), so the
  census walks pass it; the first walks without it drew no card (superseded, not a product fault).

## Tests

All runs read from the result XML (not the exit code).

| Run | Tree | Result |
| --- | --- | --- |
| Fail-first, item 6 (card lists arena captures) | new tests, old mod (main.lua + mod.toml) | 3 / 0 passed / 3 failed (`.scratch/unity-EditMode.eevxwCmH.xml`) |
| Fail-first, area table | 9ac173f7b tests, old table (`main.lua.old`) | 3 / 2 / 1 failed: `CompletionistSinWithAnUnfinishedCaptureAreaListsIt` (Calm Lands lacked "Calm Lands captures"; `failfirst-area-table.xml`) |
| Fail-first, items 4 + 5 (wrap, navmap) | 9ac173f7b with `Step` back to no-wrap and the navmap overlay call removed (`failfirst4.sh`, files restored from git after) | 4 / 0 / 4 failed: `StepsScrollWithARowOfRoomAndWrapBothWays`, `AHeldKeyPausesABeatAtTheWrap`, `CompletionistNavCardFollowsOurAirshipSelectorNotTheGamesHiddenRow`, `CompletionistNavmapKeepsItsFieldsUnderOurSelector` (`failfirst-wrap-navmap.xml`) |
| Items 1-3 | tests landed with the fix (`AirshipFixesB572Tests`: route-mark holds, the key gate and its census of device readers, off-screen clip); the owner-visible faults were seen live in the before runs | — |
| Filtered (lane filter, `filter.txt`) | 1cd9e4ca0 | 331 / 331 |
| Filtered `Completionist\|ArenaHelper\|AreaCompletion` | 9ac173f7b | 48 / 48 |
| `check-test-filter.py` | 9ac173f7b (committed) | ok |
| Full EditMode | 1cd9e4ca0 | 6992 / 6939 passed / 0 failed / 53 skipped |
| Full EditMode | 9ac173f7b | 6992 / 6939 passed / 0 failed / 53 skipped (`full8-result.xml`) |
| `unity.sh build linux64` | 9ac173f7b | Succeeded (0 errors) |

Live self-tests on x-left (devsave 108, `--assume-focus`), before (lane base) and after (1cd9e4ca0; 9ac173f7b
changed only the mod's Lua table):

- `--selftest-airship-ui`: PASS before and after (2 takes at 1920×1080).
- `--selftest-airship-ui-board` glass and readout: PASS before and after: rows = the game's list (24), 6/6 picks
  brought the game's own cursor to the destination, Back un-chose then left the list, recents 3, course shown,
  look switch keeps row and choice, and "hidden: no marks placed in 1 s" (the game's route marks, item 1).

## Census

Game's look (`--airship-ui=off --mods`), devsave 108, rows 0, 1, 5, 6, 20, 22. The mod's own line from the run:
`arena areas: 2=besaid:Besaid 1/4; 3=miihen:Mi'ihen Highroad 0/8; 4=djose:Djose Road 0/7; 5=macalania:Macalania 0/10;
6=calm:Calm Lands 6/9; 7=mushroom:Mushroom Rock Road 0/7; 8=thunder:Thunder Plains 1/8; 9=calm:Stolen Fayth Cavern 0/9;
10=bikanel:Bikanel 0/6; 11=gagazet:Mt. Gagazet 1/12; 12=kilika:Kilika 0/4; 13=sin:Inside Sin 1/10; 14=omega:Omega Dungeon 0/10`
(every one of the 13 areas filed under its own region, against the game's own name).

| Row | Card on 1cd9e4ca0 (old table, census3) | Card on 9ac173f7b (census4) |
| --- | --- | --- |
| 0 Sin | Inside Sin captures 1/10 | Inside Sin captures 1/10 (owner's "Sin says nothing left": fixed) |
| 1 Baaj Temple | Nothing left in this region. | Nothing left in this region. |
| 5 Besaid Falls | Sphere 1, Dark Valefor, Besaid captures 1/4 | same |
| 6 Kilika Port | (not walked) | Sphere 6, **Kilika captures 0/4** |
| 20 Calm Lands | Dark Yojimbo, every fiend, every Creation, **Bikanel captures 0/6** (wrong) | Dark Yojimbo, every fiend, every Creation, **Calm Lands 6/9, Stolen Fayth Cavern 0/9** |
| 22 Mt. Gagazet | Dark Anima, Mt. Gagazet captures 1/12 | same |

Also seen in the log (not walked as pictures): row 12 Djose Highroad lists "Djose Road captures 0/7".
Self-test: `PASS: row pictures 0,1,5,6,20,22 taken`; each row's card matched the mod's own model line.

Devsaves 109 and 82: the walk to the airship stalled before the NavMap (109 starts inside Sin at sins02, 82 in
the Calm Lands field with no control at nagi00); `--selftest-airship-lang` boards only from save 108 (dev-tools.md),
so they reached nothing this lane changed. **Decision:** not chased. The area table is a property of the game's
own keeper grid, not of the save, and 108's `arena areas` line checks all 13 areas by name; the per-row filtering
is covered by the EditMode tests (Sin, Calm Lands + Cavern, Kilika, unread names).

## Pictures

Every picture this lane took (paths under `.scratch/airship-map-fixes/`). before = lane base, after = 1cd9e4ca0,
census4 = 9ac173f7b. Key ones: `runs/after/shots-board-glass/glass-board-chosen-1920x1080.png` (item 3: Besaid Falls
chosen, the course clipped at the edge with an arrow and the far name), `runs/before/shots-board-glass/*` vs
`runs/after/shots-board-glass/*` (item 1: no game ball trail / red cone under our board),
`runs/census4/shots-108-game/airship-row20.png` (item 6: Calm Lands + Cavern captures), `airship-row0.png` (Sin),
`airship-row1.png` (Baaj, the far end of the list).

- `runs/before/shots-board-glass/glass-board-asks-1920x1080.png`
- `runs/before/shots-board-glass/glass-board-chosen-1920x1080.png`
- `runs/before/shots-board-glass/glass-board-hover-1920x1080.png`
- `runs/before/shots-board-glass/glass-board-left-1920x1080.png`
- `runs/before/shots-board-glass/glass-board-open-1920x1080.png`
- `runs/before/shots-board-glass/readout-board-switched-1920x1080.png`
- `runs/before/shots-board-readout/glass-board-switched-1920x1080.png`
- `runs/before/shots-board-readout/readout-board-asks-1920x1080.png`
- `runs/before/shots-board-readout/readout-board-chosen-1920x1080.png`
- `runs/before/shots-board-readout/readout-board-hover-1920x1080.png`
- `runs/before/shots-board-readout/readout-board-left-1920x1080.png`
- `runs/before/shots-board-readout/readout-board-open-1920x1080.png`
- `runs/before/shots-ui/bare-1920x1080.png`
- `runs/before/shots-ui/game-1920x1080.png`
- `runs/before/shots-ui/glass-hover-1920x1080.png`
- `runs/before/shots-ui/glass-idle-1920x1080.png`
- `runs/before/shots-ui/glass-selected-1920x1080.png`
- `runs/before/shots-ui/readout-hover-1920x1080.png`
- `runs/before/shots-ui/readout-idle-1920x1080.png`
- `runs/before/shots-ui/readout-selected-1920x1080.png`
- `runs/after/shots-board-glass/glass-board-asks-1920x1080.png`
- `runs/after/shots-board-glass/glass-board-chosen-1920x1080.png`
- `runs/after/shots-board-glass/glass-board-hover-1920x1080.png`
- `runs/after/shots-board-glass/glass-board-left-1920x1080.png`
- `runs/after/shots-board-glass/glass-board-open-1920x1080.png`
- `runs/after/shots-board-glass/readout-board-switched-1920x1080.png`
- `runs/after/shots-board-readout/glass-board-switched-1920x1080.png`
- `runs/after/shots-board-readout/readout-board-asks-1920x1080.png`
- `runs/after/shots-board-readout/readout-board-chosen-1920x1080.png`
- `runs/after/shots-board-readout/readout-board-hover-1920x1080.png`
- `runs/after/shots-board-readout/readout-board-left-1920x1080.png`
- `runs/after/shots-board-readout/readout-board-open-1920x1080.png`
- `runs/after/shots-ui/bare-1920x1080.png`
- `runs/after/shots-ui/game-1920x1080.png`
- `runs/after/shots-ui/glass-hover-1920x1080.png`
- `runs/after/shots-ui/glass-idle-1920x1080.png`
- `runs/after/shots-ui/glass-selected-1920x1080.png`
- `runs/after/shots-ui/readout-hover-1920x1080.png`
- `runs/after/shots-ui/readout-idle-1920x1080.png`
- `runs/after/shots-ui/readout-selected-1920x1080.png`
- `runs/census2/shots-108-glass/airship-list.png`
- `runs/census2/shots-108-glass/airship-main.png`
- `runs/census2/shots-108-glass/airship-row0.png`
- `runs/census2/shots-108-readout/airship-list.png`
- `runs/census2/shots-108-readout/airship-main.png`
- `runs/census2/shots-108-readout/airship-row0.png`
- `runs/census3/shots-108-game/airship-list.png`
- `runs/census3/shots-108-game/airship-main.png`
- `runs/census3/shots-108-game/airship-row0.png`
- `runs/census3/shots-108-game/airship-row1.png`
- `runs/census3/shots-108-game/airship-row20.png`
- `runs/census3/shots-108-game/airship-row22.png`
- `runs/census3/shots-108-game/airship-row5.png`
- `runs/census4/shots-108-game/airship-list.png`
- `runs/census4/shots-108-game/airship-main.png`
- `runs/census4/shots-108-game/airship-row0.png`
- `runs/census4/shots-108-game/airship-row1.png`
- `runs/census4/shots-108-game/airship-row20.png`
- `runs/census4/shots-108-game/airship-row22.png`
- `runs/census4/shots-108-game/airship-row5.png`
- `runs/census4/shots-108-game/airship-row6.png`
