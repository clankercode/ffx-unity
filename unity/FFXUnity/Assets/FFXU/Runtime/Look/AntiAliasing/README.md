# Anti-aliasing (`Runtime/Look/AntiAliasing/`)

Remastered-only anti-aliasing for the 3D world camera (`StateView3D.ClassicCamera`). Classic (`--look=classic`, including the developer-save sweep) always forces anti-aliasing Off so its pixels remain unchanged.

## Modes

| Mode | CLI (`--aa=`) | Implementation | Licence | Availability |
| --- | --- | --- | --- | --- |
| **Off** | `off` | Pass removed from `LookPasses`, `allowMSAA = false`, `msaaSampleCount = 1` | — | Always (forced in Classic) |
| **FXAA** | `fxaa` | `FfxuFxaa.shader` (`FXAA3_11.hlsl`, PC Quality preset 29, perceptual sRGB luma, linear blending) | BSD 3-Clause (Copyright (c) 2014–2015 NVIDIA CORPORATION) | All Remastered backends |
| **SMAA** *(default)* | `smaa` | `FfxuSmaa.shader` (`SubpixelMorphologicalAntialiasing.hlsl`, 3-pass Color Edge Detection + stencil-culled Blend Weights + Neighborhood Blending, High preset, URP's `AreaTex`/`SearchTex`) | MIT (Copyright (c) 2013 Jorge Jimenez et al.) | All Remastered backends |
| **MSAA 2×** | `msaa2` | Hardware 2× MSAA on `ClassicCamera` (`allowMSAA = true`, runtime URP copy `msaaSampleCount = 2`) | — | Backends with hardware MSAA depth+stencil resolve (Vulkan, D3D12); hidden & falls back to SMAA on OpenGL Core / macOS |
| **MSAA 4×** | `msaa4` | Hardware 4× MSAA on `ClassicCamera` (`allowMSAA = true`, runtime URP copy `msaaSampleCount = 4`) | — | Same hardware depth-resolve gate as MSAA 2× |

## Why SMAA is the default (and why URP's post path is not used)

- **SMAA vs FXAA vs MSAA:** On 1080p Besaid beach, village, and battle captures, SMAA 1× High smooths both geometry silhouettes and alpha-cut foliage (palm fronds, hair cards, whose classic materials keep `_AlphaToMask = 0`) while preserving fine textures (sand, cloth, save-sphere runes) that FXAA softens. On test-box (RX 5700 XT, Vulkan, 1920×1080), SMAA adds ~0.11 ms GPU mean (comparable to MSAA 2×/4× at +0.10/+0.13 ms) and works identically on Vulkan and OpenGL Core.
- **MSAA hardware depth-resolve gate:** Several FFXU look passes (`GroundShadowView`, `Footprints`, `UnderwaterRuntime`) sample `resources.activeDepthTexture` directly with `TEXTURE2D_FLOAT` / `LOAD_TEXTURE2D`. On Vulkan (where `SystemInfo.supportsMultisampleResolveDepth && supportsMultisampleResolveStencil` is true and `PC_Renderer` uses Native Render Passes), URP auto-resolves depth and MSAA 2×/4× works with all passes. On OpenGL Core, URP binds multisampled depth with `bindTextureMS = true`, causing `LOAD_TEXTURE2D` to return 0 and silently erasing ground shadows, footprints, and underwater depth effects. `AntiAliasingSettings.MsaaSupported` gates MSAA 2×/4× on that exact capability and falls back cleanly to SMAA where unsupported.
- **Why not URP's `renderPostProcessing = true`:** Enabling URP's post path on `ClassicCamera` activates `PC_RPAsset.m_VolumeProfile` (`SampleSceneProfile`: Neutral Tonemapping, Bloom, Vignette), darkening and shifting 1.40M pixels at 1080p (mean luma −0.045, MAD 0.042) even with `volumeLayerMask = 0`. Running FXAA and SMAA directly on `LookPasses` leaves `renderPostProcessing = false` and keeps Classic's color/gamma pipeline untouched.

## Pipeline placement & UI sharpness

- `AntiAliasingPass` runs on `LookPasses` at `AfterRenderingPostProcessing - 1`: after `ClassicPost.DecodePass`, screen filters, dream filter, and battle shatter; before menu backdrop capture, caustic glass, `GameUpscalePass` (so Render scale < 100% removes jaggies before upscaling), `FinalBlitPass`, UI Toolkit overlays, and `MovieView`.
- Text, HUD, Settings menus, and movies render in UI Toolkit after the 3D camera and are never blurred by AA.
- Switching modes in Settings › Graphics › Anti-aliasing takes effect immediately on the next frame with no reload or black frame.

## Verification

- EditMode tests: `Tests/EditMode/AntiAliasingTests.cs` (`tools/unity.sh test`).
- Live self-check: `--selftest-aa [--devsave=N] [--battle=F,G,N] [--aa=off|fxaa|smaa|msaa2|msaa4] [--aa-single] [--aa-shots=DIR] [--aa-tag=NAME] [--aa-check-passes] [--aa-test-urp-post] [--aa-cost=S]`.
