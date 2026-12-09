ready f3aaa3a9

# B164 water-edges Report

Fixes the three owner-reported edge cases as general classes, merged with `ffxu-dev` (`185ff896`):
1. Remastered open-sea water reflections extending seamlessly to the horizon across outer sea cylinders/bowls.
2. 2D painted rooms never allowing 3D scenery, water, flora, or field effects to draw over or occlude `RoomSideFill` at ultrawide aspects (while characters remain unclipped).
3. UI prerender 2D overlays (such as the S.S. Winno / S.S. Liki Spira route travel map) drawing in both Classic and Remastered looks with live per-layer transform/alpha and borderless route-map place names aligned to the 16:9 painting rect.

---

## Case 1: Remastered water horizon edge (`2026-12-08_1856_swin02`, `_1856_swin02_2`)

### Cause
Open-sea rooms (`swin02`, `slik00`, `bsil00`, `lchb01/02`, `ptkl02/06/13/16`, `cdsp02`, `bsil05_a`) split their ocean into a level inner `PhyreWaterShader` disk (`Surface.Level == true`) and a vertical or curved outer `PhyreWaterShader` cylinder/bowl (`Surface.Level == false`) that runs to the horizon. Previously:
- `Water.hlsl` only drew planar reflections within `PlaneReach` (`8` world units) of `plane.Height`, so the outer cylinder dropped immediately to Classic water.
- `WaterRules.FeatheredBounds` feathered the inner disk's reflection share to `0` over its outer margin because non-level water existed past it, creating a visible ring/sphere around the boat.
- Outer cylinder normals are nearly horizontal (`n.y ≈ 0`), raw eye depth jumps across the disk-to-cylinder seam, and `mode == 1` (`SrcAlpha / OneMinusSrcAlpha`) layers multiplied reflection alpha inconsistently across overlapping inner/outer sea sheets.

### Fix
- **`WaterRules.cs`**: Added `IsOuterSea(Surface, Plane)` (identifies outer open-sea cylinders/bowls while excluding elevated pools, waterfalls, and sky domes), `OuterSeaPlaneDepth` (virtual ray-plane depth at `y = plane.Height`), `OuterSeaHorizonFade` (smooth fade to `0` at eye level `v.y = 0`), `BlendAlphaWater` (exact energy-conserving `SrcAlpha / OneMinusSrcAlpha` layer blend), and `FeatheredBounds(Plane, IReadOnlyList<Surface>)` (excludes outer sea surrounds so inner sea disks never feather against an outer sea).
- **`WaterRuntime.cs`**: Classifies outer-sea renderers per room, tags them with `_WaterOuterSea` via `MaterialPropertyBlock` (cleared in Classic / `ClearRoom`), and includes their XZ bounds in mirror culling and visibility areas.
- **`Water.hlsl` / `ClassicWater.shader` / `ClassicSurface.hlsl`**: Reuses the existing planar mirror RT (zero extra cameras or render targets) on `_WaterOuterSea` fragments by evaluating Fresnel, camera-aligned wave ripple, `DistanceFade`, and `farWave` on the virtual horizontal sea plane (`effFlatN = (0,1,0)`, continuous `effDepth`), skipping Clear floor transmission on outer sea, fixing `mode == 1` compositing (`P = Rbase * a * mirror + (1 - Rbase) * P`, keeping `a` unchanged), and blending the `view-reflection-share` diagnostic for `mode == 1`.

### Open-sea rooms checked (on `x-left`)
- **`swin02`** (S.S. Winno - Deck, map 94): Classic + Remastered at 1861×1024 and 1680×720 (21:9), two deck cameras + `view-reflection-share.png` — completely smooth reflection share and night ocean to the horizon, zero circle/band.
- **`slik00`** (S.S. Liki - Deck, map 301): deck view and open-sea horizon camera + `view-reflection-share.png` — seamless cloud reflections all the way to the horizon across inner disk and outer cylinder.
- **`lchb02`** (Luca - Number 2 Dock, map 86): Classic + Remastered — smooth harbour-to-horizon water.
- **`bsil00`** (Besaid - Beach, `--devsave=7`): Classic + Remastered + exclusive GPU cost benchmark — turquoise lagoon transitions cleanly into outer sea with no seam.

### Water cost (`bsil00`, `--devsave=7`, 1861×1024 Vulkan, `x-left --exclusive`, 4s/option)

