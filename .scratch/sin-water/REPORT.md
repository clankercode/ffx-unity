ready 8513a56b8

# Lane B352 `sin-water`

## Cause

`sins00` (map 322, "Sin - Near Airship") has no 3D map model and no `PhyreWaterShader` / `FFXU/Classic/Water` material (nor do `sins03`–`sins07`; only `sins02` has 2 `PhyreWaterShader` sloping channel materials across y `-4.2..+5.1` import units). `sins00` is a 2D-only painted room (19 `PhyrePrerenderedShader` layers at z `200..4500`, 17 walk-mesh triangles around y `0`). Its dark rippled water and rolling beige clouds are 3D FXDR field effects (`fp/tex/trxtex_0..31`, drawn in `EffectRenderPasses.GeometryPass` at `AfterRenderingTransparents` with `ZTest LEqual` against `activeDepthTexture`).

In Remastered, `RebuiltRoom` drew the walk-mesh floor with `FfxuRoomFloor.shader`, whose `FloorDepth` (`UniversalForward`, `ZWrite On`) and `DepthOnly` (`ZWrite On`) passes wrote walk-mesh depth into `activeDepthTexture` before transparents and effects. Any FXDR effect at or below `y = 0` inside the walk-mesh polygon failed `ZTest LEqual`:
- **Scene 0 (`sins00_2`)**: depth-clipping the dark FXDR water and clouds inside the walk-mesh polygon exposed the bright painted sky (`scene0layer0`) and crisp Airship hull (`scene0layer1`) through a polygonal cutout — creating both harsh straight edges and a mirror-like bright patch.
- **Scene 1 (`sins00`)**: depth-clipping the rolling beige FXDR clouds below `y = 0` sliced straight polygonal edges around the dark water.

## Rule

Rebuilt 2D room floors never write into `activeDepthTexture` (or `DepthOnly`), so `activeDepthTexture` matches Classic for all FXDR field effects and transparents:
- `FfxuRoomFloor.shader`: removed `FloorDepth` and `DepthOnly`; kept `FloorShadow` (`SRPDefaultUnlit`, `ZWrite Off`, `ZTest LEqual`, `Offset 1, 1`, Stencil Ref 64) and `DepthNormals`.
- `GroundShadowRule.ProjectionTargets` + `RebuiltRoom.TryGetActiveFloor` + `FfxuGroundShadow.shader` pass `"GroundShadowFloor"` + `GroundShadowView`: when ground-shadow blobs draw in a rebuilt 2D room (Shadows Off / fallback), they project directly onto the active walk-mesh floor (`ZTest LEqual`, `ZWrite Off`, `Offset 1, 1`, character stencil bit 128 rejected, `_FfxuRoomPainting` clipped, soft skirt fade) without requiring floor depth in `activeDepthTexture`. Hybrid 3D+2D rooms still draw depth-reconstructed boxes onto 3D geometry.
- Updated `Runtime/Look/Water/README.md` (`sins00`–`sins07` + fixed rebuilt rooms) and `Runtime/Rooms3D/README.md`.

## Census (all 78 rebuilt 2D rooms, `--devsave=108 --hide-actors --selftest-rooms-3d`, rebuilt vs flat)

12 rebuilt 2D rooms had walk-mesh depth clipping of floor FXDR effects and all 12 dropped to noise (`0.0001`–`0.0183`, residual `~0.01` is the 30×26 px animated corner chocobo icon; zero regressions across all 78 rooms; `.scratch/sin-water/after/census-78-comparison.txt`):
- `sins00` (322): `12.3016 -> 0.0001` (`share8 31.74% -> 0.000%`)
- `mtgz03` (309): `5.5739 -> 0.0111` (`share8 18.90% -> 0.031%`)
- `znkd12` (370): `2.2987 -> 0.0145` (`share8 7.32% -> 0.038%`)
- `znkd13` (371): `0.5974 -> 0.0104` (`share8 3.61% -> 0.034%`)
- `bvyt04` (182): `0.3318 -> 0.0089` (`share8 1.62% -> 0.026%`)
- `azit07` (275): `0.2004 -> 0.1089` (`share8 0.37% -> 0.042%`)
- `djyt05` (161): `0.1040 -> 0.0152`
- `bvyt03` (181): `0.0909 -> 0.0120` (`share8 0.29% -> 0.029%`)
- `azit00` (276): `0.0714 -> 0.0086` (`share8 0.28% -> 0.024%`)
- `azit05` (303): `0.0525 -> 0.0102`
- `bvyt02` (180): `0.0482 -> 0.0183`
- `bvyt01` (305): `0.0300 -> 0.0178`

The 5 other rooms with `mean > 0.05` (`azit06`, `guad03`, `bsvr06`, `mcyt04`, `bsyt04`) are unchanged frame-to-frame room particle/candle animation noise.

## Checks & Tests

