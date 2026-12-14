# B360 results-gear: ability dots and an approximate gil value on the battle results' gear drops

Owner report 2026-12-14 10:08 (build 168, `mtgz01`, Remastered; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-c/reports/2026-12-14_1008_mtgz01/report.md`): "for equipment
drops list on battle results page, can we show the abilities and empty slots with the full/empty dots system we use
elsewhere? Also, approx gil value (can abbreviate values >10,000 as like 10k or 123k (for 123,000))."

## What is known

- The results screen is `Runtime/UI/BattleEndView.cs` (FFXU's own UI Toolkit view; "Equipment won" column,
  `_gearColumn`/`_gearBox`, B107 3D models beside each row).
- The dots already exist in the field menu: `Runtime/UI/FieldMenu/EquipmentModel.cs` (`EquipmentSlotCellKind`
  NoSlot / EmptySlot / filled, `EquipmentSlotSummary.Slots`) drawn by `EquipmentPage.cs` / `CustomizePage.cs`.
  Reuse that model and its look; don't make a second dot style.
- The gil value: use the game's own sell price for the piece (the same number the shop's Sell list shows; find
  where FFXU's shop view `Runtime/UI/Shop*` or the native side reads it). "Approx" means the abbreviation, not a
  guess: under 10,000 show the full number with the game's digit grouping; from 10,000 show `10k`, `123k`, and
  `1.2M` style (state the rounding rule you pick and test it).

## Do

1. Each gear row in "Equipment won" shows its slot dots (filled = ability, empty = free slot, as in the field menu)
   and its approximate sell value. Hover or the existing detail line keeps the ability names if it has them now.
2. Fits at 16:9 and 21:9, 1280×720 and 1920×1080, Interface scale 100% and the largest, with the longest weapon
   names and 4 slots; Classic and Remastered.
3. EditMode tests that fail first: the abbreviation rule (edges 9,999 / 10,000 / 10,499 / 10,500 / 999,999 /
   1,000,000), dots from a piece with 0-4 slots and 0-4 abilities, and the row layout not overflowing.
4. One live self-test run on a developer save that wins gear (B107's spoils self-test is a starting point) that logs
   each row's dot string and value as text.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Spoils|Equipment|Results"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- New 3D models, item names, or anything in the native battle code.
