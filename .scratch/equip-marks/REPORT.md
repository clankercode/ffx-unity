ready ee8aa0d84

# B391 — Equipment Marks (`ForSale` & `Favourite`), Shop Sell-All, Favourites-First, Steady FieldMenu Size, and Mod API 21

## Cause

1. **No equipment tagging or bulk sell workflow** (owner reports `2026-12-15_1719_kino09`, `2026-12-15_1722_kino09`): FFX's stock Equipment, Shop Sell, Battle Weapon/Armour, and Results Gear Exchange screens have no way to flag junk gear for sale or favourite gear to protect and find quickly, nor a way to sell marked gear in one step at a merchant. Because FFX's save format is fixed and must never be mutated with non-standard bytes, marks belong in FFXU's own data folder beside saves (`<Paths.Data>/equip-marks/<saveKey>.json`), reconciled against `(slot, nameId, ownerChr, isArmor, slots, abilities[4])` so re-ordered inventories and save/reloads stay matched.
2. **Height jumps on Equip and sibling FieldMenu pages** (owner report `2026-12-15_1721_kino09`): `.equip-panel`, `.shop-panel`, `.items-panel`, `.abilities-panel`, and `.so-panel` only set `max-height` without a fixed `height`, and `.equip-lower` / `.equip-more` / `.equip-slot-card` collapsed or grew when switching between Weapon and Armour, toggling the Compare pane, or varying ability/slot counts. Because every layer uses `justify-content: center`, shrinking the panel shifted the whole window vertically on screen.

## Changes by Commit

- `50e765c61` — **Per-save marks store, Controls bind, and Equip UI**:
  - Added `Runtime/EquipmentMarks/EquipmentMarksStore.cs` (`EquipmentMark`, `EquipmentMarkText`, `GearFingerprint`, `GearIdentity`, `EquipmentMarksStore`): atomic temp+flush+replace JSON under `<Paths.Data>/equip-marks/<saveKey>.json`, 3-pass `Reconcile` with zero-allocation unchanged fast path, nearest-slot duplicate matching, `RemoveExact` for sold duplicates, `#if UNITY_EDITOR` real-data write guard, and `ResetForTest()`.
  - Wired save identity loading and mark copying across `SaveController`, `SaveLibrary`, `SaveLoadView`, and `GameHost` (Classic/Anywhere slots, Quick saves, Autosave, Dev saves, and `--loadpack`).
  - Added rebindable `FfxuAction.EquipMark` (`id: "equip-mark"`, `"Mark gear / sell marked"`, default `Key.Z`, pad `West`, `FfxuScope.EquipMenu`) in `FfxuKeys.cs` (auto-listed under Settings › Controls › FFXU without conflicting with Gameplay Square or camera bindings).
  - Updated `EquipmentModel`, `EquipmentPage`, `FieldMenuView`, and `ffxu-equipment.uss`: per-row clickable `MarkToggle` button (`·` / `$` amber / `★` gold, propagation stopped so clicking never equips), pre-poll `Z` / pad `West` mark cycling (`None → ForSale → Favourite → None`), live bound key in footer hint, and steady height (`680px`, `max-height: 92%`, fixed `.equip-lower` `196px`, fixed `.equip-slot-card` `132px`, visibility-toggled `.equip-more`).
