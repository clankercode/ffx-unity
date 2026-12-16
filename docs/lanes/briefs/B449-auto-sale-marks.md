# B449 auto-sale-marks: gear like gear you marked for sale is marked for sale when you get it

Owner request 2026-12-16 (in chat): "the plugin that manages marking gear for sale, we should have a setting
(default on) where it will automatically remember what you've marked for sale, and if you get another item just like
it in the future, then it will automatically be marked for sale again, as soon as you pick it up. the sale icon can be
shown in the battle results in the equipment list. We can of course extend the lua plugin API however we need to
support this."

## What is known

- Marks are B391 equip-marks: `Runtime/EquipmentMarks/EquipmentMarksStore.cs`, per save, kept beside the save and
  never written into it. `GearIdentity` = slot + `GearFingerprint` (NameId, OwnerChr, IsArmor, Slots, Ability0-3).
  The fingerprint without the slot is what "an item just like it" means.
- Where marks are drawn: Equip page, shops (sell), battle weapon/armour lists and results gear exchange.
  `BattleEndView.cs` already looks up `_heldMarks` for held gear (~l.1504). Won gear in the results list has no
  glyph yet.
- Lua: `ModHost.Api22.cs` gives `ffxu.equip_marks.get/all/counts` (read-only). CurrentApi is 31. API 30 is taken by
  B431 (in review) and 32 by B412 (capture-float), so take the next free number when you add one and check with the
  lead first.
- New gear arrives in battle results (won gear), chests, shops (buy), and the gear exchange. `PickupToasts.cs` (B16)
  sees chest grants.

## Do

1. **Remembered sale list.** When the player marks a gear for sale, remember its fingerprint (without the slot) in a
   per-save "sell these again" list. Unmarking it, or marking it as a favourite, removes it from the list. Store it
   with the marks (same file and key rules, atomic writes, old files still load).
2. **Auto-mark on arrival.** Settings › Gameplay gets "Auto-mark gear like gear you sold" (wording to fit), default
   on. While it is on, any new gear record whose fingerprint is on the list is marked for sale as soon as it appears.
   - This covers every way gear arrives: battle drops, chests, buying, Gear exchange, Bribe/Steal.
   - Detect new records by watching `g_Equipment` slots that were empty or changed, not by hooking each source.
   - Never re-mark a favourite, never mark equipped gear, and never mark gear the player has unmarked since it
     arrived.
3. **Results list.** In the battle results equipment list, won gear that is (or will be) marked for sale shows the
   sale glyph (`$`), the same as everywhere else. A won row that the list auto-marks shows the glyph on the first
   frame.
4. **Lua API.** Add the next free API number:
   - `ffxu.equip_marks.set(slot, "sale"|"favourite"|"none")`;
   - read access to the remembered list (`ffxu.equip_marks.remembered()`) and a way to add/remove fingerprints;
   - an `EquipMarkChanged` event (slot, mark, reason `"player"|"auto"|"mod"`).

   Respect the API version gating (an older mod sees none of it) and document it in `docs/modding.md`.
5. **Tests that fail first:** fingerprint match ignores slot; auto-mark on a new record; no auto-mark when the setting
   is off, for favourites, for equipped gear, or after an unmark; results glyph for won gear; API gating.
6. Cost: the watch must be cheap (compare a 200-slot generation or hash, not decode every frame); 0 B per frame.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "EquipmentMark|Equipment|BattleEnd|Shop|Modding|ModActions|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Native checks only if you touch native.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-sale-marks`, developer saves only:
  - mark a gear for sale;
  - win or buy another just like it;
  - take a still of the results list with the glyph and of the Equip page with the new gear marked.

## Not this lane

- Selling automatically. Marked gear is still sold only by the shop's "sell all marked" (B391).

Runner: glm54 (medium). The C# store and Lua API work fits it.
