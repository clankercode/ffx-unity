land with follow-ups
reviewed head 4f753d992

# Review of B339 `sin-airship`

## Findings

1. **Mirrored roots (`StateView3D.RootScale`, `GameStateView`, `RetargetRigView`, callers):**
   - Core math is sound across all 8 axis-sign combinations: `Basis.GetRotationQuaternion()` negates all three columns on `det < 0` (`R(q) = -Basis`), so `RootScale` returning `(-sx, -sy, -sz)` reproduces `R(q) * diag(-sx, -sy, -sz) = +Basis * diag(sx, sy, sz)` and engages Unity's negative-determinant cull flip. `GameStateView.PaddedActorBounds` keeps positive extents and matches across direct `Basis` and extracted `Rotation`. `GroundShadowView`/`GroundShadowRule` use `root.right` symmetrically and world bone positions for height; `RagdollDirector` uses `Mathf.Abs(RootScale.y)`; `ClassicSurface.hlsl` transforms normals via inverse-transpose (`TransformObjectToWorldNormal`), keeping outward normals and shadows positive.
   - **Found & fixed (3 class gaps):**
     1. `StateView3D.RootScale` tested raw unnormalized `det < 0f` without matching `GameStateView.FieldTransform`'s `1e-5f` near-singular fallback (`Basis.Identity`, `det = +1`), so a sheared near-singular matrix with tiny negative noise produced negative scale against a positive identity basis.
     2. `GameStateView.Interpolates(previous, current)` lacked `!PoseBlend.OtherHand(...)`: for a 3-axis negation `(+1,+1,+1) <-> (-1,-1,-1)`, `FieldTransform.Rotation` has 0° angle, so `Interpolates` falsely returned `true` and blended through zero scale.
     3. `RetargetRigView.WeaponReturnTarget` called `Vector3.Lerp` on `RootScale` without snapping across `PoseBlend.OtherHand`.

2. **`SkinMirrorCull` (cost, lifecycle, `ActorFader`, `BattlePortraits`, look switches):**
   - **Found & fixed (critical `ActorFader` material-destruction & double-flip bug):** When a mirrored-bone actor (`m006`/`m007`/`m008`/`m293`/`m109`) began fading (death dissolve), `ActorFader.Capture()` captured `SkinMirrorCull`'s flipped clone as `_original`. On the same frame `SkinMirrorCull.Sync` saw the swap to `fadeClone`, destroyed `_original` behind `ActorFader`'s back, and double-flipped `fadeClone` from `Front` back to `Back`; when fade ended, `ActorFader.Dispose()` restored the destroyed material onto the renderer. Additionally, `StateView3D.AttachStandIn` did not dispose `MirrorCull` before destroying `Instance.Root`, teardown disposed `Fader` before `MirrorCull`, and flipped clones did not forward `ActorFader`'s depth pre-pass state (`ActorFadeDepth.OnId`/`DepthId`).
   - **Found & fixed (per-frame cost on unmirrored actors):** `StateView3D.UpdateActors` previously ran `MirrorCull.Sync` through `GetSharedMaterials`, `localToWorldMatrix`, and `NeedsCullFlip` on every submesh of every active skinned actor every frame (plus first-frame `GetTriangles`/`GetBoneWeights` allocations on all actors). Added a Burst per-actor mirrored-bone flag in `ComputeLocalsJob` (packed into bit 30 of `SolidCounts`, keeping struct compatibility with `MirroredBoneBlendTests`) + `BoneDriver.HasMirroredBone` + one-time bindpose/hierarchy check per instance/mesh-swap (`ClassicLibrary.MeshSwaps`), giving an O(1) early-out with 0 native calls and 0 allocations when no actor/bone/bindpose is mirrored.
   - **Found & fixed (stale portrait draws):** `BattlePortraits.ListOf` cached materials for 2 s unless destroyed, so non-destructive `SkinMirrorCull` swaps did not update portraits immediately; keyed `DrawList` on `SkinMirrorCull.MaterialRevision`.
   - `MaterialPropertyBlock` interplay (`ActorStoneLook`, `CharacterTextureAnimations`, `HiddenParts`, `ClothView`, `PartyHairRuntime`), B174 backfaces (`CullMode.Off` untouched; `Back <-> Front` cloned without mutating shared library materials), B87 portrait outlines, and Classic vs Remastered look switches (`ClassicLibrary.MeshSwaps` re-inspection + `RebuildMeshCache`) are clean.

