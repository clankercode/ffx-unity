# B536 exchange-stolen-autosale: no Stolen column in the gear exchange; skip the exchange only when every won piece is for sale

Owner reports, build 236, Remastered, ×3. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18e/reports/2026-12-18_0259_bika03/` (Sanubia Desert West, battle results, gear exchange):
   "on the equiment screen when we need to ditch gear, the stolen column should disappear like the others that do."
   Screenshot: the exchange (Equipment held | Stolen | Equipment won) still shows the Stolen card (Shadow Gem ×2,
   Rikku) between the two lists; gil and items are gone, as they should be.
2. `.scratch/owner-2026-12-18e/reports/2026-12-18_0302_bika03/` (same room, auto battle on, battle results):
   "when we win equipment *and* have a full inventory *and* all the equiment is marked for sale, then we can skip
   chosing (just immediately proceed without swapping). That is the only time we should skip past equipment drops."
   Screenshot: one won piece (Seeker's Bangle, $ marked for sale), "Your equipment is full: next, choose what to
   keep."; the results stopped there.

## What is known

- `Runtime/UI/BattleEndView.cs`: `_exchange = e.GearFull && state >= 0x1c && state <= 0x29` switches the page to the
  exchange layout; gil/items hide there, the Stolen card (`_stolenBox`, B430 results-stolen, laid out by
  `LayoutStolen`) does not. B526 small-ui-fixes-6 (in review now) changes the same spoils layout (stolen-only card
  width, three columns with stolen + gear won): **start from ffxu-dev after B526 lands**, and keep its layout.
- `Runtime/UI/Battle/AutoBattleResultsSkip.cs` (B411 auto-battle-results): auto battle's results skip taps Confirm
  through the game's waits but stops at the exchange (0x1c-0x2b) when the equipment is full; the exchange is the
  player's.
- Marked for sale: `EquipmentMark.ForSale` on won gear (B449 auto-sale-marks; `GearIdentity.FingerprintOfWonGear`,
  the marks table). B386 gear-exchange owns the exchange walk; B476 its cursor sound.
- Leaving the exchange without a swap leaves the won pieces behind (the game's own rule).

## Do

1. In the exchange layout the Stolen card hides like gil and items, and comes back if the page leaves the exchange.
   Fix it for every card that is not part of the exchange (one rule for "cards shown in the exchange", not a Stolen
   special case). A layout test that fails first.
2. Auto battle's results skip: when the equipment is full and **every** won piece is marked for sale, the skip goes
   past the exchange without swapping (the game's own way out, no picks). Any won piece not marked for sale, or no
   mark data: the results stop at the exchange as now. That is the only case where the exchange is skipped. Without
   auto battle (the skip row off), nothing changes. Log one line when the exchange was skipped, naming the pieces left.
   Rule tests (all for sale / one not / none marked / marks unreadable) that fail first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|BattleResults|Results|AutoBattleResults|GearExchange|AutoSale|EquipmentMark|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/exchange-stolen-autosale`: an exchange
  with a steal (stills, both looks, 16:9 and 2738×1338), and an auto-battle win with full equipment and all won
  gear marked for sale (log line + the results closing), plus one with an unmarked piece (stops at the exchange).