| Build | Option | Main work (ms) mean / p95 / p99 | Render (ms) mean / p95 / p99 | GPU (ms) mean / p95 / p99 | Delta vs Classic (main / GPU) |
|---|---|---|---|---|---|
| Before (`ba0f3c87`) | Classic (avg 1st/last) | 2.764 / 5.099 / 6.302 | 0.930 / 1.288 / 1.744 | 2.777 / 4.562 / 4.992 | — |
| Before (`ba0f3c87`) | Planar High | 3.571 / 5.432 / 6.157 | 1.213 / 1.621 / 2.061 | 3.263 / 5.104 / 5.288 | +0.808 / +0.487 |
| After (`d5810bc8`) | Classic (avg 1st/last) | 2.183 / 4.064 / 4.562 | 0.923 / 1.291 / 1.542 | 2.531 / 3.141 / 4.179 | — |
| After (`d5810bc8`) | Planar High | 2.738 / 4.519 / 4.872 | 1.260 / 1.640 / 1.833 | 3.009 / 4.509 / 5.213 | **+0.556 / +0.479** |

- Before `GPU during the run:` `others 5.3% on average, 12.0% at most (22:14:37 FFXUnity.x86_64:11.6,gnome-shell:0.4), over 34 samples; GPU busy 47% on average; shader clock 800-2020 MHz, memory clock 500-875 MHz; box CPU busy 48% on average, 54% at most`
- After `GPU during the run:` `others 0.4% on average, 1.4% at most (12:58:21 gnome-shell:1.4), over 32 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 30% on average, 48% at most`
- Logs: `.scratch/water-edges/cost-before.txt`, `.scratch/water-edges/cost-after.txt`.

---

## Case 2: 2D rooms never show 3D scenery past the painting (`2026-12-08_1730_ptkl18`)

### Cause
`RoomSideFill` draws at `BeforeRenderingTransparents` at far depth (`ZTest LEqual`, `ZWrite Off`). Any 3D geometry extending past the 16:9 painting rect at 21:9 either occluded the fill via depth (opaque 3D sky/scenery/water in `3d+2d` rooms such as `lchb10`, `lchb09`) or drew on top of it at transparent/effect queues (3D FXDR field effects such as the water strip in `ptkl18` and `ptkl17` rendered by `ClassicEffect.shader`).

### Fix
- Added `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl`: clips non-character fragments outside `_FfxuSceneryBounds` (using NDC derived from `GetNormalizedScreenSpaceUV(positionCS)`, inactive when `y <= x || w <= z`, and bypassed during water mirror capture `_FfxuWaterMirror > 0.5`).
- Wired `RoomSceneryClip` into `SeeThrough.hlsl` (covers `ClassicMap`, `ClassicWater`, `FoliageMap`, `FloraMossMap`, `FloraPathMap`, `FloraVine` across Forward/DepthOnly/DepthNormals while excluding `FFX_CHARACTER`, `FFX_LAYER`, `FFX_PROJECTEDLAYER`, `FFXU_SHADOW_CASTER`), plus `ClassicEffect.shader`, `FfxuFallingWater.shader`, `FfxuRemasterFire.shader`, `FfxuPyreSmoke.shader`, `FfxuFootprint.shader`, and GPU flora shaders (`FoliageGrass`, `FloraBush`, `FloraCover`, `FloraDetail`, `FloraJointPlant`, `FloraUnderwater`). Characters (`FFX_CHARACTER`) are never clipped so actors may still walk across the side fill.
- **`MapLayers.cs`**: Sets `_FfxuSceneryBounds` to the exact active painting NDC rect whenever `ShouldShowSideFill` is true, and resets it to `Vector4.zero` whenever inactive, disposed, or in UI prerender overlay mode.

### 21:9 2D-room census (`.scratch/water-edges/census-21x9.txt`)
- **78 rebuilt 2D rooms total:** 28 `3d+2d` rooms (with 3D map model) and 50 2D-only rooms.
- **18 / 28 `3d+2d` rooms** have 3D map triangles wider than the 16:9 painting (`|ndc.x| > 0.7619`) at 21:9: `genk02`, `genk04`, `genk05`, `genk06`, `genk11`, `genk12`, `genk13`, `hiku00`, `hiku20`, `lchb09`, `lchb10` (3D `PhyreWaterShader` ocean + sky wider than 16:9), `lchb12`, `luca04`, `luca08`, `mtgz03`, `slik04`, `swin04`, `zkrn03`. (10 with 0 wider tris: `azit00`, `kami02`, `kami04`, `slik03`, `slik07`, `slik08`, `swin03`, `swin07`, `swin08`, `swin09`.)
- **45 / 50 2D-only rooms** (plus 17 / 28 `3d+2d` rooms) have `fp/tex` 3D FXDR field effects (including `ptkl18` map 294 and `ptkl17` map 293, where the leaking blue water was a 3D FXDR effect).
- **Four rooms pictured before/after at 21:9** (rebuilt/Remastered and flat/Classic): `ptkl18` (294), `ptkl17` (293), `lchb10` (170), and `lchb09` (157); plus `ptkl18` and `lchb10` at 16:9. All four show clean sidebars with zero 3D water, sky, or FXDR leakage.

