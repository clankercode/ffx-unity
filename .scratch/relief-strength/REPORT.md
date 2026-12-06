ready d34ba0c1

## Built (Remastered only; Classic untouched)

Replaced R12's raw-luminance normal baker (`PathReliefBake.shader`, `PathRelief.cs`) and fixed high per-material scale (`1.45` / `0.95` in `FloraPathDetail.cs`) with a single structure-aware rule applied identically across every room (no room or material lists):

1. **Band-pass relief bake (`PathReliefBake.shader`, matching CPU `PathRelief.Analyze`):**
   - Pass 0 applies a scale-invariant 9-tap bilinear pre-smooth (`r0 = max(ts * 1.5, 0.0065)`) to suppress painted stone grain/speckle, then emits stone-vs-joint height (`R`, keeping `FloraJointPlants` placement compatible), moss (`G`), and pure band-pass structural height (`B`, dropping the raw luminance bias so slow shading gradients flatten out).
   - Pass 1 runs a coherent normalised Sobel (`d1`) + broad difference (`d2`) on `B` and applies soft noise-floor shrinkage (`0.028..0.11`, gain `4.8`): mottled tile interiors flatten smoothly to `~0`, while tile joints and embossed logos/carved reliefs retain crisp normals.
2. **Per-material strength & pure-geometry indoor rule (`PathPavingRules.cs`, `FoliageRuntime.cs`, `FloraPathDetail.cs`):**
   - `ComputeReliefScale` caps normal scale well below R12 (`0.85` `PavedStone`, `0.62` `OvergrownPath`), scales `0.20..1.0` with `max(PeakNormalMag * 0.75, MeanNormalMag * 2.2)` so uniform tiles drop near flat, and attenuates indoors (`1 - indoor * (1 - roughStone) * 0.42`; AO `×0.70`, spec `×0.50`) unless the surface is genuinely rough stone.
   - `ComputeIndoorFactor(hasSky, ceilingCoverage)` uses `StateView3D.SkyRenderers` and 2 m walk-mesh cell coverage from horizontal opaque non-sky overhead triangles (`|ny| >= 0.50`, 2.2–45 m above floor).
   - `FloraPathDetail` caches baked RTs by source texture (fewer GPU bakes and faster room load).
   - Stayed in C#/HLSL (no Lua API addition): this is per-texel GPU normal baking and worker-thread mesh analysis.

## Cross-room census (all 224 3D field rooms)

Offline census over all 224 3D field rooms (`ffx-import`, 0 errors): **129 rooms** get path relief (**451 materials**: 444 `PavedStone`, 7 `OvergrownPath`; 133,933 triangles). Mean effective normal tilt (`|nxy| * scale.x`) across all 451 materials drops **0.932 → 0.065** (p95 **1.344 → 0.261**; indoor 55 rooms **0.918 → 0.049**, outdoor 74 rooms **0.945 → 0.082**). Representative rooms (offline census, plus runtime `indoor` / `baked` verified in player):

