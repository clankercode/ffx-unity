ready b9dfc2d8

# Lane B114 `char-shadows`: Remastered field character shadows

## Root causes found (cross-room census)

Audited 74 on-screen Field 3D rooms (all unique 3D developer saves + warps `bsvr00`, `bsyt00`, `ptkl00`, `ptkl10`, `luca01`), 9 2D-layer rooms, Third-person views, and battle (`3,0,0`) using `--selftest-char-shadows` (`CharShadowCensusTest.cs`):

1. **Cascades & soft-shadow bias erosion:** `ShadowSettings` set `Distance = 900`, `cascade4Split = (0.067, 0.2, 0.467)` (Cascade 0 ended at 60.3 u while Third-person sits at ~91 u and Game-camera median is 119 u — only 9/74 rooms landed in Cascade 0), plus `shadowDepthBias = 1.0` / `shadowNormalBias = 1.0`. URP (`ShadowUtils.GetShadowBias`) multiplies both biases by `texelSize * kernelRadius` (`3.5` on `SoftShadowQuality.High`, `1.5` on `Low`), shrinking limbs inward by 1.5–3.5 u in Cascade 1–2, detaching feet from shadows, and erasing characters on High worse than Low (`bika01`, `zkrn03`, `genk06`, `klyt01`).
2. **Pre-Curve luminance gate:** `FfxuMapShadow` gated shadows by `smoothstep(0.08, 0.45, lum)` before `ClassicSurface.hlsl`'s `Curve(x) ≈ 2.1*x - 0.038`. Midtone dirt/stone (`x ≈ 0.12–0.20`, screen luma 52–94/255) lost 75–97% of shadow contrast (`bsvr00`, `bsyt00`, `klyt01`, `maca03`, `mtgz02`, `nagi01`, `cdsp00`).
3. **Weak flat-lit strength, steep elevation & missing fallback:** `ShadowRule.Strength` dropped to 0.11–0.17 in flat-lit rooms (`slik04`, `swin04`, `hiku19`); `MaxElevation = 75°` hid overhead shadows under boots (`klyt01`, `bsil06`, `bjyt04`); 3D projected layers (`ClassicProjectedLayer`) never received shadows; 2D-layer rooms and rooms without a clear key light had no B57 fallback.

## Rules implemented (general, no room lists)

Kept in C#/HLSL (URP pipeline asset, shader globals, fragment receive term; not Lua-suited). Updated `Runtime/Look/Shadows/README.md`.

- **Cascades & biases (`ShadowSettings.cs`):** High `2048, 4 cascades, Distance 560, splits (0.22, 0.45, 0.72)` (C0 = 123 u, C1 = 252 u), `DepthBias 0.14 / NormalBias 0.14`; Low `1024, 2 cascades, Distance 400, split 0.36` (C0 = 144 u), `DepthBias 0.32 / NormalBias 0.30`. Added `FFXU/Flora/PathMap` to `IsMapShader`.
- **Receive term (`Shadows.hlsl`, `ClassicSurface.hlsl`, `ClassicProjectedLayer.shader`):** `lit = lerp(0.55, 1.0, smoothstep(0.04, 0.26, lum))` (contact-shadow floor aligned to pre-Curve luminance); flip downward normals (`n.y < -0.5`) on horizontal double-sided floors; enable `FFXU_SHADOWS` receive on `FFX_PROJECTEDLAYER` (compiles to constant `1` in Classic).
- **Elevation, strength floor & B57 fallback (`ShadowRule.cs`, `ShadowView.cs`, `GroundShadowRule.cs`, `GroundShadowView.cs`):** Clamp elevation to `38°–62°` (`DefaultElevation = 52°`); clear-key check (`HasClearKeyLight`: finite dir, `keyLum >= 0.12`, `keyShare >= 0.25`); floor strength to `MinStrength = 0.34 .. MaxStrength = 0.58`; when `!hasClearKeyLight || layersOnly || strength < 0.05` in Remastered Low/High (`ShouldFallbackToGroundShadow`), disable the real-time shadow pass and enable B57 soft ground shadows (`GroundShadowView`). Removed per-frame Built-In `Light.shadowResolution` warning spam in `ShadowView.Light()`.

