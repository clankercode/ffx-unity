# B475 mark-cycle-fav: Z after favourite clears the mark again

Owner report, build 214, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1840_kino01/` (Mushroom Rock valley, Equipment page): "uhh with the
   z to mark for sale or fav, it should cycle so that after fav it goes empty again."

## What is known

- `EquipmentMarksStore.SetMark` (B449 auto-sale-marks, 15ea3c914) removes a stored mark set to none only when it was
  for sale, so a favourite stays favourite: the cycle sticks at favourite on every page that uses `CycleMark`.
- The existing cycle test checked only `CycleMark`'s return value, not the stored mark.

## Do

- Any mark set to none leaves the store; the remembered for-sale list keeps its own rule.
- A test that fails first: stored mark after each of six presses, by hand for both marks, and after a reload.

## Checks

- `tools/unity.sh test EditMode "EquipmentMarks|EquipMarks|AutoSale|GearExchange|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
