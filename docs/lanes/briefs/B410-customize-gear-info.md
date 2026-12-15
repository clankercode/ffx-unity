# B410 customize-gear-info: every piece shows its wearer, an equipped mark and its sell price

Owner reports, build 197, Remastered, ×2. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load
or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15e/reports/2026-12-15_2140_mtgz01/` (Triangle › Customize, gear list): "many gear items are
   missing their player listed. also would be cool if we could show gil value (shortening to 123k when price over
   10k, like the other weapon lists)."
2. `.scratch/owner-2026-12-15e/reports/2026-12-15_2141_mtgz01/` (same page): "and this menu should show which gear is
   equiped".

## What is known

- Page: `Runtime/UI/FieldMenu/CustomizePage.cs` (wearer badge `_pieceWearer`, line ~68/167); model
  `ExtraMenusModel.BuildGear` (`Badge = e.EquippedBy != 0xff ? t.Member(e.EquippedBy) : ""`) and `BuildPiece`.
- Native: `native/ffx-unity-core/src/extra_menus.rs` `gear_ext` passes only byte 6 of the 22-byte gear record
  (`equipped_by`, 0xff when nobody wears it), so every piece not worn shows no name. The piece's character is byte 4
  (`owner_chr`), which the Equip reader already uses (`equipment.rs` `owner_chr = r[4]`, `equipped_by = r[6]`).
- Equipped state: byte 6 != 0xff (as Equip uses it).
- Gil: B360 results-gear reads sell prices from `arms_rate.bin` at boot; `WonGearCard.cs:169` has the "123k" shortener.
  B391 equip-marks shows prices and marks on Equip and shop lists (`GearRowParts`). Reuse those, don't add a third copy.

## Do

1. Every gear row names its character (owner, byte 4), as the Equip page does: add `owner_chr` to `RowExt` (ABI
   size change: header, `abi/*.rs`, C# struct, tests) and check every other page that shows `RowExt.EquippedBy` as a
   name (fix the class; list them).
2. An equipped mark on rows worn now (same glyph/style as the Equip page's equipped mark) and on the slot card.
3. The sell price on each row, shortened like the other gear lists (≥10,000 → "123k"; one shared formatter).
4. B391's sell/favourite marks show here too if `GearRowParts` makes that free; say if not.
5. Tests that fail first: wearer/equipped from a synthetic record set, the price formatter boundaries.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ExtraMenus|Customize|Equipment|GearRow|WonGear|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`; native tests if `extra_menus.rs` changes.
- Live stills of Customize with a developer save that has several characters' gear (16:9 and 21:9, UI scale 85% and
  150%), `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/customize-gear-info`. Developer saves only.
