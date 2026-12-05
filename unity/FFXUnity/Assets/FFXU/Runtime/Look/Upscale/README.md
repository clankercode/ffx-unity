# GPU Upscalers (`Runtime/Look/Upscale/`)

Live GPU upscaling for full-screen movies (FMVs) and, optionally, the 3D/2D game when Settings › Graphics › Render scale is below 100%.

## Upscalers kept

| Upscaler | Implementation | Licence | Options | Notes |
| --- | --- | --- | --- | --- |
| **Off (bilinear)** | GPU bilinear stretch (no extra pass) | — | None | Baseline; zero extra GPU work. |
| **Lanczos** | `FfxuUpscaleLanczos.shader` (4×4 Lanczos-2 with 2×2 anti-ringing clamp in perceptual space) | FFXU (own code; public-domain Lanczos math) | None | Single fragment pass; sharp fixed filter without ringing halos. |
| **AMD FSR 1** | `FfxuUpscaleFsr1.shader` (EASU + RCAS, 32-bit float path via Unity Core RP's `ffx_a.hlsl` & `ffx_fsr1.hlsl`) | MIT (Copyright (c) 2021 Advanced Micro Devices, Inc.) | Sharpness (0–100%) | Two fragment passes; FP32 avoids D3D11 FP16 approximation bugs; works on Vulkan, D3D11, and OpenGL core. |
| **NVIDIA NIS** | `FfxuUpscaleNis.compute` + `NisConfig.cs` (`NVScaler` v1.0.3, 6-tap directional scaling + adaptive USM with 64-phase LUTs) | MIT (Copyright (c) 2022 NVIDIA CORPORATION & AFFILIATES) | Sharpness (0–100%) | Single compute pass (`[numthreads(256,1,1)]`); requires `SystemInfo.supportsComputeShaders`. |
| **Anime4K** | `FfxuUpscaleAnime4k.shader` (bloc97 v3.2 `Upscale_CNN_x2_S` and `Upscale_CNN_x2_M` + Depth-to-Space 2×) | MIT (Copyright (c) 2019-2021 bloc97) | Quality: Fast (S) / Quality (M) | Multi-pass CNN at source resolution (4 conv passes for S, 8 for M) + 2× Depth-to-Space; clean edges on CG movies. |

## Dropped candidates (and why)

- **URP built-in STP (Spatial-Temporal Post-processing):** Dropped for the game below 100%. STP is a temporal upscaler that requires per-object motion vectors (`MotionVectors` shader pass) and camera jitter; FFXU's Classic shaders (`ClassicCharacter`, `ClassicMap`, `ClassicCloth`, `ClassicEffect`, `ClassicLayer`, `ClassicWater`) only implement `UniversalForward` and `DepthOnly`, so moving characters, cloth, and effects have no motion vectors and would ghost/smear. STP also requires `renderPostProcessing = true` on `ClassicCamera`.
- **URP built-in FSR 1 (`UpscalingFilterSelection.FSR`):** Dropped in favour of our own RenderGraph pass running the exact same official AMD `ffx_fsr1.hlsl` (MIT). URP only executes its built-in EASU/RCAS passes when `camera.renderPostProcessing = true` (`UniversalRendererRenderGraph.cs`), which forces URP's `UberPost` and `DefaultVolumeProfile` to run on `ClassicCamera`, altering Classic's color/gamma pipeline. Running `ffx_fsr1.hlsl` directly in our RenderGraph pass after `ClassicPost.DecodePass` preserves Classic's exact color pipeline and shares one implementation between movies and the game.

## Pipeline placement & color space

- Unity runs in **Linear** color space (`m_ActiveColorSpace = 1`).
- **Movies (`MovieUpscaler`):** Runs on the GPU **once per new decoded movie frame** (keyed by decoder frame, movie identity, target size, and upscaler settings), never on repeated display frames. Preserves 16:9 aspect, fades (`_fade` sits over `_image`), and subtitles (UI sits on a higher `PanelSettings.sortingOrder`).
- **Game below 100% (`GameUpscalePass`):** Enqueued through `LookPasses` at `AfterRenderingPostProcessing + 1` (right before URP's `FinalBlitPass`) **only** when `Apply to == Movies and the game`, `Upscaler != Off`, and `renderScale < 1.0`. Replaces `resources.cameraColor` with a full-resolution (`cameraData.pixelWidth × cameraData.pixelHeight`) upscaled texture. UI Toolkit renders onto the full-resolution backbuffer afterwards. At `renderScale == 1.0`, the pass is not enqueued and the classic output is bit-identical to the reference sweep.