| Room | In/Out (ceil) | Mats (P/O) | Tris | Old mean / p95 | New mean / p95 | New scale |
|---|---|---:|---:|---:|---:|---:|
| `klyt10` (Kilika cloister) | In (0.97 rt) | 13/0 | 1679 | 0.971 / 1.389 | 0.031 / 0.264 | 0.35 (0.30 rt) |
| `klyt05` (Kilika hall) | In (0.56) | 5/0 | 704 | 1.006 / 1.420 | 0.072 / 0.587 | 0.49 |
| `klyt01` (Kilika steps) | Out (0.02 rt) | 9/0 | 2261 | 0.726 / 1.385 | 0.015 / 0.422 | 0.31 (0.48 rt) |
| `klyt03` (Kilika upper steps) | Out (sky rt) | 5/0 | 1377 | 0.714 / 1.292 | 0.001 / 0.040 | 0.12 |
| `klyt00` (Kilika woods) | Out (0.04 rt) | 2/0 | 703 | 0.948 / 1.390 | 0.080 / 0.473 | 0.67 (0.64 rt) |
| `bsyt00` (Besaid temple) | In (1.00 rt) | 4/0 | 718 | 1.009 / 1.414 | 0.179 / 0.622 | 0.66 (0.55 rt) |
| `bsyt01` (Besaid cloister) | In (1.00) | 11/0 | 1040 | 0.871 / 1.400 | 0.045 / 0.490 | 0.40 |
| `luca01` (Luca square) | Out (0.34) | 5/0 | 797 | 0.896 / 1.398 | 0.027 / 0.517 | 0.46 |
| `mihn00` (Mi'ihen road) | Out (0.02 rt) | 1/1 | 464 | 0.949 / 1.379 | 0.090 / 0.412 | 0.67 (0.49 rt) |
| `djyt03` (Djose temple) | In (1.00) | 10/0 | 890 | 0.897 / 1.411 | 0.032 / 0.540 | 0.37 |

## Pictures (x-left windowed, 1861×1024, before vs after + 2× crops)

All in `.scratch/relief-strength/pictures/`:
- `klyt10-{before-after,crop2x}.png` and `klyt10-logo-{before-after,crop2x}.png`: Kilika Cloister tiles smooth (pixel diff vs flat 244k → 8k), embossed Kilika emblem and carved scrolls preserved cleanly.
- `klyt01-{before-after,crop2x}.png`: Kilika outdoor temple steps & landing smooth, carved spiral trim intact.
- `klyt00-{before-after,crop2x}.png`: Kilika woods still reads clearly as bevelled woodland paving (557k path pixels vs flat), without noisy stone-top glare.
- `bsyt00-{before-after,crop2x}.png`: Besaid temple rough cobbles keep clean bevels without micro-crunch; smooth dark emblem steps stay flat.
- `mihn00-{before-after,crop2x}.png`: glaring rectangular sandpaper patch on Mi'ihen road eliminated (26.8k → 2.1k pixels).

## Cost (`klyt00`, x-left `--exclusive`, 1861×1024, 5 s × 2 rounds, uncapped)

- **Before (`release-069` at `92601fa9`):** `GPU during the run: others 0.5% on average, 1.1% at most, shader clock 800-1685 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 37% at most.`
  - `+path-detail`: main-work 2.382 ms (p95 5.740, p99 6.131), render 0.881 ms (p95 1.233, p99 1.395), GPU 2.664 ms (p95 3.163, p99 3.179), gap 3.99 ms (n=2442). Setup 46.4 ms (max 8.3 ms/f).
- **After (`018baf57`):** `GPU during the run: others 0.5% on average, 1.0% at most, shader clock 800-1170 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 36% at most.`
  - `+path-detail`: main-work 2.470 ms (p95 5.939, p99 6.529), render 0.863 ms (p95 1.206, p99 1.422), GPU 2.678 ms (p95 3.098, p99 3.111), gap 4.07 ms (n=2402). Setup 46.1 ms (max 7.0 ms/f).
- Per-source RT caching cut room bakes on multi-material floors: `klyt10` 17 → 8 RTs (4.2 → 1.2 ms on x-boss), `klyt01` 18 → 10 RTs (2.6 → 1.3 ms), `bsyt00` 6 → 4 RTs (0.2 ms).

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "KilikaWoodsTests|FloraTests|FoliageRulesTests"` (pre- and post-merge `d34ba0c1`): **42/42 passed, 0 failed, 0 skipped** (includes synthetic smooth speckle, smooth gradient, tiled grid, embossed motif, per-material scaling, indoor ceiling coverage, and shader compilation).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact checkpoints, mean RGB `9.348 / 6.893 / 6.669`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned both boxes (`clean --all` on `x-boss` and `x-left`).

## Notes / Follow-ups & `.scratch/` contents

- Observed while checking `klyt10` and `bsyt00`: `FloraJointPlants` still scatters grass/fern tufts indoors (56 in `klyt10`, 1209 in `bsyt00`); left untouched as out of scope for B113, recommended as a follow-up (gate joint plants by `RoomIndoorFactor` / `NaturalRoom`).
- Left in `.scratch/relief-strength/`: `PROMPT.md`, `REPORT.md`, `census.json`, `census_before_after.json`, `pictures/` (12 cited PNGs), `logs/` (6 cited reports).