- `3c1a146a6` — **Shop Sell-All Marked, Favourite guards, Favourites-first ordering, and Battle/Results marks**:
  - Updated `MenuList` & `ffxu.uss`: optional `gearMarks` column with `.ui-gear-mark` (`$` amber, `★` gold), high-contrast selected-row overrides for both Remastered and Classic looks, and `SelectGameRow(int, bool)` / `AbsoluteCursor` support.
  - Updated `ShopModel`, `ShopDriver`, `ShopView`, and `ffxu-shop.uss`: Favourites-first partition (`DisplayToGame` / `GameToDisplay`), pre-poll directional routing (`SyncPrePoll`) keeping the game's cursor in step, `Sell Marked (N)` button + `EquipMark` hotkey, FFXU confirmation modal (default No) naming count and exact gil, `StartSellBatch` selling every eligible non-worn `ForSale` piece 1-by-1 through the game's own Up/Down/Confirm inputs (never writing gil or inventory directly), `RemoveExact` on confirmed sale so identical unmarked duplicates never inherit a sold item's mark, Favourite sale protection intercepting click/button/Confirm key/pad, and steady `.shop-panel` height (`640px`, `max-height: 94%`).
  - Updated `BattleMenuView` & `GameHost`: `HasAnyGearCell`, `GearCellMark`, `OrderGearList` (Favourites pinned first), mark glyphs on battle Weapon/Armour rows, and `SyncGearNav` pre-poll directional routing + mid-walk Confirm withhold.
  - Updated `BattleEndView`: reconciled marks in `ShowHeldParts()` and added mark glyph badges to `GearRowParts` (accounted for in `RefreshLayout()`).
- `b7cacc605` — **Steady panel height across the whole FieldMenu class**:
  - Fixed `ItemsPage` (`ffxu-items.uss`: `height: 640px`), `AbilitiesPage` (`ffxu-abilities.uss`: `height: 640px`), `StatusPage` & `OverdrivePage` (`ffxu-status-overdrive.uss`: `height: 680px`), plus `FitList`/`FitLists`/`FitTargets`/`FitSubList` clamping. `AeonsPage` and `CustomizePage` inherit `.equip-panel`'s `height: 680px`.
- `4168e228b` — **Modding API 21 (`ffxu.equip_marks`), EditMode tests, and live self-test**:
  - Added `Runtime/Modding/ModHost.Api21.cs` and bumped `ModManifest.CurrentApi` from `20` to `21`, documented in `docs/modding.md`.
  - Added `EquipmentMarksTests.cs`, `EquipmentMarksSteadySizeTests.cs`, `ModdingApi21Tests.cs`, `RealDataIsolation.cs` reset hook, and `Runtime/SelfTests/EquipmentMarksSelfTest.cs`.
- `811a3f317` — **Progress-based timeout in `ShopDriver`**: fixed a real bug caught in the first live O'aka run where clicking a Favourite pinned from game index 50+ timed out `SelectRow`'s fixed 4 s wall-clock cap at row 25; switched `SelectRow`/`SellBatch` to progress-based stall timeouts (`maxAttempts = 250`) and added a matching EditMode test.
- `49db022a9` — **Anchored `.shop-detail-bottom`**: added `margin-top: auto;` after inspecting `21x9-07-shop-after-sell-marked.png` showed the Sell / Sell Marked buttons jumping to the top of the right pane on empty sold rows.
- `212abf3ea`, `fbff24146`, `5f68e8f63`, `ee8aa0d84` — **Self-test refinements**: checked `EquipUsed` (77 → 75) and `DisplayToGame[0]` after sell-all, selected O'aka's `Leave` dialogue choice to return to field control, prepped marks on all party members, and paced the battle right-page Confirm across slide-in.

## FieldMenu Steady-Size Census (Class-Wide Fix)

