# Lane B21 `battle-menus`: the battle menus walk like the game's, and show what the game shows

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 020, in battle:
> "navigating items is weird because the game's menu system is arranged in 2 columns, so in our menu going down 1
> will go down 2 in the menu, and going right will go down one."
>
> "in the battle command menu UI, the help text causes UI reflow when it changes the number of lines it is. We should
> draw the help text for the selected menu item elsewhere so that it doesn't cause the command input menu to resize"
>
> "items that don't exist / aren't selectable are shown as 0x00ff (normally they'd be blank i think)"
>
> "battle status text like "Stole Grenade" isn't shown"
>
> "mousing over menu entries (all vertical) can cause the game to like oscillate between different menu items, i
> guess because they are doing inputs underneath"
>
> "item menu needs item count along with the item"

This lane also takes **`battle-ui-3`** from ffx-unity-agy1's batch (it touches the same files, and agy1 had not
started it): locked commands greyed out, and the Overdrive gauge and Overdrive and Trigger commands.

## What the lead found

- `UI/BattleMenuView.cs` (165 lines) draws one column of rows from `Menus.BattleIds`. `UI/MenuList.cs` walks the
  game's cursor to a picked row with Up/Down taps (`MenuList.Pump` → `CursorIntent.Next`), one tap per row, giving
  up after `_attempts > 16`.
- The game lays its battle Item, Magic, Skill and Special lists out in **two columns**: Down moves two entries, Right
  one. So a pick by key or mouse lands on the wrong item, and a hover overshoots, turns back and swings until the
  attempts run out.
- The help label is the command panel's last child, and the panel is pinned at its bottom, so a help text with a
  different number of lines moves every row. That is a second cause of the swing: rows move under a still pointer,
  so a new row is hovered.
- `0x00ff` is the game's empty cell. FFXU's text lookup (`UI/Ui.cs`, `Kernel(int id)`, line ~815) shows any id with
  no name as hex.
- The full backlog entries, with more detail: `docs/lanes/BACKLOG.md` ("The battle menus walk the cursor wrongly",
  "Battle status lines are not shown"), and agy1's section 5 in `docs/lanes/briefs/BATCH-agy1-2026-12-04.md`.
- How the game's own battle menu works: ffx-rust's `ffx-battle` and `ffx-pcui` crates (`upstream/ffx-rust/crates/`,
  read-only) and the ff33 knowledge index (`/data/projects/ff33`).

## What to build (slices, in this order; ask the lead to land each one when it's green)

1. **The walk.**
   - Add each battle list's layout (column count, and the cursor's index in the game's own order) to the snapshot:
     native (`native/ffx-unity-core`) and `Api/GameStateApi.g.cs` through the generator.
   - Draw the grid the game has (two columns where the game has two), or keep one column and map each row to its
     (column, row), sending Left/Right and Up/Down to reach it. Choose and say why. Keys and pad then move exactly
     as in the game.
   - A hover picks only when the pointer moves, not when rows move under it. A walk that moved the wrong way
     re-plans from the game's cursor instead of tapping on.
2. **The help line** in its own box with a fixed height (two lines), above the panel or along the bottom of the
   screen, so the command panel never changes size as the cursor moves.
3. **Blank empty cells.** The game's empty ids (`0x00ff`, and any others it uses) are blank, unselectable rows.
   Keep the hex fallback for development builds only.
4. **Item counts**, right-aligned in each Item row as the game draws them, in both looks. Read them from the
   battle list's own record or the item stock.
5. **Battle status lines** ("Stole Grenade", items used, "Ability learned", escapes, analyses): find the game's
   one-line status window in the snapshot (a battle message slot or `Menus`) and draw it at the top centre for the
   game's own duration, in both looks.
6. **battle-ui-3: locked commands** greyed out where the game greys them (tutorials). Find where the game keeps
   each row's usable state, add it to the snapshot, and grey the rows the way `BattleEndView` does with
   `_heldEnabled`. Check the field menus and shops too.
7. **battle-ui-3: Overdrive and Trigger.** An Overdrive gauge per party member in the battle HUD that glows when
   full (`LimitCharge` and `LimitChargeMax` are already in the snapshot). The Overdrive command shown and marked
   when it's ready, reachable the way the game reaches it. Trigger commands shown and marked when the game offers
   them. The Overdrive screens themselves (Swordplay, Slots and the others) are a later lane, not this one.

## Checks

- **A battle self-check that walks every list** (extend `UI/Battle/BattleUiSelfTest.cs`, `--selftest-battle-ui`):
  - for each two-column list (Item at least, plus Magic or Skill where a save has them), pick the 1st, 2nd, 3rd and
    last entries by key and by pointer, and assert the game's cursor lands on each;
  - a pointer held still over a row while the help text changes doesn't change the pick;
  - the command panel's rect is the same for every row;
  - no row reads `0x` in a non-development build.
  It must stop at once when stuck (RULES: about 5 s with no change).
- **Status line:** a battle where a steal or an item use happens, with a picture of the line. Name the developer
  save, or use `--loadpack`; say which.
- **Locked commands:** the opening Sinspawn tutorial and Besaid's first battle (developer saves), with pictures.
- **Overdrive:** a picture with a full gauge and the Overdrive command shown.
- **x-left:** the self-check passes headless, plus one visible GPU run with a 60 fps clip of keyboard and mouse
  walking the Item list. No `--exclusive` is needed unless you cite a frame time.
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check. No full
  sweep: this lane doesn't change rooms. If you touch anything a room draws, sweep only the few battle saves that show
  it (RULES).

## Files

- **You own:** `UI/BattleMenuView.cs`, `UI/MenuList.cs`, `UI/Battle/`, the battle HUD's gauge, and their tests.
- **Small, named changes allowed in:**
  - the snapshot (native `ffx-unity-core` state and `Api/GameStateApi.g.cs` through its generator);
  - `UI/Ui.cs`'s `Kernel` fallback;
  - `BattleEndView.cs`, only to share the greying.
- **Coordinate:** `display-saves` (grok) is working on battle messages drawn over the Esc menu. Don't change its
  hiding rule; draw the status line where that rule hides it too.

Commit in your worktree as `lane(battle-menus): ...`. When a slice is green, ask the lead to land it. Report in at
most 400 words.