## Census summary (before vs after)

Good = `px4 >= 15`, contrast `>= 15%`, p90 drop `>= 10/255`; Weak = `px4 >= 15` below contrast/drop bar; Missing = `px4 < 15`.

| Group | Quality | Before (good/weak/miss) | After (good/weak/miss) | Med contrast | Med p90 drop | Cascade 0 |
| --- | --- | --- | --- | --- | --- | --- |
| Field 3D Game-cam (n=74) | High | 37 / 25 / 12 | **55 / 17 / 2** | 16.8% → **37.0%** | 11.9 → **20.9** | 9/74 → **44/74** |
| Field 3D Game-cam (n=74) | Low | 37 / 26 / 11 | **56 / 12 / 6** | 18.7% → **38.7%** | 12.6 → **21.9** | 30/74 → **57/74** |
| Field 3D Third-person | High | 5 / 3 / 0 (n=8) | **17 / 2 / 1** (n=20) | 26.1% → **41.1%** | 16.0 → **29.6** | 0/8 → **19/20** |
| Field 2D-layer (n=9) | High/Low | 0/9 fallback (`gs=0`) | **9/9 B57 fallback (`gs=1`)** | — | — | — |

Selected paired rooms (Game-cam High, before → after):

| Room | Dist | cH | Before px4 / p90 / ctr | After px4 / p90 / ctr |
| --- | --- | --- | --- | --- |
| `bsil00` (save 7) | 79 | 1→0 | 4909 / 121.3 / 51.5% | 5520 / 135.4 / 58.4% |
| `bsvr00` (warp 17) | 78 | 1→0 | 534 / 7.9 / 10.4% | 987 / 7.7 / 11.1% (3P: grounded shadow visible) |
| `bsyt00` (warp 42) | 125 | 1→1 | 1763 / 15.3 / 23.0% | 3137 / 30.0 / 46.0% |
| `ptkl01` (save 13) | 89 | 1→0 | 1661 / 15.1 / 15.7% | 5230 / 42.1 / 51.5% |
| `ptkl10` (warp 53) | 59 | 0→0 | 6894 / 38.0 / 31.5% | 12953 / 72.1 / 60.3% |
| `klyt00` (save 15) | 73 | 1→0 | 4313 / 119.5 / 50.2% | 5154 / 133.7 / 61.1% |
| `klyt01` (save 17) | 115 | 1→0 | 43 / 5.7 / 9.2% | 368 / 27.7 / 24.8% |
| `luca01` (warp 104) | 88 | 1→0 | 4731 / 112.0 / 49.7% | 5732 / 147.0 / 66.8% |
| `lchb13` (save 24) | 76 | 1→0 | 0 / 0.0 / 0.0% | 8577 / 48.2 / 42.3% |
| `cdsp00` (save 3) | 99 | 1→0 | 1 / 3.6 / 7.0% | 1473 / 17.0 / 40.7% |
| `hiku19` (save 107) | 77 | 1→0 | 1 / 3.1 / 5.9% | 11383 / 17.7 / 33.7% |
| `maca03` (save 60) | 158 | 1→1 | 0 / 2.8 / 4.7% | 38 / 6.1 / 13.7% |
| `mtgz02` (save 92) | 140 | 1→1 | 0 / 2.3 / 4.4% | 64 / 6.5 / 13.6% |

## Cost (x-left windowed, `--exclusive`, 1861×1024, 10 s/phase, Vulkan)

- Before (`before-cost.log`): `GPU during the run: others 0.5% on average, 1.1% at most, over 44 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 31% on average, 43% at most`.
- After (`after-cost.log`): `GPU during the run: others 0.5% on average, 1.1% at most, over 44 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 16% on average, 24% at most`.

