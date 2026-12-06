ready 363daa66

# B123 menu-open: report

The Esc menu's first open went from 13.9-33.3 ms of the menu's own cost to a median of about 2 ms; the stutter
is gone. The lead ruled (04:2x) to stop at that and not chase the 1 ms x-left gate further (cost budgets are guides).

## What made the open slow

Bisected with `--selftest-pc-menu-bench --devsave=7 --pc-menu-alloc-trace` on x-left `--exclusive`, progress builds:

| build | cold open, menu's own share | where it went (open frame) |
|---|---|---|
| 015 (838ac18) | 2.59 ms | no repaint spike |
| 024 (47c9565) | 0.71 ms (pass) | none |
| 040 (a5d6815) | 16.45 ms | UIElementsRepaintPanels 8.80, LateUpdate scripts 7.70 |
| 060 | 13.51 ms | repaint 10.19; frame +1 LateUpdate 4.93 |
| 075 (e34d5e8f) | 13.90 ms | repaint 10.49, LateUpdate scripts 3.60 |

**Cause: `Ui.KeepMenuAbove`** (display-saves, 66ed5e79/ede4ce37, first in build 025). Whenever anything was added
to the UI root after the Esc menu's layer (the boot curtain, which `OpeningView` brought to the front every frame;
battle pops; target marks; the bug-report layer; dev panels), it moved the menu's layer back to the front. That layer
holds every page of the menu, Settings included (pages are hidden by translate, not display:none), and a moved
subtree's render data is rebuilt in the next repaint: 9-11 ms of `UIElementsRepaintPanels` plus 3-8 ms of scripts,
all in the open frame.

Second, smaller piece: the boot warm-up precompiles the open path's methods (`PcMenuJit`) by name only, so callees
added later (B81's sound hold `AudioPause`/`AudioPauseHolds`/`PauseHolds`, the backdrop's glass hand-over,
`MapBackdrop.Off`) were compiled on the first Escape: open call 0.7-1.0 ms and first tick 0.4-0.5 ms cold, against
0.3 and 0.02 warm.

## The fix (commits on lane/menu-open)

