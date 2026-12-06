review menu-open: land with follow-ups
9ae7e603

# B123 menu-open: independent review

Reviewed branch `lane/menu-open` from `363daa66`, merged `ffxu-dev` (`25e5b223`, rebuilt native with `ffxu_item_icon`) cleanly at `9ae7e603`.

## Findings and fixes

- **High — `NameEntry` ping-pong & battle overlays above `BugReports`/toasts** (`Ui.cs:523`, `BattleHudView.cs:142`, `BattleMenuView.cs:478`, `BugReports.cs:629`, `UiOrder.cs`, `UiOrderTests.cs`) — **fixed in `e1680782`**:
  - `Ui.LateUpdate` called `UiOrder.Forward(NameEntry.Layer)` every frame while `NameEntry.Open`, moving NameEntry above toasts, `BugReports`, and dev panels, and ping-ponging it against `KeepMenuAbove` (`Settle(Pause.Layer)`) twice per frame when paused. Changed to `UiOrder.Settle(NameEntry.Layer)`.
  - Battle damage pops (`ui-pop`) and target marks (`target-mark`) were added directly to `root` after the front tier, drawing over `BugReports` (Insert) and toasts in battle before Esc opened. Added `UiOrder.AddUnderFront` / `PlaceUnderFront`, `UiOrder.Settle(menu)` in `BugReports.Show()`, a single `UiOrder.FrontNames` table (with `name = "saves-layer"` on `AnywhereLoadView`), and tightened `NoRuntimeCodeMovesALayerUnconditionally` to also catch `PlaceInFront`/`PlaceBehind` and bare calls.
  - Audited remaining layers (toasts, Saves + confirm prompts, F12 `sortingOrder` 40–42, F9/DebugLauncher/RoomGraph/AtelView/TestHelper, `OpeningView` curtain, Shop, ModWindows, `PcMenuBackdrop`): all stay in order.
- **High — negative `menu_ms` (`-11.44 ms`) and false passes in `PcMenuBench.cs:119-129`** — **fixed in `f03860eb`**:
  - A single GC/OS spike on the one `pause_edge` sample inflated `pause_edge_ms` to 13.99–18.57 ms (`final-left-5.log`, `a4-boss-win.log`), giving `open_cold`/`open_warm` phantom negative credits (hiding a 17.18 ms cold open as `-3.46 ms`, `gate=pass`). Now samples `pause_edge` 5 times and uses the median (plus 60-frame median baseline) and names failing gates in `ffx selftest: FAIL (pc-menu-bench: ...)`.
- **Medium — IL2CPP safety in `PcMenuJit.cs:45-56`** — **fixed in `5d233bba`**:
  - Verified precompile runs once during boot (`frame 17`, under `opening` curtain and `titl00` load hold, 9.9–12.2 ms, never invokes game logic, 0 per-frame allocs). Guarded `Prepare()` with `#if ENABLE_IL2CPP` so AOT builds skip the 116-method reflection/`GetFunctionPointer` walk (`Assets/link.xml` already preserves `FFXU.Runtime`/`FFXU.Interop`).
- **Medium — `menu-open` release check reliability on noisy/held x-boss** (`tools/release.sh`, `docs/dev-tools.md`) — **fixed in `3032e88c`**:
  - Updated stale comment, set `--timeout 120` for `menu-open`, added one retry on failure (~20 s, still inside x-left's checks), added `ffx pc-menu (pause_edge|open_cold|open_warm)` lines and inspection guidance to the release summary, and downgraded timing-only failures after retry to report-only `WARN` when x-boss is busy (1m load >= 16) or held by `ffx-multiplayer`. Synced `docs/dev-tools.md` (including `still=WxH`).

## Checks (at `9ae7e603`)

- `tools/unity.sh check`: `FFXU compile ok`
- `tools/unity.sh test EditMode 'UiOrderTests|PcMenuTests|PauseInfoTests|GameUiTests|PcSettingsTests|MessageTextTests'`: **101/101 passed** (0 failed, 0 skipped; +2 new `UiOrderTests`).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`
- `python3 -I tools/check-privacy.py`: `privacy: clean`
- **x-left `--exclusive` bench** (`--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --mute --pc-menu-alloc-trace`):
  - `GPU during the run: others 0.5% on average, 1.1% at most (04:56:19 gnome-shell:1.1), over 8 samples; GPU busy 47% on average; shader clock 800-1125 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 31% at most`
  - `ffx pc-menu: 116 open-path methods precompiled in 9.9 ms` (`warm after 17 frames`)
  - `ffx pc-menu pause_edge: frame0_ms=3.643 frame1_ms=3.477 baseline_ms=3.749 delta_ms=-0.106 samples=5 gate=reference` (`pause_edge_ms=0.000`)
  - `open_cold`: `frame0_ms=6.857 frame1_ms=8.544 baseline_ms=3.833 menu_ms=3.024 still_ms=5.604`; threads `work0_ms=6.852 work1_ms=8.225 render0_ms=1.201 render1_ms=1.346 gpu0_ms=1.917 gpu1_ms=1.904 still=332x198`
  - `open_warm`: `frame0_ms=6.021 frame1_ms=4.513 baseline_ms=3.744 menu_ms=2.278 still_ms=0.801`; threads `work0_ms=6.022 work1_ms=4.500 render0_ms=0.920 render1_ms=1.061 gpu0_ms=3.411 gpu1_ms=2.563 still=332x198`
  - `idle_cold` / `idle_warm`: PASS (`heap_growth_B=4096 / 0`, `gc=0`, `ui_ms_mean=0.025 / 0.027`). Open 1 ms gate: `FAIL (open_cold menu_ms=3.02>1.0; open_warm menu_ms=2.28>1.0)` (expected per lead's ruling not to chase 1 ms further).
- **x-boss hidden release check** (`--pc-menu-gate-ms=6`, 20 s): **PASS** (`pause_edge_ms=0.000`, `open_cold menu_ms=4.484`, `work0_ms=7.337 render0_ms=0.541 gpu0_ms=0.953`; `open_warm menu_ms=2.802`, `work0_ms=4.644 render0_ms=0.586 gpu0_ms=0.913`; `idle_cold`/`idle_warm` `heap_growth_B=0`).
- **`tools/xleft.sh sweep 7 15 27`**: **3/3 PASS**, exact map/update matches, mean RGB **9.273 / 6.905 / 6.669**.
- **x-left windowed layer-order screenshots** (kept in `.scratch/menu-open/review/`): `--selftest-menu-over` PASS in both Remastered and Classic (`*-menu-over-{choice,toast,saves}.png`: menu over choice, toast over menu, Saves over menu); `--selftest-bug-report` PASS over battle in Remastered (`bug-report-battle-remastered.png`: active `"34"` damage pop visibly dimmed behind Bug Report box) and over menu in Classic (`bug-report-menu-classic.png`).

## Follow-ups

1. Map still's first draw on cold open (5.6 ms on x-left, 4.2 ms on x-boss, subtracted from `menu_ms` but felt by players).
2. First open after UI-scale or window-size change (still size mismatch / backdrop reallocation, carried from `REPORT.md`).
3. Remaining ~2.3–3.0 ms x-left open delta vs the 1 ms bench gate (left open per lead's ruling).
