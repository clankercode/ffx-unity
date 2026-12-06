review water: land with follow-ups
a04a7b15

## Summary

Independent review of lane R11 `water` from head `16ef76d9` (`ab9b0725` + `.scratch/water/REPORT.md`, after merging `ffxu-dev` `7e2f3fd7` in `1fa18992`). Six bugs were found and fixed in six atomic commits (`6febc802`..`a04a7b15`). The two largest were both in the Clear depth path: URP's `_CameraDepthTexture` was empty (all zeros) on every frame under `PC_Renderer`'s `DepthNormals` SSAO prepass (disabling both Clear water and SSR in every room), and `Water.hlsl` inverted `GetViewForwardDir()`, making water ray paths 20× too long. The planar mirror camera also leaked `_FfxuWaterMirror = 1` and stale shadows, lacked skip guards for minimize/movie/underwater/0-size frames, and did not isolate mixed water/land submeshes or tiny on-screen water slivers.

## Findings and fixes

### High

1. **Empty `_CameraDepthTexture` disabled Clear water and SSR in every room** — `Water.hlsl:23,46`, `WaterRuntime.cs:506` — **Fixed (`a04a7b15`)**
   - `PC_Renderer.asset` runs `ScreenSpaceAmbientOcclusion` with `AfterOpaque = 0` and `Source = DepthNormals (1)`. URP therefore runs a `DepthNormals` prepass directly into `_CameraDepthTexture` and skips `CopyDepthPass` (`DepthCopySchedule.DuringPrepass`). None of FFXU's classic shaders (`ClassicMap`, `ClassicCharacter`, `ClassicCloth`, `ClassicWater`) or flora shaders implement a `DepthNormals` pass, so `_CameraDepthTexture` remained all zeros (`sky = true`) on every pixel. Both Clear depth transmission (`s`) and screen-space reflections (`FfxuScreenReflect`) produced zero hits everywhere (verified via `view-floor-share.png` = solid black across 477,689 water pixels in `ptkl01` and `bsil00`, and empty `reflections-ssr.png`).
   - Fix: Added `WaterRuntime.DepthCopyPass` (`BeforeRenderingTransparents`) with `Resources/WaterDepthCopy.shader` (1×/resolved plus MSAA 2×/4×/8× unresolved fallbacks) that copies `resources.activeDepthTexture` to `_FfxuWaterDepth` (`R32_SFloat`) only on `ClassicCamera` when Remastered water is active in a room with water materials (zero cost in Classic or dry rooms). Captures opaque map seabed, wading characters, and `AfterRenderingOpaques` underwater flora. Updated `Water.hlsl` `FfxuSceneEyeDepth` to load `_FfxuWaterDepth`.

2. **Clear water depth ray-length sign inverted (20× too shallow)** — `Water.hlsl:169` — **Fixed (`6febc802`)**
   - `v = normalize(world - GetCameraPositionWS())` and URP's `GetViewForwardDir()` (`-viewMat[2].xyz`) both point forward into the scene, so `dot(v, -GetViewForwardDir())` was always negative and `max(..., .05)` clamped `rayPerDepth = 20.0` on every pixel (turning 3 m clarity into 0.15 m and the 90 m floor limit into 4.5 m).
   - Fix: Changed to `dot(v, GetViewForwardDir())`; also fixed `refr` clamping (`saturate(screen + ripple * .5)`), fallback when `sky || scene < depth`, black `hue` tint on untextured refraction sheets (`bsil00`/`bsil01` where `bodyRaw == 0`), un-premultiplied `under` under `FFX_REFRACTION`, hard dark shoreline polygon edge via alpha feather (`edgeAlpha = smoothstep(0, .18, c.a)`), smooth outer-25% plane-reach fade, and applying Clear under surface Fresnel `R` (`sIn = saturate(s / max(1 - R, 1e-4))`) so shallow water keeps full reflections.

