review hd-sleeves: land with follow-ups
53a56e88

# Review: B194 `hd-sleeves`

Independent review of `lane/hd-sleeves` (submitted at `1993dc44` / `REPORT.md` `4d4b5055`; reviewed and fixed through `53a56e88`).

## Findings and fixes

1. **High — Native memory leak on Unity Editor exit and unpruned room caches (`777b6098`)**
   - `ClothFallbackJob.cs:174`: `Hook()` subscribed only to `Application.quitting` and `beforeAssemblyReload`, omitting `EditorApplication.quitting`. The baseline EditMode test run exited with `Leak Detected : Persistent allocates 19 individual allocations` (`NativeArray: 572700` B — all 19 persistent `NativeArray` fields in `ClothFallbackJob`).
   - `ClothFallback.cs:629,646` and `ClothView.cs:383,1548`: `ClearCaches()` did not call `ClothFallbackJob.Dispose()` (contradicting its doc comment) or clear `WarnedUnreadable`; `ClothView.Dispose()` did not release the shared job buffers; `Prune()` was only triggered past 512 topologies and never pruned `WarnedUnreadable` or `_packed` on room changes.
   - **Fix:** Hooked `UnityEditor.EditorApplication.quitting += Dispose`, disposed job buffers in `ClearCaches()` and `ClothView.Dispose()`, removed dead `_packedSlot`/`_packedEdge` lists, and called `ClothFallback.Prune()` on room change (clearing dead `Mesh` entries from `Topologies`, `Bodies`, `WarnedUnreadable`, and `_packed`).
   - **Verification:** `ClearCachesDisposesNativeBuffersAndAllowsReallocation` and `PruneClearsDestroyedMeshesAcrossTwentyRoomChanges` pass; post-fix EditMode run logged 0 `Leak Detected` lines (`NativeArray: 540` B).

2. **Medium — Double-snap and backwards game time on multi-frame cuts (`01c69d53`)**
   - `ClothView.cs:573` / `ClothFallback.cs:92`: `FallbackClock` cleared `cut` after the first rendered frame of a `view.Cut` update, then used `!cut` (instead of `!view.Cut && !roomChanged`) to compute `gameTime`. On frame 2+ of a cut update at >30 fps, `gameTime` interpolated backwards from `now.GameTime` toward `prev.GameTime`, making `ClockStep` see `delta < -0.001`, fire a second spurious cut snap, and step `_clockLast` backwards.
   - **Fix:** Extracted `ClothFallback.StepClock` using `!viewCut && !roomChanged`, holding `gameTime` at `nowTime` for all frames of a cut update until the next update arrives.
   - **Verification:** `MultiFrameCutSnapsOnceAndDoesNotGoBackwards` passes.

3. **Medium — Camera-mode rebuild while paused, sticky `Reentry` flag, hand-off tail step, and stale state (`53a56e88`)**
   - `ClothView.cs:259` and `EffectsRuntime.cs:79`: `NeedsRebuild` did not include `GameStateView.OwnCamera`, so switching Game ↔ Free/Third while paused/frozen (Free camera freezes the game) left `_fallback` stale.
   - `ClothView.cs:707`: `entry.Reentry` stayed `true` on `_fallback[k]` across all subsequent between-update frames of the same update at >30 fps, inflating re-entry stretch/trace and forcing `fresh = true` on later frames.
   - `ClothFallback.cs:514,567,889`: `GameDrew` allocated `State` and copied every game cloth texel even when `!Enabled` (`--no-cloth-fallback`); left `st.Running = true` on frame gaps; never cleared `st.OffScreen` when the game resumed drawing an actor; and `HasGame` was not scoped to `_roomGeneration`.
   - `ClothFallback.cs:1156`: `BlendInto` used `left / (HandoffUpdates + 1f)`, ending update 6 at `kc = 1/7` (~14%) and stepping discontinuously to `0` on update 7. Changed to `(left - 1) / (float)HandoffUpdates` and `left / (float)HandoffUpdates` so the 6-update hand-off is continuous from `1.0` to `0.0`.
   - `ClothFallback.cs:745,804` and `ClothFallbackJob.cs:223`: added `(uint)boneIndex < (uint)len` bounds guards in `PoseNow`, `SkinNow`, and `StepJob`.
   - **Verification:** `NeedsRebuildTriggersOnOwnCameraSwitch`, `GameDrewSkipsRecordingWhenDisabledAndClearsStaleState`, and `HandoffBlendReachesZeroContinuouslyOnFinalUpdate` pass.

## Audit of rules, safety, integrations, and scope

