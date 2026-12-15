ready 9415729b4

# Lane B433 — Frame Telemetry (`lane/frame-telemetry`)

## 1. Summary & Commits

Implemented an always-available, low-overhead per-frame telemetry pipeline spanning both the native 30 Hz FFX game thread (`ffx-unity-core`) and the Unity display loop (`FFXU.Runtime` / `FFXU.Modding`), plus an interactive in-game **Frame Telemetry** panel (`Shift+F9` and Debug Launcher `~`), CSV export (`--telemetry-csv=PATH` + panel button), and bug-report `## Game thread` summary block.

Commits on `lane/frame-telemetry` (after `8af3fd575`):
- `f50a7002a` — `lane(frame-telemetry): add lock-free native telemetry ring and ABI`
  - Always chains the 6 `host_cost` main-loop hooks (`APP_FRAME`, `ANIMATE`, `UPDATE_FFX`, `RENDER`, `FLIP`, `CAN_SPEED_UP`) at start-up behind a single relaxed atomic gate (`ACTIVE = ON || TELEMETRY_ON`). When telemetry is off, each hook does one relaxed atomic load and returns immediately (zero recording).
  - Adds a lock-free 512-row `TelemetryRing` (seqlock over `[AtomicU64; 10]`, zero `unsafe`, 80-byte `#[repr(C)] TelemetryRow`) subtracting FFXU pause-hold time (`host_cost::note_pause_hold` from `game.rs::wait_at_frame`) so unpausing never creates fake deadline misses.
  - Exports `ffxu_telemetry_set_enabled`, `ffxu_telemetry_is_enabled`, and `ffxu_telemetry_read` in `abi/diagnostics.rs`, `native/include/ffx_unity_diagnostics.h`, `NativeMethods.cs`, and `FfxGame.cs` (caller-provided array, 0 B/frame on C# side).
- `66d5afa4e` — `lane(frame-telemetry): add Unity telemetry collector, probes, CSV, report`
  - Adds `Runtime/Debug/FrameTelemetry.cs`: 600-frame `DisplayFrameRing`, 512-row `GameUpdateRing`, 32-mod × 600 `ModTimingRing`, `TelemetryMath` (`FloatSort.Sort` percentiles, speed-scaled deadline rule, verdict line), `TelemetryCsv` (RFC-4180 CSV + `--telemetry-csv=PATH`), `GameThreadSnapshot` (`## Game thread` in `report.md` and `== GameThread ==` in `snapshot.txt`), zero-allocation `TelemetryProbe`, and `FrameTelemetryCollector` (reuses `TickMeter`, opens/closes 6 `ProfilerRecorder`s and splices/strips `FrameTelemetryLoop` PlayerLoop brackets around `UIElementsUpdatePanels` and `FinishFrameRendering` only while active).
  - Wires probes into `GameHost`, `StateView3D`, `EffectsRuntime`, `CameraModes`, `Ui`, `ModHost`, `ModRuntime`, `PauseInfo`, and `BugReports`.
  - Adds fail-first EditMode suite `Tests/EditMode/FrameTelemetryTests.cs`.
- `a2a394851` — `lane(frame-telemetry): add Frame Telemetry panel, self-test, and docs`
  - Adds `Runtime/Debug/FrameTelemetryView.cs` (UI Toolkit panel with 2 `NativeArray`-backed stacked bar charts, verdict line, legend, stats table, hover/click freeze inspection, `0.5s`/`2s`/`10s` windows, pause/resume, Export CSV button, drag with persisted `TelemetryPanelX/Y`, Classic & Remastered looks, mouse/keys/gamepad controls, `DevPanelScale` scaling).
  - Keeps `F9` (`FpsOverlay`) untouched and binds the new panel to `Shift+F9` + Debug Launcher `~` (`frame-telemetry`), paralleling `F12`/`Shift+F12`.
  - Adds `Runtime/SelfTests/FrameTelemetrySelfTest.cs` (`--selftest-telemetry=x1|cost|shots`) and updates `docs/dev-tools.md` and `docs/performance.md`.
- `23dd6f04e` — `lane(frame-telemetry): guard RealDataGuard in standalone player builds`
  - Guards `UserSettings.RealDataGuard` with `#if UNITY_EDITOR` in `FrameTelemetryView.SavePosition`.
- `28406406b` — `lane(frame-telemetry): keep FpsHud guard line and settle cutscene save 6`
  - Restores `if (FpsHud.ClaimsPress(screenPos)) return true;` on its own line in `ClickToMoveController.cs` (required by `FpsTicksCardTests.ThePollAndClickToMoveAskTheCardFirst`) and allows battle-flagged cutscenes (`devsave 6`) to settle cleanly in `FrameTelemetrySelfTest`.
- `9415729b4` — `Merge branch 'ffxu-dev' into lane/frame-telemetry` (clean fast-merge; no conflicts).

**Why C# + Rust (not Lua):** This work requires native C ABI (`ffxu_telemetry_*`), lock-free Rust atomics inside `ffx-unity-core`, Unity `ProfilerRecorder` / `FrameTimingManager` / `PlayerLoopSystem` hooks, `NativeArray<Vertex>` UI Toolkit mesh generation, and a ≤ 0.1 ms main-thread UI budget — none of which exist in the Lua mod API.

---

## 2. Brief Checklist & Implementation Details

1. **Always-available, cheap native per-update timings:**
   - Hooking at runtime after the game loop has started is unsafe (patching executable thunks while the game thread executes them), so `host_cost::install_if_enabled` always chains the 6 MinHook detours at start-up behind `ACTIVE: AtomicBool` (`ON || TELEMETRY_ON`).
   - Off = one `Ordering::Relaxed` atomic load per call, zero `Instant::now()` calls, zero ring writes. On = lock-free seqlock write into a 512-row ring; C# drains into a preallocated `NativeTelemetryRow[512]` buffer (0 B/frame).
2. **Unity-side per-display-frame breakdown (600-frame ring):**
   - Splits main-thread work into `GameHost`, `World (3D)` (`StateView3D`), `Effects`, `Pose & Cloth`, `Cameras`, `UI (Toolkit)` (PlayerLoop bracket around `UIElementsUpdatePanels`), `Mods (Lua)` (total + per-mod breakdown via `TelemetryProbe.ReportMod`), `Render Record` (PlayerLoop bracket around `FinishFrameRendering`), `Other Main` (residual), and `Waits / Sleep` (`Gfx.WaitForPresentOnGfxThread` + `WaitForTargetFPS`), plus `Render Thread` (`ProfilerRecorder`) and `GPU` (`FrameTimingManager`, reported as `n/a` / empty CSV cell when unavailable — never `0`).
   - Reuses `TickMeter` for ticks/s rate against `30 * speed` and reuses existing `BenchProbe` regions.
3. **Frame Telemetry panel (`Shift+F9` & Debug Launcher `~`):**
   - Chose a dedicated key `Shift+F9` + Debug Launcher entry so `F9` (`FpsOverlay`) remains completely untouched and lightweight.
   - Verdict line at top: `game ticks/s … (expected 30 at ×1) · game-thread busy …% · missed deadlines …/s · display … fps · main work … ms`.
   - Stacked bar chart per display frame (600-frame ring, color legend, guide lines at 6.25 / 10 / 16.7 ms) + 30 Hz game-thread lane underneath (update, game render, boundary, flip, sleep; bars crossing `33.33 ms / speed` drawn in red).
   - Stats columns (`Last`, `Mean`, `P95`, `P99`, `Max`) over `0.5s` / `2s` / `10s` windows, hover/click freeze inspection, pause/resume (`Shift+P`), draggable title bar with persisted position (`TelemetryPanelX`/`Y`), Classic and Remastered looks, mouse/keyboard/gamepad (`LB+RB` focus), scaled by `DevPanelScale`.
4. **CSV export & Bug report integration:**
   - Panel `Export CSV` button (`Shift+E`) and `--telemetry-csv=PATH` write unified RFC-4180 CSV (`display`, `game`, and `mod` rows).
   - Bug reports (`report.md` and `snapshot.txt`) include a `## Game thread` / `== GameThread ==` summary block right next to `## Frame times` (`PauseInfo.cs` / `BugReports.cs`).
5. **Owner's ×1 question answered below (§3).**
6. **Fail-first tests & panel cost measurement (§4–§5).**

---

## 3. Answering the Owner's Question: Is "Slow Motion at ×1" Real?

Measured on **`x-left` (`--exclusive`, Vulkan GPU)** at `×1` speed (6 s steady-state window per scene after 2 s settle, developer saves only, run stamp `20261216-052027-292317`):

> GPU during the run: others 0.5% on average, 1.1% at most (05:20:33 gnome-shell:1.1), over 23 samples; GPU busy 53% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 29% at most

### Game Thread (30 Hz Native Loop at ×1; Deadline = 33.33 ms)

| Scene (devsave) | Map | Ticks/s (exp 30) | Updates/s (tk/upd) | Busy % | Missed/s | `game_frame` mean / p95 / max (ms) | `updateFFX` mean / p95 (ms) | `game_render` mean / p95 (ms) | `boundary` / `flip` / `sleep` mean (ms) | `CanSpeedUp` yes/no |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Besaid field (`devsave 7`) | `/map/bsil/bsil00/` | **30.0** | 30.0 (1.00) | 50% | 0.0 | 16.63 / 20.00 / 21.93 | 9.08 / 11.67 | 6.87 / 8.28 | 0.43 / 0.01 / 16.75 | 180 / 0 |
| **Baaj (`devsave 1`)** | `/map/bjyt/bjyt02/` | **30.0** | **20.7 (1.44)** | **100%** | **19.0** | **48.32 / 61.96 / 65.76** | 14.53 / 20.09 | **33.17 / 42.87** | 0.30 / 0.00 / **0.04** | 124 / 0 |
| **Kilika woods (`devsave 15`)** | `/map/klyt/klyt00/` | **30.0** | 30.0 (1.00) | 57% | 0.0 | 18.98 / 24.19 / 28.05 | 8.64 / 12.39 | 9.73 / 12.57 | 0.38 / 0.01 / 14.38 | **0 / 177** |
| Besaid battle (`devsave 7`, `3,0,0`) | `/btlmap/cdsp/cdsp00_a/` | **30.0** | 30.0 (1.00) | 50% | 0.2 | 16.76 / 23.11 / 35.97 | 12.05 / 16.57 | 3.96 / 10.22 | 0.53 / 0.01 / 16.63 | 180 / 0 |
| Besaid cutscene (`devsave 6`) | `/map/bsil/bsil00/` | **30.0** | 29.9 (1.00) | 66% | 0.0 | 22.14 / 26.98 / 29.29 | 11.85 / 16.11 | 9.52 / 11.24 | 0.57 / 0.00 / 11.26 | 179 / 0 |

### Unity Display Loop (600-frame CSV Breakdown, mean / p95 ms)

| Scene | Display FPS | Main Work | Render Thread | GPU | GameHost | World | Effects | Pose | UI | Mods | Render Rec | Other | Waits |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Besaid field (`s7`) | 158 | 3.91 / 6.41 | 1.20 / 1.67 | 4.47 / 5.80 | 0.09 / 0.31 | 0.17 / 0.23 | 0.40 / 2.41 | 0.32 / 0.59 | 0.14 / 0.18 | 0.00 / 0.00 | 1.48 / 1.81 | 1.63 / 4.11 | 2.41 / 3.47 |
| Baaj (`s1`) | 152 | 3.57 / 9.15 | 1.13 / 1.51 | 4.21 / 5.11 | 0.08 / 0.35 | 0.09 / 0.12 | 0.71 / 5.68 | 0.24 / 0.41 | 0.14 / 0.18 | 0.00 / 0.00 | 1.36 / 1.66 | 1.60 / 7.09 | 3.03 / 3.88 |
| Kilika woods (`s15`) | 149 | 4.82 / 8.31 | 1.34 / 2.09 | 4.71 / 5.76 | 0.10 / 0.32 | 0.09 / 0.12 | 0.67 / 3.43 | 0.33 / 0.90 | 0.14 / 0.19 | 0.00 / 0.00 | 1.36 / 1.69 | 2.67 / 6.06 | 1.86 / 3.06 |
| Besaid battle (`s7`) | 158 | 3.19 / 4.74 | 0.89 / 1.20 | 3.13 / 3.26 | 0.09 / 0.31 | 0.06 / 0.07 | 0.22 / 0.90 | 0.27 / 0.61 | 0.17 / 0.26 | 0.01 / 0.01 | 1.25 / 1.56 | 1.21 / 2.85 | 3.16 / 3.91 |
| Besaid cutscene (`s6`) | 153 | 3.97 / 8.21 | 1.05 / 1.50 | 4.60 / 5.72 | 0.11 / 0.39 | 0.18 / 0.25 | 0.80 / 4.79 | 0.21 / 0.40 | 0.16 / 0.22 | 0.00 / 0.01 | 1.17 / 1.51 | 2.05 / 6.31 | 2.58 / 3.79 |

### Verdict: Is "Slow Motion at ×1" Real?

**Partially real, room- and CPU-dependent — and the bottleneck is entirely on the native 30 Hz game thread, NOT Unity's display loop (which runs at 149–158 fps with 3.2–4.8 ms main-thread work).**

1. **In normal scenes on fast hardware (`x-left`), there is NO global ×1 slow-down:** Besaid field, Kilika woods, Besaid battle, and the Besaid arrival cutscene all hold **30.0 ticks/s (1.00 tk/upd)** at 50–66% game-thread utilization with 0 missed deadlines (except 1 single-frame 35.97 ms spike in battle).
2. **In VFX-heavy rooms (Baaj `bjyt02`, `devsave 1`), the game thread IS 100% saturated at ×1:**
   - `game_frame` averages **48.32 ms** (p95 **61.96 ms**, max **65.76 ms**, sleep **0.04 ms**) — **92% of updates (19.0/s) miss the 33.33 ms deadline**.
   - **Where the time goes:** `game_render` (the original game's own `PhyreScene_DrawMostVFX` + draw recording on the null back end, since N3's `--skip-vfx-draw` is still off by default) consumes **33.17 ms/update (69% of the entire game frame)**, plus `14.53 ms` in `updateFFX`.
   - Because `Sg_CanSpeedUp` allows catch-up (`124/0`), logic time folds ticks (`1.44 tk/upd`) to hold 30.0 ticks/s on paper, **but the visual pose/snapshot cadence drops to 20.7 updates/s** while Unity renders 152 fps — producing a noticeably choppy/sluggish feel at ×1.
3. **In `Sg_CanSpeedUp`-refusal rooms (Kilika woods `0/177`, plus Sin `sins02`, Gagazet, Guadosalam, Mushroom Rock, Sanubia, Besaid beach path):**
   - Kilika woods already reaches `18.98` ms mean / `28.05` ms max (57% busy, only 5.3 ms of headroom) on `x-left`'s fast Ryzen.
   - Whenever a slower CPU, background load, or heavier VFX burst pushes `game_frame` past 33.33 ms in a refusal room, `Sg_CanSpeedUp` refuses tick-folding (`1 tk/upd` forced) and the game runs in **genuine slow motion (< 30 ticks/s)**.

### Recommended Follow-Up Lane (Not Fixed Here)

- **Enable N3's `--skip-vfx-draw` by default** after resolving the spell-battle lockstep determinism issue noted in `docs/performance.md` (this alone cuts Baaj `game_render` from ~33 ms to ~13 ms, bringing Baaj under 33.3 ms and back to 30.0 updates/s), and trim remaining `game_render` / `updateFFX` null-backend overhead to increase headroom in `CanSpeedUp`-refusal rooms.

---

## 4. Panel Cost Measurement (Closed vs Open, `x-left --exclusive`)

Measured on `x-left` (`--exclusive`, `devsave 7` Besaid field, 6 s CLOSED then 6 s OPEN, stamp `20261216-052137-327585`):

> GPU during the run: others 0.6% on average, 1.0% at most (05:22:13 gnome-shell:1.0), over 12 samples; GPU busy 50% on average; shader clock 800-1360 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 24% at most

| Mode | Frames | Main Work mean / p95 / p99 (ms) | Render Thread mean / p95 (ms) | GPU mean / p95 (ms) |
|---|---:|---:|---:|---:|
| **Panel CLOSED** | 956 | 4.234 / 7.538 / 8.572 | 1.260 / 1.749 | 5.436 / 5.820 |
| **Panel OPEN** | 953 | 4.422 / 7.203 / 9.236 | 1.361 / 1.870 | 5.483 / 5.923 |
| **Delta (OPEN − CLOSED)** | — | **+0.188** / −0.335 / +0.664 | +0.101 / +0.121 | +0.047 / +0.103 |

- Panel's own `Update` + `DrawPlot` self-EMA: **`0.081 ms`** (≤ 0.1 ms target).
- Total end-to-end OPEN − CLOSED main-thread delta (including active `ProfilerRecorder`s, PlayerLoop brackets, native ring drain, and UI Toolkit layout/composite of the panel): **`+0.188 ms`** (p95 slightly lower due to scene variance; within guide tolerance per `docs/lanes/RULES.md`).

---

## 5. Verification & Test Counts

- **Native (Rust):**
  - `tools/native.sh clippy` — clean (0 warnings).
  - `tools/native.sh test linux` — all crates passed 100% (including 8/8 `host_cost` unit tests written fail-first: ring wrap, disabled = no recording, pause-hold subtraction, overflow drain).
  - `tools/native.sh build linux` & `tools/native.sh install-unity linux` — succeeded; verified `ffxu_telemetry_set_enabled`, `ffxu_telemetry_is_enabled`, `ffxu_telemetry_read` exported via `nm -D`.
- **Unity Compile & EditMode:**
  - `tools/unity.sh check` — 0 errors.
  - Brief EditMode filter (`Telemetry|FrameTime|FpsHud|TickMeter|BenchSamples|HostCost|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`): **327/327 passed, 0 failed** (including fail-first `FrameTelemetryTests` covering ring wrap, percentiles, RFC-4180 CSV export, missed-deadline rules at ×1/×2/×4, telemetry-off 0 B/frame & hook-off invariants, `## Game thread` report block, and panel open/close NativeArray lifecycle with 0 leaks).
  - Full EditMode suite (`tools/unity.sh test EditMode`): 5026 total, 4982 passed, 43 skipped, 1 initial failure (`FpsTicksCardTests.ThePollAndClickToMoveAskTheCardFirst` caused by combining two `ClaimsPress` checks on one line) — fixed in `28406406b` and re-verified (`FpsTicksCardTests|FrameTelemetryTests`: **100% passed, 0 failed, 0 NativeArray leaks**).
- **Standalone Player Build:**
  - `tools/unity.sh build linux64` — `Succeeded (0 errors)` at `28406406b`.
- **Live `x-left` Runs (Developer Saves Only, 0 exception/error lines in `log-scan`):**
  1. `20261216-052027-292317` (`--exclusive`, `--selftest-telemetry=x1`, devsave 7 / 1 / 15 / 7 battle `3,0,0` / 6): **PASS**, exit 0, 5 CSVs exported (`724–780` rows each).
  2. `20261216-052137-327585` (`--exclusive`, `--selftest-telemetry=cost`, devsave 7): **PASS**, exit 0.
  3. `20261216-052257-361637` (`--selftest-telemetry=shots`, devsave 7 field + battle `3,0,0`): **PASS**, exit 0, 4 stills (`1861×1024`) + CSV (`telemetry_2026-12-16_052310_bsil00.csv`, 332 rows) verified visually.

---

## 6. Stills & Artifacts Kept in `.scratch/`

All remote run folders on `x-left` and `x-boss` were cleaned (`clean --all`). Local files kept in `.scratch/` (untracked, not committed):
- **Panel stills (inspected visually; Remastered teal-slate and Classic FFX navy, crisp & unclipped):**
  - `.scratch/frame-telemetry/stills/field-remastered.png`
  - `.scratch/frame-telemetry/stills/field-classic.png`
  - `.scratch/frame-telemetry/stills/battle-remastered.png`
  - `.scratch/frame-telemetry/stills/battle-classic.png`
- **×1 per-scene telemetry CSVs (600 display frames + 124–180 game updates each):**
  - `.scratch/frame-telemetry/x1-csvs/besaid-field-s7.csv`
  - `.scratch/frame-telemetry/x1-csvs/baaj-s1.csv`
  - `.scratch/frame-telemetry/x1-csvs/kilika-woods-s15.csv`
  - `.scratch/frame-telemetry/x1-csvs/besaid-battle-s7.csv`
  - `.scratch/frame-telemetry/x1-csvs/cutscene-besaid-s6.csv`
- **Cited `x-left` run logs & GPU-others logs:**
  - `.scratch/xleft/20261216-052027-292317.log` (+ `.gpu-others.txt`)
  - `.scratch/xleft/20261216-052137-327585.log` (+ `.gpu-others.txt`)
  - `.scratch/xleft/20261216-052257-361637.log` (+ `.gpu-others.txt`)