3. **Mirror camera state leaks and missing skip guards** — `WaterRuntime.cs:148-515` — **Fixed (`497326a9`)**
   - URP's `EndCameraRendering` fires after `context.Submit()` inside `SingleCameraRequest`, so `EndCamera`'s `cmd.SetGlobalFloat(MirrorId, 0)` was never submitted, leaking `_FfxuWaterMirror = 1` to non-main cameras (portraits, map, overlays) and `beginContextRendering` listeners.
   - `_mirrorData.renderShadows = false` skipped the shadow pass without clearing `_FfxuShadow`, so mirrored surfaces sampled stale main-camera shadows.
   - `BeforeRender()` did not skip when minimized (`!OnDemandRendering.willCurrentFrameRender`, B61/B69), playing movies (`MovieView.PictureVisible`), underwater (`UnderwaterRuntime.Sense.Under`, R8/B93), 0-pixel targets, or same-frame re-entry; set `_FfxuWaterPlane.y = 1` even if `SupportsRenderRequest` failed; missed same-room reloads (`MapParts` reference change); unhid non-owned renderers in `ShowMirrored()`; cached `Ssao()` across pipeline changes; and did not re-sync mid-frame F7 / UI changes after `LateUpdate`.
   - Fix: Set/restore `_FfxuWaterMirror`, `GL.invertCulling`, `_FfxuShadow`, and SSAO in `try/finally` around `SubmitRenderRequest`; reset `MirrorId = 0` and `SetInvertCulling(false)` for every non-mirror camera in `BeginCamera`; added all skip guards, `LiveLook.Changed` subscription, `_partsRef` tracking, `_hiddenMirrored` ownership tracking, pipeline-aware `Ssao()`, and texture unbinding before `_rt` destruction / in `OnDestroy()`.

### Medium

4. **Mixed water/land meshes dropped flat planes and union-AABB culling never skipped tiny slivers** — `WaterRules.cs`, `WaterRuntime.cs:227-255,391-402` — **Fixed (`48d602a7`)**
   - Three cached rooms (`bvyt09`, `dome07`, `mcyt02`) combine water and taller wall/prop submeshes on one renderer; `bvyt09` lost its mirror plane because whole-renderer bounds had `dy = 45 > 20`.
   - `Wanted()` checked only the union AABB against frustum planes and did not skip tiny on-screen water areas or empty gaps between disjoint sheets.
   - Fix: Added `WaterRules.TransformBounds` + per-submesh bounds extraction for mixed renderers, and zero-allocation clip-space Sutherland-Hodgman `WaterRules.ScreenCoverage` (`MinScreenCoverage = 0.002f`) over individual level sheets on the plane. Added 2 EditMode unit tests.

5. **Unclamped Water settings and CLI-pinned UI row mutation** — `UserSettings.cs:316`, `WaterRules.cs:46`, `OptionsPanel.cs:204` — **Fixed (`81688122`)**
   - Old `settings.json` files already load defaults (`Water = 2`, `WaterQuality = 1`) via `FromJsonOverwrite`, and Classic ignores both rows, but `UserSettings.Clamp()` did not clamp `Water`/`WaterQuality` and `OptionsPanel` still mutated `_prefs` when CLI-pinned (`--water=`/`--water-quality=`).
   - Fix: Added clamping in `UserSettings.Clamp()`, negative-safe modulo in `WaterRules.Next()`, CLI-pin guards in `OptionsPanel`, and an EditMode test.

### Low

6. **Self-test missed `_FfxuWaterMirror` leak check and printed `, F7` when F7 was skipped** — `WaterSelfTest.cs:158,213,251,311` — **Fixed (`23c228da`)**
   - Every implementer run passed `--look=remastered`, causing `F7 check skipped: the look is pinned`, yet PASS still reported `F7`. Also did not assert `_FfxuWaterMirror == 0`, did not re-check `MirroredHidden == MirroredParts` after F7 back, and dereferenced `world.CloseUp` without null guard in the `ClassicOnly` branch.
   - Fix: Guarded `world`, added `_FfxuWaterMirror` assertion, checked mirrored re-hide after F7 back, and only include `, F7` when F7 actually executed.
   - Note (doc inaccuracies, not fixed in `REPORT.md`): `REPORT.md:53` claimed `maca04` had no level plane and drew no mirror, contradicting its own `probe-maca04` log (`plane y -732.6, 924x924`, mirror `240/240`); `Water/README.md:43` claims `slik00` and `lchb18` never mirror, whereas both have level sea/harbour sheets alongside non-level domes.

## Room coverage survey (203 cached maps)

Surveyed all 203 unique cached map `.glb` files (198 local + 5 additional on `x-left`: `bjyt10`, `guad07`, `kino00_a`, `nagi05_b`, `nagi06`) using `WaterRules.FindPlane` + per-submesh mixed-mesh handling:
- **120** nothing (no water materials)
- **13** Clear-only (water materials with no level plane — sloped/falls/domes/vertical sheets; pre-fix was 14 before `bvyt09` gained its level submesh plane)
- **70** Mirror plane (including `kino00_a` at `y = -118.4, 2813x5155`; `cdsp00_a` selects its overhead surface `y = 266.2` and is skipped while underwater by `IsUnderwater` + eye-above-plane)
- All 23 rooms named in `Water/README.md`: 3 nothing (`maca00/02/03`), 2 Clear-only (`klyt01`, `lchb08`), 18 Mirror plane (`ptkl01/02/06/13/16`, `klyt00`, `bsil00`, `bsil01`, `lchb02`, `lchb05`, `mcyt00`, `maca04`, `bsil05_a`, `cdsp00_a`, `mtgz06`, `mtgz07`, `slik00`, `lchb18`).

