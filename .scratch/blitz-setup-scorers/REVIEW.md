land with follow-ups
reviewed head 6fb4440af

# B413 blitz-setup-scorers: review (medium)

Lane head `9aa06fe06` (two commits: `43a3ab74e` the fix, `9aa06fe06` the report), with ffxu-dev merged as
`6d8115beb` before the review. The lane's diff against its base is 6 files, +534/-24: `BlitzCards.cs`, `ffxu.uss`,
`BlitzSetupLayoutTests.cs` and its meta, `BlitzScorersSelfTest.cs`, and the report. Read for this review:
`docs/lanes/RULES.md`, the brief, the lane's `REPORT.md`, and the owner report's text and `snapshot.txt`.
No image was viewed.

The lane does what the brief asks. A set-up card that holds only a mod section (no native player card: the half-time
Assign Positions page) now opens under the game's Positions list, in the right column of the frame, with its height
capped to the free area there and clipped instead of growing over the list. A mod section's rows are the card's own
rows again (17 px, the card's padding and columns). That is a real fix for the owner's report.

Why "land with follow-ups" and not "land": two things I could not close without a live run or a look at a picture.

1. The game's "Proceed?" prompt. The owner's snapshot of the reported page has it open. The lane's six stills were
   taken before it appears, and by the numbers the card may sit over it (follow-up 1).
2. The lane's live check measures the card against a fixed band for the list, not against the list the game draws
   (under "Placement").

The lane makes nothing worse: the new card's box is inside the old card's box (same column, lower top).

## Fixes (commits on top of the lane's head)

1. `a674f5cb3` set-up card re-placed after a hide (`BlitzCards.cs`, `BlitzSetupLayoutTests.cs`,
   `BlitzScorersSelfTest.cs`).
   - The bug: `Hide()` reset `_setupStandalone` while the card's styles stayed as they were (clip, height cap,
     place). `RefreshModSections()` places the card again only when the mode it needs differs from that flag. So a
     native Set Mark card shown straight after a hidden mod-only card kept the mod-only card's clip and its lower
     place: it opened at 0.44 of the frame instead of 0.28 and was cut at the mod-only height limit. It needs a hide
     between the two screens (a menu over the game, a battle, text not yet read), so it is rare in play, but the
     state was wrong. The flag now stays as the styles are, like the "Mark:" flag beside it; the next show places
     the card when its mode differs.
   - `SetupStandalone` is therefore true while the card is hidden. The live self-test's positions capture now also
     requires `SetupShown`, or it could photograph a hidden card.
   - Tests added: `ANativeCardShownAfterTheModOnlyCardWasHiddenIsPlacedAsTheNativeCard` (fails on the lane's own
     code), `AWideModOnlyCardOnANarrowScreenMovesLeftAndStaysUnderTheList` (4:3 on the largest scale), and
     `TheShownSetUpCardsAllocateNothingPerGameUpdate` (60 updates of each card, 0 B). The layout sweep gains a 16:10
     screen (1920x1200), a 32:9 screen (3840x1080) and a left-edge check: 5 screens x 4 scales x 4 card sizes = 80.
   - `Stats` and `Compare` take `UiText?` now: the test hook passes no text (the card shows `#id`). My first version
     of the hook had added two CS8604 warnings; this removes them.
2. `6fb4440af` document the standalone card's place (`docs/modding.md`). The `set_card_section` row now says where
   a standalone section sits and that its card is cut off instead of growing over the list.

## What was checked, and how

### 1. Placement: clear of the Positions list at 85-150 % and 4:3/16:9/21:9

The lane's live run on x-left (its log is `.scratch/xleft/20261216-004714-1377829.log`, lines 3588-3613). Panel
units; the card is x, y, w x h.

| screen | card, as drawn | band for the list | band bottom to card top |
| --- | --- | --- | --- |
| 16:9, 1280x720, 100 % | (960, 396, 260x244) | (960, 108, 192x270) | 18 |
| 16:9, 1280x720, 85 % | (1129, 466, 256x259) | (1129, 127, 226x318) | 21 |
| 16:9, 1280x720, 150 % | (640, 264, 253x243) | (640, 72, 128x180) | 12 |
| 21:9, 1680x720, 100 % | (1210, 396, 260x244) | (1210, 108, 192x270) | 18 |
| 21:9, 1680x720, 85 % | (1424, 466, 256x259) | (1424, 127, 226x318) | 21 |
| 21:9, 1680x720, 150 % | (807, 264, 253x243) | (807, 72, 128x180) | 12 |

What these lines show, and what they do not:

- The card column is measured. `VerifyCardClearOfPositionsList` (`BlitzScorersSelfTest.cs`) reads the card's drawn
  box after the layout at that screen and scale. All six lines say `hitPositionsList=False`.
- The band column is not measured. It is `BlitzCards.GamePositionsBand`: a fixed part of the frame (0.60-0.72 of its
  width, 0.12-0.42 of its height), computed in the self-test by the same function the EditMode test uses. So the six
  lines say the drawn card is clear of the band at six settings. They do not say where the game drew its list.
