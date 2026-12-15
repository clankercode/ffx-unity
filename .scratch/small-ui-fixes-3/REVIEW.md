land with follow-ups
reviewed head 8967605be

# Review of lane B435 small-ui-fixes-3 (glm-5.4, medium)

Branch `lane/small-ui-fixes-3`. The lane's ready head was `4f19b3a6d`; `ffxu-dev` was merged first (`f2608c1c3`).
The review added eleven commits on top: ten fixes and one correction of a review test. I cannot read pictures: every
live claim below comes from log lines and pixel measurements.

## Verdict

The lane's five fixes do what the brief asks. The doubled arrow the lead saw is a bug and is fixed. The review found
four more ways the Back / Resume bar stayed lit or could not be reached, a mouse button read twice, a cost slip in
the Sisters card, one ability name the gear cards cut, and the answer to the lane's own follow-up: the NavMap's HELP
text was off by the same 1.44x. All are fixed, each with a test that fails on the lane's code.

## Findings and fixes

Each test below failed on the lane's code first (13 new tests, 13 failed, 482 others passed:
`.scratch/small-ui-fixes-3-review/logs/failfirst-results.xml`) and passes at the reviewed head.

1. **The legend's doubled arrow (the lead's ask): a bug.** The Mods page's key legend ended "[↓]↓ Back · Resume":
   the key cap already names the key and a bare arrow followed it. The cap stays, the arrow goes.
   `ed978dd30`; `TheModsPageHelpLineNamesDownOnceBeforeBackAndResume`.

2. **Mods bar: the pointer back on the cursor's row did not take the turn.** A rich page's rows (a section header, a
   button row, an action row) took the turn on hover only when the pointer came from another row. With the pointer
   back on the row that already held the cursor the bar stayed lit and Enter pressed the bar. The rule is the plain
   list's now: the row takes the turn unless it is the cursor's row and the bar is off. Compares only.
   `9c8893993`; `ThePointerBackOnTheCursorRowTakesTheTurnFromTheBarOnAModsPage`.

3. **Mods bar: on Logs the logs' own controls did not take the turn back.** The pointer over Back / Resume took the
   turn; going on to one of the logs' bar buttons or lines moved only the logs' cursor: the page's bar stayed lit,
   the logs' cursor stayed dark, Enter pressed the bar. The logs now tell their page when the pointer takes one of
   their controls (one hook, set once when the page is built; nothing per frame).
   `37e9eec74`; `ThePointerOnTheLogsOwnControlsTakesTheTurnFromTheBarOnTheModsPage`.

4. **Mods bar: an empty page could not reach it.** A filter that matches nothing leaves no row, and Down entered the
   bar only from the last row, so keys and pad were stuck (Esc still worked). The ring of an empty page is the bar
   alone now: Up, Down and Confirm go to Back.
   `1381525e2`; `AnEmptyModsPageReachesBackAndResumeToo`.

5. **Mouse button 4 was read twice in a frame while the filter box has the keys.** With a real mouse both reads
   agree, so no player saw it; with the one-frame test seam the second read missed and the press did nothing. It is
   read once with the other keys (`MenuKeys.MouseBack`).
   `c61369159`; `TheMouseBackButtonTakesTheKeysBackFromTheFilterBoxOnTheModsPage`.

6. **NavMap HELP text: off by the same 1.44x (the lane's follow-up: yes).** Measured on lane B380's still at
   1280x720: the bar's art starts at x 102 and its caption ends at x 140; the text stood at x 330. The art puts TO
   x 72 at 180 px, B250's box gave 321.5. A corner label over any overlay now follows the art's transform, and on a
   layer B380 docks flush left above 16:9 it moves with the layer. The NavMap's framed windows (the list, the
   popups) are not borderless labels and are not touched; y is as before.
   `d250ddf06`; `MapLayersNavMapHudLineFollowsItsDockedBar`. Live: the text's ink starts at x 187 at 1280x720 (it
   stood at 330) and at 1680x720, docked (the lane's rule without the dock shift would give 380).

7. **Whole-screen overlays keep the game's label box.** The lane's rule moved labels over every overlay without a
   sidebar. Six one-layer overlays (bjyt05, bsil00, znkd03, 04, 05, 07) are uniform screens stretched over a 3D
   scene: nothing in them to line up with, and B380 stretches them across ultrawide. `MapLayers` says when the
   overlay is one whole-screen layer; such a label keeps B250's box again.
   `2e5f5723c`; `MapLayersLineOverAWholeScreenOverlayKeepsTheGamesOwnBox`. The lane's own route-map test keeps its
   numbers (a sidebar overlay's label follows the art as any other's; at 16:9 that is the same x as before).

8. **Sisters card: an int[3] every update, and a live sister's model turned for nothing.** The three pictures'
   update made an int[3] for the model ids on every game update (20 updates: 20 blocks); the ids are read where they
   are used now. A sister on the field shows her live portrait, but her model preview was still turned each frame
   and its image shown under the portrait on Tick, then hidden on the next update.
   `5f79078cc`; `TheAeonPreviewSistersPicturesAllocateNothingAnUpdate` (0 B over 20 updates),
   `TheAeonPreviewDoesNotTurnALiveSistersModel`.

9. **Gear cards: the longest French ability name is cut at UI 150 %.** Measured in the layout harness with the
   game's longest auto-ability names (five languages): English fits at all eight window sizes; the French
   "Déf physique/magique +10/20 %" needs 195 px where its cell has 180 (panel 1067 wide: 1920x1080, 1280x720,
   1024x768, 1280x960 at 150 %) and was cut with an ellipsis. A name of 20 letters or more now takes an 11 px type
   (`equip-slot-ab-long`); the two columns stay equal, and no other name of the game is that long.
   `0fff26832`; `GearSlotCardsFitTheLongestAbilityNames` (8 sizes, both looks, 3 name sets each) and
   `GearSlotCardsSetAVeryLongAbilityNameSmaller`.

10. **MovieView's doc.** The lane put `TheaterMap` between `Skip()`'s summary and the method. Comment only.
    `6a55432ef`.

11. **A review test corrected.** The test of fix 3 first expected Left on Copy to reach another button; the logs'
    ring runs All mods, Copy, Clear, Open log folder. `8967605be` (test only).

## Checked and right

- **Mods bar.** The list, a mod's actions, the filter's results and Logs all end in it; the lane's pointer, key, pad
  and mouse tests pass, and fixes 2 to 5 close the gaps above. The bar sits outside the scroll view.
- **Theater.** The lane's reasoning holds: map 184 is the Luca Theater's movie-sphere room (`lchb12`), the engine
  refuses to skip its films, and a working Skip FMV would send a blind cancel tap that can answer a film's own
  question (B347). The hint shows from the first movie frame for 8 s and again while the pointer moves, and goes
  with no movie, a blocked UI or the Skip FMV setting off. I found no per-frame allocation in it.
- **Multi-model cards.** The aeon entries are 8..17: seven single aeons and the Magus Sisters (15..17). The battle
  card (`AeonPreviewPane`) is the only card that draws them; no other card of the game lists several models.
- **Route-map names.** 2D rooms have no UI overlay, so their names keep B250's box (the lane's tests). The NavMap's
  framed windows are unchanged; its HELP line was off and is fixed (6).
