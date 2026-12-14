land
reviewed head dab3ea134

## Findings

1. **Blocker — sell value unknown until a weapon shop opened (`shop.rs`, `game.rs`, `spoil_gear.rs`, `ResultsGearSelfTest.cs`) — FIXED in `49d426014` and `dab3ea134`.**
   - **Where the sell price comes from:** in `FFX.exe`, `MenuWShop_Ctrl` (`0x008d6e40`) loads category `0x2f` part 0 via `TkCdReadNB(0x2f, 0, [WSHOP_PRICE_TABLE])`. `cdrom.fnd` maps category `0x2f` part 0 to `ffx_ps2/ffx/master/jppc/battle/kernel/arms_rate.bin` (a 556-byte, single-segment kernel Excel table in `data/FFX_Data.vbf`, identical to `inpc`, with 4-byte little-endian `u32` base values for all 134 auto-ability IDs `0..=133`, matching `a_ability.bin`). `MenuShop_WeaponSellPrice` (`0x008d9410`) returns `0` when save-record flags `+3 & 0xd != 0`, else `AbmapQuarterOrOne(AbmapScaledLevelValue(sum, slots, empty))` using the `.rdata` float scales at `0x00b3eb58`/`0x00b3eb94`/`0x00b3eb98` (`1.5, 3.0, 5.0`) and `100,000` for four empty slots (yielding `25,000` gil).
   - **Fix (`49d426014`):** `shop::load_gear_prices_from_game` reads `arms_rate.bin` read-only from `data/FFX_Data.vbf` via `ffx_vbf::Archive` + `ffx_kernel::Table::parse` at game boot in `game::run_game` (with bounds-checked `arena.is_mapped` reads for the `.rdata` scales, falling back to `[1.5, 3.0, 5.0]`), populating the cached `GearPrices` immediately without visiting a shop. Out-of-range ability IDs fall back to segment 0's first record, matching `TkMn2GetExcelData` / `MsGetExcelData`. If a weapon shop later reaches a ready state (`7..=0x21`), `keep_gear_prices` refreshes the cache once from `WSHOP_PRICE_TABLE` so any modded `arms_rate.bin` loaded by the game takes effect too.
   - **How it was confirmed:**
     - Native test `shop::tests::gear_prices_load_from_game_data_without_shop_and_match_shop_sell_list` loads `arms_rate.bin` from `FFX_Data.vbf` without a shop and checks 8 cases (weapons and armour, 0–4 slots, 0–4 abilities, 4 empty slots -> 25,000, unsellable flag -> 0) against `shop::read`'s Sell list and `spoil_gear::read`: exact match on all 8.
     - Live weapon shop check (`--selftest-shop=weapon --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1,0`, shot `.scratch/results-gear/review-shots/weapon-sell-devsave82.png`): verified every visible Sell list row across weapons and armour (1–4 slots, 1–4 abilities, plus an unsellable 4-ability weapon showing `—`), and `FFX.exe` itself paid the exact matching gil delta (`+768` gil on the sold 2-slot weapon; bought 2-slot weapon priced at `9,075` gil listed at `2,268` gil = `9,075 / 4`); devsave 82's full 91-piece inventory covers 22 `(kind, slots, filled, unsellable)` shapes across 0–4 abilities for both weapons and armour.
     - Live battle results without visiting any shop (`--selftest-results-gear --devsave=79 --battle=17,0,1`): every run shows the dropped weapon's slot dot and sell price (`187 G`, `record=sells for 187`, `1 with a known price`).
   - **Self-test guard (`dab3ea134`):** `ResultsGearSelfTest` now fails if any won piece reports `SELL_UNKNOWN` (`0xffffffff`), and stale interop/doc notes were updated.

2. **Native safety audit (B363 context) — clean after `49d426014`.**
   - `shop.rs`, `spoil_gear.rs`, and `abi/battle.rs` never write to guest memory: every guest read goes through `Overlay` (backed by `Arena::is_mapped`) or direct `arena.is_mapped(addr, 4)` checks.
   - `ffxu_battle_end_gear` validates `out != null`, `cap >= 24`, caps copy length to whole records `<= cap`, and returns `0` without writing when no game or battle is active.
   - Tightened in `49d426014`: moved `keep_gear_prices` after `if !ready { return; }` so closing/unready shop states (`0..=6`, `0x22..=0x24`) never read stale `WSHOP_PRICE_TABLE` pointers; matched `AbmapScaledLevelValue` returning `0` for `slots > 4`; boxed `[u32; 0x1000]` off the stack; serialized static-cache unit tests against parallel races.

