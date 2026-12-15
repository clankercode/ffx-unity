land
reviewed head 90d9390ed

# Independent Review: B410 customize-gear-info

Merged `ffxu-dev` (`bed82cb98`) cleanly in `d4ae7429b`, reviewed `git diff ffxu-dev...HEAD` across all native, C#, USS, and test files, fixed one real bounds bug plus a test-override rebuild-key miss in `90d9390ed`, and verified native, EditMode, and live Customize / Equipment / Weapon Shop Sell parity on `--devsave=109`.

## Findings

1. **Out-of-range owner index fell back to `"#N"` instead of empty (fixed in `90d9390ed`).** `CustomizeModel.OwnerOf`, `BuildGear`, and `BuildPiece` (`ExtraMenusModel.cs`) checked `!= 0xff` rather than `< 18` (0..7 party/Seymour + 8..17 aeons, matching `ItemsModel.cs`). Any out-of-range owner byte (`18..254`) called `UiText.Member`, which renders `"#18"` / `"#254"` instead of no name. Also updated `CustomizePage.ExtraRebuildKey` to respect `MarksOverride` when set.
2. **FXXM v3 ABI verified exact across all boundaries.** Header (`native/include/ffx_unity_extra_menus.h`), Rust encoder (`native/ffx-unity-core/src/extra_menus.rs`), C ABI (`src/abi/extra_menus.rs`), `smoke.c`, `FfxGame.ExtraMenus.cs`, and `ExtraMenusState.cs` all agree on `"FXXM"`, version `3`, `RowExt` 20 bytes (`owner_chr` at `+12`, 3 spare zero bytes, `sell_price` `u32` LE at `+16..20`), `Gear` 28 bytes (`3072..3100`), `Dialog` 200 bytes (`3100..3300`), total `3300` bytes. `ExtraMenusState.Parse` clears state and refuses null, short, and v2 buffers; `ffxu_extra_menus_state` refuses null game, null buffer, and `cap < 3300`. All other `"FXXM"` readers (`AeonsPage`, `TutorialPage`, `ModRuntime` / `ffxu.menus.extra()`) use `ExtraMenusState.WireBytes` and work cleanly.
3. **Owner names, equipped mark, sell prices, B391 marks, and cost verified.**
   - `owner_chr` reads save record byte `+4` (`ms_get_save_weapon`), not guessed from weapon type; Kimahri, Auron, aeons (8..17), unowned (`0xff`), and out-of-range (`>= 18`) all behave accurately; language switches invalidate `ExtraStyledPage.Key`.
   - Equipped mark (`r[6] != 0xff`) renders only on currently worn pieces; live equip changes mutate FXXM bytes hashed by `ExtraStyledPage.Key` and update rows + slot card without reopening Customize.
   - Sell price uses `crate::shop::GearPrices::sell_price` (`flags & 0xd != 0` -> `0`, else quarter of `gear_value_of` from `arms_rate.bin`), identical to Weapon Shop Sell and B360 Battle Results; `SellValue.RowText`/`CardText` overloads preserve all existing callers; celestials (`0x04`) and key gear (`0x08` Brotherhood) omit row price and show `"Cannot be sold"` on the card.
   - B391 `$`/`★` marks render on Customize rows and slot card in Remastered and Classic looks; no overflow across 16:9 85%/150% and 21:9 85%/150%.
   - Steady-state `RenderCore` hits `_hasKey && key == _key` with zero per-frame UI work/allocation; `Dots` reuses `EquipmentModel.SlotDots`.

## Fixes

