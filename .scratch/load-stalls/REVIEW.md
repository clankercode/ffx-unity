review load-stalls: land with follow-ups
7602c4c7

# Review of B206 load-stalls (Opus, high effort)

Reviewed `git diff ffxu-dev...HEAD` at a4ed40f4 (load_stalls.rs +1570, census test, one line each in lib.rs and
game.rs). ffxu-dev had not moved (cc052bcc is an ancestor), so no merge was needed. One fix commit.

## Findings and fixes

1. **Fixed (7602c4c7): the off switch could not be reached in a player.** `FFXU_FAST_LOAD=0` and
   `FFXU_FAST_LOAD_VERIFY=1` are read once in `load_stalls::register` (load_stalls.rs:277-278, called from
   game.rs:990). Nothing passed them through `tools/xleft.sh` or a desktop launch, so the owner check and every
   player A/B could only ever run the fast path. The fix adds the flags `--no-fast-load` and `--fast-load-verify`,
   following B195's `--no-fast-paths`:
   - GameSettings.cs:60-71 `FastLoadEnv`
   - GameHost.cs:205-207 sets the variables before the core starts
   - Test: Tests/EditMode/FastLoadFlagsTests.cs, 5 tests (no flags, off, verify, both, look-alike flags ignored)

   The off runs below prove the flag works: with `--no-fast-load`, boot update 1 takes 224-450 ms again in
   `MenuManager_MenuInstanceSetup`, and with the default it stays under 50 ms.
2. **Textures with no pixels (Fix 3): safe.** I checked every FFXU reader of texture pixels:
   - Unity draws from FFXU's own importer (classic.rs `open.importer`, the KTX2 store, texture-high B112). It never
     reads game texture memory.
   - dream.rs reads only names.
   - The map, spoils, portraits and room-graph cards read back Unity render targets, not game textures.
   - tex_audit is opt-in.
   - `reloadClusterTextures` (F7, texture-high) has the same `malloc(count*2, 0x10)` → quality → reads shape as
     upstream `reload_cluster_textures` (m5p_registry_load_a_bp3.rs:283-323), which the scratch-shrink depends on.
   - The `+0x14` bit 0x100 is set only when it was clear and is cleared right after `next.call` returns
     (load_stalls.rs:704-714). No path returns early between the set and the clear. A guest fault unwinds the whole
     load anyway.
3. **Cube maps (nit, follow-up):** `fast_create_tex_nodata` (load_stalls.rs:718-731) has no 0x100 toggle. 1-mip cube
   maps are created with `data = 0` but keep a CPU shadow copy in ffx-host gfx.rs that stays unfilled. Nothing reads
   it under `gfx::Null`, so it is harmless, but it is inconsistent with the 2D/3D path.
4. **Menu meshes not created (Fix 4): safe.** The `MenuManager` accessors for `+0x2ec30`/`+0x5b9c`/`+0x5b9d` return 0
   until `+0x5b9d` is set, and every caller null-checks. FFXU's own menus never read Phyre menu meshes: PC menu (B7),
   dream filter, tutorial pages (B196), name entry, blitzball, sphere grid, save screens and shops.
   - Side effect: `UpdateMenu` now calls the hooked `SetUpAll` every frame. It returns at once (load_stalls.rs:737),
     so it costs nothing measurable.
5. **Loading-screen poll (Fix 1): acceptable, with caveats.** Inside the cdread wait it skips:
   - `stepTimer`, `LoadingScreen_update`, `afterGraphicSync` (vtable+0x28)
   - the Iggy render, the present and the message pump

   It keeps the mesh-instance cleanup (load_stalls.rs:353-373) and sleeps 1 ms through the host
   `SleepThreadInMillisecond`, so wait accounting and quit-while-loading still work. `LoadingScreen_update` still runs
   every frame from `PhyreScene_animate`, so `stop()` and the `+0x3a0` clear still happen. `SOUND_LOOP` and
   `LOADING_CALLBACK` are now polled about 60-100× more often. The live runs found no audio or state effect.

   Verify does not cover Fix 1, and it cannot (see follow-ups). The argument rests on the live A/B below.
6. **zlib (Fix 5), parameter visitor (Fix 6), fixup cache (Fix 7): correct.**
   - zlib keeps the original return codes and buffer contract.
   - The visitor and fixup cache are compared bit for bit under verify.
   - The fixup cache uses direct leaves only (`step == 0`) and one generation per outermost scope, and its key
     includes the view, so nested sub-views and two clusters at one address cannot produce a stale hit.
   - The bulk merge refuses overlapping ranges (`ranges_overlap`, unit-tested).
7. **Cloth:** steps 1-2 (index and vertex blocks) are untouched, so cloth read-back works. lsm runs audited
   `badCloth=0` with both settings, including B194 culled cloth rooms.

## Live results (x-boss hidden, devsaves only)

| run | default | `--no-fast-load` |
|---|---|---|
| look-switch-mesh, devsave 33, 20 F7 rounds over rooms + mid-transition F7 | PASS: 108 switches, 189 frames, bad skin/cloth/foliage/visual 0 | PASS: identical counts |
| battle (devsave 7, `--battle=6,0,0`, overdrive) | PASS: Swordplay 85/85 frames, same updates (280/281/291) | PASS: same |
| Esc menu (pc-menu-bench, devsave 7) | PASS: gates | PASS: gates |
| room loads in the lsm run (ms, updates 32 / 107 / phase 4) | 736 / 512 / 250-685 | 1563 / 1121 / 685-899 |
| boot update 1 | < 50 ms | 224 ms (450 ms on x-left) |

