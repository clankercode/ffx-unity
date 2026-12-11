review hair-leftovers: land
reviewed head b7d3a9b04

Review of `b7d3a9b04` (code tip `2b3a51135`; `ffxu-dev` `37d0e0cf4`, not moved): three fix commits, final head `bc559dd7d`. All checks, player build, and x-left sweep below were run on `bc559dd7d`. No image files were opened; the visual look rests on the lane's report and the lead's check.

## Findings and fixes

1. **`StopHairCasting` would replace a displaced `ClassicCloth` hair clone with a `ClassicCharacter` `HairCopy` when its glTF material index is shared** (latent runtime bug). `ClothView.BindDisplacement` creates a per-instance `FFXU/Classic/Cloth` material with `_ClothUV = 2f`, owned by `Instance.Cloth`. `ClassicLibrary.Asset.StopHairCasting` checked `nonHairMats.Contains(m) || (index >= 0 && nonHairIndices.Contains(index))`: if a displaced hair submesh ever shared its glTF material index with a non-hair submesh, `StopHairCasting` swapped its `ClassicCloth` clone for `HairCopy(index)` (`ClassicCharacter`), silently breaking cloth displacement and orphaning the cloth material. Fixed in `c8a610fa6`: `Runtime/ClassicLibrary.cs:916-919` skips the `nonHairIndices` fallback for instance-owned `FFXU/Classic/Cloth` clones not in `nonHairMats` and disables `ShadowCaster` in place; pinned by `DisplacedClothHairSharingMaterialIndexKeepsClothShaderAndStopsCasting` (`Tests/EditMode/HairStackTests.cs:456`).
2. **`FindDisplacedHairSubmeshes` used per-renderer min Y instead of the model's crown Y** (latent multi-renderer bug + stale doc comment). Computing `globalMinY` from one renderer's vertices alone meant a secondary lower-body renderer without head vertices could mistake a waist/skirt/sash displacement target for head-region hair. Also `PartyHairMeshPrep.ApplyField` kept `<paramref name="wNormal"/>` in its XML comment after removing the parameter (`:947`). Fixed in `484ce9757`: `PartyHairMeshPrep.FindDisplacedHairSubmeshes` (`Runtime/Look/Hair/PartyHairMeshPrep.cs:362,373`) takes optional `modelMinY`, passed from `ClassicLibrary.Asset.ApplyInstanceMeshes` (`Runtime/ClassicLibrary.cs:584-594,625`) across all parts; stale `wNormal` doc ref removed; pinned by `FindDisplacedHairSubmeshesMatchesHeadCardsAndSkipsOpaqueClothAndLowerBody` (`Tests/EditMode/HairStackTests.cs:510`).
3. **Player-layout census did not assert swapped cloth casting, opaque displaced casting, swapped hair-set parity, or per-vertex lazy-geometry weight identity** (test coverage gap). `PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips` printed `singleWeighted` vs `hairInfo.WeightedVertices` and `dispOpaqueCasting` without asserting them, never checked native cloth submeshes on the 7 swapped HD models, and only checked lazy-geometry weight equality on one synthetic mesh. Fixed in `bc559dd7d` (`Tests/EditMode/HairStackTests.cs:1143-1266`): asserts `hairInfo.WeightedVertices == singleWeighted` and per-vertex `cantLazy == cantGeo` (`lazyDiffs == 0`) on all 14 party models; asserts all 61 native cloth submeshes (`4+17+5+16+2+7+10`) and opaque displaced parts (Lulu `c006->c106` prim 2) stay out of `HairSubmeshesByRenderer` and keep casting (`nativeClothStopped=0`, `dispOpaqueStopped=0`), and that swapped `nonCastHairPrims` match unswapped `c10x` on all 7 pairs.

## Checks

