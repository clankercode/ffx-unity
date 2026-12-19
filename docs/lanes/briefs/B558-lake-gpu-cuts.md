# B558 lake-gpu-cuts: bring the Macalania lake's GPU cost down, and fix the flora map shaders' shared gaps

This is a follow-up to B548 macalania-lake (landed 3f2a004ba, owner check 504). The lake look the owner picked (L3, "deep ice +
wind", with better snow) costs **+2.16 ms GPU at maca00 and +2.49 ms at maca02** (x-left exclusive, 1861×1024). The old
crystal look cost +0.24-0.31 ms. Bring the cost down without changing the look the owner chose.

## Read first

- `docs/lanes/briefs/B548-macalania-lake.md` (the look and the owner rule: visual only).
- `.scratch/landed/macalania-lake/REPORT.md` (cost table and split: fixed ≈0.55, ice ≈1.09, wind ≈0.37,
  snow ≈0.14 ms at maca00), `LEFTOVERS.md` ("GPU cost") and `REVIEW.md` (findings 2-4).
- Code: `Runtime/Look/Flora/FloraLake.cs`, `FloraLakeSurface.hlsl`, `Resources/FloraLakeMap.shader`; and the
  same family `FloraMossMap.shader`, `FloraPathMap.shader` + `FloraPathSurface.hlsl`, and the foliage map shader.

## Do

1. **Measure first.** Re-take the B548 cost run (maca00, maca02, plus one more `maca*` room) on x-left with
   `--exclusive` (≤300 s per run): lake on vs off, GPU mean/p95/p99 and main-thread work. Your numbers are the
   baseline. If you can, find out where the time goes (per-block toggles, as B548 did, or a GPU capture).
2. **Cuts, in the review's order.** For each one, take a cost run and before/after pictures at the game cameras:
   - (a) a **local keyword** (or separate variant), so only the deep-ice copies compile the deep-ice/crack block.
     The other copies should stop paying its register pressure. This is likely most of the ~0.55 ms fixed share.
   - (b) **skip the long network's `LakeCurtain` beyond depth 700**, where its factor is already 0. The picture
     must be identical.
   - (c) **fewer `LakeWarp` octaves far away**. This moves cracks slightly, so show before/after.
   - (d) if (a)-(c) are not enough: **bake the warp/crack field into a per-room texture** (one sample instead of
     ~100 hashes). Do it once at room load, off the main thread or on the GPU, with no load-time hitch over
     ~5 ms. Also split ice and snow into separate variants by material.
   Stop when the lake is under about **+1.0 ms GPU** in both rooms, or when the next cut would change the look.
   Cost budgets are guides: no long cost-cutting rounds.
3. **Warm ground (review finding 4).** The ground kinds have no colour gate. Warm materials (maca00 m37, maca04 m22)
   get lake copies the cool mask leaves alone, but they still pay the fixed cost. Skip the lake on materials whose
   texels the mask never touches (decide this at room load from the texture, not from hand-picked ids). Census:
   which materials keep or lose the lake per room.
4. **Fix the shared class (review finding 3), for all four flora map shaders (Lake, Moss, Path, Foliage map):**
   - Give the forward pass the ClassicMap `Stencil` block that clears bit 128, as B185 did for ClassicMap.
   - Move `_FloraLakeMat`, `_PathReliefScale` and any other loose per-material properties into
     `UnityPerMaterial`, so SRP batching works. Show the batch count before and after in one room per family.
5. **Variant count (LEFTOVERS):** `FloraLakeMap` compiles 1024 forward variants. If a shared, trimmed keyword set for
   the flora map shaders is safe, use it; it shortens builds. Report the variant counts before and after.

## Checks

- Pictures: the look must match B548's picked look. Diff your frames against B548 at maca00 and maca02, both at the
  game cameras; most of the frame should be within 1/255. Write down every cut that moves anything and say why. The
  Classic look must stay unchanged.
- `tools/unity.sh check`. Run filtered EditMode (`Flora|Foliage|Macalania|Lake|Moss|Path` plus
  `AllocationWindowsRuleTests|UiOrderTests`) and check the filter with `tools/check-test-filter.py`.
- Sweep `7 15 27`. Moss and path rooms: run one Kilika room (moss) and one path room before and after the stencil
  and batching fix, and diff the pictures.
- Live runs use `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lake-gpu-cuts`, developer saves only, pictures and cost on
  x-left.

## Owner rule

Visual only (owner, 12-18): don't change colliders, the walk mesh, camera collision, the map or game state.

## When done

Write `.scratch/lake-gpu-cuts/REPORT.md`. Its first line is `ready <sha>` or `blocked <sha>`. Then give:
- a cost table before and after for each cut (GPU mean/p95/p99, main);
- picture diffs;
- the census;
- batch and variant counts;
- what you left and why.
