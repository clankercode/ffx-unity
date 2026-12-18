ready d47fc08e9

# B550 macalania-hero-meshes

Two hero pieces from Blender 5 generators (`tools/blender/macalania/`), our own shapes with no game data, shipped as
text meshes in `Resources/Heroes/`. Remastered only, visual only: no collider, walk mesh, camera or game state.

| piece | room | triangles | vertices | skin |
|---|---|---|---|---|
| `lip-icicles`: icicle fringe under the rock lip | maca05 | 13,840 | 7,399 | room ice (53 icicles, 30 fed by flutes) |
| `wall-seep`: frozen seep, plain sheet (option B) | maca03 | 6,326 | 3,356 | room wall rock |

**Lead's R2 fix (square curtain ends).** Each end now breaks over at least 3.5 scene units however short the curtain:
the crest thins raggedly and the glaze runs down the brow in uneven fingers with bare rock between. 1:1 crops
before and after: `crops/r4-r5-left-x2.png` (the left patch's slab edge is now a hanging tongue) and
`crops/r4-r5-right-x2.png`.

**Gallery** (http://x-boss:10435/ffxu/macalania-hero-meshes/index.html, server :10488 up): Classic and B548 are
references in both viewers. Changed: maca05 R2 game and near (retaken after the end fix, in place); maca03 seep A/B
(retaken earlier under the round-2 shader). Round 1 unchanged.

**Gates on d47fc08e9.** `unity.sh check` ok; filtered EditMode (`FloraHeroes|FloraLake|FloraMacalania|...`) 166/166;
linux64 build ok; the shipped player draws both pieces as the hero-dir shots do.

**Cost on x-left** (`--foliage-cost`, exclusive, 1861×1024; `+heroes` against `+lake`):

| room | main-thread work mean / p95 | GPU mean / p95 | delta main / GPU |
|---|---|---|---|
| maca03 | 2.083 / 3.611 ms | 3.122 / 3.270 ms | −0.031 / +0.012 ms |
| maca05 | 1.978 / 3.323 ms | 2.787 / 3.281 ms | −0.003 / +0.015 ms |

Within run noise. Render thread 0.915 / 0.846 ms.

**Sweep 7 15 27 (x-left):** 3/3 PASS, 3 exact map/update matches; mean RGB difference 9.22 / 6.89 / 6.68, all
within 12/255.

**Classic unchanged:** the pieces are gated by the look; r4 and r5 Classic shots differ only where Tidus and the
vehicle moved, plus snowflakes.

**Review:** muse-ember pre-check "land with follow-ups"; c4f9e44d1 fixed Should 1-4 and nits 5-6, with tests for the
negative index and the 65,535-vertex limit.

**Follow-ups:** the rest of nit 7 (no tests for the `ApplyData`/`QueueDraws` lifetime, frustum culling, Classic
gating); no third piece (maca05 falls spray held back, per the lead).
