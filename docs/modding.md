# Lua mods

FFXU runs small Lua mods beside the game: they read the game's state, react to its events, draw a panel or a toast,
and ask for the few things the F12 panel can already ask for (speed, pause, a quick save). A mod cannot read or write
files, start programs, use the network or change the game's memory. A changed file reloads its mod while the game
runs. This is **mod API version 1** (lane B62); later versions add to it, and a mod says which version it needs.

The engine is [MoonSharp](https://github.com/moonsharp-devs/moonsharp) 2.0 (Lua 5.2, BSD 3-Clause), vendored in
`unity/FFXUnity/Assets/Plugins/MoonSharp/`. The C# side is its own assembly, `Runtime/Modding/` (`FFXU.Modding`); the
core only knows the Mods page's rows and two settings.

## A mod on disk

A mod is a folder in `<data>/mods/` (the data folder FFXU already uses; Settings › Mods › Mods folder opens it):

```
<data>/mods/hello-ffxu/
  mod.toml       what the mod is
  main.lua       its entry script
  settings.toml  optional: the player's own settings for it
  lib/util.lua   optional: more scripts, for require("lib.util")
```

`mod.toml` is a TOML subset: strings, whole numbers, decimals, true/false, arrays and `[tables]`. It has no inline
tables, multi-line strings or `[[arrays of tables]]`.

```toml
id = "hello-ffxu"        # required: lowercase letters, digits, - and _ (64 at most), and the folder's name
name = "Hello FFXU"      # required: shown on the Mods page
version = "1.0.0"        # required: any text
api = 1                  # required: the mod API it needs (this FFXU runs 1; a higher number is refused)
entry = "main.lua"       # optional, main.lua by default: a .lua file inside the folder
enabled = true           # optional, true by default: on until the player switches it

[settings]               # optional: the mod's settings and their defaults (ffxu.settings)
title = "Hello FFXU"
```

Mods load in the order of their ids (ordinal: `a-mod` before `b-mod`), and every handler of an event runs in that
order. Each mod runs in its own Lua state; mods share nothing.

A broken `mod.toml`, a script that doesn't compile, an error in a handler, or a call over its time budget stops only
that mod. Its handlers, its panel and any pause it held go away. The error shows on the Mods page and once in a
toast, and the other mods run on. Saving a fix (or Reload on the Mods page) starts it again.

## Turning mods on and off

- **Settings › Mods**: the "Lua mods" switch turns the whole loader on or off. It is on by default; nothing loads
  until a mod is in the folder. Each mod has its own row (name, version, On/Off/Error) with its last error under it,
  then "Reload all mods" and "Mods folder". The player's choice per mod is kept in the user settings
  (`EnabledMods`, `DisabledMods`), only where it differs from the mod's own `enabled`.
- **`--no-mods`** turns the loader off for one run; **`--mods`** turns it on for one run, whatever the switch says.
- **Automated runs** (self-tests, benchmarks, shots, the sweep, any `--devsave` run) have mods off unless they pass
  `--mods` or `--selftest-mods`, so a mod in the data folder never changes a test.
- **`--mods-dir=PATH`** loads another folder for one run.

## The sandbox

A mod's Lua has the base functions, `string`, `table`, `math`, `bit32`, `coroutine`, metatables and `os.time`,
`os.clock`, `os.date` and `os.difftime`. It does not have `io`, the rest of `os`, `debug`, `load`, `loadstring`,
`loadfile`, `dofile`, `collectgarbage` or `string.dump`. Only Lua source is read; a precompiled chunk is refused.
Changed from plain Lua:

- `require(name)` loads `name.lua` once, from inside the mod's own folder (dots are folders: `require("lib.util")`
  is `lib/util.lua`). Nothing outside the folder, and no C modules.
- `print(...)` writes to the player log like `ffxu.log`.
- `string.rep`, `..`, `string.gsub`, `string.format` and `table.concat` refuse results over 1 MiB; `table.unpack` refuses
  over 8,192 items; pattern matching checks the time budget; re-entrant native callbacks (`table.sort`, `string.gsub`,
  metamethods, `xpcall`, `coroutine.resume`) are depth-capped; `rawset` and `table.insert`/`remove`/`sort` refuse the
  read-only `ffxu` tables.

