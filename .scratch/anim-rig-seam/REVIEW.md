review anim-rig-seam: land with follow-ups
c066afd0

Independent Opus-high review of `lane/anim-rig-seam` (ready 72d8b5f2, report 3dab1c8a). ffxu-dev was merged at 1e162fab
with no conflicts. The lane's own review is now `REVIEW-lane.md` (772bd0aa). This review made 3 fix commits and 1 docs
commit on top, listed below.

## Verdict in short

- **Classic is exact.** The classic path computes the same numbers as before the seam, and Classic allocates nothing new
  per frame.
- **Lane fixes.** Four of the lane's five fixes (72d8b5f2) are right. The posed-check fix was half done, and this review
  finished it.
- **Tests.** The lane's tests compared each method with itself. They now pin the pre-seam reader on a swapped driver and
  the grip on an offset socket.
- **Unmappable models.** The missing-map warning for models the catalog can never map is fixed (follow-up 6).
- **Cost.** The Remastered Luca p99 rise is not real: across 5 interleaved exclusive pairs it goes both ways.

## Findings and fixes

1. **Fixed (ad7f4410): shadow feet read an unposed socket node.** 72d8b5f2 added the posed check to `SocketFrame` and
   `NamedElementFrame`, but `GroundShadowView` read the socket's node directly. On a model whose Foot socket sits on an
   attach point no skin follows, the shadow's foot would stay at the bind pose.
   - Fix: `RigMappedView.PosedSocketNode` (`Runtime/Animation/IRigView.cs:133`) falls back to the posed same-named bone,
     the same rule as `SocketFrame`.
   - `GroundShadowView.Named` (`Runtime/Look/GroundShadows/GroundShadowView.cs:50`) uses it. Classic still returns
     null, so the height-band pick runs as before.
   - `Node()` has no callers outside the tests, so it was left as a raw lookup.
   - Test: `RigMapTests.ShadowFeetSkipAnUnposedSocketNode` (`Tests/EditMode/RigMapTests.cs:396`).
2. **Fixed (29555da7): the tests did not pin the readers.**
   - `ClassicSeamMatchesThePreSeamReadersOnASwappedDriver` (`RigMapTests.cs:308`) uses a retargeted `BoneDriver`
     (0→7, 1→3, 3→9, 4→2). It compares `SkinnedElements` with a verbatim copy of the pre-seam
     `CameraModes`/`TryResolveSnapshotElement` rule (d06facf2) and with a hard-coded answer. It also pins the `Skeleton`
     elements and `GameElementPose` against the game matrix.
   - `AGripOnAnOffsetSocketKeepsTheGamesPlaceUnderIdentity` (`RigMapTests.cs:355`) puts a prop on a Hand.R socket with
     offset (0.25,-0.4,0.15). Under identity the prop stays where the game puts it (<1e-4, <0.05°). The socket frame
     would be off by the offset.
   - `StateView3D.CarryGrip` (`Runtime/StateView3D.cs:1835`) was pulled out of `PlaceOnSockets` unchanged so the test
     runs the real code.
   - Mutation check: I broke each reader in turn (the retarget lookup in `ClassicRigView.ResolveElement`, the
     `- gameOffset` in `NamedElementFrame`, the posed check in `PosedSocketNode`). Each new test failed: 0.495 units off,
     "values differ at index 0", and "an unposed socket node gives way". After the revert all pass.
3. **Fixed (ff1e8dcb): follow-up 6, warnings on every start about models that can never be mapped.**
   - `rig_cache_status_for_game` (`native/ffx-import/src/rig.rs:2540`) counts a model without a map as `unmappable`
     when the archive has no `.chr` skeleton for it. The 17 importable models it covers are c801-c807, c811-c817, k201,
     k303 and k403. These no longer count as missing.
   - Both doctor (`ffxu-cli/src/main.rs:176`) and the first run (`ffx-unity-core/src/abi/setup.rs:65`) use it.
   - Test: `rig_cache_status_leaves_out_models_the_catalog_cannot_map` (rig.rs:3377). It has a game-gated part, which
     I showed fails without the archive.
   - Docs: c066afd0 (`docs/dev-tools.md`, stale-maps paragraph).
4. **Checked, right: the lane's other fixes in 72d8b5f2.**
   - **Grip.** It is measured against the game socket frame: `NamedElementFrame` subtracts the game socket's offset.
     Live under identity, w002 on Weapon.R, w066 on Item.L and w041 on Weapon.R each land **0.000** units from the
     game's place. The lane's review had measured 0.018 and 0.025.
   - **"via".** It walks ancestors when Game==Shown and is cached per element in `_via`. `_via` lives on the
     `RigMappedView`, which belongs to one node and its pool key (model), so a model or room change rebuilds it.
   - **F7.** The mapped view is built lazily: `MappedTried` is set in `Attach` and on the first frame with
     `mappedSeam` (`StateView3D.cs:1577`). With the seam off, nothing runs per frame.
   - **Pool.** It clears `Frame` and `FramePrevious` (`StateView3D.cs:2040`).