- **Fail first** (before fix, `.scratch/unity-EditMode.zjED6fFP.xml`): `tools/unity.sh test EditMode "WaterRulesTests|Rooms3DTests|GroundShadowRuleTests"` -> 68 total, 65 passed, **3 failed** (`RebuiltTwoDRoomFloorNeverWritesDepthOverFxdrWaterEffects`, `RebuiltRoomFloorMaterialNeverWritesActiveDepth`, `GroundShadowShaderProvidesDirectRebuiltFloorPass`).
- **Pass after** (`.scratch/unity-EditMode.pwi2Kpcn.xml`): `tools/unity.sh check` (`FFXU compile ok`); `tools/unity.sh test EditMode "Water|FallingWater|Underwater|Rooms3D|GroundShadow"` -> **183/183 passed** (0 failed, 0 skipped).
- **Room-shadow self-test** on `sins00` (`20261215-005227-2579115.log`): exit 0 (`high-ao`, `low-ao`, `off-blob`, `classic` all clean).
- **Sweep** (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water tools/xleft.sh --host x-left sweep 7 15 27`): **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff `6.895 / 9.258` (`7: 9.258`, `15: 6.895`, `27: 6.681`).
- **Privacy**: `python3 -I tools/check-privacy.py` -> `privacy: clean`.
- **Box cleanup**: `tools/xleft.sh --host x-left clean --all` -> removed `/data/shared/ffxu-runs/sin-water` (3.0G).

## Pictures (all inspected)

- `sins00` Scene 0 (low camera, save sphere): BEFORE `.scratch/sin-water/before/sins00-scene0-rebuilt.jpg` (polygonal sky/Airship cutout); AFTER `.scratch/sin-water/after/322-sins00-look-rebuilt.jpg` (Remastered Shadows High + SSAO, soft cast shadow, intact water & clouds) and `.scratch/sin-water/after/322-sins00-rebuilt.jpg` (Shadows Off); Classic/flat `.scratch/sin-water/after/322-sins00-look-flat.jpg`.
- `sins00` Scene 1 (overhead camera, walked to `(139.4, -85.3)`): BEFORE owner report `2026-12-14_2143_sins00/screenshot.png`; AFTER `.scratch/sin-water/after/322-s1-sins00-look-rebuilt.jpg` (`diff mean=0.0001`, `look mean=0.0002`, `share8=0.00000`, soft billowing cloud edges); Classic/flat `.scratch/sin-water/after/322-s1-sins00-look-flat.jpg`.
- Other fixed rebuilt 2D rooms: `mtgz03` (`.scratch/sin-water/before/mtgz03-rebuilt.jpg` -> `.scratch/sin-water/after/309-mtgz03-rebuilt.jpg`, blue Fayth ice/water glow restored), `znkd12` (`.scratch/sin-water/after/370-znkd12-rebuilt.jpg`), `kami01` Shadows Off blob (`263-kami01-rebuilt.jpg`) & Shadows High (`263-kami01-look-rebuilt.jpg`).
- Other water rooms (no regression): `bsil00` (`.scratch/sin-water/after/bsil00-remastered.png` vs `bsil00-classic.png`, 0.00% classic diff after mirror) and `bsil01` (`.scratch/sin-water/after/bsil01-remastered.png` vs `bsil01-classic.png`, 0.00% classic diff after mirror); `ptkl01` (`ptkl01-remastered.png`, 0.00% classic diff after mirror).

## GPU cost in `sins00` (x-left `--exclusive`, 1861×1024 Vulkan, 8 s/segment)

- **Before** (`20261215-002059-1609315.log`):
  - `GPU during the run: others 0.5% on average, 1.1% at most (00:21:34 gnome-shell:1.1), over 18 samples; GPU busy 50% on average; shader clock 800-1640 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 23% at most`
  - Rebuilt seg 1/2: GPU mean/p95 `1.498 / 1.642 ms` and `1.510 / 1.642 ms`; main work `2.038 / 2.260 ms` and `2.056 / 2.316 ms`. Flat: GPU `1.537 / 1.942 ms` and `1.546 / 1.942 ms`.
- **After** (`20261215-020025-206190.log`):
  - `GPU during the run: others 0.5% on average, 1.1% at most (02:00:59 gnome-shell:1.1), over 18 samples; GPU busy 51% on average; shader clock 800-1335 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 20% at most`
  - Rebuilt seg 1/2: GPU mean/p95 `1.526 / 1.710 ms` and `1.502 / 1.708 ms`; main work `2.057 / 2.338 ms` and `2.040 / 2.300 ms`. Flat: GPU `1.561 / 1.944 ms` and `1.519 / 1.942 ms`.
- Essentially unchanged (`~+0.01 ms` mean GPU, within shader-clock variance, still ~0.23 ms lower p95 GPU than flat).

## Lua & Leftovers

- **Lua**: no new Lua API surface (shader/rendering fix only).
- **Leftovers**: none (`sins02`'s sloping waterfall meshes are a separate 3D water class unaffected by `sins00`'s bug and documented in `Runtime/Look/Water/README.md`).

## Owner check

Load Sin - Near Airship (`sins00`) in Remastered, compare both the low save-sphere view and the overhead view after walking forward onto Sin's back against Classic (F7): confirm the dark water and misty rolling clouds blend seamlessly with no harsh polygonal edges and no bright sky/Airship mirror cutout, and that Tidus still casts a soft shadow on the deck under both Shadows High and Shadows Off.
