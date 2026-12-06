review hands-smooth: land with follow-ups
172de035

Lane B116 `hands-smooth`, reviewed from its ready head `d2c72c2a` (code `44d0002c`) to `172de035`: 9 review commits and two `ffxu-dev` merges (`7bcf052f`, `172de035`, cleanly keeping both sides of `ClothView.cs` and `StateView3D.cs`). Smooth hands (load-time Loop subdivision on a worker thread, default On in Remastered) and experimental High-detail field models (`c10x` in field rooms only, default Off) meet the owner's decisions and brief. Nothing of the game is committed, `upstream/` is untouched, and `python3 -I tools/check-privacy.py` is clean.

## Findings and fixes (one commit each)

Paths are under `unity/FFXUnity/Assets/FFXU/`.

1. **High. Worker-thread cancellation could poison `_smoothingTasks` or cancel a sibling load.** `Runtime/ClassicLibrary.cs:472-528`, `Runtime/Look/ModelDetail/LoopSubdivider.cs:275-628`. Passing a caller's `CancellationToken` into the shared `_smoothingTasks[source]` task meant a pre-cancelled token synchronously returned a dead `null` task that was then stored permanently, and cancelling one caller aborted the shared work for another instance; `SubdivideHandsData` also had no cooperative cancellation points. Fixed by adding cooperative `CancellationToken` checks to `LoopSubdivider.SubdivideHandsData`, giving `ClassicLibrary.Asset` its own `_assetCancel` disposed in `Dispose()`, and awaiting caller cancellation via `AwaitWithCancellation`. Commits `eaed3d6a`, `f2c64c82`.
2. **Medium. Out-of-range skin bone indices were not clamped/dropped, and cloth-cluster normals could be overwritten.** `Runtime/Look/ModelDetail/LoopSubdivider.cs:625-825`. `SanitizeBoneWeight` and `BlendBoneWeights` did not check indices against `bindposes.Length`, and line 626 overwrote normals for any `splitClusters` vertex even if shared with `clothClusters`. Fixed by validating all bone indices against `bindposes.Length` (dropping invalid weights and clamping zero-weight indices to `0`), preserving `clothClusters` normals, and reading `bindposes` from `sourceMesh` in `DetectHandBoneIndices`. Commit `eaed3d6a`.
3. **Medium. `ClothView` still matched `c00x` PS2 cloth segments on swapped `c10x` models and risked `_unmatched` cache-key collision.** `Runtime/Effects/ClothView.cs:203-275`. Swapped actors now bypass `ClothView` segment matching (disabling `_ClothBase` like the ragdoll path), avoiding both vertex corruption if `(Model, Piece, Count)` ever collided and `_unmatched` key collision with unswapped `c00x`. Commit `3dc202dd`.
4. **Medium. Eager detail-mesh sync on inactive `_actorPool`/`_ready` instances triggered needless work on F7.** `Runtime/StateView3D.cs:1246-1261,1599-1616`. `SyncActorDetailMeshes` now syncs only active `_actors` and `_claimed` instances; pooled/ready instances sync lazily in `TakeStaged` when rented. Commit `454bbebf`.
5. **Low. Per-frame string allocations in `PoolKeyOf` and `CameraModes.SkinnedElements`.** `Runtime/Look/ModelDetail/ModelDetailSettings.cs`, `Runtime/StateView3D.cs:526`, `Runtime/Cameras/CameraModes.cs:631`. Added pre-allocated `ModelDetailSettings.PoolKey` table for the 8 party swaps (`c001>c101`..`c008>c108`). Commit `d1f3ef24`.
6. **Low. `ProceduralBlink` had 150 ms pause drift when `Snapshot.World.Paused` flipped.** `Runtime/Look/ModelDetail/ProceduralBlink.cs:118`, `Runtime/StateView3D.cs:1337`. Passed `World.Paused` for immediate freeze while retaining the 150 ms idle fallback for host-thread pauses; fixed stale header comment omitting `c106`. Commit `8cb954dd`.
7. **Low. Help line and verification gaps.** `Runtime/UI/OptionsPanel.cs:241` updated to state plainly that cloth is static (sleeves/skirts stay rigid) and Kimahri's fingers stay in rest pose (`55275586`). `Runtime/SelfTests/ModelDetailSelfTest.cs:270` now waits for `ActorModel(slot) != null` after `c101` swap so `--md-verify-live` checks real `c101` vertices (`20110v`) instead of `0v` (`7b5cd21f`). `Tests/EditMode/ModelDetailTests.cs` expanded to cover bone-index bounds, updated `Mesh.bounds`, cooperative cancellation, `PoolKey` caching, 30/60/144 fps + pause blink, and old-settings row preservation + save/load round-trip (`d6072cb3`).

