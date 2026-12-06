ready 2352d212

# Lane B102 `shop`: Item & Weapon/Armour Shops

## What was built

- **Native read-only reader** (`ffxu_shop_state`, `"FXSH"` v1; `native/ffx-unity-core/src/shop.rs`, `abi/shop.rs`, `native/include/ffx_unity_shop.h`): lock-free while closed; reads `g_TkMenuMainMask` (`0x0184_08ec`: `0x1000` weapon slot `0xc`, `0x2000` item slot `0xd` in `0x0184_0888`), help (`0x0184_1c00`), sub-cmd (`0x023c_c128`), yes/no (`0x023c_c120`), sell list (`0x0159_7770`), `ATEL_SHOP_RATIO` (`0x0132_6b6c`), `ply_save` (`0x0113_205c`), item shop (`0x0186_ac20..0x0186_ac40`), and weapon shop (`0x0186_aaf0..0x0186_abac`). Never writes guest memory; `ffx-import` adds `8 => "a_ability"`.
- **C# state/model/driver & view**: `FfxGame.Shop.cs`, `Runtime/UI/Shop/{ShopState,ShopModel,ShopDriver,ShopView}.cs`, `ffxu-shop.uss`, `MenuList.HoverSelects`, `FieldMenuBackdrop.cs` (B30 backdrop in Remastered, off in Classic), `Ui.cs`, `docs/dev-tools.md`. `ShopModel` reuses B80 `GearCompareModel.FormulaWords` and logs once per state change. `ShopDriver` sends scan codes only while open (B29), enforces B70/B85 hover-only + click-select/confirm, avoids `BuyConfirm`→`EquipConfirm` bleed, and lets Esc/Back step out (B7). Kept in C# until B91 Lua UI lands; state/model/driver stay view-independent, and `"Shop state for Lua mods"` is in `docs/lanes/BACKLOG.md`.

## Live checks on `x-left`

- **Quick save #23** (`ffx_q23-merchant`, Kilika `ptkl02`, `actor 8231`, `weapon shop=1`, `ratio=100`, 16:9 & 21:9): bought `Hunter’s Sword` (`gil 568→318`, `-250`, `equip 42→43`), sold `Longsword` (`gil 318→330`, `+12`, `equip 43→42`); B80 compare, Remastered/Classic, B30 backdrop, Cancel exit passed (`q23-*.png`).
- **O’aka XXIII** (`devsave=55`, `mcfr04`, `actor 8410`, `shop=21`, `ratio=200`, 16:9 & 21:9): weapon shop bought `Sonic Steel` (`gil 66,320→54,220`, `-12,100`, `equip 77→78`), sold `Twilight Steel` (`gil 54,220→54,988`, `+768`, `equip 78→77`); item shop bought `1× Potion` (`-100`, `held 83→84`), sold `1× Potion` (`+12`, `held 84→83`), 130% UI scale fit inside 21:9 (`1120×418` in `1292×554`) (`oaka-*.png`).
- **Rin’s agency** (`devsave=56`, `maca01`, `ratio=100`): item shop bought & sold `1× Potion` (`-50`/`+12` gil, `held 81→82→81`).
- **60 fps clips** (`1280×720` Vulkan, `ffmpeg -framerate 60 -vf vflip`): `clip-mouse.mp4` (201 frames, 0 skipped) and `clip-pad.mp4` (271 frames, 0 skipped), each buying `2× Potion` (`-200` gil, `held 83→85`).

## Checks & leftovers

- `tools/native.sh clippy`: 0 warnings; `tools/native.sh test`: **295 passed, 0 failed** (3 ignored).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode`: **1,492 passed, 0 failed, 7 skipped** at `4f2b03a6`; at `2352d212` **1,508 passed, 7 skipped** (`ShopTests` 7/7, `FieldMenuBackdropTests` 24/24) with only timing flake `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` (105.8/115.8 ms vs 100 ms under 3-slot load).
- `python3 -I tools/check-privacy.py`: clean.
- **Kept in `.scratch/shop/`**: 11 PNGs (`q23-*.png`, `oaka-*.png`), `clip-mouse.mp4`, `clip-pad.mp4`, `PROMPT.md`, `REPORT.md`. Temporary quick-23 copies and `x-left`/`x-boss` run folders deleted.
- **Known / next:** Wantz (`devsave=91` `mtgz01`) shares the same shop controllers/tables (not run separately); B91 can bind `ShopState`/`ShopModel`/`ShopDriver` directly.
