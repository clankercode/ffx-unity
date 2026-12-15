land
reviewed head 3b6b4da7d

## Summary

Independent review of lane B394 (`lane/seagrass-pattern`, implementer head `c284d014e`, merged with `ffxu-dev` at `cae014c07`). Two issues were found and fixed during review (`48c3701f4` and `3b6b4da7d`): underwater current field coherence had collapsed under uniform `[0, 2π)` per-blade phases, and `FloraPatternTests` relied partly on brittle literal scans and a vacuous `PatchNoise` isotropy check. After both fixes, the owner's ~30° diagonal banding in Baaj `bjyt02` is completely gone across all angles, land grass across Besaid/Kilika/Mi'ihen is unharmed, Classic is unchanged, 60 fps wind and underwater current clips move smoothly as coherent fields, exclusive GPU/CPU cost is flat with 0 B/frame added managed allocation, and all EditMode checks and the `7 15 27` sweep pass.

## Findings

1. **Owner's bug is gone (`bjyt02`, devsave 104, 1861×1024 Vulkan on `x-left`)**:
   - `before/00-map-bjyt-bjyt02-owner-remastered.png` clearly shows the reported ~30° top-left to bottom-right diagonal dark/bright zebra stripes cutting across every seagrass bed and kelp ribbon.
   - `review/bjyt02-owner-remastered.png` shows the diagonal striping is completely eliminated: seagrass tufts and kelp ribbons display natural blade-local longitudinal veins, varied blade angles, heights, and greens, plus scattered pink/purple coral and floating motes with no banding or row alignment.
   - `review/bjyt02-owner-classic.png` shows Classic is unchanged — original stonework and room plants only, zero generated underwater flora (`0.150/255` mean RGB diff vs `before/00-map-bjyt-bjyt02-owner-classic.png`, strictly underwater caustics/motes phase).
   - `review/bjyt02-side-remastered.png` (side angle across stone column and fallen rubble): seagrass clumps and tall kelp ribbons look natural and unpatterned with zero striping or grid alignment.
   - `review/bjyt02-low-remastered.png` (low close-up foreground angle across meadow, column, and statue): smooth per-blade longitudinal shading, varied yaw/height, scattered coral, zero diagonal bands.
   - `review/bjyt02-underwater-close.png` (wide upward-angled underwater shot toward archway and surface caustics): lush seagrass and kelp beds with zero periodic banding.

2. **Land grass and Classic unaffected (`mihn00`, `bsil00`, `bsil02`, `klyt00`, `klyt01`)**:
   - `before/00-map-mihn-mihn00-foliage.png` vs `after/00-map-mihn-mihn00-foliage.png`: Mi'ihen roadside grass (6,631 blades, 1,705 cover, 855 bushes, 2,032 details, 55 joints) stays equally dense, varied, and unpatterned with no popping, flicker, or lockstep sway.
   - `review/mihn00-diff8.png` (8× amplified before/after diff; raw mean RGB diff `0.957/255`): sky, dirt road, stone monument, ruins, save sphere, and Tidus are solid black (`0` diff); every changed pixel belongs strictly to foliage (grass blades, clover/wildflowers, bushes, and background tree canopies re-hashed by `FoliageHash2`/`IslandSeed`). `mihn00` Classic before vs after is unchanged (`0.010/255` mean RGB diff, save-sphere/idle motion only).
   - `review/bsil00-foliage.png` (Besaid beach path: 23,779 underwater items, 1,484 details, 32 bushes): overhanging cliff foliage, scattered fallen leaves, and coastal trees look natural and unpatterned.
   - `review/bsil02-foliage.png` (Besaid forested trail: 11,249 grass blades, 1,954 cover, 57 bushes, 605 details, 92 joints): dense tall grass, ferns, wildflowers, and wall moss show varied height/yaw/tint with no new pattern.
   - `review/klyt00-foliage.png` (Kilika Woods entrance: 39 bushes, 351 details, 3,436 joints, 402 vines): stone-path grass tufts, ferns, moss, and vines look natural and varied.
   - `review/klyt01-foliage.png` (Kilika Woods steps: 36,676 grass blades, 9,971 cover, 58 bushes, 1,549 details, 623 joints, 324 vines): lush hillside grass, ferns, palms, and forest canopy with zero banding or row alignment.
   - **Sweep 6.68–9.23/255 diff cause**: the developer-save sweep compares Classic look against oracle references (`devsave-7` `bsil00`: `9.225`, `devsave-15` `klyt00`: `6.893`, `devsave-27` `lchb00`: `6.680`). Even indoor `lchb00` (zero foliage) shows `6.680`, and all three diffs match the lane's pre-review sweep (`9.181 / 6.895 / 6.681`); the differences are normal Classic oracle-vs-player lighting/sky/water/save-sphere baseline, not foliage regressions.

