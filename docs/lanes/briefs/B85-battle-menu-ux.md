# Lane B85 `battle-menu-ux`: hover highlights only, a Party button to swap members, and a Back tab

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/UI/BattleMenuView.cs` (the command window: pages as tabs, `ClickTab`, `TabKey`, `PickTarget`, the body
  hover and click near `BodyHovered`, `_outline`);
- `Runtime/UI/Battle/BattleModel.cs` (`CommandList`: depth, page, window kind), `BattleData.cs`, `AimWalk.cs`;
- `Runtime/UI/Battle/BattleTargetOutline.cs` (lane B28: target outlines);
- `Runtime/UI/MenuList.cs` (rows, hover, the game's own keys) and `Runtime/GameInput.cs` (the game's buttons:
  Confirm, Cancel, L1, R1…);
- `docs/dev-tools.md` (the battle self-tests: `--selftest-battle-ui`, B28/B49 body hover and click checks in
  `BattleUiSelfTest.cs` and `OverdriveSelfTest.cs`).

Lane B80 `gear-compare` (in flight) also edits `BattleMenuView.cs` lightly (a compare pane beside Weapon/Armor).
Merge `ffxu-dev` often; when B80 lands, keep both.

Write in English. Three parts, one commit each (or more), in this order. Every part works in both looks.

## 1. Hovering an enemy highlights it; a click aims; a second click confirms (owner, 2026-12-06)

> "when changing enemy due to hovering them, it can be a bit glitchy because the camera moving can cause the mouse
> to pick something else while the camera is moving to focus the other enemy. Ideally we should highlight enemies
> on hover but not swap the target to them yet, clicking them should swap the target, and clicking again confirms
> the move/attack."

Today a pointer moved over a body aims the game's target cursor at it (`PickTarget(hovered, false)`), the game's
battle camera turns to it, and the body under the still pointer changes. The new rule:
- **Hover:** outline/highlight the body under the pointer only (FFXU's own drawing; a hover look distinct from the
  game's target cursor). Send nothing to the game. The camera doesn't move.
- **First click on a body that isn't the current target:** aim the game's cursor there (as hover does today). The
  camera may turn; the pointer's body changing under the camera's motion must not aim anything.
- **Click on the current target:** confirm (the game's own Confirm), as today.
- Keep lane B49's rules: a body of the other side swaps the side on click (now: the first click swaps and aims, a
  second confirms; say if the game makes that one step). Whole-side aims (All enemies / All allies) confirm on a
  click on any of the side. The CTB bar's rows and the target list's rows: hover highlights only, click aims, click
  again confirms, the same rule (check what they do today and make them match).
- **Checks:** update `BattleUiSelfTest` / `OverdriveSelfTest` body steps (hover sends no aim; click aims; second
  click confirms; the action runs) and an EditMode test for the rule. Live on developer save 7's Besaid battle
  (`--battle=8,0,4`), both looks, x-left windowed, with a 60 fps clip of hover → click → click.

## 2. A Party button in the battle menu that opens the party list to swap members (owner, 2026-12-06)

> "design and add a new section to the battle menu that let's you swap party members. It should be a button that,
> when clicked, shows the party menu."

- In FFX, swapping is the game's own: a party member's turn, press the swap button (L1 by default on PC, check
  `GameInput`'s layout) and the game opens its reserve list; pick a member, and the swap uses that turn. Find the
  game's own way (ffx-rust read-only: the battle command window's change-member path, `docs/formats/`) and drive
  it with the game's own keys. Never write the party in memory.
- **The button:** a visible "Party" (or "Swap") control on the command window, in the same style as the page tabs
  (B28), shown when the game allows a swap this turn (greyed with the reason when it doesn't: no reserve members,
  a battle that forbids it). A click opens the game's party list; FFXU's window draws that list (name, portrait,
  HP/MP, status) like its other lists, and a click on a row swaps (the game's Confirm). Keyboard and pad keep the
  game's own key.
- Design it first: a short note in the report with a picture of the button's place and the open list, at 16:9 and
  4:3, both looks. Keep the command window's size steady when the button shows or hides.
- **Checks:** a self-test that opens the party list from the button, swaps a member, and sees the game's party
  change (a developer save with three or more members and reserve members: find one, say which). An EditMode test
  for when the button shows, greys or hides.

## 3. A `< Back` tab in every submenu Cancel backs out of (owner, 2026-12-06)

> "in sub menus like that, we should add a '< Back' button (maybe as a tab alongside 'commands' and 'equip >'?).
> should show on switch menu, item menu, weapon/armor menus, skills/special/{blk,wht} magic/etc. Any sub menu where
> cancel button goes back."

- A `< Back` tab at the left of the tab row (before `Commands` / `Equip ▸`), shown at any depth where the game's
  Cancel goes back a level: the Party list (part 2), Items, Weapon, Armor, Skill, Special, Black Magic, White Magic,
  Summon, Overdrive and Trigger lists, and the target window. A click sends the game's own Cancel once (one level
  back), as the mouse's back button does today (23e6776, FFXU menus Back; game menus tap X).
- Not shown at the top level (the main command list), where Cancel does nothing or something else.
- The tab row keeps its place and size when Back shows (no jump of the rows under a still pointer, lane B21's rule).
- **Checks:** an EditMode test for where Back shows (depths, pages, target window), and a live picture of Back on
  Items, Black Magic and the target window, both looks; a click on each goes back one level.

## When done

Write `.scratch/battle-menu-ux/REPORT.md` in the worktree, first line `ready <sha>`:
- for each part, what changed, the pictures and clip (paths), the self-tests and their results;
- the developer save used for the swap and how the game's own swap path was found;
- EditMode totals; the 3-save sweep is not needed unless you touch shared code (say why not).

Commit it with `git add -f` as the last commit, and stop. A review follows (RULES).
