ready 2a60b568

# B100 kilika-flora: Kilika placement, made floors, and alpha-cut transparency

## Causes and fixes

### 1. Wood splinters (`ptkl13`), distant picture cards (`ptkl01`/`ptkl00`), and see-through leaves (`klyt00`) — one shared root cause and one fix

- **Shared cause (broken in both Classic and Remastered):** `ClassicMaterials.Apply` gated `FFX_ALPHA_TEST` on `!s.Blend && pass.PsReads?.Contains("AlphaThreshold") == true` (ported from `gd-ffx` `2667fe47` in `7bc1b28d`). Disassembling `PS3Data/Shaders/PhyreDefaultLitShader.fx#E3C96861C1BC9EE6AE86B60BBAF6BF1E` (`TransparentNoMSAA`, selected first by `PassOrder`) via `ffx-import effect --wgsl` shows `blend: SRC_ALPHA/INV_SRC_ALPHA`, `depth_write: true`, `alpha_to_coverage: false`, and an explicit pixel discard for `tex.a < AlphaThreshold` (`0.5`). Dropping `FFX_ALPHA_TEST` when `s.Blend` was true left transparent pixels (`c.a < 0.5`) blending as colour no-ops while still writing depth (`ZWrite On`), occluding every later queue:
  - In `ptkl13` (20 affected materials: wood splinters `#27/#58`, thatch `#22/#26/#61`, banners, palm fronds) and `ptkl01` (28 affected materials: distant picture cards `#75..#79`, splinters `#40`), transparent pixels wrote depth before water (`postTransparent`, queue `3800`), punching solid dark-navy (from above) or sky/sunset-coloured (eye-level) rectangles through the water in both Classic and Remastered.
  - In `klyt00`, `mat#50` (665 triangles of bush/leaf walls along the path, `ro=20`, queue `3260`) wrote depth on its transparent upper border before higher-order ground/path/river meshes (`ro=22..30`, queues `3276..3340`), letting you see straight through foliage behind it to the distant cliff wall in both Classic and Remastered.
- **Shared fix (`6b2d1efe`):** `ClassicMaterials.UsesAlphaTest` enables `FFX_ALPHA_TEST` whenever `character`, `pass == null && x.AlphaMode == "MASK"`, or `pass.PsReads.Contains("AlphaThreshold") && Value(x, "AlphaThreshold") > 0f` (leaving `AlphaThreshold == 0` sky clouds and `IGNORE_CLIP` passes such as `bsil00 #77` untouched). `ClassicMap.shader` and `FoliageMap.shader` `DepthOnly` passes now use `ZWrite [_ZWrite]`.
- **Secondary MSAA leaf fix (`3a017b91`):** Removed `_AlphaToMask = 1` on `FoliageMap` copies in `FoliageRuntime` so game leaf meshes carrying vertex `COLOR_0.a < 1` (`bsil00 #8/#79`, `klyt00 #23`) never drop coverage under MSAA.

### 2. Floating plants (`ptkl13`, `klyt00`, `klyt01`) and grass on made floors (`ptkl02`, `luca01`)

- **Solid ground support (`FloraGroundSupport`, `FloraBushes`, `FoliageRuntime` — `3a017b91`):** Every generated above-water bush/fern now requires a solid, visible (`enabled && activeInHierarchy`), opaque, non-blended, non-alpha-cut, non-water, upward-facing (`normal.y >= 0.60`) room triangle within `0.6 m` below its anchor (and above `WaterLevel + 1.5`), snapping onto that surface; `FloraBushes` also rejects `Frond`/`SeaPlant` islands and disabled renderers.
  - **Which test turns down `klyt00` / `klyt01` floaters:** `FloraGroundSupport.TryFindGround` (`no-solid-ground`) rejected **1,386** mid-air vine/canopy/epiphyte islands in `klyt00` (`18 bush + 464 bush-fern` -> `0 bush + 39` grounded bush-ferns; `202` grass blades, `36` cover, `25` moss mats, `351` fallen leaves kept) and **950** in `klyt01` (`61+65` -> `14+18` grounded).
