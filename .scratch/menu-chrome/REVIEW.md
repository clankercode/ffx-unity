land with follow-ups
reviewed head 19dabeaf5

## Findings & audit

### 1. Back button (Triangle menu)
- **Page census (14 screens checked — every page has exactly one Back button, none doubled, none missing):**
  - Shared lower-right `‹ Back` (`FieldMenuView._backBtn`, `field-back-btn` / `field-back-classic`): **Main Triangle menu**, **Config** (`ConfigPage`, bit 10), **Tutorial** (`TutorialPage`, bit `0x16`). (`HelpPage` is unused; bit 11 is owned by `ArenaPage`.)
  - Own Back button (`HasOwnBackButton => true` or dedicated view): **Items / Key Items** (`ItemsPage._backButton`), **Abilities** (`AbilitiesPage._back`), **Equipment** (`EquipmentPage._backButton`), **Status** (`StatusPage._backBtn`), **Overdrive** (`OverdrivePage._backBtn`), **Aeons** (`ExtraStyledPage._back`), **Customize** (`ExtraStyledPage._back`), **Arena / Help / Tutorials / Fiend Info** (`ArenaPage._backBtn`), **Formation** (`FormationView._backButton`), **Party Picker** (`PartyPickerView._back`), **Sphere Grid** (`SphereGridView._btnBack` in bottom-right toolbar).
- **Bugs found & fixed (`09ab66c64`):**
  1. `FieldMenuView.Render` and `Pump` did not exclude Shop (`0x1000`/`0x2000`) or Name Entry (`0x4000`) bits from `MainMask`, and `Pump` called `host.TapUpdates` unconditionally — so clicking Back on the same frame as Esc/MouseBack or while a Cancel tap was already queued could double-queue Cancel.
  2. `SphereGridView.RequestBack` bypassed `Pump(host, s, blocked, now)` and called `GameHost.Instance.TapUpdates` directly inside the button callback without checking `blocked` (Pause/NameEntry/Saves), `Battle`/`SaveState`/`EscMenu`/`MainMask`, or `TapUpdatesIfIdle`.
  3. Added `PointerDownEvent` `StopPropagation` on both `FieldMenuView._backBtn` and `SphereGridView._btnBack` (and confirmed `_backBtn` sits after `_menu` and `_pages` with `PickingMode.Position`, so clicks never reach menu rows underneath).

### 2. Unified UI Toolkit scroll bars
- Audited every `ScrollView`, `ListView`, and `Scroller` across `Runtime/` (`StateOverlay` F12 dev panel, `DebugLauncher`, `TestHelper`, `AtelView`, `BugReports`, `ModActionsView`, `KernelEditorView`, `TextEditorView`, `EnemyEditorView`, `RoomGraphView`, `OptionsPanel`, `AnywhereLoadView`, `CharacterRenameView`, `NameEntryView`, `GameStoppedView`, `OperationsMenu`, `SetupFlow`, `StatusPage`, `ArenaPage`).
- Global `.unity-scroller--vertical` / `.unity-scroller--horizontal` rules in `UI/Resources/ffxu.uss` never set `display` on the scrollers themselves, so `ScrollerVisibility.Hidden` (e.g. `AnywhereLoadView` details pane, horizontal scrollers on vertical-only views) stays hidden.
- `StateOverlay.cs` loads `ffxu.uss`; no selector in `ffxu.uss` collides with F12's controls. Width (10 px, 6 px thumb) is narrower than Unity's default runtime scrollbar, preserving content width with no text wrap or cut-off right columns, and wheel + thumb drag continue to work. No code defects found.

### 3. Hover text & audit of other menus with descriptions
- **Bugs found & fixed (`19dabeaf5`):**
  1. Clicking a row/tab/button or scrolling (`StepScroll`/`SeekLine`/`OnListWheel`) did not clear hover across `OverdrivePage`, `ItemsPage`, `AbilitiesPage`, and `ShopView`, leaving stale preview descriptions when the cursor did not move (e.g., clicking the focused row, an unlearned/unusable row, or scrolling cells under a resting pointer).
  2. `OverdrivePage` did not clear `_inspectedModeId` on keyboard/pad cursor moves.
  3. `ItemsPage.RefreshHover()` and `AbilitiesPage.RefreshHover()` left `_hasChangeKey = false` / `_hasKey = false`, causing a redundant full rebuild + log line on the next game update after every hover change. (While the pointer rests, no per-frame allocations or rebuilds occur.)
  4. `ShopModel.BuildSelectionDetail` gated hover help on `hoveredIndex != cursorIdx`, which prevented hovering row 0 while on `ShopPage.Command` from replacing the command prompt with row 0's `KernelHelp`.
