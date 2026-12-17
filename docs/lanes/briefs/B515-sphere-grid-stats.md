# B515 sphere-grid-stats: a collapsible grid statistics panel for completionists

Owner request (2026-12-17 16:5x, in chat): a built-in, collapsible stats widget on the sphere grid screen, for
completionists and players filling out the grid. It shows, for the current character:

- what share of the grid's nodes (and of the nodes they can still take) they have activated;
- how many nodes are empty;
- how many nodes of each type there are, with a fine-grained breakdown: Strength +1, +2, +3, +4 and so on, for every
  stat;
- each type row has a small arrow; pressing it opens that type's breakdown (the sub-rows for that stat's amounts);
- "basically any kind of stats like that that would be interesting or useful" for filling out the grid.

It is built in (C# UI on the grid screen, not a Lua mod), and it reads only: no game-memory writes.

## What is known

- The sphere grid screen: `Runtime/UI/SphereGridView.cs`, `Runtime/UI/SphereGrid/` (Board, Canvas, Panel, Planner,
  Stock, Regions). Earlier lanes: B32 sphere-grid, B348 labels, B358 sphere-stock, B388 mouse, B398, B444, B508
  sphere-autofill (in review; its preview panel sits top left). Their reports are in `.scratch/landed/<lane>/`.
- Node data: `SphereGridBoard` reads the game's `panel.bin` node-kind table. `BoardKind` has `IsLock`/`LockLevel`
  (1..4), `IsAbility`, `IsEmpty`, `StatName()`, `DisplayAmount` (HP ×50, MP ×5, others ×1) and `EffectLabel()`
  ("Strength +4"). Per-character activation is already read for drawing the board.
- The grid view already has a collapsible section (the empty-node fill section, `SphereGridView.cs` near line 2015):
  follow its pattern and style.
- Empty nodes can hold player-made stat nodes (filled with HP/Str/... spheres). Count them apart from the original
  nodes, and say which is which.

## Do

1. **Pure stats model (EditMode-tested):** `SphereGridStats.Compute(board, character)` returns, for the whole grid
   and for the current character:
   - totals: nodes, activated by this character, percentage; nodes activated by anyone in the party;
   - by type: each stat (HP, MP, Strength, Defense, Magic, Magic Defense, Agility, Luck, Evasion, Accuracy), abilities
     (split by the four ability colours if the data has it), locks by level, empty nodes, and player-filled nodes;
   - for each stat, the breakdown by amount (+1, +2, +3, +4; HP +200/+300; MP +10/+20/+40 …, read from the data,
     never a hard-coded list) with activated/total for this character;
   - the stat total still to gain if every remaining node of that stat were activated (e.g. "Strength +38 left");
   - remaining locks per level vs Key Spheres held (the same counts B508 uses: share the code, don't copy it).
2. **Panel:** a collapsible panel on the grid screen (collapsed by default, a key or pad binding to open it, its
   open/closed state remembered). One row per type: name, activated/total, a small bar, and an arrow that expands
   the per-amount breakdown. It switches with the character (S/D) and updates when a node is activated. It must not
   cover the node info box, the toolbar or B508's auto-fill preview: check at 1280×720, 1920×1080 and 2974×1338.
3. **Cost:** compute when the board or character changes, never per frame. Opening the panel allocates nothing per
   frame.
4. **Tests that fail first:** the stats model on a synthetic board (counts, per-amount breakdown, percentages,
   player-filled nodes counted apart, locks vs keys), and the panel's expand/collapse state.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|SphereGridView|SphereGridStats|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it.
- Live, hidden on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-stats`, developer saves only (an
  early save and a late one, e.g. `--devsave=27` and `--devsave=109`): a self-test that opens the grid and the
  panel, expands two types, switches character, and checks the panel's numbers against the model with PASS lines.
  Pictures of the panel collapsed and expanded at 1280×720 and 2974×1338, both looks.

Runner: glm54 (it can't read images: the lead checks the pictures); glm54 or Opus-medium review. Starts after B508
lands if they touch the same panel area.
