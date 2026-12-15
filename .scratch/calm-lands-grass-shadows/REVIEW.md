land
reviewed head 04bd15496

# Review: B401 calm-lands-grass-shadows

Merged `ffxu-dev` (`ae1f76f3b`, 63 commits; rebuilt and installed `libffx_unity_core.so`), audited the class selection across 224 3D maps, reviewed the shader and runtime caster split, fixed five defects in separate commits with fail-first EditMode tests, and verified live on `x-boss` and `x-left`.

## Findings

1. **`IsCutSurface` accepted non-Add blend ops (`Subtract` / `ReverseSubtract`).** Subtractive cut blends are darkening overlays, not opaque-like cut surfaces. Fixed in `ed16e9be1`.
2. **Two-sided plant shadow caster bias on back-facing cards.** `FFXU/Foliage/Map`'s `ShadowCaster` pass is `Cull Off`, so cards whose vertex normals face away from `_LightDirection` got pushed toward the sun by URP's negative normal bias, cancelling depth bias. Fixed in `cdef66c7c` by flipping `castNormal` toward `_LightDirection` before `FfxuShadowCasterClip`.
3. **`DrawPlantShadows` lacked legacy-flag, sky, bone-skinning, and `MaterialPropertyBlock` guards.**
   - `--shadows-legacy-plants` did not stop `DrawPlantShadows` for solid-material plant submeshes inside room-sized parts.
   - `IsSky` parts and genuinely bone-skinned `SkinnedMeshRenderer`s were not filtered, and per-renderer `MaterialPropertyBlock`s (UV scroll/morph/`HiddenParts`) were not forwarded.
   - Fixed in `7ff26c5e2` using a single cached `MaterialPropertyBlock` (zero per-frame allocations).
   - **Follow-up caught in live review:** glTFast creates a `SkinnedMeshRenderer` with zero bones for any map mesh that has vertex morph targets (4 of 6 tuft parts in `nagi00`, 99 of 111 plant submeshes in `mihn04`). Checking `s.Skin != null` dropped those casters (`2/6` in `nagi00`, `12/111` in `mihn04`). Refined in `d6f48a43c` to cache `Swap.HasBones` once on room load (`skin.bones.Length > 0 || mesh.bindposeCount > 0`) so morph-only map plants cast (`6/6` in `nagi00`, `111/111` in `mihn04`) while genuinely bone-skinned renderers are skipped with zero per-frame allocations.
4. **Far/sky-class and self-lit emissive cut surfaces took shadows.** The 224-map census found 1,520 `IsCutSurface` materials across 135 rooms (all `TransparentNoMSAA` + `BlendOp.Add`; 0 `postTransparent`, 0 `MaterialColour.a < 0.99`, 0 hybrid 2D+3D rooms flipping `Has3DFloorReceiver`), of which 132 were far/sky-class (`dobjKind == 1`, `renderQueue` 2600..3099: `znkd03`/`znkd14` skies, `ptkl01`, `lchb06/07`, `sins06/07`) and 20 were emissive neon billboards/lights (`_Emissiveness` 0.50..1.0 in `znkd03/07/08/09/14`, which `ClassicSurface.hlsl` multiplies by `FfxuMapShadow`). Fixed in `04bd15496`.
5. **Class boundaries and runtime checks passed:**
   - Water (`ClassicWater`), 2D layers (`ClassicLayer`), effects (`EffectDrawView`), fire (`Look/Fire`), and UI Toolkit cannot receive shadow (`_ShadowReceive` unused or not `kind == "map"`).
   - Plants receive with `c.normal = float3(0, 1, 0)` and dim translucency glow by `FfxuSunVisible`; verified no black cards, double-darkening, or lost lit glow across day (`nagi00`, `mihn04`), sunset (`ptkl01`), night (`mcfr00`), and cave/interior (`mtgz06`, `mcyt00`).
   - Oversize casters (`nagi00` ~260 u tuft parts, 6/6 submeshes) cast per piece via `DrawPlantShadows`, built on room load only, zero per-frame allocations, respecting `ShadowSettings.On`, `LiveLook.Classic`, B149 `ShadowView.FallbackActive`, and URP shadow distance; `owner` vs `owner_shift` confirms no shadow pop, acne, or peter-panning.
   - Classic is untouched (`nagi00` `owner-classic` 0/921,600 changed pixels, mean `0.000/255`, max `0/255`; sweep `7 15 27` 3/3 PASS).

## Fixes

- `ae1f76f3b` — `Merge branch 'ffxu-dev' into lane/calm-lands-grass-shadows`
- `ed16e9be1` — `lane(calm-lands-grass-shadows): require BlendOp.Add in IsCutSurface` (`NonAddBlendOpCutMaterialsNeitherReceiveNorCast`, fail-first verified)
- `cdef66c7c` — `lane(calm-lands-grass-shadows): flip back-facing plant caster normal` (`TwoSidedPlantCasterFlipsBackFacingNormalTowardLight`, fail-first verified)
- `7ff26c5e2` — `lane(calm-lands-grass-shadows): guard DrawPlantShadows` (`DrawPlantShadowsRespectsLegacySkySkinAndPropertyBlock`, fail-first verified)
- `d6f48a43c` — `lane(calm-lands-grass-shadows): cast morph-only SkinnedMeshRenderer plants` (`MorphTargetOnlySkinnedPlantStillCastsAlone`, fail-first verified)
- `04bd15496` — `lane(calm-lands-grass-shadows): skip far sky and emissive in IsCutSurface` (`FarSkyAndEmissiveCutMaterialsNeitherReceiveNorCast`, fail-first verified)