---

## Case 3: Boat travel scene (`2026-12-08_1841_swin02`, Story 370, Event `sw/swin0200`)

### What the game draws
In `swin02` (and `slik00` and other UI prerender overlay rooms), FFX draws a 7-layer translucent 2D Spira route map (`scene0layer0..6`: zoomed map, 6× zooming world map, moving boat icon, Besaid→Kilika route, 12-frame animated Kilika→Luca route, 3-frame pulsing dot) through `PhyreScene_DrawUIPrerenderScene` (`g_PhyreScene + 0x93d == 1`) on top of the 3D sailing boat, together with borderless `Kind 1` (`yiWindowDrawPop`) place-name labels ("Besaid", "Kilika Port", "Luca").

### Cause
- `ffx-state` mapped `PhyreScene + 0x93d` to `layers.off` (`drawn = loaded && !off`), suppressing all 7 map layers whenever UI prerender mode was active.
- The overlay layers had tiny `z` (`0.01..0.05`) that got near-clipped, used alpha-test/ATC (`_AlphaThreshold = 0.5`) that punched out translucent map art, and lacked runtime per-layer alpha and `PMeshInstance` scale/offset transforms from native memory.
- Place-name labels were placed in FFXU's dialogue coordinates rather than the centered 16:9 painting rect, and originally drew inside teal panel boxes.

### Fix
- **Native (`native/ffx-unity-core/src/layer_state.rs`, `abi/layer_state.rs`, `game.rs`, `native/include/ffx_unity_classic.h`)**: Exports `ffxu_layer_states(game, update, out)` reading `g_PhyreScene` UI prerender flags (`+0x93c`, `+0x93d`, `+0x1195`, `+0x10dcc`, `MOVIE_FADING`), each layer's live `PMeshInstance` pixel transform `(sx, sy, tx, ty)`, and `YN_MAP_SYSTEM -> map -> rcbgScene -> layers[id] + 0x43` runtime alpha (`/ 128.0`).
- **Unity (`FfxGame.LayerStates.cs`, `MapLayers.cs`, `ClassicMaterials.cs`, `ClassicLayer.shader`, `ClassicSurface.hlsl`)**: Draws UI prerender overlay layers on top of the 3D world (queue `3900 + i`, `ZTest Always`, `ZWrite Off`, `_AlphaThreshold = 0`, safe clip `z = 0.5`, unsqueezed `LayerWindowUiOverlay`, per-layer `_LayerTransform` & `_LayerAlpha` via `MaterialPropertyBlock`), never activates `RoomSideFill` or `_FfxuSceneryBounds` for UI overlays, and breaks depth ties by layer `Id`.
- **Labels (`MessageView.cs`)**: Integrates cleanly with B154's `SetBare` (no teal plate in either look; soft feathered contrast band in Remastered, bare outlined text in Classic) and adds `IsBorderlessLabel` + `AnchorBorderless` so non-blitzball route-map place names stay locked to the centered 16:9 map overlay at both 16:9 and 21:9.

---

## Pictures (all under `.scratch/water-edges/`, untracked)

- **Bug 1 (`swin02` + open-sea rooms):**
  - Before: `.scratch/water-edges/before/swin02-before-{classic,rem}-cam{1,2}.png`
  - After (1861×1024 & 21:9 1680×720, Classic & Remastered + reflection share):
    - `.scratch/water-edges/after/swin02-after/{classic,reflections-planar-high,classic-cam2,reflections-planar-high-cam2,view-reflection-share}.png`
    - `.scratch/water-edges/after/swin02-after-21x9/{classic,reflections-planar-high,view-reflection-share}.png`
    - `.scratch/water-edges/after/slik00-horizon/{classic,reflections-planar-high,view-reflection-share}.png`
    - `.scratch/water-edges/after/slik00-after/{classic,reflections-planar-high}.png`
    - `.scratch/water-edges/after/lchb02-after/{classic,reflections-planar-high}.png`
    - `.scratch/water-edges/after/bsil00-after/{classic,reflections-planar-high}.png`
- **Bug 2 (2D rooms at 21:9 & 16:9, rebuilt/Remastered and flat/Classic):**
  - Before: `.scratch/water-edges/before/ptkl18-before-rem-{16x9,21x9}.png`, `.scratch/water-edges/before/rooms-before-21x9/{294-ptkl18,293-ptkl17,170-lchb10,157-lchb09}-{rebuilt,flat}.jpg`
  - After: `.scratch/water-edges/after/rooms-after-21x9/{294-ptkl18,293-ptkl17,170-lchb10,157-lchb09}-{rebuilt,flat}.jpg`, `.scratch/water-edges/after/rooms-after-16x9/{294-ptkl18,170-lchb10}-{rebuilt,flat}.jpg`