- **Made-floor / rug rejection (`FoliageRules.AxisStructure < 0.42`, `MirrorSymmetry < 0.53` — `3a017b91`, `cea31422`):** `MeasureTexture` measures row/column variance share (`AxisStructure`) and horizontal/vertical bilateral correlation (`MirrorSymmetry`) over kept texels. Across 29 rooms, all 65 real grass ground textures stay `ax <= 0.40, sym <= 0.48`, while woven rugs, stall mats, gold-trimmed carpets, striped awnings, and bilateral chevron canvases score `ax >= 0.48` or `sym >= 0.57`.
  - **Which test turns down the merchant's stall floor (`ptkl02`, quick-23-merchant):** `AxisStructure >= 0.42` and `MirrorSymmetry >= 0.53` reject merchant rug `#64` (`ax=0.51, sym=0.58 -> None`) and all 5 green awnings (`ax=0.48..0.49, sym=0.63..0.71 -> None`), dropping `1,883 blades + 140 ferns + 194 clovers + 1 bush + 122 moss mats + 43 flowers/seeds` to **0**.
  - **Other shop/plaza floors checked:** Luca Square (`luca01`, devsave 30) gold-trimmed pedestal rug `#38` (`ax=0.60, sym=0.61 -> None`) shed `7,533` blades and marble walls shed `138` moss mats, while real fountain planter grass `#33` (`ax=0.12, sym=0.21`) stayed; Besaid Crusaders' Lodge (`bsvr02`, devsave 8) stayed at **0**.
- **Town vs natural-room gate (`FloraMoss.IsNaturalRoom` — `3a017b91`, `cea31422`):** Moss, bushes/ferns, and fallen leaves require `groundParts >= 2 || (plantTriangles >= 3000 && plantParts >= 6)` counting visible `Leaf + Grass` only (excluding thatch `Frond` and underwater `SeaPlant`).
  - **Natural (`natural=True`, 11/29 tested rooms):** `bsil00/03/04/05/06/07`, `bsvr00`, `klyt00/01`, `mihn00/01` (all have `>= 14` `Leaf+Grass` mats and `>= 4,408` tris).
  - **Town / dock / ship / temple / indoor (`natural=False`, 18/29 tested rooms):** `ptkl00/01/02/06/10/13/16`, `lchb00/01/02/03/04`, `luca01`, `slik02`, `klyt03/05/09`, `bsvr02`. In `ptkl13` (map 46, save 79), chevron carpet `#60` is rejected (`sym=0.64`) and `Leaf` totals `1,084` tris -> `natural=False`: **0 grass, 0 bushes/bush-ferns, 0 moss mats** (down from `1 bush + 11 bush-ferns + 126 moss mats`), keeping `20,725` underwater seagrass and palm sway.
- **Why C#/HLSL rather than Lua:** Placement inspects readable Unity `Mesh` geometry, `AsyncGPUReadback` 64x64 texture probes, and worker-thread `FloraGroundSupport` triangles before `GraphicsBuffer` upload, and alpha-cut is a URP material keyword/shader state in `ClassicMaterials` / HLSL. No Lua surface exposes map triangles, texel probes, or URP passes, and C#/HLSL keeps all work off the main thread at room load with zero per-frame Lua overhead.
- **Diagnostics (dev builds):** `--flora-placement-log`, `--flora-legacy-placement`, `--foliage-cam=...`, `--foliage-legacy-alpha-cut`.

## Before / after pictures (`.scratch/kilika-flora/evidence/`)

- **Map 46 (`ptkl13`, save 79 — floating tufts, splinters, thatch, both looks):** `map46-before-remastered.png` / `map46-after-remastered.png`, `map46-before-classic.png` / `map46-after-classic.png`, `map46-thatch-before-remastered.png` / `map46-thatch-after-remastered.png`.
- **Map 43 (`ptkl01`, devsave 13 — distant picture cards above & eye-level, both looks):** `map43-above-before-remastered.png` / `map43-above-after-remastered.png`, `map43-above-before-classic.png` / `map43-above-after-classic.png`, `map43-level-before-remastered.png` / `map43-level-after-remastered.png`.
- **Map 16 (`ptkl02`, quick-23-merchant — merchant stall floor):** `map16-merchant-before-remastered.png` / `map16-merchant-after-remastered.png`.
- **Other shop/plaza floors (`luca01` devsave 30, `bsvr02` devsave 8):** `luca01-before-remastered.png` / `luca01-after-remastered.png`, `bsvr02-before-remastered.png` / `bsvr02-after-remastered.png`.
- **Kilika Woods (`klyt00` save 86 — floaters & `mat#50` see-through leaf wall, both looks; `klyt01` devsave 17):** `klyt00-floaters-before-remastered.png` / `klyt00-floaters-after-remastered.png`, `klyt00-leaves-before-remastered.png` / `klyt00-leaves-after-remastered.png`, `klyt00-leaves-before-classic.png` / `klyt00-leaves-after-classic.png`, `klyt01-before-remastered.png` / `klyt01-after-remastered.png`.
- **Besaid (`bsil00` devsave 7 palm leaves both looks, `bsil06` devsave 10) & Mi'ihen (`mihn00` devsave 32):** `bsil00-before-remastered.png` / `bsil00-after-remastered.png` / `bsil00-after-classic.png`, `bsil06-before-remastered.png` / `bsil06-after-remastered.png`, `mihn00-before-remastered.png` / `mihn00-after-remastered.png`.