- **Cost.** The fixes add compares and compare-first class writes; one delegate, built once; arithmetic where a
  label is placed. No per-frame layout rebuild. The Sisters pictures allocate nothing an update (test).

## Checks

- `ffxu-dev` merged: `f2608c1c3`.
- Fail-first on the lane's code: 495 run, 482 passed, 13 failed (the 13 new tests).
- `tools/unity.sh check` at `6a55432ef`: compile ok (`.scratch/small-ui-fixes-3-review/logs/finalcheck.log`).
- The brief's EditMode filter at `8967605be`: 496 run, 496 passed, 0 failed, 0 inconclusive
  (`logs/final-results.xml`). The run before the test correction: 495 of 496, the review test of fix 3.
- Mono player `build linux64` at `6a55432ef`: succeeded, 0 errors. The one commit after it is test only.
- Live, hidden x-boss, developer saves 82 and 108, the review's own run folder, all PASS:
  - `mods-rem` (the lane's Mods run, Remastered): `selftest-blitz-scorers-editor` PASS.
  - `equip-150` and `equip-150-fr` (the lane's gear run at 150 %, English and French): `selftest equipment` PASS.
  - `navmap-1280`, `navmap-1680` (`--selftest-airship-lang`, 1280x720 and 1680x720): PASS, map 382, list layers on.
- Not run: the full EditMode suite, an IL2CPP build, the developer-save sweep, x-left runs, the Classic look on the
  NavMap, the Theater and the Shoopuf map live (no developer save reaches either; the lane's room jump timed out).

## Follow-ups

- Theater: "X / B cancels" is fixed text. It does not follow the bound keys, and on a PlayStation layout the cancel
  button is the circle. A hint built from the bindings is the cleaner fix.
- Theater: like Skip FMV, the hint stays away when the Skip FMV setting is off. The owner may want it always there.
- No live still of the Theater hint exists (above); the 8 s and the pointer rules are covered by EditMode tests only.
- The 11 px ability type has no live still: the self-test's weapon has no name of 20 letters or more. It shows in a
  French game on a weapon with "Déf physique/magique +10/20 %".
- Over an overlay a name's y is still `y * hs` (the lane's note), and no route map with labels was seen live.
- Labels over a sidebar overlay follow the art at every aspect now, not only at 16:9; seen live at 16:9 only.
- The menu's Aeons page still shows one model for the Magus Sisters (one row per aeon); outside this brief.
- The Mods bar is outside the scroll view, but a note with no length cap above it could still push it off screen
  (older code; not changed here).

## Stills for the lead

Under `.scratch/small-ui-fixes-3-review/stills/`; the player logs are in `.scratch/xleft/` (the path is in each
run's `.log` beside the pictures).

- `mods-rem/01-mods-table.png` (1920x1080): the legend's last item is "[↓] Back · Resume", one arrow, key cap first.
- `navmap-1280/nav16-main.png` (1280x720): the HELP text starts at the bar's own text start (ink x 187), clear of
  the "HELP" caption; the list window is as B380 left it.
- `navmap-1680/nav21-main.png` (1680x720, docked): the same x 187, so the line rides with its docked bar.
- `navmap-1280/nav16-list.png`, `navmap-1680/nav21-list.png`: the list window, as a control.
- `equip-150/01-slots-remastered.png`, `02-slots-classic.png`: as the lane's 150 % pictures (nothing changed for
  English names).
- `equip-150-fr/01-slots-remastered.png`, `02-slots-classic.png`: French at 150 %: "Atq physique +10 %" whole.

## .scratch

- `.scratch/small-ui-fixes-3/` (the lane's): `logs/`, `tools/`, `stills/`, `REPORT.md`, `STILLS.md`.
- `.scratch/small-ui-fixes-3-review/`: `logs/` (job logs, the two result XMLs), `msgs/`, `tests/` (the test blocks),
  `tools/` (the review's patch, job and measure scripts), `stills/`.
- `.scratch/xleft/`: the five player logs. Kernel dumps and the editor's temporary result files are gone.
- Run folders removed on x-boss (312 MB) and x-left (none there).
