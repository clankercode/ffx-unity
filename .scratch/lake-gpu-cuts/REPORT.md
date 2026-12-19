ready 71c6659c5

# B558 lake-gpu-cuts: report

Lane `lane/lake-gpu-cuts`; code head 71c6659c5. `ffxu-dev` (5d9234993) is merged ("Already up to date"). This REPORT is
the last commit. Visual only: no colliders, walk mesh, camera collision, map or game state touched.

## Summary

- **Lake GPU cost: not under the +1.0 ms target.** The final cost is still +2.16 ms GPU at maca00 and +2.48 ms at
  maca02. Almost all of it is the deep-ice fracture trace on the dark lake ice (B548's look).
- **The cheap cuts save about 0.02-0.05 ms.** Cuts (b) and (c) are measurable but small. Cut (a), the keyword, saved
  nothing and was reverted. Cut (d), a bake, is the only cut big enough to reach the target, and it is left over (see
  "Left").
- **Warm-ground gate is done, with a census per room.** It keeps the game's material on warm ground the cool mask never
  touches: 1 material in maca00, 0 in maca02/03/04.
- **Shared class is done.** The four flora map shaders (Lake, Moss, Path, Foliage/Map) now keep ClassicMap's stencil
  (clear bit 128) and put `_FloraLakeMat` and `_PathReliefScale` inside ClassicSurface.hlsl's UnityPerMaterial. The
  lake's SetPass calls drop from 155 to 107 at maca00 and from 208 to 89 at maca02.
- **Keyword variant trim: no net change.** Per-stage keywords (`multi_compile_local_vertex/_fragment`) gave no
  reduction in Unity's variant space or compile time, and made the Vulkan blobs about 5× bigger, so they were reverted.
  The deep-ice keyword doubled LakeMap's variants (512 → 1024), so it was reverted too. Final counts equal B548's.

## Cost (x-left, exclusive, 1861×1024, `--foliage-cost=6`, devsave 54)

All lake numbers are the `+lake` phase minus the `+detail` phase before it: GPU mean (p95, p99), then main-thread
work. Render-thread change is ≤0.03 ms in every run. Draws/SetPass are for the `+lake` phase.

| Step | Room | GPU +lake (abs mean / p95 / p99) | main +lake | draws / SetPass |
|---|---|---|---|---|
| base (B548, 5d9234993) | maca00 | **+2.152** (4.297 / 4.319 / 4.329) | +0.445 | n/a |
| base | maca02 | **+2.468** (4.586 / 4.662 / 4.703) | +0.507 | n/a |
| (a) deep-ice local keyword | maca00 | +2.157 (4.314 / 4.338 / 4.347) | +0.418 | n/a |
| (a) | maca02 | +2.469 (4.583 / 4.664 / 4.702) | +0.560 | n/a |
| warm gate off (`--lake-warm-gate=off`, on (a)) | maca00 | +2.130 | +0.415 | n/a |
| warm gate off | maca02 | +2.413 | +0.483 | n/a |
| (b)+(c) cuts **off** (`--lake-cuts=off`) | maca00 | +2.183 (4.344 / 4.375 / 4.388) | +0.408 | 351 / 156 |
| (b)+(c) on | maca00 | **+2.133** (4.284 / 4.309 / 4.320) | +0.406 | 349 / 155 |
| (b)+(c) cuts off | maca02 | +2.491 (4.603 / 4.680 / 4.718) | +0.494 | 311 / 208 |
| (b)+(c) on | maca02 | **+2.442** (4.557 / 4.635 / 4.672) | +0.479 | 312 / 208 |
| + part 4 (stencil + UnityPerMaterial, build C) | maca00 | +2.171 (4.324 / 4.346 / 4.356) | +0.433 | 349 / **109** |
| + part 4 (build C) | maca02 | +2.438 (4.548 / 4.628 / 4.665) | +0.490 | 312 / **94** |
| **final (build D, 71c6659c5)** | maca00 | **+2.156** (4.312 / 4.334 / 4.344) | +0.472 | 349 / **107** |
| **final (build D)** | maca02 | **+2.483** (4.573 / 4.649 / 4.689) | +0.471 | 311 / **89** |

How to read it:

- **Run-to-run noise is about ±0.03 ms GPU.** The B548 base was measured twice at about +2.15 and +2.47 ms.
- **(b)+(c) is the only real saving: −0.05 ms in both rooms.** That is the A/B inside one build: cuts on vs
  `--lake-cuts=off`.
- **(a) saved 0.** The crack network already sits behind a dynamic `UNITY_BRANCH` on `_FloraLakeMat`, so the
  keyword only doubled the variants.
- **Part 4 cuts SetPass calls, not GPU time.** The GPU is bound by fragment cost here.

B548 base sub-modes at maca00 show where the cost is:

| Mode | GPU over +detail |
|---|---|
| fixed | +0.571 |
| ice | +1.683 |
| snow | +0.723 |
| wind | +0.932 |
| all | +2.152 |

maca03 base costs +0.843 ms. The ice trace is the cost.

Moss/path room (klyt00, 26 moss materials, 2 path materials), before vs after part 4:

| | GPU off (abs) | r6 | +moss (d GPU) | +detail SetPass |
|---|---|---|---|---|
| before (cut-bc build) | 2.508 | 2.651 | +0.025 | 194 |
| after (build C) | 2.504 | 2.628 | +0.038 | 194 |

Moss and path did not change: klyt00's moss SetPass is 189 both before and after.

## Picture diffs (game camera, 1861×1024, per pixel, max channel difference)

| Pair | Room | Classic within 1/255 / 4/255 | Remastered within 1/255 / 4/255 | over 16/255 |
|---|---|---|---|---|
| B548 base vs final | maca00 | 99.81% / 99.97% | **98.34% / 99.83%** | 0.020% |
| B548 base vs final | maca02 | 97.83% / 99.76% | **97.30% / 99.65%** | 0.045% |
| before part 4 vs final | klyt00 (moss/path) | 99.66% / 99.89% | **98.29% / 99.68%** | 0.055% |
| (b)+(c) cuts off vs on | maca00 / maca02 | n/a | 99.50% / 99.44% within 1 | n/a |

- **Most of each frame is within 1/255.** The Classic column moves about as much as the Remastered one. So the
  leftover differences are frame-to-frame motion: characters, effects, wind sway. They are not a look change.
  Example: base vs final at maca02 is 97.83% Classic vs 97.30% Remastered.
- **Classic is unchanged.** It never draws these shaders.
- **klyt00 part-4 check.** Foliage-only pixels that changed by more than 4/255 (and did not change in Classic) were
  3,034 of 1.9 M (0.16%). The mask shows grass and moss specks: wind sway, not the shaders.
- **Where the evidence is.** Heatmaps are in `runs/part4/heat-*`; the pictures are in `runs/{base,cut-bc,part4,final}/shots-*`.

## Warm-ground census (lake rooms)

| Room | lake mats | tris | deep-ice mats | warm mats that keep the game's material |
|---|---|---|---|---|
| maca00 | 37 | 37,487 | 23 | 1 (m68, Mound) |
| maca02 | 69 | 32,161 | 49 | 0 |
| maca03 | 65 | 33,230 | 26 | 0 |
| maca04 | 26 | 11,062 | 6 | 0 |

- **How the gate decides.** `FloraLake.MaskShare` runs the shader's cool mask over each material's texture × colour ×
  sampled vertex lights. It uses up to 8 lights, each also at 0.7× and 1.4×. A share below 0.2% means no lake copy.
- **Kept on purpose.** maca00 m37 and maca04 m22 (both Mound) keep their copies because a few texels do reach the
  mask, and dropping them would change the picture.
- **Where to see it.** The log line ends "N warm mat(s) keep the game's". `--lake-warm-gate=off` turns the gate off.
- **Cost.** The gate saves no GPU time; the warm materials are small. It is a correctness and class fix: no lake copy
  on ground the lake never tints.

## Batch counts (SetPass calls in the `+lake` / `+moss` phase)

| Room (family) | before | after |
|---|---|---|
| maca00 (Lake) | 155 | **107** |
| maca02 (Lake) | 208 | **89** |
| klyt00 (Moss/Path) | 189 | 189 |

- **Why it dropped.** Each flora map shader declared `_FloraLakeMat` and `_PathReliefScale` outside UnityPerMaterial,
  so the SRP Batcher refused every lake copy. Moving them inside ClassicSurface.hlsl's UnityPerMaterial gives every
  shader on that file one layout, and the Batcher can batch them again.
- **Why the stencil matters.** Each flora map shader's UniversalForward pass now has ClassicMap's
  `Stencil { Ref 0 WriteMask 128 Comp Always Pass Replace }`. Without it, a flora copy left bit 128 set from an
  earlier draw (the B185 class).
- **Tests.** Both rules are pinned by `FloraLakeTests.FloraMapShadersKeepClassicMapStencilAndBatching`.

## Keyword variants (per pass: forward vp, forward fp, ..., Unity "after scriptable stripping")

| Shader | B548 base | build B (per-stage) | build C (part 4 + per-stage + deep keyword) | **final (D)** |
|---|---|---|---|---|
| LakeMap forward | 512 | 1024* | 1024* | **512** |
| MossMap forward | 512 | 512 | 512 | 512 |
| PathMap forward | 512 | 512 | 512 | 512 |
| Foliage/Map forward | 512 | 512 | 512 | 512 |

\* Doubled by the deep-ice keyword (cut a).

| Vulkan blob (MB, compressed) | B548 base | build C (per-stage) | final (D) |
|---|---|---|---|
| MossMap | 0.88 | 4.28 | 0.88 |
| PathMap | 0.79 | 5.03 | 0.79 |
| Foliage/Map | 0.44 | 2.35 | 0.44 |
| LakeMap | n/a | 29.63 | 23.50 |

What happened to each attempt:

- **Per-stage keywords.** `multi_compile_local_vertex` / `_fragment` did not shrink Unity's per-pass "Full variant
  space" or its compile CPU, and the Vulkan blobs grew about 5×. They were reverted in bd7bee2c2.
- **The deep keyword.** It cost about +620 s compile CPU per API (LakeMap forward: 615 s glcore + 679 s vulkan) for
  0 ms GPU, so it was reverted in fd5ccbea1.
- **Final count.** Variants are the same as B548. That is no reduction, but nothing grew.

## Checks

- **`tools/unity.sh check`:** OK.
- **Filtered EditMode** (`Flora|Foliage|Macalania|Lake|Moss|Path|AllocationWindowsRuleTests|UiOrderTests`):
  284 total / 283 passed / 0 failed / 1 skipped, on committed tree 71c6659c5. `check-test-filter.py`: OK
  (FloraLakeTests, 19 tests).
- **Full EditMode** (ClassicSurface.hlsl is shared): 6840 total / 6790 passed / **0 failed** / 50 skipped. Result in
  `editmode-full.xml`.
- **Sweep `7 15 27`** (x-left, build D): 3/3 PASS, 3 exact map/update matches, all within 12/255.
- **Build D:** `tools/unity.sh build linux64` succeeded, 0 errors. Variant counts are above.

## What changed (commits on 5d9234993)

| Commit | What |
|---|---|
| 1565ee83e | (a) deep-ice keyword. **Reverted by fd5ccbea1**: twice the variants, no GPU gain. |
| 7bcb436c9 | Warm-ground gate (`FloraLake.MaskShare`, `--lake-warm-gate=off`, census in the log line). |
| 951a468f6 | Cost lines show `draws N, setpass N`, so batching is measurable. |
| 820648e51 | (b) long veil skipped beyond depth 700, where its fade is already 0; (c) fine LakeWarp octaves fade by pixel footprint; `--lake-cuts=off`. |
| b96316895 | Part 4: ClassicMap stencil and one UnityPerMaterial for the four flora map shaders, with a class test. |
| 43fca5696 | Per-stage keywords. **Reverted by bd7bee2c2** (the class test was kept and renamed). |
| 71c6659c5 | Foliage README "Cost (lane B558)" paragraph and docs/dev-tools.md flags and columns. |

## Left, and why

1. **Lake GPU is still +2.16 / +2.48 ms, against a ~+1.0 ms goal.** The fracture trace on deep ice (sub-mode "ice",
   +1.68 ms alone at maca00) is the cost. The only cut that would reach the target is (d): bake the deep-ice crack
   field into a texture per room, or a shared tiling texture, and sample it. The brief allowed that only if needed and
   said no long rounds. It needs a bake pass, storage, and a careful look match, which is a new lane, not a quick cut.
   Suggest a follow-up "lake-ice-bake" brief that starts from `runs/base/cost-maca00-{fixed,ice,snow,wind}` (which
   mode costs what) and checks against B548 at maca00 and maca02.
2. **No keyword-variant reduction.** Unity 6.3 does not shrink the variant space for per-stage local keywords on these
   passes, and the blobs grow. A real trim would mean dropping one of the eight FFX keywords from the map shaders,
   such as FFX_UV1 where no material in the map uses it. That needs a census of which keyword combinations the maps
   actually use. It is a follow-up.
3. **Part 4 gives no GPU saving, as expected.** The fragment cost dominates. The SetPass drop (155→107, 208→89) is
   CPU-side batching only; main-thread work stayed within noise (+0.43 → +0.47).

## Evidence (`.scratch/lake-gpu-cuts/`)

- **Run scripts:** `runs/{base,cut-a,cut-bc,part4,final}.sh`.
- **Logs:** `*.out`, plus per-run `cost-*.log` and `shot-*.log`.
- **Pictures:** `shots-*/` and heatmaps `heat-*/`.
- **Tools:** `runs/diff.py` (picture diff) and `runs/variants.sh` (variant counts from a build log).
- **Builds and tests:** build logs `build-*.log` and `buildD.log`; test results `editmode-filtered.xml` and
  `editmode-full.xml`.
- **Sweep:** `.scratch/sweep/report.md`.
