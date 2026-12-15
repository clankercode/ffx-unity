# B391 equip-marks: mark gear for sale or as a favourite, sell all marked, and a steady equipment page size

Owner reports, build 193/194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15c/reports/2026-12-15_1719_kino09/`: "add a new feature to this equipment page: an easy way (the bound [Z] key/button maybe?) to mark
   equipment for sale. we can keep track of that, then when on a sale page, we can have a button for automatically
   selling everything marked for sale."
2. `.scratch/owner-2026-12-15c/reports/2026-12-15_1722_kino09/`: "it'd be neat to have a way to mark them as favorites too, so they're easier to find in the
   battle menu or when selling gear (in the sale menu it makes them easier to avoid accidentally selling)."
3. `.scratch/owner-2026-12-15c/reports/2026-12-15_1721_kino09/`: "when moving up/down between weapon and armor, the size of the page can change quite a bit.
   Either they should be the same size, or it should animate so it doesn't feel janky."

## What is known

- Triangle › Equip: `Runtime/UI/FieldMenu/Equipment{Page,Driver,Model,State,Preview}.cs` (B151/B80 gear-compare);
  shops: `ShopView.cs` (B102, commit gate); battle weapon/armour change lists (B21/B85); gear rows `GearRowParts`
  (B360/B386). Gear records: `g_Equipment` (200 × 22 B), each with its own slot index.
- Marks are FFXU's own data, never written into the game's save. Store them per save (keyed by the save's identity and
  the gear record's slot + id + abilities so a re-ordered list still matches), in FFXU's data folder beside the save.

## Do

1. **Marks.** A key (default Z, rebindable in Settings › Controls › FFXU; pad: a free button; mouse: a small toggle on
   the row) cycles a gear row through none → for sale → favourite → none on the Equip page. Shown as a small glyph on
   the row everywhere gear rows are drawn: Equip, shops (sell), battle weapon/armour lists, results gear exchange.
2. **Sell all marked** in the shop's sell list: one button (and key) that sells every for-sale piece that isn't worn,
   through the game's own sell input one by one (never a direct write), with a popup confirm naming the count and the
   gil. Favourites can't be sold by accident: selling one asks first.
3. **Favourites first:** in the battle weapon/armour lists and the sell list, favourites sort/pin to the top only where
   FFXU draws its own list over the game's (keep the game's cursor in step); otherwise a glyph only.
4. **Steady size:** the Equip page keeps one size when moving between weapon and armour (size to the larger, or
   animate the change over ~120 ms with no jump under the pointer). Fix the class: other FieldMenu pages that resize
   when their content changes.
5. Lua: expose marks read-only to mods (API version bump) if it fits RULES "Lua first".
6. Tests that fail first: marks survive reload and list re-order; sell-all skips worn and favourites; page size equal.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Equipment|Shop|GearRow|BattleMenu|BattleEnd|Modding"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/equip-marks`, developer saves only: mark, reload, sell-all in a shop,
  battle list; pictures both looks 16:9/21:9. `tools/xleft.sh --host x-left sweep 7 15 27` exact.
