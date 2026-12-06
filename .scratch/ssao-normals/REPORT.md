ready 2654a836

# B124 ssao-normals: report

Working SSAO in Remastered (`Source: Depth` + `NormalSamples: High`, `AfterOpaque: 1`, `InterleavedGradient`, tuned for FFX's 10 u ≈ 1 m scale) at ~0.10–0.11 ms GPU, Classic forced off and bit-exact, `DepthNormals` added to all 16 `DepthOnly` shaders, Remastered water switched to shared `_CameraDepthTexture` (dropping `WaterRuntime.DepthCopyPass`), and a Graphics Settings row (`Ambient occlusion: Off / On`).

## What SSAO did before

In `PC_Renderer.asset`, URP's `ScreenSpaceAmbientOcclusion` ran with `Source: 1 (DepthNormals)`, `AfterOpaque: 0`, `BlueNoise`, `Intensity: 0.4`, `Radius: 0.3`, `Falloff: 100`. Because zero of FFXU's 16 `DepthOnly` shaders had a `DepthNormals` pass and none sampled `_ScreenSpaceOcclusionTexture`, probes on `x-left` (`bsil00`, `klyt00`, `bsyt00`, battle) showed `_CameraDepthTexture` and `_CameraNormalsTexture` 0.0% populated (`0/9216`), `_ScreenSpaceOcclusionTexture` `1.0000` everywhere (`0/9216` occluded), and `meanRgb = 0.0000` on-vs-off in `klyt00` and `bsyt00` while burning `+0.089 / +0.105 ms` GPU (`+0.035 / +0.055 ms` render) in both looks. `Radius: 0.3` and `Falloff: 100` were also meter-scale against FFX's ~10× world units (Tidus ~18 u, median camera ~119 u).

## Rule chosen and why

- **SSAO path (`Source: Depth`, `NormalSamples: High`, `AfterOpaque: 1`, `InterleavedGradient`, full-res Bilateral, `Intensity: 0.55`, `Radius: 3.5`, `Samples: Medium`, `Falloff: 550`)**: measured head-to-head on `x-left --exclusive` against `Source: DepthNormals` (`candA-cost.log` vs `candB-cost.log`). `Source: Depth` costs 27–31% less GPU (`+0.113 / +0.111 ms` vs `+0.155 / +0.160 ms`) by skipping a second geometry prepass, automatically includes all 7 `AfterRenderingOpaques` procedural Flora/Grass shaders that a prepass misses, and lets `AfterSkybox` `CopyDepthPass` serve both SSAO and Remastered water. `InterleavedGradient` avoids `BlueNoise` temporal crawl without TAA.
- **Shader rule (all 16 `DepthOnly` shaders)**: added `DepthNormals` pass (`FfxuEncodeDepthNormal` in `ClassicSurface.hlsl`, zero texture fetches on opaque maps, matching alpha-cut & `SeeThroughClip`) to `ClassicMap`, `ClassicCharacter`, `ClassicCloth`, `ClassicLayer`, `ClassicProjectedLayer`, `ClassicWater`, `FoliageMap`, `FloraMossMap`, `FloraPathMap`, `FoliageGrass`, `FloraBush`, `FloraCover`, `FloraDetail`, `FloraJointPlant`, `FloraUnderwater`, `FloraVine`. Costs 0 ms under `Source: Depth` and guarantees any future URP feature finds valid depth+normals.
- **Depth-copy audit**: switched `Water.hlsl` to `SampleSceneDepth` (`_CameraDepthTexture`) and `WaterRuntime` to request `requiresDepthOption = On` only while Remastered water is active, deleting `DepthCopyPass` and `WaterDepthCopy.shader` (and setting `PC_RPAsset.m_RequireDepthTexture: 0` so Classic and dry AO-off rooms run zero depth copy). `GroundShadowView`, `Footprints`, `FireReplacement`, and `UnderwaterRuntime` already read `activeDepthTexture` directly (0 copy) and stay unchanged.
- **Verified depth consumers**: Water (`ptkl01` AO on, `bsil00` AO off, `bsil00` MSAA 4× + 70% FSR1) 3/3 PASS; Ground shadows PASS; Footprints PASS (`8/8`, `3591` boxes); Intro campfire (`--selftest-intro-fire`) PASS (`flamePasses=5829 lightPasses=5829`).
- **C#/HLSL scope**: renderer feature toggles and URP shader passes cannot live in Lua.

## Pictures (x-left windowed, 6 rooms + 1 battle)

Captured Remastered AO on/off + 8× diff and Classic (`ssao.isActive == false`) in `bsil00`, `klyt00`, `ptkl01`, `bsvr00`, `bsyt00`, `lchb13`, and `bsil05_a_battle` (`after-shots/`). Contact shading grounds characters, piers, stonework, and temple recesses (`meanRgb` 0.60–9.27, 11–61% pixels touched) with no dark halos at character silhouettes or alpha-cut foliage and clear submerged depth in `ptkl01`.

## Cost on x-left `--exclusive` (RX 5700 XT, 1861×1024 Vulkan, mean of 2 alternating Off/On passes)

| Room / state | mainWork mean (p95 / p99) | render mean (p95 / p99) | GPU mean (p95 / p99) | Δ GPU vs Off |
|---|---|---|---|---|
| `bsil00` before Off | 2.245 (2.654 / 3.008) | 1.089 (1.345 / 1.469) | 2.512 (3.792 / 3.838) | — |
| `bsil00` before On (broken) | 2.243 (2.639 / 2.983) | 1.124 (1.437 / 1.535) | 2.601 (4.008 / 4.151) | +0.089 ms |
| `bsil00` after Off | 2.244 (2.654 / 2.990) | 1.076 (1.342 / 1.532) | 2.470 (3.635 / 3.658) | — |
| `bsil00` after On (working) | 2.229 (2.659 / 3.011) | 1.138 (1.401 / 1.510) | 2.573 (3.361 / 4.030) | **+0.103 ms** |
| `bsyt00` before Off | 1.264 (1.608 / 1.923) | 0.697 (0.910 / 0.970) | 1.585 (1.894 / 1.912) | — |
| `bsyt00` before On (broken) | 1.248 (1.601 / 1.864) | 0.752 (1.024 / 1.066) | 1.690 (2.217 / 2.237) | +0.105 ms |
| `bsyt00` after Off | 1.255 (1.601 / 1.907) | 0.679 (0.890 / 0.941) | 1.571 (1.859 / 1.879) | — |
| `bsyt00` after On (working) | 1.265 (1.647 / 1.915) | 0.754 (0.946 / 1.020) | 1.685 (2.192 / 2.650) | **+0.114 ms** |

- Before `GPU during the run:`: `others 0.5% on average, 1.4% at most (03:32:43 gnome-shell:1.4), over 38 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 25% at most`.
- After `GPU during the run:`: `others 0.5% on average, 1.4% at most (05:09:40 gnome-shell:1.4), over 38 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 24% at most`.

Working SSAO On is slightly faster overall than the broken baseline (`2.573` vs `2.601 ms` in `bsil00`, `1.685` vs `1.690 ms` in `bsyt00`), and Off / Classic saves `~0.11 ms` GPU (`bsil00` Off also saves `0.042 ms` from removing `DepthCopyPass`).

## Settings row

Settings › Graphics › `Ambient occlusion` (`Off` / `On`, default `On` in Remastered; `Off (Classic look)` disabled in Classic; `--ao=on|off` / `--ssao=on|off` CLI override; cost note `"Soft contact shadows in corners and under characters (~0.11 ms GPU at 1080p); off in Classic."`). `Off / On` uses only public `ScreenSpaceAmbientOcclusion.SetActive(bool)` (IL2CPP-safe, zero reflection) and full-res already costs only ~0.11 ms. `PC_Renderer.asset` keeps `m_Active: 1` at build time so URP retains SSAO shaders, and `AmbientOcclusionRuntime` disables it before frame 1 in Classic or AO Off.

## Tests and checks

- `tools/unity.sh check`: `FFXU compile ok` (after final `ffxu-dev` merge).
- `tools/unity.sh test EditMode` (full suite after final `ffxu-dev` merge): `1895` total, `1888` passed, `0` failed, `7` skipped (`AmbientOcclusionTests`: `6/6` passed; `RealDataIsolation` clean).
- `tools/xleft.sh sweep 7 15 27`: `3/3 PASS`, 3 exact map/update matches, 3/3 within 12/255, median / worst mean RGB `6.897 / 9.289` (`7: 9.289`, `15: 6.897`, `27: 6.667`).
- Run folders cleaned on `x-left` and `x-boss`.

## Left in `.scratch/ssao-normals/`

`PROMPT.md`, `REPORT.md`, `before-shots/`, `after-shots/`, `before-cost.log`, `candA-cost.log`, `candB-cost.log`, `after-cost.log`.
