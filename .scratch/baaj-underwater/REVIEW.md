land with follow-ups
reviewed head bb215e685

# B381 baaj-underwater — independent review

Merged `ffxu-dev` at `ad7f7d615` (and rebuilt/installed the native plugin for the merged native changes), audited the surface gate, shader, census tool, `bjyt08` walk, pictures, and GPU cost, fixed three classes of defects with red-first tests, and re-verified on Vulkan, OpenGL Core, and the sweep.

## Findings and fixes

1. **OpenGL Core depth bug, sky depth no-op, and derivative-unsafe early-out — FIXED in `073c1878a`** (`UnderwaterLook.shader`, `UnderwaterTests.cs`).
   - **Critical OpenGL Core (`!UNITY_REVERSED_Z`) defect:** `WorldAt(pixel, raw)` passed raw `[0, 1]` depth directly to `ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP)` without remapping to `[-1, 1]` via `lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw)`. Because the owner runs Linux OpenGL Core, every scene pixel reconstructed ~2× too far along the ray, pushing `bjyt02`'s dry stone platform and walls below `y = 121.3` and leaving caustics and teal fog across the dry platform (reproduced live in `review-pics/bjyt02-glcore-before.png`, fixed in `review-pics/bjyt02-glcore-after.png`).
   - **Sky fallback no-op:** `IsSky(raw) ? lerp(raw, UNITY_RAW_FAR_CLIP_VALUE, .999) : raw` evaluated to exact `raw` (exact far plane) when `IsSky(raw)` was true. Replaced with `SkyRaw()` (`1e-5` on reversed-Z, `1 - 1e-5` on GL) so sky rays reconstruct finitely inside the far clip plane.
   - **Early-out and derivatives:** Previously, `Frag` computed four wobble `sin()` calls before `if (wet <= 0)` (even on dry pixels and in Clear where `_UwWobble.x == 0`), recomputed `WorldAt` and `ToLinear` redundantly, executed `ddx(w)`/`ddy(w)` and implicit-LOD `SAMPLE_TEXTURE2D_X` *after* the non-uniform `if (wet <= 0) return` (undefined on 2×2 quads straddling the waterline and inhibiting clean wave early-out), and still rasterized dry motes in `VertMote`. Fixed by hoisting `eyeUnder` to `VertQuad`, computing `cross(ddy(w), ddx(w))` before `if (wet <= 0)`, moving wobble inside `if (_UwWobble.x > 0)` with `LOAD_TEXTURE2D_X` / `SAMPLE_TEXTURE2D_X_LOD(..., 0)` (and preventing bent wet pixels from sampling dry pixels), and culling dry motes in `VertMote`.
   - Red-first test: `UnderwaterShaderHandlesOpenGlDepthAndKeepsDerivativesBeforeEarlyOut` (failed before `073c1878a`, passed after).

2. **Execution-order race with `FoliageRuntime`, stale `Surface` across transitions, and Foliage-Off fallback — FIXED in `d31894964`** (`UnderwaterRuntime.cs`, `UnderwaterSense.cs`, `UnderwaterTests.cs`).
   - `UnderwaterRuntime` and `FoliageRuntime` both used `[DefaultExecutionOrder(160)]`, creating an undefined frame-0 order on room transitions. Bumped `UnderwaterRuntime` to `165`.
   - `UnderwaterSense.TickAt` cleared `Hold`/`Why` on room or battle transitions but did not clear `Surface`; now clears `Surface` and the cached scan on room/battle changes and in 2D-only rooms.
   - When Foliage, Path Detail, and Vines are all Off (or deferred), `FoliageRuntime.WaterLevel` stayed `null`, silently disabling the `bjyt02` gate. Added a once-per-room cached `MapParts` fallback scan using `FFXU/Classic/Water` + `FloraUnderwater.IsLevelWaterBounds`; verified live with `--foliage=off --vines=off --path-detail=off` (`surface 121.3`, `gated_frames 321/321`, `dry_mean 0.000`).
   - Red-first tests: `UnderwaterRuntimeExecutesAfterFoliageRuntime`, `SurfaceAndGateClearOnRoomAndBattleTransitions` (both failed before `d31894964`, passed after), plus `ResolveSurface` fallback assertions.

