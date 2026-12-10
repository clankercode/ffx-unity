ready d3d9078b

# B208 (`cloth-drape`) Report

## Causes and fixes

### 1. Drape mismatch across parts and characters (class-wide)
Inspecting the exported party GLBs (`c001`–`c008`, `c101`–`c108`), the game's PS2 `.chr` strand tables, and `upstream/ffx-rust/crates/ffx-sg/src/cloth.rs` revealed three general causes:

- **UV/normal seam splits falsely auto-pinned in mid-air**: High-detail cloth submeshes split single pieces along UV/normal seams (`0.000`–`0.065` bind units) into 2–126 disconnected topological components where only the root carries `COLOR_0.r <= 0.3` pins. `PinUnanchoredPieces` auto-pinned every unpinned sub-component at its bind pose (for example Lulu's 4 long braids `c106 m0p6..9` had 18/20 components frozen in mid-air, causing `kino07` ×1 p95 10.35; Auron's strap/sleeve and Yuna's tassels also split).
  - **Fix**: Added `ClothFallback.StitchSeams` (`unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallback.cs:300,330`), which welds split components within `0.02` bind units and iteratively bridges remaining unpinned components within `0.15` bind units into the pinned graph before `PinUnanchoredPieces`. Across all 147 party cloth parts (`c001`–`c008`, `c101`–`c108`), auto-pinned parts dropped from **40 → 9** (7 of the 9 are genuinely pin-free in the source GLB, and 2 are physically separated ribbons > 0.7 bind units away).
- **Exact-length triangle edges locking vertical/folding cloth**: `ClothFallback.Edges` enforced 100% stiffness on both stretch and compression. In the game's `.chr` strands (e.g. Yuna's sleeves `c002 m0 s0/1`: 66 `Max` rods, 0 `Min`, 0 `Fix`), sleeves resist extension only. When Yuna's arm hangs vertically (`bvyt09`), full compression resistance locked her sleeve into a rigid fin sticking out behind her elbow.
  - **Fix**: Added per-part `CompressStiffness` derived from `(minRods + fixRods) / totalRods` (`0` for Max-only strands) in both managed `ClothFallback.Edges` and Burst `ClothFallbackJob.StepJob.Edges` (`ClothFallback.cs:175,1233`, `ClothFallbackJob.cs:402-417`).
- **One hardcoded tuning instead of per-part `.chr` strand parameters**: The game's strands vary widely in damping (`0.05`–`0.80` per 30 Hz tick), gravity (`0`–`1000`), bone anchors (`0`–`17`), and fixed-point ratio (`0`–`78%`). Skirts/coats/robes with dense bone anchors or high fixed ratios (e.g. Yuna's skirt `c002 m2 s11`, `anchors=17`; Auron's coat `c003 m4 s0`, `anchors=12`; `c008`, `fixed=68–78%`) stay close to the skinned legs/body, while free sleeves/braids hang freely.
  - **Fix**:
    - Added `.chr` cloth-strand reader (`ver >= 0x1314`, bounds- and range-checked) in `native/ffx-import/src/chars.rs:198,465`, exposed via `Classic::character_cloth_params` (`native/ffx-unity-core/src/classic.rs:761`), exported as `ffxu_classic_cloth_params` (`native/ffx-unity-core/src/abi/classic.rs:288`, `native/include/ffx_unity_classic.h:117`), and bound in `unity/FFXUnity/Assets/FFXU/Interop/NativeMethods.cs:276`, `FfxGame.cs:531`, and `FfxGame.Content.cs:225`.
    - Added `ClothFallback.ClothParams.FromStrand` and `ResolveParams` (`ClothFallback.cs:148-191,763-824`), mapping each surface's `(model, piece % 100)` to `FollowDamping` (`-30 * ln(damp)`), `TerminalGravity` (scaled by `gravity / (1 - damp)` and capped at 24 bind units/s to prevent PBD gravity sag), `CompressStiffness`, and `SkinRetention` (soft pull toward skinned pose applied before the PBD constraint loop). Wired both normal and transferred/unmatched high-detail surfaces in `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs:483,949-952`.

