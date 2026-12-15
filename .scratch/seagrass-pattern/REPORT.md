ready c284d014e

## Cause

1. **Primary cause of the ~30° diagonal stripes on underwater grass (`FloraUnderwater.shader`)**: `SeaFrag` modulated sea-grass and kelp colour with a global world-space sine plane wave (`0.88 + 0.18 * sin(i.world.y * 2.2 + i.world.x * 1.4)`), a 1.5× peak-to-trough brightness ripple with 2.41-unit wavelength along world normal `(1.4, 2.2, 0)`. Projected through the owner's Baaj Underwater Hall (`bjyt02`) camera (`(-191.3, 73.1, -100.3)` → `(-120.0, 35.5, 40.5)`, yaw `26.8°`, pitch `13.4°`), its bright/dark planes project at **28.7° top-left to bottom-right** across every seagrass clump and kelp ribbon in lockstep. `SeaGrassMesh()` and `KelpRibbonMesh()` also had no UV channel, which prevented blade-local vein shading.
2. **Whole-class alignment and correlation across all grass and flora kinds (land & underwater)**:
   - Every instanced shader (`FoliageGrass`, `FloraUnderwater`, `FloraCover`, `FloraBush`, `FloraDetail`, `FloraJointPlant`) derived clump yaw (`b.seed * 2π`) and sway phase (`b.seed * 2π`) from the same raw `b.seed` (circular correlation `1.000`), and `FoliageHash` used `frac(sin(n * 12.9898) * 43758.5453)`.
   - `FoliageWindOffsetEx` and `FoliageCurrentOffset` in `Foliage.hlsl` added linear diagonal world-space phase ramps (`dot(world.xz, float2(.071, .053))` and `dot(world.xz, float2(.018, .013))`), and `FloraUnderwater.shader` applied fixed world-axis secondary wave vectors (`float3(wave, 0, wave * .6)` and `float3(undulate, 0, -undulate * .7)`) shared across all blades in a clump.
   - `FloraRng.PatchNoise` evaluated both octaves on unrotated world X/Z grids, `SeaGrassMesh` used rigid 90° blade spacing, and `FoliageRules.Weights` used `sin()`-based island seeds.

## Fixes (`c284d014e`)

- **Blade-local underwater veins & asymmetric clumps** (`FloraUnderwater.cs`, `FloraUnderwater.shader`): populated blade-local UVs `(u across width, v along length)` on `SeaGrassMesh` and `KelpRibbonMesh`, broke rigid 90° blade symmetry in `SeaGrassMesh`, replaced the world-space `sin(i.world.y * 2.2 + i.world.x * 1.4)` stripe in `SeaFrag` with subtle UV-space longitudinal midrib and per-blade hashed vein shading, added per-blade `bladeSeed` / height variation, and replaced fixed world-axis wave vectors with per-blade hashed phases and headings.
- **Domain-separated hashing & phase decorrelation for every grass/flora shader** (`Foliage.hlsl`, `FoliageGrass.shader`, `FloraCover.shader`, `FloraBush.shader`, `FloraDetail.shader`, `FloraJointPlant.shader`): replaced `sin()`-based `FoliageHash` with an arithmetic GPU-independent hash, added `FoliageHash2(seed, channel)` (CPU mirror `FloraRng.HashChannel`), removed linear diagonal `dot(world.xz, ...)` flutter/current phase ramps in `FoliageWindOffsetEx` / `FoliageCurrentOffset`, and decorrelated yaw, height, tint, flutter/current phase, and fallen-leaf twitch across all six instanced shaders plus `FoliageMap` and `FloraVine`.
- **Isotropic scatter noise & bit-mixed island seeds** (`FloraBatch.cs`, `FoliageRules.cs`): rotated `FloraRng.PatchNoise` lattices per salt via a 16-entry golden-angle `(cos, sin)` table and replaced `sin()` island seeds in `FoliageRules.Weights` with integer `Mix32` bit-mixing.
- **Lua**: stayed in C#/HLSL because all changes are in GPU-instanced procedural meshes, vertex/fragment shaders, and worker-thread scatter with no UI or gameplay rule surface.

## Red-first tests (`FloraPatternTests.cs`, `c284d014e`)

Ran `tools/unity.sh test EditMode FloraPatternTests` before applying the fix; failed red as expected:
- `FloraShadersHaveNoWorldSpaceStripeOrLinearPhaseAlignment`: FAILED (`Foliage.hlsl` lacked `FoliageHash2`, contained `sin(n * 12.9898)` and linear `dot(world.xz, ...)` ramps; `FloraUnderwater.shader` contained `sin(i.world.y * 2.2 + i.world.x * 1.4)` and fixed world-axis wave vectors; all 6 instanced shaders used raw `b.seed * 6.2831853`).
- `SeaGrassAndKelpMeshesHaveBladeLocalUvs`: FAILED (`FloraSeaGrass` had `0` UVs, expected `36`).
- After the fix, `PerBladeYawSwayPhaseAndTintAreDecorrelatedAcrossEveryKind` also verifies circular correlation drops from `> 0.99` (raw seed) to `< 0.06` across yaw, wind flutter, current swell, and tint, and `SpectralDetectorCatchesDiagonalStripeWaveAndRegularGrid` confirms the 2D DFT peak-to-RMS and directional autocorrelation detectors catch both the legacy diagonal wave (`> 15`) and a regular grid (`> 8.5`), while all land and underwater scatterers stay `< 6.5` peak-to-RMS and `< 0.22` autocorrelation.

## Before / after pictures

