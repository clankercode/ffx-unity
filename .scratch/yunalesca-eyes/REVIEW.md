land
reviewed head 4081e11d5

Reviewed implementer head `ff8dd0fd2` (branch `lane/yunalesca-eyes`), fixed three classes of issues found during review, and verified everything on `4081e11d5`.

## Findings

1. **Parser contract & overflow (`StateView3D.BoneDriver.TryParseSkeletonElement`).**
   - Checked against `ChrMeshInstances_buildSuffixes_006a2390` (`upstream/ffx-rust/crates/ffx-glue-other/src/h4_j1.rs:409-468`), which computes `skip` past the second joint name's first `_` per `PMeshInstance` and runs `atoi`. Because FFXU parses arbitrary scene/glTF node names, requiring `SkeletonNode<digits>_<uint>` is the right safe subset (0 missed prefixes, 0 false positives across the full census).
   - **Found bug:** On integer overflow (e.g. `"SkeletonNode_9999999999"`), `int.TryParse(..., out element)` returned `false` while overwriting `element` with `0` instead of keeping `-1`.
2. **Dual-skeleton element collisions & unskinned secondary bones.**
   - Independent inspection of `m130.dae.phyre` showed it contains a **full** 481-bone duplicate skeleton (`SkeletonNode_0..480` at nodes 8, 10..489 and `SkeletonNode2_0..480` at nodes 9, 490..969).
   - `BoneDriver` constructor/`Locals`/`Tick`, Burst `PoseBatch` (`ComputeLocalsJob`/`ApplyBonesJob`), `ClassicRigView.ResolveElement`, `StateView3D.TryResolveSnapshotElement`, `GarmentSkin.LegDepth`, `HighDetailClothRetarget.BuildNodeElements`, `ProceduralBlink.TryCreate`, and `BattlePortraits.FindHead`/`FindFace` are transform- or part-scoped and collision-free.
   - **Found bugs in single-element maps and unskinned bone caches:**
     - `ModelRetarget.ReadGltfSkeleton` and `HighDetailClothRetarget.ReadBoneWorldMatrices` unconditionally overwrote `result[elems[i]] = ...`, so `SkeletonNode2_*` appearing later in `nodes` (as in `m130`) clobbered primary bones' transforms, parent chains, and `Skinned` flags.
     - `BoneDriver.AttachClipBases` skipped unskinned `SkeletonNode2_*` nodes whenever `_clipNodeByElement` already contained the element from `SkeletonNode_*`, and `EnsureReserveHolderCache`/`PartyPickerStage.IndexAllBones` checked `Bones.ElementTransform(elem) == null` (per-element, O(N)) instead of `!Bones.TryMappedElement(t, out _)` (per-transform, O(1)).
     - `BoneDriver.ElementTransform`, `StateView3D.ActorRawBoneTransform`, `BoneDriver.AttachClipBases`, `EnsureReserveHolderCache`, `RigMappedView.Create`, and `PartyPickerStage.IndexAllBones`/`IndexNodes` depended on hierarchy/part order rather than preferring primary `SkeletonNode_N` over numbered copies `SkeletonNode2_N`.
3. **Remaining hardcoded `"SkeletonNode_"` sites across `Runtime/`.**
   - `BattlePortraits.cs:1931` still passed `BoneName + element` (`"SkeletonNode_" + element`, allocating a string) into `PortraitBody.Sample`, which compared `bones[k].name == headBone` (`PortraitFraming.cs:229`) and would miss a numbered skeleton head bone.
   - `GarmentSkin.cs:25` left dead `internal const string NodePrefix = "SkeletonNode_";`.
   - `Modding/FollowSmoothSelfTest.cs:199-229` still built and matched `"SkeletonNode_" + element` via a string cache.
   - Verified non-issues kept as-is: `StateView3D.cs:3760/3766` and `PartyPickerStage.cs:1426/1432` construct Wakka's (`c005`) synthetic pruned leaf bones (`"SkeletonNode_56"`/`"SkeletonNode_57"`) with canonical names; `native/ffx-import/src/chars.rs:433` is offline `chr-motions` glTF animation export only.
