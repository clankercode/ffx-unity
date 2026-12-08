review items-page: land with follow-ups
f76275da (reviewed at ready f2124c2f; merged ffxu-dev 70e96fae; fixes f295910f, f76275da)

# B151 items-page: independent review (Opus, high)

## Findings

**High (B29), fixed in f295910f.** `Runtime/UI/FieldMenu/ItemsPage.cs:315` (`PopulateFallback`). Without an FXIT record
(an older plug-in, or a parse failure on one update), the page built a stand-in from `Save.Items` with `FlagInputReady`
set, focus `ItemListUse`, cursor 0 and every item marked usable. `ItemsDriver.NextScan` acts on any input-ready state,
so a click walked from the made-up cursor 0 and sent Confirm. That could use whatever item the game's real cursor was
on, or step into a greyed one. The stand-in is now display only: not input-ready, focus `Transition`, no cursor, no bar
cursor. A walk planned on the last real state is dropped as soon as the record is missing. New test:
`FallbackStateWithoutNativeRecordNeverDrivesTheGame` (clicks, wheel and Back over 20 updates send 0 keys).

**Medium (test gap), fixed in f76275da.** `ItemsState.Parse` had only a round-trip test. Added
`WireFormatRejectsShortOrCorruptRecords`: every truncation length, bad magic or version, entry count 65535 and an
oversized target count. Every case fails cleanly. The parser was already correct: each section checks bounds before
it reads, and counts are clamped to 128/200/10.

**Checked, no bug:**
- **Double Back.** The diagnosis matches upstream `ffx-menu/src/item.rs`. State 6: `+0x45 < 0` → 0x13 → 0x14 → 0x34
  → 0x35 (`sub_cmd_pick`, the bar). State 53: cancel → 0x36 → `MAIN_SLEEP_MENU(3)`. The game always lands on the bar
  first. Live on both boxes: "1st Back -> Bar OK (ctrl=53)", then "2nd Back -> closed (from list=2, from bar=1)".
  - The cue is enough, and the owner should see it as fixed. The bar gets a gold border, the tab reads "▸ Use", a
    badge says "Top bar focused · Back closes Items", the help line reads "Use item.", and the Back button changes
    from "Top Bar" to "Close" (pictures in `review/shots-jp-90/03`, `04`). The game's behaviour is unchanged.
- **B29.** `items.rs` is read-only (an `Overlay` reader, no writes, no write helpers). Inputs are the game's own keys,
  gated on `MainMask` bit 3 + `_state.Open` + `!SubMenuOpen`, room load, battle, Esc menu, save screen, map, overlay
  and capture. Owned taps are cleared on close or block. Hover is CSS only. Double clicks are dropped
  (`clickCount <= 1`). Settle (5 updates) plus a 1 s commit hold block a second Confirm or Cancel. The wheel is
  throttled to 60 ms and waits for `ListScrolling`. Manual-sort walks abort if `PickCount` changes.
- **Native reader.**
  - Fixed upstream addresses. The open mask is checked before any read.
  - All counts are clamped: items 128, key items 128, gear 200, targets 10, bar 4, sort 2, text 256 B.
  - Lock-free `AtomicBool` while shut: no lock, no allocation, buffer cleared.
  - `catch_unwind` via `with_game`; null pointers are handled (smoke.c).
  - Wire format: header, Rust writer, C# parser and `ffx_unity_items.h` agree (offsets checked by hand).
- **`ffxu_kernel_help`.** Byte-identical to B152's in `ffx-import` (`kernel_string`), `classic.rs`, the C header and
  the `text_call!` line. Only the test placement differs. Not changed.