All live captures at 1861×1024 Vulkan on `x-left` using developer saves only (`--devsave=104` for `bjyt02`, `--devsave=32` for `mihn00`):

- **Baaj Ruins Underwater Hall (`bjyt02`, owner's view `(-191.3, 73.1, -100.3)` → `(-120.0, 35.5, 40.5)`, FOV `28.4°`)**:
  - Before Remastered: `.scratch/seagrass-pattern/before/00-map-bjyt-bjyt02-owner-remastered.png` — reproduces the exact ~29° top-left to bottom-right diagonal dark/light zebra stripes cutting across every seagrass clump and kelp ribbon (`diag_peak/rms = 10.82` in the bottom-right meadow).
  - After Remastered: `.scratch/seagrass-pattern/after/00-map-bjyt-bjyt02-owner-remastered.png` — diagonal stripes completely gone (`diag_peak/rms = 2.95`, 3.7× drop to noise floor); kelp ribbons and seagrass tufts show smooth blade-local longitudinal shading with natural per-blade height, yaw, and green variation.
  - Before / After Classic: `.scratch/seagrass-pattern/before/00-map-bjyt-bjyt02-owner-classic.png`, `.scratch/seagrass-pattern/after/00-map-bjyt-bjyt02-owner-classic.png` — unchanged Classic look with no generated underwater flora.
- **Mi'ihen Highroad (`mihn00`, land grass room: 6,631 grass blades, 1,705 cover, 855 bushes/clumps, 2,032 details, 55 joint plants)**:
  - Before / After Remastered: `.scratch/seagrass-pattern/before/00-map-mihn-mihn00-foliage.png`, `.scratch/seagrass-pattern/after/00-map-mihn-mihn00-foliage.png` — dense roadside grass, tall tufts, clover, wildflowers, and seed heads remain lush, varied, and unpatterned with decorrelated blade yaw/sway/tint.
  - Before / After Classic: `.scratch/seagrass-pattern/before/00-map-mihn-mihn00-classic.png`, `.scratch/seagrass-pattern/after/00-map-mihn-mihn00-classic.png` — unchanged Classic look.

## Cost (`bjyt02`, `x-left`, `--exclusive`, 1861×1024 Vulkan, `--foliage-cost=4`, 2 rounds/phase)

- **Before (`7e9fe1a9d`, 24,634 underwater items)**:
  - `GPU during the run: others 0.4% on average, 1.2% at most (18:59:56 gnome-shell:1.2), over 29 samples; GPU busy 63% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 29% on average, 36% at most`
  - `+underwater` (n=2372): main-work **1.968 ms** (p95 **2.755 ms**, p99 6.633 ms), render **1.001 ms** (p95 **1.399 ms**, p99 1.547 ms), GPU **2.485 ms** (p95 **3.869 ms**, p99 4.634 ms, `+0.134 ms` over `+bushes`), gap 3.29 ms (p95 4.51 ms).
  - `+detail` full look (n=2345): main-work **1.974 ms** (p95 **2.805 ms**), render **1.008 ms** (p95 **1.405 ms**), GPU **2.497 ms** (p95 **4.123 ms**).
- **After (`c284d014e`, 25,475 underwater items, +3.4% instances from rotated `PatchNoise`)**:
  - `GPU during the run: others 0.4% on average, 1.1% at most (19:21:38 gnome-shell:1.1), over 29 samples; GPU busy 61% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 34% on average, 54% at most`
  - `+underwater` (n=2242): main-work **2.240 ms** (p95 **3.597 ms**, p99 7.403 ms), render **1.003 ms** (p95 **1.386 ms**, p99 1.553 ms), GPU **2.594 ms** (p95 **4.345 ms**, p99 4.777 ms, `+0.166 ms` over `+bushes`), gap 3.47 ms (p95 5.57 ms).
  - `+detail` full look (n=2237): main-work **2.184 ms** (p95 **4.103 ms**), render **1.026 ms** (p95 **1.419 ms**), GPU **2.587 ms** (p95 **4.298 ms**).
- **Verdict**: unchanged within measurement noise — render thread `+0.002 ms` mean / `-0.013 ms` p95, underwater GPU layer delta `+0.032 ms` (`+0.134` → `+0.166 ms` with +3.4% more instances); minor main-work drift (`+0.21 ms` across zero-item phases too) tracked box CPU rising to 48–54% mid-run.

## Checks

- `tools/unity.sh check`: PASS (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Foliage|Flora"`: PASS (`107 passed, 0 failed, 0 skipped`, including all shader compilation checks and `FloraPatternTests`).
- `tools/unity.sh build linux64 --full`: PASS (`FFXU build linux64: Succeeded (0 errors)` at `c284d014e`).
- `python3 -I tools/check-privacy.py`: PASS (`privacy: clean`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seagrass-pattern tools/xleft.sh sweep 7 15 27`: PASS (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.181 (0–255)` — save 7: `9.181`, save 15: `6.895`, save 27: `6.681`).
- Remote box cleanup: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seagrass-pattern tools/xleft.sh clean --all` removed `/data/shared/ffxu-runs/seagrass-pattern` (658M).

## Left in `.scratch/seagrass-pattern/`

- `PROMPT.md`: lane prompt (pre-existing).
- `REPORT.md`: this report (committed with `git add -f`).
- `before/` and `after/`: the 8 cited before/after PNGs (`bjyt02` owner view + `mihn00` land grass, both looks) and 4 selftest `report.txt` files. All temporary Unity logs, XMLs, `.scratch/xleft/`, and `.scratch/sweep/` were deleted.
