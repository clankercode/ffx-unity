review shop: land with follow-ups
reviewed head: c33f5d74 (code 2352d212 + review commits; merged ffxu-dev 8ba80144)

# Review of lane B102 `shop` (Opus high)

## Findings and fixes

1. **Double click bought twice (fixed, bf3780f1).** `ShopDriver.StartGoal` reset all pacing, so a click
   that arrived while the snapshot still showed the page the last Confirm was leaving started a fresh goal
   and sent its Confirm at once. In the game that meant:
   - item shop: a double click on the selected row → the second Confirm bought in the amount window the
     first one opened (one more buy than the player asked for in a single gesture), and a double click on
     the amount's Confirm could press Confirm again on the list;
   - weapon shop: a double click on Yes answered the following "Equip it now?" with Yes;
   - a double click on a tab or Done sent two Cancels (the second closes the shop).
   Fix: a gate that survives goals: no scan until the game has had `Settle` (5) updates since the last
   tap, and after a Confirm/Cancel none until the page, control state or dialog has moved on (or
   `CommitHold` 1 s has passed: a press the game ignored). EditMode test `DriverDoubleClickConfirmsOnce`
   (row, amount Confirm, resend after the hold, Sell-tab double click → one Cancel).
2. **Live check and cost stage (c33f5d74, test only).** `--selftest-shop=item` now double-clicks the buy
   row and the amount Confirm and fails on a second buy; `--shop-cost=S` measures S s with the shop shut
   and S s open (main-thread work minus the present wait, render thread, GPU, GC, and the shop view's own
   Render+Pump through a null-by-default Stopwatch seam in `ShopView`).

