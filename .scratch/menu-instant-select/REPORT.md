ready c722116bd

# menu-instant-select

Picking an airship destination now opens the game's question in 0.04 to 0.08 s from any row (before: 1.71 s for row 18),
with no direction key and no cursor sound for the rows between. The question still makes its own sound as it opens.

## What was built

- **Native** (`menu_select.rs`, `ffxu_game_menu_*`): sets the row in the menu's own script during one game update, uses
  the script's own silent redraw, can confirm, then checks the script did it. Another script menu is one table row.
- **Airship:** the destination list, and clicks on List / Input / Search. If the game refuses, the old key walk runs.
- **API 67** `ffxu.game_menu.state/select/trigger`. The question is read only. 66 stays reserved.
- `cursor_sound.rs` now knows the airship's cursor sound, 0x47; it knew only 1, so walks there were never quietened.

## Callers audited

Only the airship's two menus are script menus, and both are wired. **Still walking:** `MenuList`, the battle menus, aiming,
gil, shops, items, equipment, abilities, overdrive, status, formation, party picker, arena, sphere grid. They use the
engine's own list windows and need a second primitive. B476 limits each walk to one sound. List: `impl.txt`.

## Checks

| Check | Result |
|---|---|
| `tools/native.sh test linux`, `clippy` | exit 0 |
| Linux and Windows builds | same 366 `ffxu_` exports |
| EditMode, merged tree | 955 passed, 0 failed, 1 skipped (needs the game folder) |
| Live, x-left, merged: Glass and Minimal | 6 of 6 picks each, 0 keys |
| Live lock-step, before the merge | 9 of 9, 0 keys |
| Live Lua, before the merge | both menus, refusals |

Native tests ran before the merge, which changed nothing under `native/`, and failed first. The C# tests came after the
code; I put the old walk back to see them fail.

## Known gaps

- `state()` allocates nothing on FFXU's side, but any Lua call costs the interpreter: 912 B an update, as `os.time()` does.
- Not run live: a click on a first-menu row away from the cursor, Lua under Glass or Minimal, Windows.
- `--airship-top-mouse` failed 1 of 4 runs, stalled boarding on map 374 before any menu; cause unknown.

**Owner check:** on the airship, click a far destination: the question at once, one sound.

`.scratch/menu-instant-select/` keeps `impl.txt` and the logs it cites.
