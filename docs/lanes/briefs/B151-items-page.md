# B151 items-page: Triangle › Items, the whole page (and the double Back)

Owner (2026-12-08 18:4x): "items page has a bug where you have to press back/esc twice to close (is there part of
it that isn't implemented yet?)". Part of "Triangle menu pages" in `docs/lanes/BACKLOG.md`; one page lane of several
running in parallel after B150 `party-picker`'s page split.

## Start from

`tools/wt.sh new items-page fb43b6ba` (B150's page split on `lane/party-picker`). Your page is
`Runtime/UI/FieldMenu/ItemsPage.cs` (`IFieldMenuPage`, `FieldMenuPage`, `FieldMenuRows`). Change only your page's
files, plus new files of your own; if you must touch `FieldMenuView.cs` or `FieldMenuPage.cs`, keep it to a few
lines and say so in the report (other page lanes edit next to you). B150 is still building the party picker on
`lane/party-picker`: merge that branch (not `ffxu-dev`) when the lead tells you it has more, and use its picker for
"use on whom" once it's there (until then, the game's own target select drawn simply is fine).

## What is known

- `ItemsPage` draws only the inventory list (11 rows from the biggest open kind-0 window). The game's Items page also
  has a top bar (Use / Sort / Key Items, and the sort sub-menu), the item's help line, and a target select when an
  item is used outside battle (Potion, Phoenix Down, ... on a party member). None of that is drawn.
- Likely cause of the double Back, **not confirmed**: the first Back moves the game's focus from the list up to the
  hidden top bar; the second closes the page. Confirm from the game's state before fixing.
- Rules: B29 (FFXU never writes items or the party; every change is the game's own inputs while its menu is up), B117
  `formation` and B102 `shop` (`Runtime/UI/Shop/`) show how to drive a game menu: read its state, draw it, clicks walk
  the game's cursor with taps then confirm, hover never acts, Back as the game does. Item icons: B121
  `ItemIcons`. Item help text: the kernel `item` table has a name and a description
  (`upstream/ffx-rust/crates/ffx-kernel/src/schema.rs`, `NAME_HELP`); `ffx_import::kernel_name` reads only the
  name today.

## Do

1. **Read the game's whole Items page state**: which part has focus (bar, list, sort menu, key items, target
   select), the bar's cursor, the sort mode, the key-items list, the target-select cursor and rows, and the help line.
   Add what's missing to the snapshot (native read, ABI, `GameStateApi`), read once per update.
2. **Draw the whole page as the game has it**, in FFXU's style, both looks: the bar, the list with icons, counts and
   greyed rows (items that can't be used here), the help line for the highlighted item (the game's own text, any
   language), Sort and its choices, Key Items with their descriptions, and Use → a target select (B150's picker when
   it lands). Scroll with the list; 4:3 to 21:9.
3. **Inputs**: keyboard, pad and mouse as the other FFXU menus do (click a bar entry, a row, a target; wheel scrolls;
   hover highlights only). **Back once from the list closes the page if the game does that; otherwise Back shows where
   the focus went** (the bar, highlighted), so no Back press ever seems to do nothing. Mouse back button as Back.
4. **The general check**: the inventory empty, one item, a full list (scroll to the end), key items empty and full,
   using a Potion on a hurt member and on a full-HP one (the game refuses), Phoenix Down on a KO'd member, sorting,
   both looks, the other Triangle pages unaffected.

## Checks

- EditMode: row building from a fixed snapshot (bar, list, key items, greying, help line), Back's rule, taps from a
  cursor to a clicked row. `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|ItemsPage|ItemIcons"`.
- Live (x-boss hidden, x-left for pictures; developer saves): open Triangle › Items and do each step of the general
  check with keyboard and mouse; count Back presses to close from each focus; pictures in both looks under
  `.scratch/items-page/`. A self-test (`--selftest-items-page`) that does this. `tools/xleft.sh sweep 7 15 27`
  stays exact. Cost: the page's main-thread work while open; 0 while shut.

## When done

`.scratch/items-page/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the double-Back cause (with
evidence), the game's Items state and where it's read, the page, inputs, cases checked, pictures, cost, files
changed, tests run, owner-check text.
