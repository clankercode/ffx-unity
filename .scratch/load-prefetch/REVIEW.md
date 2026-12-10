review load-prefetch: land with follow-ups
0db62c35

# Review of B209 load-prefetch

Merged `ffxu-dev` (`4c3aaead`, 3 doc-brief commits) into `lane/load-prefetch` at `629cf38e`, reviewed `git diff ffxu-dev...HEAD`, and fixed three real issues in three commits (`1209b8d2`, `ecce95b8`, `0db62c35`).

## Findings and fixes

1. **Fixed (`1209b8d2`): `cloth_bind.rs` plain-port guard gaps, hardcoded upstream constants, and unchecked `frame_alloc` (`cloth_bind.rs:36-113`, `179-217`).**
   - `e.frame_alloc(SCRATCH_BYTES)` returns `0` if the guest stack cannot hold the frame (`exec.rs:3676`), which `run_fast` previously passed straight into `inside_triangle` (reading/writing near address `0`). `run_fast` now returns `Option<u32>` and both `hook` and `verify` fall back to `next.call`.
   - `SCRATCH_BYTES` (`0x148`), `TRI_TABLES`, and the 7 addresses were hardcoded instead of taken from `ffx_chara::cloth::bridge::*`, so an upstream `ffx-rust` bump increasing `INSIDE_TRIANGLE_SCRATCH` would silently under-allocate the stack frame. All constants now import directly from `ffx_chara::cloth::bridge`.
   - `register` previously checked `table.get(INSIDE_TRIANGLE).is_some()` (allowing an already-chained or wrapped target to be bypassed), never checked `Table::wrap` (`wrapped_port`/`wrapped`) or `MEMSET_THUNK` hooks, and only checked helpers at `register()` time—before `file_mods::setup_at_boot` (`game.rs:1000`) and `ffx_host::boot_opts` wrappers. `is_plain_port` / `helpers_plain` now verify unwrapped cdecl `Port::Routed` entries with matching symbol name and word count for `InsideTriangle` and all 5 helpers (plus `MEMSET_THUNK` absent from `table`), and `hook` re-checks `helpers_plain(e.table())` at runtime.
   - Verified all 5 direct helpers (`Sg_VecSub`, `Sg_VecCross`, `Sg_VecDot`, `FFXVu0ApplyMatrix`, `passThisTriangle`) and `memset` against `upstream/ffx-rust` (`ffx-sg`, `ffx-ps2`, `ffx-system`, `ffx-host`): pure `ffx_bridge::x87::Reg` / integer ports with no globals, host float-mode dependence, or executor-only side effects.
   - Added unit tests `guard_accepts_real_table_and_rejects_chained_wrapped_or_exec_ports` and `inside_triangle_direct_handles_bounds_nan_origin_plane_and_degenerate_triangles` (Cramer's rule, `|det| <= 1e-5` origin-plane fallback, zero-area collinear / NaN inputs, `out.dist == 0`, `found == -1` `dbgPrintf` fallback, `count <= 0` and `count > TRI_MAX` clamping).

2. **Fixed (`ecce95b8`): `report_at_quit()` once-per-process latch, timeout stop, and Fix 1 poll guard (`load_stalls.rs:304-325`, `433-448`, `472-553`, `933`; `game.rs:439`).**
   - `report_at_quit()` held a function-local `static DONE` never reset across sessions, so a second session in the same process (e.g. Unity Editor play mode) never printed `verify=N/M`; `Game::stop` also omitted `report_at_quit()` on timeout. Moved to `QUIT_REPORTED` reset alongside session counters in `load_stalls::register`, and called `report_at_quit()` on `Game::stop` timeout (still prints at most once per session).
   - Wrapped Fix 1 verify's thread-local `IN_POLL_STEP` / `POLL_STEP_CALLS` in `PollStepGuard` (Drop guard saving/restoring prior state) so nested or unwinding calls cannot corrupt state; confirmed per-thread counting excludes audio/loader threads.
   - Fixed the cube-map doc comment offset (`desc + 0x1c`, not `0x18`, is `Usage = DEFAULT`; confirmed in `ffx-pload/src/p1_d3d.rs:577` and `ffx-host/src/gfx.rs:1138` that cube maps keep no CPU shadow copy).
   - Added unit tests `quit_summary_prints_once_per_session_and_resets` and `poll_step_guard_counts_only_polling_thread_and_restores_on_nested_or_drop`.

3. **Fixed (`0db62c35`): `verify_zlib` allocation guard and inflate edge-case coverage (`load_stalls.rs:1066-1078`, `1896-1967`).**
   - `verify_zlib` previously allocated `vec![0u8; n]` from `*dst_len_addr` before checking `game_code == Z_OK && n == bytes.len()`. Now checks both before allocating/reading `dst`.
   - Audited `zlib_rs::decompress_slice` (`zlib-rs 0.6.9`) and `fast_zlib_uncompress`: returns `Ok` only on `StreamEnd` with valid Adler-32; never writes past `output.len()` (`cap_usize`, verified mapped via `arena.is_mapped`); error cases fall back to `flate2` preserving `Z_BUF_ERROR`/`Z_DATA_ERROR` without mutating `dst` or `*dst_len_addr`; source slice is read only before `arena.write_bytes(dst, ...)`.
   - Added unit test `zlib_rs_inflate_edge_cases_match_flate2_and_stay_in_bounds` covering exact-fit, 1-byte-short, 0-byte buffers, empty input, truncated header/body/Adler-32, bad Adler-32, trailing bytes, `FDICT`, invalid headers, and post-cap sentinel bytes.

4. **Verified safe (no fix needed):**
   - **`UpdateMenu` latch (`load_stalls.rs:967-1010`):** Matches `ffx-glue-other/src/menu.rs:475-488` exactly—latches only when `this+0x5b9c == 0`, `scene+0xfa9c == 0`, `scene+0xfa9d == 0`, and `this+0x2ec30 == 0`; any pending swap or menu rebuild runs `next.call`. Esc and Triangle menus verified live below.
   - **Dependencies & licences:** `cargo metadata --locked` confirms `ffx-chara`, `ffx-sg`, `ffx-ps2` (`0.1.0`, `MIT OR Apache-2.0`) and `zlib-rs` (`0.6.9`, `Zlib`, no runtime deps); workspace pins match `native/Cargo.lock`; zero GPL-only/LGPL-only crates; `upstream/` submodules untouched and clean.

## Live results

- **Native cloth-bind byte-exact verify across 59 developer saves (2 census runs, `FFXU_FAST_LOAD_VERIFY=1`):**
  - 40 saves (all 31 census saves + 9 Guadosalam/Luca/Macalania saves): `verify=152935/0 (clothFast=30402 direct=16244896 routed=0; poll skipped=160 sound-in-step=0 callback-in-step=0)`
  - 19 additional Luca/Guadosalam/Macalania saves: `verify=81652/0 (clothFast=9158 direct=4279352 routed=0; poll skipped=78 sound-in-step=0 callback-in-step=0)`
  - Combined: **234,587 verified calls, 39,560 `InsideTriangle` calls, 20,524,248 direct helper calls, 0 mismatches** across **60 distinct `.cdf` cloth models**, including `c001`–`c008`, high-detail `c101`–`c107`, `c043`, `f021`/`f024`/`f027`/`f028`, `m248`/`m250`/`m336`, 32 NPCs, and 5 weapons.
- **Live player `--fast-load-verify` on 6 saves + battle (`x-boss` headless: saves 15 `klyt00`/`c106`, 44 `kino07`, 72 `bvyt05`, 73 `bvyt09`, 90 `mtgz00`, 7 `bsil07_a` battle `6-0-0`):**
  - PASS, 0 log errors; quit line printed **once**: `ffxu load-stalls verify=48482/0 (checked/mismatches; clothFast=11240 direct=6418312 routed=0; poll skipped=32 sound-in-step=0 callback-in-step=0)`.
- **Live player 10 room changes A/B (`x-boss` headless, saves `7,15,27,36,44,51,72,73,82,90`):**
  - Default and `--no-fast-load`: both PASS (10/10 rooms, 0 exception/error lines), exact level/story/object/root match across all 10 rooms, `clothLate=0` on all 10 rooms in both runs.
- **Live menu checks under `UpdateMenu` latch (`x-boss` headless, default):**
  - Triangle menu (`--selftest-items-page --devsave=7`): `PASS (items=4 keyItems=23 wrongWays=0 stalls=0)`, 0 log errors.
  - Esc menu (`--selftest-pc-menu-bench --devsave=7`): opened/navigated all pages (`open_cold`, `open_warm`, `open_scaled`, `navigate_home`, `navigate_settings`, `bug_report`), 0 log errors (only the 1.0 ms x-left GPU frame gate did not apply on headless x-boss).

## Cost (`x-left --exclusive`, cold boot -> `bvyt09` (73) -> `kino07` (44) -> `cloth90`/`mtgz00` (90), 120 fps cap, 15 s windows)

- **Default (B209, `20261210-140513-1816699`):** `GPU during the run: others 0.7% on average, 1.2% at most, over 50 samples; GPU busy 29% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 39% at most`; `log-scan: ok (0 errors)`.
- **`--no-fast-load` (`20261210-141010-1953897`):** `GPU during the run: others 0.7% on average, 1.0% at most, over 48 samples; GPU busy 27% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 14% on average, 25% at most`; `log-scan: ok (0 errors)`.

| metric | `--no-fast-load` | B206 landed (ref) | B209 default | change vs off / B206 |
|---|---:|---:|---:|---|
| boot update 1 | 406.9 ms | < 50 ms | < 50 ms | −357+ ms / flat |
| `bvyt09` cold room load | 2655.9 ms | 1576.4 ms | 1091.0 ms | 2.43× / 1.44× faster |
| `bvyt09` MGRP event read | 1181.3 ms | 397.1 ms | 373.2 ms | 3.17× / 1.06× faster |
| `kino07` cold room load | 1299.5 ms | 638.4 ms | 603.6 ms | 2.15× / 1.06× faster |
| `kino07` actor setup (`TkCh_Allocate2` + `Ch_Allocate`) | 313.7 + 169.4 ms | 268.0 + 139.4 ms | 249.8 + 94.2 ms | 1.40× / 1.18× faster |
| `cloth90` (`mtgz00`) cold room load | 1909.6 ms | — | 624.9 ms | 3.06× faster |
| `cloth90` actor/cloth setup (`TkCh_Allocate2` + 1st tick) | 394.7 + 107.9 ms | — | 347.2 + 85.3 ms | 1.16× faster |
| `bvyt09` work mean / p95 | 4.35 / 6.88 ms | 4.29 / 6.80 ms | 4.18 / 6.65 ms | flat |
| `bvyt09` render mean / p95 | 1.02 / 1.30 ms | 0.99 / 1.30 ms | 0.98 / 1.32 ms | flat |
| `bvyt09` GPU mean / p95 | 4.01 / 4.07 ms | 4.02 / 4.07 ms | 4.04 / 4.06 ms | flat |
| `kino07` work mean / p95 | 4.66 / 7.11 ms | 4.75 / 7.50 ms | 4.61 / 7.09 ms | flat |
| `kino07` render mean / p95 | 0.97 / 1.22 ms | 0.98 / 1.24 ms | 0.98 / 1.24 ms | flat |
| `kino07` GPU mean / p95 | 4.06 / 4.10 ms | 4.05 / 4.08 ms | 4.07 / 4.10 ms | flat |
| `cloth90` work mean / p95 | 4.72 / 6.78 ms | — | 4.41 / 6.25 ms | flat |
| `cloth90` render mean / p95 | 0.90 / 1.16 ms | — | 0.90 / 1.14 ms | flat |
| `cloth90` GPU mean / p95 | 3.52 / 3.57 ms | — | 3.51 / 3.55 ms | flat |

## Checks

- `tools/native.sh clippy`: 0 warnings, exit 0 (before and after fixes).
- `tools/native.sh build linux` + `install-unity linux`: OK, installed `.so` built at `0db62c35` (verified with `strings`).
- `tools/native.sh test`: 514 passed / 0 failed / 4 ignored before fixes -> **519 passed / 0 failed / 4 ignored** across 18 binaries after fixes (5 new tests; 0 game-gated tests skipped).
- `tools/unity.sh check`: `FFXU compile ok` (before and after fixes).
- `tools/unity.sh test EditMode "FastLoad|LoadHold|Cloth"`: **67 passed / 0 failed / 2 skipped** (`FFXU_HD_CENSUS_DIR`-gated census tests) before and after fixes.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, mean RGB `9.222 / 6.896 / 6.681` (median `6.896`, worst `9.222`, matching B206's `9.262 / 6.893 / 6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

**B209 load-prefetch:** room loads with cloth characters are faster (Bevelle `bvyt09`, Mushroom Rock Road `kino07`, Mt. Gagazet `mtgz00`). Go through several room changes, open the Esc and Triangle menus, and fight a battle. Cloth, menus, and music should be unchanged. Running with `--fast-load-verify` should print `ffxu load-stalls verify=N/0 (...)` once at quit, and `--no-fast-load` turns all load fixes off.

## Follow-ups

1. **Per-call allocations on the two new hot paths:** `cloth_bind::direct`'s `MEMSET_THUNK` allocates a 12 KB/3 KB `Vec` per call (a static zero buffer handles the common `0` fill with zero allocation), and `zlib_rs::decompress_slice` allocates/frees its `InflateState` per VBF block (a reusable `zlib_rs::Inflate` inside `ZlibScratch` would avoid that).
2. **Remaining room-load stall (`604–1091 ms` on x-left):** Profiling (`prof3.save90.entries.tsv`) shows the remaining load time is cluster parsing (`PhyreMalloc`, `Cluster_ApplyPointerFixups`, `fixupDataPointers`, `PNamespaceMapping_build`) and loader-thread VBF reads.
