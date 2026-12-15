ready de2a498cc

# B393 desert-sand: Sanubia sand sphere and sand-mist flicker

Code commit: `de2a498cc` (`lane(desert-sand): fix ring-buffer sand flicker and own-camera VFX`) on branch `lane/desert-sand` (based on `000997405`).

## 1. Root causes

Both owner reports in Sanubia Desert West (`bika03`, map 138) trace to two distinct class-wide mechanisms affecting rooms across Spira:

1. **Periodic sand-mist flash (`2026-12-15_1740_bika03`, `2026-12-15_1743_bika03`, owner videos `~/2026-12-15 17-42-13.mp4` and `~/Videos/Screencasts/Screencast_20261215_174048.webm`):**
   - `bika03-fp15` (`key=D28BB800000004`, `pppDrawShapeField`, `14272_19_0_0_128_64.dds.phyre`, 14 active ~320 u sand-cloud quads = 56 verts) stores particles in a fixed ring buffer and emits live slots in slot order `0..count-1`.
   - At steady state, every 10 game updates (every 20 frames at 60 fps = 3 Hz), a newborn particle (`alpha = 0.019`) spawns into an earlier free ring slot one update before the oldest `alpha = 0` slot retires. Vertex count pulses `56 -> 60 -> 56`, shifting already-live full-brightness quad `q13` (`alpha ≈ 0.50..0.59`) up by +4 vertices into tail slot `q14` (`verts 56..59`).
   - `GrowthHold` (B248) held vertices `56..59` for one update on every growth. Holding `q14` hid a huge bright sand cloud across Cactuar Valley for one game update every 10 updates in **both Remastered and Classic**.

2. **Floating faceted translucent sand sphere with missing faces (`2026-12-15_1747_bika03`, `2026-12-15_1747_bika03_2`, Third-person camera at 2× zoom):**
   - `bika03-fp14` (`pppDrawMdlCameraDraw` / `pppDrawMdlCameraLoopDraw` with `drawMdl` flag `0x10`) is an atmospheric sand shell intended to surround the camera eye so the viewer sits inside it.
   - `pppFpLoop` (`0x00729ab0`) calls `MsCopyCameraMatrix(&g_pppCameraMatrix)` (`0x007c0070`, `g_pppCameraMatrix = 0x0230ff60`), computes `g_pppFillMatrix = inv(g_pppCameraMatrix)` (`0x0230fca0`), and runs all camera-attached field programs (`pppDrawMdlCamera*`, `pppDrawMdlInf*`, `pppDrawShapeCamera*`, `pppDrawRain*`), billboards, and `drawMdl` (`0x0071f320`) flag `0x10` CPU winding tests (`front()`).
   - In FFXU own-camera modes (Third person, First person, Free), `g_pppCameraMatrix` stayed locked to the invisible fixed game camera (`(-269.8, 40.5, -213.6)`). `bika03-fp14` therefore hung in mid-air at the game camera eye instead of centering on the drawn camera (`(-364.2, 62.9, -4.8)`), and `drawMdl` flag `0x10` culled half its faces (`40/80` triangles) against the invisible game camera.

## 2. Fixes (`de2a498cc`)

### Fix 1 — Carried-over ring-buffer quads in `GrowthHold` (class-wide)
- **Files:** `unity/FFXUnity/Assets/FFXU/Runtime/Effects/GrowthHold.cs`, `unity/FFXUnity/Assets/FFXU/Runtime/Effects/EffectDrawView.Rendering.cs`.
- Keeps zero-allocation flat per-quad summaries (`QuadSummary` across swapped `_olderQuads/_lastQuads/_nowQuads` arrays, pre-sized to 1024, recording only drawn vertices `0..visible`) and adds `GrowthHold.CarriedQuads`: when a draw grows by whole quads (`(now - prev) % 4 == 0`), it draws whole if every new tail quad is non-degenerate, has valid non-zero corner colours, and matches a previously drawn quad in `_older` within ±8% size, `max(12% of size, 1.5 u)` center step, ±0.025 RGB, and ±0.12 alpha.
- Stale unwritten B248 tails (`kami00`, `kami03`, `azit03`), garbage float colours, degenerate quads, and brand-new particles spawned at the tail stay held. `--fx-hold-last-only` disables the rule for A/B comparison.

