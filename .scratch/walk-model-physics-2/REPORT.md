ready 9e883e0c0

# B534 walk-model-physics-2 (round 3)

## Cause and fix
The walker (c001 drawn as c102) runs every cloth sub on the C# Fallback cloth, using c001's strand parameters,
which held the HD sleeves out as wings:
- 5b5e5e36d: skin retention 1.00 held the bind pose; cross-character surfaces cap it at 0 (`ClothFallback.Foreign`).
- ea810620d: edge compression 0.76 propped each sleeve out about 45°; capped at 0 for cross-character surfaces.
  Fail-first test `AForeignSleeveHangsWithinTwentyDegreesOfVertical`: standing/walking 83.7°/46.7° → 0.0°/0.4°.
- 678c8d7f8: a final Collide ends each substep, so the skirt stays outside the legs (depth 0.08-0.44 → 0.00).
- 925943956, 631046fc6, 9e883e0c0: live diagnostics, including each surface's `hang` (degrees from vertical) and
  whole-walk stats (`cloth hang deg (walk)`, running surfaces only).
- Hair and tail unchanged (hair self-test PASS, strand resets 0).

## Sleeve angle live (every ×1 walk frame)
Side / behind (runs 114029-2638037/8): sleeve 10 mean 20.9° / 20.4°, p95 55° / 53°; sleeve 11 mean 15.2° / 14.2°,
p95 50° / 48°. This misses mean ≤20° / p95 ≤30°. The skirt panels' p95 is 40-93° too, so the p95 is the walk's
swing. For judging by eye: `side-sleeve-closeup.jpg` (round 2 / round 3 / real Yuna).

## Sheets (×1, frames 66-429), `.scratch/walk-model-physics-2/sheets/`
`side-` and `behind-before-after-real.jpg`, `side-skirt-closeup.jpg`, `side-` and `behind-fix2-fix3-real.jpg`,
`side-sleeve-closeup.jpg`. Sleeves hang along the arms with no flap at 330/429; the skirt stays outside the legs.
Real Yuna leads only in bvyt09, where the walker can't be shown, so the walker runs in mcfr02 (same camera and
speeds).

## Tests
- `Cloth|HairStrand`: 192/200, 0 failed, 8 skipped; check-test-filter ok.
- Full EditMode: 6412/6461, 0 failed, 49 skipped.
- Both runs leave FFXU_HD_CENSUS_DIR unset, so real-model census tests skip. The hd-sleeves cache is incomplete:
  no x2 models, and rig maps format 2 where the build reads 3.
- Pre-existing: with that folder set, `NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync` (c008 worker 0 ms)
  and `NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses` fail on base 6294420ed's Assets too
  (logs/bisect-base.txt, bisect-branch.txt).
- Cost on x-left (exclusive, vsync off, run 112645-2192159), mainWork mean / p99: walker 4.13 / 6.85 ms, none
  2.86 / 5.85; GPU 3.93 vs 3.15; gap 4.4-5.9. Round 2: 4.08 / 6.73-6.96, so flat.
- Sweep `7 15 27`: 3/3 PASS, exact.

## Follow-ups
1. c121 dress walk depth 0.959, unchecked.
2. Rig maps for the x2 models; a complete census folder; the two garment tests above.
3. `unity.sh build` re-saves QualitySettings with vsync on (caps cost runs at 60 Hz).
