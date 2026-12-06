# Lane B77 `pose-cost` report

Branch `lane/pose-cost` at `81d893a3` (merged `ffxu-dev` `daa1e752`).
Commits: `ec096313` (probes), `c94ec3a2` (Burst posing jobs + `TransformAccessArray` + `RetireUnseen` dedup), `33dd4d49` (map-object pose cache + static skip), `81d893a3` (merge `ffxu-dev`).

## What changed and why

1. **Probes (`BenchSamples.cs`, `BenchTest.cs`, `StateView3D.cs`, `ec096313`)**
   - Added `BenchProbe` update-frame vs between-frame series (`mean/p95/p99`) and `AddTicks` (avoids per-item dictionary lookups) without renaming any B71 field.
   - Allowed `--bench=battle` to honor `--battle=F,G,N` (defaulting to `3,0,0` when omitted).
   - Baseline probes showed `BoneDriver.Locals` took 79-82% of bone posing on update frames (`0.59-1.49 ms`, split roughly 43% `SplitPose`, 27% `GameGlobal` constructing a discarded `Pose`, 21% `RowMajor` doing two 4x4 multiplies via `Gd.Space.Matrix`), `apply_bones` took `0.13-0.33 ms` on every frame (both update and between), `RetireUnseen` rebuilt `view.Actors()` a second time every frame (`~0.08-0.11 ms`), and `UpdateObjects` took `0.30 ms` every frame at Besaid (`0.15 ms` in battle).

2. **Burst character posing (`PoseJobs.cs`, `StateView3D.cs`, `c94ec3a2`)**
   - Added `PoseBatch` owning persistent native buffers and a single shared `TransformAccessArray` across all active skinned `BoneDriver`s (disposed in `StateView3D.OnDestroy`; `BoneDriver` holds no unmanaged resources).
   - `ComputeLocalsJob` (`IJobParallelFor`, Burst AOT) runs one task per updated character in parallel: inline `Gd.Space.Matrix` sign flips, determinant-only `GameGlobal` check, affine 3x3 inverse for `SplitPose`, double-buffered `Buf0`/`Buf1` bit-flip for `LastReusedPast` (zero copy), and exact `p * TRS(...)` parent accumulation.
   - `ApplyBonesJob` (`IJobParallelForTransform`, Burst AOT) runs parallel across root hierarchies, matches `UnityEngine.Quaternion.Slerp` (`nlerp` at `|dot| >= 0.95`), preserves `Direct` and `mix` `BodyOverride`s, and writes `localPosition`/`localRotation`/`localScale` only when changed.
   - Removed the duplicate `view.Actors()` rebuild in `RetireUnseen` and inlined `RowMajor` sign flips for rigid parts.

3. **Map-object caching (`StateView3D.cs`, `33dd4d49`)**
   - `IndexObjects` builds `MapObjectEntry` per `(objId, meshIndex)` with precomputed static `parent.worldToLocalMatrix` (unless an ancestor is also a driven map object) and `AnyMorph` flag.
   - `ApplyObjectMesh` caches `CurPose`/`PrevPose` once per decode (inline `ObjectMatrix` sign flips) and skips matrix math, transform writes, and `Renderer.enabled` writes when a static part already holds `m.World` and `m.Drawn`, while keeping B27 span-scaled interpolation, cuts, warps, post-interpolation stop snapping, morphs, and driven-parent updates exact.

## Before / after (`x-left`, `--exclusive`, 1920x1080 fullscreen Vulkan, mean of 2 runs each)

GPU during runs: before `others 0.0-2.2% avg (max 0.4-2.9%)`, box CPU `20-29% avg (max 25-39%)`; after `others 0.1% avg (max 0.4-0.5%)`, box CPU `20-23% avg (max 24-30%)` except `remastered-besaid-r1` (`38% avg / 49% max`; `r2` `23% / 27%`). Shader clock `800-880 MHz` Classic (`800-1235` on `kami01-r2` after), `800-2020 MHz` Remastered.

All times in ms (`mean / p95 / p99`). Work is `main_work_minus_present_wait`.