3. **Wind and underwater current move as a field (60 fps clips & contact sheets)**:
   - **Defect found & fixed (`48c3701f4`)**: the lane's `FoliageCurrentOffset` added a uniform `[0, 2π)` per-blade phase to the macro swell, cancelling local field coherence to ~0.015 so blades leaned in opposing random directions and the meadow looked stationary instead of surging with the current.
   - `review/bjyt02-uw-clip-sheet.png` (8 frames from the post-fix 240-frame, 4 s, 60 fps `bjyt02-final` clip; frame time median/p95 `16.7 ms`): seagrass beds and tall kelp ribbons surge coherently together with organic per-blade phase lag while motes and surface caustics drift steadily — consecutive 1-frame mean RGB diff `1.244` (`1.259` across 236/239 active frames, max `1.585`), smooth growth at dt `0.5s: 4.661`, `1.0s: 5.492`, `2.0s: 6.614`, `3.0s: 7.193`, coherent drift (neg 35–64%), no frozen field or per-blade jitter.
   - `review/bsil02-wind-clip-sheet.png` (8 frames from the 241-frame, 4 s, 60 fps `bsil02-windclip` clip; frame time median/p95 `16.7 ms`): coastal breeze sways foreground tall grass, ferns, and cliff foliage smoothly as a field without lockstep or jitter — consecutive 1-frame mean RGB diff `0.803` (`0.806` across 239/240 active frames, max `1.001`), dt `0.5s: 2.246`, `1.0s: 2.505`, `2.0s: 2.272`, `3.0s: 2.815`.

