review aeon-pages: land with follow-ups
900ccc24f18ef7983d1c5d9e20c73507c84c548d (reviewer's last code commit; the lane was ready at 4190c09b, ffxu-dev e5452066 merged at 22f31340)

## Findings and fixes (one commit each)

1. **Bug, fixed: 2670bf1d.** A pointer click on a greyed gear piece did nothing. `ExtraRowList.Slot` gated its clicks on
   the same flag as the grey (`ExtraStyledPage.cs:576,588,606`), while the lane's report, commit 8d154308 and the
   owner-check text say the click brings the game's own "Cannot customize."; the live check hid it by calling
   `ClickRowForTest`. `ExtraRow.Enabled` (a click acts) is now separate from `Greyed` (`ExtraMenusModel.cs:33,38`):
   a piece the game refuses is greyed and still takes its click (`:391`); Learnt, Short and no-grow rows stay greyed
   and inactive. Test `AeonsPageTests.cs:346`; the self-test taps the row's own pointer handlers
   (`AeonPagesSelfTest.cs:459,576`). Live: `refused piece 0: tapped through the row's own pointer handlers`,
   then `the game's notice (choices=False)`.
2. **Layout, fixed: 38148803, 900ccc24.** The first Customize page left its right column empty (a small piece card sat
   under the gear list; only the abilities used the right column). The piece's slots are one card beside the gear
   list (`CustomizePage.cs:61`): the hovered row's piece (kind "PREVIEW", `ExtraMenusModel.cs:411`) or the game's
   cursor's, with a last line "N of M slots empty" or the game's reason for refusing (`:428`); with the abilities open
   the card moves to the left column. It is as tall as the lists' column (`FitBoard`, `CustomizePage.cs:124`), and
   the empty lower box is hidden on the gear page (`:181`). At the 1280x720 reference: card 593x452 px beside a
   452 px, 10-row gear list (was 593x302); 476x533 px beside the abilities' 533 px column; 4:3 JP 594x444 px
   beside 444 px. Test `AeonsPageTests.cs:370`.
3. **Layout, fixed: 521cf09b.** The compare's "After" name was cut ("Serum Ring + Fire ...") by the equipment sheet's
   one-line name rule. The two names share a row and wrap (`CustomizePage.cs:102`, `ffxu-aeon-pages.uss:59-60`).
   Live: `'Serum Ring' 160x39 px, 'Serum Ring + Fire Eater' 161x39 px, cut short False/False`. Test
   `AeonsPageTests.cs:409`; the self-test (`AeonPagesSelfTest.cs:558`) fails on elided text or unequal heights.
   The sheet's card rules went in with this commit; the code that uses them is in finding 2.
4. **Evidence gap, fixed: 4fb0fefc.** The report's GC column was the whole frame (175 / 174 B/frame open against
   167 shut), which does not show the pages allocate nothing. The cost line now counts the pages' own render calls
   (`ExtraStyledPage.cs:71,190`, `docs/dev-tools.md:740`): 0 B/frame.
5. **Dead code, trimmed: 4fb0fefc, 90aa6ffe.** `ExtraStyledPage.Rebuilds`, `ExtraMenusDriver.StallAborts` and
   `ExtraMenusRowExt.SetAbility` were never read. A scan for members named only where they are declared found one
   more, `FocusOther` (`ExtraMenusState.cs:143`), kept: it names the record's focus value 0.

Checked and left as they are: the game's state is written only by its own confirm (the driver returns scan codes,
sent through `host.TapUpdates`); `extra_menus.rs` reads with bounds and null checks; Short, Have N, Learnt, the
refused tab and greyed gear mirror `TkMenuCtrlSummon` state 13, `MenuEquip_IsSelectable`, `GrowMask` and
`MenuSummon_GrowInfo`; `ffxu.menus.extra()` (API 8) is read-only, budgeted (128 calls), version-gated, and older
mods still load.

## Checks