| Page | Stylesheet | Pre-fix behavior | Status |
| --- | --- | --- | --- |
| `EquipmentPage` | `ffxu-equipment.uss` | Content-sized (`514`–`616 px`, `102 px` jump); Armour card shifted `5 px` | Fixed (`680 px`, `max-height: 92%`; `.equip-slot-card` `132 px`; `.equip-lower` `196 px`) |
| `AeonsPage` | `ffxu-equipment.uss` | Inherited content-sized `.equip-panel` | Fixed (inherits `.equip-panel` `680 px`) |
| `CustomizePage` | `ffxu-equipment.uss` | Inherited content-sized `.equip-panel` | Fixed (inherits `.equip-panel` `680 px`) |
| `ItemsPage` | `ffxu-items.uss` | Content-sized across Use / Sort / Key Items | Fixed (`640 px`, `max-height: 92%`; `FitList`/`FitTargets` clamped) |
| `AbilitiesPage` | `ffxu-abilities.uss` | Content-sized across 1–12+ abilities | Fixed (`640 px`, `max-height: 92%`; `FitLists` clamped) |
| `StatusPage` | `ffxu-status-overdrive.uss` | Content-sized across pages/members | Fixed (`680 px`, `max-height: 94%`; `FitSubList` clamped) |
| `OverdrivePage` | `ffxu-status-overdrive.uss` | Content-sized across modes/skills | Fixed (`680 px`, `max-height: 94%`; `FitSubList` clamped) |
| `ShopView` | `ffxu-shop.uss` | Content-sized (`358`–`517 px`, `159 px` jump) | Fixed (`640 px`, `max-height: 94%`; `.shop-detail-bottom` anchored) |
| `FormationView` | `ffxu-formation.uss` | Fixed layout | Already steady |
| `ConfigPage` | `ffxu-config.uss` | Fixed layout | Already steady |
| `HelpPage` | `ffxu-help.uss` | Fixed layout | Already steady |

## Tests That Failed First (TDD Red → Green)

Ran `tools/unity.sh test EditMode "EquipmentMarksSteadySizeTests"` before any layout fix:
- `EquipmentPageKeepsOneSteadyHeightAcrossWeaponArmourAndCompare(1920,1080)`: **FAILED** — Weapon list-open `616.0 px` vs Armour slot-select `514.0 px` (`102.0 px` jump).
- `EquipmentPageKeepsOneSteadyHeightAcrossWeaponArmourAndCompare(2560,1080)`: **FAILED** — `616.0 px` vs `514.0 px` (`102.0 px` jump).
- `EquipmentPageKeepsOneSteadyHeightAcrossWeaponArmourAndCompare(1280,720)`: **FAILED** — `616.0 px` vs `514.0 px` (`102.0 px` jump).
- `ShopPanelKeepsOneSteadyHeightBetweenShortBuyAndLongSellLists`: **FAILED** — short Buy `358.0 px` vs long Sell `517.0 px` (`159.0 px` jump).

After adding the outer steady heights, the first green-attempt run also caught a `5.0 px` vertical shift of the Armour slot card (`585.0 → 580.0 px` at 1080p, `414.0 → 409.0 px` at 720p) when Weapon abilities wrapped; fixing `.equip-slot-card` to `height: 132px` brought all `391 / 391` EditMode tests to **PASS**.

## Lua Modding API 21

- Bumped `ModManifest.CurrentApi` from `20` to `21` and exposed read-only `ffxu.equip_marks` (invisible to `api <= 20` mods):
  - `ffxu.equip_marks.get(slot)` — returns `"sale"`, `"favourite"`, or `nil` (accepts raw slot `0..199` or game gear id `0x5000..0x50c7`).
  - `ffxu.equip_marks.all()` — cached read-only array of `{ slot, mark, name_id, owner, is_armor, slots, abilities }`.
  - `ffxu.equip_marks.counts()` — cached read-only `{ sale, favourite, total }`.
- **Rationale:** Matches FFXU's read-only mod contract — tracker/checklist/overlay mods can display marked gear counts or highlight marked items without mutating save-side user data, and per-mod version caching keeps repeated calls zero-allocation when marks have not changed. Documented in `docs/modding.md`.

## Pictures Looked At (All 22 Inspected)

