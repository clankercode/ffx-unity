ready 9e33686be

## Reports & Fixes

- **1750_bika01, 1751_bika01, 2124_stbv01 (header wrapping):**
  - *Cause:* `ScaleWithScreenSize + Expand + InterfaceScale.Panel` snapped fractional Yoga widths on `width: auto; flex-wrap: wrap` rows (`justify-content: space-between`), pushing `Rikku` or `Frt` onto line 2 at 2690–2820×1364 @ 80%.
  - *Change:* Merged `ffxu-dev` (with B280 `ui-scale-2`); forced `flex-wrap: nowrap` with shrink/ellipsis across all 7 Triangle `.uss` sheets (`sphere-grid`, `equipment`, `items`, `abilities`, `status-overdrive`, `formation`, `party-picker`); added compact/tight tiers in `SphereGridView` (<1140/<860 px) and `EquipmentPage` (<960 px).
  - *Class:* All Triangle menu headers, tab bars, member strips, stock bars, and stat rows (Sphere Grid, Items, Abilities, Equipment, Status, Overdrive, Formation, Aeons, Customize, Party Picker).
  - *Before / After:* Party pills and sphere chips wrapped at 2690–2820×1364 @ 80% and high scales; now 1 line across 4:3, 16:9, 21:9, 32:9, and owner sizes at 30%–200%.

- **1745_bika01 (Overdrive Set Mode arrows):**
  - *Cause:* `OverdrivePage` draws 17 fixed 2-col modes while `LIMIT_WINDOW2` packs learned modes densely, so raw arrows jumped diagonally/sideways.
  - *Change:* Added `MenuLayoutNav` (`MenuListWindow.cs`, same-lane priority + `primary+2*cross` fallback + repeat) and `GameInput.SuppressDirectionalInput` (release barrier + `RealDataIsolation` reset). Wired both reshaped grids: `OverdrivePage`/`OverdriveDriver.FocusMode` and `PartyPickerView`/`PartyPickerDriver.Focus` (`FieldMenuView` resets on Esc/blocked transitions).
  - *Class:* Every FFXU grid redrawing a native list in another shape.
  - *Before / After:* Sparse modes moved sideways/skipped rows; now arrows follow drawn slots and stop at edges.

## Verification

- **Compile & tests:** `tools/unity.sh check` → `FFXU compile ok` (0 warnings). `tools/unity.sh test EditMode "FieldMenu|Overdrive|InterfaceScale|MenuList|TriangleHeaderLayout|SphereGridView|PartyPicker|UssStyleSheet"` → **195/195 PASS** (7.50 s; Yoga census over 7 aspects × 30%–200%).
- **Mutation:** Reverting the 7 `.uss` files + stubbing `MenuLayoutNav` failed **6/7** new tests (wrap canary passed).
- **Shots (`.scratch/menu-lines/shots/`, `--selftest-menu-lines --devsave=95`):** Inspected all 10 PNGs (Sphere Grid Remastered/Classic at `16x9`, `21x9`, `32x9`, `owner2124` 2820×1364@80%; Overdrive Remastered/Classic at `16x9`), all 1-line, 0 exceptions.
- **Live walk (`.scratch/menu-lines/overdrive-walk.log`):** Tidus (6/17 modes) passed all 9 virtual-arrow steps (`Warrior→Victor→Ally→stay→stay→Slayer→Tactician→Stoic→Warrior→Stoic`).
- **Cost:** Live x-left Overdrive Set Mode (160 frames): `page_mean 0.0065 ms`, `page_p95 0.0177 ms`, 0 B allocs in nav/density helpers.
- **Sweep:** `sweep 7 15 27` → **3/3 PASS**, exact matches, median/worst RGB `6.891 / 9.263` (`.scratch/menu-lines/sweep-report.md`).
- **Lua-first & leftovers:** C#/USS required (built-in `.uss`, pre-`GameInput.Poll` suppression). Both boxes cleaned (`clean --all`); `.build/player` removed; `.scratch/menu-lines/` keeps only cited shots/logs, `sweep-report.md`, `PROMPT.md`, `REPORT.md`.

## Owner-check

1. **Headers (1750/1751/2124):** Full 7-member Sphere Grid & Triangle pages at 16:9/21:9/32:9 and ~2820×1364 @ 80%–150% (both looks) stay 1 line.
2. **Overdrive arrows (1745):** Overdrive › Set Mode with partial modes moves strictly to the drawn neighbor and stops at edges.