## Verified design questions

- **Battle rule:** Verified in code (`IsBattleSnapshot = s.World.Battle || IsBattleLevel(s.World.Level)`) and live with `--high-detail-field-models=on` across normal battle (`--devsave=7 --battle=8,0,0`, `/btlmap/bsil/bsil05_a/`), underwater battle (`--battle=3,0,0`, `/btlmap/cdsp/cdsp00_a/`), and boss underwater battle on a `/map/` level (`--battle=4,0,0` Tros, `/map/cdsp/cdsp07/`): all actors stayed on normal `c00x` models (`IsModelSwapped == false`, live cloth 5/5, 17/17, 4/4 matched).
- **Classic untouched:** `LiveLook.ClassicOnly` bypasses all subdivision/drape work; F7 live switches to Classic restore raw `c00x` meshes (`8769v`); sweep 3/3 PASS.
- **HiddenParts & cloth drape:** `RemapHiddenPartsMask` prevents `c103`/`c106`/`c107` from vanishing on partial toggles (verified live on Lulu `c106` and Rikku `c107` on Airship `hiku08` and Kilika `klyt00`; Auron `c103` drapes 2 straps, Yuna `c102` drapes 3 strips with zero body clipping). Yuna's wide sleeves remain rigid in bind pose from behind (`review/shots/rev-airship-high-on-full.png`), now noted in Settings.
- **Kimahri (`c004->c104`, `fingers=0`):** Acceptable to keep on `c104` for an experimental field-only option: his rest-pose curled claws look natural without a battle spear (`shots/kilika-high-on-c004-body.png`) while `c104` substantially upgrades his face, fur, horn, and armor.

## Checks

- **Compile & EditMode (at `172de035`):** `tools/native.sh build linux && tools/native.sh install-unity linux`; `tools/unity.sh check` -> `FFXU compile ok`; `tools/unity.sh test EditMode "ModelDetailTests|PcSettingsTests|CharacterPoseTests|LiveLookTests|BaajModelsTests"` -> **80/80 passed** (0 failed, 0 skipped; `ModelDetailTests` 13/13, 0.49 s).
- **Classic sweep (at `d6072cb3`):** `tools/xleft.sh sweep 7 15 27` -> **3/3 PASS**, all exact checkpoints, means `9.279` (save 7), `6.893` (save 15), `6.667` (save 27), all `<12/255`.
- **Live toggle & 20-room memory (unpinned, `x-boss --headless`):**
  - `--md-verify-live` (`7b5cd21f`): **PASS** (`c001 8769->10798v, high=c101 20110v, F7 classic=c001 8769v`).
  - `--md-room-leak=20` High-detail **Off** + F7 (`d6072cb3`): **PASS** (`meshes 201->201`, drift `0`; managed heap `75612->75540 KB`, drift `-72 KB`).
  - `--md-room-leak=20` High-detail **On** + F7 (`7b5cd21f`): zero leak; mesh count steps once per newly warmed `c00x` asset during 1-frame F7 flips (`203` steps 2–5 -> `217` steps 6–10 -> `219` steps 11–15 -> flat `224` steps 16–20; exact `+21 = 7 * (2 raw + 1 smooth)` cached `ClassicLibrary.Asset` meshes, managed heap `107048->109600 KB`).