- **93c141f6** `UiOrder`: the root has two tiers. Front layers (Esc menu, its Saves page and toast, the boot curtain,
  the bug report, the F12/F9 dev panels, the Atel view, room graph, debug launcher, test helper, operations menu) are
  marked where they are built and never moved for order's sake. Anything else that lands after the menu is a
  latecomer, and `UiOrder.Settle` puts it behind the menu (only that small element's render data is rebuilt).
  `KeepMenuAbove` now settles instead of moving the menu. `UiOrder.Forward` replaces every unconditional
  `BringToFront()` (the curtain's per-frame one included) and moves nothing when the layer is already last. This covers
  every panel that opens the same way: all `root.Add` + `BringToFront` call sites in the runtime UI.
  Rule test `NoRuntimeCodeMovesALayerUnconditionally` fails on any new `BringToFront()`/`SendToBack()` outside
  `UiOrder` without an `order:` reason on the line.
- **dd2edb0a** `PcMenuJit` compiles the open path's small types whole (nested types included), so a callee added
  later is covered: 116 methods in 10.4 ms at boot. Cold first tick 0.47 → 0.04 ms (x-left).
- **a8f85ef5**, **becb911f** bench: per-open `_threads` line (main thread less its waits, render thread, GPU, from
  the profiler), `--pc-menu-gate-ms=N`, the `ffx selftest: PASS|FAIL` line, `--pc-menu-ui-scale=S` and
  `--pc-menu-window=WxH` (change before the cold open), the still's kept/drawn size logged.
- **dd9c8663** release check (below) and `docs/dev-tools.md`.

## Bench, before and after

Menu's own share of the open (`menu_ms`: worse of the two open frames less the 60-frame baseline and the pause edge,
the rail's map still left out). Thread figures are the open frame (+0); the `_threads` line was added in this lane,
so the "before" columns have the frame total only.

**x-left `--exclusive` (RX 5700 XT, 1920x1080)**

| | before (075) | after (final code, 5 runs) |
|---|---|---|
| cold menu_ms | 13.90 | 2.19 2.33 2.33 2.40 -11.44 (median 2.33) |
| cold frame0 | 18.27 | mean 6.90, p95 7.80, p99 7.89 |
| cold main work / render / GPU | - | 6.89 (p95 7.79, p99 7.88) / 1.13 (1.30, 1.32) / 3.65 (4.05, 4.05) |
| warm menu_ms | 0.19 | 1.27 3.57 1.17 -0.02 -12.10 (median 1.17) |
| warm frame0 | 5.26 | mean 5.88, p95 7.24, p99 7.47 |
| warm main work / render / GPU | - | 5.87 (7.24, 7.46) / 0.93 (1.13, 1.18) / 3.10 (3.98, 4.02) |

Gate at 1 ms: cold 1/5, warm 2/5 (the negative values are runs whose pause edge was large). Not rerun for passes.

**x-boss hidden (Radeon 8060S, 1280x720)**

| | before (f6ded59e, 3 runs) | after (5 runs) |
|---|---|---|
| cold menu_ms | 18.76 33.30 13.90 | 2.22 2.89 -1.14 3.23 2.05 (median 2.22) |
| cold frame0 | mean 25.34 | mean 5.21, p95 5.96, p99 6.00 |
| cold main work / render / GPU | - | 5.20 (5.95, 5.98) / 0.69 (0.86, 0.87) / 0.94 (0.96, 0.96) |
| warm menu_ms | 1.73 2.78 -0.53 | 1.39 5.59 -1.97 1.98 1.22 (median 1.39) |
| warm main work / render / GPU | - | 5.02 (7.58, 8.22) / 0.57 (0.77, 0.81) / 0.90 (1.52, 1.63) |

**Boot and room load** (Besaid map in / room load hold), no slower: x-boss 4.91 s / 678 ms before, 4.53 s / 331 ms
after; x-left 7.19 s / 1343 ms (075) before, 6.28 s / 547 ms after. The warm-up added 10 ms (the precompile).

## Release check

`tools/release.sh` runs `menu-open|x-boss|--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus
--pc-menu-gate-ms=6` beside the walk check: about 20 s in parallel, so it adds nothing to the release's time. 6 ms
of the menu's own share sits above x-boss's noise (after: max 5.6) and far under the regression it is there for
(14-33 ms). Dry run lists it.

## Tests and checks

- `tools/unity.sh check`: FFXU compile ok (final, after the last ffxu-dev merge too).
- `tools/unity.sh test EditMode 'UiOrderTests|PcMenuTests|PauseInfoTests|GameUiTests|PcSettingsTests|MessageTextTests'`:
  99/99 passed. New: `UiOrderTests` (6 tests: latecomer goes behind and the menu never moves, KeepMenuAbove moves
  windows not the menu, Forward moves nothing on top, nothing before the menu moves, open-path callees compiled
  ahead, no unconditional BringToFront/SendToBack in runtime code).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, mean RGB 9.354 / 6.897 / 6.667.
- Run folders on x-left and x-boss removed.

## Follow-ups (numbers for the next lane)

1. **Map still's first draw on a cold open.** Frame +1 of a cold open still pays the rail's map still: 3.3-5.0 ms
   on x-boss, 6.8-8.3 ms on x-left, against 0.6-0.9 warm. Not a size mismatch: `MapView.KeepStill` keeps it at
   228x136 and the open draws 228x136. Likely the first draw into the still targets in a paused/menu frame
   (shaders/targets first used there); `KeepStill` runs, but its draw does not warm whatever the open's draw hits.
   The gate subtracts it; a player feels it.
2. **First open after a UI-scale change**: still kept at 272x164, drawn at 220x102 (the estimate in
   `PauseInfoView.StillSize` before layout differs from the laid-out frame): a redraw at open, 1.1 ms here.
3. **First open after a window change** (1280x720 → 1600x900 on x-boss): cold frame0 17.2 ms (main work 17.2,
   render 0.55, GPU 1.18), against about 6 normally. Likely `PcMenuBackdrop`'s capture texture reallocated in the
   capture pass (`Prepare` at the new size) plus the panel's relayout; prepare it on closed frames when the size
   changes.
4. x-boss hidden runs vary by several ms even warm (one warm run 5.6, one 7.8 ms); judge the 1 ms gate on x-left.

## Leftovers in .scratch/menu-open

bench.sh, bisect.sh, summary.py (bench helpers); chain-5.sh/status and its logs (check, test, build, sweep);
runs/ (35 player logs, before/after/bisect, about 6 MB). Nothing else.
