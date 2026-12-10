ready a4ed40f4

# B206 load-stalls: report

Class-wide native fixes for the game's own main-thread stalls during boot, room loads, and event setup.

## Census & Causes (Game vs FFXU)

Baseline census across 31 developer saves spanning the whole game (both native on x-boss via `load_stalls_census` and Unity headless on x-left via `--cutscene-probe`, plus x-left `--exclusive` on `bvyt09` / save 73 and `kino07` / save 44):

- **All major room-load and boot freezes were in the game's own Phyre/load path, not FFXU's C# views** (reproduced identically in native-only runs with zero Unity code):
  1. **Loading-screen poll sleep (`graphicRenderLoadingScreen_00642c00`, `0x00642c00`, game):** `MovieCdReadTaskLoop` (`0x0076e660`) calls `0x00642c00` on every `POLL_SEMA` miss while `LOADING_ACTIVE` is set. `PhyreScene_renderLoadingScreen` renders an unseen Phyre loading screen to `gfx::Null` and calls `SleepThreadInMillisecond(60..100)`, stalling ~200 ms per poll (~800 ms per room load even for short reads).
  2. **Unseen DDS pixel decompression & upload (`Phyre_PBinary_loadClusterTextures`, `0x00465ab0`, game + `gfx::Null`):** Step 3 allocates `2 * textures` bytes and decompresses 40–87 MB of `.dds.phyre` pixel payloads from the VBF (87.0 MB at boot, 60.8 MB in `bvyt09`, 34.7 MB in `kino07`), only for `gfx::Null` to discard them. (Steps 1–2 index/vertex blocks are kept because character cloth reads back vertex buffers.)
  3. **Byte-by-byte default-buffer merge (`Phyre_PClassDescriptor_applyDefaultBufferWithValidation`, `0x0043c160`, game port):** reads/writes three single bytes per arena byte across millions of cluster bytes (~100 ms on x-boss, ~250 ms on x-left per room load).
  4. **Unseen Phyre 2D menu mesh setup (`MenuManager_SetUpAllMenuInstance`, `0x0067e6c0`, game):** Update 1 allocates 2,800 `MenuDynamicGeometry` shaders/meshes for `PhyreScene_DrawNormalUI` (which draws to `gfx::Null`), stalling boot 163 ms on x-boss / 418–476 ms on x-left.
  5. **Per-block zlib heap allocations (`zlib_uncompress`, `0x00405e20`, game port):** allocates `input`, `out`, and `Box<InflateState>` on every 64 KB VBF block.
  6. **Cluster pointer fixup scans (`PParameterBuffer_VisitChildren` `0x004d6c00` + `Fixup_FindMember` `0x0057a280`, game):** visits every primitive parameter in `PFindNestedClassVisitor` (even though `vtable[1]() == 0`) and thrashes the 1-entry member cache across multi-member object arrays.
- **Event-time 100–110 ms steady-state runs (B194 report):** Not present in clean GPU `--exclusive` runs of `bvyt09` (0 hitches > 50 ms, max 31.2 ms) or `kino07` (only the 2 event-start actor loads `TkCh_Allocate2` + `CdReadSync`, steady-state p99 = 20.96 ms). The 50–110 ms steady-state runs appear only under headless software rendering (`tmc-kwin`) or B194's screenshot/orbit capture CPU contention.

## Fixes (all rooms, Rust native only)

Wired in `native/ffx-unity-core/src/lib.rs:46` and `native/ffx-unity-core/src/game.rs:990`; implemented in `native/ffx-unity-core/src/load_stalls.rs` (kill switch `FFXU_FAST_LOAD=0`; live bit-exact check `FFXU_FAST_LOAD_VERIFY=1`; opt-in trace `FFXU_LOAD_STALLS_TRACE=1`):