3. **Dev-only census path containment and 2-frame drop detection — FIXED in `bb215e685`** (`UnderwaterCensus.cs`, `UnderwaterTests.cs`).
   - `--underwater-census=DIR` accepted `..` or external absolute paths that escaped `Paths.Data`; `--shot-dir=DIR` resolved relative paths against CWD instead of `Paths.Data`; and `--underwater-census-looks` / level codes flowed unsanitized into output filenames (`frames-{tag}.tsv`, `cells-{tag}.tsv`, `clip-{tag}`, `census-{tag}.png`). Also multi-entrance specs for the same map overwrote each other's files.
   - Confined both `--underwater-census` and `--shot-dir` strictly inside `Paths.Data` (`ResolveDirInRoot`), sanitized tag segments (`SafeSegment`) and verified child paths (`ResolveChildPath`), included entrance index in `Tag`, and verified release builds cannot activate the census (`Allowed(BuildFlavor.IsDev, dir)`).
   - At 120 fps at ×2, a single 60 Hz game-update overlay drop lasts 2 rendered frames (`[50, 60, 60, 50]`), which the 1-frame reversal rule missed. Extended `ComputeFlicker` to detect both 1-frame reversals and 2-frame single-update drops.
   - Red-first tests: `CensusNeverRunsInReleaseAndNeverWritesOutsideItsFolder`, `CensusDetectsTwoFrameSingleUpdateOverlayDrops` (failed before `bb215e685`, passed after).

## Audit notes (gate, MSAA, transparents, bjyt08, GPU cost)

- **Gate edge cases:**
  - **Sky (far plane):** Upward/horizon sky rays stay above `surface + GateSoft` (`Wet = 0`, dry); downward sky rays that cross the water plane within `far` (`65536`) evaluate below `surface` (`Wet = 1`). Fixed `SkyRaw()` ensures finite reconstruction.
  - **Eye at surface:** `eyeY == surface` evaluates `under = 0.5` (midpoint of the ±3-unit `GateSoft` band), easing smoothly from `0` at `surface + 3` to `1` at `surface - 3`.
  - **2D / transparent layers:** 2D-only rooms (`LayersOnly`) disable `UnderwaterSense` completely (`flat = true`). Alpha-blended transparents above water that do not write depth inherit the depth behind them (pre-existing limitation of post-transparent depth reconstruction; no visible defect in `bjyt02`).
  - **MSAA:** On Vulkan, URP auto-resolves depth so `LOAD_TEXTURE2D_X(_UwDepth, ...)` works at MSAA 2×/4× (verified live below). On OpenGL Core, `AntiAliasingSettings.MsaaSupported` already gates MSAA off and falls back to SMAA.
  - **×1 / ×2:** `Wet()` depends only on world/eye heights and is speed-independent; `_UwTime` follows `EffectClock`; `Hold` (0.35 s) and `Strength` ease (0.25 s) run on real time.
  - **Transitions (room change, battle, F7, load into fully underwater room):** With `d31894964`, `Surface` and `Hold` clear immediately on room/battle changes, F7 snaps `Strength = 0` under Classic and refreshes `_UwGate` on returning to Remastered, and loading a fully underwater room (`"field"`/`"battle"`) sets `_UwGate = 0`.
- **Census and `bjyt08` verdict (×2 walk in Remastered vs Classic):**
  - Ran fresh walks from Entrance 0 (`104:295:0@-6/-171`, `--speed=2`, 120 fps) in Remastered and Classic separately (in a combined `rem,cla` run, Classic starts already standing at `(-6, -171)`).
  - In `bjyt08`, while swimming (`water bits 6`, `field`), `Strength` is `1.000` (not 0.024) and B93 hides `bjyt08-fp0` and `bjyt08-fp1` by kind (`covers 0.26..1.00`). When the camera rises past `y = -4` (`water 6 → 4 → 0`), `WetByFlags` turns off immediately while `Hold` keeps `Strength = 1` for 0.35 s, then `Strength` eases linearly `1.000 → 0.000` over 0.25 s (~40 frames). The `0.024 → 0` step cited by the lane is simply the final frame of that ease-out (`0.018 → 0.000`, whole-frame luma step `−0.057/255`, invisible).
  - Both looks have brief bright flashes near the surface/platform (`whole_step_max` 15.92 Remastered vs 16.20 Classic); Remastered flashes less than Classic across 1-frame (379 vs 609), 2-frame (56 vs 133), and 3-frame (21 vs 41) cell checks. Note also `UnderwaterCensus`'s `dry_mean` is a ray/gate estimate (`!gated ? above * strength : 0`), not a pixel check, which is why it did not catch the OpenGL depth bug.
