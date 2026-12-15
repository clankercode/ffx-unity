# B413 blitz-setup-scorers — Report

## What the owner reported

Owner report `2026-12-15_2053_bltz02` (build 197, Remastered, ×2, map 347 `bltz02`, team set-up, UI scale 85%,
window 2394×1347): "top scorers on this page is not well aligned, overlaps positions that we're setting."

Read only (no save was copied): `report.md`, `screenshot.png`, `snapshot.txt`, `map.png`,
`player-log-tail.txt` under `/data/projects/ffx-unity/.scratch/owner-2026-12-15e/reports/`.

## The cause, measured on the owner's screenshot

- The game draws its own **Positions/formation list** in the **right column of the 16:9 design frame's top band**
  ("Positions" title at 0.152–0.167 of the frame height, the LF/RF/MF/LD/RD/KP rows down to 0.39–0.40; the list's
  text spans 0.626–0.697 of the frame width). The same list in the reference still
  `.scratch/landed/blitz-ui-3/after/b-070-positions.png` (1280×720) sits at x 0.63–0.72, y 0.15–0.40 ✓.
- FFXU's set-up card (`BlitzCards._setup`) was anchored at the **native card's** point, the frame's top right
  (0.60 of the frame width, 0.28 of the frame height). On the half-time **Assign Positions** page there is no native
  card (the game shows no msg 37/39 there), so the card held **only the mod section** ("Top Scorers · League R10"
  plus its rows) — and the card's top (0.271 of the frame height) sat **inside** the game's list band
  (0.152–0.40): the card covered "MFBrother", "RFZaltz", "RFDropp" and "GFLuuma". The owner's screenshot shows
  exactly that: the game's list shines through the translucent card.
- The mod section's rows also had their **own smaller type** (`.blitz-card-mod-row > Label { font-size: 14px; }`),
  so the section's columns did not line up with the card's own rows (17px).

## The fix (the brief's three options: pick one and say why)

**Picked: place the card in the free area.** A mod section that stands alone (a mod section with no native card —
the half-time Assign Positions page) is anchored **below** the game's Positions list, in the same right-hand column
of the design frame, and its height is capped to the free area under that list, with the card clipping whatever
does not fit.

Why this one:
- The free area under the list is empty on every blitzball set-up page (the game puts its help text at the bottom
  middle and the radar/minimap elsewhere), so the card can grow there without covering anything.
- It needs no change to the game's own layout and no new row styles, so it works for **every** mod section (not
  only the scorers mod): the rule lives in `BlitzCards.SetupRect`, which every mod section's card goes through.
- Shrinking the rows instead would have made the mod section smaller than the card's own rows — the opposite of the
  brief's "aligned" item — and putting the section beside the card would need a second card element and a new
  keep-out for the game's left-hand list.

### What changed

- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Blitz/BlitzCards.cs`
  - `SetupOrigin(panelSize, markMode, standalone)`: a standalone (mod-only) card starts at the frame's
    0.44 height (just under the game's Positions list, whose band ends at 0.42) instead of the native card's 0.28.
  - `GamePositionsBand(panelSize)` / `GameSetMarkBand(panelSize)`: the two bands the game draws its own lists in
    (right column, Assign Positions page; left column, Set Mark page), in frame coordinates.
  - `StandaloneFreeHeight(panelSize)`: the free area under the Positions list.
  - `SetupRect(..., standalone)`: a standalone card's height is capped to that free area.
  - `PlaceSetup()`: a standalone card gets `max-height` = the free area and `overflow: hidden`, so a section
    taller than the free area is cut off instead of painting over the game's list.
  - `RefreshModSections()`: a card that holds only a mod section is placed standalone (the card switches places
    when the native card appears/disappears).
  - `SetStandaloneForTest` / `SetupStandalone`: the test hooks.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu.uss`: the rule `.blitz-card-mod-row > Label { font-size: 14px; }`
  is gone, so a mod section's rows are the card's own rows (`.blitz-card-row` padding, `.blitz-card-name` /
  `.blitz-card-value` columns and 17px text) — the brief's "aligned" item.
