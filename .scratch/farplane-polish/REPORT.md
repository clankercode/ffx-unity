ready 38f68415c

## 1. Dark specks on faded silhouettes
- **Cause:** Half-res (`w/2×h/2`) point-sampled R32F `ActorFadeDepth` sampled at full res; edge pixels hit outside (`1e30`) or farther texels, passing `clip` for both layers and double-blending darkly (`.02+.004*depth` bias).
- **Fix:** Full-res R32F in `ActorFadeDepth` (`TargetSize`/`SizeMatches`, clear on resize mismatch) + tightened `ClassicSurface.hlsl` bias (`.005+.0002*depth`). Chosen over scene-depth ZWrite (occludes transparents behind faded actors) and 2×2 min (dilates foreground depth onto overlapping parts).
- **Picture:** `.scratch/farplane-polish/ghost-edge-compare.png` (4× zoomed `n037`, `ikai06` s51->193, before vs after; 1215 px diff inside `n037`, 0 outside).
- **Cost (x-left `--exclusive` 1861×1024, `n037`, mean/p95 ms, 0 B GC, 800-800 MHz):**
  - Before (`113467263` half-res): main 0.69/2.29, GPU 3.28/3.40 (others 0.6%/1.2%, CPU 20%/31%).
  - After (`38f68415c` full-res): main 0.80/2.25, GPU 3.39/3.49 (others 0.6%/1.1%, CPU 35%/43%).
  - After `--no-fade-depth`: main 0.72/2.21, GPU 3.38/3.48 (others 0.6%/1.0%, CPU 34%/44%; net **+0.01 ms GPU**).

## 2. Scattered-heads census (`MaxHeadSpreadOfWidth = 0.05`)
18 rooms (19 visits, 111–151 updates, dev saves, `census-{a,b,c}/groups.tsv`): 310 wisp keys (191 multi-head real flies, 85 glints, 34 single-head). **0 real flies refused** (max **0.0114**); **85/85 glints refused** (min **0.5677**); **0 borderline** in `(0.02,0.50)`. Rule kept.

|Room (save)|Keys|Real2+ (max)|Glints (min)|
|---|---:|---:|---:|
|`ikai06` (s50/51:193)|12|10 (0.0103)|2 (1.0795)|
|`ikai08` (s51:213)|34|30 (0.0105)|4 (1.1003)|
|`maca04` (s61)|32|18 (0.0103)|14 (0.6925)|
|`zkrn03` (s96)|83|65 (0.0114)|18 (0.8535)|
|`dome00/01` (s97/98)|67|40 (0.0105/0.0103)|27 (0.5677/0.8877)|
|`kino07` (s44)|47|0 (-)|20 (0.7092)|
|`nagi05/zkrn00/genk01`|35|28 (0.0103/0.0002/0.0013)|0 (-)|
|Non-wisp (8 rooms)|0|0|0|

## 3. Far-fly hue
- **Cause:** `PyreSmoke.EvalPalette` (`t∈[0,1]`) is cyan; far-fly attenuation leaves cool cyan over sepia Farplane.
- **Fix:** Per-fly `PyreSmokeMath.FarWarmth(rawQuadPx/20, farFlyFade)` (exact `0` for near/bursts/`--no-far-fly-fade`), shared across quad+ribbon via `Vertex.C.y` (Jobs+Managed), blended by `PalFar` in `FfxuPyreSmoke.shader` toward `(0.76,0.72,0.24)`.
- **A/B (`ikai06` s51:193):** `dcam=147`: before **54.8°** -> after **40.3°** vs cards **43.5°** / Classic **52.9°** (light 4398 vs 3710, tails 4/4). `dcam=223`: after **37.8°** (RGB 202,191,163) vs cards **41.9°** (207,192,159). Near exact (`z=86`). Pictures: `after-s51-q70c/classic.png`, `after-s51-q70r/remastered.png`, `after-s51-far/{remastered,cards}.png`.

## Checks, sweep & notes
- `tools/unity.sh check` ok; EditMode: **86 passed, 0 failed, 2 skipped**. Mutations: half-res `TargetSize` failed `ActorFadeDepthTests` (`mut-item1.log`); `FarWarmth=0` failed `PyreFarFlyTests` (`mut-item3.log`).
- `sweep 7 15 27`: **3/3 PASS**, 3 exact matches, median/worst **6.920/9.266** (`sweep.log`).
- **Lua-first:** C#/HLSL only (URP pass, Burst jobs, shader).
- **`.scratch/farplane-polish/`:** `REPORT.md`, `STATE.md`, `PROMPT.md`, `ghost-edge-compare.png`, `base-s51-q70r/`, `after-s51-{q70r,q70c,far}/`, `census-{a,b,c}/`, `{base,after}-cost-*.log`, `mut-item{1,3}.log`, `sweep.log`, `*.py`.
