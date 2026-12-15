ready e81314802

# B372 mirrored-models — Report

## Root cause

Unity bakes `bone.localToWorldMatrix * bindpose` directly into skinned vertices and renders `SkinnedMeshRenderer` with an unscaled draw transform (`det(unity_ObjectToWorld) == +1`), so hardware `oddNegativeScale` cull inversion never triggers for skinned meshes (whereas rigid `MeshRenderer` *does* get native hardware cull inversion — why Gemini B's rigid stone sword rendered solid while its skinned body rendered inside-out).

- **B174 (`backfaces`)** only mapped D3D11 rasterizer `DOUBLE_SIDED` / `CullMode` state; it did not compensate for negative-determinant transforms.
- **B339 (`SkinMirrorCull`)** checked `drawSign != skinnedSign`, assuming Unity inverted culling whenever `det(drawLocalToWorld) < 0`. For every root-mirrored actor (`ActorNode.Root.localScale = (-sx, -sy, -sz)`), both draw and bone determinants were negative, so `NeedsCullFlip` returned `false`. In addition, `StateView3D.UpdateActors` passed `maybeBoneMirrored: n.Bones.HasMirroredBone` (local bones only) and `InspectInstance` stopped at `model.Root`, so `Sync` early-outed before inspecting any root-mirrored actor.
- `ActorFadeDepth` (`FFXU_FadeDepth` prepass) drew with the unflipped `ActorFader` clone rather than `SkinMirrorCull`'s flipped material, and `StateView3D` maps, `EnemyModelPreview`, and `PartyPickerStage` did not run `SkinMirrorCull`.

## Fixes (`e81314802`)

1. **`unity/FFXUnity/Assets/FFXU/Runtime/SkinMirrorCull.cs`**:
   - Changed `NeedsCullFlip` to check `det(boneLocalToWorld) * bindposeDetSign < 0` directly (leaving rigid `MeshRenderer`s untouched for Unity's native `oddNegativeScale` flip, and preserving `CullMode.Off` on double-sided submeshes).
   - Added O(1) zero-allocation `HasNegativeAncestorScale(model.Root.transform)` in `Sync` and bone local-scale inspection in `InspectInstance` so root- and bone-mirrored skinned models never early-out while unmirrored models keep the O(1) fast path and steady-state mirrored sync allocates 0 B/frame.
   - Wired `ActorFader?` into `SyncRenderer`, `Restore`, and `RestoreAndDestroy`.
2. **`unity/FFXUnity/Assets/FFXU/Runtime/ActorFadeDepth.cs`, `ActorFader.cs`**:
   - Added `ActorFadeDepth.SetMaterial` (immutable `Draw[]` swap only on reference change, 0 steady-state allocs) and `ActorFader.SyncDepthMaterial` so the fade-depth prepass uses the flipped cull material on fading mirrored actors and reverts cleanly.
3. **`unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs`, `Debug/EnemyEditor/EnemyModelPreview.cs`, `UI/PartyPicker/PartyPickerStage.cs`**:
   - Added `SkinMirrorCull` syncing and disposal for `StateView3D` maps, `EnemyModelPreview`, and `PartyPickerStage` (members + gear), refreshing cached draw lists on `SkinMirrorCull.MaterialRevision`.
   - Pass coverage across every culling pass with zero extra passes: all 8 passes of `ClassicCharacter.shader` and `ClassicCloth.shader` (`UniversalForward`, `DepthOnly`, `FFXU_FadeDepth`, `DepthNormals`, `ShadowCaster`, `FFXU_TargetMask`, `FFXU_TargetId`, `FFXU_CardCore`) and `ClassicMap.shader` / `ClassicWater.shader` honour `Cull [_Cull]`; `BattlePortraits` refreshes on `MaterialRevision`; `BattleTargetOutline` reads `sharedMaterials` directly; `WaterRuntime` planar reflection (`SetInvertCulling(true)`) composes with `_Cull`.
4. **Tests**: Added `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MirroredModelCullTests.cs` (5 tests) and updated `MirrorWindingAndAirshipPortraitTests.cs` for the corrected `NeedsCullFlip` contract.
5. **Lua note**: Stayed in C# — this is hot engine-level `SkinnedMeshRenderer` / `Transform` / `Material` / `ActorFadeDepth` plumbing that requires direct Unity rendering access and zero per-frame allocations.

## Tests that failed first

- **Before fix** (`tools/unity.sh test EditMode "MirroredModelCullTests"`, log `.scratch/mirrored-models/logs/unity-EditMode.fkOMXMnj.xml`): **total=5, passed=0, failed=5** — all 5 failed for the exact root causes (`NeedsCullFlip(negRoot, negRoot, 1f)` returned `false`; root-mirrored actor stayed `CullMode.Back`; `ActorFadeDepth` prepass stayed `CullMode.Back`; `BattlePortraits` stayed `CullMode.Back`; `EnemyModelPreview` stayed `CullMode.Back`).
- **After fix** (`tools/unity.sh test EditMode "Battle|StateView|Backface|Outline|Shadow|Mirror|Fade|PartyPicker"`, log `.scratch/mirrored-models/logs/unity-EditMode.qNRahz1t.xml`): **total=511, passed=509, failed=0, skipped=2** (the 2 skips are pre-existing `-nographics` null-device R32F skips in `ActorFadeDepthTests`).

## Census of mirrored models in FFX

Read-only scan of the game's VBF archives:

- **Battle monster scripts (361 scanned; 59 call scale ops; 3 literal negative scales via `0x7028 BtlChrSetScale`)**:
  - `m184` Gemini B (`[-1, 1, 1]`): 4 formations — `sins02_03` (`77,0,3`), `sins04_02` (`79,0,2`), `omeg01_04` (`89,0,4`), `zzzz00_184`
  - `m137` Sin's Right Fin (`[-10, 10, 10]`): 2 formations — `ssbt01_00` (`74,0,0`), `zzzz00_137`
  - `m346` Penance Left Arm (`[-1, 1, 1]`): 1 formation — `hiku15_70` (`52,1,0`)
- **Field / cutscene event scripts (397/397 `EV01` `.ebp` scanned; 67 call scale ops; 5 literal negative scales via `0x5007 ChrSetScale`)**:
  - `ssbt0100` (worker 8, `[-10, 10, 10]` — Sin's Right Fin)
  - `guad0700` (workers 7 & 8, `[1, 0, -1]` — Farplane cutscene, 2 Z-mirrored actors)
  - `matu0000` (workers 9 & 12, `[-1, 1, 1]` — 2 X-mirrored actors)
  - `nagi0000` (worker 66, `[-1, 1, 1]`) and `dbg_nagi0000` (worker 66, `[-1, 1, 1]`)
- **Rest-pose `.chr` negative bones (865 skeletons scanned)**:
  - `m006` Gandarewa (16 formations, e.g. `25,0,1`), `m007` Aerouge (5 formations, e.g. `34,0,1`), `m008` Imp (4 formations, e.g. `64,0,1`), `m293` Vidatu (`zzzz02_93`), `m109` Geosgaeno (3 formations, e.g. `1,0,1`).
- **Maps (`.dae.phyre`)**: `bsil06` node `polySurface35` (`scale [-1, 1, 1]`, rigid `MeshRenderer` — handled natively by Unity `oddNegativeScale`), empty nodes in `mcyt06`/`stbv01_a`; 0 negative inverse bindposes across all `.dae.phyre`.

## Classic look verification

Inspected `.dae.phyre` D3D11 rasterizer states and mesh winding for `m184`, `m137`, `m346`, `m006`, and `m109`: all body materials have `cull: FRONT, front_ccw: False` (`CullMode.Back` in Unity, single-sided) with outward-wound triangles. Flipping `CullMode.Back <-> CullMode.Front` keeps single-sided exterior culling matching the game in both Classic and Remastered looks (never blindly disabling culling with `Cull Off`).

## Pictures inspected (developer save `--devsave=106` only, `x-left`)

- **Gemini A & B (`--battle=77,0,3`, `sins02_a`)**:
  - Before: `.scratch/mirrored-models/before/sins02-rem/77-0-3-{screen,target,20-geminia,21-geminib}.png` (Vulkan Remastered), `before/gemini-gl-rem/79-0-2-screen.png` (OpenGLCore Remastered), `before/sins02-classic/77-0-3-screen.png` (Vulkan Classic) — Gemini B skinned body & CTB portrait hollow/inside-out in both looks and both APIs; rigid sword solid.
  - After: `.scratch/mirrored-models/after/sins02-rem/77-0-3-{screen,target,20-geminia,21-geminib}.png` (Vulkan Remastered), `after/sins02-gl-rem/77-0-3-screen.png` (OpenGLCore Remastered), `after/sins02-classic/77-0-3-screen.png` (Vulkan Classic) — Gemini B body, armor plates, rigid sword, and CTB portrait solid and outward-facing, matching Gemini A in both looks and both APIs.
- **Sin's Right Fin (`--battle=74,0,0`, `m137`)**:
  - Before: `.scratch/mirrored-models/before/sin-fin-vk-rem/74-0-0-screen.png` — front armored skin missing/inside-out.
  - After: `.scratch/mirrored-models/after/sin-fin-rem/74-0-0-{screen,20-rightfin}.png` — solid outward-facing skin, scales, rune socket, fin ridge, and solid portrait.
- **Penance Left Arm (`--battle=52,1,0`, `m346`)**:
  - Before: `.scratch/mirrored-models/before/penance-rem/52-1-0-screen.png` — Left Arm hollow/inside-out while Right Arm solid.
  - After: `.scratch/mirrored-models/after/penance-rem/52-1-0-{screen,21-rightarm,22-leftarm}.png` — both arms and both portraits identically solid.

## Frame-time cost (`--exclusive` on `x-left`, Vulkan, Remastered, `--devsave=106 --battle=77,0,3 --portrait-cost=2`)

- **Before** (`.scratch/mirrored-models/logs/20261215-111934-73568.log`):
  - `GPU during the run: others 0.5% on average, 1.1% at most (11:19:40 gnome-shell:1.1), over 14 samples; GPU busy 50% on average; shader clock 800-1675 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 26% at most`
  - `off`: mainWork mean `2.321ms` / p95 `3.610ms` (n=1192) | render mean `0.795ms` / p95 `1.036ms` | gpu mean `2.367ms` / p95 `3.481ms` (n=1175)
  - `on`: mainWork mean `2.864ms` / p95 `4.188ms` (n=873) | render mean `1.464ms` / p95 `1.764ms` | gpu mean `3.163ms` / p95 `3.865ms` (n=871) | own `0.3929ms` (`240.0B/f`)
- **After** (`.scratch/mirrored-models/logs/20261215-113118-442299.log`):
  - `GPU during the run: others 0.5% on average, 0.8% at most (11:31:24 gnome-shell:0.8), over 14 samples; GPU busy 47% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 32% on average, 48% at most`
  - `off`: mainWork mean `2.434ms` / p95 `3.702ms` (n=1170) | render mean `0.770ms` / p95 `1.045ms` | gpu mean `2.403ms` / p95 `3.586ms` (n=1163)
  - `on`: mainWork mean `3.035ms` / p95 `4.491ms` (n=864) | render mean `1.399ms` / p95 `1.810ms` | gpu mean `3.160ms` / p95 `4.091ms` (n=864) | own `0.3896ms` (`240.0B/f`)
- **Verdict**: GPU mean flat (`3.163ms -> 3.160ms` on, `2.367ms -> 2.403ms` off), render mean flat/faster (`1.464ms -> 1.399ms`), portrait own cost and allocations unchanged (`0.3929ms -> 0.3896ms`, `240.0B/f`), mainWork within run-to-run variance (zero extra passes, zero steady-state allocations).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "Battle|StateView|Backface|Outline|Shadow|Mirror|Fade|PartyPicker"`: **509 passed, 0 failed, 2 skipped** (pre-existing R32F skips).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirrored-models tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update matches, 3/3 within 12/255 (`7: mean=9.338`, `15: mean=6.893`, `27: mean=6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Cleanup & leftovers

- Both boxes cleaned: `tools/xleft.sh --host x-left clean --all` (removed 436 MB) and `--host x-boss clean --all` (nothing left).
- Removed `.build/player`, `.scratch/xleft`, `.scratch/sweep`, and temporary Unity logs.
- Kept only cited evidence in `.scratch/mirrored-models/` (`PROMPT.md`, `REPORT.md`, `before/`, `after/`, `logs/`, 36 MB total).

## Owner-check

- Fight Gemini A & B in Sin · Sea of Sorrow (`sins02_a`, `77,0,3`) in both Remastered and Classic looks (and optionally Sin's Right Fin `74,0,0` or Penance `52,1,0`): confirm Gemini B, Sin's Right Fin, and Penance's Left Arm render solid and outward-facing in both the scene and CTB portraits.