3. **Airship avatar (`BattlePortraits`, `BattleHudView`):**
   - Verified `IconType == 0x17` (`MsGetRamChrIconType`, `b.Monster`) matches `upstream/ffx-rust/crates/ffx-glue-other/src/h4b_d.rs:393-408` (draws icon `0x1d3`), covering every Cid airship turn (Evrae `hiku15`, Sin Left Fin `ssbt00`, Sin Right Fin `ssbt01`) and nothing else (Sin's Core `ssbt02` and Overdrive Sin `ssbt03` have no Cid battler).
   - **Found & fixed (teardown leak & fallback guard):** `BattleHudView.Dispose()` disposed `_cameraBar` and `_overdrive` but not `_portraits`, leaving portrait `RenderTexture`s, `_airshipMap` reference, and `beginContextRendering` callback alive if the HUD tore down during or after battle. In `BattlePortraits.DrawCell`, `IsAirshipBattler` fell through to the `m149` 1-triangle dummy branch whenever `world.MapInstance` was null/empty; guarded `IsAirshipBattler` as the outer branch so it skips with `"no airship"` instead.

4. **Overdrive Sin (`ssbt03` / `m140`, `NOTE-overdrive-sin.md`):**
   - **Partly verified / not a renderer bug:** Inspected `owner-gallery-overdrive-sin.png`, `before-ssbt03-rem/76-0-0-screen.png`, `after-ssbt03-rem/76-0-0-screen.png`, and `after-ssbt03-classic/76-0-0-screen.png`. The dark-navy slab with two blue struts in the boss-bars gallery shot is confirmed to be the retractable deck canopy (`FBXASC057_0Shape`) left at file origin `(0, 0, 0)` when warping directly to `--battle=76,0,0` from another map without running `ssbt0300.ebp` (and our own direct `--devsave=106 --battle=74,0,0` warp reproduced the exact same unplaced canopy on `ssbt01`). Entering via map 202 (`--portrait-map-jump=202,0 --battle=76,0,0`) retracts the canopy cleanly and renders Sin's head, horns, cityscape, four fins, deck sigil, sunset sky, Overdrive bar, and Sin avatar cleanly in both Remastered and Classic. Attack/Giga-Graviton animations were **not** triggered (partly covered against the note's stretch goal).

## Fixes (each with a test that failed before it)

- `11760de44` — `StateView3D.RootScale` normalized-determinant threshold matching `FieldTransform`, `GameStateView.Interpolates` reflection rejection, and `RetargetRigView.WeaponReturnTarget` handedness snap.
  - Before fix: `.scratch/unity-EditMode.SsA1TPiB.xml` (2 failed: `MirroredRootDegenerateMatrixMatchesFieldTransformIdentityFallback`, `InterpolatesRejectsThreeAxisReflectionFlip`). After fix: `.scratch/unity-EditMode.JWULS3X8.xml` (8/8 passed).
- `b0cfbb061` — Coordinate `SkinMirrorCull.Restore()` with `ActorFader` capture/dispose (`StateView3D.ApplyActorFade`/`DisposeActorFade`), forward `ActorFadeDepth` state via `SetFloat`/`SetTexture` with 0 allocs/errors, bump `SkinMirrorCull.MaterialRevision`, dispose `MirrorCull` before `Fader` in pool/teardown and before destroying the old root in `AttachStandIn`.
  - Before fix: `.scratch/unity-EditMode.9JesEhvw.xml` (failed). After fix: `.scratch/unity-EditMode.TbFZWyf1.xml` (9/9 passed, 0 allocs).
- `03c0d0cf1` + `b00007386` — O(1) `SkinMirrorCull` early-out when no bone/bindpose/hierarchy node is mirrored (Burst mirrored-bone flag packed into bit 30 of `ComputeLocalsJob.SolidCounts` + `BoneDriver.HasMirroredBone` + one-time `InspectInstance`), plus immediate `BattlePortraits.ListOf` refresh on `SkinMirrorCull.MaterialRevision`.
  - Before fix: `.scratch/unity-EditMode.gSlaXZDg.xml` (`BattlePortraitsRefreshesDrawsImmediatelyWhenSkinMirrorCullFlips` failed). After fix: `.scratch/unity-EditMode.VtmsyldZ.xml` (11/11 passed, 0 allocs on fast path) and full filter `.scratch/unity-EditMode.9coBXVoy.xml` (235/235 passed, including `MirroredBoneBlendTests`).