| Scene | FPS r1/r2 (mean) | Work mean/p95/p99 | Update frames mean/p99 | Between frames mean/p99 | Render mean/p99 | GPU mean/p99 |
|---|---|---|---|---|---|---|
| Classic Besaid (save 7) | 258.4/268.7 (263.6) -> **302.7/303.4 (303.0)** | 3.56/7.67/8.34 -> **3.04/6.59/7.13** | 7.56/9.24 -> **6.57/7.92** | 3.05/4.24 -> **2.65/3.50** | 0.69/1.07 -> 0.70/1.00 | 1.95/2.00 -> 1.94/1.99 |
| Classic kami01 (save 52) | 235.5/247.7 (241.6) -> **272.3/269.6 (271.0)** | 3.99/7.73/8.32 -> **3.53/6.17/6.54** | 7.69/9.28 -> **6.16/7.49** | 3.46/4.58 -> **3.21/4.19** | 0.55/0.82 -> 0.54/0.78 | 1.24/1.29 -> 1.23/1.28 |
| Remastered Besaid (save 7) | 230.6/236.7 (233.6) -> **245.2/264.6 (254.9)** | 3.92/8.22/9.38 -> **3.54/7.58/8.41** | 8.08/10.58 -> **7.48/9.82** | 3.30/5.16 -> **3.02/5.34** | 0.84/1.28 -> 0.81/1.29 | 2.90/4.01 -> 2.73/3.99 |
| Classic Battle (`8,0,4`) | 307.5/307.5 (307.5) -> **336.3/340.4 (338.4)** | 2.98/4.40/4.96 -> **2.71/3.74/4.22** | 4.58/7.20 -> **4.00/5.73** | 2.81/3.80 -> **2.59/3.47** | 0.75/1.13 -> 0.72/1.10 | 1.68/1.74 -> 1.68/1.73 |

### Per-step probe split (update frames `mean/p95/p99` | between frames `mean/p95/p99`, ms)

| Scene | Step | Before | After | Update delta |
|---|---|---|---|---|
| Classic Besaid | `pose/actors_total` | 1.060/1.217/1.577 \| 0.287/0.339/0.480 | 0.353/0.386/0.499 \| 0.150/0.173/0.245 | **-66.7%** |
| | `pose/bones_total` | 0.918/1.047/1.331 \| 0.178/0.214/0.286 | 0.245/0.261/0.315 \| 0.071/0.088/0.121 | **-73.3%** |
| | `pose/locals` | 0.735/0.853/1.103 (`split` 0.303, `global` 0.198, `row` 0.154) | 0.132/0.168/0.198 (`pack` 0.082, `job` 0.050) | **-82.0%** |
| | `pose/apply_bones` | 0.146/0.172/0.197 \| 0.150/0.186/0.247 | 0.067/0.089/0.100 \| 0.053/0.068/0.095 | **-54.0%** (-64.7% btw) |
| | `pose/rigid` | 0.016/0.019/0.023 \| 0.018/0.022/0.030 | 0.013/0.016/0.023 \| 0.014/0.017/0.024 | -18.4% |
| | `objects/total` | 0.301/0.353/0.534 \| 0.307/0.377/0.538 | 0.135/0.160/0.220 \| 0.098/0.114/0.146 | **-55.1%** (-68.1% btw) |
| | `objects/matrix` / `transform` / `morph` | 0.132 / 0.098 / 0.026 \| 0.136 / 0.096 / 0.024 | 0.048 / 0.041 / 0.023 \| 0.006 / 0.041 / 0.024 | |
| Classic kami01 | `pose/actors_total` | 1.983/2.410/3.122 \| 0.429/0.504/0.733 | 0.515/0.563/0.708 \| 0.175/0.205/0.306 | **-74.0%** |
| | `pose/bones_total` | 1.851/2.227/2.942 \| 0.333/0.395/0.566 | 0.405/0.446/0.544 \| 0.105/0.127/0.190 | **-78.1%** |
| | `pose/locals` | 1.489/1.839/2.553 (`split` 0.639, `global` 0.417, `row` 0.320) | 0.230/0.281/0.363 (`pack` 0.168, `job` 0.062) | **-84.6%** |
| | `pose/apply_bones` | 0.325/0.374/0.435 \| 0.315/0.374/0.539 | 0.126/0.177/0.196 \| 0.090/0.112/0.168 | **-61.2%** (-71.4% btw) |
| | `pose/rigid` | 0.010/0.012/0.016 \| 0.012/0.014/0.020 | 0.010/0.013/0.023 \| 0.010/0.012/0.018 | +6.8% |
| Remastered Besaid | `pose/actors_total` | 1.054/1.291/1.558 \| 0.296/0.355/0.473 | 0.384/0.418/0.513 \| 0.161/0.194/0.268 | **-63.5%** |
| | `pose/bones_total` | 0.911/1.120/1.311 \| 0.184/0.224/0.290 | 0.257/0.292/0.330 \| 0.078/0.098/0.136 | **-71.8%** |
| | `pose/locals` | 0.711/0.899/1.061 (`split` 0.296, `global` 0.193, `row` 0.152) | 0.144/0.192/0.237 (`pack` 0.088, `job` 0.056) | **-79.8%** |
| | `pose/apply_bones` | 0.152/0.184/0.212 \| 0.159/0.196/0.253 | 0.063/0.092/0.104 \| 0.057/0.076/0.106 | **-58.4%** (-64.2% btw) |
| | `objects/total` | 0.298/0.369/0.551 \| 0.304/0.380/0.529 | 0.151/0.174/0.224 \| 0.104/0.129/0.162 | **-49.4%** (-65.8% btw) |
| Classic Battle (`8,0,4`) | `pose/actors_total` | 0.802/0.928/1.317 \| 0.195/0.227/0.322 | 0.267/0.288/0.352 \| 0.110/0.126/0.179 | **-66.7%** |
| | `pose/bones_total` | 0.733/0.848/1.199 \| 0.143/0.166/0.232 | 0.208/0.223/0.259 \| 0.066/0.078/0.110 | **-71.6%** |
| | `pose/locals` | 0.589/0.687/0.987 (`split` 0.242, `global` 0.158, `row` 0.121) | 0.113/0.136/0.163 (`pack` 0.067, `job` 0.046) | **-80.9%** |
| | `pose/apply_bones` | 0.125/0.146/0.179 \| 0.126/0.150/0.209 | 0.058/0.079/0.092 \| 0.051/0.064/0.092 | **-53.8%** (-59.5% btw) |
| | `objects/total` | 0.154/0.186/0.245 \| 0.160/0.189/0.268 | 0.046/0.050/0.060 \| 0.031/0.038/0.047 | **-70.2%** (-80.6% btw) |