## Verification

- **Compile (`tools/unity.sh check`)**: `FFXU compile ok` (before and after all fixes, including `WaterDepthCopy.shader`).
- **Filtered EditMode (`tools/unity.sh test EditMode "WaterRules|FallingWaterRules"`)**:
  - Before fixes: 18/18 passed (13 `WaterRulesTests`, 5 `FallingWaterRulesTests`).
  - After fixes (`a04a7b15`): **21/21 passed, 0 failed** (16 `WaterRulesTests`, 5 `FallingWaterRulesTests`).
- **Full EditMode (`tools/unity.sh test EditMode`, at `23c228da`)**: **1646 total, 1639 passed, 0 failed, 7 skipped** (clean on first run; `a04a7b15` touched only `WaterRuntime.cs`, `Water.hlsl`, and `WaterDepthCopy.shader` and re-passed `check` + `WaterRules|FallingWaterRules` 21/21).
- **Linux player build (`tools/unity.sh build linux64 --full`)**: `FFXU build linux64: Succeeded (0 errors)` at `a04a7b15`.
- **Classic sweep (`tools/xleft.sh sweep 7 15 27`)** at `a04a7b15`:
  - `7: PASS, checkpoint matched=True, mean=9.085, 26.2 s`
  - `15: PASS, checkpoint matched=True, mean=6.889, 30.3 s`
  - `27: PASS, checkpoint matched=True, mean=6.667, 26.2 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.889 / 9.085 (0–255).`
- **Live `--selftest-water` runs (unpinned look, F7 exercised)** at `a04a7b15`:
  - Save 71 Kilika dock (`ptkl01`, `1920x1080`, `x-boss`): `PASS (water: water: switch, F7, x1/x2/x4, pictures)` — `2 water material(s), plane y 4.1, 2575x2388`, `0.00 %` Classic-after-mirror diff, mirror `960x540`, `x1/x2/x4: 240/240` each. Visual inspection of `clear.png`, `clearer.png`, `reflections-planar-high.png`, `reflections-ssr.png`, and `view-floor-share.png` confirmed submerged dock pilings and underwater kelp clearly visible through the water and working SSR + planar reflections.
  - Besaid lagoon (`bsil00`, `--devsave=7`, `1920x1080`, `x-boss`): `PASS (water: water: switch, F7, x1/x2/x4, pictures)` — `2 water material(s), plane y -2.5, 3306x2978`, `0.00 %` Classic-after-mirror diff, mirror `960x540`, `x1: 240/240, x2: 225/225, x4: 210/210`. Visual inspection confirmed the hard dark beach shoreline edge is gone.
  - Luca harbour (`lchb05`, `--devsave=7 --water-warp=lchb05`, `1280x720`, `x-left`): `PASS (water: water: switch, F7, x1/x2/x4)` — `1 water material(s), plane y -22.0, 6422x6134`, `0.00 %` diff, mirror `640x360`, `x1: 238/238, x2: 240/240, x4: 238/238`.
  - Kilika woods river (`klyt00`, `--devsave=7 --water-warp=klyt00`, `1280x720`, `x-left`): `PASS (water: water: switch, F7, x1/x2/x4)` — `1 water material(s), plane y 11.5, 1053x1459`, `0.00 %` diff, `the game's mirrored parts 2 (hidden 2)`, F7 Classic restored and F7 Remastered re-hid both parts, `x1: 172/172, x2: 162/162, x4: 161/161`.
  - MSAA 4× + 70% FSR1 game upscaler (`--devsave=7 --aa=msaa4x --render-scale=0.7 --upscaler=fsr1 --upscale-game`, `1280x720`, `x-left`): `PASS (water: water: switch, F7, x1/x2/x4, pictures)` — `0.00 %` diff, mirror `640x360`, `x1: 239/239, x2: 240/240, x4: 239/239`; visual inspection of `clear.png` and `reflections-planar-high.png` clean (no scaling misalignment or MSAA depth glitches).
  - Underwater battle (`--selftest-underwater --devsave=7`, `cdsp00_a`, `1280x720`, `x-left`): `PASS (FFXU's look in place of the overlay: 638 frame(s): overlay in 638, left out in 638, drawn in 0, look at full strength in 638; sense battle)`.
