land
reviewed head 53ab2ca39

# Review of B388 sphere-grid-mouse

## Verdict & Merge

Merged `ffxu-dev` into `lane/sphere-grid-mouse` (`8151bb587`), audited the full diff against `upstream/ffx-rust` and the B388 brief, inspected all 11 lane screenshots plus 23 fresh review screenshots across 16:9, 21:9, and max UI scale in both looks, fixed 4 bugs with RED->GREEN tests in individual commits plus a steady-frame zero-allocation test, and verified compile, EditMode tests, live `--selftest-sphere-grid=mouse`, and the `x-left` 7/15/27 sweep.

## Audit Summary

1. **Game truth (`upstream/ffx-rust`):**
   - All actions route strictly through `SphereGridDriver` DirectInput scan taps (`Command -> Use -> target node` / `Command -> Move`); zero direct grid memory writes exist.
   - `abmap_special_effect` (`upstream/ffx-rust/crates/ffx-field/src/abmap.rs`) confirms Key Spheres `Special` 1..4 map to node glyph types `0x12`, `0x11`, `0x00`, `0x10` (matching `BoardKind.LockLevel`) and empty-node fill spheres `Special` 5..7 and 16..22 (`SPECIAL_PANELS`) are the exact 10 stat-creating spheres targeting `ty == 1` (excluding Clear `23`, Attribute `24`, Key `1..4`, warp `12..15`, and remote ability `8..11`).
   - `item_walk` confirms non-`0x20` spheres target `AbmapForNodeAndLinked` (standing or adjacent node). `abmap_select_node` + `abmap_select_homing` confirm Confirm in Browse homes onto the character's node when off-node and opens `CommandPanel` (`StepOpenCommandMenu` waits during `SelectHoming`).
   - Refused or cancelled actions (Esc, right-click, same-frame player key/pad, locked row, or non-selectable target) abort before confirming and leave grid state unchanged.
2. **Sweep halt & grouped previews:**
   - `PlanSweep(..., stopBeforeSkipped: true)` halts at `firstSkip.Usable[0]` (the route node immediately before the first skipped node) while preserving full-route `SphereNeeds` so short spheres stay highlighted red; `false` matches prior behavior.
   - Grouped stat sums (`SummarizeSweepLights` / `FormatSweepSummary`) match per-node `DisplayAmount` sums in HUD stat order followed by abilities; no `"+N more"` truncation remains.
   - `UserSettings.SphereGridStopBeforeSkip` saves/loads cleanly and now honors `--sphere-grid-stop-before-skip=on|off` at runtime too (fixed below).
3. **Mouse, keys, focus & hover:**
   - `Command` toolbar button (`focusable = false`) and `_panelBox` wheel stepping (`WheelEvent` with `evt.StopPropagation()`, never leaking to canvas zoom) emit paced taps through `SphereGridDriver`, never double-fire on rapid scroll or same-frame click+key (`playerActed` cancels before any tap), leave panel keys and gamepad unaffected, and style hover/disabled states cleanly in Remastered and Classic.
4. **Cost & allocations:**
   - All new inspector elements (`_inspSphereItems[8]`, `_inspSphereSeps[8]`, `_emptyFillButtons[12]`, `_stopBeforeSkipToggle`, `_btnCommand`) are pooled at construction. `CollectEmptyNodeFillSpheres` writes into a pre-allocated buffer.
   - Verified with `Allocations.Least`: 0 GC blocks allocated across 64 steady frames with long grouped sweep inspector, expanded empty-node fill section, or lock inspector open.

## Findings & Fixes (each with a RED -> GREEN test)

1. **Wrong Key Sphere fallback item IDs & empty-node glyph check (`a33aa0ae5`):**
   - *Finding:* `SphereGridView.SphereShortName` mapped fallback IDs `0x2053..0x2056` to `Lv. 1..4 Key` instead of FFX's actual `0x2051..0x2054` (`0x2055`/`0x2056` are HP/MP Spheres). Also `SphereGridPlanner.IsEmptyNodeInRange` checked `info.IsEmpty` without checking `info.Glyph == 0x01`, whereas `abmap_special_effect` strictly requires `ty == 1`.
   - *Fix:* Corrected `SphereShortName` fallbacks (`0x2051..0x2054` Key Spheres, `0x2055..0x205e` stat fill spheres) and required `info.Glyph == 0x01` in `IsEmptyNodeInRange`.
   - *Test (RED -> GREEN):* `SphereGridViewTests.KeySphereFallbackNamesMatchGameItemIdsAndEmptyFillRequiresEmptyGlyph`.