4. **Cost (`bjyt02`, `x-left`, `--exclusive`, 1861×1024 Vulkan, `--foliage-cost=4`, 2 rounds/phase, stamp `20261215-203530-2800569`)**:
   - `GPU during the run: others 0.4% on average, 1.0% at most (20:35:36 gnome-shell:1.0), over 29 samples; GPU busy 64% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 31% on average, 41% at most`
   - `+underwater` (25,475 items, n=2379): main-work **1.923 ms** (p95 **3.276**, p99 6.309) vs `REPORT.md` before (`7e9fe1a9d`, 24,634 items) **1.968 ms** (p95 **2.755**, p99 6.633); render **1.001 ms** (p95 **1.376**, p99 1.541) vs **1.001 ms** (p95 **1.399**, p99 1.547); GPU **2.489 ms** (p95 **3.485**, p99 4.694, `+0.124 ms` over `+bushes`) vs **2.485 ms** (p95 **3.869**, p99 4.634, `+0.134 ms` over `+bushes`); gap 3.28 ms (p95 5.93).
   - `+detail` full look (n=2343): main-work **2.033 ms** (p95 **2.986**, p99 7.038) vs `REPORT.md` before **1.974 ms** (p95 **2.805**); render **0.993 ms** (p95 **1.401**, p99 1.536) vs **1.008 ms** (p95 **1.405**); GPU **2.532 ms** (p95 **4.157**, p99 4.747) vs **2.497 ms** (p95 **4.123**); gap 3.33 ms (p95 4.76).
   - **Verdict on `+detail` p95 (`2.805 → 4.103 ms` in `REPORT.md`)**: noise from box CPU contention during the lane's run (box CPU spiked to 54%). Under quiet CPU load (31% avg / 41% max, identical GPU clocks), `+detail` p95 returned to **2.986 ms**, render thread is flat (`-0.015 ms`), and the underwater GPU layer delta is slightly lower (`+0.124 ms` vs `+0.134 ms`) despite +3.4% more instances.
   - **Per-frame managed allocation**: **0 B/frame** added (all runtime changes are GPU shaders, load-time mesh builders in `FloraUnderwater.cs`, and load-time worker-thread scatter in `FloraBatch.cs`/`FoliageRules.cs`; zero per-frame C# paths modified).

5. **Tests (`FloraPatternTests.cs`)**:
   - **Defect found & fixed (`3b6b4da7d`)**: exact-string shader scans were brittle, per-scatterer spectral thresholds were not unified against a white-noise control, and the `PatchNoise` isotropy test passed unrotated noise (`1.047` vs `1.082`). Replaced with calibrated behavioral tests (one shared `DFT < 6.5` / `AC < 0.25` threshold pair validated against synthetic Poisson white noise, noisy diagonal stripes, and 15%-jittered regular grids across all four scatterers; full pairwise channel decorrelation across every scatterer and `FoliageRules.Weights`; `SeaGrassMesh`/`KelpRibbonMesh` geometry and blade-ID invariants; `PatchNoise` smoothstep lattice-seam rotation verification where unrotated noise fails `< 0.05`; structural shader regex checks; plus empty-fern NaN guard fix).

## Fixes committed during review

- `cae014c07` — `Merge branch 'ffxu-dev' into lane/seagrass-pattern`
- `48c3701f4` — `lane(seagrass-pattern): restore coherent underwater current surge field` (curved warped macro surge field with `±0.625 rad` per-blade phase lag and independent secondary drift/ripple in `Foliage.hlsl` + CPU mirror in `FloraBatch.cs` + red-first behavioral motion test in `FloraPatternTests.cs`)
- `3b6b4da7d` — `lane(seagrass-pattern): strengthen FloraPatternTests behavioral coverage` (unified calibrated spectral thresholds, full channel-decorrelation matrix, mesh geometry/blade-ID tests, lattice-seam rotation check, structural shader regex checks, empty-fern NaN guard)

## Checks

- `tools/unity.sh check` (at `3b6b4da7d`): PASS (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Foliage|Flora|Underwater|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`: PASS (`204 passed, 0 failed, 0 skipped`, after both fixes).
- `tools/native.sh clippy`, `tools/native.sh test`, `tools/unity.sh build linux64`: PASS (player synced at `3b6b4da7d`).
- `python3 -I tools/check-privacy.py`: PASS (`privacy: clean`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seagrass-pattern-review tools/xleft.sh --host x-left sweep 7 15 27`: PASS (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.225` — save 7 `bsil00`: `9.225`, save 15 `klyt00`: `6.893`, save 27 `lchb00`: `6.680`).
- Live `x-left` (`1861×1024` Vulkan, developer saves only): `bjyt02` (owner/side/low/underwater-close stills, 240-frame 60 fps clip, `--exclusive --foliage-cost=4`), `bsil00`, `bsil02` (241-frame 60 fps wind clip), `klyt00`, `klyt01`, `mihn00`, `mihn03` — all PASS.

## Follow-ups

None.

## Left in `.scratch/seagrass-pattern/`

- `PROMPT.md`, `REPORT.md`, `REVIEW-PROMPT.md`, `REVIEW-HANDOFF.md`, `REVIEW.md` (committed with `git add -f`).
- `before/` and `after/`: lane before/after stills and selftest reports.
- `review/`: the 12 cited PNGs (10 stills/diffs and 2 clip contact sheets) plus `bjyt02-cost-final-report.txt` and `bjyt02-cost-final.gpu-others.txt`.
- `clips-video/`: untouched per handoff.
- Temporary `.scratch/xleft/`, `.scratch/sweep/`, and temporary Unity compile/test/build logs in `.scratch/` were deleted, and remote run folders were cleaned on both `x-left` and `x-boss`.