- **Verify run** (`--fast-load-verify`, lsm devsave 33, 8 rounds): PASS, 104 switches, bad 0, and **0 `VERIFY MISMATCH`
  lines**. The `verify=N/M` counter prints only with `FFXU_LOAD_STALLS_TRACE=1`, so this run has no N.
- **Boot and cutscene:** covered by the cost runs below, both settings PASS.
- **Pictures:** the sweep (below) matches the lane's own sweep to within 0.04/255.
- Logs are in `.scratch/xleft/`, listed in `.scratch/load-stalls/review/live-*.log`.

## Cost (x-left `--exclusive`, cold boot → bvyt09 devsave 73 → kino07 devsave 44, 120 fps, 20 s windows)

Runs: default `20261210-120958`, `--no-fast-load` `20261210-121150`. GPU others 0.7 % average and 1.2/1.1 % at most in
both runs.

| | default | off | change |
|---|---|---|---|
| boot update 1 | < 50 | 450.0 ms | −400 ms or more |
| bvyt09 room load | 1576.4 ms | 2596.8 ms | 1.65× faster |
| bvyt09 MGRP event read | 397.1 ms | 1185.5 ms | 2.99× |
| kino07 room load | 638.4 ms | 1275.3 ms | 2.00× |
| kino07 actor setup (`TkCh_Allocate2` + `Ch_Allocate`) | 268.0 + 139.4 | 314.4 + 159.2 | 1.16× |
| bvyt09 work mean / p95 | 4.29 / 6.80 | 4.22 / 6.77 | flat |
| bvyt09 render mean / p95 | 0.99 / 1.30 | 0.99 / 1.30 | flat |
| bvyt09 GPU mean / p95 | 4.02 / 4.07 | 4.04 / 4.07 | flat |
| kino07 work mean / p95 | 4.75 / 7.50 | 4.63 / 7.16 | +0.12 / +0.34, within run noise |
| kino07 render mean / p95 | 0.98 / 1.24 | 0.99 / 1.23 | flat |
| kino07 GPU mean / p95 | 4.05 / 4.08 | 4.05 / 4.08 | flat |

- **Load ordering.** This plan boots through the title before bvyt09, so the cold load lands at update about 1560,
  not 32. The lane's 2100 → 1188 ms is the same load measured from a different start.
- **Steady state.** The hooks don't run in steady-state frames, apart from the per-frame `SetUpAll` early return. The
  kino07 work difference is in the noise: the lane measured 4.72 vs 4.71 ms.
- **The 55.5 ms bvyt09 default frame.** It falls at window frame 115, update 1593, two updates after the 397 ms MGRP
  read, while that event was still loading. It is part of the load, not steady state.

## Checks

- `tools/native.sh clippy`: 0 warnings, exit 0.
- `tools/native.sh build linux` and `install-unity linux`: OK.
- `tools/native.sh test`: 504 passed / 0 failed / 4 ignored across 16 binaries, including 5 `load_stalls` unit tests.
  `native_stall_census` is ignored and gated.
- `tools/unity.sh check`: "FFXU compile ok", before and after the fix.
- `unity.sh test EditMode FastLoadFlags|GameSettings`: 19/19 passed. Linux64 player build OK.
- `tools/xleft.sh sweep 7 15 27`: PASS, 3/3 self-checks, 3 exact map/update matches, mean RGB 9.262 / 6.893 / 6.681
  (lane 9.224 / 6.891 / 6.681).
- `log-scan`: 0 exception or error lines in all 9 player runs.

## Owner check

**B206 load-stalls: faster boot and room loads.** Launch FFXU and go through several room changes in heavy rooms:
Bevelle (bvyt09), Mushroom Rock Road (kino07), Besaid, Kilika, Calm Lands. Open the Esc menu, fight a battle, and
press F7 in a room and during a room change.

Expected:
- Boot reaches the title with no half-second stall.
- Room changes take roughly half as long as before.
- Nothing looks or sounds different: textures, menus, cloth, music during loads.

To compare against the old loader, start the player with `--no-fast-load`. `--fast-load-verify` runs both paths and
logs any `ffxu load-stalls VERIFY MISMATCH`.

## Follow-ups

1. **Cube maps:** give `fast_create_tex_nodata` (load_stalls.rs:718) the same 0x100 toggle as 2D/3D, or document why
   cube maps keep a CPU shadow copy.
2. **Fix 1 has no bit-exact check.** It skips `stepTimer`, `afterGraphicSync` and the message pump inside the cdread
   wait. Add a note to RULES or the module doc. Consider a verify-mode count of skipped polls with the sound and
   callback state compared around each poll.
3. **`verify=N/M` is printed only under `FFXU_LOAD_STALLS_TRACE=1`** (load_stalls.rs:1245). Print it once at quit
   whenever verify is on, so a verify run reports its check count without trace.
4. **`UpdateMenu` calls the hooked `SetUpAll` every frame.** It is cheap, but a once-per-load latch would remove the
   per-frame call.
5. **The remaining room-load time** (about 640-1580 ms on x-left) is the actual `.chr`/`.mgrp` reads and
   `Ch_Allocate2` work. The lane already listed prefetch or off-thread work as the next step.