2. **CLI override ignored at runtime, Toggle focus steal, and unhalted canvas route preview (`8fd4edfa2`):**
   - *Finding:* `SphereGridView.StopBeforeSkipSetting()` read `UserSettings.Current.SphereGridStopBeforeSkip` directly, ignoring `--sphere-grid-stop-before-skip=on|off` (`UserSettings.WithOverrides` returns a clone). Additionally, Unity UI Toolkit's `Toggle` left `delegatesFocus = true` and `unity-toggle__input.focusable = true`, risking Space/Enter double-toggle after clicking the checkbox. Finally, when `HaltedBeforeSkip` had lights before the halt, the canvas still drew the full unhalted `_previewMove` route (and marked it unaffordable if `target` exceeded S.Lv even when the halted segment was affordable).
   - *Fix:* Added a cached zero-alloc CLI override reader (reset in `RealDataIsolation`) that honors `--sphere-grid-stop-before-skip=on|off` without mutating `settings.json` while letting interactive toggles supersede and save; disabled `delegatesFocus` and `unity-toggle__input.focusable`; drew `_previewSweep.RouteLinks` and `_previewSweep.CanAfford` when halted with lights.
   - *Test (RED -> GREEN):* `SphereGridViewTests.StopBeforeSkipToggleNeverStealsFocusAndPreviewShowsHaltedRoute`.
3. **Mouse wheel over panel flashed sweep banner, disabled Command, and dropped immediate row clicks (`c9e9ead74`):**
   - *Finding:* Every mouse-wheel notch on an open list panel made `_driver.Active == true`, flashing the top-center `"Selecting... [Stop [Esc]]"` sweep banner, hiding the inspector, disabling the `Command` toolbar button, and causing `OnPanelRowClicked` to drop clicks that landed while a wheel step was still settling.
   - *Fix:* Exposed `SphereGridDriver.IsPanelWheelScroll`, kept wheel steps silent in UI (`DriverBusyForUi`), allowed `OnPanelRowClicked` and `RequestOpenCommandMenu` to supersede an active wheel scroll immediately (preserving scan cooldowns and `AutoInputHold`), and cached `RenderToolbar` state flags.
   - *Test (RED -> GREEN):* `SphereGridViewTests.PanelWheelScrollStaysSilentAndAllowsImmediateRowClickAndKeyCancel`.
4. **Long grouped sweep inspector stretched ~75% of viewport width and overlapped top-center toast (`2a0b91ae9`):**
   - *Finding:* Visible in lane shots `08/09/10`: `SyncInspectorMaxWidth` wrote an uncapped inline `max-width` (`1202px` logical / `~1450px` physical at 1080p), overriding `.sg-inspector`'s USS cap and overlapping the top-center `"Activated #9"` toast.
   - *Fix:* Capped `inspMaxW` at `620f` in `SyncInspectorMaxWidth` (and aligned `.sg-inspector { max-width: 620px; }`), keeping 3 action buttons and 7 JP unlocked chips on single lines while clearing the center toast and right panel at 16:9 and 21:9.
   - *Test (RED -> GREEN):* `SphereGridLabelLayoutTests.LongSweepInspectorCapsWidthAndClearsCenterToastAcrossAspectRatiosAndScales` (all 17 layout tests pass).
5. **Steady-frame allocation test (`53ab2ca39`):**
   - Added `SphereGridViewTests.SteadyFrameInspectorFillSectionAndLongSweepAllocateZeroBytes` confirming 0 GC allocations across 64 steady frames for long grouped sweep, expanded empty-node fill section, and lock inspector.

## Pictures Inspected

Inspected all 11 implementer shots in `.scratch/sphere-grid-mouse/shots/` (catching the uncapped inspector width overlapping `"Activated #9"` in `08/09/10`), then captured and directly inspected 23 review shots in `.scratch/sphere-grid-mouse/review-shots/` after all fixes:

