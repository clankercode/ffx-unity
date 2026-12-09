ready 98ebe56c

## Cause and fix

- **Stale URP camera globals (`WaterRuntime.cs:815,:935`, `OffscreenCameraGlobals.cs:25-365`)**: `MirrorPass` runs at `RenderPassEvent.BeforeRendering`, before `SetupRenderGraphCameraProperties`, so mirror shaders inherited the previous camera's `_ScaledScreenParams`, `_ScreenParams`, `_ScreenSize`, `_ProjectionParams`, `_ZBufferParams`, `unity_OrthoParams`, `_GlobalMipBias` (used by `SAMPLE_TEXTURE2D` via URP `Core.hlsl:198`), `_ScaleBiasRt`, `_AlphaToMaskAvailable`, inverse matrices, frustum planes and `_Time`. Added zero-GC `OffscreenCameraGlobals` matching URP 6.3 (`ScriptableRenderer`/`DrawObjectsPass`), applied in `MirrorPass`; URP's `SetupRenderGraphCameraProperties` and `DrawObjectsPass` restore main-camera globals right afterwards.
- **Other offscreen scene drawers**: applied `OffscreenCameraGlobals.Apply` in `SpoilsModelStage.cs:557`, `EnemyModelPreview.cs:397`, `BattlePortraits.cs:1032`, `PartyPickerStage.cs:1522`, `LoadingView.cs:568` (plus spare `_eye`/`_near`/`_far` save/restore `:321-389`), `FireScreenProbe.cs:454`, and `MapRenderer.cs:820`.
- **Docs & Lua**: updated `OffscreenStage.cs:8-20`, `Look/Water/README.md:90-98,:161-162,:168`, `docs/dev-tools.md:226` (Kilika Port: `--devsave=7 --water-warp=ptkl01`; devsave 71 loads `bvyt04`). Stayed in C# (render-pipeline internals).

## Proof and checks (`98ebe56c`)

- **GPU mirror-globals probe (`WaterVisibility.shader:137-153`, `WaterSelfTest.cs:367-412`, Vulkan)**:
  - Legacy (`--mirror-legacy-globals`) `ptkl01` 50%+FSR1: **FAIL** (`_ScreenParams 1280x720 != 640x360; _GlobalMipBias (-1.00,0.50) != (0,1)`).
  - Legacy `ptkl01` 16:9 100%: **FAIL** (`_ScaledScreenParams 1280x720 != 640x360; _ScreenParams 1280x720 != 640x360`).
  - Fixed `ptkl01` (50%+FSR1, 16:9), `bsil00`, `lchb02`, `mcyt00`: **4/4 rooms PASS** (`scaled=640x360 screen=640x360 projSign=-1.0 near=1.000 mipBias=(0.00,1.00) ortho=0.0`).
- **Pictures (`.scratch/mirror-params/{before,after}/pics/`, `ptkl01`, mean RGB diff /255, classic / planar-high / planar-low)**: `16x9` `0.791/0.750/0.696`; `21x9` `0.040/0.041/0.026`; `4x3` `0.463/0.433/0.406`; `rs50-fsr1` `1.076/1.005/0.943`.
- **Build & tests**: `tools/unity.sh check` ok; `Water|FallingWater|Mirror|Offscreen` **102/102** pass; `MapRenderer|LoadingView|Spoils|Portrait|PartyPicker|EnemyModel|FireScreenProbe` **127/127** pass; `check-privacy.py` clean; `sweep 7 15 27` **3/3 PASS** (exact matches, median `6.893` / worst `9.210`).

## Cost (`genk10 ×1.5`, x-left `--exclusive`, Vulkan 1861×1024, mean of 2×15 s)

GPU during runs: others 0.5% avg / 1.2–1.4% max, shader 800–2020 MHz, mem 100–875 MHz, box CPU 23–25% avg / 32% max.

| Metric (mean/p95 ms) | Before (`a2eb2872`) | After (`98ebe56c`) | Change |
|---|---:|---:|---:|
| Main work | 4.080 / 5.675 | 4.085 / 5.695 | +0.005 / +0.020 |
| Render thread | 0.880 / 1.195 | 0.880 / 1.180 | 0.000 / −0.015 |
| GPU frame | 3.025 / 4.470 | 3.020 / 4.450 | −0.005 / −0.020 |
| GC KB/frame | 4.3 | 4.3 | 0.0 |

## Left in `.scratch/mirror-params/`

`before/pics/`, `after/pics/`, `before/bench/`, `final/bench/`, `final/logs/` (cited evidence only); `x-left` and `x-boss` cleaned (`clean --all`).

## Owner check

In Kilika Port (`ptkl01`), Besaid (`bsil00`), Luca (`lchb02`) or Moonflow Shoopuf (`genk10`) in Remastered, set Render scale 50% with FSR1 (`Movies and the game`) and switch 16:9 / 21:9 / 4:3: reflections, minimap and portraits stay clean with unchanged Shoopuf frame time.
