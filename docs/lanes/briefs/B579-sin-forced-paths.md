# B579 sin-forced-paths: mark the one-way waterfall drops on Sin's room maps

From the 2026-12-20 report audit (`.scratch/report-audit-2026-12-20/AUDIT.md`): the item B371 map-fog left out.
Owner report, build 179, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-14-h/reports/2026-12-14_2150_sins02/` (Sin, `sins02`): "...it'd be nice if we could mark the
   waterfall parts that force a direction on the map (once discovered) too. for example, one is near where i am now,
   i can't walk to the chest the short way."

## What is known

- B371 map-fog (fog of war in Sin and the Omega Ruins), B397 fog-reveal, B501 map-fog-walls, B539; B12 map, B58
  map-chests (chests from the game's treasure flags). `docs/lanes/briefs/B371-map-fog.md` lists "Forced-direction
  waterfall marks (separate item)" under Not this lane.
- The one-way drops are walk-mesh edges you can go down but not up (or event triggers that move the player one way).

## Do

1. Find the one-way crossings from the game's own data (walk-mesh edge flags/heights or the room's event triggers),
   not by hand: every room, not only Sin's. Census which rooms have them.
2. Draw them on the room map (minimap and full map) as a small arrow showing the allowed direction, revealed with the
   fog like everything else. Match the map's style.
3. Tests that fail first: the data reader finds the known sins02 drop near the chest; a room without one gets none.

## Checks

`tools/unity.sh check`; filtered EditMode (`Map|Minimap|Fog`) with `tools/check-test-filter.py`; native tests if the
reader is native; live map pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-forced-paths`, developer saves only
(Sin rooms by `--warp`/room-warp if no devsave).

## Decision 2026-12-20 (lead, after the lane's blocked report 19858c595)

The walk mesh has no one-way data; event line triggers force the move (sins02 lines 17-20; the owner's bank is
climb-only). Option 1, no guessing: build a reader of each event line's trigger entries (native, next to the Atel
readers: B68 atel-view, C2 atel-vm, `docs/` Atel notes) that finds the player move or stop and exports the allowed
direction per line, with the census of all 140 lines in 57 events (which ones force, which are story or exit). Tests
that fail first: sins02 lines 17-20 give the directions seen live; a story trigger gives none. Then draw the arrows
(item 2 above). If the reader can't decide a line, the line gets no arrow and goes in the REPORT.
