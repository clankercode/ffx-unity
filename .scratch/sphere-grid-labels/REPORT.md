ready 92e8fc66e

# B348 sphere-grid-labels

## What changed

- **Removed passive floating node box (`SphereGridView.cs`)**: dropped the `fromCursor` branch and `CursorCardMinScale` in `UpdateHoverTooltip`. The floating box now appears only on explicit pointer hover (including hovering the active character's current node); passive cursor details remain in the lower-left footer.
- **Class-wide Sphere Grid label & chip layout fix (`SphereGridView.cs`, `ffxu-sphere-grid.uss`)**:
  - Replaced `flex-wrap: wrap` on auto-width chip rows (which tripped Unity UI Toolkit Yoga's sub-pixel rounding at fractional panel scales like `0.80`, stacking chips vertically and overflowing adjacent lines in reports 2214/2218) with a single-row-first `UnlockedChipRow` controller (`nowrap` while total child width fits the box cap; definite-width `wrap` past the cap so breaks occur only between whole `flex-shrink: 0` chips).
  - Flattened `_footerUnlockedWrap`, upgraded `_inspectorBox` owner lists to whole `UnlockChip`s (preventing mid-name splits in JP/long names), removed fixed `300px` hover and `356px` inspector width limits and the `60%` footer cap so all three boxes grow rightwards up to screen/toolbar/panel margins.
  - Added `white-space: nowrap` across all Sphere Grid label/header/status/button selectors (`.sg-hover-title`, `.sg-hover-sub`, `.sg-panel-header`, `.sg-panel-mark`, `.sg-panel-qty`, `.sg-insp-section`, `.sg-btn`, `.sg-tool-btn`, `.sg-sweep-stop`) and changed `.sg-region-tag` to `min-width: 112px`.
  - Work stayed in C#/USS because `SphereGridView` is an existing C# UI Toolkit view bound directly to `SphereGridBoard`, `SphereGridCanvas`, and `SphereGridDriver`.
- **Self-test & docs**: added `--selftest-sphere-grid=labels` (`SphereGridSelfTest.cs`, documented in `docs/dev-tools.md`).

## Tests

- **Fail before fix**: `tools/unity.sh test EditMode "SphereGridLabelLayoutTests"` -> **5 failed, 1 passed** (reproducing exact 2218 Kimahri/Wakka overflow at `2625×1347` panel `0.80`, hover `300px` wrap on 7 names, passive cursor card still visible, inspector plain-text owner list, missing `white-space: nowrap` rules).
- **Pass after fix**:
  - `tools/unity.sh check` -> `FFXU compile ok` (exit 0).
  - `tools/unity.sh test EditMode "SphereGrid"` -> **70/70 passed** (0 failed, 0 skipped), including all 6 `SphereGridLabelLayoutTests`, all 18 `SphereGridViewTests`, and `TriangleHeaderLayoutTests.SphereGridTopBarStaysOnOneLineAtEveryAspectAndScale`.
  - `python3 -I tools/check-privacy.py` -> `privacy: clean`.

## Live pictures & sweep (x-left, developer saves only)

- `--devsave=109 --selftest-sphere-grid=labels --size 1920x1080` (`sins02`, cursor `#117` MP +20 unlocked by 4 characters: Tidus, Auron, Wakka, Rikku): **PASS**, 0 exceptions/errors. Visually verified all 4 pictures:
  - `.scratch/sphere-grid-labels/shots/01-footer-nofloat-remastered.png`: Remastered, no floating box by Tidus; lower-left box shows all 4 chips on one crisp line with no overlap.
  - `.scratch/sphere-grid-labels/shots/02-hover-unlocked-remastered.png`: Remastered, hover box shows all 4 chips on one line inside borders.
  - `.scratch/sphere-grid-labels/shots/03-footer-nofloat-classic.png`: Classic, no floating box by Tidus; lower-left box shows all 4 square-corner chips on one line.
  - `.scratch/sphere-grid-labels/shots/04-hover-unlocked-classic.png`: Classic, hover box shows all 4 chips on one line.
- `tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median/worst RGB diff 6.895 / 9.224 (`7: 9.224`, `15: 6.895`, `27: 6.681`).
- Cleaned x-left (`clean --all`, 326M removed) and local temporary player/logs; kept only `.scratch/sphere-grid-labels/{PROMPT.md,REPORT.md,shots/*.png}`.

## Owner check

Open Sphere Grid on any save with a node unlocked by 2+ characters: confirm no passive floating box appears next to the character, the bottom-left "Unlocked by" chips stay on one line expanding rightwards (no overlap), and hovering any node still shows a clean single-line hover box in both Remastered and Classic looks.
