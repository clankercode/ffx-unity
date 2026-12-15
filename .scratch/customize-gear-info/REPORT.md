ready f7d6c586b

# B410 customize-gear-info

## Cause and class audit

`native/ffx-unity-core/src/extra_menus.rs` (`gear_ext`) passed only byte 6 (`equipped_by`, `0xff` when unequipped) into `RowExt` and never computed the piece's sell price. `CustomizeModel.BuildGear` and `CustomizeModel.BuildPiece` (`ExtraMenusModel.cs`) then formatted `e.EquippedBy != 0xff ? t.Member(e.EquippedBy) : ""` as the character name, leaving unequipped gear blank and giving no equipped distinction.

Full-repo audit of `RowExt.EquippedBy` / gear-owner sites:
- Fixed: `CustomizeModel.BuildGear`, `CustomizeModel.BuildPiece` (`ExtraMenusModel.cs`) — both used `EquippedBy` for owner name.
- Checked clean: `AeonsModel` / `TutorialPage` (never read `EquippedBy`); `EquipmentModel` (scoped to selected member, uses `EquippedBy` only for `EquippedByOther` swap badge and `EquippedByCurrent` for `"Equipped"`); `ItemsModel` (uses `OwnerChr` + `"E"` pill); `ShopModel` (uses `OwnerChr` + `"[E] "`); `BattleEndView` (uses `WonGearCard.Record.Character` + worn lookup); `StatusOverdriveModel` (worn weapon/armour of active member only); `ModHost.Api8.cs` (`ffxu.menus.extra()` exposes `EquippedBy` specifically as `worn_by`).

## Changes

- `18742048c` `lane(customize-gear-info): add owner_chr and sell_price to FXXM v3` — extended `RowExt` from 12 to 20 bytes (`"FXXM"` v3, 3300 bytes) with `owner_chr` (record byte 4) and `sell_price` (`crate::shop::with_gear_prices`, `SELL_UNKNOWN` when unavailable, `0` when unsellable). Updated `native/include/ffx_unity_extra_menus.h`, `native/ffx-unity-core/src/extra_menus.rs`, `native/ffx-unity-core/src/abi/extra_menus.rs`, `native/ffx-unity-core/tests/smoke.c`, `Interop/FfxGame.ExtraMenus.cs`, `Runtime/UI/FieldMenu/ExtraMenusState.cs`, and rebuilt/installed `libffx_unity_core.so`.
- `f7d6c586b` `lane(customize-gear-info): show owner, equipped, price and marks on Customize` — added shared `SellValue.RowText(uint, bool)` / `CardText(uint, bool)` overloads (`WonGearCard.cs`), `GearIdentity.FromExtraMenusGear` / `FromExtraMenusPiece` (`EquipmentMarksStore.cs`), owner name + Equip-style `Equipped` pill (`.equip-badge-equipped` / `.equip-row-worn`) + shortened row price + exact card price + B391 `$`/`★` marks (`.ui-gear-mark`) across `ExtraMenusModel`, `ExtraStyledPage`, `CustomizePage`, `ffxu-aeon-pages.uss`, and `ffxu.uss`; widened Customize gear list column (`.xm-customize-gear .xm-left-col { width: 56%; }`); added `CustomizeGearInfoTests`, `--aeon-skip-aeons` and gear-info assertions in `AeonPagesSelfTest`, and updated `docs/dev-tools.md`.
- B391 marks note: `GearRowParts` is coupled to `MenuList` / `ffxu-battle-results.uss`, whereas Customize uses `ExtraRowList` / `ffxu-equipment.uss`; reusing `EquipmentMarksStore`, `EquipmentMarkText`, `SellValue`, and `.ui-gear-mark` directly made showing `$`/`★` on Customize rows and the slot card lightweight (~25 lines) in both looks.
- Lua note: stayed in C# because Customize is an existing `ExtraStyledPage` fed by `"FXXM"` and `ffxu.menus.extra()` already exposes `worn_by` accurately without a Lua API bump.

## Tests that failed first

- `CustomizeGearInfoTests.UnequippedPieceNamesItsOwnerAndOnlyWornPieceShowsEquippedMark` ran before implementation and failed with: `unequipped gear row must still show owner name: Expected "Auron", But was <string.Empty>` (14/15 passed, 1 failed).

## Pictures inspected