- That the band contains the game's list rests on two image measurements the lane cites in its report: the owner's
  screenshot (the list's text at 0.626-0.697 of the frame's width and 0.152-0.40 of its height, at 85 %) and an
  older reference still at 1280x720 (0.63-0.72, 0.15-0.40). I saw neither.
- The owner's snapshot agrees as far as it goes. The Positions window's script point is (330, 46) of the game's
  512 x 416 screen: 0.645 of the width, inside the band's column, and 0.111 of the height, at the band's top.
- I recomputed the card's origin and the band from the formulas for all six lines. Both reproduce the log to within a
  unit. The 85 % panel is 1882.35 x 1059.12.
- The free height under the band is `0.56 x frame height - 8`: 496 (100 %), 585 (85 %), 328 (150 % on 1280x720)
  and 303 (4:3 on 960x720 at 162 %, the smallest tested). The card as drawn is 243-259 tall, so the bundled
  five-row card fits in every tested case. Even the tallest measured card leaves 44 units at the smallest free height.
- At 4:3 on the largest scale the widest card the stylesheet allows (420) does not fit right of its origin, and the
  clamp moves it 33 units left. The bundled card (253-260) is not moved.

### 2. Shown only on the set-up screen, hidden on every exit path, no per-frame allocation

Checked by reading `BlitzCards.cs` at head, then pinned by tests.

- The mod-only card needs all of: set-up mode, half time, no tech grid open, no menu over the game, a mod section
  marked standalone, and no native card open (`RefreshModSections`).
- It needs no particular game window. It is up on every page of the half-time set-up that meets those conditions.
- It is hidden by:
  - a menu over the game: `Ui.cs:745` calls `Cover(blitzCoverBlocked)` every drawn frame, and `Cover(true)` hides;
  - a battle or text not yet read: `Render` hides (`Ui.cs:671`);
  - leaving the blitz event: `Ui.cs:672` hides when the event is no longer a blitz one;
  - the tech grid opening, half time ending, or set-up mode ending;
  - the mod clearing or stopping its section: the styles are restored, then the card is hidden;
  - a native card opening: the card changes place.
- Allocation: the card is placed again only when its mode changes, `Cover(false)` re-renders only when the mod
  changed its section, and the bundled Lua mod rebuilds only when `scorers_version()` changes. The new test measures
  0 B over 60 updates for the mod-only card and for the native card with the section under it, through the same code
  `Render` uses. It passed in all five runs of this review.

### 3. Mod API

The lane adds no function and no API number. `standalone` was already a field of the `spec` of API 21's
`ffxu.blitz.set_card_section`, and the lane's commits touch neither `ModHost.Api21.cs`, `ModManifest.cs` nor
`docs/modding.md`. After the merge `ModManifest.CurrentApi` is 25 and the bundled mod declares `api = 21`: no clash.
The one gap in the docs is closed by `6fb4440af`.

### 4. The tests are real

- The lane's layout test had never been red on the real placement. Its only red was an over-strict "Mark:"
  assertion, which it then corrected (its report, "Red first"). So I ran `BlitzSetupLayoutTests` on two mutated
  trees, each made from a byte-for-byte backup, and compared the tree against the backup afterwards.
- Red A, the card back at the lane's old place (0.28) and `Hide()` resetting the flag: 7 tests, 3 pass, 4 fail.
  - `SetUpCardNeverCoversTheGamesPositionsOrFormationLists`: "1280x720 at 85 % (230x120): the mod card covers the
    game's Positions list"
  - `TheModOnlyCardStartsUnderTheGamesPositionsList`
  - `AWideModOnlyCardOnANarrowScreenMovesLeftAndStaysUnderTheList`
  - `ANativeCardShownAfterTheModOnlyCardWasHiddenIsPlacedAsTheNativeCard`
- Red B, only `Hide()` resetting the flag again (the lane's own code, for the new test): 7 tests, 6 pass, 1 fail.
  - `ANativeCardShownAfterTheModOnlyCardWasHiddenIsPlacedAsTheNativeCard`: "Expected: Visible But was: Hidden"
- Green, the final tree: the lane's filter passes 374 of 374 (the lane's 371 plus the 3 new tests), and
  `BlitzSetupLayoutTests` 7 of 7.
- The EditMode test makes the same comparison as the live check: the card against the band.

### 5. Checks on the final tree

Both ran on the files as committed in `a674f5cb3` and `6fb4440af`.

- `tools/unity.sh check`: compile ok (through the editor: the worktree has no project-file stamp), and no compiler
  warning in the three changed C# files.
