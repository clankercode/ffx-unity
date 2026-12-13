ready d0d0a4c87

# B299 blitz-setup-2: the blitzball set-up screens (selected colours, alignment, mark table)

Three owner reports from build 156, map 347 (bltz02), Remastered, Interface scale 70%, 2820×1364. Lane commit
689e13039 (three fixes + tests), merged with ffxu-dev at d0d0a4c87. Pictures:
`.scratch/blitz-setup-2/pics/{before,after}/` (ignored, in this worktree).

## 1. 2221: placed players drawn blue (Jumal, Jassu)

- **Cause.** The colour came from the game's own text, not from FFXU state. The game writes the Assign Positions
  list as one message: a `{0a:41}` (blue) before each run of placed players, and `{0a:41}` alone on a line to end
  the run before the next unplaced name. `MessageView.Layout` skipped blank extra lines *before* formatting them. So
  the closing code was never applied, Markup's carried colour stayed blue, and every following row (Jumal, Jassu)
  drew blue. Zev stayed white because a colour code came right before him.
- **Change.** `MessageView.Layout` formats every piece once, in text order, blank lines included (`formatted[]`).
  It only then skips the blank ones for layout. The colour at each row is now the game's rule: the last `{0a:xx}`
  before it.
- **Class.** Every game window that lays out rows from a message with colour codes on lines of their own: the
  set-up list, substitutions, the reserve list, and any choice window with a coloured run. All of these share
  `MessageView.Layout`, so they are all fixed. No name list and no blitz-only code.
- **Test.** `BlitzTests.ARunOfPlacedPlayersEndsItsColourBeforeTheNextRow` uses synthetic names: blue run, closing
  line, white rows. It fails with the fix undone (mutation run, `mut/status.txt`).
- **Live.** devsave 24 (Luca, six Aurochs, all six get placed). At each step of Assign Positions, the measured row
  colours are: placed rows blue (124,165,228), the cursor row gold, unplaced rows white (205,207,200). See
  `after/positions-100-midassign.png` (2 placed, cursor on the 3rd, 3 white below).
  - devsave 24 has no team bigger than six, so the owner's exact layout (eight players with a gap) can't be staged
    on a developer save. The unit test covers that layout. The owner's screenshot is the "before".

## 2. 2219 / 2221 / 2225: window text not aligned ("subtitles … scaled down")

- **Cause.** The blitz pages draw the game's message windows with a pitch. Each line is one game row, `GameLinePitch`
  = 16 PS2 rows scaled to the frame, and the game's own 2D labels (LF, RF … GL, the bracket bars) sit on that pitch.
  FFXU drew the body as one label with a `<line-height>` tag, laid out from the top of the window. That put each
  line's text (pitch − line height)/2 above the middle of its band.
  - The gap depends on Interface scale, because the font shrinks but the pitch does not: about 3 px at 100%,
    ~7 px at 70% on 1280×720, ~12 px at the owner's 70% on 1364 rows.
  - This is the "scaled down" the owner saw. It is neither a fixed offset that assumes 100% nor the game's layout
    drawn at another size. The pitch itself is right; only the in-band offset was wrong.
- **Change.** `MessageView.PitchedLineOffset(pitch, lineHeight)` returns `(pitch − lineHeight)/2`.
  `Window.CentrePitchedLines()` measures the body font at its current size, only when the size or weight changes,
  and moves Body and Fill down by that amount. Unpitched windows are untouched.
- **Class.** Every pitched window. That covers the Positions column, the Set Mark column, and the bracket page
  (windows 0/6, the 2219 picture), on all blitz pages (B154/B175/B180/B283), at any Interface scale and Subtitle
  size.
- **Test.** `PitchedBodyLinesSitInTheMiddleOfTheirBandsAtEveryInterfaceScale` runs scales 0.5/0.7/1/1.5 at 1280×720
  and 2820×1364, plus NaN, zero and too-tall-font edges. It fails with the fix undone (mutation run).
- **Live, measured.** Positions names (x 834-870) against the game's LF..GL labels (x 800-830), row centres in px
  at 1280×720:

  | | labels | names before | names after |
  |---|---|---|---|
  | 100% | 145.5 171.5 201 229 256.5 | 142.5 170.5 200 226 253.5 (−3) | 145.5 173.5 202.5 229 256.5 (≤ ±1.5) |
  | 70% | same | 138 166 195 223 249 (−6.5 to −7.5) | 144.5 172.5 201.5 229 256 (≤ ±1) |

  The Set Mark column measures the same: 100% 145.5…285.5, 70% 144.5…284. Pictures:
  `before|after/positions-{100,70}.png`, `before|after/setmark-{100,70}.png`.
