review pose-cost: land with follow-ups
c84c3bb592f538ba160fb8e09bb4e0497957f803

Independent review of `lane/pose-cost` (brief `docs/lanes/briefs/B77-pose-cost.md`, report at `83c33438`, last implementer code commit `33dd4d49`). Merged `ffxu-dev` twice (`a57ae3ec` for B76 `fx-capture-cost`, keeping all B71/B76/B77 `BenchSamples.cs` and `BenchTest.cs` columns, settle-warming `ClearSamples()`, and probes with unchanged semantics; `c84c3bb5` for B11 `viewport`, zero conflicts).

## Review fixes (one commit per fix)

- `e2716fff` (`PoseJobs.cs`, `StateView3D.cs`): Release `_roster` and dispose `_transforms` (`ClearRoster()`) when `_frame.Count == 0` so destroyed pooled `Transform`s are not retained in `TransformAccessArray` and dead `BoneDriver`s are not pinned across empty rooms/transitions; add `BoneDriver.AllBonesAlive()` and compact dead drivers out of `_frame` in `Execute()`/`RebuildRoster()` so `_boneToActor` indices stay strictly 1:1 with `_actorParams`.
- `9e584110` (`PoseJobs.cs`): Clamp `t = math.saturate(t)` in `NativePose.Interpolate` to match `UnityEngine.Vector3.Lerp`/`Quaternion.Slerp`, and require finite `position` and `scale` in `NativePose.FromColumns` so an overflowed inverse from a near-singular parent cannot write `NaN`/`Infinity` to transforms.
- `c33fac54` (`CharacterPoseTests.cs`): Add 3 EditMode edge-case tests (`BurstPoseBatchHandlesSingularParentClampedAlphaAndSlerpBoundary`, `PoseBatchEmptyFrameReleasesRosterAndSurvivesDestroyedActors`, `MapObjectSkipHandlesRareRotationOnlyMoveAndReappearance`).

## Audit summary

- **Pose parity (`PoseJobs.cs`, `StateView3D.cs`)**: Inlined `Gd.Space.Matrix` sign flips in `RowMajor`, `ObjectMatrix`, and `ComputeLocalsJob` match `Mirror * M * Mirror` exactly. `IdentityEpsSq`, determinant-only `GameGlobal` hidden-bone fallback, affine 3x3 `pInv` (singular -> `NaN`/`Inf` -> `Solid = 0` -> rest pose; negative determinant mirrored chains exact), `Buf0`/`Buf1` double-buffering for `LastReusedPast` (disjoint writes, completed before apply, invalidated on pool/cut/skip), and `p * TRS(...)` parent order match C# `BoneDriver.Locals`. `ApplyBonesJob` matches `UnityEngine.Quaternion.Slerp` (`nlerp` for `|dot| >= 0.95` with shortest-path sign flip), preserves `Direct`/`mix` `BodyOverride`s, and compares live `TransformAccess` values rather than a separate cache (immune to stale skips after `Rest()`, `Direct` overrides, hide/show, or swaps). `BurstPoseBatchMatchesCSharpBoneDriverAcrossRecordedAndEdgeCasePoses` compares `PoseBatch` against the untouched C# `BoneDriver.Tick` reference (`<1e-4` rel pos/scale, `<1e-2` deg rot); its poses are synthetic (no game data committed, per rule 1) and complemented by live `--selftest-pose --pose-size`.
- **Map-object skip (`StateView3D.cs`)**: `MapObjectEntry`/`ApplyObjectMesh` caches `CurPose`/`PrevPose` once per decode and skips transform/`Renderer.enabled` writes only when static, already applied, unchanged in `m.World`/`m.Drawn`, and under no driven ancestor; B27 span-scaled interpolation, cuts, warps, post-interpolation stop snapping, morphs, and rare rotation-only/reappearing moves stay exact.
- **Lifetimes, thread safety, Burst, bench & GC**: `PoseBatch` disposes all native buffers and `_transforms` in `StateView3D.OnDestroy`. Both jobs `.Complete()` synchronously inside `UpdateActors` before `AfterActors` (ragdolls), `ClothView`, `GroundShadowView`, cameras, and click-to-move. Zero added per-frame managed allocations. `lib_burst_generated.so` (1.4M) ships with `TransformAccess` AOT entry points; removing `lib_burst_generated.so` falls back cleanly to managed jobs (`--selftest-devsave --devsave=7` PASS). `--bench=battle` keeps `3,0,0` default when `--battle=` is omitted.

## Independent before / after benchmarks (`x-left`, `--exclusive`, 1861×1024 Vulkan)

Before: `ffxu-dev` `c3fcc847` (post-B76) `StateView3D.cs` + 3 outer `BenchProbe` spans (`objects/total`, `pose/actors_total`, `pose/bones_total`) on the same merged warmed `BenchSamples.cs`/`BenchTest.cs`. After: `c33fac54` (runtime posing/objects identical to `c84c3bb5`). Times in ms (`mean/p95/p99` or `mean/p99`).