| Check | `b7d3a9b04` (before fixes) | `bc559dd7d` (final head) |
|---|---|---|
| `tools/unity.sh check` | `FFXU compile ok` | `FFXU compile ok` |
| EditMode filter `Hair\|PartyHair\|HairStack\|ClassicLibrary\|ShadowSettings\|PoseCloseUp\|Cloth`, no `FFXU_HD_CENSUS_DIR` | 99 total, 93 passed, 0 failed, 6 skipped (`Assert.Ignore`, visible in XML) | 101 total, 95 passed, 0 failed, 6 skipped (`unity-EditMode.B824FkQX.xml`) |
| Same filter with `FFXU_HD_CENSUS_DIR` | 99 total, 99 passed, 0 failed, 0 skipped (`unity-EditMode.GYU8Tdrx.xml`) | 101 total, 101 passed, 0 failed, 0 skipped (`unity-EditMode.tWPpZIuo.xml`) |
| `tools/unity.sh build linux64` | - | `FFXU build linux64: Succeeded (0 errors)` |
| `x-left` `sweep 7 15 27` (`hair-leftovers-review`) | - | 3/3 PASS, exact map/update matches; mean RGB diff `9.301 / 6.891 / 6.681` (median `6.891`, worst `9.301`, all within 12/255) |
| `python3 -I tools/check-privacy.py` | `privacy: clean` | `privacy: clean` |

- Swapped HD census on `bc559dd7d`: `c001->c101` nativeCloth=4, `c002->c102` 17, `c003->c103` 5, `c004->c104` 16, `c005->c105` 2 (dispHairCards=3, dispHairCasting=0), `c006->c106` 7 (dispOpaqueCasting=1, dispOpaqueStopped=0), `c007->c107` 10 (dispHairCards=1, dispHairCasting=0); 61/61 native cloth parts kept casting (`stopped=0`), 0/14 models had any lazy-geometry weight diff.

## Judged from code only

- **Displaced hair rule** (`PartyHairMeshPrep.FindDisplacedHairSubmeshes`): gates on `!clothSubmeshes[s]` (excludes all native cloth parts: capes, skirts, Lulu's belts, Wakka's sash, Auron's coat, Yuna's sleeves/obi, Kimahri's loincloth, Rikku's scarf), `clothRetarget.TryGetDisplacementTarget`, `_AlphaThreshold > 0.05f` (excludes opaque displaced parts like Lulu `c106` prim 2), and head-region bounds anchored to model-wide crown Y (`modelMinY`).
- **Two-pass `ApplyInstanceMeshes` and `ApplyHairCasting`** (`ClassicLibrary.cs:571-636, 790-968`): one-renderer models behave identically; F7 / SmoothHands re-apply is idempotent (reuses cached `HairCopy`, avoids redundant `sharedMaterials` writes). `CoreUtils.Destroy` in `Asset.Dispose` and `ClothView.Unbind` destroys disjoint material sets once (EditMode-safe, PlayMode-equivalent to `Object.Destroy`) and never destroys materials still assigned to live renderers. `HairMaterialSharedWithAnotherRendererIsGuardedPerAsset` (`HairStackTests.cs:362`) builds two real `GameObject`/`MeshRenderer` components on one `ClassicLibrary.Asset` and tests F7 re-apply idempotency.
- **`Asset.MaterialsOf`** (`ClassicLibrary.cs:447`): grepped every caller across `Assets/FFXU/`; only `TextureAnimations.cs:134` (and its EditMode test) calls it, so no material-swap, look-switch, ragdoll, outline, see-through fade, or petrify path sees `HairCopy`.
- **Lazy geometry** (`PartyHairMeshPrep.cs:234, 420-902`): `buildComponents` and `includeGeometry` only gate `wNormal`, `rootOrig`/`tipOrig`, and `HairStrandComponent` construction; `vertexCantilever`, `vertexIsUpright`, `vertexInQualifyingSub`, and `ApplyField` are mathematically unaffected (and now verified bit-for-bit on all 14 real models).
- **Pose watch end** (`PoseSelfTest.cs:483-527, 555-591`): dev-only (`--selftest-pose`), strictly bounded (`CloseUpWaitSeconds` = 20 s while cover is up, +1 s grace if cover clears at the boundary, plus outer `selftest-timeout` and `_stall.Check`), with no unbounded wait path.
- **`ClassicLibrary.LoadForTestAsync` / `NoopTextureLoader`** (`ClassicLibrary.cs:222-271`): `NoopTextureLoader` is `private`, `LoadForTestAsync` is `internal` and referenced only in `Tests/EditMode/HairStackTests.cs`; unreachable from shipped play.
- **Rules & hygiene**: `upstream/` submodules untouched, no game data committed, privacy check clean.

## Follow-ups

None.