Checked and found right (no change):
- **FFXU never writes gil or items.** The reader is read-only (overlay reads only; no guest writes). All
  buys/sells are the game's own scan codes via `host.TapUpdates`, sent only while `MainMask` has the shop
  bit, the save is valid, no battle/save/Esc menu and the reader says ready (B29). The driver clears on
  mask drop, `Hide()`, player input (`PlayerActedThisFrame`: keys, pad, mouse back), any blocker, 4 s, or
  80 taps. Greyed rows (can't afford, held 99, equipped/special gear) select but never confirm; and the
  game refuses such buys itself (amount max is 99 − held / gil ÷ price, verified live: max 16 at held 83);
  every gil/held number shown is read back from the game, so a refused buy can't show as done.
- **Reader vs ffx-rust** (`tk.rs` `tk_menu_ctrl_w_shop`, `menu_wshop_ctrl`, `shop_amount_ctrl`,
  `menu_shop_price`): addresses 0x0186ac20..ac40 (item), 0x0186aaf0..abac (weapon), MENU_ITEM_LIST
  0x01597770, sub-command 0x023cc128, yes/no 0x023cc120, ratio 0x01326b6c; state numbers (item 7/0xa/
  0xf-0x10/0x15/0x1a-0x1b, weapon 9/0xc/0x11-0x12/0x15-0x16/0x19/0x1f); prices ratio×v/100 min 1, sells
  a quarter (min 1), weapon value `abmap_scaled_level_value` (1, 1, 1.5, 3, 5); sub-command wraps (the
  tab planner's modulo-3 is right). "FXSH" v1 header carries magic, version and size and is checked like
  the other readers; the observer reads only behind the AtomicBool while the mask is up and clears the
  snapshot when it drops, so no stale rows (live: O'aka ratio 200 then Kilika 100 read fresh).
- **Shared menu code.** `MenuList.HoverSelects` defaults to true and only `ShopView` sets it false, so
  the field menu, Esc menu, saves and battle menus are unchanged. `FieldMenuBackdrop.OtherSlots` dropped
  0xc/0xd, which only adds the backdrop for the two shop slots; `MenuOpen` is used only by `Ui`. Esc goes
  to GameBack while `MainMask` ≠ 0 (`PcMenuRouting`), so Esc steps back as the game does; pad and keyboard
  go straight to the game (FFXU only mirrors), and either cancels a mouse goal in flight.
- **IL2CPP.** No new native callbacks, no reflection; one plain `DllImport` (`ffxu_shop_state`).

## Cost (x-left, O'aka item shop, 1920×1080 windowed Remastered, uncapped, 10 s each)

| | main-thread work mean / p95 / p99 | render | GPU | shop view (Render+Pump) | GC |
|---|---|---|---|---|---|
| shop shut (at the merchant) | 18.64 / 62.71 / 96.55 ms | 2.50 / 5.32 / 28.16 | 2.16 / 2.55 / 2.93 | 0.000 / 0.001 / 0.001 ms | 0 B/frame |
| shop open (Buy list) | 8.84 / 15.29 / 23.81 ms | 2.34 / 4.72 / 7.30 | 2.28 / 3.09 / 3.10 | 0.033 / 0.108 / 0.160 ms | 0 B/frame |

The GPU was shared with two or three other FFXUnity players (`runs/*.gpu-others.txt`: 50-57% busy), and
the shut window followed the walk to the merchant, so the whole-frame numbers are noisy; they are not
the shop's. The shop's own cost is the seam column: nothing while shut (the early return before any work)
and 0.03 ms mean / 0.16 ms p99 while open, with no garbage either way. Native: the observer is one
atomic load per update while shut.

## Checks

- `tools/native.sh clippy`: 0 warnings (exit 0). `tools/native.sh test`: 292 + 1 + 1 + 1 passed, 0 failed,
  3 ignored.
- `tools/unity.sh check`: FFXU compile ok (after both review commits).
- `tools/unity.sh test EditMode 'ShopTests|FieldMenuBackdropTests'`: 32/32 passed (incl. the new test).
- Full EditMode suite (c33f5d74): 1530 tests, 1523 passed, 0 failed, 7 skipped (no flake this run).
- `tools/unity.sh build linux64`: succeeded; player c33f5d74 synced to x-left.
- Live on x-left (gil and counts from the game's own memory):
  - **Item shop, O'aka XXIII** (devsave 55, ratio 200, 1920×1080 windowed): live double click on the
    Potion row then on Confirm → one buy: gil 66,320 → 66,220 (−100), Potion 83 → 84; sell 1 Potion
    66,220 → 66,232 (+12), 84 → 83. Both looks, backdrop, 130% UI scale. PASS.
  - **Weapon shop, Kilika** (owner's quick save 23 copy, ratio 100, 1280×720 hidden): bought Hunter's
    Sword 568 → 318 (−250), gear 42 → 43; "Equip it now?" answered No once; sold Longsword 318 → 330 (+12),
    gear 43 → 42. Compare pane, both looks. PASS.
  - **Weapon shop, O'aka at 4:3** (devsave 55, 1024×768 hidden): bought Sonic Steel 66,320 → 54,220
    (−12,100), gear 77 → 78; sold Twilight Steel 54,220 → 54,988 (+768), 78 → 77. PASS.
  - Item shop at 4:3 (two tries): FAIL before the shop opened: the self-test's talk harness picked
    "Got any weapons?" instead of row 1 (the box ran at ~25 fps under load; a greeting Confirm the harness
    queued reached the choice menu). Not shop code; follow-up below.

## Pictures (`.scratch/shop/review/`)

- `oaka-item-buy-remastered-1920x1080.png`, `oaka-item-buy-classic-1920x1080.png`,
  `oaka-item-qty-modal-1920x1080.png` (max 16 = 99 − 83; totals right), `oaka-item-sell-remastered-1920x1080.png`
  (two columns, 18 more), `oaka-item-buy-scale130-1920x1080.png`.
- `q23-weapon-buy-remastered-1280x720.png`, `q23-weapon-buy-classic-1280x720.png`,
  `q23-weapon-confirm-modal-1280x720.png`, `q23-weapon-sell-remastered-1280x720.png`.
- `oaka-weapon-buy-remastered-1024x768.png`, `oaka-weapon-buy-classic-1024x768.png`,
  `oaka-weapon-confirm-modal-1024x768.png` (4:3 fits).
- The lane's own 16:9/21:9 pictures stay in `.scratch/shop/`. Logs in `review/runs/`.

## Follow-ups

1. **Talk-choice race in the shop self-test** (`ShopSelfTest.OpenShop`): under load a greeting Confirm
   can land on the choice menu and pick row 0. Wait for the choice menu to settle (no Confirm while a
   message is closing) before tapping; it blocked the 4:3 item-shop check twice.
2. **Wantz** (devsave 91) and **Rin** (devsave 56) were not rerun in this review; the lane ran Rin. Both
   use the same controllers and tables.
3. **21:9 at 1920×823 and long names** were covered by the lane's pictures only (`oaka-*-21x9.png`);
   the longest names seen ("Seeker's Armguard (Wakka)", "Petrify Grenade") fit with room; 66,320 Gil and
   12,100 G fit. A 9,999,999 Gil picture would need an edited save (not made).
4. **Item sell list `usable` byte (+3)** marks rows as empty by kind (6 vs 7); right for every row seen,
   but untested for key items in the sell list.
5. The cost stage's whole-frame numbers want an `--exclusive` x-left run if anyone needs them clean; the
   shop's own seam number does not.
