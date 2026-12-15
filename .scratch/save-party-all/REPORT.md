ready 0fb8c82f7

# B420 save-party-all

**Commits.**
- `5e4084800` lane(save-party-all): list the whole party in save details.
- `0fb8c82f7` lane(save-party-all): check the standalone Save and Load screens.

**Cause.** The details table read the party from the save header's bytes +5..+0xc. They are not the party.
`MenuSave_PackSave` copies the game menu's own player list there (menu memory, as the menu last built it, 0xff
padded) and then writes the front line over +5..+7. A save the port packs in the field, while that list is still
short, holds the front line and nothing else: three names of seven. A save packed after the game menu rebuilt its
list holds everyone. That is why it looked inconsistent.

**What the header holds** (110 developer saves, story 42 to 3210: `.scratch/save-party-all/table.txt`, `scan.txt`):
- In 109 the header is exactly the save body's front line followed by its reserve, in the same order.
- Save 3 (story 66, Rikku a guest then) is the exception: header Tidus, Rikku; the body's front line is Tidus only.
- Live, every quick save the port wrote in the field holds the front line alone in the header (the body is complete):
  - dev 10: header `[0 4 5]`, body front line `[0 4 5]`, reserve `[1]`.
  - dev 31: header `[0 4 1]`, front line `[0 4 1]`, reserve `[2 5 3]`.
  - dev 110 (Gagazet, story 3210): header `[1 2 6]`, front line `[1 2 6]`, reserve `[3 0 4 5]`.
- So on the old table dev 110 lists Yuna, Auron, Rikku: the owner's case (three of seven on a Gagazet save).
- The owner's save 638 was not opened (owner saves are never read).

**Fix.**
- `SaveLibrary.ReadParty` reads the save body: the front line (`g_SaveInParty`, 3 slots), then the reserve
  (`g_SaveOutParty`, 17 slots), then ids 0..6 whose `ply_save` flags have `MsGetSavePlyJoined` (0x10) and are in
  neither list (away with the story). Empty, unknown and repeated slots are skipped. Seymour is listed only where a
  save has him in a list. Aeons are never listed. `SavedPartyMember.FrontLine` marks the front line's rows.
- `SaveHeader.Party` (the seven header bytes) is kept and no longer read by anything.
- The front line and the rest are told apart by a rule under the third row: a 1 px line with 7 px of room (5 px in a
  short pane). No rule when every listed member is in the front line, or none is. The reserve keeps its row style.
  The columns (name, S.Lv, HP, MP) are unchanged.