## Cost before and after (x-left `--exclusive`, uncapped, 1861x1024, `+detail` full flora)

Full phase breakdowns in `evidence/cost-{klyt00,ptkl13}-{before,after}.txt` (2 rounds x 4 s/phase):

| Room | Run | Setup | Main-thread work (mean / p95 / p99) | Render thread (mean / p95 / p99) | GPU Frame Time (mean / p95 / p99) | n |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| `klyt00` (devsave 15) | before (482 bushes) | 44.0 ms | 2.396 / 5.627 / 6.011 ms | 0.832 / 1.156 / 1.367 ms | 2.628 / 3.036 / 3.050 ms | 1953 |
| `klyt00` (devsave 15) | after (39 bushes) | 39.2 ms | 2.380 / 5.546 / 5.966 ms | 0.846 / 1.197 / 1.440 ms | 2.637 / 2.983 / 2.995 ms | 1963 |
| `ptkl13` (save 79) | before (12 bushes) | 48.0 ms | 1.703 / 2.660 / 3.094 ms | 0.698 / 0.951 / 1.050 ms | 1.925 / 3.021 / 3.062 ms | 2851 |
| `ptkl13` (save 79) | after (0 bushes) | 32.9 ms | 1.588 / 2.525 / 2.866 ms | 0.684 / 0.955 / 1.014 ms | 1.892 / 2.944 / 3.025 ms | 2881 |

- `klyt00` before — `GPU during the run: others 0.5% on average, 1.1% at most (18:31:27 gnome-shell:1.1), over 29 samples; GPU busy 52% on average; shader clock 800-1200 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 40% at most`
- `klyt00` after — `GPU during the run: others 0.5% on average, 1.1% at most (18:28:52 gnome-shell:1.1), over 29 samples; GPU busy 52% on average; shader clock 800-1590 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 36% at most`
- `ptkl13` before — `GPU during the run: others 0.5% on average, 1.1% at most (18:36:11 gnome-shell:1.1), over 30 samples; GPU busy 55% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 33% on average, 49% at most`
- `ptkl13` after — `GPU during the run: others 0.5% on average, 1.1% at most (18:34:05 gnome-shell:1.1), over 30 samples; GPU busy 55% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 34% at most`

## Tests and checks

- **EditMode (full suite at `b8db0425`):** `1498 total, 1491 passed, 0 failed, 7 skipped` (8.58 s), including new tests in `FloraTests`, `FoliageRulesTests`, and `ClassicWorldTests`. Post-merge filtered rerun on `2a60b568` (`FloraTests|FoliageRulesTests|FoliageGrassTests|ClassicWorldTests`): `49/49 passed, 0 failed, 0 skipped` (0.39 s).
- **Classic sweep (`tools/xleft.sh sweep 7 15 27` at `b8db0425`):** `3/3 PASS`, 3/3 exact map/update match (`7: mean=9.205`, `15: mean=6.912`, `27: mean=6.666`, median `6.912` / worst `9.205` / 255).
- **Linux dev player build:** `FFXU build linux64: Succeeded (0 errors)`.
- **Privacy check:** `python3 -I tools/check-privacy.py` clean.

## Pre-existing issue noted (out of scope)

- In `klyt01` (`devsave=17`), `FloraUnderwater` places coral/seagrass on dry stone stairs (`water 101.8` bounding rectangle covers stairs at lower Y). Verified identical in 062 baseline (`evidence/klyt01-before-remastered.png`); left for R9 / `underwater-2`.

## Left in `.scratch/kilika-flora/`

- `REPORT.md` (committed), `PROMPT.md`, `OWNER-NOTE-{1530,1535,1540,1555}.md`, and `evidence/` (33 cited before/after PNGs + 4 cost reports). All `tmp-*` offline exports/crops and all owner save copies are deleted, and run folders on both `x-left` and `x-boss` are cleaned (`tools/xleft.sh clean`, `tools/xleft.sh --host x-boss clean`).