3. **Rows, layout, alignment & allocations (`BattleEndView.cs`, `MenuList.cs`, `WonGearCard.cs`, `ffxu-battle-results.uss`) — FIXED in `e2e45dfa6`.**
   - **Stale `AnyTwoLine` on shrink/reset:** `GearRowParts.RefreshLayout` only updated `AnyTwoLine` when an individual shown row flipped `p.TwoLine`, leaving `AnyTwoLine = true` when a subsequent list shrank past a two-line row; `Reset()` also kept prior `AnyTwoLine` and `br-gear-two-line` classes across opens. Fixed to update `AnyTwoLine` whenever `any != AnyTwoLine` and clear per-row classes in `Reset()`.
   - **Empty second line when `facts == 0`:** a row with 0 slots and no sell value whose name + owner exceeded row width previously toggled `br-gear-two-line` with nothing to place on line 2. Guarded with `facts > 0f && need > have - Slack`.
   - **Per-frame `UQuery` lookups on ownerless rows:** `MenuList` creates `.ui-count` lazily, so `p.Owner ??= p.Row.Q<Label>(className: "ui-count")` re-ran every frame on rows without an owner. Added O(1) `MenuList.RowCountElement`/`RowMarkElement` accessors; verified 0 B allocated across 60 steady-state `RefreshLayout` calls via `AllocCounter`.
   - **Snap/tray sync on `Tick`:** when `_gearParts.RefreshLayout()` returned `true` on initial snap (`!LaidOut`), `ApplyAnimatedStyles` and `ApplySpoilModelsLayout` (and `_spoilsHeightAnim` when locked) could wait a frame; now synced immediately in `Tick`.
   - **One-line alignment & culture safety:** added `flex-grow: 1; min-width: 0` on `#spoils-gear .ui-row > Label.ui-copy` so dots, sell value, and owner align cleanly to the right edge alongside the `Items` column and matching `EquipmentPage`; formatted `SellValue.Abbreviate` million tenths with `CultureInfo.InvariantCulture` and fixed the `.0M` assertion in `ResultsGearRowsTests`.
   - Dots reuse `EquipmentModel.SlotDots` (`●`/`○`) and match `ffxu-equipment.uss` styling (`TheResultsRowsDrawTheFieldMenusDots` passes). Abbreviation edges (`0`, `9,999`, `10,000`, `10,499`, `10,500`, `999,499`, `999,500`, `999,999`, `1,000,000`, `1,049,999`, `1,050,000`, `1,150,000`, `12,345,678`) all verified.

## Fixes (with commits & failing-first tests)

- `06dd00b5a`: merged `ffxu-dev` into `lane/results-gear`.
- `49d426014`: load `arms_rate.bin` read-only from `data/FFX_Data.vbf` at boot, guard `keep_gear_prices` to ready shop states, match `slots > 4`, box price table, serialize cache tests. Fail-first tests: `shop::tests::{arms_rate_table_parses_and_rejects_malformed_bytes, closing_or_unready_weapon_shop_never_overwrites_gear_prices, gear_prices_load_from_game_data_without_shop_and_match_shop_sell_list}` (3 failed before -> 7/7 `shop::tests` passed after).
- `e2e45dfa6`: fix `GearRowParts` `AnyTwoLine` shrink/reset, empty second-line guard, direct `MenuList` accessors, `Tick` snap/tray sync, one-line right alignment, and culture-safe million tenths. Fail-first test: `ResultsGearRowsTests.ShrinkingOrResettingRowsClearsTwoLineHeightAndAvoidsEmptySecondLines` (failed before -> 36/36 `ResultsGearRowsTests|ResultsGearCardTests` passed after, plus `RefreshLayoutAllocatesZeroBytesPerFrameEvenWithoutOwners` at 0 B).
- `dab3ea134`: fail `--selftest-results-gear` on `SELL_UNKNOWN` and update interop/dev-tools docs.

## Checks

- `tools/native.sh clippy`: exit 0 (0 warnings).
- `tools/native.sh test linux`: exit 0, 821 passed, 0 failed, 4 ignored, 0 game-gated tests skipped.
- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: exit 0 (verified `arms_rate.bin` string in installed and built player `libffx_unity_core.so`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "BattleEnd|Spoils|Equipment|Results|Shop"`: 171 passed, 0 failed, 0 skipped.
- Live (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear-review`, `--host x-boss --headless`, developer saves only, built at `dab3ea134`, zero shop visits prior to battle):
  - `--selftest-results-gear --devsave=79 --battle=17,0,1 --results-gear-shot` at 1280×720 (`review-logs/results-gear-1280.log`), 1920×1080 (`results-gear-1920.log`), 21:9 1680×720 (`results-gear-ultrawide.log`), 162% max interface scale (`results-gear-maxscale.log`), and `--look=classic` (`results-gear-classic.log`): all 5 PASS (`1 gear rows, 0 on two lines, 1 with a known price`, `dots='●' value='187 G'`, `record=sells for 187`, 0 exceptions). Opened and visually verified all 5 PNGs in `.scratch/results-gear/review-shots/`.
  - `--selftest-shop=weapon --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1,0 --assume-focus` (`review-logs/shop-weapon-devsave82.log`): PASS; opened and verified `review-shots/weapon-sell-devsave82.png`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear-review tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255 (means 9.302, 6.891, 6.681; median / worst 6.891 / 9.302).
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`); restored Unity re-saved `Settings/*.asset`; `python3 -I tools/check-privacy.py` clean.
- Left untracked in `.scratch/results-gear/`: `review-shots/` (6 cited PNGs) and `review-logs/` (6 cited logs) alongside the implementer's prior artifacts.

## Follow-ups

- Boot-time file mods overriding `arms_rate.bin` currently take effect in battle results only after opening a weapon shop once (when `keep_gear_prices` refreshes from `WSHOP_PRICE_TABLE`); unmodded play works from frame 1.

## Owner check

Win any battle that drops equipment without visiting a shop first: each "Equipment won" row shows the field menu's slot dots (`●`/`○`) and its approximate sell value (`9,999 G` under 10k, `10k G`/`123k G` from 10k, `1.2M G` from 1M) right-aligned beside the owner, and hovering the row shows the exact gil sell price.