- **Shared files and merge order.** `RoomGraphTests` (+224) and `WaterRulesTests` (+59) come from B147 graph-mouse
  and B142 water-3 via the `ffxu-dev` merges, not from this lane.
  - `Ui.MenuUp()` is read only by `CursorPolicy`, so `AnyPageOpen` just keeps the cursor visible on a page. Nothing
    pauses or hides on it.
  - Merging with B153: keep `AnyPageOpen` and drop B153's `EquipmentOpen` term in `MenuUp()` and the "why" string. It
    is covered once EquipmentPage's `Open` is true.
  - B153 calls `_equipment.Render/SyncLook/Pump` explicitly. With this lane's interface members, take this lane's
    `foreach (p) p.Render(s, game, text)` / `SyncLook` / `Pump`, then give `EquipmentPage` public `SyncLook`/`Pump`
    plus the 3-argument `Render` instead of `internal`. Otherwise B153's page is pumped twice. B152 already carries
    this lane's `FieldMenuPage.cs` and `FieldMenuView.cs` edits, identical.
- **Cost.** `ChangeKey` skips all DOM work while idle. `Parse` reuses its arrays, and strings are reallocated only when
  their bytes change. The lane's 0.0032 ms open and 0 shut stand.
- **Spot-checks.** Two devsaves (4 and 90). Japanese names, bar labels and help came from the game's own text, and key
  items with gaps showed firstSlot 1 and 2. Target HP matched (devsave 90 Tidus HP=360, refused). Sort and Auto sort
  were right.

## Checks (review)

- `tools/native.sh clippy`: rc 0. Build + install-unity: OK (built at ebdce8ab). `native.sh test`: 349 passed,
  0 failed, 2 ignored.
- `tools/unity.sh check`: "FFXU compile ok" (before and after the fixes).
- `tools/unity.sh test EditMode "FieldMenu|ItemsPage|ItemIcons"`: 45/45 before, 46/46 after f295910f.
  `ItemsPage` alone: 14/14 after f76275da.
- `--selftest-items-page` on the review player (includes f295910f):
  - x-boss hidden, devsave 4: PASS (items=3, keyItems=23, wrongWays=0, stalls=0, 0 exceptions).
  - x-left windowed 1861×1024, devsave 90: PASS (items=36, keyItems=50, gearRows=94, 12 shots, 0 exceptions). GPU
    during the run: others 0.6%, box CPU 19%.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact. Mean differences 9.238, 6.897 and 6.667 (median 6.897, worst
  9.238), the same as the lane's.
- Run folders cleaned on both boxes (`clean --all`: 356 MB on x-left, 237 MB on x-boss).

## Pictures kept

`.scratch/items-page/review/shots-jp-90/`, devsave 90 in the game's Japanese:
- `01-use-remastered.png`
- `03-bar-focused-remastered.png`
- `04-bar-focused-classic.png`
- `06-target-select-remastered.png`

Logs: `review/player-xboss-4.log`, `review/player-xleft-90.log`, `review/sweep.log`.

## Follow-ups (not bugs in this lane)

1. FFXU's own strings stay English while the game runs in another language: "Top bar focused · Back closes Items",
   "ITEMS", the hints, "Use on Party" and the Back labels. Route them through the localized tk table, or move them to
   Lua (below).
2. Lua first: the page's layout constants, badge and prompt texts and hint strings fit a Lua-readable table. The
   driver and reader must stay in C# and native (B29 pacing, speed). Don't move them in this lane.
3. The target select should swap to B150's 3D picker once it lands; the `ItemsModel.TargetRows` seam is ready.
4. `ItemsPage.ApplyModel(log: true)` writes one `Debug.Log` per changed state (each cursor move). It is quiet when
   idle, but chatty in long sessions. Consider ShopView's describe-on-change, or logging only focus changes.
5. The USS (`ffxu-items.uss`) uses literal colours. The repo has no `var(--)` tokens yet (`ffxu.uss` has none), so it
   matches the house style. Tokenise all sheets together later.

## Owner check (try in a build)

- Open Triangle › Items on a save with items.
- Press Esc or Back once from the list. The top bar should light up gold with "▸ Use", the help line should read
  "Use item." and the Back button should read "Close". Press Back again and Items closes to the Triangle menu. The
  first press now visibly does something.
- Click a Potion, then click a hurt party member: they heal. Clicking a member at full HP does nothing.
- Try Sort → Manual (swap two items), Sort → Auto, Equipment and Key Items.
- Double-click and spin the wheel quickly: no item is used twice.
- Press F7 to check both looks.