| Scene | FPS | Work mean/p95/p99 | Update mean/p99 | Between mean/p99 | Render mean/p99 | GPU mean/p99 | `pose/actors_total` upd (delta) | `pose/bones_total` upd (delta) | `objects/total` upd \| btw | GC (0/1/2) |
|---|---|---|---|---|---|---|---|---|---|---|
| Classic Besaid before | 298.1 | 3.07/4.77/5.25 | 4.79/6.10 | 2.88/3.70 | 0.72/1.04 | 1.85/1.88 | 0.925/1.150/1.482 | 0.787/0.993/1.241 | 0.272 \| 0.271 | 1/1/1 |
| Classic Besaid after | **329.8** | **2.76/4.07/4.45** | **4.08/4.97** | **2.63/3.49** | 0.72/1.05 | 1.84/1.89 | **0.322/0.358/0.483 (−65.2%)** | **0.214/0.249/0.296 (−72.8%)** | **0.135 (−50.4%) \| 0.095 (−64.9%)** | 1/1/1 |
| Classic Battle (`8,0,4`) before | 298.0 | 3.15/4.39/5.00 | 4.60/5.88 | 2.99/4.05 | 0.72/1.21 | 1.60/1.65 | 0.805/0.956/1.265 | 0.729/0.851/1.139 | 0.162 \| 0.161 | 1/1/1 |
| Classic Battle (`8,0,4`) after | **339.9** | **2.71/3.51/3.92** | **3.58/5.41** | **2.63/3.44** | 0.73/1.12 | 1.61/1.67 | **0.244/0.291/0.366 (−69.7%)** | **0.183/0.225/0.269 (−74.9%)** | **0.042 (−74.1%) \| 0.031 (−80.7%)** | 0/0/0 |

GPU/CPU during runs (all quiet, shader clock `800-800 MHz`):
- Besaid before: `others 0.5% avg (0.8% max); shader 800-800 MHz, mem 500-875 MHz; box CPU 22% avg (28% max)`
- Besaid after: `others 0.5% avg (0.9% max); shader 800-800 MHz, mem 100-875 MHz; box CPU 25% avg (34% max)`
- Battle before: `others 0.5% avg (0.7% max); shader 800-800 MHz, mem 100-875 MHz; box CPU 37% avg (45% max)`
- Battle after: `others 0.5% avg (0.9% max); shader 800-800 MHz, mem 500-875 MHz; box CPU 21% avg (33% max)`

## Checks run

- `tools/unity.sh check` (at `c84c3bb5`): `FFXU compile ok`.
- `tools/unity.sh test` (at `c84c3bb5`, stamped): **1351 total, 1344 passed, 0 failed, 7 skipped** (all B77 `CharacterPoseTests`, B76 `FxCaptureCostTests`, and B11 `ViewportTests` passed).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh build linux64` (at `c84c3bb5`): `Succeeded (0 errors)`, `lib_burst_generated.so` 1.4M.
- `tools/xleft.sh sweep 7 15 27` (at `c33fac54`): **3/3 PASS**, 3/3 exact map/update matches (`7: 9.282`, `15: 6.910`, `27: 6.669`; median `6.910`, worst `9.282`).
- `--selftest-pose --devsave=7 --battle=8,0,4 --pose-size` (x-boss headless): field `c001` ratio `1.00` (78 bones), NPCs `n172..n176` ratio `1.00` (60 bones), rigid parts `w041`/`f001` present, cloth 5/5 surfaces (104 weighted, 0 unmatched); battle Garuda `m230` continuous sweep ratio `1.00` (162 bones, 0 non-ok lines across updates 320–5242).
- `--selftest-game-frames=gf-battle --frames-battle=8,0,4 --frames-movers --frames-plan=7b@2@60,7b@4@60` (x-boss headless): **PASS** — ×2: `0` stepping roots (`0/573`), `0` stepping bones (`6/1158`); ×4: `0` stepping roots (`0/705`), `0` stepping bones (`0/1410`).
- `--selftest-game-frames=gf-walk --frames-forward=3000 --frames-movers --frames-plan=7@1@60` (x-boss headless): **PASS** — `30` moving map objects (`0` stepping, `30/7080`), `1` character root (`0` stepping, `5/197`), `10` character bone sets (`0` stepping, `47/2216`).
- `--selftest-ragdolls --devsave=12 --battle=34,0,0 --party=01000405ff020306` (x-boss headless): **PASS** (`17 checks, 0 failed`; hand-back bone jump `0.08`, weapons `w004` `0.06` / `w066` `0.03`, `0 bytes`).
- `--selftest-effects --devsave=7` (x-boss headless): **PASS** (`30 effect draws`, cloth `104 weighted, 104 moving, 0 without a surface`, `0/121 allocating ticks`).
- `--selftest-devsave --devsave=7` (x-boss headless): **PASS** on normal `c33fac54`, with `lib_burst_generated.so` removed (no-Burst fallback), and on final merged `c84c3bb5`.
- Cleaned remote run folders on `x-left` (`368M`) and `x-boss` (`340M`), and local temporary players/logs/XMLs. Kept `.scratch/pose-cost/review/` (`220K`: the 4 cited JSONs + `gpu-others.txt`).

## Follow-ups

1. **`pose/locals.pack` (`0.071–0.168 ms`, ~60% of remaining `pose/locals`)**: decode snapshot bone matrices into one contiguous flat `float[]` per actor/snapshot in `FFXU.Api` (or expose a pinned native buffer from `ffx_unity_core`) to remove per-bone `NativeArray.Copy` on Mono.
2. **`UpdateActors` outside `bones_total` (`0.06–0.13 ms`/frame)**: cache `GameStateView.Actors()` per frame (backlog follow-up) and skip unchanged `RootScale`/`SetActive` calls.
3. **`UpdateObjects` moving parts (`0.095 ms` between frames at Besaid)**: batch the ~30 moving parts into a `TransformAccessArray` if more headroom is needed.
4. **Cross-character parallelism in `ApplyBonesJob`**: every `ActorNode.Root` is currently parented under `StateView3D.transform`, so Unity places all actors in one `TransformHierarchy` and executes `ApplyBonesJob` serially on one worker thread. Moving actor roots to top-level scene roots would let `IJobParallelForTransform` run characters in parallel across workers (small win since `apply_bones` is already `0.05–0.12 ms`).