4. **Class census verified independently.**
   - Checked all 872 `/chr/` `.dae.phyre` models via `ffx-import model` (857 with meshes; 15 without `PMeshSegment`: `m999`, `c051`, 13 `skl/k*`) plus all 60 `/btlmap/` `.dae.phyre` models: 857 `/chr/` models use `SkeletonNode_`, **only 1 (`m130`)** uses a numbered copy (`SkeletonNode2_`, 481 overlapping elements), 0 other numbered prefixes, 0 `Skeleton*` nodes in `/btlmap/`, and 0 false positives across all 291 other non-mesh node names (`persp`, `top`, `side`, `front`, `_MeshNode0/1/5`, `group`, `persp1`).

## Fixes (commits)

- `ae185deea` — `lane(yunalesca-eyes): fix skeleton parser overflow and add primary flag`: replaced `int.TryParse` with a single-pass overflow-checked ASCII accumulator guaranteeing `element = -1` on overflow, added `out bool isPrimary` overload, and added overflow, `isPrimary`, and `AllocCounter` zero-allocation tests in `CharacterPoseTests`.
- `e87abc0b9` — `lane(yunalesca-eyes): prevent dual-skeleton element collisions in maps`: preferred primary `SkeletonNode_N` over numbered copies regardless of node/hierarchy order across `ModelRetarget`, `HighDetailClothRetarget`, `StateView3D` (`ElementTransform`, `AttachClipBases`, `EnsureReserveHolderCache`, `ActorRawBoneTransform`), `IRigView.RigMappedView.Create`, and `PartyPickerStage` (`IndexAllBones`, `IndexNodes`); switched reserve/picker unskinned checks to per-transform `TryMappedElement`; kept unskinned secondary nodes in `_clipNodes`; added `DualSkeletonMapsPreferPrimaryAndNeverClobberOrDropSecondaryNodes` test (`4081e11d5` sets `kind: "creature"` for `RigMap.Parse`).
- `d44afeae9` — `lane(yunalesca-eyes): remove remaining hardcoded SkeletonNode_ lookups`: added element-based `PortraitBody.Sample(model, int headElement)` using `TryParseSkeletonElement` (primary-first, numbered fallback), updated `BattlePortraits.cs:1931` to pass `element` directly and removed unused `BattlePortraits.BoneName` and `GarmentSkin.NodePrefix`, updated `FollowSmoothSelfTest.FindSkinBone`, and added `PortraitBodySampleMatchesNumberedSkeletonHeadBone` in `PortraitFramingTests`.

## Pictures

- **Implementer stills checked:** `.scratch/yunalesca-eyes/before-p3/` shows empty see-through eye sockets (floor/pillars visible through the sockets) and missing tongue in both Remastered and Classic; `after-p3/` restores both glowing green eyes and the tongue.
- **Independent captures on `x-left` from `4081e11d5`:**
  - Yunalesca Phase 3 (`.scratch/yunalesca-eyes/review-p3/{wide,face,eyes}-{remastered,classic}.png`, `eyes-x1.png`, `eyes-x4.png`; log `.scratch/xleft/20261214-144355-2916546.log`, upd 789): `m130` `driven 414 of 481 element(s): 404 posed, 2 without an element, 8 identity [0 1 2 3 0 1 2 3]`, `size game 32.28 drawn 32.28 ratio 1.00`, `MeshNode2Shape` at `(-3.28, 6.22, -20.12)`. Glowing green eyes sit cleanly inside both sockets (including mid-squint at ×1 and open at ×4), tongue sits inside the mouth between the lower fangs, nothing else shifted in either look; field `/map/dome/dome03/` (all 7 party models `c001..c007`) and battle party/weapons all pose at `ratio 1.00`.
  - Field + other boss with HD faces/hair on (`--high-detail-field-models=on`, `.scratch/yunalesca-eyes/review-boss-hd/{field-01,wide-remastered,wide-classic,face-remastered,face-classic}.png`; log `.scratch/xleft/20261214-144432-2929288.log`): Besaid Beach `/map/bsil/bsil00/` swaps Tidus `c001->c101` (`exact=126, fingers=40, jaw=1`, `surfaces=4`, blinking on elements 131/132, `ratio 1.00`) and Wakka `c005->c105` cleanly; Kilika boss battle `11,0,0` (Sinspawn Geneaux `m102` + tentacles `m103` + party `c001/c002/c003/c005` + bound weapons, both looks) poses cleanly at `ratio 1.00` with 0 exceptions.

