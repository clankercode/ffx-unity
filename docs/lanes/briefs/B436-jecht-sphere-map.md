# B436 jecht-sphere-map: a mod that marks Jecht Spheres on the minimap and room map

Owner request, build 201, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16b/reports/2026-12-16_0344_genk06/` (Moonflow - South Wharf, map 235 `genk06`): "Add a
   plugin that adds Jecht spheres to the minimap. Extend the plugin API however is needed."

## What is known

- Lua mods: `StreamingAssets/mods/`, docs/modding.md (API 31 is B432's; take the next free number when landing and
  say so). The minimap and room map are FFXU's (`Runtime/Map/`, B12, B96, B371 fog, map-chests B58 draws chest marks
  from the game's treasure flags: the closest pattern).
- B400 completionist lists Jecht Spheres; it reads the collected flags (`0xc38-0xc91` range noted there). Share
  that read with B400 rather than doing it twice.
- Where each sphere is: the sphere's room and position come from the room's event scripts (the pickup worker), not
  a hand-written list. Census all 10 and say how each was found.

## Do

1. Grow the mod API for map markers: a mod adds/removes markers (room, position, icon, label, state) shown on the
   minimap and the room map, with isolation rules and a cap; documented.
2. The Jecht Spheres mod: marks every sphere not yet collected in the current room (and a region count), collected
   ones dimmed or hidden (setting); default off or on as the other helper mods are.
3. Tests that fail first for the API and the flag read.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|Lua|Map|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`; native tests if native changes.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/jecht-sphere-map`, developer saves only: a room with an
  uncollected sphere (minimap + room map, both looks) and one with it collected.

Runner: Opus medium (grows the API) or glm54 for the mod part.
