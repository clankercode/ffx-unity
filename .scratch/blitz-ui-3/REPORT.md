ready f40a13e8

# B180 blitz-ui-3: pass targets, techniques, radar facing, the set-up menus (+ owner report 0039)

Lane commits (on `lane/blitz-ui-3`):

| Commit | What |
|---|---|
| 1a9888bb | Native FXBZ v2: the pass cursor and target, the holder's techniques, each swimmer's facing, set-up stats, window → message |
| ae99652c | Radar facing smoother, pass ring, tech card, set-up/Mark card, rows in the game's order (`RowMarks`/`RowCells`/`RowLines`) |
| 374ea7e6 | `--blitz-menus` tour, arrow-lag and kickoff checks, dev-tools docs |
| e5092eb4 | Merge of ffxu-dev (Ui.cs and dev-tools.md: both sides kept) |
| 94e1fe9a | Mod API 7: `ffxu.blitz.state()`, read-only |
| f77f08a5 | 0039: set-up names in the rows' column; the tour holds for its pictures and cancels out of Set Techs |
| f40a13e8 | Merge of ffxu-dev at 9eb82b20 (B187, B188, B190): clean, no conflicts |

Paths: `C#` = `unity/FFXUnity/Assets/FFXU/Runtime/`, `rs` = `native/ffx-unity-core/src/blitz.rs`.
Pictures: before = `.scratch/blitz-ui-3/before/` (the owner's screenshots), after = `.scratch/blitz-ui-3/after/`.
Devsave 24 throughout: a Luca match (room 62), then half-time (room 347, bltz0200).

## 1859: the pass target on the radar

- **Cause:** the radar did not read the pass menu at all. The game keeps the "Pass to:" cursor in the blitz work area,
  and FFXU had no reader for it.
- **Fix:**
  - `rs:757`/`rs:761` read the pass cursor and its swimmer (`pass_target`) while window 0 shows the pass menu
    (flag 0x100).
  - `C# UI/Blitz/BlitzRadar.cs:527` (`PassRingSlot`) draws a ring around that swimmer, colour at `:70`, drawn at `:584`.
- **Live:** "pass ring: slot 0 (game's target 0, cursor 0, candidates 0,2,3,4; holder 1)". The ring sits on the game's
  own target, on both boxes.
- **Pictures:**
  - before: `before/2026-12-09_1859_lchb08.png`
  - after: `after/023-passring.png`, `after/024..027-size-passring-*` (1920×1080 and 2560×1080, both looks)

## 1902: techniques with their HP cost

- **Cause:** the game lists only the techniques the holder can afford.
  - bltz0000 messages 26-41 build the pass/shoot menus from the equipped techniques.
  - A technique the holder's HP doesn't cover is left out, not greyed.
  - Tidus at 119 HP saw only "Normal".
  - FFXU showed the game's rows and nothing else.
- **Fix:**
  - `rs:576` (`read_techs`) reads the holder's equipped techniques (id, cost, offered or not, pass/shoot) and his HP.
  - `C# UI/Blitz/BlitzCards.cs:146` (`RenderTechs`) shows them beside the action menu with their HP cost; the ones
    the game won't offer (too dear) are greyed, as the game greys them in its own technique screens.
- **Live:** devsave 24's holder (Datto, 86 HP) has none equipped. The card says "Techniques 86 HP / None equipped",
  which is right for that save. The equipped case is covered by `BlitzTests`:
  - Sphere Shot / Jecht Shot names
  - cost
  - greyed when unaffordable
- **Pictures:**
  - before: `before/2026-12-09_1902_lchb08.png`
  - after: `after/014-techcard.png`, `after/015..018-size-techcard-*`

## 1904: radar facing out of date

- **Cause:** the arrows were not the game's facing at all.
  - `HeadingTracker` derived a heading from each swimmer's position change between updates.
  - A swimmer standing still (kickoff) kept his last heading, or none.
  - A pass turns the passer without moving him, so the arrow never turned.
- **Fix:**
  - `rs:476` (`worker_yaw`) reads each swimmer's own yaw (`chr+0x158`) every update.
  - `C# UI/Blitz/BlitzRadar.cs:99` (`FacingSmoother`, `Rate` 30/s at `:102`) turns each arrow toward it every frame,
    shortest way round. It is tracked at `:368` and stepped at `:389`.
  - Swimmers with no yaw fall back to the old heading (`:138`).
- **Live (x-left, cost run):**
  - Kickoff facings (game/arrow °): `0=0/0 1=0/0 2=0/0 3=0/0 4=0/0 5=90/90 8=0/0 … 13=-90/-90`. Every arrow equals the
    game's facing at the first match frame.
  - Arrow lag behind the game's facing: 0.0° on most seconds; 24.9-96.4° while a swimmer turns quickly. That is the
    smoothing catching up, at 30/s, in under a second.
  - 6 of 3,002 frames were over 30°.
- **Pictures:**
  - before: `before/2026-12-09_1904_lchb08.png`
  - after: the radar in `after/024..027-size-passring-*` and `after/004..007-size-*`

## 1906: Set Techs doesn't show the focused row

- **Cause:** the Set Techs grid (bltz0200 msgs 33/34) marks its rows column by column: rows 0, 10, 20 on the first
  line.
  - The old `Layout` needed the marks in ascending order.
  - It found none, drew the window as plain text, and had no cursor row.
- **Fix:**
  - `C# UI/MessageView.cs:388` (`RowMarks`) takes the marks in text order.
  - `:443` (`RowCells`) places each row in the game's own column (its pen x).
  - `C# UI/MenuList.cs:177` (`SetCells`) draws them as a grid.
  - The focused row has the usual gold edge and follows the game's cursor: keys and pad move the game's cursor, and
    FFXU reads it.
  - Mouse hover moves it in the team menus (`MessageView.cs:1000` `HoverPicks`), not in match menus (which run on a
    timer).
- **Live:** the tour logged "w4 msg 33 flags 8192 choice 0 rows 32 cursor 0 cells yes". After one Down it logged
  "choice 1 … cursor 1": all 32 rows, the cursor followed.
- **Pictures:**
  - before: `before/2026-12-09_1906_bltz02.png`
  - after: `after/095-menu-msg33.png`, `after/104-menu-techs-moved-c1.png`, `after/b-*-size-techs-*` (1920×1080 and 2560×1080, both looks)

## 1907: Set Mark stats and "Mark:" against each opponent

- **Cause:** not built. The set-up stats lived only in the game's 2D numbers for the player its cursor is on.
- **Fix:**
  - `rs:626` (`read_setup`) reads each of the 12 players' HP, SP, EN, AT, PA, BL, SH, CA and mark.
  - `C# UI/Blitz/BlitzCards.cs:176` (`RenderSetup`): on Set Mark, a card shows the player under the cursor or the
    mouse with all his stats.
  - On "Mark:" (`:207`), each opponent's EN and AT against the marker's, green where the marker is ahead and red where
    he is behind. A tackle is AT against EN.
- **Pictures:**
  - before: `before/2026-12-09_1907_bltz02.png`
  - after: `after/112-menu-setmark-hover-c1.png`, `after/113-menu-msg39.png`, `after/122-menu-mark-moved-c1.png`, `after/b-*-size-mark-*` (both sizes and looks)

## 0039: team-menu names not aligned once selected

- **Cause, part 1:** Assign Positions (bltz0200 window 1, flags 1280) takes the row mark off each player once he is
  placed, and recolours him blue.
  - A placed player after a row ran into that row: the old `Layout` put each row's text up to the next mark into one
    fixed-height row.
  - So he was drawn over the next row; in the owner's picture "Zev Ronso" sits on "Jumal".
- **Cause, part 2:** the first placed player, before every remaining row, becomes the window's body text.
  - FFXU drew the body at the window's edge.
  - It drew the rows after their cursor cell (35 points: the row's 3 px edge, 10 px padding and the 22 px cursor
    cell).
  - So a name jumped left when picked.
  - The game draws all its lines in one column with its hand cursor to the left.
- **Fix:**
  - `C# UI/MessageView.cs:293` (`RowLines`): lines without a mark among the rows are shown in place, each its own line,
    never picked. The walk still counts the game's rows (`MenuList.cs:317`).
  - `MessageView.cs:190` (`BodyAtRowText`) and `:1504` (`AlignBody`): a blitz window at the game's line spacing with a
    one-column list starts its body where the rows' text starts. The indent is measured from the first laid-out row,
    with the stylesheet's 35 points as fallback.
- **The other bltz0200 menus with a selection, checked in the tour pictures:**
  - msg 18 Yes/No
  - msg 20 Set Techs list
  - msg 22 technique slots
  - msg 33/34 the grid
  - msg 37 Set Mark
  - msg 39 Mark
  - and Assign Positions at 6, 5, 4, 3, 2 and 1 rows left.

  The rerun at f77f08a5 (`runs/menus24b-player.log`):
  - Assign Positions, every placement: the blue names start at the rows' text column (x≈255 at 1280×720), with no
    overlap. In `b-085-positions.png` four are placed and two rows are left.
  - msg 18 Yes/No, msg 20, msg 37 and msg 39 are one-column lists: the body and rows share a column.
  - msg 22 has no body text.
  - msg 33/34, the grid, keeps its cells in the game's columns. The indent is off for grids (`BodyAtRowText`), so the
    grid is unchanged.

  Gap, left as it was: the grid's cell text sits at the top of its row box (the same before this lane's 0039 change;
  `0039-before-fix2-086-menu-msg-1.png` shows the earlier run).