5. **Checked, right: Classic stays exact (spec §4.7).** I read old against new:
   - `SkinnedElements` is the same rule, moved.
   - `Skeleton` is the same `BoneDriver.List`.
   - `GameElementPose` is `GameBonePose`.
   - Camera and shadows add only a `Mapped` check.
   - The ragdoll grip calls `rig.GameElementPose`, which is `GameBonePose`.
   - Blink lids match the old table on all 7 models.
   - Classic allocates nothing new per frame.
6. **Checked, right: RigMap loading.**
   - It reads FORMAT 2 with mirror-X and the half-turn alignment, through JsonUtility `[Serializable]` classes (C# 9,
     IL2CPP-safe).
   - A missing or failed map keeps the classic path and logs once (`RigMaps.For`).
   - No rig map is read in a Remastered bench without identity (no `ffx rig` lines).

## Checks (on c066afd0 unless noted)

- **Native:** `tools/native.sh clippy` clean. `tools/native.sh test` 389/0/3, exit 0. `cargo test -p ffx-import
  rig_cache_status` 2/0.
- **Unity:** `tools/unity.sh check` compile ok. `tools/unity.sh test EditMode "Rig|Anim|Camera|GroundShadow|Blink|Ragdoll|Motion"`
  188/0/1 skipped, exit 0. The 3 new tests pass.
- **Sweep:** `tools/xleft.sh sweep 7 15 27` 3/3 PASS, 3 exact map/update matches, worst 9.39/255.
- **Self-tests on x-left, headless:**
  - ops-cameras (first and third person) PASS in Classic, Remastered and identity.
  - ground-shadows PASS in all 3.
  - model-detail: PASS in Classic. Remastered and identity with `--md-verify-live` FAIL "live toggle mismatch",
    because the F7-to-Classic mesh stays smooth. **This also fails on 098 (ffxu-dev, 4a5d8892) with the same numbers**,
    so B166 did not cause it. See follow-up 1.
- **Ragdolls, Remastered with a weapon grip:** devsave 7 `--battle=8,0,4` stalls, so I used devsave 12
  `--battle=34,0,0 --party=01000405ff020306`.
  - Without identity: PASS 17/17, 0.137 ms a frame, 0 B.
  - With identity: PASS 17/17, 0.156 ms, 0 B.
  - Weapons w004 and w066 are handed back.
- **Cost: before = progress 098 (4a5d8892), after = this branch, x-left `--exclusive`, interleaved.**

  | Scene | Pairs | Main work mean, before → after (ms) | Main work p99, before → after (ms) | GPU and render | GC |
  |---|---|---|---|---|---|
  | Luca Remastered | 5 | 3.268/3.301/3.281/3.296/3.291 → 3.281/3.310/3.473/3.312/3.286 | 5.01/5.12/5.05/5.23/5.25 → 5.20/5.37/6.03/5.16/4.99 | flat (2.29-2.43 / 0.77-0.82) | 20.5-22.0 KB both sides |

  - Luca Remastered pair 3 ran on a busier box: every system rose, including renderer stages B166 does not touch.
  - Per-system costs in pairs 1, 2, 4 and 5 differ by ≤0.012 ms. **No real change.**
  - Classic luca 2.509 → 2.535 ms mean. kami01 2.989 → 3.028 ms mean, with GPU 0.916/0.917 ms.
  - Classic battle, 3 pairs: 2.545/2.518/2.535 → 2.720/2.567/2.540 ms mean. The first after run was on a busier box
    (CPU 30% vs 24%, `FinishFrameRendering` +0.13 ms). LateUpdate differs by +0.003 ms. Flat.
  - Others' GPU use stayed at 0.6% average and 1.5% at most on every run.

## Follow-ups

1. **model-detail `--md-verify-live` fails on ffxu-dev.** F7 to Classic still shows c001's smooth mesh (10798 v, not
   8769) after 2 frames, and the High-detail model stays c101. It passed on d06facf2. Every commit since then is
   blitz-ui. Either a live-look regression or a 2-frame timing race in `ModelDetailSelfTest.cs:265-304`. Not B166.
2. `is_current_rig_file` (rig.rs:2465) still parses each whole `.rig.json` into a `Value`. Reading only `format` is
   cheap and off the main thread. The lane's report says it already does this, which is wrong.
3. **Nothing uses the mapped path yet except identity.** It waits for:
   - the content-pack loader that registers replacements;
   - lane 4 `RigRetarget`, to drive a shown skeleton that differs from the game's;
   - lane 8, to move the remaining readers (portraits, cloth, see-through) onto the seam.
4. `rag-classic` cannot test the classic-path grip, because ragdolls are off in Classic (`RagdollDirector`). The grip
   is pinned by the EditMode tests and the Remastered run without identity.
5. `RigMappedView.Node()` is still a raw lookup with no callers. Give it the posed rule if a reader starts using it.
