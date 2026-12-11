ready 2b3a51135

# B230 hair-leftovers: report

Code tip `2b3a51135` on `lane/hair-leftovers` (branched from `ffxu-dev` `37d0e0cf4`; `ffxu-dev` has not moved). All five B227 review follow-ups `(a)`-`(e)` are done, tested, and verified live.

## Outcomes

### (a) Player-layout hair census and displaced HD hair cards
- Added `ClassicLibrary.LoadForTestAsync` (`Runtime/ClassicLibrary.cs:246`) and `[UnityTest] PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips` (`Tests/EditMode/HairStackTests.cs:883`), which loads every party GLB (`c001`-`c007`, `c101`-`c107`) and all 7 swapped HD pairs (`c001->c101` .. `c007->c107`) through the player's own `GltfImport` + `ClassicLibrary.Asset.Instantiate` path (2-renderer split, `ClassicMaterials.Apply` pass states, `ShadowSettings`, `ClothView.Bind`, `ClothView.BindDisplacement`, `ApplyInstanceMeshes`).
- **Unswapped party models (14/14 match exactly):** Every model produces the exact same hair primitive set and weighted vertex count on both the single-mesh GLB census and the player's 2-renderer layout. Standard Tidus (`c001`) has **4** hair submeshes on both layouts (`[0,1,2,3]`, `wVerts=2676`); B227's review saw 3 because `rev2-warp-c001` ran with `--high-detail-field-models=on`, loading HD Tidus (`c101`, 3 hair submeshes `[6,7,8]` = prims `[10,11,12]`, `wVerts=6002`). All shared non-hair submeshes (`c001` prim 4 mat 0; `c003` prims 1, 16 mat 1; `c006` prim 1 mat 1) stay casting while hair slots do not cast (`hairStillCasting=0`).
- **Class bug found & fixed on swapped HD field models:** When `ClothView.BindDisplacement` drives an alpha-masked hair card via `ClassicCloth` (swapped HD Wakka `c005->c105` prims `[1,5,8]`, 3 cards; swapped HD Rikku `c007->c107` prim `13`, 1 of 2 cards), `PartyHairMeshPrep.Prepare` intentionally skips `ClassicCloth` submeshes to avoid double sway, so `ApplyHairCasting` never saw them and they kept casting shadows (`dispCasting`: `3` on `c105`, `1` on `c107`). Added `PartyHairMeshPrep.FindDisplacedHairSubmeshes` (`Runtime/Look/Hair/PartyHairMeshPrep.cs:355`), combined into `ClassicLibrary.Asset.ApplyHairCasting` and `Instance.HairSubmeshesByRenderer` (`Runtime/ClassicLibrary.cs:616,790,1006`) and checked by `PoseSelfTest.CloseUp` (`Runtime/SelfTests/PoseSelfTest.cs:664`). Opaque displaced parts (Lulu `c006->c106` prim `2`, `_AlphaThreshold=0`) keep casting (`dispOpaqueCasting=1`). Result: `dispHairCasting=0` across all 7 swapped pairs; confirmed live on swapped HD Rikku (`c007` close-up: both displaced `Classic/Cloth q3098` and spring `Classic/Character q3099` report `HAIR no cast`).

| Model | Single-mesh hair prims (count) | Player 2-renderer hair subs -> prims (count) | Weighted verts (single / player) | Swapped HD (`c00x->c10x`) sway subs / non-cast hair prims / dispHairCasting |
|---|---:|---:|---:|---|
| c001 Tidus | `[0,1,2,3]` (4) | `[0,1,2,3]` -> `[0,1,2,3]` (4) | 2676 / 2676 | - |
| c002 Yuna | `[12]` (1) | `[4]` -> `[12]` (1) | 430 / 430 | - |
| c003 Auron | `[6]` (1) | `[3]` -> `[6]` (1) | 946 / 946 | - |
| c004 Kimahri | `[14]` (1) | `[1]` -> `[14]` (1) | 50 / 50 | - |
| c005 Wakka | `[6]` (1) | `[2]` -> `[6]` (1) | 186 / 186 | - |
| c006 Lulu | `[18]` (1) | `[4]` -> `[18]` (1) | 62 / 62 | - |
| c007 Rikku | `[10]` (1) | `[1]` -> `[10]` (1) | 408 / 408 | - |
| c101 Tidus HD | `[10,11,12]` (3) | `[6,7,8]` -> `[10,11,12]` (3) | 6002 / 6002 | `[6,7,8]` / `[10,11,12]` / 0 |
| c102 Yuna HD | `[17,23]` (2) | `[5,6]` -> `[17,23]` (2) | 2164 / 2164 | `[5,6]` / `[17,23]` / 0 |
| c103 Auron HD | `[3]` (1) | `[2]` -> `[3]` (1) | 1541 / 1541 | `[2]` / `[3]` / 0 |
| c104 Kimahri HD | `[16,19]` (2) | `[1,4]` -> `[16,19]` (2) | 118 / 118 | `[1,4]` / `[16,19]` / 0 |
| c105 Wakka HD | `[1,5,8]` (3) | `[1,4,6]` -> `[1,5,8]` (3) | 3234 / 3234 | `[]` / `[1,5,8]` / 0 (was 3) |
| c106 Lulu HD | `[11]` (1) | `[4]` -> `[11]` (1) | 2074 / 2074 | `[4]` / `[11]` / 0 (prim 2 opaque casts) |
| c107 Rikku HD | `[13,15]` (2) | `[3,5]` -> `[13,15]` (2) | 2807 / 2807 | `[5]` / `[13,15]` / 0 (was 1) |