All screenshots were captured live on `x-left` using developer save `#55` (Macalania Woods O'aka weapon shop + Thunder Plains battle `34,0,0`), saved under `.scratch/equip-marks/shots/`:

**21:9 (`2560×1080`, headless Vulkan on `x-left`):**
- `21x9-00a-equip-weapon-remastered.png` & `21x9-00b-equip-armour-remastered.png`: Wakka's Equipment page in Remastered look (Weapon list open with Compare + 3D blitzball preview vs Armour slot-select with 4 rows + 3D armguard preview). Outer panel is pixel-identical (`680.0 px`, `span=0.0 px`), Weapon and Armour cards stay anchored in the exact same position, no clipping.
- `21x9-01-equip-marked-remastered.png` & `21x9-02-equip-marked-classic.png`: Marked Equipment list in both Remastered teal glass and Classic PS2 navy (sharp corners, yellow active pill). Amber `$` badges on `Switch Hitter`, `Scout` (Equipped), and `Fire Ball` and gold `★` badge on `Switch Hitter` render crisply; footer shows `Z Mark (Sale/Fav)`.
- `21x9-03-shop-sell-remastered.png` & `21x9-04-shop-sell-classic.png`: O'aka Weapon & Armour Shop Sell tab (`640.0 px`, identical to Buy tab) in both looks. Gold `★ Switch Hitter (Wakka) 56 G` is pinned to row 0; amber `$ Switch Hitter (Wakka) 243 G` shows on row 6; `Sell Marked (2)` button sits beside `Sell` with footer hint `Z Sell Marked (2)`.
- `21x9-05-shop-fav-guard.png`: Clicking Sell on selected row `▸ ★ Switch Hitter (Wakka)` opens `Sell favourite "Switch Hitter"?` (`Marked as a favourite · +56 Gil (Gil: 66,320 → 66,376)`), defaulting to `No`; dark star on gold badge remains high-contrast while selected.
- `21x9-06-shop-sell-marked-confirm.png`: Clicking `Sell Marked (2)` opens `Sell all 2 marked items?` (`+528 Gil (Gil: 66,320 → 66,848)` / `Equipped gear and favourites are kept.`), defaulting to `No`.
- `21x9-07-shop-after-sell-marked.png`: After confirming Yes, header updates to `Gear 75/200` and `66,848 Gil` (exact `+528 Gil`), worn `$ [E] Scout (Wakka)` is kept, `Sell Marked` is disabled, and the `Sell` / `Sell Marked` bar stays anchored cleanly at the bottom of the right pane.
- `21x9-08-battle-weapon-remastered.png` & `21x9-09-battle-weapon-classic.png`: Tidus's Battle Weapon list in Thunder Plains in both looks. Gold `★ M-Steel` is pinned to row 0; currently selected row `▸ $ Twilight Steel` shows high-contrast amber `$` while the Compare pane accurately compares `Equipped: Tri-Steel` vs `Selected: Twilight Steel`.

**16:9 (`1600×900`, `--exclusive` windowed Vulkan on `x-left`):**
- `16x9-00a-equip-weapon-remastered.png`, `16x9-00b-equip-armour-remastered.png`, `16x9-01-equip-marked-remastered.png`, `16x9-02-equip-marked-classic.png`, `16x9-03-shop-sell-remastered.png`, `16x9-04-shop-sell-classic.png`, `16x9-05-shop-fav-guard.png`, `16x9-06-shop-sell-marked-confirm.png`, `16x9-07-shop-after-sell-marked.png`, `16x9-08-battle-weapon-remastered.png`, `16x9-09-battle-weapon-classic.png`: All 11 views match the 21:9 results cleanly at 16:9 with balanced margins, zero clipping, `0.0 px` height span on Equip (`680.0 px`) and Shop (`640.0 px`), crisp `$` / `★` glyphs in both looks, and clear modal/battle framing.

## Cost (`--exclusive` Windowed Vulkan Run on `x-left`, `1600×900`)

GPU quiet check & monitor line from `tools/xleft.sh --host x-left run --exclusive --timeout 240 --size 1600x900`:
> `GPU during the run: others 0.6% on average, 1.0% at most (20:16:09 gnome-shell:1.0), over 26 samples; GPU busy 45% on average; shader clock 800-1535 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 27% at most`

| Scene (5 s uncapped) | Frames | Main-thread work minus waits | Render thread | GPU | UI view (Render+Pump) | GC |
| --- | ---: | --- | --- | --- | --- | --- |
| Field shut | 1,741 | mean **2.617** / p95 **3.687** / p99 3.972 ms | mean **0.827** / p95 **1.112** / p99 1.251 ms | mean **1.986** / p95 **2.856** / p99 2.868 ms (n=1,730) | mean 0.0003 / p95 0.0005 ms | 152 B/frame |
| Equip open (marked) | 1,168 | mean **3.974** / p95 **4.498** / p99 4.882 ms | mean **1.003** / p95 **1.276** / p99 1.341 ms | mean **2.978** / p95 **3.499** / p99 3.517 ms (n=1,162) | mean 0.0845 / p95 0.1064 ms | 162 B/frame |
| Shop Sell open (reordered + marked) | 1,330 | mean **3.400** / p95 **3.935** / p99 4.366 ms | mean **1.032** / p95 **1.294** / p99 1.705 ms | mean **2.592** / p95 **3.450** / p99 3.471 ms (n=1,329) | mean 0.0326 / p95 0.1488 ms | 1,228 B/frame |

Reconciliation and mark lookups add negligible overhead (`0.03–0.08 ms` total UI view work per frame; `+10 B/frame` GC on open Equip page).

## Checks Run

1. `tools/unity.sh check` — **PASS** (`FFXU compile ok`, 0 errors).
2. `tools/unity.sh test EditMode "Equipment|Shop|GearRow|BattleMenu|BattleEnd|Modding|FfxuKeys|FieldMenuPages|AeonsPage|AbilitiesPage"` — **PASS** (`391 passed, 0 failed, 0 skipped`).
3. `tools/unity.sh build linux64` — **PASS** (`FFXU build linux64: Succeeded (0 errors)`, `no imported level in the build`).
4. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks tools/xleft.sh --host x-left run --headless --timeout 180 --size 2560x1080 -- --devsave=55 --selftest-equip-marks --shop-warp=-1 --shop-actor=8410 --shop-choice=0 --equip-marks-shots=shots --shot-prefix=21x9` — **PASS** (`exit 0`, 0 log-scan errors; steady height `span=0.0`, reload persistence `key=dev-55 count=4`, favourite guard OK, sell-all `2 sold`, `EquipUsed 77->75`, `gil=+528`, battle weapon list `row0=Favourite`, `hasForSale=True`).
5. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks tools/xleft.sh --host x-left run --exclusive --timeout 240 --size 1600x900 -- --devsave=55 --selftest-equip-marks --shop-warp=-1 --shop-actor=8410 --shop-choice=0 --equip-marks-shots=shots --shot-prefix=16x9 --equip-marks-cost=5` — **PASS** (`exit 0`, 0 log-scan errors; same assertions + exclusive GPU/render/main-work cost samples).
6. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks tools/xleft.sh --host x-left sweep 7 15 27` — **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.263`; saves `7: 9.263`, `15: 6.893`, `27: 6.681`).
7. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks tools/xleft.sh clean --all` — **PASS** (`Removed /data/shared/ffxu-runs/equip-marks (650M)`).
8. `python3 -I tools/check-privacy.py` — **PASS** (`privacy: clean`).

## Leftovers in `.scratch/`

- `.scratch/equip-marks/PROMPT.md` (lane prompt)
- `.scratch/equip-marks/REPORT.md` (this report, committed)
- `.scratch/equip-marks/shots/` (22 verified PNG screenshots cited above: `16x9-*.png` and `21x9-*.png`)
- `.scratch/player-builds/` (Unity player build state stamps left by `tools/unity.sh build linux64`)