- **Stills (`x-left` windowed Remastered, `d6072cb3`, `.scratch/hands-smooth/review/shots/`):** Tidus/Yuna hand close-ups smooth Off vs On (`rev-hands-{off,on}-c00{1,2}-hand-l.png`), Airship bridge high-detail On (`rev-airship-high-on-full.png`), normal/underwater/Tros battles with High-detail On (`rev-battle-{normal,underwater,boss}-full.png`).
- **Cost (`x-left --exclusive`, 1920x1080 fullscreen Remastered Vulkan, `--bench=field --devsave=105 --bench-seconds=10`, Airship bridge `/map/hiku/hiku08/` with 5 party members + 3 NPCs, `d6072cb3`):**

| Config | Main work minus present wait mean/p95/p99 (ms) | Render thread mean/p95/p99 (ms) | GPU frame mean/p95/p99 (ms) | Frame gap mean/p99 (ms) |
|---|---:|---:|---:|---:|
| Smooth Off / High Off | 3.46 / 5.88 / 6.33 | 0.80 / 1.10 / 1.22 | 2.52 / 2.98 / 3.01 | 3.75 / 6.64 |
| Smooth On / High Off (default) | 3.47 / 5.80 / 6.27 | 0.83 / 1.09 / 1.18 | 2.56 / 3.00 / 3.02 | 3.80 / 6.54 |
| Smooth Off / High On | 3.48 / 5.00 / 5.48 | 0.82 / 1.08 / 1.20 | 2.60 / 3.02 / 3.05 | 3.80 / 5.80 |
| Smooth On / High On | 3.44 / 4.96 / 5.60 | 0.84 / 1.11 / 1.26 | 2.60 / 3.05 / 3.07 | 3.78 / 5.91 |

- Smooth Off/High Off: `GPU during the run: others 0.1% on average, 0.4% at most (02:51:15 gnome-shell:0.4), over 10 samples; GPU busy 51% on average; shader clock 800-1190 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 30% at most`
- Smooth On/High Off: `GPU during the run: others 0.1% on average, 0.7% at most (02:51:59 gnome-shell:0.7), over 10 samples; GPU busy 52% on average; shader clock 800-1455 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 35% at most`
- Smooth Off/High On: `GPU during the run: others 0.1% on average, 0.6% at most (02:52:42 gnome-shell:0.6), over 10 samples; GPU busy 49% on average; shader clock 800-1200 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 29% at most`
- Smooth On/High On: `GPU during the run: others 0.1% on average, 0.7% at most (02:53:12 gnome-shell:0.7), over 10 samples; GPU busy 52% on average; shader clock 800-1035 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 29% at most`
- **Worker-thread subdivision load time (off main thread, once per asset):** `c001` 16.3–47.5 ms, `c002` 21.1–34.8 ms, `c003` 54.2–58.1 ms, `c004` 30.8–32.1 ms, `c005` 14.0–47.8 ms, `c006` 26.2–38.9 ms, `c007` 25.7–62.4 ms; `c10x` 23.2–79.3 ms (up to ~95–290 ms under parallel room-load contention).

## Follow-ups

- **Kimahri `c004->c104` finger retargeting:** `ModelRetarget.TryMapFingers` yields `fingers=0` on `c104`; broaden the wrist-descendant heuristic so Kimahri's fingers animate alongside the rest of the party.
- **Spring/verlet cloth for swapped `c10x` sleeves/skirts:** `HighDetailClothDrape` solves protruding strips (Yuna earring/tassels, Auron straps), while wide sleeves/skirts stay static in bind pose.
- **`--md-room-leak` baseline timing:** Take the baseline after warming one F7 cycle (or count only non-cached instance leaks) so High-detail On + unpinned F7 does not count one-time `c001..c007` asset loads (`+21` meshes) as drift.
- **Leftovers:** `.scratch/hands-smooth/review/{shots,bench}/` holds the cited review PNGs and 4 exclusive bench JSONs; remote run folders on `x-left` and `x-boss`, local `.scratch/xleft/`, `.scratch/sweep/`, and `.build/player/` are cleaned.