- **Gates and solver rules:** `ClothView` gates (`!a.Drawn && GameStateView.OwnCamera` for classic, plus `!transfers` for the 8 unmatched `c10x` parts) keep the game's camera untouched for `c00x` models (including B159 wider-viewport actors). `ClockStep` (>0.35 s cut) runs before `PinJumpBind` (`max(4, 600 × gameDt)`, 40 paused) in both solvers. Managed and Burst solvers match line-for-line (`TheBurstStepMatchesTheManagedStep`: max diff `4.20e-5` units). `WeldedBind = 0.01` excludes 0–2.4% welded/near-welded edges from stretch diagnostics while still simulating them safely. `MaxSlip` (velocity relative to anchor pin) avoids false positives on fast character runs while catching flung vertices (`1071` vs limit `400`).
- **Jobs, memory, and IL2CPP/C# 9:** `StepJob` writes disjoint per-surface slices `[Slot, Slot + Count)` and `Results[k]`, completes synchronously via `.Schedule(n, 1).Complete()` (never left running across room changes, look switches, or reloads), uses blittable Burst types only, C# 9 syntax only, zero per-frame GC allocations, and zero leaks across 20 simulated room changes.
- **`CameraModes.cs` and `PartyHairRuntime.cs`:** `CameraModes.cs:312` (`if (StateView3D.Instance is { CloseUp: not null }) effective = CameraMode.Game;`) is strictly test-only (`CloseUp` is null in normal play) and keeps `Drawn` intact so close-up checks work in Third camera without affecting play or B203/B198. `PartyHairRuntime.cs:174` (`a.Hidden != 0 && !ownCamera`) leaves Game camera unchanged and lets camera-culled characters' hair move in Own cameras (`!f.Shown` still rejects event/script hides).
- **Merges:** Verified `bc9d8b14`, `824b8825`, and `9db4a36e` preserved B198's pin cache in `HighDetailClothRetarget.cs`, B201's double-buffered texel cache in `ClothView.cs`, B202 smoke jobs, and B203 retarget-snap. `ffxu-dev` moved by one docs-only commit (`a2eb2872`), so no code merge was needed.
- **Settings assets:** Zero `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset`, or `Packages/` changes in `git diff ffxu-dev...HEAD`.

## Pictures and live results (at `53a56e88`, x-left)

All review strips kept in `.scratch/hd-sleeves/review-pics/`:
- `kino07-yuna-right-before-game-after.png`, `kino07-yuna-left-before-game-after.png` (devsave 44, Third, Remastered, high-detail): before, Yuna's kimono sleeves stick straight out horizontally; after, they drape down naturally with gravity during the Sending dance, matching the game's cloth.
- `kino07-yuna-walk-after-4frames.png` (4 frames from 313-frame walk/dance clip): smooth swing through arm raises and rest, no stretching or body clipping.
- `bvyt09-yuna-right-before-game-after.png`, `bvyt09-kimahri-right-before-game-after.png` (devsave 73, Third, Remastered, high-detail): Yuna's flared sleeve hangs naturally; Kimahri's spiked shoulder mane and loincloth drape virtually identically to the game's cloth.
- `classic-on.png`, `classic-off.png`, `classic-diff.png` (devsave 44, Classic, high-detail off, Game camera, `--hold-shot --hold-update=120`, with vs without `--no-cloth-fallback`): visually identical Tidus/Lulu/Seymour cloth; mean abs RGB diff `0.38/255` solely from 1-frame save-sphere/breathing phase jitter across separate loads.
- **Live orbit/census/switches (`--selftest-hd-sleeves`):**
  - **kino07 (devsave 44):** Third 897/897 culled driven, 0 bind-pose, 25 re-entries, reentry peak stretch `1.35` (≤1.5), orbit peak `1.41` (≤3), slip `41` (<400); Free 386/386 driven, 0 bind-pose, 38 re-entries, peak `1.35`, slip `1`; switches 0 skinned, 0 stretch, 0 slip. (Known accuracy follow-up: ×1 mean `2.13` vs `3.64` better, p95 `10.83` vs `12.50` misses 0.8× margin; ×2 `1.30` vs `1.40`; ×4 0 samples in scene event.)
  - **bvyt09 (devsave 73):** Third 148/148 driven, 0 bind-pose, 5 re-entries, reentry `1.12`, orbit `1.37`, slip `16`; Free 123/123 driven, 0 bind-pose, 34 re-entries, peak `1.35`, slip `1`; accuracy ×2 PASS (`1.43` vs `1.40`, p95 `3.86` vs `5.53`), ×4 PASS (`1.93` vs `2.32`, p95 `5.61` vs `9.60`), ×1 fails mean (`1.76` vs `1.43`, p95 `4.55` vs `5.32`); switches 24 surfaces driven, 0 skinned, stretched `0.12%`, slip `10`.