- **Not toured.** The bracket page (2219) is not reached by the devsave 24 tour. It uses the same pitched window,
  and the unit test covers its geometry.
- **Left as it was.** At 70% the names sit right after the label letters ("MFLetty"). That is the game's x
  position for the name column (the B180 layout); the owner's 2221 shows the same. It is a horizontal point, not
  this report's misalignment. Follow-up (a).

## 3. 2225: mark / Tech Copy table into the bottom-right quadrant; "Set Mark" text

- **Cause.** The B283 comparison card in Mark mode sat by its top-left corner in the bottom-left panel. There it
  covered the left panel's player list and the game's 2D label under it ("Wither Tackle" in the owner's 2225).
- **Change.** `BlitzCards.SetupOrigin` in Mark mode now returns the frame's bottom-right corner, inset 2.5%.
  `PlaceSetup` pins the card by its bottom-right corner (`style.right` and `style.bottom`), so its own size never
  pushes it off-frame. The "Set Mark" title is part of item 2's pitched column and is fixed with it.
- **Class.** Every look and aspect: 16:9, 4:3 and 21:9, Remastered and Classic, every Interface scale. The card is
  sized from its content, so it stays readable at both extremes.
- **Test.** `BlitzCardsPlaceMarkClearOfChoiceWindowAndFollowClassicLook` checks panels of 1280×720, 960×720 and
  1680×720 and cards of 125×115, 250×230 and 420×345. The card must be in the right half, in the bottom half
  (heights ≤ 230), inside the frame, and within 5% of the bottom-right edges. It also checks the live `style.right`
  and `style.bottom`. It fails with the fix undone (mutation run).
- **Live.** `after/114-117-size-mark-*` (960×720 and 1680×720, both looks) and `after/setmark-70.png` (16:9 at
  70%). The card is in the bottom-right panel, clear of the Mark: list, the player list and the help text.
  `before/110-113-*` show it in the bottom-left.

## Why C#, not Lua

All three are in the shared window layout (`MessageView`, `BlitzCards`), which runs every frame for every game
window. That code has no Lua surface, and moving the layout core would not be a Lua-shaped change. The card's place
is one function of the frame size.

## Checks

- `tools/unity.sh check`: FFXU compile ok at d0d0a4c87 (after merging ffxu-dev).
- `tools/unity.sh test EditMode "Blitz|Subtitle|UiScale|Message"`: 148/148 at 689e13039, and
  148/148 at d0d0a4c87 after merging ffxu-dev.
- Mutations: each fix undone fails its own test: colour → `ARunOfPlacedPlayers…`, align → `PitchedBodyLines…`,
  card → `BlitzCardsPlaceMark…`; restored (`.scratch/blitz-setup-2/mut/status.txt`).
- Live on x-boss, player built from 82e3828d6: devsave 24, `--selftest-blitz --blitz-menus`, at 100% (+ sizes
  960×720 and 1680×720, both looks) and 70%. Both runs PASS, log-scan 0 errors.
- Sweep: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2 tools/xleft.sh sweep 7 15 27`. 3/3 PASS, 3 exact
  map/update matches, all within 12/255, worst mean 9.258.
- Boxes cleaned: x-left (293M) and x-boss (2.5G), `clean --all`.

## Follow-ups

- (a) Positions/Set Mark name column at small Interface scales: the names start right after the 2-letter label
  (the label is the game's 2D sprite, the name x is the game's). A small left pad would read better at 50-70%.
  This is the owner's call.
- (b) At 4:3 a card taller than ~270 px (large Interface scale with long names) can't fit in the bottom half. It
  stays in the right half, inside the frame, pinned bottom-right, so it covers the right of the bottom panel
  only.
- (c) The bracket page (2219) has no developer-save tour. A `--blitz-menus` step that opens the bracket would give
  live pictures.
- (d) The colour case with more than six players needs a save with a bigger team. Only the unit test covers it now.

## Owner checks

1. **Placed players' colour (2221).** On a blitz set-up screen with more players than places, assign positions.
   Only players already placed (shown on the right) are blue. Players not placed, Jumal and Jassu in your picture,
   are white.
2. **Window text alignment (2219, 2221, 2225).** At your 70% Interface scale, and at the default 100%: the names in
   Positions and Set Mark sit on the same rows as LF..GL, and the bracket page text sits in its bars, not above
   them.
3. **Mark table (2225).** In Set Mark → a player's "Mark:" list, the comparison table sits in the bottom-right
   panel. It covers neither the player list, nor the Mark: list, nor the help text, and it is readable at 4:3 and
   21:9.
