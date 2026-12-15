land
reviewed head 8b7767b4c

# Independent Review: B390 load-popup

## Summary

Reviewed `lane/load-popup` (merged `ffxu-dev` at `5d9dcf5d8`, audited all diffed files against `docs/lanes/briefs/B390-load-popup.md`, `REVIEW-PROMPT.md`, and the 2026-12-15 owner decision keeping title-screen instant double-click load). Fixed four issues discovered during review—each in its own commit with a fail-first EditMode test—and re-verified compilation, EditMode tests, live shots in both looks at 16:9 and 21:9, live mouse/keyboard/saves-menu self-checks, and the developer-save sweep (`7 15 27`).

## Findings and fixes

1. **Double-click row matching, scrolling suppression, rapid clicks, and busy-operation popup safety** (`d5e26049a`, `lane(load-popup): guard row double-click on scroll, cross-row, and busy`):
   - *Found:* `OnRowPointerDown` accepted any `e.clickCount >= 2` via `||` without verifying the same row or scroll offset, so clicking Row 0 then quickly scrolling or moving to Row 1 could trigger a double-click on the wrong save, and a fast click after Cancel (`clickCount >= 3`) could re-open the popup. `Operation(true)` did not dismiss an open popup, `Accept()` did not guard against `_externalBusy || _busy`, and `_confirmScrim`'s `PointerDownEvent` stayed blocked by `_guardOpeningRelease` if the opening click was released outside the window.
   - *Fixed:* Required row double-clicks to match the same row index and scroll position, tracked list wheel/scrollbar events to suppress clicks while scrolling, tracked non-row pointer downs (Cancel/Accept/scrim), closed any open popup in `Operation(true)`, guarded `Accept()` on active/idle state, returned menu zone to `Zone.List` on mouse row activation, and cleared `_guardOpeningRelease` on scrim `PointerDownEvent`.
   - *Fail-first test:* `AnywhereLoadPopupTests.RapidClicksScrollAndWrongRowNeverDoubleLoadOrLeavePopupOverBusyLoad` (failed on cross-row `clickCount == 2` before the fix; passes after).

2. **Non-menu popup focus and single-fire `Tab` across all four entry points** (`5a37353ae`, `lane(load-popup): fix non-menu popup focus and single-fire Tab`):
   - *Found:* `Ask()` hid `_confirmCard` with `Visibility.Hidden` before calling `.Focus()` (which UI Toolkit rejects because `canGrabFocus` requires `visible == true`), and `LayoutPopup()` never re-focused the default button once visible—breaking Enter / pad A confirmation in Title Load and Save Sphere. Meanwhile, `AnywhereLoadView` toggled on both `KeyDownEvent(Tab)` and `NavigationMoveEvent(Next/Previous)` while `Ui.cs` also called `ToggleConfirm()` on `Tab` in Esc › Saves and Game-Stopped Recovery (and lacked `Tab` in `NavigateSaves()`), causing one `Tab` press to double-toggle (no-op).
   - *Fixed:* Switched pre-layout popup hiding to `opacity: 0` -> `1` and focused the default button in `LayoutPopup()` on reveal; routed `Tab` / pad North through `Ui.cs` in all four entry points (including `NavigateSaves()`), stopped propagation of UI Toolkit `Tab`/`Next`/`Previous` events while confirming so one press toggles once, and allowed mouse-back to cancel Rename.
   - *Fail-first test:* `AnywhereLoadPopupTests.NonMenuPopupFocusesDefaultButtonReturnsFocusOnCancelAndTabActsOnce` (failed on Tab double-toggling and non-menu focus before the fix; passes after).

3. **Exact "nothing can be lost" check and Game-Stopped Recovery prompt accuracy** (`93663c583`, `lane(load-popup): inspect only prompt note for instant double-click`):
   - *Found:* `SaveRules.InstantDoubleClickLoad` scanned the entire prompt string (including user-renamed save labels), so a save renamed `"No unsaved progress"` or containing `"? no unsaved progress"` could skip the popup when unsaved progress existed or in battle. `SaveRules.SplitPrompt` split on the first `"? "`, corrupting headings whose save label contained `"? "`. In `Ui.cs`, `KeepsProgress()` and `LoadLeaves()` did not check `!_stoppedSaves && !GameStopped && game.IsRunning`, so Game-Stopped Recovery could falsely promise to keep progress as a quick save.
   - *Fixed:* Split prompts at `LastIndexOf("? ")`, inspected only the note in `InstantDoubleClickLoad` (keeping title-screen instant double-click per the 2026-12-15 owner decision), and guarded `KeepsProgress()` / `LoadLeaves()` when the game is stopped.
   - *Fail-first test:* `AnywhereLoadPopupTests.RenamedSaveLabelNeverTricksInstantDoubleClickAndSplitPromptKeepsQuestions` (failed before the fix; passes after).

4. **Missing MP handling in party table and sub-pixel layout recursion at 4:3 / low UI scale** (`8b7767b4c`, `lane(load-popup): hide missing MP column and prevent sub-pixel layout loop`):
   - *Found:* The party table always rendered an `MP` column (`0/0`) even when MP was absent, and at 4:3 (`1024x768`, `pixelsPerUnit = 0.64`, 1 physical pixel = 1.5625 logical units) `LayoutPopup()` oscillated in a recursive `GeometryChangedEvent` loop (`[Error] Layout update is struggling to process current layout`) because moving `_confirmCard` snapped its rounded height by 1 physical pixel (`> 0.5f`).
   - *Fixed:* Hid the `MP` header and column when no member has `MaxMp > 0 || Mp > 0`, rendered `"—"` for individual `0/0` members while preserving depleted `"0/12"`, widened `.save-party-mp` to `88px`, size-gated `GeometryChangedEvent` callbacks, computed picture width from outer `_detailsScroll.layout.width`, and bounded `LayoutPopup()` to 3 settling passes per open/resize.
   - *Fail-first test:* `AnywhereLoadPopupTests.PartyTableAlignsFourMembersLongNamesHidesMissingMpAndFitsAllLayouts` across `1920x1080`, `2560x1080`, `1024x768`, `1280x600`, and `1920x1080` scale 2 (failed on `0/0` vs `"—"` and triggered the `VisualTreeLayoutUpdater` recursion error at `1024x768` before the fix; passes cleanly across all 5 shapes after).

