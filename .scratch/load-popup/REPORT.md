ready 72f2706b1

# B390 load-popup Report

## Causes and evidence
1. **Inline under-list confirmation shifted layout under the cursor**: `AnywhereLoadView` added `_confirmation` in flow layout beneath `_list` and hid `_actionBar` and `_status` in menu mode (`Ask` / `Cancel`), changing `_panel` height whenever a confirm opened (verified by `PageSizeIsIdenticalWithAndWithoutConfirmPopup`, which failed on 16:9 and 21:9 before the fix).
2. **No double-click load**: double-clicking a save row only went through `ListView.itemsChosen` -> `Submit()`, never positioning a popup under the cursor or instant-loading when nothing can be lost (`RowDoubleClick*` tests failed first).
3. **Dual-use Back button**: `_back` sat in `_actionBar` calling `CloseOrCancel()` (cancelling a confirm or leaving the page).
4. **Small pictures and plain-text details**: row thumbnails were 96×54 and `.save-picture` was fixed at `height: 110px` (196×110 for 16:9, leaving empty sidebars). Details were plain concatenated strings and `SavedPartyMember` skipped `Mp` and did not read `MaxMp` (at `ply_save +0x20` and `+0x28`).

## Fixes and commits
- `14e673e8d` (`lane(load-popup): popup confirm, double-click load, [X], details polish`):
  - `SaveLibrary.cs`: exposed `Mp` and `MaxMp` on `SavedPartyMember`.
  - `SaveRules.cs`: added `NoChangesNote`, `SplitPrompt`, and `InstantDoubleClickLoad`.
  - `AnywhereLoadView.cs` & `ffxu.uss`: replaced the inline confirmation with an overlaid scrim + `#save-confirm-card` popup (heading, wrapped note capped at `min(heading width, button row width)`, button row, rename box inside popup). Mouse clicks place the default button's centre (`Load` for loads; `Cancel` for delete/overwrite) at the pointer clamped inside the viewport and ignore the opening click's release; double-clicking a row opens the popup under the cursor or loads immediately on title Load / when nothing changed while preserving all refusals. Keyboard/pad opens centred on the list with Left/Right/Tab/C/Enter/Esc/X/pad controls. Replaced action-bar `Back` with a top-right `[×]` (`#save-close`) that leaves immediately. Enlarged row thumbnails (120×68) and detail pictures; replaced plain-text details with a header, Play time / Gil bar, right-aligned party table (`Name`, `S.Lv`, `HP`, `MP`), and tidy empty/damaged cards.
  - `Ui.cs`: forwarded `Tab` (`Toggle`) to `_saves.ToggleConfirm()` in menu/stopped modes and shifted `PlaceNotice` clear of `[×]` inside `PanelBounds`.
  - `SaveTest.cs`: updated `--selftest-save-party` check to read `PartyNamesForTest`.
  - `AnywhereLoadPopupTests.cs`, `LoadPopupSelfTest.cs`, `Runtime/UI/README.md`: EditMode tests, live self-test, and docs.
- `72f2706b1` (`lane(load-popup): aspect-fit picture frame, compact scale-2, Save bar`):
  - Sized `_pictureFrame` dynamically to hug image aspect ratio (up to 355×200 at scale 1, zero empty pillarbox sidebars), added `save-details-compact` at short heights (UI scale 2 fits party without scrolling), hid always-disabled `Pin`/`Delete` on the Save screen, refined popup spacing and stray-release guard, and fixed `LoadPopupSelfTest` to exit `Zone.Actions` before switching to Classic.
- **Why C# (not Lua):** `AnywhereLoadView` is core engine-side UI bound directly to `SaveLibrary` background I/O, `SaveController`/`Ui` pause-hold and sphere handshakes, and UI Toolkit's virtualized `ListView` and pointer/focus routing.

## Tests that failed first
`tools/unity.sh test EditMode AnywhereLoadPopupTests` on pre-fix code failed 7 of 8 cases:
- `PageSizeIsIdenticalWithAndWithoutConfirmPopup` (16:9 s1 menu/non-menu, 21:9 s1): failed ("panel height must not change when confirming").
- `CloseButtonSitsTopRightAndLeavesWhileEscCancelsPopupFirst`: failed ("Back button must be removed from the action bar").
- `RowDoubleClickLoadsImmediatelyWhenNothingCanBeLostAndRefusesWhenBlocked`: failed ("double-click on title screen loads immediately").
- `RowDoubleClickWithUnsavedProgressOpensPopupUnderCursorAndIgnoresOpeningRelease`: failed ("popup card (#save-confirm-card) must exist").
- `PopupClampsInsideViewportAtEdges`: failed (popup card missing).
All 10/10 cases in `AnywhereLoadPopupTests` (including expanded list-bounds invariance, note width cap, Tab toggle, placement math, and `SavedPartyMember` MP/MaxMp) now pass.