- `4f753d992` — `BattleHudView.Dispose()` calls `_portraits.Dispose()`, and `BattlePortraits.DrawCell` keeps `IsAirshipBattler` as the outer branch (`AirshipBlockReason`) so missing/loading maps never fall back to `m149`'s dummy mesh.
  - Before fix: `.scratch/unity-EditMode.JFbFOdS5.xml` (`BattleHudViewDisposeReleasesPortraitRenderTargets` failed). After fix: `.scratch/unity-EditMode.9coBXVoy.xml` (235/235 passed).

## Checks and pictures (reviewed head `4f753d992`)

- **Compile:** `tools/unity.sh check` → `FFXU compile ok` (exit 0); `tools/unity.sh build linux64` → `FFXU build linux64: Succeeded (0 errors)`.
- **EditMode suite:** `tools/unity.sh test EditMode "Portrait|BattleInfo|CtbBar|Backface|Winding|Mirror|Pose|Ragdoll"` → **235/235 passed, 0 failed, 0 skipped, 0 inconclusive** (`.scratch/unity-EditMode.9coBXVoy.xml`).
- **Live on `x-left`** (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship-review`, 0 `log-scan` errors on every run, all pictures visually verified in `.scratch/sin-airship/review/`):
  - **Sin's Right Fin — Remastered** (`--devsave=106 --battle=74,0,0 --portrait-target`, stamp `20261214-222440-2552886`, exit 0): `.scratch/sin-airship/review/review-ssbt01-dev-rem/74-0-0-{screen,target,21-cid}.png` — Right Fin upright and solid outside the airship with orange target wrap; Cid slot shows Fahrenheit airship side-on (`framed airship`).
  - **Sin's Right Fin — Classic** (`--classic --devsave=106 --battle=74,0,0 --portrait-target`, stamp `20261214-222450-2557926`, exit 0): `.scratch/sin-airship/review/review-ssbt01-dev-classic/74-0-0-{screen,target,21-cid}.png` — Right Fin upright and solid; Cid shows Fahrenheit airship side-on.
  - **Evrae — Remastered & Classic** (`--devsave=106 --battle=52,0,0`, stamps `20261214-222230-2488730` & `20261214-222332-2519805`, exit 0): `.scratch/sin-airship/review/review-evrae-{rem,classic}/52-0-0-{screen,21-cid}.png` — Evrae and party crisp; Cid slot shows Fahrenheit airship side-on in both looks.
  - **Gemini (mirrored `m184` `[-1,1,1]`) — Remastered & Classic** (`--devsave=106 --battle=79,0,2`, stamps `20261214-222240-2494285` & `20261214-222342-2524567`, exit 0): `.scratch/sin-airship/review/review-gemini-{rem,classic}/79-0-2-screen.png` — Gemini A and mirrored Gemini B upright and solid side-by-side with mirrored weapons and clean CTB avatars in both looks.
  - No owner save copies were needed or created during review.
- **Sweep:** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship-review tools/xleft.sh --host x-left sweep 7 15 27` → `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.222 (0–255)` (`7`: 9.222, `15`: 6.895, `27`: 6.681).
- **Cleanup:** Ran `tools/xleft.sh --host x-left clean --all` (removed 406M) and `--host x-boss clean --all` (nothing present); zero `ffx_528..531` copies in worktree or boxes.

## Follow-ups

1. **Overdrive Sin (`ssbt03`) attack/Giga-Graviton visual check & boss-bars gallery warp:** Trigger Overdrive Sin's attacks (including Giga-Graviton) live in both looks to complete the stretch check in `NOTE-overdrive-sin.md`, and update the boss-bars gallery capture for `ssbt03` (`76,0,0`) to jump to map 202 first so the retractable deck canopy does not sit at `(0,0,0)` in gallery shots.
2. **Mixed-parity single submesh (theoretical):** Per-submesh `CullMode` flipping cannot split a single submesh whose triangles mix both positive-det and negative-det bones; if any future asset does that, it would require submesh splitting or `Cull Off` for that submesh.

## Owner Check

try in build NNN: fight Evrae, Sin's Left Fin, and Sin's Right Fin (save 530) in Remastered and Classic — Cid's CTB avatar shows the Fahrenheit airship side-on in all three fights, Sin's Right Fin (and mirrored fiends like Gemini) render upright and solid with clean targeting, and Overdrive Sin on `ssbt03` renders cleanly in both looks (the dark slab in the boss-bars gallery was the retractable deck canopy from a direct `--battle=76,0,0` warp).
