ready 6a2df0df

# Lane B210 `pyre-gpu`: PyreSmoke GPU Cost Reduction

## Summary

B202 (`smoke-cost`) moved `PyreSmoke`'s CPU mesh build to Burst jobs, cutting main-thread cost of a 64-fly death from +2.96 ms to +0.18 ms, but left GPU cost at **+1.628 ms** on x-left (AMD Radeon RX 5700 XT, RADV NAVI10, 1861×1024 Vulkan), failing B109's **0.5 ms per burst** GPU gate.

Stage-by-stage GPU profiling on x-left (`--exclusive`) isolated where the 1.63 ms went:
- **~72% (~1.18 ms)**: procedural 3D integer-hash value noise (`ValNoise`/`ValNoise2`, 32 integer hashes = 160 quarter-rate `v_mul_lo_u32` ops/pixel across additive ribbon overdraw).
- **~21% (~0.34–0.40 ms)**: the 4-strand braided light loop + `Pal()` trigonometric palette evaluations (4 `sin()`s per call, called up to 4× per strand + sheet/motes/wake).
- **~5% (~0.086 ms when separated; ~0.323 ms in the uber-shader)**: pyrefly light quads sharing the smoke ribbon uber-shader's register footprint and branch divergence.
- **~10% (~0.17 ms)**: vertex transform, rasterization, and additive ROP blend across dead outer ribbon margin and faded tails (~60% of raw ribbon overdraw lies in faint tails `share ∈ [0.6, 1.0]`).
- **0.00 ms**: the RenderGraph pass itself, depth read, and bloom feed add negligible overhead.

Fixing all four bottlenecks cuts 64-fly death GPU cost on x-left from **1.628 ms → 0.256 ms** (10-segment) / **0.447 ms** (20-segment with `--fx-pause-check`), cuts Zanarkand's densest field room (`zkrn03`) GPU delta by **4.1×** (**+0.316 ms → +0.077 ms**, p95 **2.575 → 1.954 ms**), keeps `--pyre-smoke-managed` working (0.368 ms median; 0.0000/255 nearest-fly A/B diff), adds 0 B/frame GC, and preserves the Remastered Smoke pyrefly look at ×1/×2/×4 and paused.

---

## GPU Profiling Breakdown (x-left `--exclusive`, RX 5700 XT, 1861×1024 Vulkan, 64-fly death)

Measured with `--selftest-fx-pyreflies --devsave=7 --battle=3,0,0 --fx-fps=60 --fx-cost=1 --fx-cost-radius=30`:

| Stage | Shader / Pass Configuration | GPU Delta (ms) | Takeaway |
|---:|---|---:|---|
| 0 | Unmodified baseline (`add552ad`, 10-seg / 4-seg check) | **1.628** / 1.648 | Full baseline cost (~3.25× over 0.5 ms gate) |
| 1 | Empty RenderGraph pass (0 draw calls) | ~0.00 | No extra pass, depth-read, or bloom-feed overhead |
| 2 | 2832 verts + raster + early `clip(-1)` | 0.163 | Base vertex + rasterizer setup |
| 3 | 2832 verts + raster + ROP `return 0` | 0.176 | Additive ROP blend adds ~0.013 ms |
| 4 | 55 Light quads in combined uber-shader | 0.323 | High VGPR occupancy loss from sharing Smoke shader |
| 11 | 55 Light quads in dedicated pass | **0.086** | Separating Light pass saves ~0.237 ms |
| 6 | Smoke through 1× `ValNoise2` warp | 0.548 | +0.37 ms for a single 3D integer-hash `ValNoise2` |
| 7 | + 4-strand braided loop + wave | 0.954 | +0.406 ms for 4 strands + `Pal()` trig |
| 8 | + `body` 1× `ValNoise` | 1.486 | +0.532 ms for `body` 3D hash noise |
| 9 | + `ValFbm2` (2× `ValNoise`) + filaments | 1.591 | Remaining caustic filaments + motes + wake |
| 10 | `clip(-1)` on `fade * edges < 0.004` (abandoned) | 1.913 | **+0.265 ms slower** on RADV due to early-Z/wave kill penalty; replaced by `return 0` + CPU geometry trim |

---

## Causes and Fixes (`file:line`)