- **Exclusive cost window on `x-left` (`--exclusive --size 2560x1440 --water-cost=4`, Kilika dock save 71, 1861×1024 Vulkan)** at `a04a7b15`:
  - `GPU during the run: others 0.6% on average, 1.1% at most (23:44:37 gnome-shell:1.1), over 55 samples; GPU busy 47% on average; shader clock 800-1475 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 31% at most`
  - `classic` (first, 1051 frames, mirror 0): main work mean `2.331` / p95 `3.927` / p99 `4.441` ms; render mean `0.860` / p95 `1.181` / p99 `1.256` ms; GPU mean `2.592` / p95 `2.983` / p99 `3.004` ms
  - `clear` (1056 frames, mirror 0, with `DepthCopyPass`): main work mean `2.328` / p95 `3.804` / p99 `4.159` ms; render mean `0.876` / p95 `1.185` / p99 `1.256` ms; GPU mean `2.622` / p95 `3.073` / p99 `3.081` ms (`+0.03` ms GPU over Classic)
  - `clearer` (1047 frames, mirror 0): main work mean `2.349` / p95 `3.893` / p99 `4.268` ms; render mean `0.877` / p95 `1.210` / p99 `1.305` ms; GPU mean `2.616` / p95 `3.077` / p99 `3.087` ms
  - `reflections-planar-high` (881 frames, mirror 881): main work mean `3.075` / p95 `4.659` / p99 `5.052` ms (`+0.77` ms vs Classic avg); render mean `1.192` / p95 `1.531` / p99 `1.662` ms (`+0.32` ms); GPU mean `3.101` / p95 `3.270` / p99 `3.279` ms (`+0.51` ms)
  - `reflections-planar-low` (872 frames, mirror 872): main work mean `3.055` / p95 `4.599` / p99 `4.978` ms; render mean `1.210` / p95 `1.577` / p99 `1.684` ms; GPU mean `3.094` / p95 `3.231` / p99 `3.237` ms
  - `reflections-ssr` (1058 frames, mirror 0): main work mean `2.318` / p95 `3.793` / p99 `4.240` ms; render mean `0.870` / p95 `1.176` / p99 `1.253` ms; GPU mean `2.621` / p95 `3.377` / p99 `3.386` ms
  - `reflections-planar-strong` (862 frames, mirror 862): main work mean `3.129` / p95 `4.682` / p99 `5.164` ms; render mean `1.224` / p95 `1.554` / p99 `1.803` ms; GPU mean `3.114` / p95 `3.272` / p99 `3.280` ms
  - `classic` (last, 1060 frames, mirror 0): main work mean `2.274` / p95 `3.819` / p99 `4.126` ms; render mean `0.880` / p95 `1.195` / p99 `1.272` ms; GPU mean `2.599` / p95 `2.980` / p99 `2.994` ms

## Follow-ups

1. **Refresh owner's choice gallery stills/clips (`~/served-html/ffxu/water/`)**: The gallery was captured before `a04a7b15` (empty `_CameraDepthTexture`) and `6febc802` (20× Clear depth sign bug + Besaid shoreline seam), so the gallery's `clear`, `clearer`, and `reflections-ssr` items did not yet show working Clear depth transmission or SSR, and Besaid's shoreline showed a dark polygon edge. Re-capture after review so the owner can judge real Clear / Clearer / SSR vs Classic.
2. **Opaque-deck occlusion culling (e.g. Luca Number 5 Dock `lchb05`)**: When the camera stands over an opaque dock with a huge harbour plane beneath it, screen-coverage tests pass even when the deck fully occludes the water (`lchb05` still draws the mirror). A GPU occlusion query or coarse depth visibility test would eliminate wasted mirror passes there.
3. **Low reflection quality saves little CPU**: Planar mirror cost is mostly scene submission (~0.7 ms main work) rather than fill rate, so Low (1/4 res) and High (1/2 res) currently measure almost identically; lowering shadow/LOD/culling distance on Low would give a real budget tier.
4. **Lua / mod API & README polish**: Expose `Water` / `WaterQuality` via Lua if desired alongside other graphics settings, and correct `Water/README.md:43` regarding `slik00` / `lchb18`.
5. **Memory/allocations audit**: Verified zero per-frame managed heap allocations in `WaterRuntime` (`Sync`, `BeforeRender`, `Wanted`, `RenderMirror`, `BeginCamera`, `DepthCopyPass`); `_mirror` culls to the mirrored frustum via `cam.cullingMatrix = proj * view`.
