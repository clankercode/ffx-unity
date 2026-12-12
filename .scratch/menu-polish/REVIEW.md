land with follow-ups
reviewed head 9df910d1b

# B250 menu-polish — review (Opus high)

Paths: source under `unity/FFXUnity/Assets/FFXU/`, evidence under `.scratch/menu-polish/`.

## Findings per item

### Grid stats (708a0f593, 580da6322) — OK, two small follow-ups
- Values: max HP/MP + the eight saved base stats of the selected character; `RenderStats` writes a label only when
  its value changes (`_shownStats`), so no per-frame strings. Live update on activation is covered by
  `StatsFollowSelectedCharacterAndInPlaceSnapshotUpdates` (10→20→24, same snapshot).
- Fit: 16:9 and 21:9 from the lane (`pictures/grid-final-1920x1080.png`, `grid-final-3440x1440.png`), 4:3 from
  this review (`review/grid-1440x1080/panel-6-zoom-1-0.png`, devsave 109): the row fits inside the panel.
- Follow-up: at 4:3 the game's own "[V] status" hint window overlaps the empty right end of the stats row
  (`review/grid-hint-before-after-1920.png` shows it clear at 16:9).
- Follow-up: the values are saved base stats, not equipment-adjusted; say so or add the bonuses later.

### Grid hover (04862b006) — OK, test proven red
- With the old XOR key put back, `HoverSwitchesFromEmptyToUnactivatedStatNode` fails ("Expected 'Strength +1' but
  was 'Empty node'"; 5 run, 4 pass, 1 fail: `review-hover-oldkey.log`, `.xml`). With the lane's exact tuple key it
  passes. No test change needed.

### Triangle table (e4b0e166d) — OK after two fixes (first-open glyph spike)
- Rows are 18 pre-built `Row`s shown/hidden; each cell writes only when its value changes; names decode only on
  byte change (`CachedName`). Columns line up at 16:9, 21:9 and 4:3 (`pictures/party-after-*.png`).
- B123's Esc benchmark does not cover Triangle, and the picker self-test's old "open" cost ran with the picker cards
  up, which hide the party table. Fix 991225dc4: the picker self-test now measures Triangle itself.
  x-boss 1920×1080, devsave 7 (`review/logs/triangle-player.log`):
  - open: menu up 79.2 ms after the tap; worst main-thread frame 69.37 ms (frame 14 of 42); 13.67 MB allocated
    across those 42 frames;
  - while open (1482 frames): main work 3.23 ms mean / 4.76 p95 / 5.52 p99, render thread 0.63 ms, GPU 2.03 ms,
    GC 174 B/frame (228 B/frame with the menu shut), so the table adds no per-frame allocation.
- First open was 3× base. Two runs each on x-boss, devsave 7, 1920×1080, same player except the table
  (`review/tri-ab/runs.log`):
  - Base (ffxu-dev table): worst main-thread frame 24.2/23.4 ms, 6.23 MB allocated.
  - Lane: 74.2/67.2 ms, 13.66 MB.
- Cause, by diagnosis (`review/tri-diag/runs.log`, throwaway switches, 2 runs each):
  - 2 rows instead of 18: 82.2/63.9 ms, 13.65 MB.
  - No bold header: 79.7/69.3 ms, 13.66 MB.
  - ASCII "-" for the KO column's "—": 37.7/26.3 ms, 6.35/6.24 MB.
  - Conclusion: the "—" glyph was not in the font warm-up (`PauseView.WarmUp`), so the dynamic Lato atlas grew on
    the first open.
- Fix f3ad15df8: "—" added to `PauseView.WarmGlyphs`. The test `PartyTableDrawsOnlyWarmedGlyphs` fails on the old
  list. Fixed vs base (`review/tri-fix/runs.log`): 23.1/23.8 ms vs 26.1/22.7 ms, and 6.24 MB vs 6.23 MB.
- Same class, fixed in 6bc6f4af0: `UiWarmGlyphsTests` scans every string and char literal in Runtime/UI and
  Runtime/Operations, and fails on a non-ASCII glyph that is neither warmed nor listed as missing from Lato. It
  failed with 9 more (± Δ – ’ • ↕ − □ ●: blitz cards, shop, pause info, party picker, formation, sphere grid,
  equipment); all are now warmed.
- Fallback font, fixed in 7de42f51c. Lato lacks 12 symbols that menus draw: ▸ ␣ ▲ △ ▶ ▼ ◀ ◂ ◆ ★ ✓ ✚. Each one also
  grows the fallback atlas the first time it appears.
  - FFXU holds no handle to the fallback, which is UI Toolkit's text-settings fallback font, so
    `TryAddCharacters` cannot reach it.
  - Instead, the warm-up tree draws these glyphs once, in a hidden label, `PauseView.FallbackGlyphs`, at opacity
    0.01, then removes it.
  - Tests:
    - `PcMenuTests.WarmUpDrawsTheFallbackGlyphsThenDropsThem` fails without the label (`fallback-red.log`, exit 8).
    - `UiWarmGlyphsTests.FallbackGlyphsAreNotAlsoLatoGlyphs` checks that the two lists don't overlap.

### Subtitle speaker (3866bee82) — OK after two test-only fixes
- Unnamed lines and NPC-named lines (アナウンサー, 解説者 in devsave 22's cutscene) are never split, in every style
  and both looks: `review/sheet-rem-Tinted.jpg`, `review/sub-{rem,cla}-*/`.
- Hidden runs start with fresh settings, so a style could not be chosen: fb882419c adds a run-only
  `--subtitle-name-style=Tinted|Badge|Gold|Legacy` (settings untouched; test
  `SubtitleNameStyleArgumentNamesAStyle`).
- Devsave 22's named speakers are NPCs, so the split never triggers there. f23c0f180 sends `--blitz-test-line`
  through the same split and expands `{party0}` to the first member's saved name.
- Named party line live, every style, both looks (1280×720, x-boss): `review/named-styles-sheet.png`
  (`review/named-{remastered,classic}-{Tinted,Badge,Gold,Legacy}/`). Tinted/Badge/Gold put the name on its own
  styled label; Legacy keeps today's plain name line. Classic shows names today and follows the same styles.

## World map (owner report 2026-12-10_2351_kami00)

Full write-up: `map-cause.md` (written by an Opus helper; I checked its numbers and applied its patch).

- What each element is:
  - The painting is 2D layers 0 and 1 of `map/kami/kami00/2d`.
  - The beads, feather and dot are 2D layers 3, 2 and 5 of the same model, so they share the painting's
    transform. The map art agrees with itself (`map-cause/identity-composite.png`).
  - The place names are TO message windows of type 1 (style 1, padding 32/12), drawn by
    `MessageView.AnchorBorderless`. The labels are what was off, not the map.
- Measurement on owner save 233 (kami00, update 262 held). Fit of each label's first glyph column to its stop's
  big bead (`map-cause/shots-{1920,3440}/03-field-w3-u262.png`):
  - 1920×1080: x = 0.612·bead − 167.5 (rms 57 px), y = 1.009·bead − 30.3.
  - 3440×1440: x = 0.460·bead − 63.8 (rms 57 px), y = 1.012·bead − 45.1.
  - The x slope changes with aspect, and the offset is large.
- Cause. FFXU ignored the game's type-1 window box:
  - It stretched TO x over the whole 16:9 painting (x/512 of the painting width): 1.33× too wide, with no centring.
  - It used y/448.
  - It ignored the 32/12 padding.
  - It clamped every window to x ≥ 8, which piled all three windows at the left edge.
  - The game does it differently:
    - `TOWideWindowX` (0x008b8430, ffx-rust `tolib.rs`) maps x to `(W − 512·hs)/2 + x·hs` with `hs = H/416`.
    - Text y is `y·hs`.
    - Type-1 windows on map 140 are left unclamped (flag 0x01327104, set by `atel_event_set_up` for kami00 and 9
      other maps).
- Fix 2f48cc09d (MessageView.cs). It is shared by every borderless label (kami00, swin02, slik00 …):
  - `PaintingRect` is the shader's FFX_LAYER rect at 16:9, 21:9 and 4:3.
  - Inside it the label point is `boxLeft + (x ± 32)·hs`, `paint.y + (y ± 12)·hs`, using the game's box.
  - The clamp now holds only to the view.
  - A label's pen columns use `LabelPenScale` (= hs).
- Test: `MapLayersTests.BorderlessLabelsFollowTheGamesTypeOneWindowBoxInThePainting` runs at 1280×720, 1680×720 and
  960×720.
  - On the old transform (`mapfix-red.log`), window 1 lands at x 8 instead of 209.04, so the test fails.
  - The fix passes it, along with the travel-map test updated to the new numbers.
- Pictures (before = ffxu-dev transform, after = lane), each frame at update 262:
  - 16:9 before `map-cause/shots-1920/03-field-w3-u262.png`, after `final/after-1920x1080/03-field-w3-u262.png`
  - 21:9 before `map-cause/shots-3440/03-field-w3-u262.png`, after `final/after-3440x1440/03-field-w3-u262.png`
  - 4:3 before `final/before-1440x1080/03-field-w3-u262.png`, after `final/after-1440x1080/03-field-w3-u262.png`
  - Side by side: `final/map-before-after.png`.
- What remains:
  - The helper's predicted mean horizontal miss went from 34 to 14 layer px.
    The live frames match the helper's prediction images
    (`map-cause/patched-prediction-*.png`): every name now sits beside its route bead, and at the same
    place relative to the painting at 16:9, 21:9 and 4:3.
  - Luca still sits 33 px left of its stop and Besaid 46 px left. Text now sits about 16 px below its stop,
    against 8 px before.
  - This follows the game's code, but no real-game capture of kami0000 exists here to confirm the look, so it
    needs an owner check.

## Checks

All on the merged head 9df910d1b (ffxu-dev 03660fda5 merged), x-boss 8060S unless noted.
- `tools/unity.sh check`: FFXU compile ok (`final-check.log`).
- `tools/unity.sh test EditMode "UiWarmGlyphsTests|PcMenuTests|FieldMenuPagesTests|PauseView|MapLayersTests|
  MessageView|TutorialText|Subtitle|GameUiTests|SphereGridViewTests|PartyPicker"`: 144/144 passed
  (`final-green.log`).
- Red runs of each new test on the old code (all failed as expected):
  - `PartyTableDrawsOnlyWarmedGlyphs` on the old warm list (`glyph-red.log`);
  - `UiWarmGlyphsTests` on the old list: 9 glyphs (`glyph-class-red.log`);
  - `WarmUpDrawsTheFallbackGlyphsThenDropsThem` without the label (`fallback-red.log`);
  - the map test on the old transform (`mapfix-red.log`);
  - the hover test on the old key (`review-hover-oldkey.log`).
- Sweep `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-polish-review tools/xleft.sh sweep 7 15 27` on x-left with
  the final player: 3/3 PASS, 3 exact map/update matches, mean RGB difference 9.180 / 6.893 / 6.681
  (`final/runs.log`).
- Triangle first open on the final player (1920×1080, devsave 7, `--picker-cost=5`, `final/runs.log`):
  - lane: worst frame 34.56 / 28.19 ms, 6.36 / 6.26 MB;
  - base (ffxu-dev table): 26.15 / 31.16 ms, 6.23 / 6.24 MB;
  - The lane is within run-to-run noise of base: the base runs themselves spread 22.7–31.2 ms across the two
    A/B sessions. Before the fix the lane measured 67–74 ms and 13.66 MB. Self-test PASS in all 4 runs.
- Map frames: 6 x-boss runs (before/after at 16:9, 21:9 and 4:3), all exit 0. Save 233 was copied only into the
  run folder and deleted after the runs (`save copy removed 04:58:08`).

## Follow-ups

- Grid stats at 4:3: the game's "[V] status" hint window overlaps the right end of the stats row. Move the row up,
  or shorten it, at narrow aspects.
- Grid stats: the values are saved base stats, without equipment bonuses. Label them as base, or add the
  bonuses.
- World map: Luca (33 px) and Besaid (46 px) still sit left of their stops, and text sits about 16 px below.
  Compare with a real-game capture of kami0000 (and swin0200/slik0000) before tuning further.
- MessageView.cs: a few lines from the map patch are longer than 120 characters. Wrap them on the next touch.
- `UiWarmGlyphsTests` scans Runtime/UI and Runtime/Operations only. Lua mod UI and game text decoded at run time
  (names, kernel strings) are not covered. CJK stays with the per-language fallback fonts.

## Fix commits

fb882419c, 991225dc4, f23c0f180 (self-test and run flags); f3ad15df8, 6bc6f4af0, 7de42f51c (glyph
warm-up); 2f48cc09d (map labels); merge 9df910d1b (ffxu-dev).

## Owner checks

- Grid stats: devsave 109, Sphere Grid; switch character, then activate a stat node; the row updates without
  closing. Try at 4:3 too.
- Grid hover: devsave 109; hover an empty node, then an adjacent unactivated stat node; the description changes
  on the first pass.
- Triangle: devsave 7; open Triangle at 16:9, 21:9 and 4:3; columns line up, Gil/Time footer.
- Subtitles: Settings › Interface › Subtitle speaker; any party member's named line (e.g. save 22 or the Farplane
  report save Q-70); Legacy looks like today, the other three put the name above the line, in both looks.
- World map: the report save from 2026-12-10_2351_kami00 (save 233). Open the route map at 16:9, 21:9 and 4:3. Each
  name should sit beside its stop: Moonflow, Temple, Guadosalam and Kilika Port on or touching it; Luca and Besaid
  slightly left. Is this how the original game looks?
- First open of a menu with ▲/▶/✓ symbols (Settings, Formation, shop) right after loading: no hitch on the first
  open.