1. **Uber-shader VGPR pressure & primitive divergence**
   - *Cause:* Smoke ribbons, pyrefly lights, and death flashes shared one draw call and one uber-shader (`FfxuPyreSmoke.shader`), forcing light quads to inherit the ribbon shader's register footprint (0.323 ms vs 0.086 ms).
   - *Fix:* Split `FFXU/Remaster/PyreSmoke` into three specialised passes drawn in the same `FFXU pyreflies (smoke)` RenderGraph pass: Pass 0 `PyreSmokeRibbon` (`FfxuPyreSmoke.shader:50-273`), Pass 1 `PyreSmokeLight` (`FfxuPyreSmoke.shader:275-333`), Pass 2 `PyreSmokeFlash` (`FfxuPyreSmoke.shader:335-379`). Partitioned mesh indices into three contiguous submeshes `[smoke | light | flash]` in both `LayoutJob`/`CopyJob` (`PyreSmoke.Jobs.cs:683-759`) and `BuildManaged` (`PyreSmoke.cs:1105-1138`), uploaded atomically via preallocated `_subMeshes` and `_mesh.SetSubMeshes(_subMeshes, Quiet)` (`PyreSmoke.cs:1022-1026`, 0 B GC, 0 warnings) and drawn via `Draw` (`PyreSmoke.cs:1491-1498`).

2. **3D integer-hash value noise ALU bottleneck (~72% of GPU cost)**
   - *Cause:* `ValNoise` and `ValNoise2` executed 8 corners × 5 integer ops (`Hash(int3)`) per lookup, ~32 hashes per ribbon pixel on quarter-rate integer multipliers.
   - *Fix:* Baked a lazy-static procedural 3D noise texture `_PyreNoiseTex` (`128×16×128` `R8G8_UNorm`, 512 KB, repeat wrap, bilinear filter) once on CPU from the exact `NoiseHash` math (`PyreSmoke.cs:882-948`), and replaced `ValNoise`/`ValNoise2` with hardware-trilinear C2 quintic lookups (`FfxuPyreSmoke.shader:85-102`). Gated `ValNoise2` warp to `fe >= 0.025` (`FfxuPyreSmoke.shader:179-180`), `ValFbm2` octave 1 to `vis > 0.015` (`FfxuPyreSmoke.shader:108`), and the caustic sheet to `smShare * fe > 0.004` / `sheet * fe > 0.004` (`FfxuPyreSmoke.shader:216-237`).

3. **4-strand braided loop & `Pal()` trig ALU (~21% of GPU cost)**
   - *Cause:* `Pal(t)` ran 4 `sin()`s + 6 `lerp`s + `smoothstep` per strand and per layer; `pow()` ran per fragment; faint outer tails ran all 4 strands even where contributing < 5/255.
   - *Fix:* Baked a lazy-static 1D linear palette LUT `_PyrePalTex` (`4096×1` `RGBA32`, `PyreSmoke.cs:949-967`; only a ~1 KB slice is active per frame, 100% L1-resident) sampled by `Pal(t)` (`FfxuPyreSmoke.shader:35-39`). Hoisted `pow(1 - share, 0.95)` and `spread = 0.6 * pow(share, 0.6)` into `VertSmoke` (`FfxuPyreSmoke.shader:69-82`). Added outer strand-band `[branch]` (`FfxuPyreSmoke.shader:194`), faint-tail 2-strand LOD (`lowDetail = fe < 0.035`, `FfxuPyreSmoke.shader:193-210`, keeping all 4 strands on every bright/turning foreground ribbon), `sin(ang)` inside the hit branch (`FfxuPyreSmoke.shader:137`), `exp2` + `sw*sw*sw` instead of `pow`, and gated `HashMote` to the spread band (`FfxuPyreSmoke.shader:242`).

4. **Dead ribbon overdraw & oversized Light quads**
   - *Cause:* Ribbon quads rasterized out to `|across| = 1.0` where `edges = smoothstep(1.0, 0.25, |across|)^2` falls to zero, and faded tails stayed wide; large Light quads rasterized out to `extent = 38.4 px` though all light/halo/ring terms vanish past ~29 px.
   - *Fix:* Added zero-`pow` analytical `PyreSmokeMath.RibbonTrimScale(share, light)` (`PyreSmoke.Jobs.cs:784-797`, cap `0.74`, fade cutoff `0.012`) applied identically in `Ribbon` (`PyreSmoke.Jobs.cs:648-678`) and `EmitRibbon` (`PyreSmoke.cs:1404-1443`) while passing full `half` in `b.w` so `across = a.x / b.w` stays exact; capped Light quad geometry at `29f / b.w` while scaling corner `xy` identically in both `Quad` helpers (`PyreSmoke.Jobs.cs:416-425`, `PyreSmoke.cs:1105-1129`).