| Room | Quality | Main work mean/p95/p99 (ms) | Render mean/p95/p99 (ms) | GPU mean/p95/p99 (ms) | Gap mean/p95/p99 (ms) |
| --- | --- | --- | --- | --- | --- |
| `bsil00` Before | Off | 2.619 / 3.101 / 3.464 | 0.788 / 1.076 / 1.185 | 2.029 / 3.169 / 3.264 | 2.911 / 3.439 / 3.857 |
| `bsil00` Before | Low | 2.810 / 3.334 / 3.827 | 0.769 / 1.126 / 1.293 | 2.152 / 3.385 / 3.464 | 3.073 / 3.723 / 4.234 |
| `bsil00` Before | High | 2.875 / 3.312 / 3.652 | 0.787 / 1.097 / 1.234 | 2.186 / 3.380 / 3.661 | 3.120 / 3.640 / 4.049 |
| `bsil00` After | Off | 2.457 / 2.759 / 3.105 | 0.801 / 1.012 / 1.085 | 1.961 / 2.825 / 3.348 | 2.808 / 3.153 / 3.490 |
| `bsil00` After | Low | **2.612 / 2.952 / 3.304** | **0.787 / 1.063 / 1.158** | **2.044 / 2.840 / 3.468** | 2.931 / 3.325 / 3.775 |
| `bsil00` After | High | **2.698 / 3.034 / 3.262** | **0.793 / 1.093 / 1.146** | **2.095 / 2.873 / 3.386** | 2.993 / 3.326 / 3.658 |
| `klyt00` Before | Off | 3.084 / 3.666 / 4.091 | 0.786 / 1.128 / 1.341 | 2.312 / 2.654 / 2.666 | 3.358 / 3.975 / 4.453 |
| `klyt00` Before | Low | 3.327 / 3.971 / 4.455 | 0.834 / 1.181 / 1.612 | 2.500 / 2.874 / 2.885 | 3.624 / 4.328 / 4.798 |
| `klyt00` Before | High | 3.452 / 4.128 / 4.690 | 0.868 / 1.226 / 1.443 | 2.590 / 3.147 / 3.161 | 3.744 / 4.463 / 5.024 |
| `klyt00` After | Off | 2.854 / 3.295 / 3.640 | 0.833 / 1.094 / 1.154 | 2.215 / 2.651 / 2.669 | 3.217 / 3.602 / 3.943 |
| `klyt00` After | Low | **3.147 / 3.610 / 3.839** | **0.821 / 1.106 / 1.382** | **2.402 / 2.886 / 2.902** | 3.472 / 3.914 / 4.216 |
| `klyt00` After | High | **3.185 / 3.756 / 4.099** | **0.842 / 1.130 / 1.226** | **2.414 / 3.149 / 3.165** | 3.490 / 4.018 / 4.373 |

## Checks & evidence

- `tools/unity.sh check`: `FFXU compile ok` (post-merge `b9dfc2d8`).
- `tools/unity.sh test EditMode "ShadowRuleTests|GroundShadowRuleTests"`: **22/22 passed, 0 failed, 0 skipped** (post-merge `b9dfc2d8`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact map/update matches (`7: 9.089, 15: 6.897, 27: 6.669`; Classic unchanged).
- Before/after pictures (x-left windowed, Remastered, Game & Third-person, High & Low) in `.scratch/char-shadows/before-shots/` and `.scratch/char-shadows/after-shots/`: `bsil00`, `bsvr00`, `bsyt00`, `ptkl01`, `ptkl00`, `ptkl10`, `klyt00`, `luca01` (plus `lchb00`, `maca03`, `mtgz02` in after-shots).
- 60 fps standing + walking clip (445 frames, 1860×1024, Besaid beach Third-person High): `.scratch/char-shadows/after-walk-bsil00-60fps.mp4`.
- Known limitation: `3d_with_2d_layers` rooms whose walkable floor is drawn purely by screen-space `ClassicLayer` cards (`swin04`, `slik04`, `hiku00`) have no 3D floor receiver under the leader; `nagi01` remains faint at 137 u in fog.
- Left in `.scratch/char-shadows/` (cited evidence only): `before-shots/`, `after-shots/`, `after-walk-bsil00-60fps.mp4`, `before-census/`, `after-census/`, `before-cost.log`, `after-cost.log`, `PROMPT.md`, `REPORT.md`. Both `x-left` and `x-boss` run folders cleaned (`clean --all`).
