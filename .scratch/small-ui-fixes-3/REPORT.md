# B435 small-ui-fixes-3: report

Branch `lane/small-ui-fixes-3` on 1b1e466d3 (owner reports of 2026-12-16).

## Commits

- e4416312c Mods pages: Back · Resume bar (1)
- fa3233437 Theater: "X / B cancels", no Skip FMV (2-3)
- 0fbaad194 gear cards: two ability rows (4)
- 5538d48be Magus Sisters: three pictures (6)
- ffefed32c route-map names follow the art (5)
- this report's commit

## The items

1. **Mods pages.** The list, a mod's actions, the filter's results and Logs end in a Back · Resume
   bar for pointer, keys and pad, mouse button 4 included (tested).
2-3. **Theater.** Skip FMV is hidden; "X / B cancels" shows for 8 s and while the mouse moves,
   because a working button would send a blind cancel tap that can answer a film's own question
   (B347).
4. **Gear cards.** A wrapping row's 36 px minimum height overflowed the 132 px card. Now two fixed
   rows of two cells, every weapon and armour card, 80-150 %, both looks.
5. **Shoopuf map.** The art is the UI prerender overlay (`MapLayers.LayerToNdc`), the names B250's
   1.44× narrower `TOWideWindowX` box; over overlays without a sidebar a name's x now follows the
   art. 2D rooms and the NavMap are unchanged.
6. **Magus Sisters.** The card drew one model; now three pictures (entries 15..17).

## Checks

`tools/unity.sh check` and the player build: ok. Filtered EditMode: 477 run, 472 passed, 0 failed,
5 Inconclusive (settings guard: a live player on the real data folder, not mine); rerun 51/51.

## Live

Hidden x-boss, 1920×1080, developer saves 82 and 109; seven runs, all PASS. Stills:
`.scratch/small-ui-fixes-3/stills/` log lines in `STILLS.md`. I cannot read pictures;
look at:

- Item 1: `mods-rem/01-mods-table.png`, `mods-classic/01-mods-table.png`: the bar is the last row.
- Item 4: `equip-85/`, `equip-100/`, `equip-150/`: `03-weapon-hover-compare-remastered.png`,
  `05-armour-remastered.png` (04, 06: Classic): two ability rows, nothing cut.
- Item 6: `aeon-109/aeon-08-key-MagusSisters.png`: three faces expected.

Items 2-3 and 5 have no live picture: no developer save reaches the Theater or the Shoopuf ride,
and a room jump to map 291 timed out at 150 s.

## Follow-ups

- The NavMap's HELP text may be 1.44× off its bar too (left: B380's check passed).
- A name's y over an overlay is unchanged (`y·hs`).

## Lua

All six are fixes to the game's own C# views, not mod UI: no Lua, no new API.

## `.scratch`

`logs/`, `tools/` and `stills/` (job logs, the job runner, the lead's pictures), `STILLS.md`.