- **Tests:**
  - `UnmarkedLinesAmongTheRowsAreShownInPlaceNeverRunTogether`
  - `APlacedPlayerBeforeTheFirstRowStartsInTheRowsColumn` (checks the 35-point fallback against `ffxu.uss` itself)
  - `APickOnAShownLineWalksTheGamesRowNotTheLine`
- **Pictures:**
  - before: `before/2026-12-10_0039_bltz02.png`; also `after/0039-before-fix2-086-menu-msg-1.png` from the first run, with the overlap
    fixed but the body not yet indented
  - after: `after/b-070,079,081,083,085,087-positions.png` (six rows left down to one; each placed name in the column of the names still to pick)

## The tour's own bug (found live)

The `--blitz-menus` tour returned 0 on the frames where it took a picture, and 0 means "let the generic answerer
decide". That pressed Confirm in Set Techs, which toggled a technique, closed the grid and reopened it from the slots
(msg 22). Both first runs looped there until they timed out.

It now returns `Hold` on picture frames and Cancels back out of the grid and the slots
(`SelfTests/BlitzSelfTest.Menus.cs`). No game or FFXU code changed for this.

## Lua (mod API 7)

`ffxu.blitz.state()` (`C# Modding/ModHost.Api7.cs`) gives mods a read-only snapshot. It returns nil outside a match or
the team menus.