- `unity/FFXUnity/Assets/FFXU/Runtime/Modding/BlitzScorersSelfTest.cs`: a new `positions` self-test mode that stops on
  the half-time Assign Positions page, photographs the set-up card at 16:9 and 21:9 and Interface 85/100/150 %,
  and checks the card's rect against the game's Positions band (`hitPositionsList=false` at every one).
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/BlitzSetupLayoutTests.cs` (new): the layout test.

## The layout test (fails first)

`BlitzSetupLayoutTests` (EditMode, new file):
- `SetUpCardNeverCoversTheGamesPositionsOrFormationLists` — for every screen (1280×720, 1680×720, 960×720) × every
  Interface scale (85 %, 100 %, 150 %, 162 %) × four card sizes (the smallest, the measured one, the widest and the
  tallest the stylesheet allows), the card's rect must not overlap the game's Positions band (the Assign Positions
  page) nor the game's left-hand list (the Set Mark page), a mod-only card must start under the Positions list and
  stay inside the frame, and the "Mark:" card (bottom right, msg 39) must stay inside the frame.
- `TheModOnlyCardStartsUnderTheGamesPositionsList`, `TheModOnlyCardIsPlacedByItsTopLeftCornerUnderTheList` — the
  placement itself (the card's `left`/`top` are the free area under the list; its `max-height` is the free area).
- `ModSectionRowsUseTheCardRowsOwnColumnsAndTextSize` — the stylesheet: a mod section's rows must not carry a
  smaller font size or a padding of their own (they are the card's own rows).

Red first: the first run of the test failed on the "Mark:" card at 1280×720/150 % ("the Mark card covers the game's
Positions list") — the test was over-strict (the Mark page draws no Positions list) and was corrected to model the
three set-up pages separately; the placement code itself was already green.

One bound in the test was relaxed on purpose: a mod-only card is clamped to the **panel**, like the native card, so on
21:9 a wide card can reach into the pillarbox beside the 16:9 design frame — where the game draws no list at all.
The assertion is therefore "the card stays inside the panel", not "inside the frame"; the brief's requirement (never
cover the game's lists) is unaffected and is asserted separately.

## Checks

- `tools/unity.sh check` — **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Blitz|BlitzScorers|BlitzCards|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — **PASS**:
  `testcasecount="371" result="Passed" total="371" passed="371" failed="0" inconclusive="0" skipped="0"`
  (the four new `BlitzSetupLayoutTests` are in that 371 and all pass).
- `tools/unity.sh build linux64` — **PASS** (`FFXU build linux64: Succeeded (0 errors)`).
- Live runs (developer save past Luca, `BlitzScorersSelfTest`): see below.
- `python3 -I tools/check-privacy.py` — **PASS**.

## Live runs and stills

Both runs on **x-left** (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-scorers`), the scorers mod on
(`--mods`), with the **developer save past Luca** (`--devsave=82`). The owner's own saves were never read or
written: the Round 2 pack below was written by the self-test itself.

**Run 1 — `make-save`** (`--selftest-blitz-scorers=make-save --scorers-save-out=…/league-r2.ffx`):
```
ffx selftest blitz-scorers: wrote Round 2 league save pack: /data/shared/ffxu-runs/blitz-setup-scorers/league-r2.ffx (26880 bytes)
ffx selftest blitz-scorers: PASS saved /data/shared/ffxu-runs/blitz-setup-scorers/league-r2.ffx (26880 bytes)
x-left run .scratch/20261216-004318-1261212 exit 0
```

**Run 2 — `positions`** (`--loadpack=…/league-r2.ffx --selftest-blitz-scorers=positions --scorers-shots=pos-shots`):
the self-test stops on the half-time **Assign Positions** page (the page with the game's Positions list), photographs
the set-up card at 16:9 and 21:9 and Interface 85/100/150 %, and compares the card's resolved rect with the game's
Positions band each time:
```
ffx selftest blitz-scorers: Assign Positions page (league R2): Top Scorers · League R2
positions-page: card=(960,396,260x244)  positionsList=(960,108,192x270)  hitPositionsList=False panelScale=0.800
positions-page: card=(1129,466,256x259) positionsList=(1129,127,226x318) hitPositionsList=False panelScale=0.680
positions-page: card=(640,264,253x243)  positionsList=(640,72,128x180)   hitPositionsList=False panelScale=1.200
positions-page: card=(1210,396,260x244) positionsList=(1210,108,192x270) hitPositionsList=False panelScale=0.800
positions-page: card=(1424,466,256x259) positionsList=(1424,127,226x318) hitPositionsList=False panelScale=0.680
positions-page: card=(807,264,253x243)  positionsList=(807,72,128x180)   hitPositionsList=False panelScale=1.200
ffx selftest blitz-scorers: PASS league R2 verified (Assign Positions page: the mod card is clear of the game's
  Positions list at 16:9/21:9 and UI 85/100/150%)
x-left run .scratch/20261216-004714-1377829 exit 0
log-scan: ok: 20261216-004714-1377829.log: 0 exception/error line(s) in 0 kind(s), 0 over 10
```
`hitPositionsList=False` in all six combinations (the card's rect and the game's list rect never intersect).

### Stills for the lead

Under `.scratch/blitz-setup-scorers/shots/` (each shows the game's Positions list — "Positions", LF/RF/MF/LD/RD/GL —
untouched in the top right, and the mod card "Top Scorers · League R2" below it, in the same column):

- `positions-16x9-ui85.png` (1280×720, Interface 85 %)
- `positions-16x9-ui100.png` (1280×720, Interface 100 %)
- `positions-16x9-ui150.png` (1280×720, Interface 150 %)
- `positions-21x9-ui85.png` (1680×720, Interface 85 %)
- `positions-21x9-ui100.png` (1680×720, Interface 100 %)
- `positions-21x9-ui150.png` (1680×720, Interface 150 %)

### What the live runs showed about the page

- The mod-only card appears on the **half-time set-up page** (the Assign Positions page, game window 1 / message -1,
  8 rows). On the pre-match set-up page the game shows no card at all, so there is nothing to place.
- At Interface 150 % the card is narrower in panel units and sits a little further left; the game's list is untouched
  in every case.

## Follow-ups

- The card's own row height is unchanged, so a mod section with many rows is cut off (not scrolled) on a mod-only
  card: a future lane could put the mod section in a scroll view.
- The review of this lane is the lead's job (this lane only implements and checks).