- **GPU p95/p99 investigation (lead note):**
  - **Not branch divergence — AMD RX 5700 XT DPM shader-clock downclocking at 1×.**
  - At 1× in `bjyt02`, the game is CPU-bound (~3.33 ms frame gap, GPU busy 58–61%), sitting right on the RX 5700 XT's DPM boost-hold cliff. Turning the gate ON reduces GPU work (`p50` drops **−0.177 ms**, 2.579 → 2.402 ms), lowering GPU busy enough that DPM drops SCLK from 2020 MHz to 1305 / 800 MHz more often during the 20 s window (confirmed directly in `.gpu-others.txt`, where 800 MHz samples stretch a 2.40 ms frame to 4.5–6.0 ms and lift 1× p95/p99).
  - **Proof at steady clocks (`--aa=msaa4`, GPU busy 69–71%, zero mid-run 800 MHz drops, SCLK 1825–2020 MHz):** the gate is strictly faster across **every** percentile by ~0.19 ms, with `p99 − p50` flat at 0.031 ms (ON) vs 0.026 ms (OFF).
  - Fix `073c1878a` also lowered 1× gate-on GPU times vs the lane's baseline (`2.571 / 2.420 / 3.427 / 4.989` → `2.548 / 2.402 / 3.381 / 4.792 ms` mean/p50/p95/p99).

### Cost (`bjyt02`, devsave 104, `x-left`, `--exclusive`, Vulkan, 1861×1024, head `bb215e685`)

Values in ms (`mean / p95 / p99`, GPU also shows `p50`). Frame gap for context: 3.32–3.33 ms (1×), 3.36–3.48 ms (MSAA 4×).

| Run | Main work (minus present wait) | Render thread | GPU (`mean / p50 / p95 / p99`) | GPU during the run |
|---|---|---|---|---|
| 1× gate ON (`review-runs/final-1x-on.json`) | 2.949 / 5.472 / 7.195 | 0.922 / 1.292 / 1.453 | 2.548 / 2.402 / 3.381 / 4.792 | others 0.4% avg, 1.2% max (13 samples); GPU busy 58%; SCLK 800–2020, MCLK 100–875 MHz; CPU 27% avg, 34% max |
| 1× gate OFF (`review-runs/final-1x-off.json`) | 2.944 / 5.575 / 6.896 | 0.944 / 1.287 / 1.467 | 2.630 / 2.579 / 2.899 / 3.752 | others 0.4% avg, 1.2% max (13 samples); GPU busy 61%; SCLK 800–2020, MCLK 100–875 MHz; CPU 27% avg, 35% max |
| MSAA 4× gate ON (`review-runs/final-msaa4-on.json`) | 2.937 / 5.537 / 7.344 | 0.886 / 1.228 / 1.428 | 3.156 / 3.160 / 3.180 / 3.191 | others 0.3% avg, 1.1% max (11 samples); GPU busy 69%; SCLK 1825–2020 active (800–2020 incl. teardown), MCLK 100–875 MHz; CPU 25% avg, 31% max |
| MSAA 4× gate OFF (`review-runs/final-msaa4-off.json`) | 2.944 / 5.707 / 7.238 | 0.901 / 1.238 / 1.428 | 3.348 / 3.350 / 3.368 / 3.376 | others 0.4% avg, 1.3% max (11 samples); GPU busy 71%; SCLK 1915–2020 active (800–2020 incl. teardown), MCLK 100–875 MHz; CPU 26% avg, 37% max |

## Pictures (all inspected)

