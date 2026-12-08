# B163 small-fixes: minigame speed, shop yes/no, a white movie, a teal glitch

Owner bug reports (2026-12-08, build 091, Remastered unless noted), read-only copies with the owner's picture,
snapshot and save under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/` (part of "Small items" in
`docs/lanes/BACKLOG.md` › "Owner bug reports 2026-12-08"):
- `2026-12-08_1853_swin02` (S.S. Winno, the Jecht Shot): "during the jecht shot challenge (possibly other moments in
  the game too), if the game speed is set to >1x, we should reset it to 1x for the duration of that minigame."
- `2026-12-08_1933_lchb01` (Luca dock, a shop): "when selling or buying stuff, sometimes 'no' and 'yes' buttons are
  shown side by side, but originally they were up/down, so you need to press up/down to change which is selected. we
  should arrange the confirmation box so that we have 'no' and 'yes' on RHS and stacked."
- `2026-12-08_1900_luca08` (Luca cafe): "There should be a video playing here but it's just white".
- `2026-12-08_1911_lchb13` (stadium locker room): "some kind of graphical glitch. my save 133 was just made at this
  point". The picture shows the right part of the screen tinted teal like the underwater look, cut off on a diagonal
  line, with light shafts, in a dry room.

## Do (fix the class, not each report)

1. **Game speed is 1× while a timed minigame runs.** Find how the game marks a timed minigame (the Jecht Shot's
   button prompt and timer; also blitzball, the lightning dodging, chocobo races, the Remiem race, the butterfly hunt,
   the cactuar search: whatever state or flag the game itself uses). While one runs, FFXU's game speed (`UserSettings`
   `Speeds`, the speed keys, B27/B43 always-1× parts) drops to ×1 with a toast. After it, the player's own speed comes
   back. Don't write the player's speed setting. Name the cases you checked live and those you only read.
2. **The shop's yes/no is laid out like the game's.** B102 `ShopView` (`DialogIsYesNo`, around line 539) puts "No"
   and "Yes" side by side. The game stacks them, and the cursor moves up/down. Put them stacked on the right, in the
   game's order and with its default selection. Up/down, the mouse and the pad must match the game's cursor. Check
   every place FFXU draws a game yes/no the same way (shop buy, sell and equip; other `MessageView` choice windows),
   so it isn't fixed in one dialog only.
3. **The luca08 movie plays.** The cafe shows a screen movie (a room movie drawn on a surface or full screen, not a
   cutscene FMV?) and FFXU draws white. Find what the game plays there and how (`MovieView`, B6/B18/B119, the room's
   2D layers or a movie texture). Make it play in both looks. Then list the other rooms that use the same kind of movie
   (a census over the room data) and check two of them.
4. **No underwater tint in a dry room.** At lchb13 (owner save 133) a teal underwater-style tint and light shafts
   cover part of the screen, cut off on a diagonal. Find which pass draws it (R8/B93 `Look/Underwater/*`
   `UnderwaterSense`/`UnderwaterProbe`, the R11/B127/B142 water passes, a caustic or fog volume, a sky or light-shaft
   pass) and why it switches on here. Fix the cause for every room it can hit, and say how you checked the others
   (e.g. a census of rooms where the pass turns on and not under water).

## Saves

Copy the owner's saves you need into your run folder for `--loadpack=`. The originals are read-only: never write or
commit them, and delete your copies when done. swin02 Jecht Shot: `2026-12-08_1853_swin02/last-save/ffx_124`.
lchb01: `.../1933_lchb01/last-save/ffx_158`. luca08: `.../1900_luca08/last-save/ffx_127`. lchb13:
`.../1911_lchb13/last-save/ffx_133`. Use developer saves for the rest.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shop|MessageView|GameSpeed|UserSettings|MovieView|Underwater"`
  plus your new tests: the minigame-speed rule, the yes/no layout and cursor mapping, the underwater gate.
- Live (x-boss hidden, x-left for pictures): before/after pictures per case under `.scratch/small-fixes/` (never
  in git), both looks where it matters. The Jecht Shot at ×2: the speed drops to ×1 and comes back afterwards.
  `tools/xleft.sh sweep 7 15 27` exact.

## When done

`.scratch/small-fixes/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix, or "the
game does this too". Also the pictures, cost (where a pass changed), files changed, tests run, and the owner-check text.
