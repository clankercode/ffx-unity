# B380 airship-navmap: the airship destination screen at widescreen and at game speed

Three owner reports, all in `hiku21` (Airship · Bridge, the NavMap; event `hi/hiku2100`). Read only their text and
screenshots; never load or copy a report's saves:

1. `.scratch/owner-2026-12-15/reports/2026-12-15_0017_hiku21/` (build 18x, speed 2×): "airship screen needs UI
   altered for widescreen".
2. `.scratch/owner-2026-12-15/reports/2026-12-15_0147_hiku21/` (speed 3×): "the speed of the terrain on airship
   select destination page should be independent of game speed."
3. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1743_hiku21/` (speed 3×): "after selecting a destination cid says
   'yee haw, here we go' but then it still waits like a few seconds before loading the actual map."

## What is known

- The NavMap is the game's own 2D screen drawn by FFXU's 2D room layers (`Runtime/MapLayers.cs`, the 2D layer
  shaders, the "UI prerender overlay"; `docs/rooms-3d-census.md` lists `hiku21` as an overlay room with 48 layers).
  The list rows are map-part image frames (parts 11..25) set by the event script (`MapPartSetFrame`); see B291
  (`.scratch/landed/capture-helper/REPORT.md`, "Airship counter") and B329
  (`.scratch/landed/airship-list-language/`) for how the room and its pictures are built.
- Widescreen: other 2D rooms already fill or extend at wide aspects (B51 room-aspect, B120 clear-gaps). Look at what
  the screenshot shows at the owner's aspect (side bars, a stretched or cut panel, controls off the 4:3 frame) and
  what FFXU's 2D-room rule does for this room.
- Terrain speed: the spinning terrain/globe is driven by the game's update (so it runs ×2/×3 with game speed). FFXU
  already keeps some things at 1× while the game runs faster (B43 always-1x, B170/B177 minigames-1x, B24 audio
  buses, B331 light-flicker-1x): find which of those mechanisms fits a room's animated part, or the worker/script
  that turns it.
- The wait after Cid's line: at ×3 the voice line may end long before the game's own timer (or the line is played at
  1× while the script waits in game time, or the other way round). Find what the script waits on between the line and
  the map change, and what FFXU's speed does to each side (B24 audio buses stretch voice; B344 cutscene-skip-fast).

## Do

1. For each report: find the cause, with the evidence (script, worker, layer, timer).
2. Widescreen: the NavMap fits the window at 16:9 and 21:9 the way the game means it (no stretched words, controls
   inside the window, nothing important under bars). Keep 4:3 / 16:9 as the game draws it.
3. Terrain: the terrain turns at its ×1 speed whatever the game speed, with nothing else in the room changed.
4. The wait: no long dead wait after Cid's line at ×2/×3 (and none added at ×1). If the wait is the game's own at ×1,
   say so and match ×1 in real time.
5. Fix the class: say which other 2D rooms or screens share each cause (census), and fix those that share the same
   code path.
6. Tests that fail first for each rule.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MapLayers|Room|Airship|GameSpeed|Speed|Cutscene"` (narrow it
  to what you touch; native tests if you touch native).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap`, developer saves only (make one with the dev
  tools if none reaches the NavMap; say how): the NavMap at 16:9 and 21:9 in both looks, the terrain at ×1 and ×3
  (log its turn rate per real second), and the time from Cid's line to the new map at ×1 and ×3.
- Look at your pictures yourself; say what each shows.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- The destination list's language (B329) and the Airship Helper mod.
