# B164 water-edges: where Remastered water ends, a 2D room's sides, the boat's travel map

Owner bug reports (2026-12-08, build 090/091, Remastered), read-only copies with the owner's picture, snapshot and
save under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/` (part of "Small items" in
`docs/lanes/BACKLOG.md` › "Owner bug reports 2026-12-08"):
- `2026-12-08_1856_swin02` and `_1856_swin02_2` (S.S. Winno deck): "water looks a bit weird out past a point"; "the
  water near top of screen is normal (classic) water. if i swap to classic look here, it all looks like that. but
  remastered has this like sphere around the boat with higher quality water".
- `2026-12-08_1730_ptkl18` (Kilika house, a 2D room, build 090): "this room needs sidebars or something to hide water
  bg". The picture shows a 21:9 window with a 3D water plane past the painting's left and right edges.
- `2026-12-08_1841_swin02` (S.S. Winno, a travel scene): "besaid and kilika port show up here, then luca i think.
  from memory this should be a world map or something, but we just see a boat and place names." The picture shows
  the boat from above on dark water, with "Kilika Port" and "Besaid" in FFXU's teal-edged label boxes.

## Do (fix the class, not each report)

1. **Remastered water has no visible edge.** R11 `water`, B127 `water-2` and B142 `water-3` (Balanced is the owner's
   pick) draw the better water only within a radius or mesh around the camera or boat. Past it the game's own water
   shows, so the two meet in a visible circle. Find the limit (a distance fade, the reflection or depth range, a
   mesh or LOD cut, a fog setting) and make Remastered water reach the horizon or blend into the far water with no
   visible line, at a cost near today's. Check open-sea rooms (swin, the Liki deck, Luca harbour, Besaid beach)
   and say which you checked.
2. **2D rooms never show 3D scenery past the painting.** B51 `room-aspect` fills a wide window's sides with the
   painting's edge columns, stretched, blurred and darkened. At ptkl18 a 3D water plane (R11 water, or the game's sea
   mesh) draws over that fill. Find why the fill loses there: draw order, the water drawn outside the painting's
   rect, or a 3D layer the fill doesn't cover. Fix it for every 2D room with 3D water or scenery past the painting:
   characters may still walk over the fill, but scenery may not. Census: the 2D rooms with 3D layers wider than
   the painting at 21:9. Picture three of them.
3. **The boat's travel scene shows what the game shows.** At swin02 the game shows the Winno's route between Besaid,
   Kilika and Luca. First find out what the game itself draws there: a world map in its 2D/menu layer, a camera over
   a map model, or place-name windows over the sea. Then make FFXU draw that, in both looks. If FFXU draws the game's
   place names in its own label boxes where the game draws a map or its own windows, fix the drawing. If the game
   really shows the boat and names, say so in the report and only fix how the names look (the game's own window
   style, not FFXU's teal boxes).

## Saves

Copy the owner's saves you need into your run folder for `--loadpack=`. The originals are read-only: never write or
commit them, and delete your copies when done. swin02 water: `2026-12-08_1856_swin02_2/last-save/ffx_124`. swin02
travel: `.../1841_swin02/last-save/ffx_114`. ptkl18: `.../1730_ptkl18/last-save/ffx_001` (also `quick-save`). Use
developer saves for the rest.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|RoomAspect|Viewport|MapLayers"` plus
  your new tests: water edge blend math, the fill-vs-scenery order rule, the travel-scene drawing.
- Live (x-left for pictures and GPU cost): before/after pictures under `.scratch/water-edges/` (never in git) at
  16:9 and 21:9, both looks. Water cost (GPU and main-thread work, mean and p95) before/after in one sea room.
  `tools/xleft.sh sweep 7 15 27` exact.

## When done

`.scratch/water-edges/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix, or "the
game does this too". Also the census, pictures, cost, files changed, tests run, and the owner-check text.
