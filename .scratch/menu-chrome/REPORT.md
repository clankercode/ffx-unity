ready 56a1fec8d

## What changed
- **Triangle menu Back button (bug 2121):** Added a lower-right `‹ Back` button in `FieldMenuView` (`field-back-btn` / `field-back-classic` in `ffxu.uss`) for the main Triangle menu and plain `FieldMenuPage` screens (`Config`, `Help`, `Tutorial`), plus `Back` on `SphereGridView`'s toolbar. Pages with their own Back button (`Items`, `Abilities`, `Equipment`, `Status`, `Overdrive`, `ExtraStyledPage`, `ArenaPage`, `PartyPicker`, `Formation`) return `HasOwnBackButton => true`. Clicking sends `CancelScan` (or `HandleEscape()` first in Sphere Grid): one level up, closing at top.
- **Unified UI Toolkit scroll bars (bug 2133):** Defined one global `.unity-scroller--vertical` / `.unity-scroller--horizontal` style in `UI/Resources/ffxu.uss` (10 px, hidden arrows, 6 px rounded sea-glass thumb and subtle track), removed per-menu duplicates (`#save-screen`, multiline input, `pc-menu.uss`, `ffxu-status-overdrive.uss`, `ffxu-setup.uss`), and loaded `ffxu.uss` in `StateOverlay.cs`.
- **Hover-to-description across the class (bug 2205):** Hovering a row previews its description without moving the game cursor; leaving or moving the cursor restores the selected item's text. Changed four menus: **Overdrive** (mode cards + learned techniques), **Items / Key Items**, **Abilities**, and **Shop** (item help and weapon/armour comparison via `MenuList.HoverChanged`, keeping `HoverSelects = false`).
- **Lua note:** Stayed in C#/USS (built-in Triangle menu chrome, global scrollbar stylesheets, native-state menu pages).

## Checks & evidence
- TDD red-first: `ScrollBarStyleTests` failed 2/2 before production edits.
- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "FieldMenu|StatusPage|PcMenu|Overdrive|Scroll"`: 154/154 passed (broader touched filter with `ItemsPage|AbilitiesPage|ShopTests|BugReportTests|UssStyleSheetTests|UiWarmGlyphsTests`: 218/218 passed).
- Live x-left (`--selftest-menu-chrome --devsave=95 --assume-focus --language=en`): `PASS`, exit 0, `log-scan: ok` (0 exceptions/errors).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-chrome tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update match, median/worst mean RGB diff 6.893 / 9.263 (saves 7: 9.263, 15: 6.893, 27: 6.68).
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Box cleaned (`xleft.sh --host x-left clean --all`, freed 517 MB).

## Pictures & `.scratch/` leftovers
Inspected live screenshots kept in `.scratch/menu-chrome/shots/` (with `selftest-menu-chrome.log`):
- Back button (both looks): `triangle-back-remastered.png`, `triangle-back-classic.png`, `config-back-remastered.png`, `config-back-classic.png`
- Three scrollbar menus: `scroll-settings-controls.png` (`scroll-settings-graphics.png`), `scroll-rename.png`, `scroll-operations.png`
- Overdrive hover (both looks): `overdrive-hover-remastered.png`, `overdrive-hover-classic.png`

## Owner check
Open the Triangle menu and Config in Remastered and Classic looks to click the lower-right `‹ Back` button, scroll Esc › Settings / Rename / Operations to inspect the rounded arrowless scroll bars, and hover modes in Triangle › Overdrive › Set Mode (plus Items, Abilities, and Shop rows) to see descriptions without clicking.