- **16:9 (`1920x1080`, Remastered & Classic):**
  - `16x9-01-lock-activate-remastered.png`, `16x9-02-lock-activate-classic.png`: Auron beside `Lv. 1 Lock` (#158); gold `Activate (Lv. 1 Key)` button crisp in both looks; live click consumed `0x2051` (`12->11`) and unlocked `#158` to Empty.
  - `16x9-03-empty-node-remastered.png`, `16x9-04-empty-node-classic.png`: Tidus inspecting adjacent Empty Node (#116); section started collapsed (`collapsedByDefault=True`) and expands to `▾ Fill Empty Node (2)` with colored `HP ×1` and `MP ×2` buttons; live click consumed `0x2055` (`1->0`) and placed `HP +300`.
  - `16x9-05-command-menu-remastered.png`, `16x9-06-command-menu-classic.png`: Bottom-right `Command` button highlighted gold next to `Back`; `COMMAND` panel (`Move` / `▸ Use`) open top-right in both looks.
  - `16x9-07-use-list-wheel-remastered.png`: `USE SPHERE (13–16 / 16)` stepped cleanly by 1 row (`15->14->15`) with no sweep banner flash and `Friend Sphere ×1` highlighted.
  - `16x9-08-long-sweep-remastered.png`, `16x9-09-long-sweep-classic.png`: Yuna's 72-node grouped sweep to `Luck +1` (#785) in a compact 620px-capped card, completely clear of the top-center `"Activated #9"` toast; `25× Power (24 held)` and `1× Fortune (0 held)` highlighted bold red; unchecked `Stop before a skipped node` sits cleanly under `Move & Sweep (+72, 97 S.Lv)`.
  - `16x9-10-long-sweep-halted-remastered.png`: Checkbox checked (gold mark); detail updates to `95 S.Lv ... (stops before skipped node)`, button updates to `Move & Sweep (+72, 95 S.Lv)`, red short spheres remain visible, and the highlighted canvas route visibly stops at `#773` before the skipped node.
- **21:9 (`2560x1080`, Remastered & Classic):**
  - `21x9-01-lock-activate-remastered.png`, `21x9-02-lock-activate-classic.png`, `21x9-02b-lock-greyed-remastered.png`: Enabled `Activate (Lv. 1 Key)` (both looks) and disabled `Activate (Need Lv. 1 Key)` (Yuna on devsave 27, 0 keys) crisp and clear of all chrome.
  - `21x9-03-empty-node-remastered.png`, `21x9-04-empty-node-classic.png`: Expanded `▾ Fill Empty Node (2)` clean in both looks.
  - `21x9-05-command-menu-remastered.png`, `21x9-06-command-menu-classic.png`, `21x9-07-use-list-wheel-remastered.png`: `Command` toolbar button, `COMMAND` panel, and `USE SPHERE (13–16 / 16)` wheel stepping clean at 21:9.
  - `21x9-08-long-sweep-remastered.png`, `21x9-09-long-sweep-classic.png`, `21x9-10-long-sweep-halted-remastered.png`: Compact 620px-capped card cleanly separated from center toast and grid, with halted route stopping at `#773`.
- **Max UI scale (`--ui-scale=2.0`, clamped to `1.62`, `1920x1080`):**
  - `scale2-08-long-sweep-remastered.png`, `scale2-09-long-sweep-classic.png`: Grouped sweep card, red short spheres, checkbox, footer, right panel, and bottom-right toolbar (with `Command` and `Back`) fit cleanly with zero overlap between footer/toolbar/right panel.

## Checks Run & Exact Results

1. `tools/unity.sh check` -> `FFXU compile ok` (exit 0).
2. `tools/unity.sh test EditMode "SphereGrid|UserSettings|GameSettings"` -> `Total: 121, Passed: 121, Failed: 0` (10.48 s execution, exit 0).
3. `tools/unity.sh build linux64 --full` -> `FFXU build linux64: Succeeded (0 errors)` (exit 0).
4. Live `--selftest-sphere-grid=mouse` on `x-boss` (`--headless`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse-review`):
   - `1920x1080` devsave 109: `exit 0`, `0 exception/error line(s)`, `PASS (mouse pass: lock=#158 empty=#116 sweep=#660 (lights=89, short=False) shots=67)`.
   - `1920x1080` devsave 27: `exit 0`, `0 exception/error line(s)`, `PASS (mouse pass: lock=#12 empty=#9 sweep=#785 (lights=72, short=True) shots=33)`.
   - `2560x1080` devsave 109: `exit 0`, `0 exception/error line(s)`, `PASS`.
   - `2560x1080` devsave 27: `exit 0`, `0 exception/error line(s)`, `PASS`.
   - `1920x1080 --ui-scale=2.0` devsave 27: `exit 0`, `0 exception/error line(s)`, `PASS`.
5. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse-review tools/xleft.sh --host x-left sweep 7 15 27`:
   - `7: PASS, checkpoint matched=True, mean=9.224, 20.6 s`
   - `15: PASS, checkpoint matched=True, mean=6.891, 22.6 s`
   - `27: PASS, checkpoint matched=True, mean=6.681, 21.2 s`
   - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.891 / 9.224 (0–255).`
6. `python3 -I tools/check-privacy.py` -> `privacy: clean`.
7. Cleanup: removed `/data/shared/ffxu-runs/sphere-grid-mouse-review` on `x-boss` (534M) and `x-left` (296M), plus local `.build/player/`, `.scratch/xleft/`, `.scratch/sweep/`, and temporary Unity logs/XMLs.

## Follow-ups

- None blocking landing. Pre-existing minor note: at max UI scale (`162%` on `1920x1080`, `985px` logical width), `_toastHost` is centered across `_dockArea` behind `_inspectorBox`, so a transient 3.2 s toast can briefly appear behind an open inspector card at maximum UI scale.