- **Bug 3 (`swin02` boat travel scene, 16:9 & 21:9, Remastered & Classic):**
  - Before: `.scratch/water-edges/before/swin02-travel-before/watch-map-01.png`
  - After: `.scratch/water-edges/after/swin02-travel-{rem,classic}-{16x9,21x9}/f0299.png`

---

## Tests & Verification

- `tools/unity.sh check` — **PASS** (`FFXU compile ok` after final merge with `ffxu-dev` `185ff896`).
- `tools/unity.sh test EditMode "MessageText|MessageView|Water|FallingWater|RoomAspect|Viewport|MapLayers"` — **152/152 passed, 0 failed**, including new tests:
  - `WaterRulesTests`: `OuterSeaSurroundClassificationMatchesOpenSeaRoomsAndExcludesPoolsAndDomes`, `OuterSeaPlaneDepthAndAlphaBlendAreContinuousAcrossInnerDiskAndOuterCylinder`
  - `RoomAspectTests`: `SceneryClipBoundsMatchSideFillAndExcludeUiOverlaysAndInactiveRooms`, `FillVsSceneryShaderRuleClipsSceneryAndEffectsWhilePreservingCharacters`
  - `MapLayersTests`: UI prerender draw-state, 16:9 unsqueezed overlay window, borderless label predicate & 16:9/21:9 painting-rect anchor tests
- `cd native && ../tools/capped.sh cargo test -p ffx-unity-core --lib layer_state` — **2/2 passed, 0 failed**.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-edges tools/xleft.sh --host x-left sweep 7 15 27` — **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255** (7: 9.556, 15: 6.896, 27: 6.669; median 6.896 / worst 9.556).
- **Lua note:** No Lua API surface was altered; existing Lua water, layer, and message bindings remain compatible.
- **Cleanup:** Both `x-left` and `x-boss` run folders and all owner save copies removed via `tools/xleft.sh --host <box> clean --all`.

---

## Files Changed (36 files vs `ffxu-dev`)

- Native: `native/ffx-unity-core/src/layer_state.rs`, `native/ffx-unity-core/src/abi/layer_state.rs`, `native/ffx-unity-core/src/abi/mod.rs`, `native/ffx-unity-core/src/game.rs`, `native/ffx-unity-core/src/lib.rs`, `native/include/ffx_unity_classic.h`
- Water: `unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/{WaterRules.cs,WaterRuntime.cs,Water.hlsl,README.md}`, `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/Resources/ClassicWater.shader`
- 2D room scenery clip: `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/{RoomSceneryClip.hlsl,SeeThrough.hlsl,ClassicSurface.hlsl}`, `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/Resources/ClassicEffect.shader`, `unity/FFXUnity/Assets/FFXU/Runtime/Look/FallingWater/Resources/FfxuFallingWater.shader`, `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/Resources/FfxuRemasterFire.shader`, `unity/FFXUnity/Assets/FFXU/Effects/Resources/{FfxuFootprint.shader,FfxuPyreSmoke.shader}`, `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/Resources/FoliageGrass.shader`, `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/Resources/{FloraBush,FloraCover,FloraDetail,FloraJointPlant,FloraUnderwater}.shader`
- UI prerender overlays & labels: `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.LayerStates.cs`, `unity/FFXUnity/Assets/FFXU/Runtime/{MapLayers.cs,ClassicMaterials.cs}`, `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/Resources/ClassicLayer.shader`, `unity/FFXUnity/Assets/FFXU/Runtime/UI/MessageView.cs`
- Tests: `unity/FFXUnity/Assets/FFXU/Tests/EditMode/{WaterRulesTests.cs,RoomAspectTests.cs,MapLayersTests.cs}`

---

## Owner Check

- **S.S. Winno (`swin02`) / S.S. Liki (`slik00`) / Besaid Beach (`bsil00`) / Luca Harbour (`lchb02`) in Remastered:** Look out toward the horizon from the deck and shore; water reflections and wave shading should run smoothly all the way to the horizon with no circle or sphere edge around the boat, and F7 Classic should still match the game.
- **2D rooms at 21:9 (`ptkl18` Kilika house, `ptkl17`, `lchb10`, `lchb09`):** Resize to 21:9 in both Remastered and Classic; the darkened sidebars should stay clean with no 3D water, sky, or effects leaking into the margins, while characters can still walk across the edges normally.
- **S.S. Winno travel cutscene (`swin02`, Story 370):** Watch the boat departure at both 16:9 and 21:9 in Remastered and Classic; the translucent Spira parchment map should fade in and zoom over the boat with the animated blue dotted route, moving boat icon, and borderless "Besaid", "Kilika Port", and "Luca" labels aligned to the map (no teal boxes).