| When | Fields |
|---|---|
| Always | match, team_menus, tutorial, update |
| In a match | score; clock; holder; menu (pass/action/other); pass_target; ball; each swimmer's slot, side, position and facing; the holder's HP and techniques (id, cost, offered, kind) |
| In the team menus | each player's mark and stats |

Every table is read-only. The cards stay in C#: they are UI Toolkit cards beside the game's own windows and share
`MessageView`'s layout. A Lua card can now be built on API 7 if one is wanted.
- Docs: `docs/modding.md` "API version 7".
- Test: `Api7ReadsTheBlitzMatchAndTeamMenusReadOnlyAndAnApi6ModHasNoBlitz`.

## Checks

| Check | Result |
|---|---|
| Native | clippy, build, install, tests OK after the ffxu-dev merge (02:02) |
| `tools/unity.sh check` | compile OK (again after the f40a13e8 merge) |
| EditMode `Blitz` | 33/33 (was 31; +2 for 0039); 33/33 again after the merge (the first post-merge run passed all 33 but its teardown saw 2 new `classic/chr/*.glb` files in the shared real data folder, which no Blitz test writes; the rerun was clean) |
| EditMode `Modding\|Blitz` | 136/136 (API 7) |
| Sweep `7 15 27` (x-left) | 3/3 PASS: checkpoints matched, exact map/update, all within 12/255 (median 6.897, worst 9.381) |
| Live tour, devsave 24 (x-boss, 1920×1080 + 2560×1080, both looks) | PASS at f77f08a5: "warped match: room 62 played, room 212 shown 2x (half-time + results), field control back in room 0"; log scan 0 errors |
| Tour steps | Set Techs grid opened, cursor 0→1, left after 2 Cancels; Set Mark card on row 1 (ダット); Mark list cursor 0→1 with EN/AT against each opponent |
| Tour, first runs at e5092eb4 | timed out: the tour's Confirm loop (fixed in f77f08a5, see "The tour's own bug"). Their match halves gave the cost, facing and pass-ring numbers. |

