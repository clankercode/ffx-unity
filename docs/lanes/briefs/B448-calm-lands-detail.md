# B448 calm-lands-detail: sparse Remastered grass and small details across the Calm Lands

Owner request, build 204, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0833_nagi00/` (Calm Lands - South, map `nagi00`, on a chocobo): "The calm lands could use some
   nice sparse remastered grass, maybe some other details around the place."

## What is known

- Remastered foliage and grass: R6 foliage (GPU grass within 8 m of the walk mesh), R9 flora, B126 indoor-tufts,
  B141 foliage-distance, B401 calm-lands-grass-shadows (grass shadows here). The screenshot shows bare painted ground.
- B404 macalania-flora (queued) adds per-region flora sets; use the same region table.

## Do

1. Find why the Calm Lands get no grass (region rule, room list, walk-mesh distance from a chocobo, density 0) and
   give them sparse, low grass that fits the painted ground, with a wider reach for the large open rooms.
2. Optional small details (stones, tufts) from the same generator, only where they don't cover paths or markers.
3. Tests that fail first for the region rule. Cost: GPU and main thread before and after at nagi00 and nagi01.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|Grass|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/calm-lands-detail`, developer saves only; sweep `7 15 27`.
