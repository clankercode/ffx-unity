review smoke-cost: land
8bebb449

# Review: B202 smoke-cost

Independent review of `lane/smoke-cost` (merged `ffxu-dev` at `347570e9` in `2cb7ee70`). The Burst job path (`PyreSmoke.Jobs.cs`) is thread-safe, IL2CPP- and Burst-safe (`GeometryJob`, `LayoutJob`, `CopyJob` verified in `lib_burst_generated.so`), zero-GC per frame, deterministic, synchronously completed inside `Build` (so no job outlives a frame, room change, F7 switch, pause, speed change, or quit), cleanly disposed on `Dispose()`, and touches no files shared with B194 `hd-sleeves`. The managed fallback is selected only by `--pyre-smoke-managed`.

## Findings and fixes

1. **Ill-conditioned `acos` turn cap in both paths — fixed (`3b23f6ad`).**
   `PyreSmoke.cs:1226` (`EmitRibbon`) and `PyreSmoke.Jobs.cs:623,743` (`GeometryJob.Ribbon`, `PyreSmokeMath`) still used `acos(clamp(dot(d0,d1)/(l0*l1), -1, 1))` with a discontinuous `cos < 0.999999f` cutoff. Replaced both with `atan2(|cross(u0,u1)|, dot(u0,u1))` on unit directions `u0 = d0/l0`, `u1 = d1/l1`. Placed-fly managed-vs-jobs max diff dropped 72× (`2.35e-4 / 0.00927 px` → `3.28e-6 / 0.000258 px`) and live opening diff dropped 25× (`7.75e-6` → `3.07e-7`). The remaining `0.426 px / 1.35 %` at frame 158 of `EveryAgeOfAMaximumBurstBuildsTheSameMesh` is a 1-ULP Burst-vs-glibc `sin`/`cos`/`exp` difference across a `room`-sized (`4e-5` s) faded-out tail tip at ~500 world units, not `acos`.
2. **`BenchProbe` `--probe-alloc` stack reset & first-span self-count — fixed (`e8184b0c`).**
   `BenchSamples.cs:154` (`BenchProbe.Reset`) did not zero `_allocDepth`, and `BenchSamples.cs:208` (`BenchProbe.End`) called `GetOrAdd(name)` before `AllocCounter.Since(...)`, attributing the probe's own ~1.5 MB first-span `BenchSeries` allocation to the measured span. Zeroed `_allocDepth` in `Reset()` and read `AllocCounter.Since` before `GetOrAdd`.
3. **Opening A/B pause settle & custom-projection pixel delta — fixed (`a983637b`).**
   `IntroFireSelfTest.cs:718-720` waited only 4 frames (~25 ms at 160 fps, under one 30 Hz update) after `SetPaused(true)`, leaving the camera still interpolating between the managed and jobs shots (`0.454/255` diff over 46 % of pixels). Waiting 0.6 s (matching `FxSelfTest.cs:202`) cut the 3440×1440 opening diff to `0.00003/255` (pure black diff×8 on the flies). Also switched `PyreSmoke.Jobs.cs:235` (`CompareBuildsNow`) to `ViewHeight(cam)` so reported pixel moves reflect FFX's custom projection matrix.
4. **Edge-count, lifecycle, determinism, and `BenchProbe` tests — added (`8bebb449`).**
   `PyreSmokeJobsTests.cs:277-478` adds `EdgeCountsInfFarOffScreenAndShortTrailsBuildTheSameMesh` (0, 1, and full 456-item 3×64 burst + 256 placed; far off-screen ±1e5 / behind camera; NaN / ±Inf heads & samples; `dt = 1e-4` / stationary / 0.002 rad near-straight trails), `RoomChangesDisposalDeterminismAndSpeedSwitchesAreSafe` (20 create/build/Kill/Dispose cycles + double Dispose, ×1/×2/×4 steps, bit-for-bit determinism, B79 paused skip-rebuild under `UseJobs = true`), and `BenchProbeAllocsDoesNotCountOwnSpanCreationAndResetsDepth`.

## Pictures and live results (3440×1440, x-boss hidden Vulkan)

All crops are `managed | jobs | |diff|×8` at 3440×1440 under `.scratch/smoke-cost/review/ab3440/`:

- **zkrn03 (field, 75 flies):** `zkrn03/zkrn03-3440-crop.png` & `zkrn03-3440-brightest-crop.png` — 5450 verts, counts/indices match, max attr diff `1.332e-4`, max move `0.00292 px`, mean |RGB| `0.00000/255` (max 1, 0.0012% px). `--probe-alloc`: `0B` in `probe/smoke.build` and every other span.
- **Opening (znkd06):** `opening/opening-3440-crop.png` — 824 verts, counts/indices match, max attr diff `3.067e-7`, max move `0.000101 px`, mean |RGB| `0.00003/255` (max 10, 0.0038% px on campfire/ground; 0 on flies).
- **Battle deaths:**
  - B109 Ochu (`--devsave=15 --battle=10,0,0`, 64 flies): 630 verts, counts/indices match, max attr diff `5.819e-5`, max move `0.00254 px` (`PASS`).
  - Battle 3,0,0 (`--devsave=7 --battle=3,0,0`, mid-burst in frame): `ochu/death-3440-crop.png` — 32 verts, counts/indices match, max attr diff `1.341e-6`, max move `0.000122 px`, mean |RGB| `0.00484/255` (water/HUD; pure black diff×8 on the fly).

## Cost (x-left `--exclusive`, 1861×1024 Vulkan, ms mean/p95)

All job scheduling, `NativeArray.Copy`, `.Complete()`, and mesh upload run synchronously inside `Build` (`PyreSmoke.cs:886,1312-1314`), so main-thread scheduling overhead is fully counted in `probe/smoke.build` and total main-thread work.

| Scene / metric | jobs (default) | managed (`--pyre-smoke-managed`) |
|---|---|---|
| zkrn03 (75 flies) `probe/smoke.build` | 0.266 / 0.339 | 3.846 / 5.482 |
| zkrn03 Rem main work | 2.832 / 4.361 | 6.650 / 9.073 |
| zkrn03 Rem−Cla main / render / GPU | +0.424 / +0.006 / +0.289 | +4.271 / +0.153 / +0.677 |
| zkrn03 GC (Cla / Rem) | 171.0 / 172.6 B/frame (0 B in spans) | 170.9 / 188.1 B/frame |
| 64-fly death main work with (without) | 2.884/3.299 (2.705/3.200) → **+0.179** | 5.667/6.558 (2.704/3.116) → **+2.963** |
| 64-fly death render with (without) | 1.078/1.240 (0.883/1.249) → +0.195 | 1.102/1.349 (0.809/1.027) → +0.293 |
| 64-fly death GPU with (without) | 5.315/5.620 (4.070/4.679) → +1.245 | 5.590/6.522 (4.149/4.786) → +1.441 |
| 64-fly death GC (with / without) | 230.4 / 217.6 B/frame | 229.3 / 229.0 B/frame |

Box quiet lines:
- zkrn03-jobs: `others 0.5% avg, 1.1% max; shader 800-1400 MHz, mem 100-875 MHz; box CPU 24% avg, 33% max`
- zkrn03-managed: `others 0.6% avg, 1.0% max; shader 800-940 MHz, mem 100-875 MHz; box CPU 22% avg, 29% max`
- death-jobs: `others 1.0% avg, 1.5% max; shader 800-800 MHz, mem 100-875 MHz (500 MHz matched); box CPU 9% avg, 30% max`
- death-managed: `others 0.7% avg, 1.0% max; shader 800-1565 MHz, mem 100-875 MHz (500 MHz matched); box CPU 8% avg, 24% max`
(Both death runs fail only the pre-existing 0.5 ms/burst GPU draw budget gate from B109.)

## Checks

- `python3 -I tools/check-privacy.py`: `privacy: clean`
- `tools/unity.sh check`: `FFXU compile ok`
- `tools/unity.sh test EditMode "Pyre|IntroPyreflies|PyreSmoke|Effect|Fire|FieldPyrefly"`: 203 total, 199 passed, 0 failed, 4 skipped (9/9 `PyreSmokeJobsTests` passed, including `TheJobsBuildAllocatesNothingPerFrame`)
- `tools/unity.sh build linux64 --full`: succeeded (`lib_burst_generated.so` verified with all 3 `PyreSmoke` jobs)
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS (save 7: 9.13, save 15: 6.893, save 27: 6.68), 3/3 exact map/update matches, median/worst 6.893 / 9.130 (0–255).

## Owner check

Remastered look, Pyreflies on: visit Zanarkand Ruins `zkrn03` (devsave 96) and Macalania Woods, defeat a large fiend (e.g. Ochu), and watch the opening campfire scene. Pyrefly ribbons and cores should look unchanged at ×1/×2/×4 and when paused, with noticeably lower CPU frame time in dense rooms and big deaths.

## Follow-ups

None blocking landing. Minor optional note: `PyreSmoke.TickInner` (`PyreSmoke.cs:830-841`) still rebuilds burst-only meshes (`_placedActiveCount == 0`) on paused frames (`c.Dt == 0`) — pre-existing from before B202 and now ~0.18 ms with Burst, so low priority.
