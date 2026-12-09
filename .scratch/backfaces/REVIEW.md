review backfaces: land with follow-ups
6a855d33

# Review: B174 backfaces

Reviewed `lane/backfaces` after merging `ffxu-dev` (`b7cffa8e`, merge commit `6a855d33`; lane code at `5eace84b`).

## Findings and fixes

No code bugs found; no fix commits needed.

- **Low (doc comment only, unfixed):** `unity/FFXUnity/Assets/FFXU/Runtime/ClassicMaterials.cs:65-81` — `CharacterCull` and its `<summary>` were inserted between `IsCharacterGlass`'s `<summary>` and `IsCharacterGlass`, leaving two stacked `<summary>` blocks on `CharacterCull`. Left untouched to avoid code churn.

### Verification against the 6 review points

1. **Cull matches the game:** Independently extracted 9 `chr/` models via `ffx-import chr` (`m016`, `m295`, `c008`, `c004`, `m267`, `m288`, `c001`, `c812`, `c817`) and audited all 3,144 materials across 829 models in `census.json`:
   - `m016` Water Flan `m1` (innards): `DOUBLE_SIDED`, `Opaque`, `cull=NONE`, `front_ccw=false`, `depth_write=true`, `signed_volume=-360.3`, `normals_agree=1.0` (wound and normal-facing inward); `m0/m2/m3/m4` are `cull=FRONT` (`Back`).
   - `c008` Seymour `m0–m10`: all 11 `DOUBLE_SIDED`/`NONE`. `c004` Kimahri: 7 materials (`m0,1,3,4,8,9,11`) `NONE`, other 11 `FRONT`. `m267` Anima `m1` and `m288` Yojimbo `m9`: `NONE`, rest `FRONT`. `c001` Tidus: all 12 `FRONT` (`Back`).
   - Other direction: across all 3,144 materials, 3,071 are `('FRONT', False)` → `Back` and 73 are `('NONE', False)` (all `DOUBLE_SIDED`) → `Off`; 0 `BACK`, 0 `front_ccw=true`, 0 passless, 0 false `Off`.
