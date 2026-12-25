ready aed670f2b

# menu-instant-select-lists

`ffxu.game_menu` now selects and triggers entries in the engine's own menus in one step, without cursor sounds.
Mouse clicks use it first, then the old key walk. The API stays at 67.

## Commits

- `05fd09731` the four R1 minors
- `ca15b6d34` merge of ffxu-dev
- `b32e245de` native selection
- `aed670f2b` Lua kinds, clicks that jump, docs

## New kinds (19; * select only)

`main_menu menu_tabs items item_sort gear_sort key_items* abilities equipment overdrives* overdrive_modes aeon_growth
aeon_stats customize_gear customize_abilities gear_shop_buy gear_shop_sell item_shop_buy item_shop_sell dialog_choice*`

Keys, wheel and hover still walk, one sound per move (B476).

## Checks

| Check | Result |
|---|---|
| Item 1 | red 3 of 22 failed; green 56 of 56 |
| `native.sh test`, menu_select cursor_sound game_menu | red 11 of 35 failed; green 35 of 35 |
| C# for item 2 | red 11 of 42 failed; green in the next row |
| `unity.sh test EditMode`, full filter | 1,246 run, 1,245 passed, 0 failed, 1 skipped (needs game folder) |
| clippy, builds, `unity.sh check`, test filter, privacy | exit 0 |
| Exports | 366 on Linux and Windows |

## Live (Linux, hidden, muted, developer saves)

- **Lua jumps:** 111 in the kept runs, over 18 new kinds and the airship list. 0 lost, 0 to 3 updates each, no cursor
  sound from a jump. Two overlapped the shop self-test's own sounds.
- **`gear_shop_sell`:** a 30-row batch sale took 9.55 s; the old walk took 17.89 s.
- **Airship, Glass and Minimal:** R1 minors 1 to 3 pass; board self-test 6 of 6 picks, 0 direction keys. Opening a
  screen still makes its own sound.
- **Click self-tests:** items, equipment, aeons, status and both shops pass.
- **Abilities passed 2 of 3 runs.** In the failure its self-test, opening the page by keys, confirmed the wrong entry.
  A player without this lane did the same on equipment. Load was about 200.

## Not run

- The Windows player.
- A trace of the refusal buzzer.

## For the lead

- ffxu-dev is 11 commits ahead: no conflicts, merged result untested.
- **Left behind:** logs in `.scratch/`, and this lane's run folder on x-left. Session `exe-wasm-conversion-ffx-test`
  asked for quiet there until about 04:30 AEDT; then run `tools/xleft.sh clean --all`.
- **Owner check:** click a far row in Items or a shop: the cursor lands at once.
