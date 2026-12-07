review fire-screen: land with follow-ups
220038bd

## Findings and fixes

1. **High — Readback never times out and `Reset()` leaves `_inFlight` wedged** (`FireScreenProbe.cs:103,291,354,414`). If either `AsyncGPUReadback` callback never returned, `_inFlight` stayed `true` permanently across room changes and a late callback had no batch guard. Also `Flush()` requested readbacks on the same frame as `ExecuteCommandBuffer` (synchronous GPU flush), used 8-tile batches, and called `UnityEngine.Object.Destroy` in `Dispose()`.
   - **Fixed** (`f7e5ce67`, `a4eb9717`): replaced callbacks with a polled `AsyncGPUReadbackRequest` state machine (`Idle` → `Rendered` → `Reading`), 1-frame deferred `AsyncGPUReadback.Request`, 120-frame timeout recovery, clean `Reset()`, `CoreUtils.Destroy`, and per-frame CPU timing.
2. **High — Classic (F7) kept `_probe` alive and ran `TakeScreenProbes()`** (`FireRuntime.cs:341,413,485`). Toggling F7 to Classic left the probe's `RenderTexture`s, `Mesh`, `CommandBuffer`, and `NativeArray`s allocated and let in-flight readbacks run `Analyse()` under Classic.
   - **Fixed** (`b3bc2dac`): added `ReleaseProbe()` on F7/Classic and gated `TakeScreenProbes()` on `FireLook.On && EffectReplacements.Master`. Starting in Classic creates nothing; 10 room changes reuse one pooled probe with zero growth.
3. **High — Endless per-capture probing/scanning of culled or empty fires, and unmerged submeshes** (`FireRuntime.cs:624,658`, `FireScreenProbe.cs:48,195`). In `azit03` (24 fires), 4 unframed fires (`fp61/62/64/65`) rescanned all ~200 draws every capture forever (667 work frames, 172 ms total), empty readbacks (`LitPixels == 0 && CoveredPixels == 0`) retried forever, unmerged submeshes issued ~100 `SetIndices` calls, and frame 1 combined `EnsureResources()` + 4-fire flush (`maxFrameMs = 6.313 ms`).
   - **Fixed** (`b3bc2dac`, `220038bd`; cost logging `4ec90b46`): capped empty readbacks at 3 (`ScreenDone`), added O(1) behind-camera reject + camera-aware exponential backoff on rejected `Queue()` calls, merged consecutive same-material draws per fire into one submesh, warmed up RT/mesh on its own frame, shrank batches to `MaxTiles = 2`, and borrowed prog-sibling screen look while a fire awaits its own probes.
4. **Verified clean**:
   - **One rule**: `ApplyScreenRule` (`FireCatalogue.cs:482`) has zero per-room or per-fire constants (`ScreenGainK = 1.885`, `ScreenPeakGainK = 3.392`, `SmokeShareFloor = 0.12` applied uniformly).
   - **Hue default**: `FireLook.MeasuredHue` defaults to `false`; `TintAmount = 0` and shader `Tint()` early-returns unchanged unless `--fire-hue=game` is passed (OWNER-CHECKS 127 respected).
   - **IL2CPP / Mono**: no reflection, `Emit`, or dynamic code in any new path; `AsyncGPUReadback` polling is AOT-safe.

## Checks

