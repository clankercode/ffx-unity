ready 93d6432e9

## Classifier and census
`Look/Flora/SceneClassifier.cs` sorts each 3D-room material into one of 21 kinds (sky, water, ground types, wall,
trunk, mound, canopy, crystal cards, undergrowth, prop...). It uses only the room's own facts: texture mean and
pattern, normals, height above the walk mesh, card shape and stacked segments.
`IsBank` (40+ welded metre-scale pieces) makes root banks mounds. `tools/scene-census.py` mirrors the rules over
224 rooms and 14,088 materials (`docs/scene-census.md`).

## Set
`FloraMacalania.cs` and `FloraCrystal.shader` add:
- crystal-leaf rosettes, sprays, luminous flowers, edge shards and motes;
- vines in the region's crystal tint.

Colours come from the room's texture means and light from the ground's baked colour. Sway follows the room's wind.
The set thins near the path and the camera. Story signal: none (geometry only).

## Rooms
- Every outdoor Macalania room with a walk mesh; indoor rooms get none.
- Judged: mcfr00 (game and owner camera), 03, 04, 12, 13.
- Kilika klyt01 control: unchanged (same plant counts, 0 crystal pieces).

## Cost (x-left, exclusive, before ae4ecee6a `+detail` → after `+crystal`)
| Room | GPU | Main-thread work | Render thread |
|---|---|---|---|
| mcfr00 (densest) | 2.451 → 2.568 ms | 2.14 → 2.20 ms | 0.96 → 0.97 ms |
| mcfr03 | 2.364 → 2.447 ms | 2.01 → 2.02 ms | 1.04 → 1.08 ms |

The set's own cost in the same run is +0.136 / +0.112 ms GPU, under the +1.0 ms target. The worker takes 58-155 ms
per room, off the main thread.

## Pictures
http://x-boss:10435/ffxu/macalania-flora/index.html shows rounds 1-3 as Classic / before / after; it is in
galleries.html. Raw shots are in `.scratch/macalania-flora/runs/r3-*`, composites in `view/`.

## Owner check
Walk mcfr00 and the spring (mcfr03, 12, 13) in Remastered and press F7 to compare.
- 0.5-2% of pixels change, away from the path.
- The green vines are now crystal strands.

Still reads as added if you look for it, because the pieces are dark, flat and untextured:
- mcfr03: star rosettes on the far bank;
- mcfr04: thin blades behind the save sphere.

It may now be too quiet for "dense, alive".

## Follow-ups
1. Texture the pieces from the room's own textures (per-item UV, as FloraCover does).
2. Then add more presence at the sides and in the distance.
3. Next regions: Baaj, then the Moonflow (their banks are already mounds).
