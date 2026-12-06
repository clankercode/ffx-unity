review fx-capture-cost: land
7b0f03b926d87441c484817c39036d57f62507a5

Independent review of `lane/fx-capture-cost` (brief `docs/lanes/briefs/B76-fx-capture-cost.md`, report at `e86bf809`, merged latest `ffxu-dev` `daa1e752` at `7b0f03b9`). Four review commits fixed real issues found during the audit:

- `4786d244` (`BenchSamples.cs`, `BenchTest.cs`): Pre-warm `BenchProbe.Span` buffers during the bench settle period and clear samples via `BenchProbe.ClearSamples()` before window start. Previously, leaving 13 `fx.*` probes active caused 19.5 MB of lazy `Span` array allocations (13 × 1.5 MB) on the first update frame inside every `--bench` window, creating a 14-18 ms artificial stall in `fx.tick` / `work_update_frames.max` and 2-3 extra GC collections (`3/3/3`–`5/5/5` in the report's JSONs vs `0/0/0`–`1/1/1` after the fix). Also resets `BenchProbe` in `Finish()` and `OnDestroy()`, and filters `Report()` to spans seen during the window.
- `eed3fcf8` (`EffectDrawView.Verify.cs`, `EffectDrawView.cs`): Initialize `--fx-verify` scratch arrays to `Array.Empty<T>()` (zero allocation when off; previously 44 KB eager), skip growing `_flags` during reference decode (`_flagsKnown = !reference`), and compare `Events` elements and `Distortion*` arrays in `VerifyDecode`.
- `3e76b5ef` (`FxCaptureCostTests.cs`): Add EditMode edge-case tests against independent pre-B76 references covering empty captures and 0-vertex draws, 1-vertex and 3-vertex non-quad draws (including blend warp), all-out-of-range captures (`±1e7f`, `±Infinity`, `NaN`), NaN and exact boundary values on positions and colours, `MemoryMarshal.Cast<Color, Vector4>` bit parity, `Frame` reuse across dirty/failed/clean decodes, and `BenchProbe.ClearSamples()`.
- `8c03f62b` (`docs/lanes/BACKLOG.md`): Name the exact native plug-in file and functions (`native/ffx-unity-core/src/abi/classic.rs`, `ffxu_effect_draws_with_topology_held` / `fxglow::encode_with_topology`) in the recorded follow-up.

## 1. Exactness and picture proof

Audited every fast path against `git diff ffxu-dev...HEAD`:
- `Frame.Decode` (`EffectDrawView.cs`): `p.x = -p.x` matches `Gd.Space.Point`; `p.x < 1e7f && p.x > -1e7f` (and `y`, `z`) matches `Mathf.Abs(...) < 1e7f` for all IEEE 754 values including `±1e7f`, `±Infinity`, and `NaN`; colour range checks `>= -.001f && <= 8` match `!Unset(c)` including `NaN`; block copies (`MemoryMarshal.Cast` + `CopyTo`) have disjoint arrays and checked bounds; `Clear()` resets `_flagsKnown` and `_invalidPoints` on every decode and failure; `SanitisePositions()` zeroes invalid points and sets `PointValid` so repeated `Build()` passes on a `_pending` capture match the old pass.
- `AppendPrimitives` (`EffectDrawView.Rendering.cs`): Exact parity for both triangle lists (reversed winding) and line lists, bounds, degenerate checks, trailing partials, and `KeepUnset`.
- `EffectBlend` (`EffectBlend.cs`): `_keptFlags` is copied in `Begin()` before `SanitisePositions()`, swapped into `_fromFlags` when blending; `Starts()` and `Jumped()` match `StartsReference()` float-for-float.
- `--fx-verify` (`EffectDrawView.Verify.cs`): Runs the pre-B76 decode (`reference: true`), old `AppendPrimitives`, old `Sanitise`, and `StartsReference` side-by-side and compares bit-for-bit (`SameBits`). Off by default with a single static bool check and zero allocations.
- Live proof on freshly built `8c03f62b` player (runtime code identical to `7b0f03b9`):
  - `--fx-verify` Besaid (devsave 7, Classic, x-boss headless): **840 captures, 825 blended starts, 0 mismatches**.
  - `--fx-verify` battle (`--devsave=7 --battle=8,0,4 --bench-auto-battle`, Remastered, x-boss headless): **840 captures, 827 blended starts, 0 mismatches**.
  - `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update matches, means `9.353 / 6.912 / 6.668` (B71: `9.352 / 6.912 / 6.668`).
  - `--selftest-effects --devsave=7` (x-boss headless): **PASS** (`30 effect draws (28 textured, 6 textures)`, `104 moving (up to 0.0186)`, `73 update(s) with moving cloth`, `0/121 allocating ticks (0 bytes)`).
  - ×2/×4 battle with effects (`--selftest-room-anim --devsave=7 --battle=8,0,4 --room-anim-speeds=2,4 --room-anim-fps=60 --room-anim-shots=60`, x-boss headless): **PASS**, `0 refused mesh upload(s)`, always-1x `x2@60 29.7 ticks/s`, `x4@60 28.0 ticks/s`; frame-to-frame RGB diff over 60 frames: ×2 median `0.337` / p95 `0.416` / max `0.440` (0 steps > 4× median), ×4 median `0.588` / p95 `0.708` / max `0.817` (0 steps > 4× median).

## 2. Independent before/after benchmarks (x-left `--exclusive`, 1920×1080 fullscreen)

Before: `ffxu-dev` (`8484710e`) effects code (`EffectDrawView.cs`, `EffectBlend.cs`, `EffectDrawView.Rendering.cs` + 35 lines of `BenchProbe` spans from `378df0f1`) on the same warmed `BenchSamples.cs` / `BenchTest.cs`. After: lane head (`8c03f62b`, runtime identical to `7b0f03b9`). All 6 runs quiet: other GPU `0.1%` avg (`0.4-0.7%` max), box CPU `21-22%` avg (`25-31%` max), matching GPU clocks. All times in ms.

| scene | fps | work mean/p95/p99 | update mean/p99 | render mean/p99 | GPU mean/p99 | fx.tick update mean/p95/p99 (max) | fx share | GC (0/1/2) |
|---|---|---|---|---|---|---|---|---|
| Classic Besaid before | 276.0 | 3.36/7.32/7.89 | 7.22/8.79 | 0.71/1.05 | 1.95/1.98 | 3.28/3.79/4.03 (4.60) | 45% | 0/0/0 |
| Classic Besaid after | 302.4 | 3.06/4.79/5.27 | 4.95/6.41 | 0.69/1.01 | 1.93/1.96 | 0.92/1.10/1.13 (1.19) | 19% | 0/0/0 |
| Remastered Besaid before | 241.2 | 3.80/8.00/8.84 | 7.82/10.38 | 0.84/1.29 | 2.85/4.00 | 3.22/3.79/4.04 (4.12) | 41% | 1/1/1 |
| Remastered Besaid after | 264.7 | 3.44/5.65/6.24 | 5.63/7.35 | 0.83/1.29 | 2.65/3.98 | 0.92/1.06/1.15 (1.19) | 16% | 1/1/1 |
| Remastered Battle before | 320.9 | 2.88/4.19/5.20 | 4.67/17.54 | 0.69/1.12 | 2.06/2.43 | 0.56/0.78/0.86 (0.90) | 12% | 1/1/1 |
| Remastered Battle after | 327.5 | 2.81/3.84/4.46 | 4.19/8.85 | 0.69/1.15 | 2.04/2.43 | 0.21/0.25/0.28 (0.35) | 5% | 1/1/1 |

GPU/CPU lines:
- Classic Besaid before: `others 0.1% avg (0.4% max); shader 800-800 MHz, mem 100-875 MHz; box CPU 21% avg (25% max)`
- Classic Besaid after: `others 0.1% avg (0.4% max); shader 800-800 MHz, mem 100-875 MHz; box CPU 22% avg (30% max)`
- Remastered Besaid before: `others 0.1% avg (0.7% max); shader 800-2020 MHz, mem 100-875 MHz; box CPU 22% avg (31% max)`
- Remastered Besaid after: `others 0.1% avg (0.4% max); shader 800-2020 MHz, mem 100-875 MHz; box CPU 22% avg (27% max)`
- Remastered Battle before: `others 0.1% avg (0.5% max); shader 800-1025 MHz, mem 100-875 MHz; box CPU 21% avg (28% max)`
- Remastered Battle after: `others 0.1% avg (0.4% max); shader 800-865 MHz, mem 500-875 MHz; box CPU 21% avg (25% max)`

`fx.tick` drops to 28% (Classic Besaid), 29% (Remastered Besaid), and 38% (Battle) of before—well below the 50% brief target—with work p99 down 2.6 ms in Besaid and 0.74 ms in Battle, zero render/GPU regression, and zero added GC collections.

## 3. Bench, docs, and checks

- Existing `BenchReport` / `BenchCost` columns retain identical semantics; new fields (`fx_*_mean`, `update_frames`, `between_frames`) and `--battle`/`--bench-auto-battle` flags are strictly additive.
- `docs/performance.md` (B76 section), `docs/dev-tools.md`, and `docs/lanes/BACKLOG.md` (including the native `ffxu_effect_draws_with_topology_held` / `fxglow::encode_with_topology` re-encode follow-up) are accurate.
- `tools/unity.sh check` (at `7b0f03b9`): `FFXU compile ok`.
- `tools/unity.sh test` (at `7b0f03b9`, `.scratch/unity-EditMode.QVY5bjhD.xml`): `1332 total, 1325 passed, 0 failed, 7 skipped` (all 12 `FxCaptureCostTests` passed).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Run folders cleaned on x-left (`460M`) and x-boss (`432M`). Review bench JSONs/logs kept under `.scratch/fx-capture-cost/review/` (`2.7M`).
