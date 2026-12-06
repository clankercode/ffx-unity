# Lane B91 `lua-api-2`: Lua mods API version 2: UI built in Lua, more state, more events, state kept across reloads

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; note "Lua first where it fits, and grow the Lua API");
- `docs/modding.md` (API 1: the sandbox, budgets, events, `ffxu.state`, the panel, live reload);
- `Runtime/Modding/` (`ModHost`, `ModRuntime`, `ModPanels`, `ModBudget`, `ModState`, `ModsSelfTest`) and the tests
  `ModdingTests`; `samples/mods/` (`hello-ffxu`, `battle-log`);
- `.scratch/landed/lua-mods/REVIEW.md` (B62's review: what the sandbox refuses and why);
- the UI toolkit FFXU uses (`Runtime/UI/Ui.cs`, `MenuList.cs`, `PickupToasts.cs`, the battle HUD), to see what a Lua
  UI would need.

Write in English. One commit per step (or more).

## Why (owner, 2026-12-06)

> "The lua plugins idea: that is cool. We might be able to add some functionality through that or design certain
> elements/ui/etc so that it uses lua and is hot-reloadable (so we don't need to recompile and restart the game).
> Whenever we need to we should expand the surface of the lua plugins stuff so that it is always becoming more capable
> and more useful."

API 1 can show one text panel and a toast, read a little state, and ask for speed, pause and a quick save. API 2
makes Lua a real place to build FFXU's own UI and small features, reloading live.

## Part 1: UI from Lua (the main part)

- **Widgets:** a mod can make more than one panel and place each one (anchor to a screen corner or edge, inside B11's
  safe area or the full window, offset, size), and lay out simple elements in it: text lines with colour and size,
  a row of label + value, a progress bar, an image from the mod's folder (PNG), a button the mouse can click (an
  `on_click` handler), and a list with a highlighted row. Use FFXU's own UI style (the panels, fonts and colours the
  game menus use), so a Lua panel looks like part of FFXU.
- **Show when:** a panel can say where it shows (field, battle, menus, always) and hide itself under the Esc menu
  and in movies.
- **Input:** a mod can bind a key the player hasn't used (through FFXU's key binds, shown in Settings › Controls under
  the mod's name), and gets `on_key` events while its panel has the pointer or the key is pressed.
- **Cost:** only changed elements are rebuilt (as API 1's panel does); no per-frame allocation for an unchanged
  panel; a budget per mod per frame for UI work, like the call budgets.
- **Proof that it's useful:** rebuild one small existing FFXU element as a bundled Lua mod beside the C# one (for
  example the FPS counter's text line, or the battle's turn-order labels, or a new "encounter counter" panel), behind a
  setting, and show it updating live when its `.lua` file is edited while the game runs.

## Part 2: more state and events

- `ffxu.state`: the active battlers in battle (not the save's front line during a summon or swap: B62's follow-up),
  each with HP/MP/max, status, position on screen (for labels over heads); the enemies' names and HP when Sensor or
  Scan has revealed them; the current room id and name, the story progress, gil, the play time, the look (Classic or
  Remastered).
- Events: `battle_start`, `battle_end` (won, fled, lost), `turn` (whose), `damage` (who, how much, the number's
  kind), `room_enter`, `look_changed` (F7), `menu_open` / `menu_close`, `item_got`.

## Part 3: keep state across a reload

- `ffxu.store`: a small table a mod can write that survives a live reload (and optionally a restart, saved beside
  `settings.toml`), with a size cap. Document it as API 2.

## Rules for the API

- Everything new is API version 2 (`ffxu.api == 2`); API 1 mods keep working unchanged.
- The sandbox and budgets from B62 apply to every new call: no file access outside the mod's folder, no unbounded
  loops or allocations, a mod's error disables that mod only, with a message. Never write the game's memory from Lua.
- Document every call and event in `docs/modding.md` (a table like API 1's), with one example each.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` with new `ModdingTests` for each new call (including sandbox refusals
  and budget limits). Fix the known flake in `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` while here
  (count steps, not wall-clock time; B62's follow-up).
- Live on x-left or x-boss hidden: the samples plus the new UI mod in the field and in battle (developer save 7,
  `--battle=8,0,4`), pictures of each widget, and the live-edit proof (the file changed, the panel changed, no
  restart: log lines with times). Cost: main-thread work with the mods on and off (mean, p95/p99).
- The 3-save sweep only if you touch shared code outside `Runtime/Modding/` (say).

## When done

Write `.scratch/lua-api-2/REPORT.md` in the worktree, first line `ready <sha>`: the API 2 surface (a table), the
pictures, the live-edit proof, the cost, the EditMode totals, and a short list of what API 3 should add next. Commit it
with `git add -f` as the last commit, and stop. A review follows (RULES).
