ready 061319e06
# B280 ui-scale-2 report

Branch lane/ui-scale-2 from b723761eb. ffxu-dev was merged three times (last at a065dc3c8), with both sides kept: B282
subtitle size, B285/B286, and B287's LoadingScreen Tick.
Review: REVIEW.md (Opus high). Items 2-7 and 9-11 are fixed, item 12 goes to the owner check below, and item 8 is noted.

## Range rule (`InterfaceScale`)
- **Top: what fits.** `FitPanel(w, h) / 0.8`. That is 162% on every landscape window (the panel scales with the
  screen, Expand) and 121% at 9:16. B273's "400% (fits at …)" label is gone.
- **Floor: body text (22 panel units) at 7 physical pixels.** That gives 40% at 1280×720, 27% at 1920×1080, 20% at
  3440×1440, 14% at 3840×2160 and 36% at 1080×1920, so a bigger window goes smaller.
- **Stops:** 1% below 20%, 2% to 50%, 5% to 100% and 10% above, with the window's floor and top as the ends. The
  slider is log-scaled.
- **Stored setting:** clamped once on load to 5%-162% (B273's 400% loads as 162%; 0 or NaN loads as 100%). Each
  window draws it held to its own range (`Shown`), and the row shows what is drawn.

## Views
- **One function** gives the panel scale, `InterfaceScale.Panel` (0.8 × the setting shown). `Ui`, the Skip FMV and
  Skip Tutorial buttons, the loading screen, the save-page preview and the bug report all read it.
- **Class fix, `ScaledBox`:** boxes sized in window percent now follow the scale. Below 100% a box keeps its 100% size
  in panel units, so the whole view shrinks as one. Above 100% it grows with its rows, up to ~96% of the window.
  - Users: the Esc menu shell (`PauseView.FitShell`, which replaces B273's fixed `LargeShellAbove` 0.85 and so works
    in portrait), the Operations, debug launcher and test helper boxes, the battle status line, and the dialogue
    box's 68% width cap.
- **Loading screen:** follows the scale down, but stops at panel scale 1. Its list fills 484 of 504 units there and
  would clip above it.
- **Unscaled on purpose:**
  - The dev overlays F9/F12/FPS, which have their own `DevPanelScale` setting.
  - The state overlay.
  - The movie view, which is a picture, not UI.
  - The setup flow, which runs on first run, before settings exist.
  - Mod panels, which mods place in their own units.
- **Per-window class: proposal only, nothing built.** A setting already gives the same share of the window at every
  landscape size, because the panel scales with the screen. Only the floor and top differ per window, and those
  follow the window automatically. So a per-window setting would only matter for users who want different shares on
  different monitors. If it is wanted, the proposal is to store one value per aspect class (landscape/portrait),
  keyed by `InterfaceScale.Width/Height` > 1. The contact sheets show the 100% share is the same at all four
  landscape sizes.

## Pictures (`.scratch/ui-scale-2/sheets/`)
- Sheets: esc-menu, settings-interface, battle, battle-target, dialogue and triangle-menu. Each shows 1280×720,
  1920×1080, 3440×1440, 3840×2160 and 1080×1920 at min/100/max.
- Taken on x-boss: 45/45 shots (shots.sh, exit 0).
- Every view lays out with no overlap. At the 4K floor (14%), body text is about 7 px and stays crisp.

## Tests
- Filter: `InterfaceScale|OptionsPanel|UserSettings|SkipFmv|SkipTutorial|PcSettings|PcMenu|SubtitleScale|
  LoadingScreen|LoadingView`. Result on HEAD 061319e06 after the last merge: 175/175. `tools/unity.sh check`: compile ok.
- Mutation check (mutations.md): every new test fails without its change.
  - A (400% range, the drag doesn't write, Reset does nothing, boxes ignore the setting): 10 fail.
  - B (one 5% grid, no fit top): 15 fail.
  - C (B273's fixed 30% floor): 14 fail.
  - D (a held drag writes each stop, a lost release is ignored, the loading screen is uncapped, the move reads panel
    units): 4 fail.
  - E (a rest never applies, closing the menu leaves the drag held): 2 fail.

## Cost (x-left, RX 5700 XT, 1920×1080, `--selftest-pc-menu-bench --exclusive`, player d68676ae4)
- **Why the drag doesn't apply every stop live.** A probe measured one panel-scale change as a relayout of the whole
  panel: ~34 ms of UI Toolkit work with every view hidden (4,429 elements) and ~49-50 ms with the Esc menu up. That
  is Unity's own `UIElementsUpdatePanels`, so applying every stop as the pointer passed it was a hitch per stop. The
  review measured that at p95 92 ms and +36.7 MB.
- **Design:** a held drag shows each stop for free (the knob and the value) and applies the size after a 0.2 s rest
  or on release. Keys, pad and wheel apply each stop at once.

The bench drags from the floor (28%) to 162%, 29 stops. Times are work ms. "Heap growth" is the managed heap growth
over the bench window.

| Phase | What it does | Mean | p95 | p99 | Max | Heap growth | GC |
|---|---|---|---|---|---|---|---|
| drag_each_frame | press held, one stop per frame | 4.08 | 4.36 | 4.67 | 5.60 | 4 KB / 59 frames | 0 |
| drag_rest | 4 stops × 90 frames | 4.20 | 4.32 | 20.5 | 62.1 | +3.8 MB | 0 |
| drag_hold | button held, no move | 3.34 | 3.57 | 4.26 | 6.06 | 0 B | 0 |
| idle_warm (Esc menu open) | — | — | — | — | — | 0 B (ui 0.029 ms) | 0 |

- drag_rest's spikes are the 4 intended relayouts, one per rest. The +3.8 MB is in `UI_Toolkit_panels` (Unity's
  relayout).
- Holding or dragging allocates nothing per frame.
- Render thread mean is 1.14-1.21 ms and GPU mean 2.96-3.32 ms across the phases.
- **The bench exits 1** on its old `open_cold`/`open_warm` gates, menu_ms > 1.0 (3.99 / 2.86 ms). Those gates also
  failed before this lane, at b723761eb. They are not caused by this lane, and `open_scaled` passes.
- The bench restores the user's saved setting afterwards.

## Sweep
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale-2 tools/xleft.sh sweep 7 15 27` on x-left: 3/3 self-checks PASS, 3
exact map/update matches, median / worst mean RGB difference 6.886 / 9.259.

## Owner check
Settings › Interface › Interface scale:
1. Drag the slider. The knob and the % follow each stop, and the menu takes the size when you pause on a stop for
   0.2 s or let go. It never swings between two stops.
2. Left/Right, the pad's d-pad and the mouse wheel step one stop at a time: 1% below 20%, 2% to 50%, 5% to 100%,
   10% above. The size applies at once.
3. The "100%" button resets to 100%. Enter or the pad's South on the row also resets to 100%. If that is not wanted,
   say so and it becomes a no-op.
4. The top is 162% in landscape and 121% in portrait, with no "fits at" label.
5. The floor gets smaller on a bigger window: 27% at 1080p, 14% at 4K. Check the text is still readable to you.
6. In a portrait window (e.g. 1080×1920), open the Esc menu at the top size. The shell fits the window.
7. An old settings file at 400% loads as 162%.