5. **Unit tests & docs**
   - Added `SubMeshesPartitionSmokeLightAndFlashCleanlyForBothJobsAndManaged` (`PyreSmokeTests.cs:1308-1351`) and `RibbonTrimScaleTrimsDeadOuterEdgesAndZeroesFadedTails` (`PyreSmokeTests.cs:1354-1368`).
   - Updated `unity/FFXUnity/Assets/FFXU/Runtime/Effects/README.md:83-90`.

---

## Performance Results (x-left `--exclusive`, AMD Radeon RX 5700 XT RADV NAVI10, 1861×1024 Vulkan)

| Benchmark | Metric | Before (`add552ad`) | After (`6a2df0df`) | Delta / Gate |
|---|---|---:|---:|---|
| **64-fly death (10 seg, jobs)** | **GPU delta (median)** | **1.628 ms** | **0.256 ms** | **-84.3% (6.4× faster; ≤ 0.5 ms PASS)** |
| | GPU with / without (mean / p95) | 5.354/5.636 vs 3.703/4.483 ms | 4.244/5.180 vs 3.932/4.655 ms | paired median 0.203 ms (0.180–0.428) |
| | Main work with / without (mean / p95) | 2.616/3.054 vs 2.638/3.088 ms | 2.734/3.231 vs 2.761/3.214 ms | -0.027 ms |
| | Render thread with / without (mean / p95) | 0.831/1.026 vs 0.893/1.235 ms | 0.873/1.048 vs 0.935/1.262 ms | -0.062 ms |
| | GC with / without | 212.3 vs 211.8 B/frame | 208.5 vs 216.9 B/frame | 0 B/frame delta |
| **64-fly death (20 seg + `--fx-pause-check`)** | **GPU delta (median)** | — | **0.447 ms** | **≤ 0.5 ms PASS** (`pause check OK`) |
| | GPU with / without (mean / p95) | — | 4.473/5.282 vs 4.124/4.797 ms | paired median 0.344 ms |
| | Main work / Render / GC | — | 2.693/3.132 · 0.924/1.225 ms · 205.7 vs 215.6 B | 0 B/frame delta |
| **64-fly death (`--pyre-smoke-managed`)** | **GPU delta (median)** | — | **0.368 ms** | **-77.4% (4.4× faster; median ≤ 0.5 ms)** |
| | GPU with / without (mean / p95) | — | 4.246/5.057 vs 3.776/4.520 ms | means' diff 0.471 ms; 217.6 vs 210.2 B/f |
| **Lord Ochu kill (`--battle=10,0,0`)** | GPU before / 4s after (mean / p95) | 4.15/4.35 → 3.31/4.42 ms | **4.14/4.36 → 3.29/4.37 ms** | **-0.85 ms over fight; 155 fps (PASS)** |
| | Main / Render / >10 ms frames | 3.71/4.93 · 1.03/1.34 ms · 9 frames | **3.69/4.76 · 0.96/1.30 ms · 7 frames** | — |
| **Sinspawn Geneaux (`--battle=11,0,0`, 3 bursts)** | GPU before / 4s after (mean / p95) | — | **4.33/6.14 → 3.19/5.85 ms** | **-1.13 ms over fight; 154 fps (PASS)** |
| | Main / Render / >10 ms frames | — | **3.42/5.18 · 1.06/1.67 ms · 6 frames** | 3 simultaneous bursts |
| **`zkrn03` (`--devsave=96 --fp-cost=12`)** | **GPU delta (Rem − Classic)** | **+0.316 ms** | **+0.077 ms** | **-75.6% (4.1× lower; PASS)** |
| | Remastered GPU (mean / p95) | 2.122 / 2.575 ms | **1.888 / 1.954 ms** | p95 **-0.621 ms** |
| | Main work delta (`probe/smoke.build`) | +0.407 ms (0.242 / 0.299 ms) | **+0.400 ms (0.251 / 0.322 ms)** | no regression |
| | Render delta / GC (Rem vs Cla) | +0.088 ms · 168.6 vs 167.2 B/f | **+0.099 ms · 168.6 vs 167.1 B/f** | 0 B/frame GC delta |
| **64-fly death (`--api glcore`)** | OpenGL Core sanity (6 seg) | — | **main 2.647/2.921 · render 1.302/1.646 ms** | **0 errors** (193.7 vs 193.6 B/f; Mesa GLCore reports no GPU timer) |