- **Other menus with descriptions audited:**
  - **Equipment (`EquipmentPage`):** Already previews gear comparison + stat deltas on hover; **still lacks** hover help text for individual auto-abilities on a piece.
  - **Customize (`CustomizePage`) & Aeons (`AeonsPage`):** Already preview piece/comparison/cost on hover via `ExtraRowList`; **still lack** hover-updated footer `KernelHelp` descriptions for hovered abilities/attributes.
  - **Sphere Grid (`SphereGridView`):** Board nodes already show hover tooltips (`UpdateHoverTooltip`); **still lacks** hover descriptions for side-panel `PanelRow` entries (e.g., Use Sphere item rows).
  - **Arena / Help (`ArenaPage`):** **Still lacks** hover descriptions on area buttons, fiend rows, and generic Help/Tutorial rows.

## Fixes & commits
- `09ab66c64` `lane(menu-chrome): guard Back button against non-field states and double-cancel` — failing-first tests `BackButtonHiddenDuringNameEntryShopBattleSavesAndNeverDoubleCancels` and `SphereGridBackButtonRespectsBlockedStatesAndNeverDoubleCancels` in `FieldMenuPagesTests.cs` (both failed before fix, passed after).
- `19dabeaf5` `lane(menu-chrome): clear hover on click/scroll and fix Shop command hover` — failing-first tests in `StatusOverdrivePageTests.cs`, `ItemsPageTests.cs`, `AbilitiesPageTests.cs`, and `ShopTests.cs` (4/4 failed before fix, passed after).

## Checks & pictures
- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "FieldMenu|StatusPage|PcMenu|Overdrive|Scroll|ItemsPage|AbilitiesPage|Shop"`: 207/207 passed (0 failed, 0 skipped).
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome-review`, `--selftest-menu-chrome --devsave=95 --assume-focus --language=en`, synced player `19dabeaf5`):
  - **1280×720** (`review-selftest-1280x720.log`, `review-shots-1280x720/`): `PASS`, exit 0, `log-scan: ok` (0 exceptions/errors). Verified all shots visually (`triangle-back-remastered.png`, `triangle-back-classic.png`, `config-back-remastered.png`, `config-back-classic.png`, `overdrive-hover-remastered.png`, `overdrive-hover-classic.png`, `scroll-settings-controls.png`, `scroll-settings-graphics.png`, `scroll-settings-mods.png`, `scroll-rename.png`, `scroll-operations.png`).
  - **2625×1347** (`review-selftest-2625x1347.log`, `review-shots-2625x1347/`): `PASS`, exit 0, `log-scan: ok` (0 exceptions/errors). Verified Back button placement/clearance (`bounds=(1584.19, 811.80, 82.18, 34.08)` vs party `(1121.16, 72.16, 545.21, 384.86)`), thin arrowless scrollbars with no wrapping or right-column clipping, and Overdrive hover in both Remastered and Classic looks.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome-review tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update matches, 3/3 within 12/255, median/worst mean RGB diff `6.889 / 9.338` (7: `9.338`, 15: `6.889`, 27: `6.681`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Box cleaned (`xleft.sh --host x-left clean --all`, freed 438 MB); temporary player and logs removed; review evidence kept under `.scratch/menu-chrome/review-shots-{1280x720,2625x1347}/` and `review-selftest-{1280x720,2625x1347}.log`.

## Follow-ups
- Add hover-updated footer `KernelHelp` descriptions to Customize/Aeons ability rows, Equipment auto-ability labels, Sphere Grid Use-Sphere panel rows, and Arena/Help rows (not blocking B350).

## Owner check
Open the Triangle menu and Config in Remastered and Classic looks at 1280×720 or ultrawide to click the lower-right `‹ Back` button (and `Back` in Sphere Grid's toolbar), check Esc › Settings / Rename / Operations scroll bars for thin arrowless thumbs without clipped columns, and hover rows in Overdrive, Items, Abilities, and Shop (then click, scroll, or move off) to verify descriptions preview and restore cleanly without moving the game cursor.
