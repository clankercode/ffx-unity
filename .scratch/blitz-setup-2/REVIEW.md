land with follow-ups
reviewed head d0d0a4c87 (lane), gates rerun on 76eb51cab (merge of ffxu-dev at fe4531fdf; no conflict, touches none of the lane's files)

# Review of B299 blitz-setup-2 (Opus, medium)

## Findings

No defects found; no fix commits. The three changes do what the report says, and the shared-window change cannot
reach non-Blitz windows in a way that moves or recolours them.

1. **Text-order formatting (MessageView.Layout).** Every row and every extra line goes through the one `Markup` in
   text order, blank lines included. Only the carried `_color` state changes, and only where a line held nothing but
   codes. Before the change, such a line's `{0a:xx}` was dropped. That was the owner's bug, and in game text it is
   always a mistake. Other cases:
   - A colour that spans lines: `EndLine` already closes the span at every `\n`, and `Span()` reopens it from
     `_color` on the next glyph. The colour state carries over exactly as before.
   - `{0a:xx}` at the end of a page/row: it is now applied before the next row instead of being lost.
   - The rebuilt `shownText` prefix now reuses `formatted[j]` instead of formatting a second time. The old path
     formatted rows past the game's count a second time, after later pieces, with the wrong carried colour; this
     path is now correct too.
   - Unmarked windows (dialogue without `{10:xx}` row marks, B294 message pages, Al Bhed text) take the `else`
     branch, which is unchanged.
   - Choice rows: `rows[index]` is the same string as before. Its colour now matches the game's.
2. **Band centring (CentrePitchedLines).**
   - It only acts when `w.Pitched`. Pitch is set only for Blitzball event windows (`UsesGamePitch(blitz, ...)`).
   - Every other window calls `ApplyPitchedLineHeight(NaN)`, which returns at once: `want` is 0 and
     `PitchedLineShift` is 0. Nothing is written.
   - The shift is a `translate` on Body and Fill. Layout boxes, row placement and `AlignBody`'s measure
     (`worldBound.xMin`, x only) don't change.
   - Not covered by the tests: a window that turns from pitched to unpitched while shifted. Read: the NaN path clears
     the translate (`StyleKeyword.Null`). Fine.
3. **Mark card (BlitzCards).**
   - Mark mode pins `right`/`bottom` and sets `left`/`top` to auto.
   - Set Mark mode resets `right`/`bottom` to auto. Switching between the two modes never leaves both pairs set.
   - Nothing else on the page reads `SetupOrigin`.

## Fixes

None needed.

## Checks (run by the reviewer)

- `tools/unity.sh check`: ok on 988abb347 and again on the merged 76eb51cab.
- `tools/unity.sh test EditMode "Blitz|MessageView|Message|Dialogue|Subtitle|AlBhed|Tutorial|Shop"`: 190/190 on both.
- Mutation (mine): undid the colour reorder (skip blank lines before formatting them) and ran
  `ARunOfPlacedPlayers|PitchedBodyLines`. Result: `ARunOfPlacedPlayersEndsItsColourBeforeTheNextRow` Failed,
  `PitchedBodyLines…` Passed, the source was restored (cmp ok). The lane's own mutations for the other two fixes are
  in `mut/status.txt`.
- Live, non-Blitz windows (`--selftest-tutorial=play --devsave=47`, Belgemine, aeon tutorial):
  - Before: build 164's player on x-boss. After: this head on x-left. Interface scale 100% and 70%.
  - All four runs PASS: 89 steps, 0 blank frames, 0 log errors. 60 pictures each.
  - The message window ("Possessing the Summoner's Soul…") and the help/menu text are the same before and after at
    both scales.
  - The only pixel differences are the animated aeon model, sub-pixel anti-aliasing (different GPUs) in a stat panel
    the change doesn't touch, and one frame caught at a different point of the window's fade-in.
  - Pictures: `.scratch/blitz-setup-2/review/pics/` (cmp-step04-100.png, crop-*.png).
- Live, Blitzball (`--selftest-blitz --blitz-menus --devsave=24`, 70%, `--blitz-sizes=960x720,1680x720`) on x-left:
  - PASS, 0 log errors.
  - The Set Mark names sit on the LF..GL label rows.
  - The Mark: table is bottom-right at 4:3 and 21:9, in both looks. It is clear of the player list, the Mark: window
    and the help text, and nothing else on the page moved (`review/pics/mark-sizes-70.png`).
  - The lane's own pictures cover 16:9 at 100%/70% and the colour run.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, all within 12/255, worst mean 9.224.
- Boxes cleaned: x-left `clean --all` (1.1G), x-boss `clean --all` (425M).

## Cost

- `Layout` runs once per decoded game update (`Ui` only calls `Messages.Render` when `host.View.Decoded` changes),
  not every frame.
- New allocation: one `string[marks.Length]` per layout of a window with row marks. That is tens of bytes next to the
  `StringBuilder`, strings and arrays `Layout` already makes. In the late-`shownText` path it saves a second `Format`
  per earlier row.
- `CentrePitchedLines` per message render:
  - Reads `resolvedStyle.fontSize` and compares three cached fields.
  - Calls `MeasureTextSize` only when size, weight or face changes.
  - Writes styles only when the shift moves by 0.05 or more.
  - Unpitched windows do one NaN compare.
- Mark card: style writes only on a mode or panel size change.
- Nothing new per frame when nothing changes.

## Follow-ups

- (a)-(d) from REPORT.md stand: name pad at 50-70%; a tall card at 4:3 and large scale; no dev-save tour of the
  bracket page; no save with a team over six.
- (e) No test pins the pitched → unpitched reset of the Body/Fill translate. It is right by reading; a small
  EditMode test could cover it if the Window class gets a test seam.
- (f) Live colour across lines in a coloured choice outside Blitzball (for example a shop's "Not enough gil" choice in
  red) was not staged. The unit test and the code read cover it.

## Owner check

The three checks in REPORT.md, unchanged:
1. On a Blitzball set-up screen with more players than places, only players already placed are blue; Jumal and
   Jassu are white.
2. At 70% and 100% Interface scale, the names in Positions and Set Mark sit on the LF..GL rows, and the bracket page
   text sits in its bars.
3. In Set Mark → Mark:, the comparison table is in the bottom-right panel, clear of the lists and help text, at 4:3
   and 21:9.

Plus one quick look: dialogue and tutorial windows outside Blitzball look exactly as in build 165.