## Checks (at `04bd15496`)

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Foliage|Flora|Shadow|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: **216/216 passed** (0 failed, 0 skipped, 0 inconclusive).
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update match, 3/3 within 12/255, median / worst mean RGB difference **6.889 / 9.263** (`bsil00` 9.263, `klyt00` 6.889, `lchb00` 6.681).
- Live player runs (before/after across `nagi00` 20° & 65°, `mihn04`, `hiku08`, `mcyt00`, `maca03`, `zkrn00`, `ptkl01`, `mtgz06`, `mcfr00`, plus `mihn04` exclusive cost): all exit 0; `tools/log-scan.py` reported 0 exception/error lines on every log.

## Cost (`x-left --exclusive`, `mihn04` devsave 37, 1861×1024, 4 s × 2 rounds/phase)

Heaviest added-caster room from the census: **0 → 111** plant submeshes cast alone (78 plant parts, 6,592 plant triangles, 41 cut materials).

- **Before (`--shadows-legacy-plants`, 0 plant casters):**
  - `GPU during the run: others 0.5% on average, 1.0% at most (00:33:19 gnome-shell:1.0), over 29 samples; GPU busy 60% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 29% at most`
  - `r6`: main-work `3.110 ms` (p95 `4.556`), render `1.022 ms` (p95 `1.373`), GPU `3.676 ms` (p95 `5.379`)
  - `+detail` (full Remastered): main-work `3.423 ms` (p95 `5.047`), render `1.693 ms` (p95 `2.347`), GPU `4.389 ms` (p95 `6.535`)
- **After (111 plant submeshes cast alone):**
  - `GPU during the run: others 0.5% on average, 1.1% at most (00:34:34 gnome-shell:1.1), over 29 samples; GPU busy 60% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 29% at most`
  - `r6`: main-work `3.259 ms` (p95 `4.654`), render `1.090 ms` (p95 `1.427`), GPU `3.832 ms` (p95 `5.627`)
  - `+detail` (full Remastered): main-work `3.635 ms` (p95 `5.307`), render `1.711 ms` (p95 `2.355`), GPU `4.533 ms` (p95 `6.855`)
- **Delta (111 added casters):**
  - `r6`: main-work `+0.149 ms` (p95 `+0.098`), render `+0.068 ms` (p95 `+0.054`), GPU `+0.156 ms` (p95 `+0.248`).
  - `+detail`: main-work `+0.212 ms` (p95 `+0.260`), render `+0.018 ms` (p95 `+0.008`), GPU `+0.144 ms` (p95 `+0.320`).

## Stills (left = before `--shadows-legacy-plants`, right = after)

Under `.scratch/calm-lands-grass-shadows/review-pics/`:
- Calm Lands `nagi00` sun 20° (6/6 plant casters):
  - `cmp-nagi00-low-00-map-nagi-nagi00-owner-remastered.png`
  - `cmp-nagi00-low-00-map-nagi-nagi00-owner_shift-remastered.png`
  - `cmp-nagi00-low-00-map-nagi-nagi00-lead-remastered.png`
  - `cmp-nagi00-low-00-map-nagi-nagi00-side-remastered.png`
  - `cmp-nagi00-low-00-map-nagi-nagi00-foliage.png`
- Calm Lands `nagi00` sun 65° (6/6 plant casters):
  - `cmp-nagi00-high-00-map-nagi-nagi00-owner-remastered.png`
  - `cmp-nagi00-high-00-map-nagi-nagi00-owner_shift-remastered.png`
  - `cmp-nagi00-high-00-map-nagi-nagi00-lead-remastered.png`
  - `cmp-nagi00-high-00-map-nagi-nagi00-side-remastered.png`
  - `cmp-nagi00-high-00-map-nagi-nagi00-foliage.png`
- Mi'ihen Highroad `mihn04` (111/111 plant casters):
  - `cmp-mihn04-00-map-mihn-mihn04-foliage.png`
  - `cmp-mihn04-00-map-mihn-mihn04-lead-remastered.png`
  - `cmp-mihn04-00-map-mihn-mihn04-side-remastered.png`
- Night planted room `mcfr00` (Macalania Woods, 24/24 plant casters):
  - `cmp-mcfr00-00-map-mcfr-mcfr00-foliage.png`
  - `cmp-mcfr00-00-map-mcfr-mcfr00-lead-remastered.png`
- Cave / interior & non-plant census rooms (6 rooms):
  - `cmp-mtgz06-00-map-mtgz-mtgz06-foliage.png` (Mt. Gagazet Cave)
  - `cmp-hiku08-00-map-hiku-hiku08-foliage.png` (Airship Bridge: glass dome & holograms)
  - `cmp-mcyt00-00-map-mcyt-mcyt00-foliage.png` (Macalania Temple interior: ice & blue flames)
  - `cmp-maca03-00-map-maca-maca03-foliage.png` (Lake Macalania crevasse)
  - `cmp-zkrn00-00-map-zkrn-zkrn00-foliage.png` (Zanarkand Ruins night & water)
  - `cmp-ptkl01-00-map-ptkl-ptkl01-foliage.png` (Kilika Port sunset, torches, water, sky; 9 plant casters)

## Follow-ups

None required to land.