### (b) Cross-renderer per-asset hair material guard
- `ApplyInstanceMeshes` now prepares all parts first, then calls `ApplyHairCasting` (`Runtime/ClassicLibrary.cs:633,790`), which computes `HairOnlyMaterialsOf` (`:939`) and `StopHairCasting` (`:852`) across all parts of the model. Any glTF material index or `Material` reference drawn by a non-hair submesh on any other renderer is excluded from `_hairMaterials`, keeps casting on the other renderer, and hair slots take `HairCopy`.
- Tested in `HairMaterialSharedWithAnotherRendererIsGuardedPerAsset` (`Tests/EditMode/HairStackTests.cs:362`, covering both the static helpers and a two-renderer `ClassicLibrary.Asset` including F7 re-apply idempotency).

### (c) `HairCopy` returned from `Asset.MaterialsOf`
- `ClassicLibrary.Asset.MaterialsOf` (`Runtime/ClassicLibrary.cs:447`) now appends `_hairCopies[index]` when present so `TextureAnimations` drives both the shared base material and the hair copy.
- Tested in `HairCopyIsReturnedByMaterialsOfAndDrivenByTextureAnimations` (`Tests/EditMode/HairStackTests.cs:456`), driving `TextureAnimations.Apply`/`Show` across `MaterialsOf` and asserting `_Tex` updates on both materials.