## Cost

- `TryParseSkeletonElement` runs only at model/rig/portrait setup (never in per-frame `BoneDriver.Tick` or Burst `PoseBatch.Execute`, which read pre-parsed integer `Element`s), and allocates 0 bytes. Removing `BoneName + element` in `BattlePortraits.cs:1931` and `Substring` in `FindHead` eliminates previous setup string allocations too.
- On `m130`, `BoneDriver` already tracked all 414 bones; posing the 21 active `SkeletonNode2_*` joints adds 21 `ComputeLocalsJob` matrix decodes on update frames, 0 extra `TransformAccessArray` entries, and 0 managed allocations.
- Verified by `CharacterPoseTests.TryParseSkeletonElementAndDualSkeletonPosingAllocateZeroBytes` (`AllocCounter`): 0 bytes across 1,800 parses, 0 bytes across 20 steady-state dual-skeleton `BoneDriver.Tick` calls, and 0 bytes across 20 steady-state dual-skeleton Burst `PoseBatch.Execute` calls.

## Checks

- `tools/unity.sh check` (`.scratch/yunalesca-eyes/review-check.log`): `FFXU compile ok`.
- `tools/unity.sh test EditMode "CharacterPose|Backface|HiddenPart|ClassicMaterial|RigMap|Portrait|ClothGarment|Retarget|PartyPicker|Blink"` (`.scratch/yunalesca-eyes/review-editmode.log`): **202 passed, 0 failed, 5 pre-existing ignored** (game-cache census tests).
- Fresh `tools/unity.sh build linux64` (`.scratch/yunalesca-eyes/review-build.log`): `Succeeded (0 errors)`; synced to `x-left:/data/shared/ffxu-runs/yunalesca-eyes-review/player (4081e11d5)`.
- Live Yunalesca Phase 3 self-test on `x-left` (`.scratch/yunalesca-eyes/review-p3-run.log`): `PASS (phase MaxHp>=60000 captured (m130))`, `log-scan: ok (0 exceptions)`.
- Live Besaid HD field + Sinspawn Geneaux boss self-test on `x-left` (`.scratch/yunalesca-eyes/review-boss-hd-run.log`): `PASS (phase MaxHp>=1 captured (m102))`, `log-scan: ok (0 exceptions)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yunalesca-eyes-review tools/xleft.sh --host x-left sweep 7 15 27` (`.scratch/yunalesca-eyes/review-sweep.log`): **3/3 PASS, 3 exact map/update matches**, median/worst mean RGB diff `6.897 / 9.332` (`7: 9.332`, `15: 6.897`, `27: 6.681`).
- Privacy check: `python3 -I tools/check-privacy.py` clean; both `x-left` and `x-boss` cleaned (`clean --all`); temporary `.build/player/linux64` and intermediate Unity logs removed.

## Follow-ups

None.

## Owner check

Try in build NNN: fight Yunalesca (`dome06`) through Phase 3 in both Remastered and Classic at ×1 and ×4 — both glowing green eyes fill her sockets (no floor or pillars visible through them) and her tongue sits cleanly inside her mouth, with no regressions on party models (including HD field models) or other bosses.
