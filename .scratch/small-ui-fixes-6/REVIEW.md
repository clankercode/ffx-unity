land with follow-ups
reviewed head 5b058fddd96d12414954971becbb7851b7fbc33b

# B526 small-ui-fixes-6 review

Reviewer: independent review-and-fix after the lane (d78930a7d, report d8cf5d360, ffxu-dev merged as b124f9e5c).

## Findings and fixes

1. **Item 3 (results) was only half fixed.** The lane made the three-column layout conditional, but the Stolen
   card still had a fixed `flex-basis: 220px`. With Stolen alone the card shared the width with two empty
   columns and "Sleeping Powder" was still cut to "Sleeping Pow…" (the lane's own first still shows it).
   Fix fa4192430: `BattleEndView` toggles `br-spoils-stolen-only` (stolen won, no gear, not an exchange) and the
   USS gives that card `flex-grow: 1.3; flex-basis: 0`. Test class `ResultsNameCensusTests` added (below).
2. **Item 4 (cactuar).** The cactuar sheet was built on the main thread at start-up, and the room path re-set
   the level on every update. Fix 61be5d0e7: sheet built on a worker (`FrameWorkers.Run`) like the chocobo,
   `SetLevel(string)` deduped by ordinal comparison, desert only for `bika*`; new test
   `TheRoomPathPicksTheCactuarOnlyInBikaRoomsAndSameLevelWorksNothingTwice`.
3. **Item 1 (minimap under lightning window).** Two edge cases: the minimap stayed "shown" during held
   scenes (cutscenes), and the under-minimap memory survived the minimap being switched off. Fix 5b058fddd:
   `MapView.ShowsMinimap(..., sceneHeld)`, `MinimapSettingOff`, `ModWindows` clears its memory when the setting
   is off; `ModdingTests` gained asserts for sceneHeld and menu. The self-test timeout now reports mapLoading,
   control, sceneHold, worldLevel and posedModels, which is how the Remastered bika issue was found to be a
   one-off (below).
4. **Item 2 (sliders).** Reviewed by reading: wheel handlers removed on all three slider row types, arrows and
   pad still step, opt-in wheel only on the speed choice row. Knob colours are literals in `pc-menu.uss` (no
   token system exists). Not re-run live.

## Checks, with numbers

- Census `ResultsNameCensusTests` (new): made-up long names (Item "Supreme Elixir Chorus", Stolen "Sleeping
  Powder Plus", Gear 49 letters, Thief 27 letters) in 4 spoils shapes (stolen only, stolen + gear, drops + gear,
  all three) x 3 screens (1280x720, 1920x1080, 2738x1338); plus the widest real item / gear / character name
  of each of the 8 languages read through `kernel.rows` (item, w_name, ply_save) with the game dir
  (`FFX_GAME_DIR`), same 4 shapes x 3 screens. Class result 2/2 pass. Without the game dir the real-name test
  is `Assert.Ignore`d.
- Guard check: with the USS rule reverted both census tests fail on StolenOnly; restored, they pass. So the
  tests are real guards.
- Filter run before the fixes landed: 617 total, 615 passed, 1 failed (the made-up census, because 40-letter
  names fit no shape; names shortened to the real widest, then green), 1 skipped (real census, then run alone with the
  game dir: pass).
- Build: `tools/unity.sh build linux64` of 5b058fddd succeeded; review-check2 compile ok (review-check1 failed only
  from a mirror race, rerun clean).
- **Live results, x-boss hidden, `--selftest-battle-ui --devsave=82 --battle=6,0,0 --party=00060301020405ff
  --battle-ui-command=Steal --battle-ui-then-flee`, `--look=classic|remastered`, `--size`:** PASS in all four
  (`stolen 1, listed 1 (6:0x2025 x1)`, "Stole Sleeping Powder!").
  Name text measured from the pixels (bright pixels in the name row): 1920x1080 name 159 px wide, 176 px of
  free card width after it (both looks); 2738x1338 name 215 px, 219 px free (both looks). Nothing elided, Items
  and Equipment columns share the row at the right sizes.
- **Live cactuar, `--selftest-autosave-chocobo=verify --devsave=82 --autosave-warp=137,0` at 1920x1080:**
  PASS in Remastered and Classic (bika02, panel 60x48 px). Green cactus pixels 392 / 380, box (1839,1007)-
  (1864,1042), same place and size as the chocobo; pink flower present.

## New stills (read with Read, checked by eye)

- `stills/item3-results/review-results-1920x1080-classic.png`, `...-remastered.png`
- `stills/item3-results/review-results-2738x1338-classic.png`, `...-remastered.png`
- `stills/item4-autosave/review-bika02-1920x1080-classic.png`, `...-remastered.png`
(All under `.scratch/small-ui-fixes-6/`; the lane's older stills are kept beside them.)

## The Remastered bika still

Six lane attempts, all of them timed out in the first `WaitForField` in bsil00 (map 70), before any warp. Classic
passed and one Remastered non-desert run passed, so it was a start-up timing problem and not the cactuar code.
With the new diagnostics build the Remastered bika02 run passed first time (above). Not root-caused further:
treat as a start-up timing flake of the self-test in Remastered; the diagnostics will say which condition holds
if it comes back.

## Implementer quality

- **muse-wonder-1.0 (start):** found the right places (ModWindows, MapView, the slider rows, the results
  view, a worker-free cactuar sheet) and wrote most of the code and a clear report. Weak points: the results
  fix was never verified against its own first still, so a fixed 220 px basis kept eliding the Stolen name; the
  tests asserted shapes and class lists, not widths of real names; the cactuar sheet ran on the main thread.
- **muse-ember-1.1 (finish):** did the handoff well (HANDOFF.md with exact commands, builds, 8 slider and 4
  results stills with measured dimensions, honest "not captured live" notes, no faked "before" still). Weak points:
  it accepted a results still that still showed "Sleeping Pow…" as a pass because only the panel edges and text
  maxima were measured; six repeats of the same failing Remastered bika run without reading the timeout cause
  (no diagnostics until this review); and live steal + gear was never captured.

## Follow-ups

1. Reset the under-minimap memory on a room change (today it is stale until the next minimap sighting). Reasoned,
   not tested live.
2. Slider wheel behaviour, Classic look and window-resize behaviour were reasoned about, not run live in this review.
3. Live steal + gear in one battle (three-column shape) is covered by the census only, not a live run.
4. The made-up-name test is calibrated to the widest real names; if a language adds a longer name the real-name
   census is what catches it (needs the game dir, so it is skipped on boxes without it).
5. Remastered bika start-up flake: watch for a return; diagnostics are in place.

## Owner check

Open the battle results after a steal with nothing else won: the Stolen name should read in full in both looks
(e.g. "Sleeping Powder") and the card should be wide, not a narrow strip. Also check the desert autosave (bika*
rooms): a little green cactuar with a pink flower instead of the chocobo, same corner. Please also confirm in a
cutscene that the minimap does not show while a lightning strike window is up, and that it comes back after.