Posing's share of an update frame dropped by **63.5-74.0%** (`pose/actors_total`) and **71.6-78.1%** (`pose/bones_total`), clearing the brief's 50% target in every scene.

## What's left (and next cuts)

- **`pose/locals.pack` (`0.067-0.168 ms`, 59-73% of remaining `pose/locals`)**: copying each `Bone.Matrix` (`float[16]`) from the managed `List<Bone>` into the flat `NativeArray<float>` on Mono. Decoding snapshot bone matrices into one contiguous flat `float[]` per actor/snapshot in `FFXU.Api` (or exposing a pinned native bone buffer from `ffx_unity_core`) would remove this copy almost entirely, dropping `pose/locals` in kami01 from `0.23 ms` to `~0.06 ms`.
- **`UpdateActors` outside `bones_total` (`0.06-0.13 ms` every frame)**: `view.Actors()` (still rebuilt once per frame in `GameStateView.cs`, plus per-actor `RootScale`, `SetPositionAndRotation`, and `_hidden.Apply`). Caching `GameStateView.Actors()` per frame (backlog follow-up) and skipping unchanged `RootScale` / `SetActive` calls would trim this further.
- **`UpdateObjects` on moving Besaid parts (`0.098 ms` between frames)**: 30 moving parts at Besaid still interpolate on Mono (`0.041 ms` transform writes, `0.024 ms` morphs). Batching moving map objects into a `TransformAccessArray` is a small future win if needed.

## Checks

- `tools/unity.sh check` (at `81d893a3`): `FFXU compile ok`.
- `tools/unity.sh test` (at `81d893a3`, stamped): **1322 total, 1315 passed, 0 failed, 7 skipped** (including `BurstPoseBatchMatchesCSharpBoneDriverAcrossRecordedAndEdgeCasePoses` and `MapObjectSkipNeverSkipsMovedPartAndPreservesInterpolationAndCuts`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh build linux64` (at `33dd4d49`): `Succeeded (0 errors)`, both `ComputeLocalsJob` and `ApplyBonesJob` confirmed AOT-compiled in `lib_burst_generated.so`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches (`7: 9.243`, `15: 6.901`, `27: 6.667`; median `6.901`, worst `9.243`).
- `--selftest-devsave --devsave=7` (x-boss headless): **PASS**.
- `--selftest-game-frames --frames-battle=8,0,4 --frames-movers --frames-plan=7b@2@60,7b@4@60` (x-boss headless): **PASS** — ×2: `0` stepping roots (`0/216`), `0` stepping bones (`6/444`); ×4: `0` stepping roots (`0/705`), `0` stepping bones (`0/1410`).
- `--selftest-game-frames --frames-forward=3000 --frames-movers --frames-plan=7@1@60` (Besaid walk, x-boss headless): **PASS** — `30` moving map objects (`0` stepping, `30/7050`), `1` character root (`0` stepping), `10` character bone sets (`0` stepping).
- `--selftest-pose --devsave=7 --battle=8,0,4 --pose-size` (x-boss headless): Besaid `c001` ratio `1.00` (78 bones), battle Garuda `m230` ratio `1.00` (162 bones), rigid parts present.
- `--selftest-effects --devsave=7` (x-boss headless): **PASS** (`104 weighted, 104 moving`, `0` unmatched).
- `--selftest-ragdolls --devsave=12 --battle=34,0,0 --party=01000405ff020306` (x-boss headless): **PASS** (`17 checks, 0 failed`; hand-back bone jump `0.03`, weapons `w004`/`w066` exact).

## Left in `.scratch/` and cleanup

- Cleaned remote run folders on both `x-left` (`396M`) and `x-boss` (`336M`) via `tools/xleft.sh clean --all`.
- Kept locally in `.scratch/pose-cost/`: `PROMPT.md`, `REPORT.md`, and the 16 cited benchmark JSONs + `gpu-others.txt` under `bench-before/` and `bench-after/`. Temporary local `xleft/`, `sweep/`, editor logs, and EditMode XMLs were removed.