### Quiet-Box Proof (`GPU during the run:` lines)

- Baseline `death64`: `GPU during the run: others 0.9% on average, 1.5% at most (12:51:48 gnome-shell:1.5), over 19 samples; GPU busy 24% on average; shader clock 800-1470 MHz, memory clock 100-875 MHz; box CPU busy 10% on average, 31% at most`
- Baseline `ochu`: `GPU during the run: others 0.5% on average, 1.2% at most (12:52:10 gnome-shell:1.2), over 35 samples; GPU busy 56% on average; shader clock 800-1055 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 32% at most`
- Baseline `zkrn03`: `GPU during the run: others 0.5% on average, 1.2% at most (12:53:39 gnome-shell:1.2), over 24 samples; GPU busy 51% on average; shader clock 800-1325 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 29% at most`
- Final `death64-10`: `GPU during the run: others 0.9% on average, 1.4% at most (13:54:46 gnome-shell:1.4), over 18 samples; GPU busy 22% on average; shader clock 800-1875 MHz, memory clock 100-875 MHz; box CPU busy 9% on average, 24% at most`
- Final `death64-20`: `GPU during the run: others 1.1% on average, 1.9% at most (13:58:57 gnome-shell:1.9), over 31 samples; GPU busy 23% on average; shader clock 800-1319 MHz, memory clock 100-875 MHz; box CPU busy 8% on average, 23% at most`
- Final `death64-managed`: `GPU during the run: others 1.0% on average, 1.7% at most (14:03:07 gnome-shell:1.7), over 18 samples; GPU busy 21% on average; shader clock 800-1020 MHz, memory clock 100-875 MHz; box CPU busy 8% on average, 23% at most`
- Final `ochu`: `GPU during the run: others 0.5% on average, 1.1% at most (14:06:46 gnome-shell:1.1), over 34 samples; GPU busy 57% on average; shader clock 800-1015 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 30% at most`
- Final `geneaux`: `GPU during the run: others 1.0% on average, 24.2% at most (14:15:07 FFXUnity.x86_64:23.4,gnome-shell:0.8), over 43 samples; GPU busy 62% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 30% at most` (note: single-sample 23.4% overlap at teardown `14:15:07`; 1.0% avg)
- Final `zkrn03`: `GPU during the run: others 0.5% on average, 1.2% at most (14:18:48 gnome-shell:1.2), over 24 samples; GPU busy 48% on average; shader clock 800-1015 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 32% at most`
- Final `death64-glcore`: `GPU during the run: others 2.5% on average, 3.2% at most (14:23:36 Xwayland:1.8,gnome-shell:1.4), over 13 samples; GPU busy 21% on average; shader clock 800-1525 MHz, memory clock 100-875 MHz; box CPU busy 9% on average, 24% at most`

---

## Visual Fidelity (3440×1440, ×1 / ×2 / ×4 / Paused, Jobs vs Managed)

All pictures captured on `x-boss` headless Vulkan at 3440×1440 (`6a2df0df`):

- **Deterministic `FxSandbox` 64-fly burst & hero close-up (3440×1440):**
  - `.scratch/pyre-gpu/pics/final/sandbox-64-150.png` (64 flies, radius 30, depth 60, frame 150)
  - `.scratch/pyre-gpu/pics/final/sandbox-hero-120.png` (12 flies close-up, radius 9, depth 35, frame 120)
  - Exact same-frame diff vs full 4-strand Round 2 (`diff-r2-vs-6a2-sandbox64-crop.png`): **full 3440×1440 mean |RGB| = `0.1088 / 255`**, 500×250 bright-knot crop **mean |RGB| = `0.2651 / 255` (p99 `6.0 / 255`)**.
  - Analytical shader model vs unmodified `ffxu-dev` (`ValNoise` integer hash + full 4-strand + untrimmed ribbon): **mean |RGB| = `0.1833 / 255`** at 3440×1440 (`wpp = 0.02`), **`0.1999 / 255`** at 1861×1024 (`wpp = 0.06`).
