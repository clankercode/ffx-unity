# B509 shop-lists: key badges in the shop hint, list paging that reaches both ends, fast batch sell

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1532_hiku05/` (shop, Remastered; picture `.scratch/owner-2026-12-17d/sell-hints.png`): "'Enter
   confirm' should be '[Enter] confirm' where [Enter] is our pretty 'button' rendering method. same for 'Z Sell
   Marked', it should have a [Z], and also [Esc] for back."
2. `.scratch/owner-2026-12-17d/reports/2026-12-17_1535_hiku05/`: "When selling marked, it becomes much slower when it moves down in a way that scrolls
   the page. also we should consider having like a goto_menu(index=102) or something like that which directly moves
   the cursor there instead of needing to move through the list manually."
3. `.scratch/owner-2026-12-17d/reports/2026-12-17_1536_hiku05/`: "repeatedly pressing page up/down on this (or maybe similar menus too) takes you
   up/down the list, but it doesn't finish the job as such. in the current menu, it's showing positions 2-9 but page
   up doesn't do anything. It should show positions 1-8 after pressing page up. The same kind of bug exists at the end
   of the list too."

## What is known

- Shop: `Runtime/UI/Shop/ShopView.cs` (hint line `shop-hint` near line 267, Sell Marked batch from line ~800),
  `ShopModel.cs`, `ShopDriver`. Lanes B102 shop, B391 equip-marks, B449 auto-sale-marks.
- Key badges: B403 game-text-key-icons and B465 plain-label-key-icons render `[Key]` badges in labels; the shop hint
  was missed.
- The sell batch taps the game's own cursor keys row by row; a page scroll in the game's list takes longer per tap.

## Do

1. **Hints (class):** every FFXU hint line that names a key uses the badge rendering (B465), following the player's
   bindings and pad layout. Census test: no hint string in `Runtime/UI` writes a bare key name.
2. **Paging (class):** Page Up/Down on a list at its first/last page lands on the first/last full page (rows 1-8, not
   stuck at 2-9), for every list with paging (FFXU lists and the taps FFXU sends to game lists). Find the shared rule
   and fix it there; test each list kind at both ends.
3. **Batch sell speed:** measure the per-row time of the batch with and without a page scroll; then move the cursor
   straight to the target row when the game allows (a direct cursor write the game itself reads, or the fewest taps:
   page jumps then single steps). Report the before/after time for a 37-row batch.
4. Tests that fail first for 1-3.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shop|EquipmentMarks|KeyBadge|PlainLabel|MenuList|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it.
- Live on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/shop-lists`, developer saves only: a shop self-test
  that sells a marked batch across a page scroll and pages to both ends, with PASS lines and timings.
