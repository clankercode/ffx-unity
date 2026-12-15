# B420 save-party-all: save details list the whole party, not only three

Owner report, build 198, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-15f/reports/2026-12-15_2309_mtgz06/` (Gagazet - Mountain Cave, map 272 `mtgz06`):
   "Some of my saves that have the whole party, they only show 3 people still on the RHS. Happens on many
   maps/rooms. IDK why, seems inconsistent."

## What is known

- The screenshot: Save game · Classic book, save 638 (Gagazet, play time 102 h) selected; the details table on the
  right lists only Auron, Rikku, Wakka, though the party has all seven by then.
- `Runtime/Saves/SaveLibrary.cs` `ReadParty` reads 7 ids from save offset 5 (the game's header party list) and stops
  at ids ≥ 18; the table is built in `Runtime/UI/AnywhereLoadView.cs` (`PopulatePartyTable`). The header list is
  likely the front line only, padded with 0xff, in some saves (the game's save menu shows only the front line), and
  the whole list in others: hence "inconsistent".
- The full party is in the save body: join bits (`ply_save +0x2c` bit 0, `PLY_SAVE`), front line `IN_PARTY` and
  reserve `OUT_PARTY` (`upstream/ffx-rust/crates/ffx-battle/src/save.rs`; B416 save-editor-1 maps the same bytes).

## Do

1. Find what the header bytes at 5..11 really hold (check several developer saves at different story points) and
   read the whole party from the save body instead: every character who has joined, front line first, then the
   reserve, then any others; aeons not listed.
2. Show the front line and the reserve apart (a thin divider or a muted reserve style) if it reads well; keep the
   table's columns (S.Lv, HP, MP) and its size limits (it must fit 7 rows at 16:9 85% and 150%).
3. Same table everywhere it's used (Anywhere and Classic tabs, load and save).
4. Tests that fail first: `ReadParty` on a save with a 3-member header and 7 joined characters lists 7; on an early
   save lists only those who joined.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SaveLibrary|AnywhereLoad|Saves|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-party-all`, developer saves only: pictures of the details
  table for an early save, a mid-game save and a late save with all seven, at 16:9 85% and 150%.
