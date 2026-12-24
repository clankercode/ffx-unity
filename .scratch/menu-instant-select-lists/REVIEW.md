land
Reviewed at 9bd975e89 (Opus 5.6 xhigh, independent review 1)

# Review 1: menu-instant-select-lists

0 blockers, 0 majors, 2 minors. The selection itself is sound: all 19 new kinds match ffx-rust, and a jump leaves the
same game memory as walking there with the keys. Minor 1 is in the docs and is worth fixing before a mod author copies it.

## Findings

| # | Class | Where | Finding |
|---|---|---|---|
| 1 | Minor | `docs/modding.md:3927`, `:4000-4028` | The third Lua example does not work in the game, and the `main_menu` row gives the wrong order |
| 2 | Minor | `native/ffx-unity-core/src/menu_select.rs`, `note()` | Every selection uses up one of the 400 host notes kept for crash reports |

### 1. The key items example never reaches the key items
The example triggers `main_menu` entry 1 as "Items", then waits for `menu_tabs`. I ran its steps live (x-boss, developer
save 108), with the `update` handler turned into a loop:

- **As written:** entry 1 is the Sphere Grid. The example opened its member choice and gave up after 240 frames. The
  player is left in that choice.
- **With entry 2, which is Items on this save:** the game goes straight into the Use list (`items`). The tab bar only
  comes up after a Cancel, so it gave up again. I found no mod call that presses Cancel.

Line 3927 says "Items first, then Abilities, Equipment". The live order was Sphere Grid, Items, Abilities, Overdrive,
Equipment. In ffx-rust (`main_cmd_options`) the Sphere Grid takes the first place from story flag `0x43` on. `state()`
does not say which entry is which.

The EditMode test passes because its fake shows the menus in the order the example expects.

**Fix:** correct line 3927, and start the example on the open Items tab bar: `menu_tabs` 4, then `key_items`. The lane's
own live run did exactly that (`live-tabs-2.json`, updates 5279 to 5290). Change the test's order to match.

### 2. Selections push other notes out of the crash report
`ffx_host::log::note` keeps the first 400 notes of a run and drops the rest. The report printed when the game thread ends
shows the last six kept. Each selection adds one, so a mod that moves a cursor often, or a few long batch sales, fills it.
After that a crash report shows old selections and nothing recent. In `live-shop-lists-player.log` all six are already
selections. The first lane added the line; this lane makes it common.

**Fix:** note refusals only, or log selections only when a trace flag is on.

## Per-menu audit against ffx-rust

Every kind's page slot, step, record and control function match the page's own state machine. So do the cursor, scroll,
count and visible-row fields of the six controllers.

| Kinds | Slot / step | Record | Control | Trigger |
|---|---|---|---|---|
| `main_menu` | 1 / 5 | slot record, cursor `0x01871548` | `0x008e0350` | yes |
| `menu_tabs` | pages 3, 7, 12, 13, 21 | `0x023cc128` | `0x008e3880` | yes |
| `items`, `item_sort` | 3 / `6`, `0x1b` | `0x0186a394` | `0x008c6dd0` | yes |
| `key_items` | 3 / `0x2f` | `0x0186a398` | `0x008c6dd0` | no: a Confirm only leaves |
| `abilities` | 2 / 4 | `0x0186a394` | `0x008c6dd0` | yes |
| `gear_sort` | 3 / `0x27` | `0x0186a37c` | `0x008c7630` | yes |
| `equipment` | 4 / `0x13` | `0x0186a61c` | `0x008b44b0` | yes |
| `overdrives` | 21 / 9 | `0x0186a714` | `0x008d0e90` | no: a Confirm only leaves |
| `overdrive_modes` | 21 / 6 | `0x0186a718` | `0x008d0e90` | yes |
| `aeon_growth` | 7 / `0x12`, own step 2 | `0x0186a5a8` | `0x008cd460` | yes |
| `aeon_stats` | 7 / `0x1a` | `0x0186a5ac` | `0x008cd6d0` | yes |
| `customize_gear`, `customize_abilities` | 9 / 1, own step 2, 7 | `0x0186aa30`, `0x0186aa34` | `0x008d5830`, `0x008d5810` | yes |
| `gear_shop_buy`, `gear_shop_sell` | 12 / `0xc`, `0x19` | `0x0186aaf0`, `0x0186aaf4` | `0x008d77f0`, `0x008d79c0` | yes |
| `item_shop_buy`, `item_shop_sell` | 13 / `0xa`, `0x15` | `0x0186ac34`, `0x0186ac38` | `0x008d9da0`, `0x008d9df0` | yes |
| `dialog_choice` | no menu open | text box `0x01868a90` | `0x008b64e0` | no: the answer is the player's |