- `d4ae7429b` `lane(customize-gear-info): merge ffxu-dev` — brought branch up to `ffxu-dev` (`bed82cb98`).
- `90d9390ed` `lane(customize-gear-info): hide out-of-range owner indices and fix key` — bounded `CustomizeModel.OwnerOf` / `BuildGear` / `BuildPiece` to `< 18`, respected `MarksOverride` in `CustomizePage.ExtraRebuildKey`, and added 3 tests (`OutOfRangeOrUnownedOwnerShowsNoNameAndAeonOwnerShowsItsName`, which failed first with `Expected <empty>, But was "#18"` at 22/23, plus `EquippedChangeUpdatesRowAndCardWithoutReopenAndChangesRebuildKey` and `OwnerNamesFollowGameLanguageAndInvalidateRebuildKey`).

## Checks

- `tools/native.sh clippy` — pass (0 warnings).
- `tools/native.sh test linux` — pass (0 failed, 0 game-gated tests skipped; `ffx-unity-core` lib 770 passed / 2 ignored, `ffx-import` 72 passed, all integration tests + `smoke.c` passed).
- `tools/native.sh build linux && tools/native.sh install-unity linux` — pass (`libffx_unity_core.so` installed at `90d9390ed`; `nm -D` verified `ffxu_extra_menus_state`).
- `tools/unity.sh check` — pass (`FFXU compile ok` at `90d9390ed`).
- `tools/unity.sh test EditMode "ExtraMenus|Customize|Equipment|GearRow|WonGear|SellValue|NativeExports|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — pass (151/151 passed, 0 failed; exit 0).
- `tools/unity.sh build linux64` — pass (`Succeeded (0 errors)` at `90d9390ed`).
- Live cross-check on `x-boss` (`--headless`, `--devsave=109`, `1920x1080`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/customize-gear-info-review`):
  - Customize (`--selftest-aeon-pages --aeon-skip-aeons --no-aeon-preload --aeon-need=customize`): PASS (`total=26 names=26 owners=26 equipped=6 priced=22`, 0 exceptions).
  - Equipment (`--selftest-equipment-page`): PASS (`members=7`, 0 exceptions) — every worn piece in Customize's 26-row window (`Taming Sword` Tidus, `Elemental Armguard` Wakka, `Red Armlet` Kimahri, `Beastmaster` & `Barrier Bracer` Auron, `Buccaneer` Rikku) matches Equipment 1:1.
  - Weapon Shop Sell (`--selftest-shop=weapon --shop-warp=307 --shop-actor=8241 --shop-choice=2`): PASS (0 exceptions) — every visible row matches Customize 1:1 (`World Champion` Wakka unsellable, `Brotherhood` Tidus unsellable, `Masamune` Auron unsellable, `[E] Taming Sword` Tidus `2,343 G`, `Serum Ring` Yuna `1,743 G` with exact `+1,743` gil paid on sale, `Colossus` Rikku `13,556 G` -> `14k G`, `Shimmering Blade` Auron `9,037 G`, `Chronos Cait Sith` Lulu `7,931 G`, `Mage Hunter` Kimahri `6,037 G`).
- `python3 -I tools/check-privacy.py` — `privacy: clean`.
- Cleanup: removed `.build/player`, `.scratch/xleft`, temp logs, and `/data/shared/ffxu-runs/customize-gear-info-review` (267M via `xleft.sh --host x-boss clean --all`).

## Stills

- Implementer stills inspected: `.scratch/customize-gear-info/stills/` (all 9 PNGs across 16:9 & 21:9, 85% & 150%, Remastered & Classic, plus abilities view).
- Review cross-check stills (`--devsave=109`, `90d9390ed`):
  - `.scratch/customize-gear-info/review-stills/customize-remastered.png`
  - `.scratch/customize-gear-info/review-stills/equip-slots-remastered.png`
  - `.scratch/customize-gear-info/review-stills/weapon-sell-remastered.png`

## Follow-ups

None required for landing. Minor non-blocking cleanup candidates if touched later:
- Update three stale doc comments mentioning FXXM `v2` (`native/ffx-unity-core/src/extra_menus.rs:880`, `ExtraMenusState.cs:115`, `ExtraStyledPage.cs:17`).
- Acquire `with_gear_prices` once per `read_customize` call instead of per row.
