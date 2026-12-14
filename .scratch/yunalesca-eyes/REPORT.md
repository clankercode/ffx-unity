ready ff8dd0fd2

**Cause.** Yunalesca (`m130`) splits Phase 3 eyes and tongue into a second skinned mesh, `MeshNode2Shape` (`ffx_model_id=2`, 25 joints `SkeletonNode2_*`, material 7: eyeballs `SkeletonNode2_22`/`25`, tongue `SkeletonNode2_19`, `156..161`), while `MeshNode0Shape` (387 joints `SkeletonNode_*`, materials 0–6) holds her body and open geometric eye sockets. The game (`ChrMeshInstances_buildSuffixes_006a2390`) parses bone elements past the prefix's `_`, whereas FFXU hardcoded `StartsWith("SkeletonNode_")`. All 25 `SkeletonNode2_*` joints got `element = -1` and stayed frozen under the floor (`center=(0.00, -39.21, 14.47)` vs eye bones at `y = +10..13`), leaving empty eye holes and no tongue in both Remastered and Classic. Ruled out materials, blend/queue/alpha, `HiddenParts`, `CHR_TEXTURE_ANIMATION` (opaque `alpha=255` eye texels on `m130.dds`), and Remastered passes (`hidden models none`; both looks identical).

**Fix.** Added zero-alloc, IL2CPP-safe `StateView3D.BoneDriver.TryParseSkeletonElement` matching `SkeletonNode<digits>_<uint>` and replaced hardcoded `"SkeletonNode_"` parsing across `StateView3D` (`BoneDriver`, managed `Tick`, Burst `PoseBatch`, `AttachClipBases`, `EnsureReserveHolderCache`, `ActorRawBoneTransform`, `TryResolveSnapshotElement`), `ClassicRigView`, `IRigView`, `GarmentSkin`, `HighDetailClothRetarget`, `ModelRetarget`, `ProceduralBlink`, `BattlePortraits`, `PartyPickerStage`, and `PoseSelfTest`. Added `--pose-wait-max-hp=N` (`--pose-closeup-bones`, `--pose-phase-speeds`) to `PoseSelfTest.cs` and `docs/dev-tools.md`. Stayed in C# because bone posing runs hot per frame in `BoneDriver`/`PoseBatch` on Unity `Transform` arrays.

**Census.** All 872 `chr/` `.dae.phyre` models (857 with meshes, 340 monster models): 857 use `SkeletonNode_`, 1 (`m130`) also uses `SkeletonNode2_`, 0 duplicate node names, 0 false positives. Monster materials (1379 across 340 models): `CHR_TEXTURE_ANIMATION` 154, `ALPHA_ENABLED` 236, `DOUBLE_SIDED` 15, `depth_write=false` 0.

**Pictures** (`--devsave=100 --party=00020401030506ff --battle=72,0,0 --selftest-pose --pose-wait-max-hp=60000 --pose-closeup=m130 --pose-closeup-bones=22,25`):
- Before (`.scratch/yunalesca-eyes/before-p3/{wide,face,eyes}-{remastered,classic}.png`, log `.scratch/xleft/20261214-140326-1992020.log`, upd 785 `0x10821003`): 27 unmapped bones, `MeshNode2Shape` at `y = -39.21`, empty eye holes and no tongue in both looks.
- After (`.scratch/yunalesca-eyes/after-p3/{wide,face,eyes}-{remastered,classic}.png`, `eyes-x{1,2,4}.png`, log `.scratch/xleft/20261214-135327-1758883.log`, upd 776 `0x10821003`): 404 posed (2 unnamed roots), `MeshNode2Shape` at `(-2.73, 6.86, -20.04)`, glowing green eyes and tongue restored in both looks and at ×1/×2/×4.

**Tests & sweep.**
- EditMode (`CharacterPoseTests`): `NumberedDuplicateSkeletonHierarchyIsPosedAlongsidePrimarySkeleton` + `TryParseSkeletonElementMatchesPrimaryAndNumberedCopyNames` failed before (`test-red.log`), passed after (`test-merged.log`: 109 passed, 0 failed, 4 pre-existing ignored across `CharacterPoseTests|Backface|HiddenPart|ClassicMaterial|RigMapTests|PortraitFramingTests|ClothGarmentTests|RetargetTests`).
- `tools/unity.sh check` (`check-merged.log`): ok on `3b177a0f0` (`ff8dd0fd2` adds only B328 brief).
- `sweep 7 15 27` (`sweep.log`): 3/3 PASS, 3 exact map/update matches, median/worst RGB diff 6.893/9.261.
- Privacy clean; `x-left` and `x-boss` cleaned (`clean --all`).

**Left in `.scratch/`.** Cited evidence only: `.scratch/yunalesca-eyes/` (`before-p3/`, `after-p3/`, `test-red.log`, `test-merged.log`, `check-merged.log`, `sweep.log`, `STATE.md`, `PROMPT.md`, `REPORT.md`) and `.scratch/xleft/` (`20261214-140326-1992020.log`, `20261214-135327-1758883.log`).

**Follow-ups.** None.

**Owner check.** Try in build NNN: fight Yunalesca (`dome06`) through Phase 3 in both Remastered and Classic at ×1–×4; both glowing green eyes fill her sockets (no floor behind them) and her tongue sits in her mouth.