- **Lane pictures (`pics/bjyt02-*`):** Verified all 6. `above-rem-gateoff` shows bright caustic rings and teal haze over the dry tiles; `above-rem-gateon` keeps the platform dry and confines the look to the pool; `above-cla` shows Classic's grey mist over the pool. `under-rem-gateoff` floods the dry far ruin walls with teal haze and air motes; `under-rem-gateon` keeps the walls above the waterline dry (note: the camera is at `eye_y = 126.1`, 4.8 units *above* `surface = 121.3`, not submerged); `under-cla` shows Classic's grey mist across the upper half.
- **Final-head pictures (`review-pics/` at `bb215e685`):**
  - `bjyt02-above-rem.png` (Vulkan, `eye_y = 210.6`): dry stone platform, Tidus, save sphere, and walls are clean and warm; teal underwater look stays below the waterline.
  - `bjyt02-above-cla.png` (Vulkan, `eye_y = 210.6`): Classic look with grey misty haze over the pool and clean dry platform.
  - `bjyt02-under-rem.png` (Vulkan, swim view `eye_y = 126.1`): Tidus swimming in the pool; dry ruin walls and stormy sky above the waterline stay dry, while the pool below has the clear teal underwater look and no stray air motes.
  - `bjyt02-under-cla.png` (Vulkan, swim view `eye_y = 126.1`): Classic look with heavy grey mist across the pool and ruin walls.
  - `bjyt02-glcore-before.png` (`--api glcore`, `--camera=third`, pre-fix `ad7f7d615`): broken OpenGL depth puts bright caustic rings across the dry platform under Tidus and teal fog halfway up the dry left stone pillar and far walls.
  - `bjyt02-glcore-after.png` (`--api glcore`, `--camera=third`, fixed `bb215e685`): every dry platform tile, pillar, arch, and far wall above the waterline is crisp dry stone; the underwater look stops cleanly at the water surface.

## Checks

- **Tests fail first on `ffxu-dev`:** Reverted the lane's runtime files (`UnderwaterLook.shader`, `UnderwaterParams.cs`, `UnderwaterSense.cs`, `UnderwaterCensus.cs`) to `ffxu-dev` in a scratch commit and ran `tools/unity.sh check` — failed with `CS0117`/`CS1061` on all four new tests (`GatesBySurface`, `Wet`, `GateOf`, `GateSoft`, `SurfaceForTest`), then restored `ad7f7d615`. Each review fix also had its test fail red before the fix commit.
- `tools/unity.sh check`: `FFXU compile ok`, EXIT 0.
- `tools/unity.sh test EditMode "Underwater|Caustic|Fx|LiveLook|Water"`: **236/236 PASS** (0 failed, 0 skipped), EXIT 0.
- Final Linux player build (`tools/unity.sh build linux64 --full`): `FFXU build linux64: Succeeded (0 errors)`, EXIT 0.
- Exact sweep: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater-review tools/xleft.sh --host x-left sweep 7 15 27` — **3/3 PASS** (`7: 9.263`, `15: 6.891`, `27: 6.681`, exact map/update matches), EXIT 0.
- Privacy check (`python3 -I tools/check-privacy.py`): clean before every commit.
- Clean-up: ran `tools/xleft.sh clean --all` on both `x-left` (349 MB removed) and `x-boss` (305 MB removed); removed temporary local `.scratch/xleft`, `.scratch/sweep`, and `unity-*.log`/`.xml` files. Kept cited evidence in `.scratch/baaj-underwater/review-pics/` and `.scratch/baaj-underwater/review-runs/`.

## Follow-ups

- In `bjyt02` when swimming upward through the water surface (`+swim18`), `g_AtelInWater` clears at `eye_y ≈ 120.8` (0.5 units below `surface = 121.3`), switching `Why` from `"field"` (`Gate = 0`, `Wet = 1`) to `"overlay"` (`Gate = 1`, `under ≈ 0.63`) on one frame. Shifting the eye-under ease band to `[surface, surface + 2 * GateSoft]` (so `under == 1` everywhere `eyeY <= surface`) would eliminate that minor surface-break step.
- In `bjyt08` when surfacing from Entrance 0 (`water 6 → 4 → 0`), `WetByFlags` turns off immediately while `Sense.Under` stays held for 0.35 s, causing `bjyt08-fp0`/`fp1` to un-hide on the same frame the underwater pass is still active (still a smaller luma step than Classic).
- Carry-overs from the lane's report: `bsil00` Remastered water flicker while wading (water lane); Via Purifico dev save for census coverage; unpausing before census warps (`bsil03`, `lchb13`).