### 2. `kino07` ×4 accuracy samples (0 samples before)
- **Cause**: `HdSleevesSelfTest` ran `Pictures` (which walked `LeftArrow` for 1.7 s) before `Accuracy`, and `Accuracy` also walked `LeftArrow` first from spawn, walking Tidus directly into `kino07`'s scene event (`kino070002.mgrp` / `new scenario flag: 926`), removing the field party before ×4 ran.
- **Fix**: Reordered `HdSleevesSelfTest.Run` so `Accuracy` (×1, ×2, ×4) and `Switches` run before `Pictures`, and changed both walks to step `RightArrow` first then `LeftArrow` back (`0.5 / speed` s each way in `Accuracy`, keeping the party clear of `kino07`'s trigger) (`unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/HdSleevesSelfTest.cs:199-246,347`).

### 3. Off-main-thread Burst settle on cuts, warps, room changes, and re-entries
- **Cause**: `ClothFallback.AfterJob` ran `Start()` (36 managed settle steps × 2 substeps × 10 edge iterations + `Measure()`) synchronously on the main thread for every starting/re-entering surface, causing ~250–330 ms main-thread frame spikes on cuts and camera re-entries.
- **Fix**: Moved `Start` settle (`SettleStart`, both 4-step from fresh same-room game cloth and 36-step from skin with 1 substep × 6 iters + 4-iter collision/edge/tether polish) into the parallel `[BurstCompile]` `ClothFallbackJob.StepJob` (`unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallbackJob.cs:68,124,287,310-338`), passing `BatchFresh`, `update`, `room`, and a persistent `NativeArray<float4> _gameCur` (disposed in `Dispose()`). `ClothFallback.AfterJob` (`ClothFallback.cs:1108`) now only copies flags/metrics with zero managed settling. Added `MeasureFallback`-gated cut/re-entry timing in `ClothView.cs:320,661,786` and logged it in `HdSleevesSelfTest.cs:386,416`.

## Evidence paths (`.scratch/cloth-drape/`)
- Baseline logs: `base-kino07.log`, `base-bvyt09.log`, `base-editmode.log`
- After logs: `after-kino07.log`, `after-bvyt09.log`, `after-cost.log`, `final-cost.log`, `final-sweep.log`, `post4-editmode.log`
- Native checks: `native-clippy.log`, `ffx-import-test.log`, `native-test.log`
- Visual stills (before/game/after): `pics-bvyt09/` (Yuna `c002-c102` left/right), `pics-kino07/` (Yuna `c002-c102` and Lulu `c006-c106` left/right)

## Checks

### Compile, unit, EditMode, and native tests
- `tools/unity.sh check`: **PASS** (`0 errors`, 15 projects).
- `FFXU_HD_CENSUS_DIR=... tools/unity.sh test EditMode "Cloth|ClothFallback|ClothView|ModelDetail"` (`post4-editmode.log`): **66/66 PASS**, 0 failed, 0 skipped, **0 NativeCollection leaks**.
  - Party census: 147 parts, 58 transfers, 147 C# cloth, **9 auto-pinned** (was **40**).
  - `BurstStartSettleMatchesManagedStartAndRunsFast`: from-skin max diff `1.07e-6`, from-game max diff `7.25e-7`, 40-surface 36-step Burst settle `9.294 ms/cut` (editor, 2 workers), **0 B GC**.
  - `FortySurfacesStepCheaply`: `0.433 ms/frame` (editor), **0 B GC** over 20 frames.
- `tools/native.sh clippy` (`native-clippy.log`): **PASS** (0 warnings).
- `cargo test --release -p ffx-import chars::tests::` (`ffx-import-test.log`): **6/6 PASS** (synthetic + real archive party `.chr` test).
- `tools/native.sh test` (`native-test.log`): **PASS** (487 unit tests + integration tests, 0 failed, 0 skipped).

### Live self-tests (`--selftest-hd-sleeves`, headless Vulkan on `x-left`)

#### Accuracy against the game's cloth (bind units; lower is closer to game cloth)
| Room & speed | Before (C# vs bind; samples) | After (C# vs bind; samples) | Gate |
| --- | --- | --- | --- |
| `kino07` ×1 | mean 1.62 vs 2.63, p95 10.35 vs 10.68 (269,540) **FAIL** | mean **0.69** vs 3.55, p95 **2.06** vs 10.87 (242,055) | **PASS** |
| `kino07` ×2 | mean 1.03 vs 0.91, p95 4.17 vs 4.91 (58,799) **FAIL** | mean **0.72** vs 3.51, p95 **1.95** vs 10.88 (186,472) | **PASS** |
| `kino07` ×4 | 0 samples **FAIL** | mean **0.71** vs 3.56, p95 **2.06** vs 10.87 (159,577) | **PASS** |
| `bvyt09` ×1 | mean 1.98 vs 1.49, p95 4.66 vs 4.78 (87,453) **FAIL** | mean **1.06** vs 4.82, p95 **2.18** vs 13.00 (177,014) | **PASS** |
| `bvyt09` ×2 | mean 1.65 vs 1.44, p95 4.25 vs 4.97 (60,516) **FAIL** | mean **1.16** vs 4.82, p95 **2.04** vs 13.00 (138,705) | **PASS** |
| `bvyt09` ×4 | mean 1.28 vs 1.46, p95 3.62 vs 5.30 (46,863) PASS | mean **1.14** vs 4.83, p95 **2.04** vs 13.00 (116,248) | **PASS** |

Per-model ×1 highlight:
- `kino07` `c002` (Yuna): `1.04 → 0.62` (vs bind `1.46`); `c006` (Lulu): `3.15 → 0.94` (vs bind `6.13`); `c008`: `0.36 → 0.26` (vs bind `0.27`).
- `bvyt09` `c002` (Yuna): `1.98 → 0.92` (vs bind `1.41`; sleeves `2.66/2.76 → ~0.8`, skirt `1.36/2.02 → ~0.4`); `c006` (Lulu): `1.12` (vs bind `6.30`).

#### Third & Free camera orbits (driven, bind-pose, stretch, slip) and main-thread settle spike
| Room & camera | Driven / Bind-pose | Peak stretch (re-entry) / >1.3× / Slip | Settle main-thread ms — Before | Settle main-thread ms — After |
| --- | --- | --- | --- | --- |
| `kino07` Third | 1016/1016, 0 bind | 1.44 (1.44) / 0.01% / 27 u/s | reentry **289.552 mean / 331.283 max** (12 f) | cut **8.649 / 12.472 max** (10 f), reentry **7.048 / 11.903 max** (2 f) |
| `kino07` Free | 436/436, 0 bind | 1.42 (1.42) / 0.10% / 10 u/s | reentry **246.539 mean / 320.553 max** (14 f) | cut **10.963 / 11.638 max** (10 f), reentry **4.312 / 9.298 max** (4 f) |
| `bvyt09` Third | 210/210, 0 bind | 1.39 (1.39) / 0.00% / 12 u/s | cut **287.010** (1 f), reentry **264.673 / 299.318 max** (11 f) | cut **9.753 / 11.992 max** (10 f), reentry **5.854 / 5.854 max** (1 f) |
| `bvyt09` Free | 148/148, 0 bind | 1.39 (1.39) / 0.04% / 10 u/s | reentry **219.240 mean / 288.439 max** (14 f) | cut **9.996 / 11.681 max** (10 f), reentry **5.170 / 10.198 max** (4 f) |

*(Baseline classified forced-cut frames under `reentry` when culled surfaces re-entered on the cut frame; fixed in `ClothView.cs:789` so cut frames always report under `cut`. Overall main-thread settle spikes dropped **25–55×**, from ~220–331 ms to **4.3–12.5 ms max**.)*
- Both `kino07` and `bvyt09` self-tests exited **0 (PASS)** with **0 exceptions** (`log-scan: ok`), including Switches (33 / 29 surfaces, 0 skinned after) and Pictures.

### Cost on `x-left` `--exclusive` (`kino07` Third camera, 1861×1024 Vulkan, ABAB 15 s × 4)
- `GPU during the run: others 0.6% on average, 1.5% at most (12:43:33 gnome-shell:1.5), over 34 samples; GPU busy 55% on average; shader clock 800-1670 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 35% at most`

| Pass (13 C# surfaces, 642 free slots when on) | Main work mean (p95) | Render thread mean (p95) | GPU mean (p95) | Cloth tick mean (p95) | Effects+cloth GC |
| --- | --- | --- | --- | --- | --- |
| off-1 (2825 f) | 3.943 ms (6.265) | 1.024 ms (1.335) | 3.583 ms (4.183) | 0.099 ms (0.641) | 0 B/f (p95 0) |
| on-1 (2609 f) | 4.326 ms (6.544) | 1.055 ms (1.349) | 3.892 ms (4.206) | 0.463 ms (1.024) | 0 B/f (p95 0) |
| off-2 (2815 f) | 3.964 ms (6.284) | 1.013 ms (1.352) | 3.600 ms (4.187) | 0.101 ms (0.654) | 0 B/f (p95 0) |
| on-2 (2592 f) | 4.375 ms (6.629) | 1.054 ms (1.370) | 3.915 ms (4.207) | 0.469 ms (1.043) | 0 B/f (p95 0) |
| **Delta (on − off avg)** | **+0.397 ms (+0.312)** | **+0.036 ms (+0.016)** | **+0.312 ms (+0.022)** | **+0.366 ms (+0.386)** | **0 B/f** |

### Sweep (`tools/xleft.sh sweep 7 15 27`)
- **3/3 PASS** (`final-sweep.log`): `7` mean 9.132 (21.6 s), `15` mean 6.889 (25.0 s), `27` mean 6.681 (22.6 s); 3/3 exact map/update matches, 3/3 within 12/255.

## Why C# (and Burst) rather than Lua
Cloth simulation runs inside a hot per-frame Burst job over hundreds of vertices/edges with unmanaged `NativeArray` buffers and 0 B GC; per-part `.chr` strand parameters come directly from the installed game's binary data via Rust FFI rather than owner-authored scripts. Keeping it in C# + Burst is required for IL2CPP/frame-time budgets.

## Independent review & leftovers
- An independent review (`65dc98c8`) checked `a3f2ec24..6c80c8c2` against the brief and `RULES.md`: **0 CRITICAL, 0 HIGH**; minor header (`native/include/ffx_unity_classic.h`) and module README (`unity/FFXUnity/Assets/FFXU/Runtime/Effects/README.md`) omissions were fixed in `d3d9078b`.
- Out of scope per brief: chocobo/Shoopuf/airship rides and Wakka's hair.
- Minor non-blocking notes from review: `ClothFallback.AfterJob` still carries unused legacy optional parameters (`update`, `fresh`, `room`) for call-site compatibility, and `chars.rs` uses `saturating_add` on 64-bit offsets that could be tightened to `checked_add` if ever compiled on 32-bit targets.

## Owner check
- Load Bevelle (`bvyt09`, devsave 73) and Mushroom Rock Road (`kino07`, devsave 44) with Remastered graphics and High-detail field models on, and switch between Game, Third, and Free cameras.
- Look at Yuna's sleeves and skirt (standing and walking) and Lulu's braids/dress in Third and Free cameras: Yuna's sleeves should hang naturally straight down beside her arms instead of sticking out behind her elbows, Lulu's braids should drape smoothly without floating segments, and camera switches / cuts should stay smooth with no ~300 ms hitch.