1. **`fast_render_loading_screen` (`load_stalls.rs:347-382`):** preserves `PhyreScene_doDeleteMeshInstances` (`0x0065a620`) on `g_PhyreScene` (`0x00ccb9d8`) when `app + 0x3a0/+0x3a1 != 0`, skips unseen `PhyreScene_renderLoadingScreen`, and yields 1 ms via `SleepThreadInMillisecond` (`0x006f2d20`) so host wait accounting and clean shutdown stay intact.
2. **`try_fast_apply_default` / `fast_apply_default_buffer` (`load_stalls.rs:392-503`):** once `compute_buffers` has run (`flags >> 31 != 0`), bulk-merges `(d & k) | (!k & v)` with wrap/overlap/mapped guards (`bvyt09`: 100.1 ms → 0.9 ms).
3. **`fast_load_cluster_textures` / `fast_reload_cluster_textures` / `fast_read_exact` / `fast_create_tex_default_usage` / `fast_create_tex_nodata` (`load_stalls.rs:571-730`):** keeps Steps 1–2 (index/vertex buffers for cloth) untouched; in Step 3 shrinks the unused `PhyreMalloc(2 * textures, 0x10)` scratch buffer to 16 bytes, seeks `PStreamReader` (`0x0057e160`) past each mip level without VBF decompression, and passes `data = 0` to `CreateDeviceTexture` (`0x0058fc20`, `0x005903a0`, `0x00590800`) while temporarily setting bit 8 (`0x100`) on `this + 0x14` for 2D/3D textures so 1-mip textures keep `Usage = DEFAULT` (no CPU shadow copy in `gfx.rs`). Texture headers, dimensions, resize, COM handles, SRVs, binds, and reload registry entries remain intact.
4. **`fast_menu_setup_all` (`load_stalls.rs:737-746`):** skips unseen Phyre 2D menu mesh creation (`+0x2ec30 = 0`, `+0x5b9c/+0x5b9d = 0`, handled by every `MenuManager` accessor/destructor; `dream.rs` and Iggy menus untouched).
5. **`fast_zlib_uncompress` (`load_stalls.rs:753-817`):** thread-local reusable `flate2::Decompress` (`miniz_oxide` + `simd-adler32`) and `Vec<u8>` buffers matching `ffx_core::zlib::uncompress` error codes.
6. **`fast_param_buf_visit_children` (`load_stalls.rs:829-968`):** for `PFindNestedClassVisitor` (`0x00b13bb8`), skips primitive parameter types (`ELEMENT_IS_PRIMITIVE`), calls `0x0047fa10` directly for `OBJECT_KINDS`, and stops on first match.
7. **`scoped_fixup_cache` / `is_cacheable_direct_member` / `fast_fixup_find_member` (`load_stalls.rs:974-1166`):** generation-scoped per-call `HashMap` cache during pointer/array fixup passes, caching only direct instance-independent leaf members (owned by `b`'s view chain before any out-of-range nested visitor, `sub == 0`, no `PSharray` bit `0x40`, `step == 0`).

**Why native Rust and not Lua:** all seven bottlenecks sit inside emulated x86/Phyre binary cluster loading, VBF decompression, and semaphore-poll loops on `Exec`/`Arena`; Lua has no access to guest memory or ported hooks and would add overhead.

## Before / After Results

### 1. `bvyt09` (devsave 73) & `kino07` (devsave 44) — x-left `--exclusive` (cold load, 120 fps cap, 20 s window)

- **GPU-others & box CPU:**
  - Before (`.scratch/load-stalls/before-excl-gpu-others.txt`): others `0.6%` avg, `1.1%` max (`gnome-shell:1.1`), 22 samples; GPU busy `38%` avg; shader `800-800` MHz, mem `100-875` MHz; box CPU busy `20%` avg, `26%` max.
  - After (`.scratch/load-stalls/after-excl-cold.log`): others `0.6%` avg, `1.2%` max (`gnome-shell:1.2`), 21 samples; GPU busy `38%` avg; shader `800-800` MHz, mem `100-875` MHz; box CPU busy `18%` avg, `28%` max.

| Metric | Before | After | Change |
| --- | ---: | ---: | ---: |
| Boot Update 1 (`MenuManager`) | 418.3 ms | < 50 ms (0 hitches) | **eliminated** |
| **`bvyt09` cold load (upd 32)** | **2,099.7 ms** | **1,187.7 ms** | **1.77× faster (−912 ms)** |
| `bvyt09` steady-state `upd_ms` (mean / p99 / max / >50 ms) | 10.01 / 26.03 / 28.38 ms / 0 | 10.30 / 27.06 / 31.20 ms / 0 | unchanged |
| `bvyt09` Unity work / render / GPU (mean / p95 ms) | 4.20/6.66 · 0.99/1.30 · 4.02/4.04 | 4.19/6.73 · 1.03/1.33 · 4.02/4.05 | unchanged (119.0 fps) |
| **`kino07` room load (upd 625/626)** | **1,715.2 ms** | **879.2 ms** | **1.95× faster (−836 ms)** |
| `kino07` event actor setup (`TkCh_Allocate2` + `CdReadSync`) | 359.2 + 182.9 ms | 228.3 + 151.4 ms | **1.43× faster** |
| **`kino07` window `upd_ms` (mean / p99 / max / >50 ms)** | **17.11 / 36.41 / 1,715.19 ms / 3** | **13.75 / 20.96 / 228.26 ms / 2** | **p99 1.74×, max 7.51×** |
| `kino07` Unity work / render / GPU (mean / p95 ms) | 4.72/7.29 (max 47.4) · 0.99/1.25 · 4.04/4.08 | 4.71/7.34 (max 17.9) · 0.98/1.22 · 4.05/4.09 | work max −62% (119.2 fps) |

### 2. 31-Room Census Before / After (Zero Regressions, Zero New Stalls)

- **Native 31-room census (x-boss, `load_stalls_census`, saves 1–109):**
  - Boot update max: **163.2 ms → 4.4 ms** (37.1×; >50 ms: `1 → 0`).
  - Median room-load max update: **876.6 ms → 254.2 ms (3.45×)**; mean: **845.6 ms → 284.5 ms (2.97×)**; worst: **1,197.8 ms → 560.3 ms (2.14×)**; peak room speedup **9.22×** (save 71: `661.5 → 71.8 ms`).
  - Updates >500 ms across 31 rooms: **`30 → 3`** (−90%); >200 ms: `32 → 19`. **31/31 rooms improved, 0 regressions.**
- **Unity headless 31-room census (x-left, `--cutscene-probe` batches A+B):**
  - Boot Update 1: **457.6 ms → gone**.
  - Median room worst update: **1,842.5 ms → 643.7 ms (2.86×)**; global worst: **3,000.5 ms → 1,431.5 ms (2.10×)**.
  - Stalls ≥2,000 ms: **`14 → 0`**; ≥1,500 ms: **`24 → 0`**; ≥1,000 ms: **`31 → 8`**; total hitch time: **69,386 ms → 33,256 ms (2.09×)**. All 31 rooms improved (in baseline batch A, save 11's 3,000.5 ms load spilled into save 15's probe bucket; after fix, save 11 loaded in 1,146.6 ms and save 15 in 654.7 ms).

## Checks & Independent Review

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh build linux` + `install-unity linux`: **PASS** (verified installed `.so` via `strings`).
- `tools/native.sh test`: **PASS** (`490 passed` unit tests incl. 5 `load_stalls::tests` + `14 passed` game-gated integration tests incl. `fast_paths_verify`, **0 failed, 0 skipped**).
- Live bit-exact verification (`FFXU_FAST_LOAD_VERIFY=1` across boot + saves `73,44,41,7,15,27`): **PASS** (`verify=23705/0` — 23,705 checks, **0 mismatches**, `.scratch/load-stalls/verify-6saves.log`).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`, after merging `ffxu-dev` at `cc052bcc`).
- `tools/unity.sh build linux64`: **PASS** (`0 errors`); EditMode tests: not run (no C# files changed).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-stalls tools/xleft.sh sweep 7 15 27`: **PASS** (3/3 self-checks PASS, 3 exact map/update matches, mean RGB `9.224 / 6.891 / 6.681`, median `6.891`, worst `9.224`).
- `python3 -I tools/check-privacy.py`: **clean**.
- **Independent review (`research` subagent against `upstream/ffx-rust`):** caught 2 critical, 5 important, and 6 minor items — all fixed and re-verified before landing:
  - Fixed `PHYRE_SCENE_GLOBAL` (`0x00ccb9b8` → `0x00ccb9d8`) and routed Fix 1's 1 ms yield through `SleepThreadInMillisecond` (`0x006f2d20`).
  - Hardened Fix 7 with `is_cacheable_direct_member` (rejecting nested sub-views, out-of-range views, and `PSharray` bit `0x40`) + per-scope monotonic generation key + `cursor`/`element` `is_mapped` guards.
  - Routed `CREATE_DEVICE_TEX3D` through the same `Usage = DEFAULT` toggle as 2D textures, made fast hook chaining atomic (`assert!`), shrunk `reloadClusterTextures` scratch `PhyreMalloc`, hoisted `buf_size`, fixed `stream.wrapping_add(8)` in trace hook, and corrected Fix 5's `flate2` backend comment.

## Follow-ups

- Remaining ~300–560 ms native (~850–1,190 ms on x-left) room loads on heavy rooms (`bvyt09`, `kino07`, `nagi00`, `mtgz00`) are genuine `.dae.phyre`/`.chr`/`.mgrp` VBF reads, vertex/index buffer uploads, and `Ch_Allocate2` character/cloth setup. Cutting those further requires hiding or prefetching `Sg_EventjumpCacheChrs` / `Ch_Allocate2` off the main thread or across load-hold frames.

## Evidence Left in `.scratch/load-stalls/`

- `before-excl-bvyt09-kino07.log`, `before-excl-gpu-others.txt`, `before-excl-csv/{bvyt09-x1,kino07-x1}.csv` (baseline x-left `--exclusive`).
- `after-excl-cold.log`, `after-excl-cold.full.log`, `after-excl-cold-csv/{bvyt09-x1,kino07-x1}.csv` (post-review x-left `--exclusive`).
- `native-census-before.log`, `native-census-after.log` (31-room native census before/after).
- `before-unity-census-a.log`, `before-unity-census-b.log`, `after-unity-census-a.full.log`, `after-unity-census-b.full.log` (31-room Unity headless census before/after).
- `verify-6saves.log`, `verify-73-44.log`, `after2-73-44.log`, `prof.save73.entries.tsv`, `prof-after1.save73.entries.tsv` (live verify and per-phase profiling).
- `after-sweep-7-15-27.log` (post-review exact sweep).
- Both box run folders cleaned (`tools/xleft.sh --host x-left clean --all` removed 2.5G; `--host x-boss clean --all` clean).

## Owner Check

**B206 load-stalls: faster boot and room loads.** Launch FFXU and load a few heavy rooms in sequence (for example Bevelle `bvyt09`, Mushroom Rock Road `kino07`, Besaid, Kilika, Calm Lands, Gagazet) and walk through several room transitions.
- Boot to the title screen should feel snappy with no half-second freeze on startup.
- Room transitions and cutscene starts should freeze roughly 2–3× less than before (no multi-second stalls).
- Character cloth, textures, lighting, menus, and cutscene timing should look and behave identically to before (if anything differs, launch with `FFXU_FAST_LOAD=0` to compare).
