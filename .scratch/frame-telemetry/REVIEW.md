land with follow-ups
reviewed head 9ca701f30

Lane report `b7521dbc1` (implementer head `9415729b4`), merged with `ffxu-dev` at `d11d62178`; review fixes are on top (`54bcf0c5f`, `4702c4400`, `81ab11941`, `9ca701f30`).

# B433 frame-telemetry: review

## Findings

1. **Seqlock writer missed a `Release` fence after storing the odd version, and mid-frame telemetry disable dropped pause-hold discounting while still pushing a spike row (fixed in `54bcf0c5f`).**
   - In `native/ffx-unity-core/src/host_cost.rs`, `TelemetryRing::push` stored the odd version with `Ordering::Release` and then wrote `slot.words` with `Ordering::Relaxed`. Under the C11/Rust memory model, a `Release` store prevents earlier stores from moving after it, not later `Relaxed` word stores from hoisting before it — breaking fence-fence synchronization with `read()`'s `fence(Ordering::Acquire)` on weak memory models or under compiler reordering.
   - In `host_cost::frame`, the exit branch checked the local `telem` bool captured at frame entry. If telemetry was disabled mid-frame (e.g. while parked in `Boundary::wait_at_frame`), `note_pause_hold` returned early on `!ACTIVE` and `animate` skipped recording, yet `frame()` still pushed an un-discounted multi-second row into the ring with `animate_ns = 0` and `paused = false`. `Game::stop` also left `TELEMETRY_ON` enabled.
   - Fix: switched odd-version store to `Relaxed` followed by `std::sync::atomic::fence(Ordering::Release)` (pairing with `read()`'s `fence(Ordering::Acquire)`), checked `TELEMETRY_ON` + `TELEMETRY_EPOCH` at frame exit (clearing `in_frame` and discarding partial/restarted frames), disabled telemetry in `Game::stop`, and added fail-first tests (`mid_frame_disable_drops_partial_row_and_does_not_leak_in_frame`, `pause_hold_subtraction_never_underflows_and_sets_paused_flag`).

2. **Interactive `sortingOrder = 42` panel drew over Bug Report and Esc menus and stole keys/clicks; `--telemetry` had a `RuntimeInitializeOnLoadMethod` ordering race (fixed in `4702c4400`).**
   - `FrameTelemetryView` creates its own `PanelSettings` (`sortingOrder = 42`, above `Ui.cs`'s `10` where `BugReports` and `PauseView` live) with `PickingMode.Position`. While Bug Report or Esc was open, the panel stayed visible on top, intercepted clicks, and `HandleControls` only checked `host.Focused` (so typing `Shift+P`, `Shift+E`, `Shift+1/2/3`, `Shift+Tab`, or arrows in Bug Report triggered telemetry actions).
   - `FrameTelemetryView.Install()` and `FrameTelemetryCollector.Install()` both used `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]` with undefined order, so `--telemetry` could call `SetVisible(true)` while `FrameTelemetryCollector.Instance` was still null and drop `Acquire(this)`.
   - Fix: added `ShouldSuppressForModal(BugReports.Active, Ui.Instance?.Pause?.Blocking == true)` and `SyncModalSuppression` to hide `_card`, drop pad focus, skip `ClaimsPress`, and gate `Shift+F9` / `HandleControls` through `!BugReports.Active` and `FfxuKeys.HotkeysFree(host)`; added `FrameTelemetryCollector.Ensure()` and `EnsureCollectorAcquired()`. Verified with fail-first EditMode tests (`ModalSuppressionHidesCardAndDropsFocusWithoutClosingPanel`, `ShowingPanelBeforeCollectorInstallStillAcquiresCollector`).

3. **Inactive bug reports printed a false `0.0 ticks/s`, relative `--telemetry-csv` paths were not sandboxed, and reopening the panel replayed stale native rows (fixed in `81ab11941`, standalone build guard in `9ca701f30`).**
   - With telemetry closed, `FrameTelemetryCollector.Ticks` is not fed, so `BugReports` wrote `- Pace: 0.0 ticks/s (expected 30 at ×1)` instead of `not sampled`.
   - `FlushCliCsv` combined relative paths with `Paths.Data` without rejecting `..` traversal, and `SetActive(true)` reset `_lastNativeSeq = 0`, replaying older native ring rows from a previous room on reopen.
   - Fix: report `not sampled` when inactive with no tick samples, added `TelemetryCsv.TryResolveCsvPath` (runtime-safe normalized prefix check after standalone build caught that `Paths.IsInside` is `#if UNITY_EDITOR`-only), kept `_lastNativeSeq` monotonic across close/reopen, and added fail-first tests (`InactiveBugReportGameThreadDoesNotClaimZeroTicksPerSecond`, `CsvPathResolutionSandboxesRelativeAndPanelPaths`, `PlayerLoopHasNoTelemetryHooksWhenClosedAndCleansUpOnRelease`).

4. **Minor note on `REPORT.md` terminology (non-blocking):** `REPORT.md` refers to `host_cost::install_if_enabled` and "MinHook detours"; the actual mechanism is `host_cost::register` chaining entries in `ffx_host::table::Table::chain` before `ffx_host::boot_opts` freezes the table into `Arc<Shared>` (the reason runtime hooking is unsafe/unavailable is still accurate).

## Checked, no change needed

- **Always-on hooks safety & compatibility:** With telemetry off and `--host-cost` off, all six hooks execute one `ACTIVE.load(Ordering::Relaxed)` and call `next.call` immediately (zero timestamps, zero TLS access, zero ring allocation). Verified disjoint from carried patches (`docs/upstream/carried-patches.txt`), B27 (`UpdateCursor`/snapshots), B82 (`ffx-host-targeted-wakes`), pause/step (`Boundary::wait_at_frame` + `discount_hold`), `--skip-vfx-draw` (`world_skip.rs`), and B205 fast paths (`skeleton_bounds`, `calc_element`). `ANIMATE` (`esc`, `hidden`) and `CAN_SPEED_UP` (`speed_up`) were already chained unconditionally; the four newly chained loop hooks fire once per 30 Hz game update.
- **Hot-path probes & closed cost:** Verified every probe in `GameHost`, `StateView3D`, `EffectsRuntime`, `CameraModes`, `Ui`, `ModHost`, `ModHost.Api2`, `ModHost.Api23`, and `ModRuntime` is gated by `TelemetryProbe.Active` / `TelemetryProbe.Begin()` with no `Stopwatch.GetTimestamp()` call when closed, 0 B/frame allocated, and 0 `FrameTelemetryLoop` PlayerLoop entries when closed.
- **Keys, scale, looks, persistence:** `Shift+F9` (gated cleanly against `FpsOverlay`'s `!shift && F9`) and Debug Launcher entry `frame-telemetry` do not clash with any existing binding; both Remastered and Classic looks render crisply (`1861x1024`), scale with `DevPanelScale`, and persist `TelemetryPanelX`/`TelemetryPanelY` in `UserSettings`. No mod API exposes CSV paths.

## Fix commits

- `d11d62178` `Merge branch 'ffxu-dev' into lane/frame-telemetry`
- `54bcf0c5f` `lane(frame-telemetry): fix seqlock writer fence and mid-frame toggle`
- `4702c4400` `lane(frame-telemetry): suppress panel during modals and fix install race`
- `81ab11941` `lane(frame-telemetry): sandbox CSV paths, fix inactive report pace and reopen replay`
- `9ca701f30` `lane(frame-telemetry): avoid editor-only Paths.IsInside in standalone CSV check`

## Checks

- **Native (`54bcf0c5f`, no native changes after):**
  - `tools/native.sh clippy` — **0 warnings**.
  - `tools/native.sh test linux` — **PASS** (`ffx-import` 72/72, `ffx-unity-core` lib 812/812 including 10/10 `host_cost` tests + all integration binaries, `ffx-state-cs` pass, 0 failed, 0 game-gated skips).
  - `tools/native.sh build linux` & `tools/native.sh install-unity linux` — **PASS** (`nm -D` verified `ffxu_telemetry_is_enabled`, `ffxu_telemetry_read`, `ffxu_telemetry_set_enabled` in installed `libffx_unity_core.so`).
  - `tools/native.sh build windows` (`x86_64-pc-windows-msvc` via `cargo xwin`) — **PASS** (built `ffx_unity_core.dll` cleanly, 0 errors).
- **Unity compile & EditMode (`9ca701f30`):**
  - `tools/unity.sh check` — **FFXU compile ok** (0 errors).
  - `tools/unity.sh test EditMode "Telemetry|FrameTime|FpsHud|FpsTicks|TickMeter|BenchSamples|HostCost|ClickToMove|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — **407/407 passed, 0 failed, 0 skipped, 0 NativeArray leaks**.
  - `tools/unity.sh build linux64` — **Succeeded (0 errors)**.
- **Live on `x-left` (`9ca701f30`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/frame-telemetry-review`, developer saves only, 0 `log-scan` errors on all runs):**
  - **Telemetry-off cost A/B vs `ffxu-dev` (`release-202` `6a3560fa`), devsave 7, `--exclusive`, `--selftest-live-look=steady --live-look-steady=10 --live-look-start=remastered`:**
    - `ffxu-dev` (`20261216-054820-1058617`; GPU during the run: others 0.5% avg, 1.1% max, GPU busy 46%, shader 800-2020 MHz, mem 100-875 MHz, box CPU 25% avg / 34% max): main work minus waits **2.762 ms mean / 5.033 p95 / 5.943 p99** (n=2305), render **1.153 / 1.642**, GPU **3.160 / 4.403**, between frames 4.336 / 6.396 (n=2307).
    - `lane/frame-telemetry` (`20261216-060155-1445178`; GPU during the run: others 0.5% avg, 1.2% max, GPU busy 44%, shader 800-2020 MHz, mem 100-875 MHz, box CPU 24% avg / 33% max): main work minus waits **2.656 ms mean / 4.921 p95 / 5.627 p99** (n=2308, **−0.106 ms mean / −0.112 ms p95**), render **1.185 / 1.690** (+0.032 ms), GPU **3.150 / 4.261** (−0.010 ms), between frames 4.334 / 6.361 (n=2309). **Zero measurable overhead when off.**
  - **`--selftest-telemetry=x1` (`--exclusive`, `20261216-060222-1457918`; GPU during the run: others 0.5% avg, 1.0% max, GPU busy 53%, shader 800-2020 MHz, mem 100-875 MHz, box CPU 26% avg / 50% max):** **PASS**.
    - Besaid field (`s7`): 30.0 ticks/s, 30.0 updates/s (1.00 tk/upd), busy 50%, `game_frame` 16.61 ms (`updateFFX` 9.36, `game_render` 6.58, `sleep` 16.78), 0 missed, `CanSpeedUp` 180/0.
    - Baaj (`s1`): 29.8 ticks/s, **19.7 updates/s (1.52 tk/upd)**, busy **100%**, `game_frame` **50.84 ms** (p95 70.54, max 73.39; `updateFFX` 15.54, **`game_render` 34.63 ms = 68%**, `sleep` 0.04), **108/117 missed (18.1/s)**, `CanSpeedUp` 113/0.
    - Kilika woods (`s15`): 30.0 ticks/s, 30.0 updates/s, busy 59%, `game_frame` 19.66 ms (max 28.56), 0 missed, `CanSpeedUp` **0/166**.
    - Besaid battle (`s7`, `3,0,0`): 30.0 ticks/s, 30.1 updates/s, busy 49%, `game_frame` 16.30 ms, 0 missed.
    - Besaid cutscene (`s6`): 30.0 ticks/s, 30.0 updates/s, busy 64%, `game_frame` 21.39 ms, 0 missed.
  - **Independent cross-check via `--selftest-host-cost=1@1,7@1` (`--exclusive`, `20261216-060357-1443084`; GPU during the run: others 0.6% avg, 1.1% max, GPU busy 42%, shader 800-870 MHz, mem 100-875 MHz, box CPU 19% avg / 25% max):** **PASS**.
    - Baaj (`save1-x1`): B27 `host.View.Current.Update` + `ffxu_timing` = **22.2 updates/s** (133 updates, 133 snapshots), B27 `SnapshotTicks` = **29.8 ticks/s** (1.35 tk/upd), `ffxu_host_cost` `frame_ms` 43.842 / `render_ms` 29.846 (68%) / `update_ms` 13.464 / `speed_up_yes 128 no 0` — directly corroborates the telemetry ring's 19.7–20.7 updates/s and 68–69% `game_render` share.
    - Besaid (`save7-x1`): B27 = **30.0 updates/s** (180 snapshots), **30.1 ticks/s** (1.01 tk/upd), `frame_ms` 16.920 / `update_ms` 9.448 / `render_ms` 6.797 / `outside_ms` 16.466 — matches the telemetry ring within 0.3 ms.
  - **`--selftest-telemetry=cost` (`--exclusive`, `20261216-060325-1489314`; GPU during the run: others 0.5% avg, 1.0% max, GPU busy 45%, shader 800-965 MHz, mem 100-875 MHz, box CPU 19% avg / 26% max):** **PASS**. CLOSED main 4.111 / p95 7.144 / p99 8.093, render 1.253 / 1.750, GPU 5.467 / 5.819 (718 frames) vs OPEN main 4.344 / p95 7.140 / p99 8.662, render 1.332 / 1.864, GPU 5.481 / 5.908 (719 frames); delta **+0.234 ms** mean (−0.004 ms p95), panel self-EMA **0.089 ms**.
  - **`--selftest-telemetry=shots` (shared GPU, `20261216-060503-1540736`):** **PASS** (4 `1861x1024` stills + sandboxed 336-row CSV written).
- **Sweep (`9ca701f30`, `tools/xleft.sh --host x-left sweep 7 15 27`):** **3/3 PASS, 3/3 exact map/update matches** (`7`: 9.224, `15`: 6.893, `27`: 6.681; median 6.893, worst 9.224, all within 12/255).
- **Cleanup:** Remote folders cleaned on both `x-left` and `x-boss`; privacy check (`python3 -I tools/check-privacy.py`) clean.

## Owner answer

Yes, the owner's "×1 feels slow" report is explained — and confirmed by both the new telemetry ring, `TickMeter`, B27's snapshot counters, and `upstream/ffx-rust`'s `Sg_FrameSync` / `Sg_CanSpeedUp`. The Unity display loop is fast (~150 fps, 3–5 ms main work), but on the native 30 Hz game thread, VFX-heavy rooms like Baaj (`bjyt02`, devsave 1) run 100% busy at 44–51 ms per update (~68% in the unused null-backend `game_render`), dropping visual snapshot cadence to **19.7–22.2 updates/s** while `Sg_FrameSync` folds 1.35–1.52 ticks/update to keep 30 ticks/s. In the eight `Sg_CanSpeedUp`-refusal rooms (e.g. Kilika woods `klyt00`, already 19.7 ms mean / 28.6 ms max on `x-left`, `CanSpeedUp` 0/166), any frame over 33.3 ms clears `Sg_FrameSync`'s remainders and drops straight into genuine slow motion (<30 ticks/s) — which leaves slower CPUs, laptops, or heavy VFX bursts exposed whenever they exceed 33.3 ms.

## Follow-ups

1. **Enable `--skip-vfx-draw` by default (fixing or signing off its spell-battle lockstep noise):**
   - Per `docs/performance.md`, skipping `renderMeshInstance` inside `PhyreScene_DrawMostVFX` after the host capture cuts Baaj `frame_ms` from **59.1 → 31.2 ms** (`render_ms` **36.1 → 13.3 ms**), restoring Baaj from **17.0 → 29.2 updates/s** and **1.75 → 1.02 ticks/update**, while also trimming **0.3–2.5 ms** in Kilika woods (25.5 → 23.6 ms), Besaid (21.0 → 20.5 ms), and battle (20.8 → 20.5 ms).
   - **Lockstep caveat:** Baaj (206,973 skipped draws) and non-spell Kilika battles (`10,0,0`, `10,0,2`) already audit **byte-identical across all 300 updates**. Only Kilika battle `10,0,1` (spell magic `0x4e`, 17,544 skipped draws) differs in `c002` bone matrices (up to 4e-4) and cloth — and two *kept* runs already diverge the exact same way from update 586/591 because `ffx-rust`'s lockstep does not hold that spell's character jobs/cloth deterministic (while the effect capture stays byte-identical across all 300 updates). Follow-up lane should either fix that spell-job determinism in lockstep and re-audit `10,0,1`, or get lead sign-off to flip `SKIP_VFX` on by default on the existing within-noise proof.
2. **Trim remaining `game_render` / `updateFFX` null-backend overhead** (after `--skip-vfx-draw`, Kilika woods still uses ~23.6 ms/update with `CanSpeedUp` = 0, leaving <10 ms headroom on weaker CPUs).

## EditMode filter for land batch

```
Telemetry|FrameTime|FpsHud|FpsTicks|TickMeter|BenchSamples|HostCost|ClickToMove|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests
```
