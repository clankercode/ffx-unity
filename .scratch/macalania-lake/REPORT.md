ready c9797a404

# B548 macalania-lake: deep ice, wind and snow on Lake Macalania

Gallery: http://x-boss:10435/ffxu/macalania-lake/index.html (new/subtle/strong/current at 1920×1080, Classic +
L3 mockup as reference, 60 fps wind clip `wind-r9.mp4`).

## Built (shaders only, visual only)

- **Lake rooms by class** (Macalania set, ≥800 level-ice triangles, no crystal trees) → maca00, maca02-05.
  Ice/snow materials get `FFXU/Flora/LakeMap` copies chosen by scene kind, blend and texture colour, never ids.
- **Deep ice:** warped world-space fracture network (long cracks, small plates), each crack a thin line over a
  refracted curtain, plus frost fronds and sheen. Cracks only near walk-floor height (full to 0.5 m, none from 2 m)
  and on level ice (28° near, 10° from 30 m); diagnostic `--flora-lake=place`.
- **Wind:** gusting low snow streams + far haze, drawn on the surfaces (no overdraw).
- **Snow:** sparkle, cold lift in shade, grain detail normal, sastrugi; painted colours kept.
- **Region gate:** 0 crystal pieces in lake rooms; `--crystal-look=current` brings the old look back.

## Census (game camera, `census-r9-cracks.md`)

| room | ice | snow | cracks r7 → r9 | floor-height ice kept |
|---|---|---|---|---|
| maca00 | 68% | 12% | 37.3 → 27.8% | 97% (loss = raised banks) |
| maca02 | 55% | 19% | 53.7 → 52.0% | 98% |
| maca03 | 17% | 24% | 2.9 → 3.0% | 99% |
| maca04 | 46% | 2% | 44.8 → 44.6% | cutscene frame |
| maca05 | 19% | 21% | 0.1 → 0.1% | — |

No lake loses cracks; sloped shore ice keeps 59-98% (`sheets/shore-owner-r9.jpg`, 3x).

## Cost (x-left exclusive, 1861×1024, +lake vs off)

| room | GPU mean (p95/p99) | main-work mean (p95) |
|---|---|---|
| maca00 | 2.11 → 4.31 **+2.16** (4.34/4.36) | +0.43 (3.73) |
| maca02 | 2.06 → 4.59 **+2.49** (4.67/4.71) | +0.48 (4.03) |

The old crystal look costs +0.24-0.31 GPU, so **the lake is over "small"**. Split at maca00: fixed ≈0.55, ice ≈1.09,
wind ≈0.37, snow ≈0.14 ms. Main rises only from GPU-bound frames; render flat (0.83 → 0.87). Cuts in LEFTOVERS.

## Checks

check OK; EditMode filter 277/277 (again after the review fix and ffxu-dev merge); sweep 7 15 27 3/3 exact;
Classic diff 0.024/255; review-fix round matches r9 (maca00/02 ≤0.55/255); no collider, walk-mesh, camera or
game-state change.

## Review

Opus high (`REVIEW.md`): **land with follow-ups**. One fix: premultiplied sheets now take the lake on their
straight colour (59fa6ff82, + test). Cost cuts, stencil/SRP-batching (shared with Moss/Path/Foliage) and warm
lake copies are in LEFTOVERS.
