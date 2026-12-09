review look-switch-mesh: land with follow-ups
e71d96cd

# B188 look-switch-mesh review (Opus medium)

Reviewed `git diff ffxu-dev...HEAD` at 80d8ea7c (ffxu-dev 3e4ea581 already merged; no new merge needed).

## Findings and fixes

1. **Fixed, e71d96cd: a refused mesh swap was silent, and every real swap copied `smr.bones`.**
   (`ClassicLibrary.cs:681-705`, `SwapSkinnedMesh`.) When `SwapSkinnedMesh` refused a mesh because its bindposes did not
   match, the old mesh kept drawing, which is correct, but nothing logged the refusal. Hands or foliage could stay on
   the wrong detail level with no trace. Separately, `smr.bones` returns a new array on every read, so each real swap
   allocated (the "zero-alloc" claim only covered `GetBindposes`). Now:
   - the check compares `target.bindposeCount` with the drawn mesh's `bindposeCount`, and reads `smr.bones` only when
     the drawn mesh has none;
   - a refused swap logs one warning per target mesh (`ffx mesh swap: refused …; keeping …`);
   - the bindpose scratch list is gone.

   New test: `LookSwitchMeshTests.RefusedSkinnedMeshSwapKeepsOldMeshAndLogsOnce` (3 refusals → 1 warning, old mesh kept).
2. **Class fix: no other bugs found.** I traced every path that pools, reuses or swaps an actor:
   - `Pool` (via `ReleaseNode`, `RetireUnseen`, `InstallClaims`, `ReleaseClaims`, `DrainSpareLoads`) and
     `ClaimForHold` call `ResetBindings`.
   - Rent, attach, claim install, retire, the detail sync and `SetOverride` (ragdoll / `OwnsRoot`) bump
     `ActorClothRevision`.
   - Look and detail changes are covered by `LiveLook.Revision` and `ModelDetailSettings.Revision`.
   - Every actor that is not shown, including the reserve-portrait slots, now goes through `DisableActorCloth`.

   B172 clip overrides and the B176 jaw layer only move bones; they never swap a mesh or touch cloth, so they need no
   reset. There is no rebuild every frame: `Tick` commits the revisions only when it ran, and the revision bumps only on
   events. One exception: `SyncActorDetailMeshes` bumps the revision every frame while `_detailMeshSyncPending` waits
   for a smoothing worker. That is a bounded few frames after a toggle; a follow-up below covers it.
3. **Mesh swaps:** blend-shape weights are kept and the code is IL2CPP-safe (no reflection or generics over value types
   at runtime). `FoliageRuntime.Apply` skips null meshes. `MeshFilter` parts in `ApplyInstanceMeshes` now skip null too.

## Overlap with B185 hair (not landed; `/data/projects/ffx-unity-wt/hair` at 557c75ac, read only)

- **`ClassicLibrary.cs` `ApplyInstanceMeshes`: direct textual conflict.** B185 keeps the old line
  `if (!ReferenceEquals(smr.sharedMesh, target)) smr.sharedMesh = target;` after its new hair block, and B188 replaces
  that line with `SwapSkinnedMesh(smr, target);`. Resolve by keeping B185's `GetOrCreateHairWeighted` block and then
  calling `SwapSkinnedMesh(smr, target)`. B185's hair clone (`Object.Instantiate`) keeps the bindposes and blend shapes,
  so the guard passes. B185 sets `instance.HairInfo` and `HairRenderer` before the swap. If a swap were ever refused,
  `HairInfo` would describe a mesh that is not drawn, so the merger should set them only when `SwapSkinnedMesh`
  returns true. B185's new fields (`_hairMeshes`, `HairInfo`, `HairRenderer`) sit away from B188's statics near the
  end of the class: no conflict there.
- **`ClothView.cs`: adjacent hunks, a likely textual conflict in the field block.** B188 adds `_resetBlock`,
  `ResetBindings`, `NeedsRebuild` and `_lastNext` around `_frames` / `_dispOffsets`. B185 adds `ClusterFilterState`
  and `_clusterFilters` in the same place. Keep both.
- **`ClothView.cs`: semantic interaction.**
  - B185's `_clusterFilters` is keyed by (slot, bone, cluster) and cleared only on a level change. B188's
    `ResetBindings` and revision rebuilds do not clear it.
  - When a slot's instance is pooled and a different model is rented into the same slot within the same game update,
    the forced rebuild hits B185's `LastUpdate == cur.Update` path and reuses the previous model's filtered
    displacement. That lasts one frame; the next update snaps, because the bone jump breaks contiguity.
  - Suggested fix in the second lane: clear `_clusterFilters` entries for a slot when `ActorClothRevision` changes, or
    key the filter by the instance.
- **B188's audit still fits B185.** B185 changes the displacement slots from `TotalSlots` to `Clusters.Length` (uv2.x =
  `cluster.SlotIndex`). The audit's `idx = cb.x + uv.x < liveCount` check and its 15 u displacement cap still hold:
  B185 soft-saturates to `MaxDisplacement`.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` before and after the fix. One try failed on a Unity "Internal build system
  error … reading the binlog" with no C# errors; the rerun was ok.
- `tools/unity.sh test EditMode "Look|Classic|Model|Skin|Anim|Cloth"`: before 306 total / 300 passed / 0 failed /
  6 skipped; after 307 / 301 / 0 / 6. The new test passed.
- `--selftest-look-switch-mesh --devsave=33` on x-boss (hidden, e71d96cd player):
  `ffx selftest: PASS (look-switch-mesh: switches=188 framesAudited=339 badSkin=0 badCloth=0 badFoliage=0 badVisual=0)`.
  The log scan found 0 exceptions and no `ffx mesh swap: refused` line.
- `tools/xleft.sh sweep 7 15 27` (x-left, e71d96cd): 3/3 PASS, 3 exact map/update matches, mean RGB 9.386 / 6.897 /
  6.666 (≤ 12/255).
- Cost: I did not re-measure. My fix costs nothing per frame: it runs only on a real swap and does one fewer
  allocation. The lane's steady-state figures (x-left, exclusive) are main-work 2.437 ms Remastered and 1.878 ms
  Classic. It reported presses 2-5 at about 2.3-2.4 ms main work, but **not press 1**, so the B75 comparison
  (Rem→Cla press 1, 12-14 ms) is unproven. See the follow-ups.

## Owner check (next build)

With High-detail field models on, walk from Mi'ihen Highroad `mihn07` into `mihn08` at ×1 and ×2. Press F7 repeatedly,
both walking and paused in Free Camera, while crossing a room exit, and right after a battle. Confirm:
- no cloth ribbons or vertices stretch across characters or down legs;
- hands and plants stay intact with no single-frame spikes.

## Follow-ups

1. Measure the first F7 press (Rem→Cla press 1) against B75's 12-14 ms, x-left `--exclusive`, before and after B188.
2. `StateView3D.SyncActorDetailMeshes` bumps `_actorClothRevision` on every frame while a smoothing worker is pending.
   Bump it only when a mesh actually changed (`ApplyInstanceMeshes` could return a changed flag).
3. When B185 lands second: resolve `ApplyInstanceMeshes` through `SwapSkinnedMesh`, and clear `_clusterFilters` per
   slot on actor revision changes (see above).
4. `ClothView.AuditBindings` allocates its lists on every call. It only runs from the self-test, but give it reusable
   lists if it is ever called per frame.