- **Bounds and rollback:** a row outside the list is refused before anything is written. A refused trigger puts the
  cursor, view, help line and pad back byte for byte (native tests; live, 4 of 4 refused items were as before).
- **Guards on the game's thread:** the menu, its kind, the row and the save borrow are checked again just before the
  controller runs. A paused game runs no update. An open yes/no window or a tutorial also stops it.
- **The player goes first:** in an update with any press or repeat, the request waits.
- **Sounds:** this lane does not touch `cursor_sound.rs`. A jump presses no direction, so there is no cursor sound to
  drop. Confirm and refusal sounds are the game's own.

## Item 1 (the four R1 minors)

All fixed. The board branch is taken for `AirshipList` only, and refuses when paused or when another screen holds the
input. `first` and `visible` follow the board, with the cursor always in view. Both wordings are right. The lane's Glass
and Minimal runs show the first three live.

## Clicks (item 3)

- A click asks once, sends no key while the game answers, then confirms by the driver's old checks. A refusal, or a jump
  that does not show, falls back to the key walk with one cursor sound.
- I followed every caller. Keys, wheel and hover never start a jump, including in the shop's reordered list and the
  Overdrive modes. No click sends its Confirm twice.

## Checks run

| Check | Result |
|---|---|
| `git status --short` | clean, before and after |
| `check-privacy.py` | clean, exit 0 |
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux ... menu_select cursor_sound game_menu` | 35 passed, 0 failed, 0 game-gated skipped |
| `tools/unity.sh check` | exit 0 |
| `check-test-filter.py`, the brief's filter | exit 0, all 5 changed classes |
| EditMode, full filter and guards, run 1 | **1 failed**, 1,244 passed, 1 skipped (see below) |
| EditMode, the same, run 2 | 1,245 passed, 0 failed, 1 skipped (`Api41...`, needs the game folder) |
| Exports of the lane's builds | Linux 366, Windows 366, identical |
| `git merge-tree --write-tree ffxu-dev HEAD` | no conflicts, no file changed on both sides (ffxu-dev `d2199ceb3`, 42 commits ahead) |
| API, scope | `CurrentApi` 67; nothing under `upstream/`, `Settings/`, `ProjectSettings/`, `Packages/` |
| Live, x-boss, hidden and muted | finding 1 |

**The failed test** is `SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor`: "loading: over its 500 ms
budget". That budget is wall-clock time, and the machine's load was above 200. The lane does not touch that code.
ffxu-dev already fixes it in `3fffcb918`, which this branch does not have yet.

**The lane's live logs.** I recounted 111 jumps, 0 lost, 3 updates at most; 2 overlap a sound, as the report says. In the
failed Abilities run the self-test's key walk confirmed one entry too far (Overdrive), before any click. The player
without this lane did the same on Equipment (Status). I agree it is not this lane's.

## Notes, no action needed to land

- The request's lock is held while the controller runs. For a trigger that includes opening the next page, so Unity's
  thread waits that long if it asks for the answer then. By reading only; no stall showed in the live runs.
- In a shop, a click on the selected row confirms it. The cursor now arrives at once, so a quick double click on a far
  row can open the amount window or the sale question, where the walk was often still under way before. Nothing is
  bought or sold without a further answer. By reading only.
- A request made just before a pause is carried out when the pause ends. By reading only.
- The Windows plug-in installed under `Assets/` in this worktree is from 3 December. The 366 exports are in
  `.build/native/windows`. Install that one before making a Windows player here.

## Not verified

- Windows at run time.
- The refusal buzzer live. The native tests check it.
- Live triggers in abilities, equipment, overdrive modes, the aeon lists and the four shop lists by Lua (jumps only).
- A real pointer. The self-tests call the pages' click handlers. The Equipment run passed but shows no jump: only the
  last six notes are printed, and none is a selection.
- The merged result with ffxu-dev, beyond the clean merge.

My probes, results and logs are in `.scratch/menu-instant-select-lists/r1/` (ignored by git). The player I started is
stopped, and I did not use x-left.