- `tools/unity.sh test EditMode "Blitz|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  374 total, 374 passed, 0 failed, 0 inconclusive, 0 skipped.

## Not verified

- No image was viewed: not the lane's six stills, not the owner's screenshot, not the reference still. Two things
  rest on the lane's word: that the band contains the game's list, and that the list is open in the six stills. On
  the second: the trace's last line for the captured page (update 1228) lists three messages, none open yet, and the
  capture began within ten frames. So the log does not show which windows were open in the stills. One look at
  `shots/positions-16x9-ui100.png` settles it.
- I ran nothing live. The lane's live stills cover 16:9 and 21:9 at 85/100/150 %. 4:3 is covered by the layout test
  only.
- The native plug-in was not rebuilt after the merge. The merge brought B419's `mesh_matrices.rs`; nothing native
  changed in the lane or in this review. The lead's post-land native once covers it.

## Follow-ups

1. **The game's "Proceed?" prompt on the same page was not photographed, and the card may sit over it.**
   - The owner's snapshot of the reported page has two windows open: the Positions list (window 3, at script point
     330,46 of the game's 512 x 416 screen) and a choice window (window 0, at 256,208, the centre of that screen; two
     choices; its text reads "Proceed?", "Yes", "No"). The owner's text says the card was on that page.
   - The card needs no particular game window, so it stays up during the prompt: set-up mode and half time still
     hold, and no player card is open then.
   - The lane's six stills were taken as the page opens at half time. Its trace shows the prompt on this page in the
     earlier set-up before the first half (update 268: `w0m18:0/2|w3m17`, a two-choice window beside the Positions
     list, after the player list closed). Nothing was captured then, and no card was shown: it needs half time.
   - Where the prompt lands depends on its anchor, which FFXU reads from the window at run time. The snapshot does
     not have it. The card starts at 0.60 of the frame's width (253-260 units wide) and at 0.44 of its height.
     - Top-left corner (anchor 0; the rule the B154 comment in `MessageView.cs` records for the match's own choice
       window): the prompt's top-left corner is the frame's centre, so it fills the quadrant right of and below the
       centre, 280 units wide at least. It overlaps the card in every tested screen (1280x720 at 150 %: the prompt
       starts at x 533, y 300; the card is (640, 264, 253x243)).
     - Centre (anchor 4): the prompt is centred on the frame's centre. It reaches the card's columns when it is
       wider than a fifth of the frame: above 213 units at 150 % and 198 at 4:3 on the largest scale, so it overlaps
       the card there. At 100 % and 85 % it stays left of the card unless it is wider than 320 and 376 units.
     - Any other anchor (`MessageView.Anchor`): centred on the panel's mid-line, its bottom 16 units above 208/448 of
       the panel's height. It reaches the card's columns at 150 % and 4:3 as well, and there its bottom is 1.4 units
       above the card's top at 150 % on 1280x720 and 9 above it at 4:3. At 100 % and 85 % it stays left of the card
       unless it is wider than 320 and 376 units.
   - So the lane's line "The free area under the list is empty on every blitzball set-up page" is not shown for the
     moment the game asks to proceed.
   - Next: one live still with the prompt up at half time (assign the positions, confirm), and an owner check to the
     same effect at 100 % and 150 %. If they overlap: hide the mod-only card while a game window other than the
     Positions list overlaps it (`MessageView.TryWindowRect` gives each shown window's drawn box), or size the free
     area from the windows the game shows.
   - The other pages of the half-time set-up were not photographed either, and the mod-only card is up on them too:
     a list page with tooltips in window 0, and the last row of the Set Mark page.
2. **The live check could compare the card with the list as drawn.** It takes its `positionsList` rectangle from
   `BlitzCards.GamePositionsBand` today. Using the Positions window's drawn box (`MessageView.TryWindowRect`) would
   make a still unnecessary to see that the list is clear.
3. **A 4:3 live still of the page.** The brief names 4:3 and the lane ran 16:9 and 21:9. The layout test passes
   there, and the widest allowed card is moved 33 units left at the largest scale.
4. **A tall standalone section is cut off.** This is documented now and nothing more. By a linear estimate from the
   five-row card (about 40 units a row), a 12-row section (the API's maximum) is about twice as tall, so about its
   last five rows are lost at 150 % on 1280x720 (free height 328) and about six at 4:3 on the largest scale (303).
   That is an estimate, not a measurement.
5. **The lane's layout test got its missing red only from this review's mutation runs.** A future change to the
   card's place should keep `SetUpCardNeverCoversTheGamesPositionsOrFormationLists` failing first.

## Evidence

All in this folder. Only this file is tracked.

- `review-check.sh`, `review-check.out`: the first chain (red A, check, filter).
- `review-final.sh`, `review-final.out`: the final chain (red B, check, filter) on the final tree.
- `review-red-place-and-hide.log` and `.xml`: red A.
- `review-red-hide.log` and `.xml`: red B on the final chain.
- `review-red-hide-first.xml`: red B from a first attempt. That chain stopped after its restore on a typo in my
  script; the result is the same 6 of 7.
- `review-green.xml`: the final tree, 374 of 374. `review-check.log` and `review-test.log` are its logs.
- `review-green-first-chain.xml`: an earlier green run on the tree before the `UiText?` change, 374 of 374.
- Outside this folder: the lane's live log `.scratch/xleft/20261216-004714-1377829.log` in this worktree (the six
  `positions-page` lines, the shot lines, and the trace lines `u199` to `u1228`), and the owner report's
  `snapshot.txt` and `report.md` under `.scratch/owner-2026-12-15e/reports/2026-12-15_2053_bltz02/` in the main
  tree, read as text only.