2. **See-through case:** All 3,144 character materials (including all 73 changed and all 86 `IsCharacterGlass`) have `depth_write=true` (0 with `depth_write=false`). Of the 73 changed materials, 51 are `Opaque` and 22 are `Transparent` (`depth_write=true`, none `IsCharacterGlass`), so FFXU draws all 73 opaque with alpha-cut (`_ZWrite=1`, `_DstBlend=Zero`, queue 2000) and the near wall always wins. All 86 blended `IsCharacterGlass` materials (including flan shells `m016 m4`, `m295 m4`) are `Cull Back` with `depth_write=true`. No two-pass transparent draw is needed.
3. **Classic exact:** Ran Besaid Water Flan battle (`--devsave=7 --battle=6,0,0`) and `--selftest-model-closeups` on `x-left` in Classic and Remastered. `PhyreChrLitShader.fx` (`ds-opaque.wgsl`) draws `DOUBLE_SIDED` with `cull: NONE`, `depth_write: true`, and no `front_facing` normal flip — matching `ClassicCharacter.shader`. (Close-ups on `m016`/`m295`/`m267` are identical across looks because `EnemyModelPreview` zeroes `_FfxuShadow` and skips SSAO/post; `c004`/`c008`/`c812`/`c817` differ slightly from B116 `ModelDetail`.) Lane's `sweep 7 15 27` is 3/3 exact (median 6.897, worst 9.347 / 255); no code changed so sweep was not re-run.
4. **Shadows, outlines, SSAO, portraits:** `ClassicCharacter.shader` and `ClassicCloth.shader` use `Cull [_Cull]` in all 6 passes (`UniversalForward`, `DepthOnly`, `DepthNormals`, `ShadowCaster`, `TargetMask`, `TargetId`). `ClothView` and `ActorFader` copy materials preserving `_Cull`. `ShadowSettings.Renderer` uses `ShadowCastingMode.On` (follows shader `_Cull`); `FfxuKeyShadow` fades for `ndl <= 0.05` and character half-Lambert squared + `_ffx_ambient` produces no black back faces. `FfxuEncodeDepthNormal` flips `n = -n` when `dot(n, gn) < 0 && dot(n, viewDir) < 0`, giving SSAO outward normals on `Cull Off` back faces. `BattleTargetOutline` uses `TargetMask`/`TargetId` (`Cull [_Cull]`); `TalkHoverOutline` uses `Cull Off`; `BattlePortraits` draws `UniversalForward` and outlines from coverage alpha.
5. **Other code-built meshes:** Audited all 20 `new Mesh` files in `Runtime/`:
   - Culled solids: `StandInHumanoid.cs` (tested in `BackfaceTests.cs`); 3 `Cull Front` volume boxes (`Footprints.cs`, `GroundShadowView.cs`, `FireReplacement.cs` `MakeUnitCube`) — manually verified outward winding (+1 volume); `FarScenerySkirt.cs` (matches parent edge winding); `RoomGraphScene3D.cs` (`Cull Back`, dev-only debug viewer); `LoopSubdivider.cs` (preserves source winding).
   - `Cull Off` cards/ribbons/billboards/planes (winding cannot drop back faces): `FloraBushes`, `FloraDetail`, `FloraGroundCover`, `FloraJointPlants`, `FloraVines`, `FloraUnderwater` (14 meshes), `FoliageGrass`, `WalkMarker`, `FallingWaterRuntime`, `PyreSmoke`, `FireReplacement` (flames/smoke), `FireScreenProbe`, `Ui2dOverlayPass`, `ShatterPass`, `DistortionView`, `MapRenderer`, `RebuiltRoom`, and game-streamed `EffectDrawView`.

## Checks

- `tools/unity.sh check` → `FFXU compile ok`
- `tools/unity.sh test EditMode "Backface|ClassicMaterial|StandIn|Retarget|Character|Shadow|Outline"` → `141 total, 141 passed, 0 failed, 0 skipped`
- `tools/unity.sh build linux64` → `FFXU build linux64: Succeeded (0 errors)`
- `x-left` `--selftest-model-closeups` (`m016,m295,c008,c004,m267,c812,c817`, both looks) → `PASS (7 models)` × 2, `log-scan: ok` (0 errors)
- `x-left` Water Flan battle (`--devsave=7 --battle=6,0,0`, Classic & Remastered) → `PASS` × 2, `log-scan: ok` (0 errors)
- `python3 -I tools/check-privacy.py` → `privacy: clean`

## Pictures kept under `.scratch/`

- `.scratch/backfaces/review-pics/closeups/{remastered,classic}-{m016,m295,c008,c004,m267,c812,c817}.png`
- `.scratch/backfaces/review-pics/flan-battle/flan-{classic,remastered}-battle-1280x720.png`
- (Plus the lane's original `.scratch/backfaces/pics/`.)

## Owner check

In a build, load Besaid (`--devsave=7 --battle=6,0,0`, both looks) and check the Water Flan's translucent body and CTB portrait: its swirly innards now show their near surface rather than the hollow far wall, with clean shadows and portrait outline. For stand-in models (`--devsave=12 --battle=34,0,0 --anim-standin=all`), heads, hands and limb ends are solid and lit rather than hollow.

## Follow-ups

1. Add `MeshWinding.SignedVolume > 0` EditMode coverage for the remaining culled procedural solids (`Footprints.Box`, `GroundShadowView.CreateBoxMesh`, `FireReplacement.MakeUnitCube`, and a synthetic-rim test for `FarScenerySkirt`).
2. Move `IsCharacterGlass`'s `<summary>` back onto `IsCharacterGlass` in `ClassicMaterials.cs:65-81`.