## Cost (kino07, devsave 44, x-left `--exclusive`, 1861×1024 Vulkan, Third camera, Remastered, high-detail on, 5 party, 13 on-screen C# surfaces / 602 free slots, 15 s per pass)

`GPU during the run: others 0.6% on average, 1.8% at most (10:35:36 gnome-shell:1.8), over 35 samples; GPU busy 53% on average; shader clock 800-1335 MHz, memory clock 100-875 MHz; box CPU busy 30% on average, 43% at most`

| Pass | Main work mean (p95) | Render thread mean (p95) | GPU mean (p95) | Cloth tick mean (p95) | Cloth GC B/frame (p95) |
|---|---:|---:|---:|---:|---:|
| off-1 | 3.882 (6.340) | 1.042 (1.380) | 3.604 (4.178) | 0.093 (0.646) | 0 (0) |
| on-1 | 4.258 (6.617) | 1.042 (1.360) | 3.872 (4.197) | 0.410 (0.980) | 0 (0) |
| off-2 | 3.923 (6.310) | 1.035 (1.381) | 3.629 (4.186) | 0.095 (0.660) | 0 (0) |
| on-2 | 4.306 (6.603) | 1.029 (1.388) | 3.856 (4.199) | 0.408 (0.979) | 0 (0) |

Steady-state delta (`on-2` vs `off-2`): main work **+0.383 ms** (p95 **+0.293 ms**), render **−0.006 ms** (p95 +0.007 ms), GPU **+0.227 ms** (p95 +0.013 ms), cloth tick **+0.313 ms**, GC **0 B/frame** (mean and p95 in all passes, including `effects+cloth`). Confirms the lane's claims.

## Checks (at `53a56e88`)

- `tools/unity.sh check`: `FFXU compile ok`
- `FFXU_HD_CENSUS_DIR=.../.scratch/hd-sleeves/cache/chr tools/unity.sh test EditMode "Cloth|ClothFallback|HdSleeves|ModelDetail|Hair|CameraModes"`: **80/80 passed**, 0 failed, 0 skipped (7.27 s), 0 NativeArray leaks (`FortySurfacesStepCheaply`: 0.373 ms/frame, 0 B over 20 warm frames; `TheBurstStepMatchesTheManagedStep`: max diff `4.20e-5`).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, checkpoint matched=True, mean RGB diffs `9.208 / 6.897 / 6.681` (median `6.897`, worst `9.208`, all ≤ 12/255).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

In the next build, load Mushroom Rock Road (`kino07`, after Operation Mi'ihen) or Bevelle (`bvyt09`) with Remastered look and high-detail field models enabled, then switch to Third camera (and Free camera):
- Confirm Yuna's sleeves and skirt, Kimahri's shoulder mane/loincloth, Lulu's skirt, Auron's coat, and Tidus's loose parts hang with gravity and swing smoothly during walks/turns without sticking out stiffly or clipping through bodies.
- Test at ×2 and ×4 speed and toggle pause/Free camera: cloth should stay smooth and never freeze in bind pose after camera switches.
- Rotate between Game camera and Third camera so characters leave/re-enter the game's frustum: confirm smooth hand-off with no pop.
- Toggle F7 (Classic/Remastered) and high-detail on/off while moving, and confirm Classic in Game camera behaves identically to before.

## Follow-ups

- **Drape tuning vs game cloth:** In rooms where the game's cloth moves very little (Yuna standing in `bvyt09`, Auron/Seymour short parts), the C# solver hangs ~0.5 bind units looser than the game's cloth, causing the strict accuracy-vs-bind-pose check to fail in `bvyt09` ×1. Tuning per-part stiffness/bending (or reading game parameters) is a good follow-up.
- **Accuracy self-test timing:** `kino07` ×4 walks into a room event before sampling; reorder ×4 earlier or run in a quiet room.
- **Optimization / polish (low priority):** Run `Start`'s 36-step settle inside the Burst job to reduce cut/re-entry main-thread spikes; store hand-off `Offset` in dominant-bone local space; drop zero-weight slots (`Rep = -1`); test chocobo/Shoopuf/airship fast-mover pin speeds against the 600 u/s warp threshold; extend fallback to displacement-driven hair (Wakka `c105`) while culled.