- `tools/unity.sh check`: `FFXU compile ok (dotnet: 15 projects, 20s)` (0 errors).
- `tools/unity.sh test EditMode 'Fire|IntroFire|TorchBob'`: before 47/47 → after **49/49 PASS** (added timeout/reset/dispose and empty-probe/10-room/Classic-release tests in `FireScreenTests.cs`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh sweep 7 15 27`: before (`5ba132f3`) 3/3 exact (`6.897 / 9.352`) → after (`220038bd`) **3/3 exact** (`7: 9.250`, `15: 6.897`, `27: 6.667`; median/worst `6.897 / 9.250`, Classic untouched).
- `azit03` (24 fires, `devsave=66`) on `x-left --exclusive` (`GPU during the run: others 0.4% on average, 0.9% at most, GPU busy 53%, shader 800-2020 MHz, memory 500-875 MHz, box CPU 22% avg / 30% max`; 0 errors):
  - `bypass=on` mainWork mean/p95/p99: pre-B136 `2.230 / 3.175 / 5.874` → pre-review `2.360 / 5.780 / 6.675` → **after `2.277 / 5.018 / 5.935` ms** (render `0.893 / 1.239 / 1.490`, GPU `2.655 / 3.959 / 5.206`). The ~5 ms p95 is the 30 Hz capture-rebuild step (already `4.674 ms` in pre-B136 `bypass=off`).
  - Steady-state probe work over 10 s: `bypass=off` `probeBatchesDelta=0, probeWorkFramesDelta=4, probeMsDelta=0.667 ms` (`0.0002 ms/frame`); `bypass=on` `probeBatchesDelta=5` (finishing `fp105`), `probeMsDelta=4.070 ms` (`0.0014 ms/frame`).
  - Probe window per-frame CPU (`batches=63, probes=119, failures=0, totalMs=66.136, avg=0.20 ms/workFrame`): `ensure=0.422 ms`, `flush=0.517 ms`, `poll=2.529 ms` (worst across 63 batches), `maxFrameMs=4.345 ms` on cold frame 712 (first-ever `Queue()` JIT + `ProbeMaterial()` creation).

## Picture strips (`.scratch/fire-screen/pictures/`)

- **klyt05**: B136 restores Classic's bright golden braziers (0.84×); clearly closer to Classic than dim B131.
- **bsyt04**: B136 pulls over-bright B131 candles back to Classic's subtle altar flames (1.08×); reads like Classic.
- **bsyt05**: B136 brings back Classic's bright yellow-gold brazier cores (0.87×); reads like Classic.
- **nagi06**: B136 matches Classic's faint corner wisps (0.93×), staying orange by default.
- **azit03**: Brighter and slightly more yellow-white than Classic along the right corridor (1.31× paired median over 6 lit fires).
- **bika04**: Left wreckage fire (`fp34`) reads visibly brighter/whiter than Classic's smoky glow (`0.702` vs `0.212` on that paused frame; `fp13`/`fp25` are 1.06×).
- **klyt01**: Foreground brazier (`fp4`) matches Classic peak (`0.773` vs `0.776` = 1.00×), though the additive flame ramp reads paler than Classic's saturated orange against daylight foliage.

## Follow-ups

1. **Brighter-than-Classic wreckage rooms & census aggregation**: `klyt01`'s reported `1.49×` and part of `azit03`'s `1.69×` are `table.py` unpaired-median artifacts (averaging occluded Classic-only fires `klyt01 fp5` and `azit03 fp107` into Classic but not Remastered; paired medians are `klyt01 = 1.00×` and `azit03 = 1.31×`). Across all 81 usable census fires, the 23 over-bright fires (`azit00/03/07`, `bika04`, `bsvr00`) have almost identical probe inputs (`pr_peak` med `0.692`) to the 50 on-target fires (`0.711`), so no single-constant tweak fixes them without dimming `klyt01`/`klyt05`/`bsyt05`. Root causes to address in a follow-up: (a) `FireScreenProbe` renders unoccluded into `R8G8B8A8_SRGB` while `ClassicPost` renders depth-tested into `R8G8B8A8_UNorm` (plus `WreckageFire` overlapping boxes and burst variance); (b) `FfxuRemasterFire.shader` flame ramp (`c3 = (1.0, 0.90, 0.62)`) reads pale/white at high `tempScale` and against daylight (`klyt01`).
2. **Cold first-frame probe JIT/material cost (`4.345 ms` on frame 712, `poll` max `2.529 ms`)**: steady `flush` is `<= 0.517 ms`, but first-frame `ProbeMaterial` creation / readback analysis could move pixel analysis to a background job if further smoothing is desired.
3. **OWNER-CHECKS 127**: decide whether `--fire-hue=game` (Remiem's blue-violet brazier) becomes the default.
