# B539 map-fog-angles: the room map's fog of war reads right from every angle, not only from the top

Owner report, build 243, Remastered, Omega Ruins (`omeg00`), room map (M) orbited. Read only its text, screenshot,
`map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1033_omeg00/`: "the fog of war implementation is like super
   fucked up. only looks okay from the top. It's like a 40% impl. very disappointing."
   The shot: the explored walk mesh is a lit grid; everything else is a dark slab with flat walls and stair-stepped
   edges, the room's geometry barely readable under it, the fog cut by large rectangular shapes.

## What is known

- B371 map-fog, B397 fog-reveal and B501 map-fog-walls (six rounds; the wall lookup fixed). The fog is a volume over
  the map's ground; B501's follow-ups name an omeg01 Classic sliver.
- The owner judges it from orbit angles. Today's fog reads as an opaque block with blocky edges rather than fog.

## Do

1. Design first (Opus, high aesthetic bar): what unexplored space should look like from any orbit angle (the room's
   shape still legible, soft volumetric edges that follow the geometry, no grid-cell staircase, no hard slabs). Write
   it in DESIGN.md with 2-3 mock stills before building, and send the lead the stills.
2. Build it for every room (fix the class); keep the reveal rule (B397) and cost (GPU ≤ +0.15 ms at 1080p).
3. A choice gallery only if there are real options; it must have the per-shot compare viewer (choice-gallery skill).

## Checks

- `tools/unity.sh check`; check-test-filter, then EditMode with `MapFog|MapRenderer|MapView|MapSelfTest|Minimap|AllocationWindowsRuleTests|UiOrderTests`.
- Live on x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-angles`: omeg00, sins02 and two other rooms, each from
  top, 45° and low orbit, before/after sheets; cost on x-left (exclusive).