### (d) Lazy `HairStrandComponent.Vertices` and `Normals`
- Added `includeGeometry: false` default to `PartyHairMeshPrep.AnalyzeStrands` and `AnalyzeStrandsCore` (`Runtime/Look/Hair/PartyHairMeshPrep.cs:234,420,438`); removed the unused `wNormal` parameter from `ApplyField` (`:955`). `Prepare` skips surface normal computation, `Vertices`/`Normals` arrays, and `HairStrandComponent` construction; only the census (`HairStackTests.cs:697`) requests `includeGeometry: true`.
- Tested in `AnalyzeStrandsOnlyBuildsVerticesAndNormalsWhenAsked` (`Tests/EditMode/HairStackTests.cs:601`).
- **c101 `Prepare` timing** (EditMode, 1 warmup + 5 samples, `PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips`):
  - Radius `0.00` (no field): before median `16.42 ms` (mean `16.44 ms`) -> after median `14.52 ms` (mean `14.78 ms`, `-1.90 ms`).
  - Radius `0.10` (default): before median `43.67 ms` (mean `43.79 ms`, `[43.52, 43.56, 43.67, 43.96, 44.24]`) -> after median `40.70 ms` (mean `40.72 ms`, `[40.63, 40.69, 40.70, 40.71, 40.88]`, `-2.97 ms`; field delta `+26.18 ms` vs B227's `+31 ms`).

### (e) Pose watch end under screen cover
- Added `PoseSelfTest.WatchEndOutcome` and `EvaluateWatchEnd` (`Runtime/SelfTests/PoseSelfTest.cs:485,555,570`) and tracked `_closeUps` (`:77,684`). When watch time elapses, `Watch` waits for in-flight clips/close-ups and for any pending close-up cover within the 20 s `CloseUpWaitSeconds` bound; if the cover clears in time, `TryCloseUp` shoots the close-up and the run passes once `_closing` finishes; if the cover outlasts both watch and bound with no close-up taken, `Watch` calls `Finish(false, ...)` (`FailCover`) instead of passing without a close-up.
- Tested in `ACoverOutlastingTheWatchWaitsWithinTheBoundAndThenFailsInsteadOfPassingWithoutACloseUp` (`Tests/EditMode/PoseCloseUpTests.cs:89`).

## Changes (at `2b3a51135`)
- `unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs`: `:222` (`NoopTextureLoader`), `:246` (`LoadForTestAsync`), `:389` (test ctor), `:447` (`MaterialsOf` returns `HairCopy`), `:581-633` (two-pass `ApplyInstanceMeshes` + displaced hair), `:790-968` (per-asset `ApplyHairCasting`, `MarkHairMaterials`, multi-renderer `StopHairCasting`, `HairOnlyMaterialsOf`, `CoreUtils.Destroy` in `Dispose`), `:1006` (`HairSubmeshesByRenderer`).
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs:215`: `CoreUtils.Destroy` in `Unbind`.
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs`: `:234` (`Prepare` calls `AnalyzeStrandsCore` without components/geometry), `:355` (`FindDisplacedHairSubmeshes`), `:420-897` (`AnalyzeStrands`/`AnalyzeStrandsCore` lazy `wNormal`/`Vertices`/`Normals`), `:955` (`ApplyField` drops unused `wNormal`).
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PoseSelfTest.cs`: `:77,485-517,555-603,664,684` (watch-end cover guard + `HairSubmeshesByRenderer` cast check).
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/HairStackTests.cs`: `:362` (b), `:456` (c), `:601` (d), `:697` (`includeGeometry: true`), `:883` (a, player-layout census + swapped HD + c101 bench).
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/PoseCloseUpTests.cs:89`: watch-end cover test (e).
- `docs/dev-tools.md:221,244`: updated pose watch-end cover behavior, cross-renderer hair guard, `MaterialsOf`, and swapped HD displaced hair card casting.

## Checks
- `tools/unity.sh check` (at `2b3a51135`): `FFXU compile ok`.
- `FFXU_HD_CENSUS_DIR=<cache> tools/unity.sh test EditMode "Hair|PartyHair|HairStack|ClassicLibrary|ShadowSettings|PoseCloseUp"` (at `2b3a51135`, `.scratch/unity-EditMode.q2J9bMis.xml`): **49 total, 49 passed, 0 failed, 0 skipped**.
- `tools/unity.sh build linux64` (at `2b3a51135`): `FFXU build linux64: Succeeded (0 errors)`.
- Live HD Yuna close-up (`--devsave=105 --high-detail-field-models=on --pose-closeup=c002 --pose-closeup-turn=0 --pose-closeup-lift=50 --pose-watch=6`, `x-boss --headless`):
  - Before (`37d0e0cf4`): `PASS (watched 6 s, to /map/hiku/hiku08/: 2 report(s))`, 0 exception/error lines, Yuna slots 5 & 6 `HAIR no cast`.
  - After (`2b3a51135`): `PASS (watched 6 s, to /map/hiku/hiku08/: 2 report(s))`, 0 exception/error lines, Yuna slots 5 & 6 `HAIR no cast`.
- Live swapped HD Rikku close-up (`--devsave=105 --high-detail-field-models=on --pose-closeup=c007 --pose-closeup-turn=0 --pose-closeup-lift=50 --pose-watch=6`, `x-boss --headless`, at `2b3a51135`):
  - `PASS (watched 6 s, to /map/hiku/hiku08/: 2 report(s))`, 0 exception/error lines; both Rikku hair slots report `HAIR no cast` (`[FFXU/Classic/Cloth b=5/10 cut=0.50 q3098 GLASS HAIR no cast]` and `[FFXU/Classic/Character b=5/10 cut=0.50 q3099 GLASS HAIR no cast]`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-leftovers tools/xleft.sh sweep 7 15 27` (at `2b3a51135` on `x-left`):
  - `7: PASS, checkpoint matched=True, mean=9.224, 20.0 s`
  - `15: PASS, checkpoint matched=True, mean=6.891, 22.9 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 20.9 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.891 / 9.224 (0-255).`
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Pictures (opened and inspected)
- `.scratch/hair-leftovers/pics/before-yuna/closeup-c002-02-back.png` & `closeup-c002-02-front.png`: HD Yuna's back hair hangs as one continuous brown sheet with feathered tips over the shoulders and yellow bow, no dark seam or wedge, no grey self-shadow on the hair; front bangs and hairline are clean.
- `.scratch/hair-leftovers/pics/after-yuna/closeup-c002-02-back.png` & `closeup-c002-02-front.png`: matches before visually — one clean sheet across the back of the head with no dark seam or wedge, clean bangs and hairline from the front.
- `.scratch/hair-leftovers/pics/after-rikku/closeup-c007-02-back.png` & `closeup-c007-02-front.png`: swapped HD Rikku's layered spiky blonde hair is clean from behind and in front, with no dark seam/wedge or hair self-shadowing across either hair submesh.

## Owner check
"With high-detail field models on, inspect Rikku and Wakka up close in the field: their cloth-driven hair cards no longer cast dark shadows onto the hair underneath, while Yuna's back hair stays one clean sheet with no seam or wedge."

## Lua
Nothing exposed to Lua: hair mesh preparation, per-asset shadow-caster material sharing, and pose self-test watch-end checks are load-time engine internals and dev tooling.

## Scratch and cleanup
- Box run folders cleaned: `tools/xleft.sh --host x-left clean --all` (removed 292 MB) and `tools/xleft.sh --host x-boss clean --all` (removed 257 MB).
- Kept in `.scratch/hair-leftovers/`: `PROMPT.md`, `REPORT.md`, and the 6 cited close-up PNGs in `pics/{before-yuna,after-yuna,after-rikku}/` (7.0 MB); `.scratch/sweep/` (9.0 MB) and `.scratch/xleft/` (564 KB) hold the sweep and cited live run logs.