| Check | Lane head 4190c09b (the lane's report) | Reviewed head 900ccc24 (run by the reviewer) |
|---|---|---|
| native clippy / build / install-unity / test | OK / OK / OK / 523 passed, 0 failed, 4 ignored | 22f31340, after the merge: OK / OK / OK / 534 passed, 0 failed, 4 ignored (none of the fixes touches native code) |
| `tools/unity.sh check` | ok | ok |
| EditMode "AeonsPage\|TutorialPages\|Modding\|ExtraMenu\|FieldMenu\|GearCompare" | 182 total, 181 passed, 1 failed (the known ModdingTests timing flake) | 204 / 204, 0 failed |
| devsave 109, 1920x1080 EN (x-boss) | PASS | PASS aeons=10 readback=10 customize=True |
| devsave 109, 1440x1080 JP | PASS | PASS aeons=10 readback=10 customize=True |
| devsave 109, 2560x1080 EN | PASS | PASS aeons=10 readback=10 customize=True |
| devsave 82, 1920x1080 EN (x-left) | PASS | PASS aeons=5 readback=5 customize=True |
| `tools/xleft.sh sweep 7 15 27` | exact | 3/3 PASS, 3 exact, mean RGB difference 6.891 / 9.263 |

Cost, x-boss hidden, devsave 109, `--aeon-cost=3`, 1920x1080 (4fb0fefc; the later commits add no per-frame work):

| Window | Main-thread work mean / p95 / p99 | Render thread | GPU mean / p95 | Pages mean / p95 / p99 | Whole-frame GC | Pages' own |
|---|---|---|---|---|---|---|
| Shut | 1.5251 / 2.9245 / 17.6789 ms | 0.4878 ms | 1.1192 / 1.5629 ms | 0 calls | 167 B/frame | n/a |
| Aeons open | 2.5687 / 3.8458 / 4.3682 ms | 0.5240 ms | 1.4389 / 2.1803 ms | 0.0100 / 0.0407 / 0.0492 ms | 172 B/frame | 0 B/frame, 1297 calls |
| Customize open | 2.6109 / 4.0924 / 5.0212 ms | 0.5246 ms | 1.5202 / 2.2235 ms | 0.0074 / 0.0378 / 0.0482 ms | 170 B/frame | 0 B/frame, 1282 calls |

Not measured: memory over many opens or F7 switches (the self-test opens each page once). By reading: the pages
build their elements once; the model preview is made once and its RenderTexture and command buffer are destroyed on
close (`AeonsPage.cs:221`, `EnemyModelPreview.Release`).

## Pictures for the lead (the reviewer opened none)

`.scratch/aeon-pages/review/pictures/`, from the reviewed head's player:
- `c109-en/customize-remastered.png` and `customize-classic.png`: gear list left, slots card right (the pointer
  rests on 'Brotherhood': "A celestial weapon. The game won't customize it.");
- `c109-en/customize-abilities-remastered.png` and `-classic.png`: abilities right with cost and compare
  ("Serum Ring + Fire Eater" on two lines), slots card left;
- `c109-en/customize-refused-*`: the game's notice over the gear page;
- the same in `c109-jp/` (4:3), `c109-219/` (21:9) and `c82-en/` ('Twilight Steel + Piercing').

## Owner-check text

**Aeons and Customize pages (B211).** Open Triangle > Aeons on a save with several aeons. Check:
- each aeon's 3D model is drawn large, with its stats, special attacks and Overdrive;
- L1/R1, a click or the arrows change the aeon;
- the Status / Abilities / Attributes tabs open by click or Confirm;
- Attributes shows each stat's sphere and count, and stats the aeon can't raise are grey;
- choosing one asks the game's own "Raise ... by ...?";
- for Yojimbo and the Magus Sisters the Abilities tab is grey and does nothing.

Then Triangle > Customize. Check:
- the gear list is on the left and the chosen piece's slots fill the card on the right, as tall as the list;
- moving the pointer over a row previews that piece ("PREVIEW"); the card's last line says how many slots are free,
  or why the game won't customize it;
- clicking a grey piece (celestial weapon, full piece) brings "Cannot customize.";
- clicking another piece lists the abilities it can take on the right, with item, count, Have N and "Short"; the
  slots card moves to the left;
- hovering one shows the Now / After compare; a long "After" name wraps onto two lines;
- hover only highlights; the wheel scrolls; Back leaves as the game's.

Try both looks (F7), a 4:3 and an ultrawide window, and Japanese.

## Follow-ups (not done here)

1. The hovered row's piece is shown with kind "PREVIEW" because a gear row's record has no weapon / armour kind. One
   more byte in the row extension would let the card say WEAPON or ARMOUR. The lead decides whether the preview stays.
2. With a page open the whole frame allocates 3-5 B/frame more than shut (172 / 170 against 167). It is not the
   pages' C#; find whose. The native side allocates per update while a page is open (labels, command lists); the
   managed counter cannot see it.
3. The click on a greyed piece is proven with a pointer tap sent to the row's own handlers, not an OS click.
4. Add an open / close loop to the self-test and count bytes and textures over many opens and F7 switches.
5. The Customize panel grows from 581 to 662 px (reference) between the gear list and a piece's abilities. A fixed
   92 % height gives a steady panel and 12 rows (measured in an intermediate build: 593x533 px card); not kept, as it
   also changes the page for short lists. The lead's call.
