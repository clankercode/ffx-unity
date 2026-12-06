# Lane B102 `shop`: FFXU draws the shops (buy and sell, items and weapons)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- how FFXU draws the game's other menus: `Runtime/UI/FieldMenuView.cs` (sections by MainMask bit, rows that
  drive the game's own menu only while it is up, lane B29), `MenuList.cs`, `Ui.cs`, `FieldMenuBackdrop.cs` (its
  comment lists the shops: slots 0xc and 0xd, MainMask bits 0x1000 and 0x2000), `PcMenuRouting.cs` (Esc on a shop
  goes back), `NameEntryView.cs` + `native/ffx-unity-core/src/abi/name_entry.rs` and `sphere_grid.rs` (a game screen
  FFXU redraws from state its native core reads), and the B7 addendum on Esc/Back;
- the game's shop code in ffx-rust (read-only, `/data/projects/ffx-rust` or `upstream/ffx-rust`):
  `crates/ffx-menu/src/tk.rs` (`menu_shop_open_buy_window`, `menu_shop_open_sell_window`, `menu_shop_price`,
  `menu_shop_sell_price`, `menu_shop_can_buy`, `menu_wshop_can_afford`, `menu_wshop_get_record`,
  `menu_wshop_draw_list`, `menu_wshop_buy_window_ctrl`, `tk_mn2_get_wshop_pos`, `tk_mn2_get_ishop_pos`),
  `m5m_h.rs` (`shop_open_rect`), `m5m_i.rs` (`shop_get_pos`, `wshop_close`), `wp5g_menu.rs` (the shop windows'
  draws): where the stock list, the prices, the cursor, the quantity, the party's equip marks and the gil live;
- lane B80 gear-compare's brief and branch `lane/gear-compare` (the stat compare FFXU draws for equipment; land
  order: whichever lands first, the other merges it).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "there is no shop interface yet, so I can't buy anything from her :("

FFXU hides the game's own 2D menus and draws its own, but has no shop screen: at a merchant, the shop opens
(MainMask 0x1000 weapons / 0x2000 items) and nothing is drawn, so the player cannot buy or sell. The owner's quick
save stands at that merchant (map 16, place 61).

## What to do

1. **Read the shop's state** in FFXU's native core (a new `abi/shop.rs` like `name_entry.rs`; never patch the game
   or ffx-rust): which shop (item or weapon), which page (buy, sell, the quantity window, the confirm), the stock
   (item or equipment id, price, how many the party holds, for equipment who can wear it and its abilities), the
   sell list with sell prices, the cursor and scroll, the quantity and its total, and the gil. Log the state once
   per change.
2. **Draw it** as an FFXU view in the style of the field menu (Ui panels, MenuList rows, the safe area, the
   B30 backdrop): the stock list with prices and "held ×N", the gil, the selected item's help text, a quantity
   picker with the total, and for equipment the B80 compare (who can equip it, the stat and ability change against
   what each member wears) when B80 has landed (until then, who can equip it). Buy and Sell as two tabs.
3. **Drive the game's own shop.** A row press, a quantity change, a confirm or a back sends the game's own inputs
   (the B29 rule: only while the game's shop is up); FFXU never changes gil or items itself. Mouse (hover and click
   rows, the B70/B85 hover rules), keyboard and pad all work; Esc/Back steps back as the game does (B7).
4. **Lua:** the B91 Lua UI API has not landed. Build the view in C#, but keep the shop's state model separate from
   the drawing so a Lua view can replace it later; add "shop state for Lua mods" to BACKLOG.
5. Every shop the game has (item shops, weapon shops, O'aka, Rin's agencies, Wantz), both looks, 16:9 and 21:9,
   the UI-scale setting.

## Saves

The owner's quick save #23 (the item merchant with no shop screen) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/quick-23-merchant/ffx_q23-merchant` (read-only; copy it into
your run folder for `--loadpack=`, never write or commit it, delete your copies when done). Developer saves for a
weapon shop (Luca or Besaid's shop) and O'aka.

## Checks

- EditMode tests for the state reader (a recorded shop state decodes to the right rows, prices, held counts) and
  the view's row model (buy/sell tabs, quantity total, can't afford greyed).
- Live on x-left: on the owner's quick save, open the shop, buy one item and sell one, and show the game's gil and
  item counts change by the game's own amounts (log lines and pictures); the same at a weapon shop (buy a weapon,
  the compare shown). A 60 fps clip of a purchase by mouse and one by pad.
- `tools/unity.sh check`; this touches the native seams and `Ui.cs`, so native tests and the full EditMode suite
  once at the end (RULES); `tools/unity.sh test EditMode <your test classes>` while you work.

## When done

Write `.scratch/shop/REPORT.md` in the worktree, first line `ready <sha>`: what the reader reads (with the
addresses), the view, the buy/sell evidence, the pictures, the clip, the test totals. Commit it with `git add -f`
as the last commit, and stop. A review follows (RULES).