- Owner reports (read-only): `2026-12-15_2140_mtgz01/screenshot.png` (Customize gear list in Remastered 85%: only worn `Taming Sword` / `Yellow Shield` showed `TIIIIIDUS`, unequipped pieces had blank wearer, no equipped mark, no gil value; `Muted Steel` card had blank wearer) and `2026-12-15_2141_mtgz01/screenshot.png` (only worn `Beastmaster` / `Defending Bracer` / `Dragoon Lance` showed names, with no equipped pill).
- Live stills (`--devsave=109`, `.scratch/customize-gear-info/stills/`):
  - `customize-16x9-85-remastered.png` & `customize-16x9-85-classic.png` (1920×1080, 85%): all 13 visible rows name their character (`Wakka`, `Tidus`, `Auron`, `Yuna`, `Rikku`, `Lulu`, `Kimahri`); `Taming Sword` shows teal `Equipped` pill (`#84c8ba` Remastered, `#9be4ff` Classic) + `2,343 G`; prices under 10k exact (`9,037 G`, `7,931 G`), ≥10k shortened (`14k G`, `25k G`); celestials (`World Champion`, `Brotherhood`, `Masamune`) omit row price and card shows `CELESTIAL`, `Wakka`, `Cannot be sold`.
  - `customize-16x9-150-remastered.png` & `customize-16x9-150-classic.png` (1920×1080, 150%): 9 visible rows, zero clipping/truncation, `Taming Sword` `2,343 G` `Equipped` `Tidus` fits cleanly on one line.
  - `customize-21x9-85-remastered.png`, `customize-21x9-85-classic.png`, `customize-21x9-150-remastered.png`, `customize-21x9-150-classic.png` (2560×1080, 85% & 150%): panel centered cleanly, all columns aligned with zero overflow in both looks.
  - `customize-16x9-85-abilities.png`: left card for unequipped `Serum Ring` shows `ARMOUR`, `Yuna`, `Sells for 1,743 G`, 3 slots; right abilities list, cost card, and `COMPARE` pane (`Serum Ring` → `Serum Ring + Fire Eater`) intact.

## Cost (x-left `--exclusive`, Vulkan, 1861×1024, `--devsave=109`, `--aeon-cost=3`)

`GPU during the run: others 0.6% on average, 1.2% at most (22:49:25 gnome-shell:1.2), over 10 samples; GPU busy 36% on average; shader clock 800-1170 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 28% at most`

- Shut (`n=784`, 0 page calls): main-thread work mean `3.32 ms` / p95 `8.60 ms`; render thread mean `1.35 ms` / p95 `2.01 ms`; GPU mean `2.58 ms` / p95 `3.72 ms`; pages `0.0000 ms`.
- Open Customize (`n=383`, 564 page calls): main-thread work mean `7.40 ms` / p95 `8.21 ms`; render thread mean `1.39 ms` / p95 `1.66 ms`; GPU mean `4.49 ms` / p95 `4.56 ms`; pages own work mean `0.0228 ms` / p95 `0.0494 ms`; `pages-gc 0 B/frame over 564 calls (0 with bytes)`.

## Checks

- `tools/native.sh test` — pass (0 failed, 0 game-gated tests skipped; 770 `ffx-unity-core` lib tests including `extra_menus::tests::customize_gear_reads_owner_equipped_and_sell_price`, `encode_v3_gear_and_row_extras`, `abi::extra_menus`, `abi::core::tests::c_header_calls_the_library` / `smoke.c`).
- `tools/native.sh clippy && tools/native.sh build linux && tools/native.sh install-unity linux` — pass (`ffxu_extra_menus_state` verified via `nm -D`).
- `tools/unity.sh check` — pass (`FFXU compile ok`).
- `tools/unity.sh test EditMode "ExtraMenus|Customize|Equipment|GearRow|WonGear|NativeExports|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — pass (147/147 passed, 0 failed; `RealDataIsolation` logged inconclusive teardown notice due to concurrent owner player PID writing a quick save, exit 0).
- `tools/unity.sh build linux64` — pass (`Succeeded (0 errors)`).
- Live Customize runs (`--devsave=109 --selftest-aeon-pages --aeon-skip-aeons --no-aeon-preload --aeon-need=customize`): 4/4 x-boss stills runs + 1 x-left `--exclusive` cost run all PASS (`total=26 names=26 owners=26 equipped=6 priced=22`, 0 exception/error lines).
- `python3 -I tools/check-privacy.py` — `privacy: clean`.
- Box cleanup: `tools/xleft.sh --host x-boss clean --all` (258M removed) and `tools/xleft.sh clean --all` (216M removed).

## Left in `.scratch/customize-gear-info/`

- `PROMPT.md`, `REPORT.md`, `xleft-cost.log`, `xleft-cost.gpu-others.txt`, and `stills/` (9 cited PNGs).
