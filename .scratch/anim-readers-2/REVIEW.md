review anim-readers-2: land with follow-ups
6c410166 (reviewed 408058f2 + 1 review fix; Opus medium, trial 3)

## Findings

1. **Fixed (6c410166): classic ragdoll plans read the wrong mesh.** `RagdollModels.Of` now measured through
   `ClassicRigView.SkinnedRenderers` (`RagdollPlan.cs` `MeasureSkins`), which takes each renderer's `sharedMesh`. Before,
   the code measured `ClassicLibrary.Part.Mesh` (the stored mesh). Ragdolls only run in Remastered, where smooth hands
   (default on for c*/n*) and cloth draping swap `sharedMesh` (`ClassicLibrary.cs:496-505`), sometimes asynchronously.
   So a classic plan depended on the mesh swap and its timing, not the model. Now a non-replacement rig measures the
   stored meshes (`RagdollPlan.Measure(IRigView, …, classicModel)`, `RagdollModels.Of(world, …)` passes
   `world.ActorModel`). Test `ClassicRagdollPlanMeasuresStoredMeshNotSwappedRendererMesh` swaps in a 1.5× mesh and
   requires the same size, binds and plan.
2. **Classic-equal tests (check 1):** they compare against the old direct calls (`RagdollPlan.Measure(inst)`,
   `BodySampler.Sample(inst)`, `PortraitBody.Sample(inst, null)`, `GameBonePose` + inverse), not new code against itself.
   But the fixture's renderer mesh equals `Part.Mesh`, which is why finding 1 slipped through. BodySampler and
   PortraitBody keep the old path on Classic (`!rig.Mapped` → instance path), so those are fine.
3. **Classic hot paths:** no new allocation. `RetargetJob`'s override branch runs only for retargeted actors.
   `ClothChains` exists only on replacements (`_replacementClothCount == 0` on Classic). `PlaceOnSockets` is never
   reached by Classic props. `PoseJobs.Execute` now loops the actors twice (`PoseJobs.cs:582-637`), which is a few field
   writes per actor and negligible. `BattlePortraits`/`SyncListMapped` is a bool compare per frame.
4. **Override before sockets (check 3):** with no override, `OverrideOffset = -1`, so no blend and no change. A
   non-direct override blends the globals after `Output` is written, so `GamePose`/`WeaponReturnTarget` still read the
   pure game pose. A direct override defers the sockets until after `AfterActors`. The order is right.
5. **`ClothChains` (check 4):** fixed per-chain arrays, no per-frame allocation, `dt` clamped to 0.05 s, reset on cut,
   on pool (`StateView3D.cs:2307`), and when a tip jumps more than 10 lengths. Never created on Classic. `ClothView`
   skips replacements (unmatched=0).
6. **Direct reads left (check 2 grep):** `"SkeletonNode_"` survives only in the classic resolvers (`IRigView.cs`,
   `StateView3D.cs`, `ModelRetarget`, `ProceduralBlink`). `world.ActorModel` still feeds `FindTip`
   (`RagdollDirector.cs:166`), the aeon landing bounds (`:642`) and the weapon part count (`:827`). These are
   weapon/aeon parts, not shown-body bones, so they are acceptable. Follow-up below.
7. **Note (not fixed):** the live x-boss stand-in run gave handBack 0.23 / weaponJump 0.40. The lane's x-left run gave
   0.03 / 0.09. Both pass the self-test, and the fix doesn't touch the stand-in path, so this is likely box or timing
   variance. Worth one look in lane 9-10.

## Checks

- `tools/unity.sh check`: FFXU compile ok (before and after the fix).
- `test EditMode "Rig|Anim|Retarget|Pose|Ragdoll|Cloth|Portrait|BodySampler|GroundShadow|Camera"` on 408058f2:
  279 total, 277 passed, 0 failed, 2 skipped. After the fix, `AnimReaders|Ragdoll`: 37/37.
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- Sweep `7 15 27` after the fix: 3/3 PASS, 3 exact map/update matches, median / worst 6.903 / 9.343.
- Live x-boss after the fix (`--devsave=12 --battle=34,0,0 --anim-standin=all --selftest-anim-readers`): PASS;
  portraits `person (rig)` × 3; pyreflies=256 fell=True returned=True; `rig-readers: ragdollModels=5(mapped=3)
  ragdollGrips=2(mapped=2) portraitHeads=3(mapped=3) bodySamplers=1(mapped=1) loopSkipped=11 sockets=5214`;
  log-scan 0 exceptions.
- Still `shots/ragdoll-standin-lying.png` checked: the stand-in lies on the floor holding its weapon, and the CTB
  portraits frame the heads.
- Cost: not re-benched. The fix only affects a one-time ragdoll plan build. The lane's Classic battle row (2.912 ms
  mean, 302.9 fps) is near lane 5's Classic battle (2.844-2.850 ms, ~311 fps). The +0.06 ms is within run-to-run
  spread, and the code adds no per-frame Classic work.

## Follow-ups for lanes 9-10

- Move `RagdollDirector.FindTip`, the aeon landing bounds and the held-weapon part count onto
  `IRigView.SkinnedRenderers` when creature/aeon rigs arrive (lane 9).
- The Classic-equal test fixtures should give the renderer a mesh different from `Part.Mesh`, so a reader that drifts
  to `sharedMesh` fails (done for ragdolls only).
- Look again at stand-in hand-back variance (0.03→0.23) on x-boss.
- `ClothChainDriver` Game mode has no explicit PS2 bindings yet. Content packs need `ClothChainSpec` tables (as the
  report says).