## Cost

Devsave 24 on x-left, 20 s each.

| Window | Main-thread work | Render thread | GPU | Radar alone |
|---|---|---|---|---|
| Match, radar up, cards live (2,030 frames) | 9.64 ms mean / 24.49 p95 | 0.82 / 1.16 ms | 1.99 / 2.29 ms | 0.018 ms mean / 0.072 p95 |
| Outside, room 72 (3,593 frames) | 2.61 / 3.14 ms | 0.49 / 0.69 ms | 0.68 / 0.78 ms | 0 |

- Match main-thread work is the game at ×4 match speed. The radar's own share is the last column.
- The cards rebuild only when their text changes.
- The body indent is one style write when it changes.

## Owner checks (next build)

1. **Pass:** in a match (Luca), open Pass. A ring circles the swimmer the game's "Pass to" cursor is on, and moves
   with it.
2. **Techniques:** give Tidus Sphere Shot / Jecht Shot, then open the action menu. A Techniques card lists each with
   its HP cost; those his HP doesn't cover are greyed (the game leaves them out of its menu).
3. **Facing:** at kickoff the radar arrows face the way the swimmers do. A pass turns the passer's arrow within a
   fraction of a second.
4. **Set Techs:** the grid shows every technique in the game's columns. The focused one has the gold edge and follows
   keys, pad and mouse hover.
5. **Set Mark:** hovering a player shows his stats. On "Mark:", each opponent shows his EN and AT against your
   marker's (green ahead, red behind).
6. **Assign Positions:** as you place players, their blue names stay in the same column as the names still to pick,
   with no overlap and no jump left. Check every set-up menu with a cursor.

## Left in `.scratch/` (not in git)

- `blitz-ui-3/before/`, `after/`, `runs/`, `logs/` (≈190 MB): the pictures and logs this report cites.
- `blitz-ui-3/asm/`, `ebp/`, `ffx/`, `text/`, `api7/`, `tools/` (≈96 MB): research on the blitz work area and
  bltz0000/bltz0200 text, plus the API 7 drafts. Game-derived, so it stays here.
- `blitz-ui-3/*.sh`: the live, merge and check scripts.
- `xleft/` (17 MB) and `sweep/` (9 MB): fetched run logs and the sweep's results.
- The `unity-*.log.*` / `unity-EditMode.*.xml` files are `tools/unity.sh`'s own logs.
- Run folders on x-left and x-boss: removed (`clean --all`, 5.8 GB and 11 GB).