## Audit notes

- **Refusals:** Verified all B148 refusals (`_loadReason` / `LoadRoute.Refusal` codes 0, 2, 8 save screen, 9 name entry, 10 blitzball, 11 battle game over), `LoadRoute.Leaves` (battle/cutscene/movie/menu always show popup), and damaged saves (refused in every mode including title double-click).
- **Layout judgment on `mouse-popup-under-cursor.png`:** Acceptable as designed. Because the button row sits below the heading and wrapped note and `Load` must sit centred under the pointer (`dist=0.4px`), double-clicking Row 0 (directly beneath the `Anywhere` tab) geometrically requires the upper part of the card to overlap the disabled `Anywhere` tab and top bar. While confirming, those controls are inactive under the modal scrim and `[×]` remains clear and reachable.
- **Runtime cost:** Verified zero per-frame allocation or layout churn while idle or with a popup open: `SetPlace` early-outs when values are unchanged, `LayoutPopup` settles in <= 3 passes and ignores position-only geometry events, `UpdatePictureSize` only runs on size changes > 2px or texture load, and party rows are pooled and reused.

## Pictures inspected

- **Lane shots (`.scratch/load-popup/shots/`):** Inspected 16:9 and 21:9 at UI scale 1 and 2 across Esc › Saves (Anywhere and Classic), Save sphere screen, Title Load (plain and popup), and mouse double-click shots (`mouse-popup-under-cursor.png`, `mouse-loaded-room.png`). Confirmed invariant panel bounds, aspect-fitted images, readable compact scale-2 layout, and aligned party table.
- **Reviewer shots (`.scratch/load-popup/review-shots/`, 34 PNGs built from `8b7767b4c`):**
  - *Remastered 16:9 & 21:9 (`*-remastered-16x9.png`, `*-remastered-21x9.png`, 16 shots):* Esc › Saves Anywhere/Classic, Save sphere (`Save game · Classic book`), and Title Load (`Load a save`), plain and popup. Remastered Besaid Beach foliage/lighting renders cleanly in row thumbnails, 355×200 aspect-fitted details frame, and blurred backdrop; popups centre over dimmed list with zero panel resize; note wraps within `min(heading, buttons)`; `[×]` top-right and `Back` removed; aligned `Name / S.Lv / HP / MP` table.
  - *Classic 16:9 & 21:9 (`*-classic-16x9.png`, `*-classic-21x9.png`, 16 shots):* All 4 screens plain and popup under `--look=classic`. Classic Besaid Beach art renders in quick-save thumbnails and blurred backdrop; PC-shell layout, popup chrome, spacing, `[×]`, and party table remain crisp and invariant.
  - *Mouse double-click (`mouse-popup-under-cursor.png`, `mouse-loaded-room.png`):* Double-clicking Row 0 opens `Load Q-1?` with `Load` centred 0.4 px from the pointer; opening release ignored; one more click loads Besaid Beach (`map 70`) cleanly with no popup left over gameplay.

## Checks run (at `8b7767b4c`)

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "SavesMenu|SaveOrder|PcSettings|AnywhereLoad|LoadAnywhere|Save|UssStyleSheet"`: **PASS** (227 passed, 0 failed, 3 skipped game-dir/env-gated, 19.3 s).
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`).
- `tools/unity.sh build linux64`: **PASS** (`FFXU build linux64: Succeeded (0 errors)`).
- Live (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup-review`, `--devsave=7`, 0 log-scan errors on every run):
  - `--selftest-load-popup=shots --devsave=7 --shot-tag=remastered-16x9 --look=remastered` (`x-boss`, 1920×1080): **PASS** (8/8 shots, panel sizes invariant).
  - `--selftest-load-popup=shots --devsave=7 --shot-tag=classic-16x9 --look=classic` (`x-boss`, 1920×1080): **PASS** (8/8 shots, panel sizes invariant).
  - `--selftest-load-popup=shots --devsave=7 --shot-tag=remastered-21x9 --look=remastered` (`x-left`, 2560×1080): **PASS** (8/8 shots, panel sizes invariant).
  - `--selftest-load-popup=shots --devsave=7 --shot-tag=classic-21x9 --look=classic` (`x-left`, 2560×1080): **PASS** (8/8 shots, panel sizes invariant).
  - `--selftest-load-popup=mouse --devsave=7` (`x-left`, 1920×1080): **PASS** (`pointer=(568.33, 290.83), Load.center=(568.75, 290.83), dist=0.4px`, loaded map 70).
  - `--selftest-load-popup=keyboard --devsave=7` (`x-left`, 1920×1080): **PASS** (`keyboard Left/Tab/Esc/Confirm flow loaded map 70`).
  - `--selftest-saves-menu --devsave=7` (`x-boss`, 1920×1080): **PASS** (quick save toast + picture, Keep as a save byte-identical, load + undo `Before loading Save 1`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup-review tools/xleft.sh --host x-left sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.224` — save 7 mean 9.224 / 20.6 s, save 15 mean 6.893 / 23.1 s, save 27 mean 6.681 / 20.5 s).

## Follow-ups

None blocking. All findings were fixed and verified on branch `lane/load-popup`.
