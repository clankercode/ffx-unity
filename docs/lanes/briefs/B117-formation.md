# Lane B117 `formation`: the Formation page of the Triangle (field) menu

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; "Fix the general problem" and "Lua first" apply);
- the field menu FFXU draws: `Runtime/UI/FieldMenuView.cs` (its Formation section, bit 5, only lists the party
  today), `Runtime/UI/MenuList.cs` (`CursorIntent`, `Pump`, how a click or hover walks the game's cursor with taps);
- how other FFXU menus drive the game's own menus without writing game state: B21 `battle-menus` and B102 `shop`
  (`Runtime/UI/Shop/`), and B29's rule in `docs/lanes/RULES.md` / `BACKLOG.md` (FFXU never writes the party, items
  or gil itself: the game's inputs make every change while its menu is up);
- the snapshot's menu fields (`Api/GameStateApi.g.cs`: `Menus`, `MenuWindow`, `Save.Frontline`/`Backline`) and the
  native side that fills them (`native/ffx-unity-core/`), to see what is read today.

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "implement the formation menu (in triangle menu)"

## What to do

1. **Find the game's own Formation menu state**: its window, its cursor (which slot is highlighted), the first
   pick while a swap is pending, and the active three versus the reserve, from the game's memory (ffx-rust and the
   ff33 notes are read-only references). Add what's missing to the snapshot (native read, ABI, `GameStateApi`),
   read once per update, no per-frame allocation.
2. **Draw the page as the game has it**, in FFXU's field menu style, both looks: the active three on top, the
   reserve below, each member's name, level and HP/MP; the pending first pick marked; members the story locks (can't
   leave the front, can't join) greyed as the game shows them.
3. **Change the order only through the game's inputs**: pick one, then another, to swap them. Keyboard and pad move
   the game's cursor; the mouse clicks one, then the other (hover highlights but never swaps or picks); Back cancels
   a pending pick, then closes the page, as the game does. Use `MenuList`/`CursorIntent` the way the other menus do
   (a click walks the cursor with taps and then confirms; re-plan from the game's cursor, never keep tapping blind).
4. **The general check**: every party size the story allows (2 to 7 members; Tidus alone if the save has it), a
   locked member, both looks, 16:9 and 21:9, and the menu's other sections unaffected.
5. If any of this fits Lua (B91's `api = 2` windows), say why you chose C# or Lua in the REPORT; don't move the whole
   field menu.

## Checks

- EditMode: the page's rule functions (row order, which rows are greyed, the taps from a cursor to a target, a click
  pair turning into the game's pick-pick sequence). `tools/unity.sh check`, `tools/unity.sh test EditMode
  <your filter>`.
- Live, x-left windowed or hidden x-boss, developer saves with different party sizes (see `docs/dev-tools.md`:
  `--devsave=N` and `--party=`; one early, one with 7 members): open Triangle › Formation, swap a front and a
  reserve member with the keyboard and with the mouse, swap two front members, cancel a pick with Back. Pictures
  before and after each swap, both looks; and the game's own party order read back after closing the menu (the
  snapshot's `Frontline`) matches what was drawn.
- `tools/xleft.sh sweep 7 15 27` (nothing else in the field changes).

## When done

Write `.scratch/formation/REPORT.md` in the worktree, first line `ready <sha>`: what the game's menu state is and
where it's read, the page, the inputs, the party sizes checked, pictures, cost (the page's main-thread work while
open, and 0 while shut), test totals. Commit it with `git add -f` as the last commit, and stop.