- **Real-game 3440×1440 Burst jobs vs `--pyre-smoke-managed` A/B (held paused, nearest-fly 320×320 crop):**
  - `zkrn03` ×1 (`s96-zkrn03-x1-{managed,jobs}.png`, crop `diff-6a2-zkrn03-x1-ab-crop.png`): 7842 verts, max attr diff `2.325e-6`, max move `0.000553 px`, **nearest-fly crop mean |RGB| = `0.0000 / 255` (max `0`)**.
  - `zkrn03` ×2 (`s96-zkrn03-x2-{managed,jobs}.png`, crop `diff-6a2-zkrn03-x2-ab-crop.png`): 7570 verts, max attr diff `4.262e-6`, max move `0.000117 px`, **nearest-fly crop mean |RGB| = `0.0000 / 255` (max `0`)**.
  - `zkrn03` ×4 (`s96-zkrn03-x4-{managed,jobs}.png`, crop `diff-6a2-zkrn03-x4-ab-crop.png`): 7856 verts, max attr diff `1.737e-4`, max move `0.000472 px`, **nearest-fly crop mean |RGB| = `0.0000 / 255` (max `0`)**.
  - Battle death (`fx-pyreflies-death-ab-{managed,jobs}.png`, crop `diff-6a2-death-ab-crop.png`): 14 verts, max attr diff `2.57e-7`, max move `0.000147 px`, **nearest-fly crop mean |RGB| = `0.0000 / 255` (max `0`)**.
  - Opening campfire (`opening-campfire.png`): `ffx selftest intro-fire: PASS` (`samples=150 cards=5..8 flies=6..8 maxDiff=2 distMed=0.178u nan=0`).
  - Lord Ochu mid-death (`fx-pyreflies-ochu-mid-00..03.png`): `ffx selftest fx-pyreflies: PASS` (64 flies, 2300 verts, 47 simultaneous lights, 1758 classic draws skipped).
  - Baseline `ffxu-dev` reference pictures kept in `.scratch/pyre-gpu/pics/base/` (`fx-pyreflies-cost64-cost.png`, `fx-pyreflies-death-ab-*.png`, `fx-pyreflies-ochu-ab-*.png`, `opening-ab-*.png`, `s96-zkrn03-*.png`).
- **Paused / resize / ×2 / F7 toggle check (`--fx-pause-check`):** `pause check OK` (0 drift, 0 redundant builds while held, clean F7 classic/remaster round-trip).

---

## Checks

- `tools/unity.sh check`: **`FFXU compile ok`** (0 warnings/errors).
- `tools/unity.sh test EditMode "Pyre|PyreSmoke|IntroPyreflies|FieldPyrefly|Effect"`: **146 total, 142 passed, 0 failed, 4 skipped** (includes zero-GC tests and both new B210 tests).
- `tools/unity.sh build linux64 --full`: **Succeeded (0 errors)**; `FFXU/Remaster/PyreSmoke` compiled cleanly with `total internal programs: 3, unique: 3` on both `glcore` and `vulkan`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`7: mean=9.223, 21.1 s`; `15: mean=6.889, 25.2 s`; `27: mean=6.681, 21.8 s`; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: `6.889 / 9.223`).
- `python3 -I tools/check-privacy.py`: **`privacy: clean`**.
- **Lua / gameplay:** None touched (pure rendering/shader/mesh optimization in `PyreSmoke`).

---

## Leftovers in `.scratch/pyre-gpu/`

- `.scratch/pyre-gpu/PROMPT.md` — lane prompt.
- `.scratch/pyre-gpu/REPORT.md` — this report.
- `.scratch/pyre-gpu/pics/base/` — baseline `ffxu-dev` 3440×1440 reference captures.
- `.scratch/pyre-gpu/pics/final/` — `6a2df0df` 3440×1440 captures and nearest-fly crop sheets cited above.
- `.scratch/pyre-gpu/logs/` — baseline, 12-stage profiling, and final x-left/x-boss logs cited above.

---

## Owner Check

1. Load a big boss fight (e.g. Kilika Woods Lord Ochu or Sinspawn Geneaux) or Zanarkand Ruins (`zkrn03`) in Remastered mode with Smoke pyreflies enabled.
2. Verify the pyreflies' braided rainbow light strands, swirling caustic smoke ribbons, twinkling motes, white-core halos, and smooth fading tails look identical to before at ×1, ×2, ×4, and while paused (including resizing the window and toggling F7 Classic/Remastered).
3. Verify smooth 60+ fps frame pacing with no GPU stutter during 64-fly boss deaths (including `--pyre-smoke-managed`).
