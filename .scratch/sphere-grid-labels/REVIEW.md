land
reviewed head 6043f1340

# Review of B348 sphere-grid-labels

## Input paths & floating box behaviour

- **Mouse pointer hover**: Moving the mouse over any node on the Sphere Grid canvas (`OnPointerMove` -> `HitTestNode`) shows the floating hover card (`_hoverBox`) on every node — including the active character's current node — except while dragging or when that node is already open in the left-dock inspector (`_hoveredNode == _inspectedNode`).
- **Keyboard / gamepad cursor**: Moving the cursor with keys or gamepad does **not** show a floating box next to the character (the passive `fromCursor` card introduced in `ad075d36b` is removed, matching pre-`ad075d36b` pointer-only hover and owner report 2227). Cursor details always live in the **lower-left details box** (`_footerLeft`), and in `ChooseMoveTarget` mode also populate the **left-dock inspector** (`_inspectorBox`).

## Findings & fixes

Three real layout regressions were found in `92e8fc66e` under real UI Toolkit Yoga layout tests and fixed in separate commits, each with a test proven red before its fix and green after:

1. **Inspector action buttons false-wrapped and clipped at panel scale `0.80` (`e1c49e269`)**:
   - Removing `width: 356px` from `.sg-inspector` made it an auto-width container while leaving `flex-wrap: wrap` on `.sg-insp-actions`. At `2625×1347` @ 100% (panel `0.80`), Unity Yoga's sub-pixel rounding falsely wrapped `Activate (Power)` onto a second line without expanding `.sg-insp-actions`/`.sg-inspector`, clipping the button below `.sg-inspector` (`yMax = 324.05` vs box `yMax = 290.65`).
   - Fix: switched `.sg-insp-actions` to `flex-wrap: nowrap; align-self: flex-start;` with `flex-shrink: 0` on `.sg-btn`, drove it through `UnlockedChipRow` (`_inspActionsRow`), and added wrap/unwrap hysteresis (`-3px` / `+0.5px`) to prevent fractional-scale boundary oscillation.
   - Test (`InspectorActionButtonsNeverFalseWrapOrClipAtFractionalPanelScale`): failed before (`2625x1347@100: Activate button clipped bottom of inspector, Expected <= 291.65f, But was 324.05f`), passed after.
2. **Inspector overlapped wide right-dock panels at high UI scales (`0f4e67091`)**:
   - Widening `.sg-inspector` `maxWidth` to `areaWidth - 392f` reserved only `340px` for a single-column panel, allowing the inspector (`xMax = 604.17`) to overlap `.sg-panel-wide` (`460px` / `52%`, `xMin = 510.03`) by ~94–102 px at `1280×720@162%` and `1024×768@162%`.
   - Fix: added `SyncInspectorMaxWidth` (hooked into `SyncFooterMaxWidth`, `RenderPanel`, and `_panelBox` geometry changes, guarded by `_lastInspMaxW` for zero idle churn) to reserve the active wide-panel width when `.sg-panel-wide` is visible.
   - Test (`InspectorRespectsWideRightDockPanelWithoutOverlap`): failed before (`1280x720@162: Expected <= 506.03f, But was 604.17f`), passed after.
3. **Long nowrap sweep text pushed `Stop [Esc]` off screen; toast lacked dock cap (`6043f1340`)**:
   - `.sg-sweep-text` and `.sg-toast-text` had `white-space: nowrap` without `flex-shrink: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis;` and their pills lacked `max-width: 100%; overflow: hidden;`, pushing `.sg-sweep-stop` past `.sg-sweep-pill` and off screen (`xMax = 1011.77` on `987.7` logical width) at `1024×768@162%` / `1280×720@162%`.
   - Fix: capped `.sg-sweep-pill` and `.sg-toast` at `max-width: 100%; overflow: hidden;` with `flex-shrink: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis;` on their text labels.
   - Tests (`SweepBannerStopButtonAndToastNeverOverflowDockAtAnyScale`, `SettledHoverTriggersZeroLayoutRebuildsAndJpFitsAllViewports`): sweep test failed before (`1024x768@162: Expected <= 970.33f, But was 1011.77f`), passed after; verified 1280×720, 1920×1080, 2625×1347 @ panel 0.80, 21:9 (2560×1080, 3440×1440), JP text across all viewports, forced wrapping between whole names past cap, and **0 `GeometryChangedEvent`s** across 10 frames of moving pointer hover (0 B settled GC alloc).

## Checks & pictures

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "SphereGrid|TriangleHeader"`: **79/79 passed** (0 failed, 0 skipped), including all 10 `SphereGridLabelLayoutTests`, all 18 `SphereGridViewTests`, and `TriangleHeaderLayoutTests`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels-review`, player synced from `6043f1340`, devsave `109` `sins02`, cursor `#117` MP +20 unlocked by Tidus/Auron/Wakka/Rikku):
  - `--size 1280x720 --devsave=109 --selftest-sphere-grid=labels --assume-focus`: **PASS**, 0 exception/error lines. Visually verified all 4 pictures (`.scratch/sphere-grid-labels/review-shots/1280/01-footer-nofloat-remastered.png`, `02-hover-unlocked-remastered.png`, `03-footer-nofloat-classic.png`, `04-hover-unlocked-classic.png`): no passive floating box, crisp single-line footer chips, crisp single-line hover card inside borders in both Remastered and Classic looks, clean top bar and toolbar.
  - `--size 1920x1080 --devsave=109 --selftest-sphere-grid=labels --assume-focus`: **PASS**, 0 exception/error lines. Visually verified all 4 pictures (`.scratch/sphere-grid-labels/review-shots/1920/01-footer-nofloat-remastered.png`, `02-hover-unlocked-remastered.png`, `03-footer-nofloat-classic.png`, `04-hover-unlocked-classic.png`): identical crisp layout in both looks.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median / worst RGB diff **6.896 / 9.224** (`7: 9.224`, `15: 6.896`, `27: 6.681`).
- Cleaned x-left (`clean --all`, removed 328M) and deleted local `.build/player` and temporary logs/runs; left only cited evidence in `.scratch/sphere-grid-labels/{PROMPT.md,REPORT.md,REVIEW-PROMPT.md,REVIEW.md,shots/*.png,review-shots/{1280,1920}/*.png}`.

## Follow-ups

None blocking.

## Owner check

Open Sphere Grid at `2625×1347` (100% / panel `0.80`) or `1920×1080` on a save with multi-unlocked nodes: verify no passive floating box appears next to the character, the bottom-left "Unlocked by" chips stay on one line expanding rightwards without overlapping help/hints, hovering any node shows a single-line hover card, and clicking an adjacent unactivated node shows all three inspector buttons (`Move Here`, `Move & Sweep`, `Activate`) cleanly on one row without bottom clipping in both Remastered and Classic looks.