## Census (confirmations that shift layout)
- **Fixed (shared `AnywhereLoadView`, all 4 entry points):** Title Load (`Ui.cs:822`), Esc › Saves (`Ui.cs:923`), Save sphere screen (`Ui.cs:822`), and Game-stopped recovery Saves (`Ui.cs:1339`) — previously the only FFXU screens inserting an inline confirm under a list.
- **Audited other FFXU screens (none add an inline confirm under content that shifts layout):**
  - `ShopView.cs`, `EquipmentPage.cs`, `ExtraStyledPage.cs` (Aeons/Customize), `ArenaPage.cs`: already use overlaid modal scrims.
  - `SaveLoadView.cs` (legacy/compilation sphere): absolute-positioned overlay `_dialog`.
  - `SphereGridPanel.cs`: swaps content inside a fixed-size right dock.
  - `NameEntryView.cs`, `CharacterRenameView.cs`, `BugReports.cs`: full-screen overlay modals; no inline confirm under list.
  - `PauseView.cs` (`Page.Confirm`, `Page.Quit`): page switch inside fixed `.pc-shell`.
  - `OptionsPanel.cs` (settings/keybind/audio/scale resets) & `StateOverlay.cs` (F12 developer save Load / Save now, does not share `AnywhereLoadView`): immediate action, no inline confirm.
  - `ModActionsView.cs`, `PcMenuModCard.cs`: no confirmation section (collapsible settings drawers are intentional disclosure).

## Pictures inspected (34 PNGs in `.scratch/load-popup/shots/`)
All 34 screenshots were visually inspected directly:
- **16:9 UI scale 1 (`*-16x9-s1.png`, 8 shots)** and **21:9 UI scale 1 (`*-21x9-s1.png`, 8 shots):**
  - `esc-saves-anywhere-plain/popup`: crisp blurred Besaid backdrop, top-right `[×]`, 120×68 row thumbnails, 355×200 aspect-fitted details picture with zero sidebars, Play time / Gil bar, aligned `Name / S.Lv / HP / MP` table (Tidus 520/520 12/12, Wakka 618/618 10/10), popup centred over dimmed list with wrapped note and zero panel resize.
  - `esc-saves-classic-plain/popup`: Classic tab selected, stock Besaid art aspect-fitted, `Keep as a save` and `Pin` cleanly styled as disabled, popup `Load “Save 1”?` over dimmed list.
  - `save-screen-plain/popup`: `Save game · Classic book`, `New save` row cleanly without empty thumbnail box, `Save 1` details and party table, single `Save` button in action bar, `Overwrite this save?` popup defaulting to `Cancel`.
  - `title-load-plain/popup`: `Load a save`, `Load this save?` / `Unsaved progress will be lost.` (wrapped within `min(heading, buttons)`), `Load` default, zero panel resize.
- **16:9 UI scale 2 (`*-16x9-s2.png`, 8 shots)** and **21:9 UI scale 2 (`*-21x9-s2.png`, 8 shots):**
  - All 4 screens (plain & popup) stay inside the viewport with compact details spacing: aspect-fitted picture + metadata + full party table (Tidus and Wakka) fit cleanly with zero scrollbar, zero clipping, and zero shift when popups open.
- **Mouse double-click run (`mouse-popup-under-cursor.png`, `mouse-loaded-room.png`):**
  - Popup opens directly over row 0 with `Load` centred 0.4 px from the pointer; second click at the same coordinate loads Besaid Beach (`map 70`) cleanly.

## Checks, timings, and cost
- `tools/unity.sh check` (at `72f2706b1`): **PASS** (`FFXU compile ok`, 29 s).
- `tools/unity.sh test EditMode "SavesMenu|SaveOrder|PcSettings|AnywhereLoad|LoadAnywhere|Save|UssStyleSheet|ScrollBarStyle"`: **PASS** (221 passed, 0 failed, 3 skipped game-dir/env-gated, 23.3 s test duration).
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`).
- Live shots on `x-boss` (`16x9-s1` 50 s, `16x9-s2` 54 s) and `x-left` (`21x9-s1` 132 s, `21x9-s2` 122 s) via `--selftest-load-popup=shots --devsave=7`: **4/4 PASS** (all 32 shots captured, panel height invariance verified live, 0 errors in log-scan).
- Live mouse run (`x-left`, `--selftest-load-popup=mouse --devsave=7`, 88 s): **PASS** (`pointer=(568.33, 290.83), Load.center=(568.75, 290.83), dist=0.4px`, loaded map 70).
- Live keyboard run (`x-boss`, `--selftest-load-popup=keyboard --devsave=7`, 26 s): **PASS** (Left/Tab/Esc/Confirm loaded map 70).
- Live regression (`x-boss`, `--selftest-saves-menu --devsave=7`, 41 s): **PASS** (slowest frame while saving 10.1 ms vs 13.6 ms field play; toast contained inside `PanelBounds`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup tools/xleft.sh --host x-left sweep 7 15 27` (74 s): **PASS** (`3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255; median/worst mean RGB diff 6.893 / 9.263`: save 7 mean 9.263 / 21.5 s, save 15 mean 6.893 / 25.9 s, save 27 mean 6.681 / 24.6 s).
- **Runtime cost:** Zero per-frame work added; popup layout and picture aspect sizing run strictly on open/geometry callbacks, and party rows are pooled and reused on selection change.

## Leftovers cleaned
- Cleaned both remote boxes (`x-boss` 319 MB and `x-left` 425 MB removed via `clean --all`).
- Deleted local `.build/player`, `.scratch/xleft`, `.scratch/sweep`, and temporary Unity logs/XMLs.
- Kept only `.scratch/load-popup/PROMPT.md`, `.scratch/load-popup/REPORT.md`, and the 34 cited screenshots in `.scratch/load-popup/shots/`.