**Time budgets.** Each call into a mod has a budget of real time: loading (the entry script) 100 ms, a `frame`
handler 2 ms, any other handler 4 ms. A hook counts the interpreter's instructions and reads the clock every 256 of
them. Over the budget, the call is stopped with an error that `pcall` cannot catch, and the mod stops ("stopped
after 4 ms (its budget): an endless loop?"). A `while true do end` costs the frame its budget and no more.

**Limits.** A panel shows 16 lines of up to 120 characters under a 64-character title, and a toast up to 120
characters. The log takes 50 lines a second per mod; the rest are dropped, with one line saying so.

## API version 1

Everything is in the global table `ffxu`, which is read-only, as are its tables.

| Name | Since | What it does |
| --- | --- | --- |
| `ffxu.api` | 1 | the API version this FFXU runs (1) |
| `ffxu.id`, `ffxu.name`, `ffxu.version` | 1 | the mod's own, from `mod.toml` |
| `ffxu.log(...)` | 1 | a line in the player log, `[mod <id>] text` (arguments joined by tabs) |
| `ffxu.on(event, fn)` | 1 | calls `fn` on each `event` (below); several handlers run in the order added |
| `ffxu.off(event, fn)` | 1 | removes `fn`; true if it was there |
| `ffxu.state` | 1 | the game's state now (below), read-only |
| `ffxu.ui.panel(title, lines)` | 1 | the mod's one panel: a title and a table of lines (or one string with `\n`) |
| `ffxu.ui.hide_panel()` | 1 | removes the panel |
| `ffxu.ui.toast(text)` | 1 | a toast, in the pickup toasts' style |
| `ffxu.request.speed(n)` | 1 | the game speed, ×0.25 to ×8 (snapped to the speed keys' steps) |
| `ffxu.request.pause(on)` | 1 | holds the game (true) or lets it go (false); a stopped mod lets go |
| `ffxu.request.quick_save()` | 1 | the Esc menu's save here, where Save anywhere allows one |
| `ffxu.settings` | 1 | the `[settings]` of `mod.toml`, with `settings.toml` (same keys, top level) over it |

Each request answers `true`, or `false` and why not: "Save anywhere is off", "a save or load is already in
progress", the game's own reason a save isn't allowed here, and so on.

### Events

| Event | Since | Arguments | When |
| --- | --- | --- | --- |
| `update` | 1 | | each game update FFXU sees (about 30 a second at ×1; more at higher speeds) |
| `frame` | 1 | seconds since the last frame | each drawn frame (keep it cheap: a 2 ms budget) |
| `map_loaded` | 1 | map id, place name | a new map, once it has loaded |
| `battle_start` | 1 | | a battle begins |
| `battle_end` | 1 | its length in game seconds | the battle is over (at ×2, a 60 s battle takes 30 s of real time) |
| `menu_opened` | 1 | `"pc"`, `"esc"` or `"main"` | FFXU's PC menu, the Esc menu or the game's main menu opens |

A handler added during an event runs from the next one. Handlers run on the game's main thread, after FFXU's UI has
read the update. They never run during a reload or while another mod runs.

### `ffxu.state`

| Field | Since | What |
| --- | --- | --- |
| `map` | 1 | the map (room) id, -1 before the game runs |
| `map_name` | 1 | the place's name as the save screens show it ("" where there is none) |
| `room` | 1 | read-only table for the current room: `id` (same as `map`), `level` (e.g. `"/map/ptkl/ptkl10/"`), `key` (short level name, e.g. `"ptkl10"`), `name` (same as `map_name`) |
| `update` | 1 | the game update the state is from |
| `game_time` | 1 | the game's clock, seconds |
| `speed` | 1 | the game speed asked for (1 = normal) |
| `paused`, `battle`, `movie` | 1 | true while the game is held, in a battle, or a movie plays |
| `menu`, `control` | 1 | true while a menu is open, or the player has the control |
| `party[i]` | 1 | the front line in order: `name`, `index`, `hp`, `max_hp`, `mp`, `max_mp` |
| `battlers[i]` | 1 | active battle actors (empty outside battle): `index`, `name` (with letter suffix for same-named foes), `letter` (`"A"`.. or `""`), `enemy`, `dead`, `targetable` (while picking a target in active combat, matches the game's live target list for the open command) |
| `leader.x`, `.y`, `.z` | 1 | the leader's position in the field (nil when there is none) |

A party member's `index` is the character (0 Tidus, 1 Yuna, ...); in a battle its HP and MP are the live values.
`#ffxu.state.party`, `#ffxu.state.battlers`, `ipairs` and `pairs` work on the read-only tables as on plain ones.

### The panel

FFXU places the panels down the left side, in the mods' load order. It hides them with its other overlays while a
menu, a movie, the map, the F12 panel, a save screen or the name entry is up. A mod has one panel: calling
`ffxu.ui.panel` again replaces its text. Only changed lines are redrawn, so calling it each update with the same text
costs little.

## Live reload

A file watcher notes a change to any file in a mod's folder; a poll of each mod folder every 2 s stands behind it,
for when Linux's inotify watches run out. A quarter of a second after the last change (editors save in steps), at the
start of the next frame, that mod alone is reloaded:

- **gone**: its handlers, its panel, its pause hold, its Lua state (globals, upvalues, required modules);
- **kept**: nothing of its Lua state (API 1 has no way to keep something across a reload);
- **read again**: `mod.toml`, `settings.toml` and every script; a mod that failed gets another try;
- **other mods** are not touched. A new folder loads; a deleted one is unloaded.

A reload never happens inside a call: changes are noted on the watcher's thread and applied on the main thread
between frames.

## Examples

The repo's `samples/mods/` holds two; they are not shipped into the data folder. Copy a folder into `<data>/mods/`
to try it.

- `hello-ffxu`: a panel with the map's name, each party member's HP and the game speed, redrawn when it changes.
- `battle-log`: a toast at each battle's start and end, the end with its length and the party's HP.

```lua
-- the whole of a mod that plays battles at x1 and puts the speed back after
local before = 1
ffxu.on("battle_start", function()
  before = ffxu.state.speed
  ffxu.request.speed(1)
end)
ffxu.on("battle_end", function(seconds)
  ffxu.request.speed(before)
  ffxu.log(string.format("the battle took %.1f s", seconds))
end)
```

## Checks

- EditMode `ModdingTests`: the TOML subset, `mod.toml` (good, each missing field, a wrong api), the sandbox (each
  blocked library absent, a loop stopped within its budget, read-only state, `require` inside the folder), the
  order of handlers, events' arguments, reload without leaked handlers, an error stopping only its mod, the switch.
- `--selftest-mods=samples/mods --devsave=7` (docs/dev-tools.md): the samples on the game.
