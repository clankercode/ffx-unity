ready bf21eafc

# B140

**Causes.** (1) x-boss hidden runs have a 400% CPU quota: throttled frames take 15-27 ms on 1.3-5.5 ms of CPU. (2) The quick save's toast frame refreshed a closed view (1.6-1.8 ms) and re-decoded its thumbnail (1.4-1.7 ms). (3) x-left: managed allocations (PNG, log-tail strings) caused a collection in all 10 windowed runs (worst 25.2 ms). (4) First report of a run: JIT of generic `Wait<T>` (6-7 ms); first capture wait (5-10 ms).

**Fix.** Kept thumbnail pixels; refresh only while open; `KeptPng` and `LogTail` (unmanaged) keep a report off the managed heap, same files (parity test); `WarmWaits()` and a first capture at boot. Content unchanged.

**The hold** (measurement only): the run group's `cpu.pressure` stall in the frame, capped at frame time less the main thread's own CPU time, so the adjusted figure is never below the CPU the thread used. Under 1 ms it stays in; raw printed beside (`raw_longest_ms`, `box_hold_ms`).

**Runs** (`raw/hold-out/adjusted/gate`, `mean/p95`, ms): raw = profiler's longest frame key-to-toast; gate = largest without its hold (limit 18).

- x-boss hidden, 10 runs: k01 6.10/0/6.10/6.10 3.47/5.41; k02 11.73/1.05/10.68/10.68 4.21/10.68; k03 6.84/0/6.84/6.84 2.41/4.35; k04 6.86/0/6.86/6.86 2.54/4.74; k05 9.49/5.14/4.35/5.68 2.23/4.44; k06 20.20/18.31/1.89/5.36 2.38/5.29; k07 15.45/10.33/5.12/5.12 2.31/4.76; k08 11.31/0/11.31/11.31 2.42/4.64; k09 26.72/16.41/10.31/10.31 2.67/5.54; k10 15.23/12.12/3.11/5.08 1.95/4.88.
- x-left windowed `--exclusive` (nothing subtracted): v01 7.97 4.29/6.47; v02 8.73 4.34/6.30; v03 10.10 4.35/6.70; v04 8.98 4.34/7.43; v05 9.81 4.45/6.87.

Without the adjustment k06 and k09 fail; the other eight pass raw. k08 +8 (11.31 ms, 3.08 ms CPU; a quota period ended in it) is counted in full: no stall was read in it.

**Before**: x-boss 12 runs 8.2-23.9 (four over 18; heavy frames on 1.5-4.1 ms of CPU: holds); x-left 10 runs 10.6-25.2 with a collection each (after: none, 1.15 MB per report, was 4.5-7.3). Key frame 6.7-8.4, now 5.0-5.7 ms.

**Checks:** `unity.sh check` ok; touched EditMode 75/75; full EditMode 2016/2026 passed, 0 failed, 10 skipped; report gate 15/15; walk check 15/15.

**Not clean.** k02's bench FAILs `open_cold menu_ms=6.15>6.0`, a menu-open gate, left as measured.

**Files.** `Saves/SaveThumbnail.cs`, `UI/AnywhereLoadView.cs`, `UI/PauseInfo.cs`, `UI/PauseInfoView.cs`, `UI/PauseView.cs`, `UI/PcMenuMeasurements.cs`, `Debug/BugReports.cs`, `SelfTests/PcMenuBench.cs`, tests `SaveThumbnailFrozenTests` (new), `PauseInfoTests`, `UiHitchesTests`, `docs/dev-tools.md`.

**Follow-ups:** k02 +17 does 10.7 ms of own work (late-update 4.3, URP render 5.1); x-left's save-toast frame (+23/+24) 7.4-10.1 ms; hidden runs share a 400% quota (B105).

**Left in `.scratch/bugreport-frame/`:** 14 MB: logs of rounds t, c, s, y, g, h, k, v, tests, builds; scripts.