### Fix 2 — Own-camera `g_pppCameraMatrix` strictly inside `pppFpLoop` (class-wide)
- **Files:** `native/ffx-unity-core/src/vfx_cull.rs`, `native/ffx-unity-core/src/abi/fx.rs`, `native/include/ffx_unity_fx.h`, `native/ffx-unity-core/tests/smoke.c`, `unity/FFXUnity/Assets/FFXU/Runtime/Cameras/CameraMath.cs`, `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Fx.cs`, `unity/FFXUnity/Assets/FFXU/Runtime/Cameras/CameraModes.cs`.
- Chains `PPP_FP_LOOP` (`0x00729ab0`) and `MS_COPY_CAMERA_MATRIX` (`0x007c0070`) in `vfx_cull::register`.
- While own-camera bypass is active (`BYPASS == true`) and `OWN_CAMERA` holds 16 finite floats, `ppp_fp_loop` saves 64 bytes at `g_pppCameraMatrix` (`0x0230ff60`) and `g_pppFillMatrix` (`0x0230fca0`) via RAII `RestoreBytes64` guards and sets thread-local `IN_FP_LOOP`. Inside `pppFpLoop`, `ms_copy_camera_matrix` writes FFXU's drawn field-space view matrix (`CameraMath.BuildFieldViewMatrix`, matching FFX's row-vector `MsCameraMatrix` with `field = (x, -y, z)`) **only** when `out == g_pppCameraMatrix` (leaving `UpdatePhyreViewProjectionMatrix`'s stack matrix, battles, scripts, and all Game-camera runs untouched with zero guest writes).
- Camera-attached shells/rain/spores (`pppDrawMdlCamera*`, `pppDrawShapeCamera*`, `pppDrawRain*`, `pppDrawMdlInf*`), billboards, and `drawMdl` flag `0x10` winding tests follow the drawn camera while `inv(V) * (V * W) == W` keeps world-space effects at their exact world coordinates. Classic in Game camera mode stays bit-identical. `--no-own-vfx-camera` disables the override for A/B comparison.

### Docs & dev test harness
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/README.md`: documented both B393 rules and flags.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/DesertSandTests.cs`: unit tests for `GrowthHold.CarriedQuads` (ring-buffer wrap, B248/azit03/brand-new/degenerate holds, `--fx-hold-last-only`) and `CameraMath.BuildFieldViewMatrix`.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/DesertSandSelfTest.cs`: dev-only capture & all-rooms census harness (`--selftest-desert-sand`).

## 3. Tests that failed first (and post-fix verification)

1. **EditMode (`DesertSandTests.RingBufferWrapShiftingLiveQuadIntoTailIsNotHeld`):**
   - **Before fix** (`.scratch/unity-EditMode.NDMAqKYm.xml`): **FAILED** — `Expected: 60, But was: 56` (shifted live tail quad `q14` was held).
   - **After fix** (`.scratch/unity-EditMode.t9WxJ0Sr.xml`): **52/52 PASS** (`DesertSandTests|FxCaptureCostTests|CameraCullTests|EffectAllocTests`, 0 failed, 0 skipped; includes `EffectAllocTests` 11/11 proving 0 B per-frame GC allocation).
2. **Native (`vfx_cull::tests::fp_loop_and_camera_copy_hooks_are_chained_for_own_camera_vfx`):**
   - **Before fix**: **FAILED** — `panicked at ffx-unity-core/src/vfx_cull.rs:322:13: 0x729ab0 must be chained by vfx_cull::register`.
   - **After fix**: **4/4 `vfx_cull` tests PASS**; full `tools/native.sh test` **PASS** (workspace + `smoke.c` exercising `ffxu_fx_set_own_camera` / `ffxu_fx_own_camera_applied` + live game tests, `0 game-gated tests skipped`).

## 4. All-rooms census (91 unique reachable rooms across Spira)

Run via `--selftest-desert-sand` (`--desert-census-all`) across developer saves 7, 64, and 82 on `x-boss` headless, measuring 30 updates per room in Game camera mode (Class 1 carried vs held vs paired) followed by an 8-update own-camera shift of `(+80, +30, +80)` (`|Δ| = 117.05 u`) to identify camera-attached VFX (Class 2).

### Class 1 — Rooms with carried-over ring-buffer quads (21 rooms)
20 rooms triggered `CarriedQuads` within the 30-update room-load window, plus `bika03` once `bika03-fp15`'s 14-quad ring fills after ~5 s of dwell:

| Map | Room | Draws | Held upd | Carried upd | Programs |
|---:|---|---:|---:|---:|---|
| 17 | `/map/bsvr/bsvr00/` | 197 | 0 | 8 | `bsvr00-fp1..8` (8) |
| 22 | `/map/bsil/bsil05/` | 57 | 201 | 10 | `bsil05-fp15,23,26,28,32,38,41,...` (8) |
| 42 | `/map/bsyt/bsyt00/` | 16 | 24 | 2 | `bsyt00-fp0,1` (2) |
| 45 | `/map/klyt/klyt11/` | 80 | 24 | 4 | `klyt11-fp0..3` (4) |
| 50 | `/map/bjyt/bjyt03/` | 58 | 58 | 4 | `bjyt03-fp16,17,20,21` (4) |
| 52 | `/map/bjyt/bjyt06/` | 145 | 119 | 34 | `bjyt06-fp4,10..13` (5) |
| 56 | `/map/nagi/nagi05/` | 13 | 13 | 19 | `nagi05-fp0,3,4,12,26` (5) |
| 62 | `/map/lchb/lchb08/` | 439 | 0 | 16 | `magic-01f9` (1) |
| 103 | `/map/bsyt/bsyt05/` | 181 | 17 | 3 | `bsyt05-fp0,1` (2) |
| 132 | `/map/znkd/znkd06/` | 84 | 94 | 25 | `znkd06-fp0,5,13` (3) |
| 134 | `/map/znkd/znkd07/` | 47 | 8 | 6 | `znkd07-fp48,49` (2) |
| 135 | `/map/guad/guad00/` | 171 | 0 | 6 | `guad00-fp5..10` (6) |
| 138 | `/map/bika/bika03/` | 131 | 3 (ramp) | steady-state | `bika03-fp15` (every 10 upd once ring fills) |
| 146 | `/map/bsyt/bsyt03/` | 109 | 0 | 5 | `bsyt03-fp0..4` (5) |
| 172 | `/map/guad/guad02/` | 43 | 0 | 2 | `guad02-fp0,1` (2) |
| 174 | `/map/guad/guad04/` | 41 | 0 | 2 | `guad04-fp2,3` (2) |
| 219 | `/map/azit/azit04/` | 53 | 62 | 32 | `azit04-fp3,18,28,29` (4) |
| 223 | `/map/nagi/nagi00/` | 15 | 3 | 12 | `nagi00-fp6` (1) |
| 225 | `/map/zkrn/zkrn02/` | 150 | 172 | 7 | `zkrn02-fp0,1,12,13` (4) |
| 276 | `/map/azit/azit00/` | 18 | 37 | 29 | `azit00-fp4,6,7,8` (4) |
| 286 | `/map/azit/azit06/` | 21 | 50 | 31 | `azit06-fp1,3,5` (3) |

**B248 safety (16 held-only rooms with 0 carried releases):** every stale/brand-new growth stayed held, including Thunder Plains (`kami00`: 20 held / 0 carried — `kami00-fp21` 1280-vert mist sheet 15 held / 0 carried; `kami03`: 30 held / 0 carried; `kami04`: 6 held / 0 carried), Macalania (`maca00`: 48/0, `maca02`: 24/0, `maca04`: 22/0, `mcfr00`: 16/0), Mt Gagazet (`mtgz00`: 6/0), `klyt09` (32/0), `djyt04` (29/0), `ikai06` (14/0), `ssbt01` (14/0), `sins02` (3/0), `sins04` (8/0), `dome00` (8/0), and `bika03` ramp-up (3/0).

### Class 2 — Rooms with camera-attached VFX following the drawn camera (14 rooms, 53 draws)
Expected rigid camera shift `|(80, 30, 80)| = 117.05 u`, `dot = 1.000`:

| Map | Room | Draws | Shift dist (u) | Alignment (dot) | Programs (role) |
|---:|---|---:|---:|---:|---|
| 57 | `/map/lchb/lchb07/` | 1 | 45.9 | 0.943 | `lchb07-fp22` |
| 62 | `/map/lchb/lchb08/` | 4 | 109.4..119.8 | 0.826..1.000 | `lchb08-fp1` (117.0, 1.000), `fp2`, `fp3` |
| 103 | `/map/bsyt/bsyt05/` | 1 | 79.5 | 0.916 | `bsyt05-fp4` |
| 136 | `/map/bika/bika01/` | 9 | 117.0..117.5 | 1.000 | `bika01-fp20` (Sanubia sand sphere) |
| 137 | `/map/bika/bika02/` | 9 | 117.0..117.5 | 1.000 | `bika02-fp5` (Sanubia sand sphere) |
| 138 | `/map/bika/bika03/` | 4 | 117.0 | 1.000 | `bika03-fp14` (Sanubia sand sphere — owner report) |
| 140 | `/map/kami/kami00/` | 2 | 64.4..116.3 | 0.946..1.000 | `kami00-fp20` (2000-vert rain, 116.3, 1.000), `fp1` |
| 162 | `/map/kami/kami03/` | 3 | 52.3..116.3 | 0.946..1.000 | `kami03-fp30` (1000+2000-vert rain, 1.000), `fp3` |
| 200 | `/map/ssbt/ssbt01/` | 4 | 116.6 | 1.000 | `ssbt01-fp0`, `ssbt01-fp1` (airship deck shells) |
| 203 | `/map/sins/sins02/` | 1 | 67.4 | 0.829 | `sins02-fp37` |
| 204 | `/map/sins/sins04/` | 9 | 117.0 | 1.000 | `sins04-fp1`, `fp24`, `fp25` (Sin sky/aura domes) |
| 221 | `/map/mcfr/mcfr04/` | 3 | 103.4..114.1 | 0.881..0.997 | `mcfr04-fp13`, `mcfr04-fp22` |
| 256 | `/map/kami/kami04/` | 2 | 117.2..117.8 | 1.000 | `kami04-fp0` (1000+4000-vert rain, 1.000) |
| 258 | `/map/omeg/omeg00/` | 1 | 60.2 | 0.910 | `omeg00-fp6` |

## 5. Before / after pictures and 60 fps clips (visually inspected)

All captures live under `.scratch/desert-sand/` (1280×720 16:9 and 1920×810 21:9, both Remastered and Classic; all 8 MP4 clips are upright 1280×720 60 fps 90 frames / 1.50 s).

1. **Cactuar Valley sand-mist flash (`bika03`, owner camera `(336.8, 44.7, -409.9) -> (346.8, 22.8, -344.1)`, FOV 38.7°):**
   - **BEFORE clips & 6× diffs** (`before-clip-valley-remastered.mp4`, `before-clip-valley-classic.mp4`, `before-diff-clip-valley-remastered.png`, `before-diff-clip-valley-classic.png`):
     - Remastered: **10 flash peaks** in 90 frames (`p99 = 21.7..30.3 / 255`, `max = 58.3 / 255`, every 20 frames = 10 game updates).
     - Classic: **9 flash peaks** in 90 frames (`p99 = 24.7..30.0 / 255`, `max = 65.3 / 255`, every 20 frames = 10 game updates).
     - Visually, both 6× diff images show a bright yellow-white burst spanning the entire cactus valley and cacti behind the dark Cactuar stone silhouette where the held `bika03-fp15` sand quad blinks out for one tick.
   - **AFTER clips & 6× diffs** (`after-clip-valley-remastered.mp4`, `after-clip-valley-classic.mp4`, `after-diff-clip-valley-remastered.png`, `after-diff-clip-valley-classic.png`, plus 21:9 stills `after-bika03-21x9/valley-{remastered,classic}.png`):
     - Remastered: **0 flash peaks** (`max_p99 = 4.00 / 255` across all 90 frames).
     - Classic: **0 flash peaks** (`max_p99 = 4.00 / 255` across all 90 frames).
     - Visually, both 6× diff images are almost completely pitch dark (only faint continuous mist drift), and the 16:9 and 21:9 stills show thick, soft, smooth sand mist hovering over the Cactuar stone and cactus valley in both Remastered and Classic.

2. **Third-person floating faceted sand sphere (`bika03` entrance 2, Third-person `yaw=158°, zoom=2.0`):**
   - **BEFORE stills & clips** (`before-bika03/third-{remastered,classic}.png`, `before-clip-third-{remastered,classic}.mp4`):
     - `bika03-fp14` remained centered at the invisible game camera `(-269.8, 40.5, -213.6)` with `40/80` triangles culled.
     - Visually, both Remastered and Classic show a translucent yellowish faceted polygonal half-sphere hanging in the sky above Tidus with a sharp vertical seam cutting into the left dune ridge.
   - **AFTER stills & clips** (`after-bika03/third-{remastered,classic}.png`, `after-bika03-21x9/third-{remastered,classic}.png`, `after-clip-third-{remastered,classic}.mp4`):
     - `bika03-fp14` centers to the exact tenth of a unit on the drawn Third-person camera (`camPos=(-364.2, 62.9, -4.8)`, `ctr=(-364.2, 62.9, -4.8)`).
     - Visually, across both 16:9 and 21:9 and both Remastered and Classic, the floating sphere and vertical dune seam are 100% gone: clean blue sky with clouds above smooth golden dunes, Tidus standing in the center, and both wooden signposts unobstructed.

## 6. Cost (`x-left --exclusive`, RX 5700 XT, `bika03` map 138 ent 2, 1861×1024 Remastered, 10 s windows)

| Case | Main work minus waits (mean / p95 / p99) | Render thread (mean / p95 / p99) | GPU (mean / p95 / p99) | FPS / p99 | Draws | GC/frame |
|---|---:|---:|---:|---:|---:|---:|
| Third-person BEFORE (`--fx-hold-last-only --no-own-vfx-camera`) | 3.49 / 5.87 / 6.42 ms | 0.98 / 1.28 / 1.39 ms | 2.59 / 3.55 / 3.71 ms | 262.5 / 6.69 ms | 267 | 0.5 KB |
| Third-person AFTER (defaults) | 3.55 / 5.85 / 6.64 ms | 0.96 / 1.28 / 1.43 ms | 2.63 / 3.66 / 3.97 ms | 260.1 / 6.86 ms | 267 | 0.5 KB |
| Game camera BEFORE (`--fx-hold-last-only --no-own-vfx-camera`) | 3.11 / 5.24 / 5.90 ms | 1.02 / 1.34 / 1.52 ms | 2.52 / 3.92 / 4.35 ms | 284.7 / 6.30 ms | 281 | 0.6 KB |
| Game camera AFTER (defaults) | 3.11 / 5.33 / 5.93 ms | 1.01 / 1.37 / 1.52 ms | 2.52 / 3.92 / 4.31 ms | 285.7 / 6.28 ms | 280 | 0.6 KB |

Zero extra draw calls, zero extra GC, and main/render/GPU deltas are within run-to-run noise (`+0.00 ms` mean work and `+0.00 ms` mean/p95 GPU in Game camera; `+0.06/-0.02 ms` mean/p95 work, `-0.02/+0.00 ms` render, `+0.04/+0.11 ms` GPU in Third person).

Verbatim `GPU during the run:` lines from `x-left`:
- Third-person BEFORE (`20261215-195810-1921808.log`): `GPU during the run: others 0.5% on average, 1.2% at most (19:59:28 gnome-shell:1.2), over 11 samples; GPU busy 56% on average; shader clock 800-1955 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 37% at most`
- Third-person AFTER (`20261215-195954-1968430.log`): `GPU during the run: others 0.5% on average, 1.2% at most (20:03:41 gnome-shell:1.2), over 10 samples; GPU busy 51% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 30% at most`
- Game camera BEFORE (`20261215-200404-2068770.log`): `GPU during the run: others 0.5% on average, 1.3% at most (20:04:10 gnome-shell:1.3), over 10 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 28% at most`
- Game camera AFTER (`20261215-200435-1921807.log`): `GPU during the run: others 0.5% on average, 1.2% at most (20:05:23 gnome-shell:1.2), over 10 samples; GPU busy 54% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 34% at most`

## 7. Checks

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`)
- `tools/unity.sh test EditMode "DesertSandTests|FxCaptureCostTests|CameraCullTests|EffectAllocTests"`: **PASS** (`52/52 passed, 0 failed, 0 skipped`, `.scratch/unity-EditMode.t9WxJ0Sr.xml`)
- `tools/native.sh clippy`: **PASS** (0 warnings)
- `tools/native.sh test`: **PASS** (full workspace + `smoke.c` + live game tests, `0 game-gated tests skipped`)
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (verified `ffxu_fx_set_own_camera` and `ffxu_fx_own_camera_applied` exported in `libffx_unity_core.so`)
- `tools/unity.sh build linux64`: **PASS** (`FFXU build linux64: Succeeded (0 errors)`)
- `tools/xleft.sh sweep 7 15 27`: **PASS 3/3 EXACT** (`7: matched=True mean=9.263`, `15: matched=True mean=6.893`, `27: matched=True mean=6.681`, median/worst `6.893 / 9.263`)
- `tools/xleft.sh clean --all && tools/xleft.sh --host x-boss clean --all`: **DONE** (`x-left` 359M and `x-boss` 4.5G removed)
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`)