- The table is built in one place (`AnywhereLoadView.PopulatePartyTable`, one caller). One view serves all four
  screens: the Esc menu's Saves page (Anywhere and Classic tabs), the save sphere's Save screen ("Save game ·
  Classic book": the owner's) and the title's Load screen. No other code reads a save's party (checked by search).
- Seven rows fit at 1920×1080 at 85% and 150%:
  - Roomy pane (the details body 385 px or taller): the save picture takes the height the table leaves, from 84 px
    up to 200 px. It had a fixed height, which pushed the seventh row past the pane's bottom.
  - Short pane (under 385 px: 288 px in the Esc menu at 150%): compact. The rows tighten and the picture sits
    beside the head of the save, 84 px tall, instead of above it.
- `--selftest-save-party --devsave=N [--party-ui-scale=PCT] [--save-party-expect=N] [--save-party-classic]
  [--save-party-screens]` (new `SavePartyTest`): logs the header beside the body's lists, checks the table's count,
  its rule and that it ends inside the details pane, and takes a picture of each screen. With `--save-party-screens`
  it goes on after the menu: Back, Back, then the standalone Save screen (Classic slot 1) and the Load screen.
- `docs/dev-tools.md`: "The party table lists everyone who joined (lane B420)".

**Brief items.**
1. Header bytes at 5..11: found (above). The party is read from the save body: front line, then reserve, then other
   joined members; no aeons.
2. Front line and reserve apart: the rule under the front line. Columns and size limits kept; seven rows fit at
   16:9 85% and 150% on every screen (tables below).
3. Same table everywhere: one populate and one view for both tabs, the Save screen and the Load screen.
4. Tests that fail first: `ReadPartyListsTheWholePartyWhenTheHeaderHoldsTheFrontLineOnly` (3 in the header, 7 joined,
   lists 7) and `ReadPartyOnAnEarlySaveListsOnlyThoseWhoJoined`. Both failed on the old reader.

**Tests.**
- Red, new tests on the old code (filter `AnywhereSaveTests|AnywhereLoadPopupTests`): 35 run, 28 passed, 7 failed.
  The four reader tests, the rule test, and the fit test's two cases (85%, 150%: "the seventh row ends inside the
  details pane").
- Green, the brief's filter: 119 run, 116 passed, 0 failed, 3 skipped.
  `SaveLibrary|AnywhereLoad|Saves|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  The XML's first line reads `result="Skipped:Ignored"`; the three are ignored without the game present
  (`NativePotionEditSavesShowsAndRevertsWhenTheGameIsPresent`, `PrimerScanTimeOnTheDeveloperSaves`,
  `NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent`). XML: `.scratch/unity-EditMode.gDIINBx7.xml`.
- `SevenPartyRowsFitAtWidescreenScales` has four cases: the Esc menu's page and the standalone Save screen, each at
  85% and 150%. Its first standalone version failed on a fixture point, not on layout: that screen opens on its
  "New save" row, which shows an empty pane. The case now selects the save under that row, as a player does. The
  pane it measures is 430 px at 85% and 367 px at 150% (the menu's: 430 and 288).
- The last run came after the last code edit. Evidence: `red-summary.txt`, `final2-test.log` in
  `.scratch/save-party-all/`; the earlier green of the first commit was 117 run, 114 passed (`green7.log`).
- `tools/unity.sh check` and `tools/unity.sh build linux64` on the final code: exit 0 each (`final-check.log`,
  `final-build.log`). The build before them: "FFXU compile ok", "Succeeded (0 errors)".
- `tools/check-privacy.py`: clean.

**Live** (x-boss, hidden, 1920×1080, developer saves only; two rounds, 6 runs each, all PASS).
Each run boots developer save N, writes a quick save and opens Esc > Saves. Round 2 added `--save-party-screens`.

Round 1, the Esc menu's tabs (`.scratch/xleft/20261216-0049*` to `0051*.log`):

| Save | Scale | Rows (front line first) | Rule | Picture (Anywhere, Classic) | Table | Bottom edge / pane |
| --- | --- | --- | --- | --- | --- | --- |
| 10, early | 85% | 4: Tidus, Wakka, Lulu, Yuna | 8 px | 355×200, 363×200 | 118 px | 761 / 761 (pane 430) |
| 10 | 150% | 4 | 5 px | 149×84, 152×84 | 107 px | 388, 367 / 461 (pane 288) |
| 31, mid | 85% | 6: Tidus, Wakka, Yuna, Auron, Lulu, Kimahri | 7 px | 290×164, 326×180 | 160 px | 761 / 761 |
| 31 | 150% | 6 | 5 px | 149×84, 152×84 | 146 px | 427, 406 / 461 |
| 110, late | 85% | 7: Yuna, Auron, Rikku, Kimahri, Tidus, Wakka, Lulu | 7 px | 253×142, 288×159 | 181 px | 761 / 761 |
| 110 | 150% | 7 | 5 px | 149×84, 152×84 | 164 px | 446, 424 / 461 |

Round 2, the standalone screens (`.scratch/xleft/20261216-0111*` to `0113*.log`; each run's PASS line lists
"Anywhere tab, Classic tab, Save screen, Load screen"):

| Save | Scale | Save screen (Classic slot 1) | Load screen (the quick save) |
| --- | --- | --- | --- |
| 10 | 85% | 4 rows, rule 8 px, picture 363×200, table 118 px, bottom 750 / 750 (pane 430) | 4 rows, picture 355×200, table 118 px, 750 / 750 |
| 10 | 150% | 4 rows, rule 5 px, picture 152×84, table 107 px, bottom 317 / 489 (pane 367) | 149×84, table 107 px, 338 / 489 |
| 31 | 85% | 6 rows, rule 7 px, picture 326×180, table 160 px, 750 / 750 | 290×164, table 160 px, 750 / 750 |
| 31 | 150% | 6 rows, rule 5 px, picture 152×84, table 145 px, 355 / 489 | 149×84, table 145 px, 376 / 489 |
| 110 | 85% | 7 rows, rule 7 px, picture 288×160, table 180 px, 750 / 750 | 253×143, table 180 px, 750 / 750 |
| 110 | 150% | 7 rows, rule 5 px, picture 152×84, table 164 px, 374 / 489 | 149×84, table 164 px, 395 / 489 |

The first three rows are the front line in every run. At 85% the table ends at the pane's bottom edge (the picture
gave up its height: 200 px with four rows, 160 px with seven). The standalone screens were opened the way `Ui` opens
them when the game raises its save screen (`AnywhereLoadView.Open`), with the game's own place and name readers.

Log lines (`.scratch/xleft/2026*.log`, `ffx selftest: save-party:`), for example:
- `header +5..+0xc holds [1 2 6] ...; the save body has the front line [1 2 6] and the reserve [3 0 4 5]; the table
  lists 7 (3 in the front line; * is any other): Yuna, Auron, Rikku, Kimahri*, Tidus*, Wakka*, Lulu*`
- `devsave110-150 Save screen: Save 1 · 1920x1080, UI scale 150% (panel 1.20), a page of its own, Classic book: 7
  rows [...], 3 of them the front line, the rule under the front line 5 px tall; picture 152x84, table 164 px tall,
  its bottom edge 374 against the details pane's 489 (pane 367 px): the whole table is in view`
- `PASS (save party: developer save 110, 1920x1080, UI scale 150%: Quick save lists 7 [...], the whole table in view
  on Anywhere tab, Classic tab, Save screen, Load screen)`

**Stills** (`.scratch/save-party-all/stills/`, 1920×1080, 24; not viewed by this lane, which cannot read images):
- Menu tabs, round 2: `save-party-devsave{10,31,110}-{85,150}-{anywhere,classic}.png` (12).
- Standalone screens, round 2: `save-party-devsave{10,31,110}-{85,150}-{save-screen,load-screen}.png` (12).
The ones to look at first: `save-party-devsave110-150-save-screen.png` (the owner's screen: seven rows, the picture
beside the head) and `save-party-devsave110-85-save-screen.png`. The command lines are in
`.scratch/save-party-all/live.sh` (round 1) and `live2.sh` (round 2).

**Clean-up done.** The 110 developer save copies are deleted from this worktree. The lane's folder on x-boss is
removed after each round (`tools/xleft.sh --host x-boss clean --all`: 452M, then 475M, player and data folders
included). x-left never held anything of this lane.

**Not verified.**
- The fit covers 16:9 at 85% and 150% only. 4:3, 200% and small windows with seven rows were not measured.
- The owner's own save 638 was not opened.
- Why the game menu's list is short when the port packs a field save was not traced further than
  `MenuSave_PackSave` and its source list. It no longer matters for the table.

**Follow-ups for the lead.**
- Owner check: a late save lists all seven with the rule under the front line, at 85% and 150%, on the save sphere's
  Save screen and the Esc menu's page, in the owner's own books (save 638 in the Classic book).
- A look change to eye: in a roomy pane the picture is now as short as the table makes it (160 px with seven rows,
  200 px with four), and in a short pane it sits beside the head at 84 px. Compact mode starts under 385 px (it was
  340 px), so panes of 340 to 384 px get the beside-the-head layout for the first time; the standalone screens are
  367 px at 150%, inside that band.
- Optional: the port's own saves still carry a three-name header. Only a tool that reads +5..+0xc would be misled;
  the stock pack code owns those bytes, so this lane left them.
- `SaveHeader.Party` is unread now and can go with the next save-library clean-up.
- `AnywhereLoadView.Present` has a new optional `saving` argument (fixtures only).
