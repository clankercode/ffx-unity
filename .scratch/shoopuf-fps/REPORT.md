ready 9868c484

## Causes & class-wide fixes

1. **Planar water mirror second-camera overhead** (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/WaterRuntime.cs:567-935`): `Application.onBeforeRender` ran `RenderPipeline.SubmitRenderRequest` on a second camera every frame (~1.16/1.98/3.09 ms on x-boss, 0.97/1.19/1.34 ms on x-left), paying a full second URP RenderGraph compile, `context.Submit()`, and SSAO toggle in every water room. Replaced with an in-RenderGraph `MirrorPass` (`RenderPassEvent.BeforeRendering`) enqueued on `ClassicCamera` using `context.Cull` (`~CullingOptions.ShadowCasters`) and `SetGlobalTextureAfterPass`; URP's `SetupRenderGraphCameraProperties` immediately restores all main-camera matrices and y-flip. Cuts mirror CPU ~8–9× (`1.16 -> 0.14 ms` in `genk10`, `1.47 -> 0.16 ms` in `bsil00`).
2. **Swapped high-detail cloth transfer** (`unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs:69-105,535-720`): All 6 party riders (`c101..c106`) decoded low-poly cloth positions/weights per-bind and re-evaluated both `cur` and `prev` on every update frame (`1.20/1.63/1.86 ms` x-boss, `1.50/1.76/1.85 ms` x-left). Added `Frame.DecodeSegment` bulk decode, inlined `EvalSwappedSurface`, and a double-buffered per-`Binding` cache (`EnsureSwappedTexels` with `keepUpdate` protection) so `prev` reuses last update's evaluated texels (`1.50 -> 0.91 ms` on x-left, `1.20 -> 0.82 ms` on x-boss).
3. **Shared `StateReader` per-float snapshot decode** (`unity/FFXUnity/Assets/FFXU/Api/StateReader.cs:34-121`): *Why shared code changed:* `StateReader.Floats`/`Vec3`/`F32` decoded ~22k bone floats per update one float at a time (`0.63/0.85/1.33 ms` x-boss, `0.80/0.87/1.29 ms` x-left, hitting 45×/s at ×1.5) across every multi-actor room and cutscene. Bulk little-endian `MemoryMarshal.Cast` (bounds-checked before allocating) + `AggressiveInlining` cut `host/refresh` to `0.40/0.49 ms` (x-boss) and `0.33/0.38 ms` (x-left) with zero API change.

**Other systems measured on HEAD (`a1f34d08`, `genk10` ×1.5):**
- Shadows High (`--shadows=off`): -1.19/-1.86 p95 work, -1.07/-1.38 p95 GPU, -185 draws (x-boss); SSAO DepthNormals (`--ao=off`): -0.47 work, -0.90/-1.28 p95 GPU, -188 draws (x-boss); SMAA (`--aa=off`): -0.83 work, -1.18 p95 GPU (x-boss). Upscaler inactive at render scale 1.00; CutsceneCap inactive (8 2D layers); `fx.tick` 0.18 ms/update; `hair/late` 0.09 ms/frame.
- **Flora (for lead; untouched, owned by B199):** 0 grass/plants/bushes/moss/vines in `genk10`; only underwater 372 seagrass, 14 kelp, 11 coral, 12 motes (negligible CPU/draws).
- **OpenGL Core note:** Owner ran `radeonsi` OpenGL Core (`3440×1440`), where GL render-thread overhead is ~2.4–3.2× Vulkan (`2.58/4.52/5.27` vs `1.07/1.40/1.56 ms` at 1080p); removing the second camera cut GL render p95 `4.52 -> 3.79 ms` and lifted GL FPS `198.6 -> 251.6`. Switching to Vulkan gives even larger headroom on 8060S.
- **Lua/modding:** No Lua or mod surface changed.

## Cost (mean / p95 / p99 ms; main work = loop minus present waits)

| Scene (Remastered, all on) | Before work | After work | Before render | After render | Before GPU | After GPU | FPS |
|---|---|---|---|---|---|---|---:|
| `genk10` ×1.5 x-boss 3440×1440 Vk | 5.51 / **8.96** / 13.63 | 4.13 / **6.41** / 8.06 | 0.91 / 1.37 / 2.15 | 0.69 / 0.93 / 1.31 | 3.77 / 5.25 / 6.82 | 2.88 / 3.84 / 4.22 | 176 → **233** |
| `genk10` ×1.0 x-boss 3440×1440 Vk | 4.15 / 6.55 / 8.90 | 3.40 / **5.32** / 6.74 | 0.79 / 1.03 / 1.36 | 0.65 / 0.87 / 1.21 | 2.65 / 3.40 / 3.68 | 2.38 / 2.94 / 3.25 | 234 → **280** |
| `genk10` ×1.5 x-left 1080p Vk* | 4.89 / 6.99 / 7.75 | 4.01 / **5.66** / 6.29 | 1.07 / 1.40 / 1.56 | 0.88 / 1.18 / 1.27 | 3.48 / 4.90 / 5.00 | 2.95 / 3.72 / 4.71 | 195 → **235** |
| `genk10` ×1.5 x-left 1080p GL* | 4.98 / 7.10 / 7.82 | 3.93 / **5.65** / 7.05 | 2.58 / 4.52 / 5.27 | 2.20 / 3.79 / 4.91 | n/a | n/a | 199 → **252** |
| `ptkl01` ×1.0 x-boss 3440×1440 Vk | 4.78 / 7.30 / 9.98 | 3.62 / **5.42** / 7.72 | 1.09 / 1.48 / 2.15 | 0.82 / 1.04 / 1.43 | 3.28 / 3.90 / 4.27 | 3.13 / 3.58 / 3.96 | 202 → **257** |
| `bsil00` ×1.0 x-boss 3440×1440 Vk | 4.70 / 7.66 / 11.81 | 4.19 / **6.21** / 10.00 | 1.13 / 1.50 / 2.02 | 0.94 / 1.20 / 1.60 | 4.03 / 4.50 / 4.81 | 3.92 / 4.08 / 4.19 | 198 → **209** |
| `lchb02` ×1.0 x-boss 3440×1440 Vk | 3.64 / 6.18 / 8.40 | 3.60 / **5.78** / 7.61 | 0.72 / 0.98 / 1.48 | 0.73 / 0.97 / 1.54 | 2.96 / 3.55 / 3.90 | 3.09 / 3.70 / 4.23 | 250 → **253** |

*\*x-left exclusive GPU during the run: Vk after others 0.1% avg / 0.7% max, GPU busy 48% avg, CPU 26% avg; GL after others 1.9% avg / 3.5% max, GPU busy 53% avg, CPU 29% avg.*
*Note: `genk10` ×1.5 holds 120 fps on x-boss 3440×1440 (**p95 6.41 ms / p99 8.06 ms < 8.33 ms**, GPU p95 3.84 ms, render p95 0.93 ms on clean `d67623a0`).*

## Before/after pictures (`.scratch/shoopuf-fps/`)

- Kilika Port (Vulkan): `before-ptkl01.png` / `after-ptkl01.png` (mean abs diff 1.33/255, waterwheel/torch motion only)
- Kilika Port (OpenGL Core): `before-ptkl01-gl.png` / `after-ptkl01-gl.png` (mean abs diff 2.01/255)
- Besaid Beach (Vulkan): `before-bsil00.png` / `after-bsil00.png` (mean abs diff 1.57/255)
- Luca Harbor (Vulkan): `before-lchb02.png` / `after-lchb02.png` (mean abs diff 0.29/255)

## Checks

- `tools/unity.sh check` (at `9868c484`, merged `ffxu-dev` `860db196`): 0 errors (0 warnings in touched files)
- `tools/unity.sh test EditMode "WaterRulesTests|StateReaderTests|ModelDetailTests"` (at `d67623a0`): **62/62 passed**, 0 failed
- `--selftest-water` on `ptkl01` (Vulkan & OpenGL Core), `bsil00`, `lchb02` (plus `ptkl01` re-verified at `d67623a0`): **all PASS** (0 exceptions)
- Independent code review (`8485762d`): 2 important + 4 minor findings fixed in `d67623a0` (cloth cache `keepUpdate` + `NaN` weight guard, `StateReader.Floats` pre-alloc bounds check, cached `_mainCamData`, removed diagnostic probes)
- `tools/xleft.sh sweep 7 15 27` (at `d67623a0`): **3/3 PASS**, 3 exact map/update matches (`7: 9.411`, `15: 6.900`, `27: 6.681`; median `6.900`, worst `9.411` within 12/255)

## Owner check

In the next build, replay the Moonflow Shoopuf ride (`genk10`) at 3440×1440 Remastered ×1.5 (and check Kilika Port / Besaid Beach / Luca Harbor water reflections): 120 fps should hold cleanly across the ride (main work dropped from 5.51/8.96/13.63 ms to 4.13/6.41/8.06 ms on Radeon 8060S Vulkan, GPU p95 3.84 ms), with identical reflections. If still on OpenGL Core (`radeonsi`), switching to Vulkan gives additional render-thread headroom (~3× faster render thread).
