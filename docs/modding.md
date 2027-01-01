# Lua mods

FFXU runs small Lua mods beside the game: they read the game's state, react to its events, draw a panel or a toast,
and ask for the few things the F12 panel can already ask for (speed, pause, a quick save). A mod cannot read or write
files, start programs or change the game's memory. It cannot use the network either, with one exception the player
has to allow: a mod that says `net = true` may hold one link to the multiplayer relay the player chose
([API 56](#api-version-56)). A changed file reloads its mod while the game runs. **Mod API version 1** came with lane B62; **version 2** (lane B91, [below](#api-version-2)) adds windows built
from Lua, key binds, the battle's battlers, more events and `ffxu.store`. A mod says which version it needs; an API 1
mod runs on as before and doesn't see the API 2 calls.

The engine is [MoonSharp](https://github.com/moonsharp-devs/moonsharp) 2.0 (Lua 5.2, BSD 3-Clause), vendored in
`unity/FFXUnity/Assets/Plugins/MoonSharp/`. The C# side is its own assembly, `Runtime/Modding/` (`FFXU.Modding`); the
core only knows the Mods page's rows and two settings.

## A mod on disk

A mod is a folder in `<data>/mods/` (the data folder FFXU already uses; Settings › Mods › Mods folder opens it).
A mod may have Lua scripts, replacement game files under `files/`, or both:

```
<data>/mods/hello-ffxu/
  mod.toml       what the mod is
  main.lua       its entry script (optional when files/ is present)
  files/         optional: game files by archive path (ffx_ps2/..., ffx_data/...)
  settings.toml  optional: the player's own settings for it
  lib/util.lua   optional: more scripts, for require("lib.util")
```

Game files under `files/` are mounted at boot through ffx-rust's file mod hook (`ffx_host::mods::setup`), respecting the
same on/off switches as Lua mods (Settings › Mods, `--no-mods`, `--mods`, `--mods-dir=`, and automated runs off by
default). Files read on each map or battle load (monster files `battle/mon/_mNNN/mNNN.bin`, formation files
`battle/btl/<field>_<id>/<field>_<id>.bin`, field scripts) apply on the next load; files read once at boot (`btl.bin`,
kernel tables like `monster1.bin`–`3.bin`) take effect on the next start.

`mod.toml` is a TOML subset: strings, whole numbers, decimals, true/false, arrays and `[tables]`. It has no inline
tables, multi-line strings or `[[arrays of tables]]`.

```toml
id = "hello-ffxu"        # required: lowercase letters, digits, - and _ (64 at most), and the folder's name
name = "Hello FFXU"      # required: shown on the Mods page
version = "1.0.0"        # required: any text
api = 1                  # required: the mod API it needs (this FFXU runs 73; a higher number is refused)
author = "FFXU"          # optional (API 40): who made it, shown as "by FFXU" on the mod's card
authors = ["A", "B"]     # optional: several names (a list, as in ffx-rust's mod.toml; a plain string is refused)
description = "..."      # optional: one-line description shown on the mod's card in Settings › Mods
entry = "main.lua"       # optional, main.lua by default: a .lua file inside the folder
enabled = true           # optional, true by default: on until the player switches it
keep_store = false       # optional (API 2): save ffxu.store beside settings.json, read at the next start
net = false              # optional (API 56): asks for the multiplayer link (ffxu.net); the player must allow it too
shared_battle = false    # optional (API 61, 63, 64): asks to share and steer battles with other players; needs net = true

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
- **Bundled mods** (API 2): FFXU ships its own mods in the player's `StreamingAssets/mods/` (`FFXUnity_Data/StreamingAssets`
  on Linux and Windows) and loads them after the player's folder; a player's mod of the same id wins. Each is on or off
  as its `mod.toml` says (`enabled`, true unless it says `false`) until the player switches it on Settings › Mods, and
  they reload live like any other. `--no-bundled-mods` leaves them out.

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
- A string holds UTF-16 characters, not bytes. `string.byte` and `string.char` round-trip 0 to 255 for every mod
  (since lane B596; before it `string.byte` gave 63 for 255, a fault in MoonSharp), so a string with one character per
  byte can hold binary data. `string.byte` gives 63 (`?`) for a character above 255; `string.unicode` gives its code.
  `string.format("%c", 0)` is empty: write a zero byte with `string.char(0)`.

**The network.** There is no socket, no URL and no request call. `ffxu.net` ([API 56](#api-version-56)) is the only way
out: one link to one multiplayer relay, for a mod whose `mod.toml` says `net = true`, while Settings › Mods › **Allow
network mods** is on (off by default). The player names the relay; a mod cannot give an address or read it. FFXU
owns the socket, the encryption, the handshake and the session's secret token, and shows the mod only whole messages.
A mod that also says `shared_battle = true` may share battles with the other players' games ([API 61](#api-version-61))
and their Overdrives ([API 64](#api-version-64)), switch random battles off, hold one for a moment and take the player to
another room ([API 63](#api-version-63)), under the same switch.

**Time budgets.** Each call into a mod has a budget of real time: loading (the entry script) 100 ms, a `frame`
handler 2 ms, any other handler 4 ms. A hook counts the interpreter's instructions and reads the clock every 256 of
them. Over the budget, the call is stopped with an error that `pcall` cannot catch, and the mod stops. The Mods page
and the toast say "<mod> took too long and was stopped; see Mods › Logs" (API 23 wording, every mod), and the log keeps
the detail ("update: over its 4 ms budget"). That toast is said once, whole, where nothing covers it: its own box top
centre for 6 seconds (lane B544), on as many rows as the sentence takes. The pickup feed's row (one line, cut, and
covered in a battle) says it only while the game's UI has no such box.
Turning the mod on again from its row on the Mods page restarts it at once.
A `while true do end` costs the frame its budget and no more. Work FFXU does for a mod inside one of its calls (building
a result table, a read-only wrapper, a lazy list's row) is host work: it is not counted against the mod's budget (up
to 50 ms of credit a call). Each host call still counts a few steps of the mod's own, so a loop that only calls host
functions passes the free work and is stopped at its deadline like any other. Long work of the mod's own goes in
`ffxu.task` (API 23) in slices.
A mod's first three calls after it loads or reloads get the loading budget, since they also pay one-time warm-up
(the runtime compiling the paths they take, a first window build) that a busy machine can stretch past 4 ms.
A call over its time that has done little work (under 20,000 steps) is not stopped: the time went to the host (a
garbage collection, a loaded CPU), not the mod. A loop passes that much work in well under a millisecond.

**Limits.** A panel shows 16 lines of up to 120 characters under a 64-character title (past 16 a last line says how many
more there were), and a toast keeps up to 120 characters. A toast is one row of the pickup toasts' feed (380 px: about
40 characters in regular, 37 in the host's bold error rows), and FFXU cuts every toast a mod raises to that row itself,
at a word's end with an ellipsis, so say what matters first. A row is one line: only a toast's first line shows, and
while the Esc menu is up its Mods page shows what was said, whole. A toast that leads with the mod's own name (`Grant AP
& Spheres: not in battle`) gets the name rule of the cheat refusals: the reason shows whole where it can, and the name
is what is cut. The log takes 50 lines a second per mod; the rest are dropped, with one line saying so.

## API version 1

Everything is in the global table `ffxu`, which is read-only, as are its tables.

| Name | Since | What it does |
| --- | --- | --- |
| `ffxu.api` | 1 | the API version this FFXU runs (71) |
| `ffxu.id`, `ffxu.name`, `ffxu.version` | 1 | the mod's own, from `mod.toml` |
| `ffxu.authors` | 40 | read-only array of the mod's author names, from `author` / `authors` in `mod.toml` (empty when none) |
| `ffxu.log(...)` | 1 | a line in the player log, `[mod <id>] text` (arguments joined by tabs) |
| `ffxu.on(event, fn)` | 1 | calls `fn` on each `event` (below); several handlers run in the order added |
| `ffxu.off(event, fn)` | 1 | removes `fn`; true if it was there |
| `ffxu.state` | 1 | the game's state now (below), read-only |
| `ffxu.ui.panel(title, lines)` | 1 | the mod's one panel: a title and a table of lines (or one string with `\n`) |
| `ffxu.ui.hide_panel()` | 1 | removes the panel |
| `ffxu.ui.toast(text)` | 1 | a toast, in the pickup toasts' style |
| `ffxu.request.speed(n)` | 1 | the game speed, ×0.25 to ×16 (snapped to the speed keys' steps: 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16) |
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
| `menu_opened` | 1 | `"pc"`, `"esc"` or `"main"` | FFXU's PC menu, the Esc menu or the game's main menu opens (the battle results page is not counted: it is a battle's tail) |

A handler added during an event runs from the next one. Handlers run on the game's main thread, after FFXU's UI has
read the update. They never run during a reload or while another mod runs.

### `ffxu.state`

| Field | Since | What |
| --- | --- | --- |
| `map` | 1 | the map (room) id, -1 before the game runs |
| `map_name` | 1 | the place's name as the save screens show it ("" where there is none) |
| `place` | 65 | the index of the place `map_name` names, nil where there is none (see [API version 65](#api-version-65)) |
| `room` | 1 | read-only table for the current room: `id` (same as `map`), `level` (e.g. `"/map/ptkl/ptkl10/"`), `key` (short level name, e.g. `"ptkl10"`), `name` (same as `map_name`) |
| `update` | 1 | the game update the state is from |
| `game_time` | 1 | the game's clock, seconds |
| `speed` | 1 | the game speed asked for (1 = normal) |
| `paused`, `battle`, `movie` | 1 | true while the game is held, in a battle, or a movie plays |
| `menu`, `control` | 1 | true while a menu is open, or the player has the control. The battle results page is not a menu to mods (it is a battle's tail, see `ffxu.loop`); a chest's gear exchange still is |
| `party[i]` | 1 | the front line in order: `name`, `index`, `hp`, `max_hp`, `mp`, `max_mp` |
| `battlers[i]` | 1 | the battle's battlers (empty outside battle): see [`ffxu.state.battlers`](#ffxustatebattlers) |
| `leader.x`, `.y`, `.z` | 1 | the leader's position in the field (nil when there is none) |
| `lightning` | 9 | the Thunder Plains' lightning dodges: `known`, `strikes`, `dodged`, `best`, `streak` (see [API version 9](#api-version-9)) |
| `kimahri` | 10 | Kimahri's party/battle status and learnt Ronso Rages: `joined`, `in_battle`, `rages` (see [API version 10](#api-version-10)) |
| `sensor`, `no_overkill` | 15 | in battle: whether party Sensor is active and whether the battle forbids overkills (false outside battle; see [API version 15](#api-version-15)) |

A party member's `index` is the character (0 Tidus, 1 Yuna, ...); in a battle its HP and MP are the live values.
`#ffxu.state.party`, `#ffxu.state.battlers`, `ipairs` and `pairs` work on the read-only tables as on plain ones.

### The panel

FFXU places the panels down the left side, in the mods' load order. It hides them with its other overlays while a
menu, a movie, the map, the F12 panel, a save screen or the name entry is up. A mod has one panel: calling
`ffxu.ui.panel` again replaces its text. Only changed lines are redrawn, so calling it each update with the same text
costs little.

## API version 2

`api = 2` in `mod.toml`. Everything in API 1 stays; these are added. The sandbox, the time budgets and the limits of
API 1 apply to every call here too; an error in a click handler or a key handler stops that mod alone, with its
windows, its keys and its pause.

| Name | What it does |
| --- | --- |
| `ffxu.ui.window(id, spec)` | opens or updates the mod's window `id` (below); the same spec again changes nothing |
| `ffxu.ui.set(window, item, value)` | changes one element (by its `id`) without the rest of the spec; false if there's none. What each kind takes is under [Changing one element](#changing-one-element) |
| `ffxu.ui.close(id)` | removes a window; false if it wasn't open |
| `ffxu.keys.bind(name, key, label)` | binds a key nobody uses to the mod's action `name`; the `key` event gets `name`; answers `true` and the key bound, or `false` and who holds it |
| `ffxu.store` | a plain table kept across live reloads (and restarts with `keep_store = true`) |
| `ffxu.state.enemies`, `.turn` | the battle's enemies alone (`enemies[i]`), and whose turn it is (a battler index, nil when none; `battlers` is API 1, below) |
| `ffxu.state.story`, `.gil`, `.play_time` | the story progress, the party's gil, the play time in seconds |
| `ffxu.state.entrance`, `.room_code` | the entrance the room was entered by, the running event's name (`"bs/bsil0300"`) |
| `ffxu.state.look` | `"remastered"` or `"classic"` (F7) |

### Windows

A window is a box in FFXU's own UI style (the menus' panel, font and colours), placed in a corner, on an edge or in
the middle, laid out top to bottom. A mod has 16 windows at most, a window 48 elements.

```lua
ffxu.ui.window("counter", {
  title = "Encounters",
  anchor = "top_right",      -- top_left, top, top_right, left, center, right, bottom_left, bottom, bottom_right,
                             -- under_minimap (API 9: under FFXU's minimap)
  area = "safe",             -- "safe": FFXU's safe area (the box the HUD and menus use); "full": the whole window
  x = 0, y = 60,             -- a plain translate from the anchor, in UI pixels (1280×720 reference):
                             -- positive x always moves RIGHT, positive y always moves DOWN, whatever the anchor.
                             -- A right/bottom anchor therefore needs a NEGATIVE x/y to move inward:
                             --   x = -12, y = -120  (bottom_right) puts the window 12 px from the right edge,
                             --   120 px above the bottom; x = 12, y = 120 would push it fully off-screen.
  width = 230,               -- 0 or none: as wide as its contents; height likewise
  show = "field",            -- "field", "battle", "menus" (the game's own menus), "always", or a table of them
  follow = nil,              -- a battler's index: the window floats over its drawn head instead, each frame (area "full" suits it)
  avoid_hud = nil,           -- smooth HUD keep-out avoidance: defaults to false for fixed anchors, true for follow windows
                             -- a second window on an anchor that already has one open steps aside (40 px toward
                             -- the free side of the screen, again for each further window) so the window behind
                             -- still shows its title and its [×]; the step is clamped so the window stays on
                             -- screen, and a step the screen's edge took back is no step: when the window would
                             -- cover the title bar of one behind it, it walks along x (40 px at a time, toward
                             -- the free side first) to where those title bars are on show, 8 px clear of the
                             -- window. A dragged window stays. A framed window is opaque in both looks, so a
                             -- window behind one never shows through it (a bare window has no frame, and stays clear).
  on_key = function(key) end, -- keys pressed while the pointer is over the window ("H", "Digit1", "Numpad1", "Space")
  collapsible = false,       -- (API 24) the title bar folds the body (a left click on it toggles it). Needs a title; ignored on a bare window
  collapsed = false,         -- (API 24) ask it folded. A title click holds until the mod passes a different value.
                             -- Folded, the window is its title bar alone; it expands to its height again (lane B538)
  on_fold = function(folded) end, -- (API 27) the player folded (true) or unfolded (false) it by its title
  items = {
    {"text", "Hello", size = 18, color = "gold", bold = true, align = "center"},
    {"row", "Battles", "3", id = "battles"},                 -- a label left, a value right (a long value wraps inside the window)
    {"bar", 0.75, label = "HP", value = "390/520", color = "hp", height = 5},
    {"image", "icon.png", height = 32},                      -- a PNG in the mod's folder, 1 MiB and 1024 px at most
    {"button", "Reset", on_click = function() ... end},
    {"list", {"one", "two", "three"}, selected = 1, on_select = function(i) ... end},
    {"space", 8},
    -- (API 58) {"text_input", id = "code", ...}: a field the player types into, see "API version 58"
  },
})
ffxu.ui.set("counter", "battles", 4)
```

Colours are `#rgb`, `#rrggbb`, `#rrggbbaa` or a name from FFXU's palette: `text`, `title`, `accent`, `gold`, `hp`,
`mp`, `low`, `bad`, `good`, `muted`, `white`, `black`. Text is clipped at 200 characters, a list at 64 rows. A list is
its own scroll area, never a box its rows paint out of. Where its window runs out of room it takes the height that
leaves what follows it its first screen (about three rows at the least; more than one long list share it), clips the
rest and scrolls (mouse wheel, scrollbar, gamepad Right Stick Y), and brings a newly selected row into view. What
follows the list is shown whole while it asks for no more than 55% of that screen; a taller rest is cut there, the
window's body scrolls for it, and the list keeps its share (45%). The pad's stick scrolls a list that has at least as
much to show as the window's body, and the body otherwise. In a window of a fixed `height` UI Toolkit's own squeeze
gives a list that room; in one whose body scrolls (`max_height`, a resizable window, from API 66 a `height` too) the
host does, against the window's `max_height` rather than the window as it stands, so a list grows back when the layer
grows. A list that fits is as tall as its rows, 80 px at the least. A `cards` list is given that room too (lane B537),
and in a window of a height of its own it takes all of it under a few cards: its box ends where the panel's does, at
every size the player drags the window to (`max_height`, where a mod gives one, stays its cap), and what follows it
never takes the room of three of its cards. The words of a row wrap inside the list, at its spaces (a word too long for
the row breaks and goes on), and the row is as tall as its lines: a long label is never cut at the list's edge. A
button's own label wraps the same way inside the button.

Every window hides under the Esc menu and FFXU's PC menu, in movies, and while the map, the developer panel, a save
screen or the name entry is up. Windows sit over the HUD and under every FFXU screen. In battle, a window with
something to click in it (a button, a list with `on_select`, a tab) draws over the battle HUD too, still under Scan and
every FFXU screen; one without (a counter, a bar) stays under the game's UI there, and out of battle every window does.
One that sets `avoid_hud = true` has said the HUD comes first: it stays under the battle HUD too, buttons or not.
The same holds where the player drags it: dragged onto the party panel, it is moved clear of it, whole, since it fits
above it. And it is never taller than the room a bottom HUD panel leaves above it: at 720 px a long one is capped to
the room above the party panel, and its body and its lists scroll inside that (B464's follow-up h). A window with no
such room under it is whole again, and so is a list that fits again after one that did not (it had stood at 80 px).
A window with a button, a list or `on_key` takes the mouse where it is drawn: a click on it never walks the party
(click-to-move) or reaches the game. The wheel over such a window, or over any window with more than it shows, is the
window's: neither the game nor FFXU's cameras turn with it. The same goes for the pad's right stick and R2 while a
window has something they scroll, and for L2 while one folds (lane B610).
Buttons, list rows, section heads and cards act when the mouse button is let go on them, and do nothing when it is let go
elsewhere (sections and cards acted on the press before lane B610). A section head or a card also does nothing when the
press was dragged 4 px or more, even if it ends on it; a button or a list row still acts then.
FFXU's toasts stand clear of the mods' windows while there is room beside them.
A window opened on an anchor where another one is steps aside only when the two would overlap: windows that `x` and `y`
put side by side stay where they are.
A `collapsible` window ([API 24](#api-version-24)) takes the mouse where it is drawn, as one with a button does: a
chevron left of the title points down while open and right while folded, the body hides, and a left click on the title
folds or unfolds it at once. Folded, the window is its title bar alone (lane B538): the frame closes under the title
and the window's height goes with the body, whatever height it asked for or was resized to; it expands to that height
again.

**Fold marks** (lane B460). Every fold mark in a mod window is a drawn chevron in its own fixed-width box left of the
words, never a glyph in the text, so the words sit at the same x folded and open: a `collapsible` window's title, a
`"section"` head, and a `"list"` row whose text starts with `"▸ "` (folded) or `"▾ "` (open). A list row like that draws
the chevron and the rest of its text (`"▸ Besaid (3/5)"` shows a right-pointing chevron, then `Besaid (3/5)`); other
rows draw as before. Esc › Mods does the same for section heads and for action labels that start with `"▸ "`/`"▾ "`.

**Cost.** The view rebuilds only what changed: a window's layout when its place, its size or its elements' kinds
changed, an element's content when its text or value changed. Calling `ffxu.ui.window` each update with the same spec
costs the comparison and no UI work, but building the spec's tables in Lua still counts against the handler's budget
(2 ms for `frame`, 4 ms for `update` and the other events): on a busy machine a large window rebuilt every update can trip it. Rebuild when what the
window shows changes (keep the last values and compare, as `samples/mods/widgets` and FFXU's own counter do), or
change one element with `ffxu.ui.set`. **UI budget:** a mod makes 300 `ffxu.ui.*` calls a frame at most; past that it
stops ("more than 300 UI calls this frame (its UI budget)"), and a `pcall` doesn't catch it.

**Caps.** A list keeps 64 rows, `cards` 128 cards and 6 chips a card, `tabs` 12 tabs, a `table` 64 rows and 8 columns.
What is past a cap is not drawn, and the element's last line says so ("3 more rows are not shown: a list keeps its first
64."; a strip of tabs or chips ends in "+3"). Before lane B610 it went without a word. The same goes for a `list` row of
`ffxu.ui.settings` (16) and a blitzball card section (12); settings past a mod's 32 are named in the log.

### Changing one element

`ffxu.ui.set(window, item, value)` takes, by the element's kind:

| Kind | `value` |
| --- | --- |
| `text`, `button`, `section` | its text |
| `row` | its value (the right side) |
| `bar` | the fill, 0 to 1, or `{ fill =, value =, label = }` with the ones to change |
| `image` | the file |
| `space` | the height |
| `list`, `cards` | the rows, or a number: the selected one (0 none) |
| `tabs` | the tabs |
| `table` | the rows |
| `flow` | the graph; without `on_click`, `width` or `height` in it the chart keeps the ones it was given |
| `text_input` | the text |

It answers `true` when the element is there and can show the value (changed or not), and `false` when there is no such
element or when a `list`, `cards`, `tabs`, a `table` or a `flow` is given something that is no table (nor a number, for the
first two). A mistake inside the table (a chart without `nodes`, a table's row that is no table) is still an error, and
so is a `bar` given neither a number nor a table. Before lane B610 `tabs` and `cards` answered `true` to any value and
showed no change, a `list` or a `table` given a word stopped the mod, and a `flow` stopped it whatever it was given. Cards
keep their `max_height` and their selected card when their rows are set.

### Keys

`ffxu.keys.bind("toggle", "H", "Show the counter")` takes H for the mod while nobody else uses it: not one of FFXU's keys
(any mode, fixed or rebound), not one the game reads, not a modifier, not another mod's. It answers `true` and the key
it bound, by its Input System name (the player's own from `settings.toml` when there is one), or `false` and who holds
the key. A refused bind is also a line in the log: `ffx mods: <mod>: key H for 'toggle' not bound: ...`. So a mod
with a preferred key tries its next choice when the first is refused, and names the key it has, not the one it asked
for (the bundled Smarter Autobattle mod does: P is FFXU's pause key, so its pause key is Y). A key one of FFXU's
screens reads for itself is refused the same way, and the refusal names the screen (`T is held by FFXU: Sphere Grid
(Grid Stats)`): the Sphere Grid's T, G and numpad `+`/`-`; the FFXU menus' Enter, numpad Enter, Space, Backspace, C,
X, the four arrows, W, S, D, Tab, PageUp and PageDown; the Status page's R; and the airship list's 1-5, numpad 1-5
and V (`FfxuKeys.ScreenKeys` lists them; lane B569, after a mod's pause key had taken T). A screen keeps its key
whatever else sits on it: Tab is the menus' Toggle as well as Camera lock's default key, so it is refused as the
camera's while that action sits on it and as the menus' once the player has moved it elsewhere. A press (the window
focused, no FFXU menu or text field up) raises the mod's `key` event with the name. The player picks another key in
the mod's `settings.toml`; one that is now refused leaves the mod without that key until it is changed (the log says
by whom), and the mod is read again when the file is saved:

```toml
[keys]
toggle = "J"
```

Settings › Controls lists the mods' keys under "Mod keys", by mod; FFXU's own rebinds and the game's refuse a key a mod
holds. A stopped mod's keys go. A mod binds 8 keys at most. Key names are the Input System's (`H`, `F5`, `Numpad7`,
`Digit1` or `1`).

`on_key` gets the same names: `Digit3` for the 3 above the letters, `Numpad3` for the keypad's, `Minus` and `NumpadMinus`,
`Space`, `Enter` and `NumpadEnter`, `Backspace`. They are not Unity's older `Alpha3` and `Keypad3`. While the pointer is over
a window with `on_key`, a key its own mod bound goes to `on_key` alone and raises no `key` event (lane B610: one press did
both). Another mod's bound key still raises that mod's event there.

### `ffxu.store`

A plain table (not read-only) for what the mod wants to keep. When the mod reloads (a saved edit, Reload, the switch)
the store's strings, numbers, booleans and tables of them are copied out and given to the new script as `ffxu.store`;
functions and other values are left behind. With `keep_store = true` in `mod.toml` it is also written to
`<data>/mod-stores/<id>.store.json` when the mod stops (the game quits, the mod is switched off) and read at the next
start. A store over 64 KiB of text, 4,096 entries or 8 levels deep isn't kept (the log says why) and the mod starts with
an empty one.

```lua
ffxu.store.battles = (ffxu.store.battles or 0) + 1   -- counts on across every reload
```

### `ffxu.state.battlers`

Every mod (API 1 and 2) has it. In a battle, each battler taking part: the active party (an aeon during a summon, the
swapped-in member after a swap) and every enemy, minions that the game keeps out of its own "exists" flag (Sinscales)
included. Never an actor the game won't let anyone aim at (its cursor flag is 0: props and parts such as the
airship's Cid and Magic Urn, Fire Rifles that die with their holder) or a monster slot left from an earlier battle;
the game's own target rule, so a label drawn from this list only ever sits over a real target. Out of battle the list
is empty. `ffxu.state.enemies` (API 2) lists the same tables, enemies only.

| Field | What |
| --- | --- |
| `index` | the battle's index: 0..17 the party (Tidus 0; aeons included), 20.. the enemies |
| `name` | as the battle shows it (fiends that share a name get A, B, C: "Sinscale A") |
| `letter` | that letter alone (`"A"`, `"B"`, ...), or `""` |
| `enemy`, `revealed` | an enemy; its HP shown by Sensor or Scan (party members are always revealed). In a duel the other team's characters are enemies too: indices below 20, always revealed, no `monster_id` |
| `targetable` | while a target is being picked: the open command can aim at it (the game's live target list); otherwise alive only once the battle is already active (false during the opening), so it is not a general aimable flag |
| `hp`, `max_hp`, `mp`, `max_mp` | the live values; nil for an enemy not revealed |
| `ctb`, `dead`, `haste`, `slow` | its turn counter and statuses |
| `acting` | its turn now (`ffxu.state.turn` is the index, nil when none) |
| `x`, `y` | where its head is drawn on the screen this frame, 0..1 from the top left; nil when it isn't in view or is hidden by the battle camera (e.g. while the camera focuses on the party). The game's head point moves once per game update, but the models and the camera are drawn blended between updates; `x`, `y` follow the drawn model (the head point's bone-local offset applied to its head bone as posed this frame, or a ragdoll's own), so a window placed there moves smoothly at any frame rate and game speed. For tall monsters standing on screen whose head extends past the top edge, `x`, `y` stay non-nil so following bars clamp cleanly at the top edge. Because `x`, `y` reflect the current render frame's blend, display aspect, and ragdoll pose, mods that log or compare them across runs will see frame-timed values rather than fixed per-update coordinates. Damage numbers and target hands likewise follow the drawn model each frame |
| `statuses` | (API 11) read-only array of active lasting status IDs read from the game's battle actor status fields (e.g. `{"protect", "shell", "haste", "nul_blaze"}`), empty when none |
| `limit_bar` | (API 11) true when the game's enemy Overdrive gauge flag is active for this foe (boss aeons and rival aeons, for instance); false for ordinary enemies and party members |
| `limit`, `limit_max` | (API 11) Overdrive gauge value and maximum; always present for party members, present for an enemy only while `limit_bar` is true (else nil) |
| `arena_id`, `captures` | (API 13) an enemy's monster arena list row (0-based) and that fiend's capture count (0..10); nil for enemies the arena doesn't list and for party members |
| `monster_id`, `raw_hp`, `raw_max_hp`, `overkill`, `targeted`, `depth` | (API 14) monster id (`0x1000 + mNNN`), always-available HP/Max HP (ignore Sensor), overkill flag/spent boolean, cursor target flag, and camera depth |
| `scanned`, `overkill_threshold`, `raw_overkill_threshold`, `overkill_left`, `raw_overkill_left`, `raw_mp`, `raw_max_mp`, `raw_limit`, `raw_limit_max` | (API 15) Scan flag, Sensor-gated and always-available overkill threshold/remaining counter, and always-available MP/Overdrive twins (see [API version 15](#api-version-15)) |

### Events (API 2)

| Event | Arguments | When |
| --- | --- | --- |
| `battle_end` | seconds, `"won"`, `"fled"` or `"lost"` | API 2's event adds the result (API 1 handlers still get seconds alone): won when the results showed or every enemy seen fell (dead, at 0 HP, or gone from the battle before it ended), lost when the whole party fell, else fled. A duel's is the player's own: won or lost, and fled for a draw or one called off |
| `turn` | battler index, name | a battler's turn begins (its command window, or its action) |
| `damage` | battler index, amount, kind | a damage number appears: `"hp"`, `"heal"`, `"mp"`, `"miss"`, `"immune"`, `"overkill"` (once per number shown; none for a number the last battle left listed, and none in a battle's first 30 game updates, which is one second of the game's at every speed) |
| `room_enter` | map id, entrance, place name | a room has loaded (with `map_loaded`) |
| `look_changed` | `"classic"` or `"remastered"` | F7 or Settings switched the look |
| `menu_open`, `menu_close` | `"pc"`, `"esc"` or `"main"` | a menu opens or closes (the battle results page is not counted: it is a battle's tail) |
| `item_got` | text, count, kind | a pickup: `"gil"`, `"item"`, `"equipment"`, `"key_item"` |
| `key` | the bind's name | a key the mod bound went down |

```lua
ffxu.on("damage", function(who, amount, kind)
  if kind == "hp" and amount >= 9999 then ffxu.ui.toast("Max damage!") end
end)
```

### The bundled mod: Encounter counter

`StreamingAssets/mods/encounters` is FFXU's first element built in Lua: a left-side field window (`anchor = "top_left"`,
clear of the top-right minimap and pushed smoothly below FPS HUD / booster badges when shown) with the battles fought,
won, fled and lost, the gil they brought and the last result, a Reset button, and in battle an HP bar over each enemy
Sensor or Scan has shown. H shows or hides it. Its totals live in `ffxu.store` (`keep_store`), so editing its
`main.lua` while the game runs reloads it with the counts intact. Turn it on in Settings › Mods.

## API version 3

`api = 3` in `mod.toml` (lane B134). Everything in API 1 and 2 stays; adds the read-only `ffxu.data` table so a
hot-reloadable script or content pack can inspect monster data and register live file overrides within the sandbox.

| Name | What it does |
| --- | --- |
| `ffxu.data.monster(id)` | read-only table for monster `id` (`0..1000`): `id`, `code`, `name`, `scan`, `model`, `stats`, `elements`, `statuses`, `spoils`; returns `nil, reason` if unavailable |
| `ffxu.data.override_file(archive_path, relative_path)` | registers a live file override from a file inside the mod's own folder (symlinks escaping the folder and `..` are refused; 64 overrides per mod at most); returns `true`, or `false, reason` |
| `ffxu.data.clear_override(archive_path)` | removes one live file override registered by this mod; returns `true` if one was removed |

Live file overrides registered through `ffxu.data.override_file` apply on the next map or battle load (files read once at
boot still require a restart) and are automatically cleared when the mod reloads, stops, or errors.

## API version 4

`api = 4` in `mod.toml` (lane B138). Everything in API 1 to 3 stays; `ffxu.data` gains two reads of the game's tables
as the game sees them, the editor mod (`ffxu-editor`, written by the Kernel tables and Text windows) included. Each read
costs 2048 steps of the mod's budget (it parses one table natively), so a mod reads what it needs once, not every frame.

| Name | What it does |
| --- | --- |
| `ffxu.data.kernel(table, id)` | read-only table of record `id` (`0..65535`) of kernel table `table` (`"item"`, `"command"`, `"monmagic1"` …, the names the Kernel tables window shows): each field by its schema key (`power`, `mp_cost` …) as a number, text fields as strings with tags; `nil, reason` when the table or record doesn't exist |
| `ffxu.data.message(document, key)` | one line's text in the player's language, control codes as tags (`{01}`, `{c:41}`, `{raw:ff}`), or `nil, reason` |

`document` is the id the Text window shows: `scene:<map>` (`scene:bsil0000`), `battle:<battle>` (`battle:bika00_10`),
`menu:menumain`, `macro:macrodic` and `kernel:<name>_txt` (`kernel:btl_txt`). `key` is the line's key: a number for
scene, battle and menu lines; `"slot.i"` (and `"slot.i.2"` for a second form) in the macro dictionary; `"id.n"`
(`"0.0"`: record 0's first string) in kernel text.

To change a table or a line, a mod ships the edited file in its folder and registers it with API 3's
`ffxu.data.override_file`: the Kernel tables and Text windows save the same files into `ffxu-editor/files/`, so a
saved edit is a file to copy. Scene and battle lines apply at the next load of that map or battle; kernel tables,
menu, macro and kernel text are read when the game starts, so they need a restart.

```lua
local potion = ffxu.data.kernel("item", 0)
ffxu.log(potion.name .. " power " .. potion.power)        -- Potion power 4
ffxu.log(ffxu.data.message("scene:bsil0000", 0) or "?")
```

## API version 5

`api = 5` in `mod.toml` (lane B161). Everything in API 1 to 4 stays; `ffxu.fire` lets a mod inspect live Remastered
fire state and safely tune its appearance for the lifetime of the mod. Tuning applies only under the Remastered look
(Classic is never altered) and is cleared automatically when the mod stops, errors, reloads or is disabled.

| Name | What it does |
| --- | --- |
| `ffxu.fire.state()` | read-only table `{ enabled, weapon_fire, blade_fire, gear_fire, blade_style, active, weapon_active, brightness, warmth }`; `weapon_active` counts the weapons being tracked, including ones hidden this frame or of a kind switched off, not only flames drawn |
| `ffxu.fire.tune(options)` | applies bounded Remastered fire tuning (`brightness` in `0.5..1.5`, `warmth` in `0.75..1.25`, `weapon_fire` boolean; lane B178: `blade_fire` and `gear_fire` booleans switch the flame along a sword's blade and the flame on other weapons, each kind left to the game's own sprites when off; these two keys came within API 5 without a version bump, so an older build answers `false, reason` to them; lane B253: `blade_style` `"sheet"` (one fire along the whole blade, the default) or `"plumes"` (lane B178's row of upright plumes), likewise without a bump); returns `true`, or `false, reason` on invalid keys/values |
| `ffxu.fire.reset()` | clears this mod's fire tuning immediately; returns `true` |

```lua
local st = ffxu.fire.state()
ffxu.log("fires=" .. st.active .. " weapon_fires=" .. st.weapon_active)
ffxu.fire.tune({ brightness = 1.15, warmth = 1.05, weapon_fire = true })
ffxu.fire.tune({ blade_fire = false })        -- swords keep the game's own fire sprites
ffxu.fire.tune({ blade_style = "plumes" })    -- swords burn as a row of plumes, not one sheet
```

## API version 6

`api = 6` in `mod.toml` (lane B172). Everything in API 1 to 5 stays; `ffxu.anim` lets a content pack play its own
clips in place of the game's motions, on characters drawn through the person rig (the stand-in, `--anim-standin=c001`,
or any replacement mapped to the canonical person rig). The game still decides which motion plays, when, how fast and
where the character stands: a clip turns bones only. Hips and root translation, root motion and the motion's events
stay the game's. The Classic look never plays a clip.

| Name | What it does |
| --- | --- |
| `ffxu.anim.override(motion, spec)` | plays a clip in place of `motion`; returns the registration's id, or `nil, why` |
| `ffxu.anim.clear(id)` | removes one of this mod's registrations; `true` when one went |
| `ffxu.anim.rig(model)` | read-only `{ model, kind, bones, sockets }`: the canonical bones and sockets `model`'s rig map has, or `nil, why` |
| `ffxu.anim.socket(slot, name)` | read-only `{ x, y, z, qx, qy, qz, qw }`: socket `name` (`"Hand.R"`) of drawn character `slot` this frame, world space, or `nil, why` |

`motion` is `"model:number"` (`"c001:0x1040"`, `"c001:4160"`) or the whole `Actor.Motion` number
(`0x00011040`): the motion's character, as the game names its models (kind letter and three digits, `ch_create_name`),
and the motion's number. NPCs play shared sets, so a registration covers whoever plays that motion. `spec`:

- `asset` (required): a `*.clip.json` inside the mod's folder, relative (`clips/wave.clip.json`); no `..`, no path
  out of the folder, no symlink anywhere between the file and the folder, 4 MiB at most;
- `blend` (0): the cross-fade into and out of the clip in game frames (1/30 s), `0..240`; 0 blends as the game does
  (below);
- `mask` (all tracks): a list of canonical bones that take the clip (`{ "RightUpperArm", "RightLowerArm" }`); the
  clip's other tracks still shape the masked bones' chain, but leave those bones to the game;
- `loop` (the clip's own `loop`): `true` wraps the clip, `false` holds its last frame.

A registration is refused, with an error in the log and over the game (the mod runs on), for an unknown option, a
motion that names no character, a missing or unreadable clip, a path outside the folder, a link, an oversize file, a
clip that is not on the person rig or has a bone the rig doesn't know, a mask bone the clip has no track for, another
mod's motion, or over 64 registrations from one mod (256 and 2^20 rotation keys over all mods).

A **reload clears the mod's registrations first**, then runs the script again; a stopped, failed or disabled mod's
registrations go too. A character that was playing a cleared clip fades back to the game's pose over 4 game frames
(or the registration's `blend`).

### How a clip plays

- **In step with the game.** The clip's time comes from the game's own motion frame, blended between the game's two
  updates at the drawn moment exactly like the rest of the pose: the game's motion span (its start and length) is
  stretched over the whole clip, so one loop of the game's motion is one loop of the clip at every game speed (×1 to
  ×8) and every frame rate. A clip's `fps` is used only for a motion with no span.
- **Blending as the game does.** When the game changes motion it cross-fades over its hokan frames; the layer
  fades from the pose it drew last toward the new target with the game's own weight (`1 − HokanLeft / max(1, Hokan)`,
  1 once the game's blend is done). A cut (a room change, a battle start, a load) snaps; a motion the game
  changes without a blend (hokan ≤ 1) snaps; a last loop the game parks counts as finished.
- **Rotations only, on the canonical rig.** Each track is the bone's turn away from its rest in the canonical frame
  (Unity's: y up, the character facing +z, its right +x); the drawn bone's global is `Q · rest global`. A model whose
  bones hang in another frame (the game's own models come in y-down) gets the same turn in its own, so one clip reads
  the same on every model. A bone without a track rides its parent. `hips_position` is read and kept for tools, never
  applied.

### The clip file

```json
{
  "format": 1,
  "rig": "person",
  "fps": 30,
  "frames": 2,
  "loop": true,
  "tracks": [
    { "bone": "RightUpperArm", "rotations": [0, 0, 0.5736, 0.8192,  0, 0, 0.6428, 0.7660] },
    { "bone": "RightLowerArm", "rotations": [0, 0, 0.7071, 0.7071,  0, 0, 0.8192, 0.5736] }
  ]
}
```

A two-frame clip that lifts the right arm and bends the forearm (x, y, z, w per frame; `hips_position`, x, y, z per
frame, is optional).

`format` 1, `rig` `"person"`, `fps` in `(0, 240]`, `frames` `1..3600`, `1..64` tracks, each `bone` one of the
person bones (`Hips`, `Spine`, `Chest`, `UpperChest`, `Neck`, `Head`, `Jaw`, `LeftEye`, `RightEye`,
`Left/RightShoulder`, `Left/RightUpperArm`, `Left/RightLowerArm`, `Left/RightHand`, `Left/RightUpperLeg`,
`Left/RightLowerLeg`, `Left/RightFoot`, `Left/RightToes`) once, and `rotations` four numbers per frame (unit
quaternions; they are normalised).

### Motions on party members and battlers

Each `ffxu.state.party[i]` and `ffxu.state.battlers[i]` gains, while a drawn character stands for it (nil otherwise):
`slot`, `motion` (the whole `Actor.Motion`), `motion_frame`, `motion_speed` and `motion_done` (the game's blend into
the motion has finished: bit `0x10000` of its flags). `motion_frame` is read when asked for, so it is always the
current update's frame and costs nothing while unread. Event `motion(slot, motion, frame)` fires once per drawn
character whose motion changed in a game update (never while no mod handles it). API 1 to 5 mods see none of this.

```lua
-- the whole of a pack that waves instead of Tidus's idle
local id, why = ffxu.anim.override("c001:0x1040", { asset = "clips/wave.clip.json", blend = 6, loop = true })
if not id then ffxu.log("no wave: " .. why) end
ffxu.on("motion", function(slot, motion, frame)
  ffxu.log(string.format("slot %d now plays 0x%08x", slot, motion))
end)
```

The repo's `samples/mods/anim-wave` is this pack, with its clip made by `tools/make-wave-clip.py` (an original
wave from a few sines, no game data). Try it on the stand-in:
`--mods --mods-dir=<folder holding anim-wave> --anim-standin=c001 --devsave=7`.

## API version 7

`api = 7` in `mod.toml` (lane B180). Everything in API 1 to 6 stays; `ffxu.blitz` reads a blitzball match and the
team menus as FFXU reads them for the radar and its cards (the "FXBZ" record, `docs/dev-tools.md`), read-only. A mod
can draw its own radar, a stats panel or a shot advisor from it; it can't change the match.

| Name | What it does |
| --- | --- |
| `ffxu.blitz.state()` | `nil` outside a match and the team menus, else a read-only table built for this call (below) |

Fields (slots 0-7 are the player's team, 8-15 the opponents; positions and facings in the game's field units):

- every time: `match` (a match is on), `team_menus` (the half-time and pre-match menus, room 347), `tutorial` (the
  Luca tutorial), `update` (the game update the record was read at);
- in a match: `score_ours`, `score_theirs`, `clock` (seconds into the half), `seconds_left` (when the half's length is
  known), `holder` (the ball holder's slot, when known), `movement` (`"auto"`, `"manual_a"` or `"manual_b"`, omitted in
  the tutorial; lane B368, within API 7), `camera_yaw` (the blitz camera's ground-plane forward yaw in radians,
  `atan2(target.z - eye.z, target.x - eye.x)`, matching `swimmers[i].facing`, omitted when unavailable; lane B368),
  `menu` (`"pass"`, `"action"`, `"other"` or `nil`),
  `pass_target` (the slot the pass menu's cursor is on), `ball` `{ x, y, z }`, `swimmers` (a list of
  `{ slot, ours, x, y, z, facing, asleep, sleep }`, `facing` in radians where the game gives one; `asleep`
  is true while a sleep tech has him out and `sleep` is his ticks left), and, for a holder of ours,
  `holder_hp` and `techs` (a list of `{ id, cost, offered, kind }`: every equipped technique; `offered` is false
  where the game leaves it off the play menu, `kind` is `"shoot"`, `"pass"` or `"other"`);
- in the team menus: `players` (a list of `{ slot, player, mark, hp, sp, en, at, pa, bl, sh, ca }`; `mark` is the
  opponent slot the player marks, when set).

```lua
ffxu.on("update", function()
  local s = ffxu.blitz.state()
  if s and s.match and s.holder then
    ffxu.ui.panel("Blitz", { string.format("%d - %d, %ds left, ball with slot %d",
      s.score_ours, s.score_theirs, s.seconds_left or -1, s.holder) })
  end
end)
```

## API version 8

`api = 8` in `mod.toml` (lane B211). Everything in API 1 to 7 stays; `ffxu.menus.extra()` reads Triangle › Aeons,
Triangle › Customize and the story tutorial that opens them, as FFXU's pages read them (the "FXXM" record,
`docs/dev-tools.md`), read-only. A mod can draw its own aeon card or an "enough spheres?" panel from it; it can't
choose a row or change an aeon or a piece of gear.

| Name | What it does |
| --- | --- |
| `ffxu.menus.extra()` | `nil` unless the Aeons, Customize or tutorial page is open, else a read-only table built for this call |

Fields (numbers are the game's own ids: kernel command and ability ids, item ids, party slots):

- every time: `slot` (`"aeons"`, `"customize"`, `"tutorial"`), `tutorial` (the story tutorial runs it), `focus`
  (`"aeon_commands"`, `"aeon_list"`, `"aeon_status"`, `"aeon_abilities"`, `"aeon_attributes"`, `"customize_gear"`,
  `"customize_abilities"` or `"other"`), `cursor` (the game's cursor row in the focused list, when there is one),
  `update`, and `rows` (the open list, the game's order);
- an ability row: `{ index, id, kind, usable, item, need, owned }` (`index` is the game's row; `item`, `need` and
  `owned` when the row costs an item); a gear row: `{ index, id, abilities, slots, worn_by, customizable }`
  (`customizable` false for a piece the game answers with a notice: flags 2/4/8 or no empty slot);
- on Aeons: `aeon` `{ id, model, can_learn, stats, commands, overdrives }` (`can_learn` false for Yojimbo and the
  Magus Sisters, whose Abilities the game refuses) and `roster` (the aeons' party slots in the list's
  order); `stats` has `hp`, `mp`, `strength`, `defense`, `magic`, `magic_defense`, `agility`, `luck`, `evasion` and
  `accuracy`, each `{ value, limit, grows, item, need, rise, owned, enough }` (`grows` is the game's own mark that the
  aeon can raise it; the price fields when the game priced it);
- on Customize: `piece` `{ id, kind, abilities, slots, worn_by }` (`kind` `"weapon"` or `"armor"`), the piece the
  ability list is for;
- while the game's yes/no is up: `dialog` `{ choices, yes }` (`yes` when its cursor is on Yes).

```lua
ffxu.on("update", function()
  local m = ffxu.menus.extra()
  if m and m.aeon and m.focus == "aeon_attributes" then
    local s = m.aeon.stats.strength
    ffxu.ui.panel("Strength", { string.format("%d, %s", s.value, s.enough and "can raise" or "short") })
  end
end)
```

## API version 9

`api = 9` in `mod.toml` (lane B248). Everything in API 1 to 8 stays.

`ffxu.state.lightning` is a read-only table with the Thunder Plains' lightning dodges, as the game's own event scripts
count them (the variables `ka/kami0000` and `ka/kami0300` add to for every bolt, the ones the Agency's record message
reports): `strikes` (every bolt so far), `dodged` (every bolt dodged), `best` (the longest run of dodged bolts) and
`streak` (the run in progress: back to 0 when a bolt hits). `known` is true where the game's variables were read (the
plains' rooms and the Agency's); elsewhere it is false and the rest 0. FFXU only reads them: a mod can show the
counters, never change the game's.

The event `lightning` (no arguments) fires on the update where any of those five changed, so a mod that shows them
needs no `update` handler: reading `ffxu.state` from one costs garbage on every update, even when nothing changed.

A window with `anchor = "under_minimap"` sits at FFXU's minimap's left edge, under its bottom edge, each frame,
whatever the minimap's size setting; with no minimap drawn it keeps the last place the minimap gave (lane B526) and
takes the top left corner until one was given, or after a room change (lane B547: a remembered place belongs to
the room it was learned in).

### The bundled mod: Lightning dodges

`StreamingAssets/mods/lightning-dodges` shows those counters in a small window under the minimap (and under the
place's name hanging below it), in the two open plains only (kami00, kami03). It draws on its first update, on
`room_enter` and on `lightning`, and runs nothing on the updates in between (0 B of GC a frame while shown). It is on until Settings › Mods turns it off.

## API version 10

`api = 10` in `mod.toml` (lane B270). Everything in API 1 to 9 stays.

- On each enemy in `ffxu.state.battlers` and `ffxu.state.enemies`: `ronso_rage`, the command id (`0x3068`..`0x3073`)
  the enemy teaches Kimahri through Lancet (`actor + 0xf88` -> `+6`), or `nil` when it teaches none (and `nil` on
  party members). API 1 to 9 mods do not see this field.
- `ffxu.state.kimahri`: a read-only table `{ joined, in_battle, rages }`:
  - `joined`: `true` once Kimahri is a party member (active or reserve: `MsGetSavePlyJoin(3) ~= 0`);
  - `in_battle`: `true` while Kimahri is active on the battlefield in the current battle;
  - `rages`: a read-only sequence of the Ronso Rage command ids Kimahri has learnt, read from the same `STATUS_ROM` +
    `MsGetSaveCommand(3, id)` source as Triangle › Overdrive.
- Events:
  - `rage_learnt(command_id)`: fires in battle on the update a new Ronso Rage appears in `ffxu.state.kimahri.rages`
    (after Lancet teaches it); never fires on save loads or outside battle.
  - `enemies_changed()`: fires in battle when the enemy roster's indices, death flags, `ronso_rage` values or
    `kimahri.joined` change (initial spawn, enemy death, departure or reinforcement), so a battle overlay mod needs
    no `update` handler.
- Window option `bare = true` (default `false`): draws the window without the panel box, border or padding, for small
  floating icons over a battler. A bare window shows only (it takes no buttons, lists or `on_key`: that is an
  error) and keeps the panel's limit of 92% of the screen's width. A window that follows a battler is moved by a
  transform each frame, not laid out again.

```lua
ffxu.on("rage_learnt", function(cmd)
  ffxu.ui.toast(string.format("Learnt Ronso Rage 0x%04x!", cmd))
end)
```

### The bundled mod: Ronso Rage hint

`StreamingAssets/mods/ronso-hint` (`api = 20`) registers the small original Ronso medallion icon in the shared over-head
badge row (`ffxu.badges.set`, `priority = 200`, `bare = true`) over each living enemy in battle that can teach Kimahri a
Ronso Rage he has not learnt yet, whenever Kimahri has joined the party. It hides icons immediately when a Rage is learnt
(`rage_learnt`), when an enemy dies or leaves (`enemies_changed`) and when the battle ends (`battle_end`), doing no
per-update work and 0 B of GC a frame while shown. It is on by default; Settings › Mods turns it off.

## API version 11

`api = 11` in `mod.toml` (lane B272). Everything in API 1 to 10 stays; API 1 to 10 mods see none of this.

Each entry of `ffxu.state.battlers` and `ffxu.state.enemies` adds:

- `statuses`: read-only array of canonical lowercase IDs for every active lasting status on the battler, read directly
  from the game's battle actor status fields (`protect`, `shell`, `reflect`, `haste`, `regen`, `auto_life`,
  `nul_blaze`, `nul_tide`, `nul_shock`, `nul_frost`, `shield`, `boost`, `defend`, `guard`, `sentinel`,
  `distill_power`, `distill_mana`, `distill_speed`, `distill_ability`, `power_break`, `magic_break`, `armor_break`,
  `mental_break`, `ko`, `petrify`, `poison`, `zombie`, `sleep`, `silence`, `darkness`, `slow`, `confuse`, `berserk`,
  `provoke`, `threaten`, `curse`, `doom`). Rebuilt only when the battler's status mask changes.
- `limit_bar`: true when FFX's enemy Overdrive gauge flag (`MsGetChrLimitBarFlag`) is on for this foe; false for
  ordinary enemies and party members.
- `limit`, `limit_max`: current and maximum Overdrive gauge. Always exposed for party members; for enemies, exposed
  only while `limit_bar` is true (else `nil`).

```lua
ffxu.on("update", function()
  if not ffxu.state.battle then return end
  for _, b in ipairs(ffxu.state.battlers) do
    if #b.statuses > 0 then
      ffxu.log(b.name .. ": " .. table.concat(b.statuses, ", "))
    end
  end
end)
```

## API version 12

`api = 12` in `mod.toml` (lane B290). Everything in API 1 to 11 stays; API 1 to 11 mods see none of this.

### `ffxu.menu`: actions in Esc › Mods

A mod adds actions that the player runs from the Esc menu's **Mods** row, or from Settings › Mods › Mod actions; both
open the same page. The page lists the mods that have actions, by name, with their counts; a mod opens its list, and
Enter (a click, the pad's A) runs one. With more than 12 actions in all, a filter box shows (Tab or the pad's Y puts the
keys in it): it lists every action whose mod name, label, description or id holds every word typed. Each list scrolls.
A mod without actions is not listed, and the Mods row is greyed while no mod has one.

Every Esc › Mods page (the mods list, a mod's actions, the filter's results, Logs) ends in a **‹ Back · Resume** bar
(lane B435). The pointer clicks it; Down past the last row (on Logs, Up off its bar) moves onto it and Left/Right
choose; Confirm, the pad's A and clicks press it. Esc, the pad's B and the mouse's back button stay Back everywhere on
the page. Back returns to the PC menu's Home from the mods list and to the mods list from further in; Resume closes
the menu from any of these pages.

| Call | What it does |
| --- | --- |
| `ffxu.menu.action(id, label, fn[, description])` | Adds an action, or replaces the one with the same `id` (1 to 64 characters). `label` (64 at most) is its row; `description` (160 at most) shows under the list while it is selected. `fn()` runs on the main thread when the player confirms it, under the event budget; a mod that fails in it stops, and the page shows why. 40 actions a mod. |
| `ffxu.menu.remove(id)` | Removes it; true when it was there. |

A mod's actions go when it stops or reloads (its script adds them again).

### `ffxu.cheats`: vetted game changes

Cheats change the game through FFXU's own native code, never by a mod writing memory. A mod may use them only if its
`mod.toml` says `cheats = true` **and** the player has turned on Settings › Mods › **Allow cheat mods** (off by default;
`--allow-cheat-mods` turns it on for one run). Otherwise a call returns `false, reason` at once. A section a mod marks
`cheats = true` (`ffxu.menu.section`, [API 26](#api-version-26)) holds cheats only: while **Allow cheat mods** is off,
Esc › Mods keeps it collapsed and greyed, badge `Cheats off`, offers none of its rows to the filter, and refuses to
expand it with the reason on the page's note. The mark is per section, not per mod: a mod that mixes cheats with rows
that only read marks its cheat sections alone, and its other rows stay usable. The bundled `airship-helper`,
`primer-helper` and `blitz-scorers-editor` are below API 26 and mark nothing, so none of their rows is locked: as
before, their cheats refuse when used. Every use (granted or
refused) writes one log line and shows one toast. When a call is refused, here or by the game thread, the log line
says what was asked and the whole reason, and the toast is the mod's name and the reason said short (`Primer Helper:
cheats are off` while cheat mods are off, `Grant AP & Spheres: a menu is open` while a game menu is up), so the
reason shows whole on the toast's one line; a name too wide beside its reason is cut with an ellipsis. A cheat asked
for from the Esc menu's Mods page also puts the whole reason in the note under the page's list, which wraps. Every
reason FFXU and the game can give has its short form; the test `ModdingCheatToastTests` asks about a new one.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.allowed()` | `true`, or `false, reason` (the same gate as below). While a battle is shared with other players ([API 61](#api-version-61)) no cheat runs, and this says so. |
| `ffxu.cheats.grant_ap(who, amount[, done])` | Grants AP to `who` (a member index 0 Tidus .. 6 Rikku, or `"all"`: every member who has joined). `amount` is 1 to 99,999,999, or `"next"`: what each member's next sphere level needs. Returns `true` (queued) or `false, reason`. 8 grants a mod may have waiting. |
| `ffxu.cheats.members()` | The seven members as the save holds them: `{index, name, joined, s_lv, ap, total_ap}`. A read: needs no permission. |

`grant_ap` runs on the game thread at the next frame boundary, even while the Esc menu holds the game. It pays AP the
way the battle results do (the results' count-up through the game's `MsSaveAddAP`): each step pays at most what the
member's next level still needs, so every level's own price counts, and nothing past S.Lv 99 is kept. It refuses, with
the reason, when no save is loaded, in battle (the results pay AP there), with a game menu (name entry included), the
sphere grid or the save screen open, while a save is written, or during a room change; FFXU refuses a new grant while
32 already wait for the game. `done(result)` is called once the game answers: `{ok, error?, members = {{index, added, dropped,
level_before, level_after, ap_before, ap_after} or {index, error}, ...}}`.

```lua
-- mod.toml: api = 12, cheats = true
ffxu.menu.action("yuna-1000", "Yuna: 1,000 AP", function()
  local ok, why = ffxu.cheats.grant_ap(1, 1000, function(r)
    if r.ok then ffxu.log("Yuna is S.Lv " .. r.members[1].level_after) end
  end)
  if not ok then ffxu.log("not now: " .. why) end
end, "Gives Yuna 1,000 AP, paid as battle AP")
```

### The bundled mod: Grant AP & Spheres

`StreamingAssets/mods/grant-ap` (`api = 35`, `cheats = true`, off by default) organizes its Esc › Mods actions into
collapsible sections with inline button rows: **Party AP** (`+100 AP`, `+1,000 AP`, `+1 S.Lv` for the party); **Party
Members** (collapsed by default, with one inline button row per character); and five sphere sections, each sphere with a
`×1` and a `×99` button: **Basic Spheres** (with **All 4 ×99** too), **Magic & Skill Spheres**, **Key & Level
Spheres**, **Stat Spheres** and **Travel Spheres** (lane B415). The 30 spheres are the kernel item table's
`0x2046..0x2063`, granted by numeric ID. A row holds up to four spheres, fewer when their names are long: rows split
by the width of their label, so no language reads a cut one. Every section is marked `cheats = true`, so every
row is locked while Allow cheat mods is off. The mod carries IDs, never names: each button's label is the game's own
name of the sphere in the player's language (`ffxu.data.item_name`, [API 29](#api-version-29); in English without its
" Sphere" suffix, so `Power ×99`), and each grant's toast and log line name the sphere the same way. The names come
with a game: before one is loaded the buttons read `item 0x2046 ×1`, and the mod asks again when a map loads or a menu
opens. It refuses in battle before asking; FFXU refuses the rest. Turn it on in Settings › Mods, and turn on Allow cheat
mods too.

Above the sections, a checkbox row **Show party status window** ([API 35](#api-version-35); not a cheat, so it works
with cheat mods off too) opens the **Party Status** window: a table of each party member's S.Lv to spend, every S.Lv
ever gained and the AP toward the next one with its bar. The numbers are the game's own party data, read again as AP
is granted or won, so the window keeps up with a grant and with a battle. It stays over the Esc menu, its `[×]` closes
it, and it reopens where it was dragged. Each grant's result is written whole in the page's Output box (API 35).

## API version 13

`api = 13` in `mod.toml` (lane B291, capture-helper). Everything in API 1 to 12 stays (API 12 is lane B290's). API 1 to
12 mods see none of this. Lane B289 (the arena's own screens) reads the same state.

- `ffxu.state.arena`: the monster arena as the game counts it, read-only.
  - `known`: `true` once the game's arena list was read (the arrays are empty before).
  - `captures[1..139]`: how many of each arena fiend the arena holds (0 to 10), by the arena list's row (`row + 1`).
  - `areas[1..139]`: the row's Area Conquest area (2 to 14 for the 104 fiends caught in the world; 100 to 102 for the
    arena's own creations).
  - `species[1..139]`: the row's Species Conquest group (1001 and up; 1000 for none).
  - `max`: 10, the most captures the arena keeps of one fiend.
  - `monsters[1..139]` (API 41): the row's own monster, its number in the kernel's list (`m123`); empty before the list
    was read, 0 for a row without a monster.
- `ffxu.state.capture`: the first three party members (the battle party in battle, the front line outside it).
  - `ready`: `true` while one of them has a weapon with Capture equipped.
  - `members[1..3]`: each one's character index, or `false` for an empty slot.
  - `weapons[1..3]`: whether that member's weapon has Capture.
- `done, total = ffxu.area_progress(area)`: the game's Area Conquest count for one area: the area's fiends captured
  at least once, and how many the area has. This is the arena keeper's own test (one capture of each). For progress
  toward a region that is fully captured use `ffxu.area_completion` ([API version 52](#api-version-52)).
- On each enemy in `ffxu.state.battlers` and `ffxu.state.enemies`: `arena_id`, the enemy's arena list row (0-based),
  and `captures`, that fiend's count; both `nil` for enemies the arena doesn't list and for party members.
- Event `captures_changed()`: a capture count, the first three or their Capture weapons changed. `enemies_changed`
  (API 10) also fires when an enemy's `captures` changes in battle.

The reads cost nothing while no running mod asks for API 13.

```lua
-- count the areas whose fiends are all in the arena
ffxu.on("captures_changed", function()
  local full = 0
  for area = 2, 14 do
    local done, total = ffxu.area_progress(area)
    if total > 0 and done == total then full = full + 1 end
  end
  ffxu.ui.toast(full .. " of 13 areas conquered")
end)
```

### The bundled mod: Capture helper

`StreamingAssets/mods/capture-helper` registers a compact `C x/10` badge (`ffxu.badges.set`, `priority = 100`, gold at
`0/10` and teal at `1..9/10`) in the shared over-head badge row above each living arena fiend with fewer than 10
captures, while one of the first three party members has a Capture weapon. Fiends at 10 and enemies the arena doesn't
list show nothing. Since [API version 32](#api-version-32) (`api = 32`) it also floats **CAPTURED 7/10** over a fiend that
dies captured: the word, then the fiend kind's count after the capture over the arena's maximum (`ffxu.float_word`: a
soft ring closing in, or a net drawing shut, by its setting *Captured effect*). Two of a kind taken in one hit say
6/10 and then 7/10. It redraws on `battle_start`, `enemies_changed`, `captures_changed` and `battle_end`, and does no
per-update work. The battle's last capture gets its word even when the death and the battle's end reach the mod in
one read: it is said in `battle_end` and plays on over the results (lane B478). It is off by default; Settings ›
Mods turns it on. Its field *Region window* (API 41, version 1.4.0) moved into FFXU's arena-helper, whose Arena
window ([the bundled mod: Arena helper](#the-bundled-mod-arena-helper)) covers it: a player who had *Region window* on gets arena-helper's
*Arena window* turned on once at the next start (the host migrates the setting; see the Arena helper below), and
capture-helper keeps only the battle effects (version 1.5.0).

All mod windows (`ModWindows`) and retained HUD groups (`ModHudView`) share `HudAvoidance`: each standing HUD piece
(command menu, tabs, help box, party HP, CTB bar, battle camera bar, boss bar, minimap, FPS HUD, booster badges, and
anchored mod windows) declares a directional keep-out rectangle, and nearby movable pieces receive a smooth push that is
0 beyond a margin and ramps continuously as they approach, temporally eased over time so pieces never snap or jitter.

## API version 14

`api = 14` in `mod.toml` (lane B320, boss-bars). Everything in API 1 to 13 stays. API 1 to 13 mods see none of this.
API 14 adds retained, host-animated vector HUD graphics (`ffxu.draw`), battler display ownership (`ffxu.ui.claim`),
declarative Settings › Mods rows (`ffxu.ui.settings`), and read-only battle metadata for rich battle HUD mods.

### Retained HUD graphics (`ffxu.draw`)

Lua declares or patches named elements only when state changes (no `frame` handler needed). The C# host runs all
real-time animations (unscaled real time, consistent across ×1–×4 game speed), batches vector geometry into a single
GPU mesh per frame, applies an optional 1/4-resolution URP frosted-glass backdrop pass (Remastered only; automatically
disabled in Classic and when idle), and pools SDF labels with named bundled fonts (`"cinzel"`, `"barlow"`,
`"barlow-semibold"`, `"rubik"`, `"lato"`, `"lato-semibold"`, `"lato-bold"`).

A text with `watermark = true` draws from a second, wide-padding asset of its font on a blurred label of its own. The
HUD pays for that before the text first shows (lane B494): from the frame a mod declares the text it adds a few of the
characters the text can draw to that asset per frame (as declared, then upper- and lower-case, then the digits of a
count), and once they are in, it draws the label once, unseen, in its place and at its size, on a quiet frame (a
battle's first frames are long for the game's own reasons). A mod needs to do nothing for this but declare the
watermark before it shows, as the bundled `boss-bars` does from the battle's first frame.

| Name | What it does |
| --- | --- |
| `ffxu.draw.group(id, spec)` | creates or updates a HUD group (screen-anchored via `anchor`, parented via `parent`, or head-anchored via `follow = battler_index`) with host-driven fade/hold (`fade`, `hold`, `ending`, `keep_for_floats`), smooth width/height slide (`slide`, `auto_width`, `min_width`, `max_width`), radial scrim (`scrim`), punch shake (`shake`), crowd/HUD avoidance (`avoid_hud`, `overlap`, `gap`, `is_boss_band`), and optional battler ownership (`owns`) |
| `ffxu.draw.bar(id, spec)` | creates or updates a vector gauge inside `group`: `"tapered"` (pointed hexagon blade), `"rounded"`, or `"slanted"` shape; 3-stop vertical or horizontal gradient fill (`fill`, `fill_left`/`fill_right`, `full_color`, `full_glow`); frosted glass (`"glass"`, `"tinted_glass"`) or solid track (`track`); lagging ember chip with rising sparks (`chip`, `chip_sparks`); smooth heal/drain (`smooth_rise`, `smooth_fall`); quarter notches and phase gems (`notches`, `stage`, `stages`, `gems`, `final_form`); form refill & 0-HP shatter triggers (`refill`, `shatter`, `snap`); and `hide_fill = true` to draw frame/track/gems without fill |
| `ffxu.draw.plate(id, spec)` | creates or updates a compact enemy/helper/co-boss plate (`style = "ink" \| "tile" \| "numbers" \| "bare" \| "co_boss"`) with smooth compact expansion, bottom lip fill, optional gem and Overdrive line, and `hide_fill` |
| `ffxu.draw.text(id, spec)` | creates or updates styled SDF text (`font`, `size`, `letter_spacing` in design px, `plate_margin`, `min_scale`, `uppercase`, `align`, `suffix`, `watermark`) with optional Herald ornamental rules (`flourish`, `flourish_curls`), form-refill count-up (`use_count`, `count_bar`), and glyph-burn/strike phase transitions (`phase`, `old_text`) |
| `ffxu.draw.float(group_id, spec)` | triggers a real-time floating cue (`value`, `kind = "hit" \| "heal" \| "kill" \| "overkill"`, `overkill_style = 0..3`, `channel`, `scale`, optional `x` and `y` to hang the cue at a point of its group instead of over an element's text (`x` counts from the group's left edge, or from its right edge when `x < 0`; `y` counts down from the group's top edge; lane B580), optional `promote = true` to upgrade a recent `kill` to `overkill`); hits within 150 ms merge cleanly and live kill/overkill floats outlive removed bars or groups (until the battle ends or another begins, or another monster takes the slot a float's group followed; lane B472) |
| `ffxu.draw.update(id, patch)` | patches an existing group, bar, plate, or text without resending unchanged fields |
| `ffxu.draw.remove(id)` | removes one element (removing a group removes its children and releases its claim) |
| `ffxu.draw.clear()` | removes all `ffxu.draw` elements owned by this mod (also called automatically on reload, stop, or disable) |

### Battler display ownership & priority (`ffxu.ui.claim`)

| Name | What it does |
| --- | --- |
| `ffxu.ui.claim(battler, kind, priority)` | claims display of `battler` for `kind` (`"hp"`, `"od"`, or `"all"`) at `priority` (1..100, default 10) |
| `ffxu.ui.unclaim(battler)` | releases this mod's explicit claim on `battler` |
| `ffxu.ui.claimed(battler, kind)` | returns `owner_mod_id, priority` of the highest active claim, or `nil` |

When an API 14 mod claims a battler's `"hp"` or `"od"` display at higher priority than an API 2 bar-only `follow`
window (such as `encounters`'s floating HP/OD bar), FFXU hides the lower-priority bar window without affecting other
overlays (`ronso-hint`, `capture-helper`, or `encounters`'s field counter). Claiming `"od"` also suppresses FFXU's
fallback enemy Overdrive gauge. Turning the claiming mod off or ending its claim restores the fallback automatically.

### Declarative Settings › Mods rows (`ffxu.ui.settings`)

An API 14 mod can declare typed settings (`kind = "bool" | "choice" | "int"`, with `key`, `label`, `description`,
`choices` (16, or 32 from [API 72](#api-version-72) on), `labels`, `min`, `max`, `step`, `default`, `on_change`). FFXU renders them inside the mod's collapsible card
in **Settings › Mods**: `choice` and `bool` settings draw as button groups (`PcMenuChoiceRow`, with `bool` defaulting to
`[ Off ] [ On ]` or the mod's 2-element `labels`), while `int` settings stay steppers. Changing a value updates
`ffxu.settings[key]` immediately, calls `on_change(key, value)` when the mod is running, and persists user changes
to `<data>/mod-settings/<id>.toml` (even while the mod is toggled off, with a warning banner noting the settings apply
when the mod is turned back on).

### New read-only battle state fields (API 14)

- `ffxu.state.battle_scene`: packed battle scene id (`field << 16 | formation`) for encounter-specific titles.
- `ffxu.state.acting_actor`, `ffxu.state.acting_command`: currently executing battler index and command id (or `nil`).
- `ffxu.state.battle_menu`, `ffxu.state.battle_help`: whether the battle command menu or top help bar is open. The menu counts
  only while the player chooses: not in an opponent's turn of a duel.
- On each enemy in `ffxu.state.battlers` and `ffxu.state.enemies`: `monster_id` (`0x1000 + mNNN`), `raw_hp`,
  `raw_max_hp`, `overkill` (native overkill flag or spent threshold counter), `targeted`, and `depth` (camera depth for
  front-to-back plate sorting).

```lua
ffxu.draw.group("demo", { anchor = "top", show = "battle", y = 148, auto_width = true, height = 104, visible = true })
ffxu.draw.bar("demo_hp", { group = "demo", shape = "tapered", y = 77, height = 16, hp = 12000, max_hp = 24000, value = 0.5, chip = true })
```

### The bundled mod: Boss bars

`StreamingAssets/mods/boss-bars` (enabled by default, API 14) draws Herald-style boss HP bars with per-boss themes,
epithets, form gems, phase transitions, final-form crimson bars, Overdrive gauges, multi-boss layouts (Lead + row and
Peers with R7 threat switching), helper plates, anchored fiend plates with crowd compact mode and HUD avoidance, and
floating damage/kill/overkill cues. Its Settings › Mods rows include **HP visibility** (`Show all HP` or
`Only with Sensor/Scan`, which keeps the name, frame, and phase marks while hiding fill and numbers on unscanned foes).

A multi-part boss's parts (helper chips, such as Yu Pagoda's) float only their kill, and since B580 that number is
the HP the part had, hung under its own chip (float `x`, `y`). The blow's amount can be the boss's own number (one
all-enemies blow) or a record the game's list carried over from the battle before, and it showed as a boss-sized
number inside a 5,000 HP chip (owner reports 1650 and 1655). Bosses, co-bosses and fiends keep B338's rule: the
larger of the blow and the HP the bar had. The bar's diamonds (form gems, the faceted fill, outlines, the lozenge
seat and the co-boss gem) are anti-aliased in `ModHudView` with a half-device-pixel coverage ring on each side,
sized from the HUD panel's pixels per point (`ModHudView.DevicePixelsPerPointOverride` pins it for tests), so they
stay smooth at every UI scale; crack lines, bar tips and flourishes are still hard-edged.

## API version 15

`api = 15` in `mod.toml` (lane B328, lua-overkill). Everything in API 1 to 14 stays. API 1 to 14 mods see none of
this. API 15 gives mods every enemy's overkill threshold and live overkill counter (both always-available and
Sensor-gated), reports whether Sensor or `NO_OVERKILL` is active, adds per-enemy `scanned`, and completes the `raw_*`
set so every gated battler number has an always-available twin.

### Battle-wide Sensor and overkill flags

- `ffxu.state.sensor`: `true` in battle when a party member or aeon has active Sensor (or always-on Sensor is enabled;
  `SensorState.PartySensor`), `false` otherwise.
- `ffxu.state.no_overkill`: `true` in battle when the battle's `NO_OVERKILL` flag is set (no kill can count as an
  overkill), `false` otherwise.

### Per-battler visibility and overkill fields

- `scanned`: `true` when Scan has been cast on this battler (`+0x616` bit 0 or the Scan window); `revealed` remains
  `true` when either Sensor (on a non-hidden fiend) or Scan has shown the enemy (and always `true` for party members).
- `overkill` (API 14, unchanged): boolean — `true` when the enemy was killed with an overkill (`+0xf5f`) or the
  current action has spent its threshold.
- `raw_overkill_threshold`: always-available number (ignores Sensor) — the enemy's overkill threshold (`+0x5a4`, the
  HP damage the killing action must deal in all); `0` when `ffxu.state.no_overkill` is true, when the threshold is not
  positive, or for party members.
- `raw_overkill_left`: always-available number (ignores Sensor) — the live overkill counter (`+0xf60`, clamped to
  `>= 0`), i.e. how much HP damage the current action still needs to trigger overkill (`0` once reached, under
  `NO_OVERKILL`, or for party members). Note that FFX resets `+0xf60` back to `+0x5a4` at the start of each action that
  hits the enemy; between actions it holds the previous action's leftover.
- `overkill_threshold`, `overkill_left`: Sensor-gated twins of the above — `nil` for an enemy while `revealed` is
  `false` (matching `hp`, `max_hp`, `mp`, `max_mp`), and equal to the raw numbers once revealed (or for party members).

### Gated vs. always-available (`raw_*`) battler numbers

Every gated battler number now follows one naming rule: `<name>` respects FFX's visibility gate (`revealed` for
Sensor/Scan, or `limit_bar` for enemy Overdrive gauges) and reads `nil` when hidden; `raw_<name>` is always a number
and ignores Sensor / `limit_bar`.

| Value | Gated (`nil` when hidden) | Always available (ignores gate) | Gate | Since (gated / raw) |
| --- | --- | --- | --- | --- |
| Current HP | `hp` | `raw_hp` | `revealed` (Sensor or Scan) | API 1 / API 14 |
| Max HP | `max_hp` | `raw_max_hp` | `revealed` (Sensor or Scan) | API 1 / API 14 |
| Current MP | `mp` | `raw_mp` | `revealed` (Sensor or Scan) | API 1 / API 15 |
| Max MP | `max_mp` | `raw_max_mp` | `revealed` (Sensor or Scan) | API 1 / API 15 |
| Overkill threshold | `overkill_threshold` | `raw_overkill_threshold` | `revealed` (Sensor or Scan) | API 15 / API 15 |
| Overkill damage left | `overkill_left` | `raw_overkill_left` | `revealed` (Sensor or Scan) | API 15 / API 15 |
| Overdrive gauge | `limit` | `raw_limit` | `limit_bar` (party always shown) | API 11 / API 15 |
| Overdrive max | `limit_max` | `raw_limit_max` | `limit_bar` (party always shown) | API 11 / API 15 |

Notes on other battler info:

- `statuses` (API 11) is already always available (ungated); mods that want Sensor-gated statuses can check `b.revealed`.
- Live per-battler elemental affinities are not yet exposed on `ffxu.state.battlers` (static base affinities are
  available via API 3's `ffxu.data.monster(b.monster_id - 0x1000).elements`).

```lua
-- Show overkill thresholds: respect Sensor when enabled, or always read raw_overkill_threshold
ffxu.on("update", function()
  if not ffxu.state.battle or ffxu.state.no_overkill then return end
  for _, e in ipairs(ffxu.state.enemies) do
    local shown = e.overkill_threshold       -- nil unless Sensor or Scan revealed this foe
    local always = e.raw_overkill_threshold  -- always a number (ignores Sensor)
    if always > 0 then
      ffxu.log(string.format("%s: sensor=%s revealed=%s scanned=%s shown=%s raw=%d left=%d",
        e.name, tostring(ffxu.state.sensor), tostring(e.revealed), tostring(e.scanned),
        tostring(shown), always, e.raw_overkill_left))
    end
  end
end)
```

## API version 16

`api = 16` in `mod.toml`. Everything in API 1 to 15 stays; API 1 to 15 mods see none of the API 16 additions.

### Organized Esc › Mods menus: collapsible sections and inline button rows

API 16 extends `ffxu.menu` so a mod with many related actions can group them into collapsible sections and compact
inline button rows instead of a long flat list. Left/Right selects buttons on a focused button row (or folds/unfolds a
focused section header), Enter runs the focused button or toggles the section, and clicking any button runs it directly.
The Mods-page filter searches across section names, row labels, button labels and descriptions (including collapsed
sections) and flattens matching buttons into directly runnable filter rows.

| Call | What it does |
| --- | --- |
| `ffxu.menu.section(id, label[, opts])` | Adds or updates a collapsible section (up to 16 per mod). `opts` is an optional description string or `{ collapsed = bool, description = string }`, and from [API 26](#api-version-26) also `cheats = bool`: `cheats = true` marks a section of cheats, which Esc › Mods keeps collapsed and greyed while Allow cheat mods is off. Collapsed state set by the player persists while the session runs. |
| `ffxu.menu.row(id, label, buttons[, opts])` | Adds or updates an inline button row (counts toward the 40-entry cap per mod; 1 to 8 buttons per row). Each button is `{ [id = string], label = string (32 chars max), fn = function, [description = string] }`. `opts` is an optional description string or `{ description = string, section = section_id }`. The row's own label is cut at 64 characters, so a mod that joins long names into one splits its rows by width (the bundled grant-ap does, by the game's names). |
| `ffxu.menu.action(id, label, fn[, desc_or_opts])` | In API 16, the fourth argument may also be a table `{ description = string, section = section_id }` to place a single-action row inside a collapsible section. |
| `ffxu.menu.remove(id)` | Removes an action, button row, or section by `id`; returns `true` when found. |

### `ffxu.cheats.grant_item`: inventory item grants

Requires `cheats = true` in `mod.toml` and Settings › Mods › **Allow cheat mods** (the same gate, waiting cap, and
one-log / one-toast audit rule as `ffxu.cheats.grant_ap`). Runs on the game thread at the next frame boundary through
the game's `MsSaveItemUse`, clamping each slot to 99 and using the first free slot when absent. Refused with the same
safety gate as `grant_ap` (no save, battle, open game menu, sphere grid, save screen / active save, room change).

| Call | What it does |
| --- | --- |
| `ffxu.cheats.grant_item(item, amount[, done])` | Grants `amount` (1 to 99) of `item` (numeric ID `0x2000..0x206f`: `0x2000` plus the kernel item table index, so every sphere item the kernel names is reachable; or sphere slug `"power_sphere"`, `"mana_sphere"`, `"speed_sphere"`, `"ability_sphere"`, `"fortune_sphere"`). Returns `true` (queued) or `false, reason`. |
| `ffxu.cheats.grant_item(items, amount[, done])` | Batch grant (1 to 16 items, applied in one frame-boundary job; partial success keeps earlier items if inventory fills) with a shared `amount` (1 to 99), or omit `amount` and pass `{ { item, amount }, ... }` pairs. Produces one log line and one toast. |

`done(result)` is called once the game answers: `{ ok, error?, items = { { item, name, asked, added, dropped, count_before, count_after } or { item, name, error }, ... } }`.

```lua
-- mod.toml: api = 16, cheats = true
-- a button's label can be the game's own name of the item (ffxu.data.item_name is API 29's; see there)
local function button(id, item)     -- item: 0x2000 + the kernel item table index
  local name = ffxu.data.item_name(item) or string.format("item 0x%04x", item)
  return { id = id, label = (name:gsub("%s*Sphere$", "")) .. " ×99",
           fn = function() ffxu.cheats.grant_item(item, 99) end }
end
ffxu.menu.section("spheres", "Spheres (+99)", { collapsed = false })
ffxu.menu.row("basic-spheres", "Add 99", {
  button("power", 0x2046), button("mana", 0x2047), button("speed", 0x2048), button("ability", 0x2049),
  { id = "all",   label = "All 4 ×99", fn = function()
  { id = "all",   label = "All 4 ×99", fn = function()
      ffxu.cheats.grant_item({ "power_sphere", "mana_sphere", "speed_sphere", "ability_sphere" }, 99)
    end },
}, { section = "spheres" })
```

## API version 17

`api = 17` in `mod.toml` (lane B355, airship-unlocks). Everything in API 1 to 16 stays; API 1 to 16 mods see none of
the API 17 additions.

### Read-only airship destination state (`ffxu.airship`)

No cheat gate is required to inspect the save's discoverable airship destinations. Destination names and passwords are
read from the game's localized text archives (`scene:hiku2100` and `macro:macrodic`) at run time.

| Name | What it does |
| --- | --- |
| `ffxu.airship.destinations()` | Read-only array of the 9 discoverable destinations (6 Search + 3 Password), or `nil, reason` when no game is loaded. Each entry is `{ id, bit, name, method, x?, y?, password_num?, password?, found }`: `bit` is its `SaveData + 0xc81` (`hiku2100` `v3`) flag bit (`0, 2, 7, 8, 9, 10` for Search; `5, 4, 6` for Password), `method` is `"search"` (with `x`, `y` coordinates) or `"password"` (with `password_num` `1..3` and localized `password`), and `found` is live from the save. The read-only table is cached per mod until the save's mask or localized text changes. |
| `ffxu.state.password_entry` | `true` while FFXU's airship password screen (`NameEntryView` with `target < 0`) is open, `false` otherwise. |
| Event `airship_changed` | Fires when the save's discoverable destination bitmask, `ffxu.state.password_entry`, or cheat-mod allowance changes — so helper mods stay event-driven with zero per-frame work in `update`. |

### Showing a mod window beside the airship password screen

`ffxu.ui.window` accepts `"password"` in `show` (e.g. `show = { "field", "password" }`). Windows with `"password"` stay
visible (and clickable) beside FFXU's airship password dialog (`target < 0`), while still hiding during character/aeon
renaming, Esc/PC menus, movies, maps, developer panels, and save screens.

### `ffxu.cheats.unlock_airship`: unlock discoverable airship destinations

Requires `cheats = true` in `mod.toml` and Settings › Mods › **Allow cheat mods** (the same gate, waiting cap, and
one-log / one-toast audit rule as `grant_ap` and `grant_item`). Applied on the game thread at the next frame boundary,
setting the game's exact `SaveData + 0xc81` (`hiku2100` `v3`) destination bit — and for the 3 password destinations,
the matching `SaveData + 0x451..0x452` (`hiku2100` `v5`) deciphered bit — leaving story/superboss bits (Sin,
Highbridge, Penance) and visited flags untouched. Refused in battle, non-password game menus, the sphere grid, during
a room change, while saving/loading, or with no game loaded.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.unlock_airship(which[, done])` | `which` is `"all"`, one destination id (`"search_1"`..`"search_6"`, `"password_1"`..`"password_3"`) or bit (`0, 2, 4, 5, 6, 7, 8, 9, 10`), or an array table of ids/bits. Returns `true` (queued) or `false, reason`. |

`done(result)` receives `{ ok, error?, mask_asked, mask_before, mask_after, added, already, added_count, already_count, unlocked = { { id, bit, name, added }, ... } }`.

### The bundled mod: Airship Helper

`StreamingAssets/mods/airship-helper` (`api = 24` since lane B395, `enabled = true`, `cheats = true`) shows a helper window on the
airship NavMap (`hiku21`, map 382), on the airship password screen, and when toggled from Esc › Mods. It is on from
the start, so a player sees it without visiting Settings › Mods; a player who switched it off there keeps it off.
It lists all 9 discoverable destinations with live found state, Search coordinates, and password hints, plus
cheat-gated buttons to unlock one destination or all of them.

Passwords start hidden (`show_passwords = false`): rows say `Pw #1` and the hint says "click Show passwords". The
window's **Show passwords** button, Esc › Mods › "Show / Hide airship passwords" and the Settings › Mods › "Show
passwords" switch (which remembers it) reveal them. Search coordinates and destination names show either way.

## API version 18

`api = 18` in `mod.toml` (lane B365, primer-scan). Everything in API 1 to 17 stays; older mods see none of the API 18
additions.

### Read-only Al Bhed primer state (`ffxu.primers`)

The game's compilation sphere lists saves 1 to 199 only. API 18 reads the primer word (`g_SaveData + 0x3d10`, save
file `+0x3d50`: bit n is the nth letter's primer) of **every** save FFXU can see, on a worker thread, one read a
save: both books' slots whatever their number, the autosaves and the quick saves. A file whose check word fails
is skipped, as the game would refuse it. Nothing is written.

| Name | What it does |
| --- | --- |
| `ffxu.primers.known()` | The 26 known-letter bits of the loaded game (`0..0x03ffffff`), or `nil, "no game is loaded"`. |
| `ffxu.primers.list()` | Read-only array of 26 entries `{ n, numeral, known }` (`"I"`..`"XXVI"`), cached per mod until the known letters change, or `nil, reason`. |
| `ffxu.primers.count` | 26. |
| `ffxu.primers.scan([done])` | Starts a scan of every save; `true`, or `nil, reason` (`"a scan is already running"`). The result comes through the `primers_scanned` event and `done(result)`. |
| `ffxu.primers.last()` | The last finished scan as a read-only table, or `nil`: `{ count, union, union_count, missing, scanned, milliseconds, bytes_read, error?, saves = { { name, book, slot, mask, count }, ... }, best = { i, ... }, holders = { { i, ... } x 26 } }`. `saves` is newest first (`name` is "Save 200", "Autosave", a label, or "Q-7"; `book` is `"Classic"`, `"Anywhere"` or `"Quick"`; `slot` 0 is the autosave, -1 a quick save); `best` and `holders[n]` hold 1-based indices into `saves`. |
| `ffxu.state.compilation_sphere` | `true` while the compilation sphere's own screens are up (its save list, the merge, the primer list). |
| Event `primers_scanned` | Fires when a scan finishes; read it with `ffxu.primers.last()`. |
| Event `primers_changed` | Fires when the known letters, the cheat-mod allowance or `compilation_sphere` changes, so a helper mod does no work between changes. |

### Showing a mod window on the compilation sphere's screen

`ffxu.ui.window` accepts `"sphere"` in `show` (e.g. `show = { "field", "sphere" }`). While the compilation sphere's
own screen is up only windows with `"sphere"` show, on a layer above the game's save panel and its dimmer and under
the Esc menu and toasts; every other window hides there as it does on a save screen.

### `ffxu.cheats.learn_primers`: learn Al Bhed primers

Requires `cheats = true` in `mod.toml` and Settings › Mods › **Allow cheat mods** (the same gate, waiting cap, and
one-log / one-toast audit rule as `grant_ap`). Each letter not known yet is picked up on the game thread at the next
frame boundary exactly as its primer is picked up (`TkMsImportantSet(0xa004 + bit)`: the primer's key item, then the
letter's bit; nothing else is written). Refused when cheat mods are off, with no game loaded, or in battle; on the game
thread also in the sphere grid, during a room change, or while a save is written or loaded. Game menus and the
compilation sphere's own screen are allowed.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.learn_primers(which[, done])` | `which` is `"scanned"` (what the last scan found in the saves), `"all"` (the 26 letters), a primer number (`1..26`) or an array table of numbers. Returns `true` (queued) or `false, reason` (the host logs the refusal and shows one toast, as for the other cheats); `"scanned"` is refused with `no saves were scanned yet`, `your saves hold no primers` or `your saves hold no primer you do not know yet`. |

`done(result)` receives `{ ok, error?, mask_asked, mask_before, mask_after, added, already, added_count, already_count, added_list, already_list }` (the lists hold primer numbers).

### The bundled mod: Primer Helper

`StreamingAssets/mods/primer-helper` (`api = 27` since B399, `enabled = true` since B396, `cheats = true`) shows on the compilation sphere's
own screen and when toggled from Esc › Mods: the primers known, the missing ones by number (Primer I..XXVI) or
**All 26 primers known.**, and after **Scan all my saves** the 8 saves holding the most missing primers ("Save 200 (5)",
ranked on the host with `ffxu.primers.holding`), then "... N more saves"; selecting a row lists that save's primers.
Thousands of saves stay within its budget (5,000 in the tests). Settings from before B396 get it on once: an old
"on" entry (it was off by default) is dropped as the default now, and an explicit "off" stays. Its cheat-gated buttons are **Learn all primers from my saves** and
**Learn all 26**. Its toasts lead with what happened or why not (`Primer Helper: cheats are off`,
`Primer Helper: no saves scanned yet`, `Primer Helper: not in battle`, `Primer Helper: learned 23 primers (III, IV, …)`), and a count in one is the number
the button shows: the primers not known yet, not all the saves hold.

Under the readout, the **guide** (lane B399, [API 27](#api-version-27)) says where each missing primer is: one line
`Known: N/26`, then one row a region that still holds a missing primer, in story order (`▸ Area (2 missing)`, drawn as a chevron then the words, with
`· missable` when a spot can be lost). A click on a row opens that region (one at a time): right under its row, each
missing primer with its spot, and `missable: gone once the story leaves <region>` (the region's name read from the
game) or the second place the game puts it while it is missing; the regions after it follow (a second list,
`guide-rest`). With all 26 known the guide is the one line. The names are read
once a language and an Esc › Mods row is sent again only when its label changed, so a redraw stays well inside the
event budget. The table is `guide.lua` (primer, region, the game's place index, notes); the place and region names come
from the game in the player's language (`ffxu.places.name`), so the mod carries no game text. The window lists the
first 8 regions; **Esc › Mods › Primer Guide** has a row for every region (pad and keyboard open them there) and
**Open / fold the window on the airship screen**.

On the airship's destination screen (the NavMap, map 382) the window shows by itself, guide only, 300 wide, left of the
Airship Helper's window, folded to its title (`Al Bhed Primers 19/26` after a right-pointing chevron). A click on the title (or the Esc › Mods row)
opens it; the mod keeps the player's fold for the session through `on_fold`. With all 26 primers known the NavMap
shows no window (the pinned window and the compilation sphere still do); a save below 26 brings it back as before.

## API version 19

`api = 19` in `mod.toml` (lane B371, map-fog). Everything in API 1 to 18 stays; older mods see none of the API 19
additions.

### Read-only map fog of war (`ffxu.map`)

On the four rooms whose guide keeps fog of war (`sins02` Sin - Sea of Sorrow, `sins04` Sin - City of Dying Dreams,
`omeg00` / `omeg01` Omega Ruins; `rcbgGuideSetWalkFog` `0x0091ce50`), `ffxu.map` exposes the current room's fog state
and revealed share (read-only, no cheat gate, cached per mod until the fog generation or setting changes):

| Name | What it does |
| --- | --- |
| `ffxu.map.fog()` | Read-only table `{ active, enabled, revealed_share, revealed_cells, total_cells, walkable_revealed, walkable_total }`, or `nil, reason` when no game is loaded. `active` is `true` when the room's guide keeps fog (`guide + 0x70 != 0`); `enabled` is FFXU's Settings › Interface › Minimap: fog of war toggle; `revealed_share` is in `0..1` (`walkable_revealed / walkable_total` when the walk mesh is loaded, else `revealed_cells / total_cells`; `1` on rooms without fog). |
| `ffxu.map.revealed_share()` | Shortcut returning just `revealed_share` (`0..1`), or `nil, reason` when no game is loaded. |

## API version 20

`api = 20` in `mod.toml` (lane B375, overhead-badges). Everything in API 1 to 19 stays; older mods see none of the API 20
additions.

### Shared over-head badge row (`ffxu.badges`)

Any mod can register compact over-head badges for a battler (`0..31`). The host lays out every badge for a battler —
built-in status counters and mod badges together — in one shared row above that battler's bar (higher `priority` first),
reserving vertical space above `boss-bars` fiend plates and avoiding screen edges, battle HUD, and other battlers' bars
and badge rows at every UI scale and aspect ratio. Over-head anchors use a smoothed head anchor so idle head-bone bobbing
does not shake bars or badges.

| Call | What it does |
| --- | --- |
| `ffxu.badges.set(battler, id, spec)` | Registers or updates badge `id` (`1..48` letters/digits/`_`/`-`) on battler `battler` (`0..31`). `spec` is a table with at least `text` (up to 24 chars) or `icon` (mod-relative PNG path), plus optional `priority` (`-1000..1000`, default `0`, higher is leftmost), `color` (named, `#rgb`/`#rrggbb`/`#rrggbbaa`, or `0xRRGGBB`), `bg`/`background`, `height` (`14..36`), `bare` (default `true` for icon-only badges, `false` otherwise), and `show` (default `"battle"`). At most 8 badges per battler per mod, 16 mod badges per battler total, and 64 badges per mod; cleared automatically on battle end, mod reload, and mod disable. |
| `ffxu.badges.remove(battler, id)` | Removes badge `id` from `battler`; returns `true` if one was removed. |
| `ffxu.badges.clear([battler])` | Clears all of this mod's badges (or only those on `battler`); returns the number removed. |

### Built-in counted-status badges & read-only battler counter fields

Each entry of `ffxu.state.battlers` and `ffxu.state.enemies` adds:

- `doom_counter`: current Doom countdown (`+0x5c8`, `0` when Doom is inactive).
- `doom_start`: initial Doom countdown (`+0x5c9`) when Doom was inflicted.
- `status_counters`: read-only table mapping finite (`1..253`) status counters from `+0x608..+0x614` (`sleep`, `silence`,
  `darkness`, `shell`, `protect`, `reflect`, `regen`, `haste`, `slow`, `nul_tide`, `nul_blaze`, `nul_shock`, `nul_frost`).
  Permanent (`254`/`255`) and inactive (`0`) slots are `nil`.

The host automatically renders built-in badges for **Doom** (`DOOM n`, pulsing with FFX's countdown hue ramp) and, in
Remastered look, finite turn-counted statuses (`Sleep`, `Silence`, `Darkness`, `Shell`, `Protect`, `Reflect`, `Regen`,
`Haste`, `Slow`; hit-absorbed Nul-elemental slots are omitted). In Classic look, only bare pulsing Doom digits are drawn,
matching the original game. Built-in badges render even when Lua mods are disabled.

Both bundled mods `ronso-hint` and `capture-helper` place their badges in the shared row. `ronso-hint` targets `api = 20`;
`capture-helper` has moved on to `api = 32` for its CAPTURED word ([below](#api-version-32)).

## API version 21

`api = 21` in `mod.toml` (lane B384, blitz-top-scorers). Everything in API 1 to 20 stays; older mods (`api <= 20`) see
none of the API 21 additions.

### Blitzball competition top scorers & half-time card sections (`ffxu.blitz`)

Read-only competition goal tallies for the running Spira League or Yevon Cup tournament, combining the save's cumulative
goal table (`g_SaveData + 0x1894` for League, `+ 0x190c` for Tournament) with the live in-match goal log (`+ 0x16a2`)
that `bltz0000`/`bltz0002` append to on every goal before `bltz0201` commits them at full-time.

| Call | What it does |
| --- | --- |
| `ffxu.blitz.scorers()` | Returns `nil` outside an active League or Tournament (exhibition matches, the Luca story match, the tutorial, the main stadium menu, and outside blitz). Otherwise returns a cached read-only table `{ competition, round, in_match, in_setup, half_time, live_goals_included, update, rows }` where `competition` is `"league"` or `"tournament"`, `round` is `1..10` (League) or `1..3` (Tournament), and `rows` holds up to 10 ranked scorers (`goals > 0`, descending by goals, player's team first on ties) `{ rank, player, name, team_id, team, goals, match_goals, ours }`. |
| `ffxu.blitz.scorers_version()` | Cheap integer revision (`0` outside League/Tournament) that increments only when the competition scorers snapshot changes. Lets mods skip work and allocations on steady-state frames. |
| `ffxu.blitz.set_card_section(id, spec)` | Registers or updates a section (`id`: `1..48` letters/digits/`_`/`-`, at most 4 sections per mod) on FFXU's blitzball half-time intermission card (`BlitzCards`). `spec` takes `title` (up to 64 chars), `rows` (up to 12 tables of `{ label, value, highlight }`), optional `empty` text when `rows` is empty, and optional `standalone = true` to show on half-time set-up screens when no player stats card is open. A standalone section's card sits below the game's Positions list on those screens and is cut off at the bottom of the game's frame rather than growing over the list, so keep a standalone section short (the bundled mod shows 5 rows). Cleared automatically on mod stop/reload. |
| `ffxu.blitz.clear_card_section([id])` | Removes section `id` (or all of this mod's sections when omitted); returns `true` if any were removed. |

### Blitz window style & row highlight (`ffxu.ui.window`)

- `style = "default" | "blitz"` on `ffxu.ui.window`: `"blitz"` draws the window with FFXU's blitz-card look in
  Remastered and switches live (F7) to the square Classic game-window look in Classic.
- `highlight = true` on `"row"` items: marks the row with the blitz-card accent stripe and highlight tint (used for the
  player's team).
- While a blitzball match runs, windows with `avoid_hud = true` smoothly avoid the blitzball radar, the game's
  bottom-right TIME/score box, the bottom-left minimap, the top-left play menu, the top-right stat rows, and FFXU's
  technique card across aspect ratios and UI scales.

Bundled mod `StreamingAssets/mods/blitz-scorers` (`api = 21`, on by default) uses these APIs to add a "Top Scorers"
section to the half-time intermission card and a compact bottom-right "Top Scorers" window during League and Tournament
matches.

## API version 22

`api = 22` in `mod.toml` (lane B391, equip-marks). Everything in API 1 to 21 stays; older mods (`api <= 21`) see none of
the API 22 additions.

### Read-only equipment marks (`ffxu.equip_marks`)

Exposes the current save's player-assigned equipment marks (stored by FFXU beside the save, never written into the
game's save) read-only to mods, cached per store version with zero steady-state allocations.

| Name | What it does |
| --- | --- |
| `ffxu.equip_marks.get(slot)` | Returns `"sale"`, `"favourite"`, or `nil` for `g_Equipment` slot `0..199` (or gear ID `0x5000..0x50c7`). |
| `ffxu.equip_marks.all()` | Read-only array of marked gear entries `{ slot, mark, name_id, owner, is_armor, slots, abilities }` (`abilities` is a read-only array of non-empty `0x8000+` ability IDs). |
| `ffxu.equip_marks.counts()` | Read-only table `{ sale, favourite, total }`. |

## API version 23

`api = 23` in `mod.toml` (lane B396, primer-scan-budget). Everything in API 1 to 22 stays; older mods (`api <= 22`) see
none of the API 23 additions. The host-work rule and the budget-stop wording (see **Time budgets**) apply to every mod.

### `ffxu.task(fn)`: long work, a slice a frame

`ffxu.task(fn)` runs `fn` as a coroutine. FFXU resumes it once a frame (after the `frame` event); each resume has its
own event budget (4 ms), so work that would never fit one call fits when it yields between slices: `ffxu.yield()`
(the same function as `coroutine.yield()`). Lua stays on the main thread; a task is not a thread. A task that
returns is done; one that errs, or runs past its budget without yielding, stops its mod like any handler. A mod's tasks
stop with it (stop, reload, turned off). Returns `true`, or `nil, reason` (`"8 tasks are already running"`); `fn`
must be a function. At most 8 tasks a mod. All mods' tasks together get about 4 ms a frame: once a frame's tasks have
used that, the rest wait for the next frame, which starts where this one stopped, so every task gets its turn.

```lua
-- count the primers every scanned save holds, 200 saves a frame
ffxu.on("primers_scanned", function()
  local r = ffxu.primers.last()
  ffxu.task(function()
    local total = 0
    for i = 1, #r.saves do
      total = total + r.saves[i].count
      if i % 200 == 0 then ffxu.yield() end
    end
    ffxu.log("primers across all saves: " .. total)
  end)
end)
```

### Primers with many saves

| Name | What it does |
| --- | --- |
| `ffxu.primers.last()` | Same shape and values as API 18, but `saves` and each `holders[n]` are lazy read-only lists: `#`, indexing, `ipairs` and `pairs` work as on a plain list, and a row is built (as host work) only when read. A handler that reads the counts of a 5,000-save scan costs a few hundred steps. |
| `ffxu.primers.holding(mask[, most])` | The saves of the last scan holding any primer in `mask` (bit n-1 is primer n), the save holding the most first (ties: the order of `saves`), at most `most` rows (default 8, up to 64): `{ total, rows = { { index, name, count, mask }, ... } }`. `total` counts every such save; `index` is into `last().saves`; `mask` is the bits of `mask` it holds. `nil` before any scan finished. One pass on the host. |

### Esc › Mods › Logs

The last row of Esc › Mods (and the Home Mods row turns on once a mod has a log line, even with no actions) opens the
mods' log: the last 1,000 lines every mod wrote (`ffxu.log`, `print`, its errors and why it stopped), one a line as
`time · mod · text`, newest last, errors in the error colour. A bar above the lines: the mod filter (All mods, then
each mod with a line; Confirm or a click steps on), **Copy** (the lines shown, errors marked `[error]`), **Clear**, and
**Open log folder** (the folder of `Player.log` on a desktop; elsewhere it says there is none). Up/Down walk the lines,
Left/Right the bar, Back returns to the mods. The page rebuilds only when a line comes.

## API version 24

`api = 24` in `mod.toml` (lane B395, small-ui-fixes; 23 is lane B396's, which landed first). Everything in API 1 to
23 stays; older mods (`api <= 23`) see none of the API 24 additions: a window of theirs that passes `collapsible` or
`collapsed` is the window it always was.

### Collapsible windows (`ffxu.ui.window`)

Two optional fields of a titled window (see [Windows](#windows)). `collapsible = true` lets the title bar fold the body:
a chevron left of the title (in its own box, so the title never moves) points down while open and right while folded,
and the body hides while folded. `collapsed = true` asks for it folded.

Folded, the window is its **title bar alone** (lane B538, mod-window-collapse; the owner saw the Arena window's fold
leave an empty frame in build 243). The frame closes under the title and the body's room goes with the body, whatever
height the window asked for (`height`), was capped at (`max_height`) or was resized to (API 50): a bar is about 50 px at
the default UI scale (48, or 53 under a draggable title's border) and about 40 in the Blitz style. The height is kept on the window and comes back when it expands, so the size
the player dragged it to is saved and restored as before. The width never changes with a fold.

| Field | What it does |
| --- | --- |
| `collapsible` | boolean, default false: a left click on the title folds or unfolds the body. It needs a title and is ignored on a bare window. |
| `collapsed` | boolean, default false: the fold the mod wants. Taken on the mod's first ask and whenever the ask changes; the same ask again changes nothing. |

The mod passes `collapsed` each update with the state it wants, as it passes every other field. The first value is taken;
after that only a *change* is. So a player's click holds: a mod that asks "folded while all nine destinations are found"
does not fold the list again on its next update after the player opened it, only once its ask has been something else.
A window that stops being `collapsible` unfolds and forgets the click.

A window that also **remembers** (`remember = true`, [API 35](#api-version-35)) keeps the player's fold as it keeps the
place and the size (lane B538): made again while the mod runs, it comes back folded or open as the player left it. The
fold is kept with the mod's `collapsed` ask it was made against: the same ask again holds the player's fold, and an
ask that changed since wins. A window without `remember` opens as its `collapsed` asks, as it always did.

On the bar itself the title still drags a `draggable` window, its `[×]` still closes it, and a `resizable` window's grip
stays in its corner: a drag of the grip unfolds the window first (as a click on the title would: `on_fold`
runs) to the height it had, and sizes it from that height, so the size the player left is never replaced by the bar's
(a window whose height is its content's has none to keep and is sized from the bar).

The fold costs nothing per frame: the title's mark, the body's visibility and the height are written when the window is
laid out and on the click. A `collapsible` window takes the mouse where it is drawn, as a window with a button does.

### The bundled mod: Airship Helper

`StreamingAssets/mods/airship-helper` now asks for `api = 24` and uses it for one thing. Once every discoverable destination
is found, its destinations window on the airship NavMap folds to its heading, `Airship Destinations (9/9)` with a
right-pointing chevron; a click on the heading shows the list again. The password window does not fold (the player is
using it), and below nine found the window stays open as before.

**Hide when all destinations are found** (Settings › Mods, `hide_when_all_found`, default on, lane B460). With every
destination found when the player reaches the airship screen (the NavMap or the password screen), the window does not
show itself; reaching 9/9 while there keeps the window, folded, until the player leaves the screen, and fewer than 9
found while there (a save loaded on the NavMap) shows it again at once. Esc › Mods ›
"Show / Hide Airship Helper window" still opens it by hand. Switched off, the window shows at 9/9 as before (at once, if the
screen is up); switched on while there, it takes effect at the next visit.

## API version 25

`api = 25` in `mod.toml` (blitz-scorers-cheat). Everything in API 1 to 24 stays; older mods (`api <= 24`) see none of
the API 25 additions.

### On-demand blitzball competition scorers (`ffxu.blitz.competition_scorers`)

Reads the save's Spira League or Yevon Cup top scorers on demand — in a match, at half-time, on the main stadium menu,
or on the field once post-Luca blitzball is unlocked. No cheat gate is required to read.

| Name | What it does |
| --- | --- |
| `ffxu.blitz.competition_scorers([comp])` | `comp` is `"auto"` (default), `"league"`, or `"tournament"`. Returns `nil` when no post-Luca game is loaded or the competition has no active round/goals. Otherwise returns a read-only table `{ competition, round, in_match, in_setup, half_time, live_goals_included, update, rows }` where each row adds `saved_goals` (`goals - match_goals`) alongside the API 21 fields (`rank`, `player`, `name`, `team_id`, `team`, `goals`, `match_goals`, `ours`). Live in-match `GOAL_LOG` entries are added only when a match/half-time runs for the same competition. |

### Blitzball goal cheat (`ffxu.cheats.set_blitz_goals`)

Requires `cheats = true` in `mod.toml` and Settings › Mods › "Allow cheat mods" on.

| Name | What it does |
| --- | --- |
| `ffxu.cheats.set_blitz_goals(comp, player, goals[, done])` | Queues setting blitzball player `player` (`0..59`)'s saved competition goal tally in `comp` (`"league"` or `"tournament"`) to `goals` (`0..9999`) on the game thread at the next frame boundary, immediately refreshing any active `ffxu.blitz.scorers()` snapshot. Refused in battle, in the sphere grid, during a room change, while saving/loading, with no game loaded, or before Luca blitzball unlocks. Logs one line, shows one toast, and invokes optional `done({ ok, error?, competition, player, name, goals_before, goals_after })`. |

**Bundled mod (`blitz-scorers-editor`, off by default, `cheats = true`):** shows the Spira League / Yevon Cup top
scorers table under Esc › Mods with an Auto / League / Cup switcher and inline `-1`, `+1`, `-5`, `+5`, `0` buttons to
adjust any scorer's saved competition goals.

## API version 26

`api = 26` in `mod.toml` (lane B416, save-editor-1). Everything in API 1 to 25 stays; older mods (`api <= 25`) see none
of the API 26 additions.

### Read-only save-block inspection (`ffxu.save`)

Exposes structured read-only snapshots of the running game's save block (`g_SaveData`) without requiring `cheats = true`.
Every returned table is read-only and returns `nil` (never an error) when no game is loaded. Call on open / `map_loaded`
/ refresh rather than every frame.

| Name | What it does |
| --- | --- |
| `ffxu.save.party()` | Read-only table `{ members, front, reserve, aeons }` (or `nil` with no game). `members` (`1..7`, Tidus..Rikku) has `{ index, name, flags, can_join, left, fixed, ever_joined, location, slot }`; `front` (`1..3`) holds character indices (`0..6`) or `nil`; `reserve` holds joined reserve character indices; `aeons` (`1..10`, Valefor..Mindy) is a read-only summary `{ index, name, can_join, ever_joined }`. |
| `ffxu.save.ronso()` | Read-only table `{ kimahri_joined, unlocked_count, total, rages }` (or `nil` with no game). `rages` (`1..12`, command IDs `0x3068..0x3073`) lists each Ronso Rage with `{ cmd, name, unlocked, starting, save_offset, bit_mask }`, reading `g_SaveSharedCommands` (`save+0x3d6d..0x3d6e`) and resolving `name` from the game's localized command text at run time. |
| `ffxu.save.omega()` | Read-only table `{ current_map, in_omeg00, in_omeg01, chests, flags, last_save_sphere_omega, minigame_count, minigame_next_reward, minigame_rewards }` (or `nil` with no game). `chests` lists all 7 Omega Ruins chest save bits covering all 15 chest workers (`{ id, area, room, map, label, workers, opened, gives, cluster_size, minigame, save_offset, bit_mask }`). `flags` lists read-only Omega Ruins progress flags (`{ id, room, map, label, set, writable, save_offset, bit_mask, note }`). `minigame_count` reads `omeg0000.ebp`'s in-room counter `v31` (`storage 6 + 0x94`) while in `omeg00` (`nil` elsewhere). |

### Cheat-gated save-block edits (`ffxu.cheats.save_*`)

Requires `cheats = true` in `mod.toml` and **Settings › Mods › Allow cheat mods** turned on. Every edit is validated,
queued through the shared cheat ticket cap (`MaxPendingGrants = 8`), and applied on the game thread at the next frame
boundary. Refused (with toast, log, and `false, reason` / callback `{ ok = false, error = reason }`) when no game is
loaded, in battle, with a game menu or the sphere grid open, while saving/loading, during a room change, or during a
cutscene with the menu locked. Edits mutate the running game's save block (`g_SaveData`) that the next in-game save
writes.

| Name | What it does |
| --- | --- |
| `ffxu.cheats.save_set_party_join(chr, can_join[, done])` | Turns `can_join` (`ply_save +0x2c` bit 0) on or off for character `chr` (`0..6` or `"tidus"`..`"rikku"`) via `MsSetSavePlyJoin`, compacts `IN_PARTY`, and refreshes the Triangle menu party list (`TkMenuRefreshPartyList`). Refused if fixed (`bit 2`), locked by an event (`bit 1`), or removing the last front-line member. |
| `ffxu.cheats.save_set_party_slot(chr, slot[, done])` | Moves joined character `chr` to front slot (`0..2` or `"front1"`..`"front3"`) or reserve (`3` or `"reserve"`) via `MsExchangeSaveParty`, compacts `IN_PARTY`, and refreshes `g_TkMenuPlayers`. Refused if not available to join, fixed, swapping onto a fixed character, or moving the last front-line member to reserve. |
| `ffxu.cheats.save_set_chest(id, opened[, done])` | Sets or clears one Omega Ruins chest's opened bit (`id` from `ffxu.save.omega().chests`, e.g. `"omeg00_south"`, `"omeg00_center"`, `"omeg01_lower"`). Writes only that single bit in `g_SaveData`. Takes effect in the room on next room load / save. |
| `ffxu.cheats.save_reset_omega_minigame([done])` | Clears all 4 Omega Ruins 12-chest minigame cluster bits (`save+0x03be` bits `0x08 \| 0x10 \| 0x20 \| 0x40`) without touching intro/boss/center-chest bits. |
| `ffxu.cheats.save_set_ronso_rage(cmd, unlocked[, done])` | Unlocks or locks one of Kimahri's 12 Ronso Rages (`cmd` `0x3068..0x3073`) in `g_SaveSharedCommands` (`save+0x3d6d..0x3d6e`). Refuses locking the two starting Rages (`0x3068`, `0x3069`) so Kimahri's Overdrive menu never empties. Visible in Triangle › Overdrive and the next battle. |

### Cheats-off section locking (`ffxu.menu.section`)

`ffxu.menu.section(id, label, { collapsed = bool, description = str, cheats = bool })`: setting `cheats = true` locks
the section collapsed and greyed in **Esc › Mods** (badge `Cheats off`, and hidden from Filter) whenever **Allow cheat
mods** is off. Toggling **Allow cheat mods** updates the Mods page automatically.

### The bundled mod: Save Editor

`StreamingAssets/mods/save-editor` (`api = 47`, `enabled = false`, `cheats = true`) adds **Save Editor** under **Esc ›
Mods** with sections for **Save Block**, **Party Members**, **Kimahri: Ronso Rages**, **Omega Ruins: 12-Chest
Minigame**, **Omega Ruins: Fixed Chests**, **Omega Ruins: Progress (Read-Only)**, and **Items, Key Items & Primers**
(API 36: one row with three buttons, **Items**, **Key Items** and **Primers**, each opening a window over the game
with the list in the game's own names: click an item and then a step to set its count, click a key item or a primer
to toggle it), **Party & Aeons: Attributes** (API 39: one row with **Attributes**, **Abilities** and **Overdrive**,
each opening a second window: strips pick a character and a value, step buttons change it by the game's own rules;
see [API version 39](#api-version-39)), and **Equipment & Auto-Abilities** (API 43: one row whose **Gear** button opens
a window over the game with one card per piece in the save's equipment table; click one for its ability-slot tabs, a
**Clear this slot** button, the game's valid auto-abilities for its type as cards, and a slot-count strip; an edit to
worn gear rebuilds the wearer's stats at once; see [API version 43](#api-version-43)), and **Blitzball: Players & Techs** (API 47: one row with **Open**, opening
its own window: team tabs with the Aurochs first, the other five teams and the free agents; each player's card with
its level, slots in use and learned count; then the picked player's level with step buttons, the learned techs to
learn or forget, and the five equipped slots to equip or clear by the game's own names; see
[API version 47](#api-version-47)). Its edit sections stay collapsed and greyed while **Allow cheat mods** is off. The window's list is
built as a task (`ffxu.task`, API 23), a slice a frame: 112 cards with their names never fit one handler's 4 ms
budget, and a handler over it stops its mod.

## API version 27

`api = 27` in `mod.toml` (lane B399, primer-guide; 25 is blitz-scorers-cheat's, 26 is lane B416 save-editor-1's).
Everything before stays; older mods (`api <= 26`) see neither addition: no `ffxu.places`, and `on_fold` is not read.

### The game's place names (`ffxu.places.name`)

| Name | What it does |
| --- | --- |
| `ffxu.places.name(index)` | The game's own name for place `index` (1..1023; the numbers its save screens and map name rooms by, e.g. 112), in the game's current text language, cleaned of text tags: `"Area - Room"`. `""` when the game has no name for it. `nil, why` with no game loaded or in an FFXU without the dictionary. A bad index is an error. |

A mod can name any room in the player's language without carrying the game's text. Each mod keeps the names it asked
for (256 at most, then `nil, why`) until the language changes; an answer costs a table lookup after the first.

### Fold callback (`on_fold`)

`on_fold = function(folded) ... end` on a `collapsible` window ([API 24](#api-version-24)) is called after the player
folds (`true`) or unfolds (`false`) it by its title, under the event budget. Pass the state back as `collapsed` the next
time the window opens and the player's fold lasts as long as the mod wants (Primer Helper keeps its NavMap window's
for the session). A window with `remember = true` does not need that for a close and a reopen while the mod runs: the
host brings the fold back itself (lane B538, see [API 24](#api-version-24)). The callback also runs when the player
drags a folded window's resize grip, which unfolds it first. A value that is not a function is an error.

## API version 28

`api = 28` in `mod.toml` (lane B421, mix-tracker). Everything in API 1 to 27 stays; older mods (`api <= 27`) see none of
the API 28 additions.

### Draggable & rich windows (`ffxu.ui.window`, `ffxu.ui.scroll`)

- Window options: `draggable = true` (left-drag title bar moves and clamps inside the layer via shared `WindowDrag`,
  while a short click `< 4 px` still toggles `collapsible`), `drag_x` / `drag_y` (remembered top-left position in
  layer-local UI pixels), `on_move = function(x, y) end` (fired on drop), and `max_height` (the window's most, frame
  included: never more than its layer leaves, nor past the visible panel's edge below the window's drawn top; the body
  scrolls inside the cap with the mouse wheel or the pad's right stick). A longer window scrolls inside it.
- Rich item kinds: `"tabs"` (horizontal button strip with `active`, `disabled`, `color`, `on_click(id)`), `"section"`
  (collapsible header with `collapsed`, `disabled`, `hint`, `on_toggle(collapsed)`; a disabled one does not fold and calls nothing), and `"cards"` (scrollable list of
  up to 128 compact rows with `badge`, `badge_color`, `title`, `mark`, `mark_color`, `chips`, `sub`, `muted`,
  `highlight`, `max_height`, `selected`, `on_select(row)`).
- `ffxu.ui.scroll(window_id, item_id, delta)`: scrolls a `"cards"` item vertically by `delta` UI pixels (for keyboard
  binds); gamepad Right Stick Y and L2/R2 also scroll/collapse visible `"cards"` windows without interfering with battle
  menus.

### Rikku's Mix observation, inventory & cheat-gated catalog (`ffxu.mix`)

| Name | What it does |
| --- | --- |
| `ffxu.state.mix_menu` | `true` while Rikku's Mix item-pick battle list (window kind `0x14`) is open, `false` otherwise. |
| Event `mix_used(ev)` | Fires once per executed Mix (`MsCheckRikkuLimit` + `MsCommandCueProcess`/`MsSetRikkuLimit`): read-only `{ item_a, item_a_name, item_b, item_b_name, result, result_name, actor, actor_name, update, game_time }`. |
| Event `mix_changed()` | Fires when `mix_menu`, the party's item inventory hash, or cheat-mod allowance changes (so tracker mods need no `update`/`frame` handler). The host re-reads the bag every frame (each mods tick, in or out of a game update) while any mod handles this event (lane B564: loot that lands after a battle, on its results page, is news at once), and in battle otherwise; an unchanged bag costs no allocation. |
| `ffxu.mix.inventory()` | Cached read-only `{ version, counts = { [item_id] = count }, items = { { id, count, name }, ... } }`, or `nil, reason` when no game is loaded. |
| `ffxu.mix.item_name(id)` / `ffxu.mix.command_name(id)` | Localized runtime item or command name from the game's kernel text. |
| `ffxu.mix.item_names()` | ([API 53](#api-version-53)) Read-only array of `{ id, name, lower }`: every named item of the game's item table, by name (lower case), then id — a picker's list in one call. |
| `ffxu.mix.catalog()` | **Cheat-gated** (`cheats = true` + Settings › Mods › Allow cheat mods). Cached read-only array of all 64 Mix results from `battle/kernel/prepare.bin` pre-sorted by localized name and evaluated against live inventory (`{ result, name, available, pair_count, available_count, best_pair, sample_pair }`, each pair carrying `a`, `a_name`, `a_count`, `a_label`, `b`, `b_name`, `b_count`, `b_label`, `available`). |
| `ffxu.mix.pairs_for(result_id)` | **Cheat-gated**. Read-only array of up to 256 `{ a, a_name, a_count, a_label, b, b_name, b_count, b_label, available }` pairs producing `result_id` (available pairs first). |

### The bundled mod: Mix Tracker

`StreamingAssets/mods/mix-tracker` (`api = 28`, `enabled = true`, `keep_store = true`, `cheats = true`) observes every
Mix you make in battle, stores discovered pairs in `ffxu.store`, and opens a draggable, collapsible tracker window on
Rikku's Mix menu (or on toggle with `K` in battle). Available mixes appear first with `READY` badges and live item-count
chips; unavailable ones appear muted below, sorted by tier (`S`..`E` in `tiers.lua`, pure numeric IDs, no game text)
then name. While Settings › Mods › **Allow cheat mods** is off, its Esc › Mods cheat section (`cheats = true`) and
in-window cheat catalog section stay folded and greyed out; when on, it unlocks the **All Mixes (64)** tab with a
**"You can make now"** callout singling out top craftable S/A Mixes and tier filter pills.

## API version 29

`api = 29` in `mod.toml` (lane B415, grant-spheres; 27 is lane B399 primer-guide's, 28 lane B421 mix-tracker's).
Everything in API 1 to 28 stays; older mods (`api <= 28`) see none of the API 29 additions.

### `ffxu.data.item_name`: the game's name of an item

| Call | What it does |
| --- | --- |
| `ffxu.data.item_name(item)` | The game's name of `item` in the game's language, from the lookup the toast of a grant uses. `item` is what `ffxu.cheats.grant_item` takes: a numeric ID `0x2000..0x206f` (`0x2000` plus the kernel item table index) or a sphere slug (`"power_sphere"`, ...). `nil, reason` for anything else, while no game is loaded, and for an item the game has no name for. 64 steps of the budget. A read: no permission and no `cheats = true` needed. |

A mod writes no item name itself: it carries IDs and asks for the names, so a player in another language reads their
own. The names come with a game, so before one is loaded the call returns `nil, reason`; a mod then shows a neutral
fallback (the bundled grant-ap's buttons read `item 0x2046 ×1`) and asks again on `map_loaded` or `menu_opened`.

```lua
-- mod.toml: api = 29
local name, why = ffxu.data.item_name(0x2046)     -- "Power Sphere" in an English game
if not name then ffxu.log("no name yet: " .. why) end
```

## API version 30

`api = 30` in `mod.toml` (lane B431, ability-unlearn; 29 is lane B415 grant-spheres'). Everything in API 1 to 29 stays;
older mods (`api <= 29`) see none of the API 30 additions: no `ffxu.abilities`, no `ffxu.cheats.unlearn_ability`,
`learn_ability` or `keep_unlearned`.

### The party's abilities, read-only (`ffxu.abilities`)

Reads need no permission. Every table is read-only, and each read is `nil` while no game is loaded. A character is
`0..6` or `"tidus"`..`"rikku"`; a command is an ability command ID `0x3000..0x3fff`. Names (`name`) are the game's own,
in its language. Read on open, `map_loaded` or after an edit, not every frame.

| Name | What it does |
| --- | --- |
| `ffxu.abilities.character(chr)` | `{ chr, name, tabs, unlearned }`. `tabs` lists the Abilities page's four lists in the page's order, each with `{ kind, label, learned, total, commands }`. `unlearned` lists what the curator keeps unlearned for this character. A command row is `{ cmd, name, learned, kept, held, can_unlearn, can_learn, refuse, starting, grid_taught, grid_has }`. `grid_taught`: some Sphere Grid node kind teaches the command (the game's `panel.bin`), nil when the game's data cannot be read; `grid_has`: this character's grid has an activated node that teaches it. |
| `ffxu.abilities.selection()` | What Triangle › Abilities shows now: `{ page_open, list_ready, chr, character, rows, cursor, cmd, name, learned, can_unlearn, refuse, kept, grid_has }`. Only `page_open = false` with the page shut. |
| `ffxu.abilities.command(chr, cmd)` | One command's row, as in `tabs`, with the rules' answer for now (`can_unlearn` and why not in `refuse`). |
| `ffxu.abilities.kept()` | The kept-unlearned lists: 7 lists of command IDs, Tidus first (index 1). |
| `ffxu.abilities.page_action(label, fn[, opts])` | Puts one action on Triangle › Abilities for the ability under the cursor. It appears as a footer button, the **Abilities page: mod action** key (Z by default, rebindable on the Controls page) and pad Square (West). Pressed once it asks for a confirm; pressed again within 4 s it calls `fn(sel)` with `{ chr, cmd, name, character }`. A row change or Back cancels the confirm. The button is greyed, with the rules' reason in the help line, when `ffxu.abilities.command` says no. `opts`: `description`, `cheats = true` (needs `cheats = true` in `mod.toml`; greyed while **Allow cheat mods** is off). One action per mod; a second call replaces it. When several mods have one, the first loaded shows. |
| `ffxu.abilities.remove_page_action()` | Takes the mod's action off the page. |

### Cheat-gated unlearning (`ffxu.cheats.unlearn_ability`, `learn_ability`, `keep_unlearned`)

These need `cheats = true` in `mod.toml` and **Settings › Mods › Allow cheat mods**. The edits are queued like the other
cheats (8 waiting at most) and made at the next frame boundary by the game's own `MsSetSaveCommand`. They change the
running game's save block, which the next in-game save writes. If the Abilities page is open, its list is rebuilt.

| Name | What it does |
| --- | --- |
| `ffxu.cheats.unlearn_ability(chr, cmd[, done])` | Clears `chr`'s learned bit for `cmd` and adds `cmd` to the kept list. `done(result)` gets `{ ok, error, op, chr, cmd, name, character, learned_before, learned_after, changed, grid_taught, grid_has, tab, tab_learned_before, tab_learned_after, page_refreshed, keep }`. The toast reads e.g. `<name> unlearned (Tidus)`. |
| `ffxu.cheats.learn_ability(chr, cmd[, done])` | Learn again: takes `cmd` off the kept list and sets the bit back when the character's Sphere Grid still has the node. Only a command the curator unlearned can be learned again. |
| `ffxu.cheats.keep_unlearned(lists)` | Replaces the kept lists (up to 7 lists of up to 128 commands, Tidus first) and returns `true, count` at once. Refusals are logged, not toasted, because a mod pushes its list on every load. |

**The rules**, checked natively on every edit and every page row (native `ability_curator` tests):

| Refused | Why |
| --- | --- |
| In battle or with one pending; the sphere grid open; the save screen or a save/load writing the block; a room change; a cutscene or a locked menu; any game menu but the Abilities list while it waits for input | The game is using the learned bits then, or its own screen would disagree with them. |
| Not party member 0..6 (`only the party's abilities can be curated`) | Aeons and others are not on the Abilities page. |
| Not in one of the page's four lists (`not on the Abilities page`) | The story and the battle menu need what no list shows: Attack, Item, Defend, Swap, Escape, each character's fixed command, and the aeons' commands. |
| An Overdrive (`Overdrives stay`) | It has its own menu and an Overdrive cost. Overdrive *modes* are not commands at all, so they can never be touched. |
| Kimahri's two starting Ronso Rages (`Kimahri's starting Ronso Rages stay`) | His Overdrive menu would be empty; the save editor locks them the same way. |
| What a character starts a new game with (`abilities a character starts with stay`) | Tutorials and the first battles count on them (the kernel's starting learned words). |
| The last learned ability in its tab (`the last learned ability in its tab`) | No list on the page, and so no battle command group, is left empty. |

**The Sphere Grid node stays activated**: only the learned bit changes. The game **does** give the bit back. After a load,
and on leaving the sphere grid, equipping, customising or changing the party, it ORs each member's grid totals into the
learned words. The kept list is what makes an unlearn last. FFXU clears those bits again at the next frame boundary the
rules allow, never in battle. A mod keeps the list in `ffxu.store` and pushes it with `keep_unlearned` on every load
(the bundled mod does). Native tests cover the re-grant, the clear and the "never in battle" rule.

### The bundled mod: Ability Curator

`StreamingAssets/mods/ability-curator` (`api = 30`, `enabled = false`, `cheats = true`, `keep_store = true`) puts an
**Unlearn** action on Triangle › Abilities and adds **Ability Curator** under **Esc › Mods**. That page has a status row
and one section per character, listing what was unlearned with **Learn again** on each row. While **Allow cheat mods**
is off, the character sections stay folded and greyed (as the Save Editor's), and the page button is greyed. Its list
lives in the mod's store, so it lasts across saves and starts.

## API version 31

`api = 31` in `mod.toml` (lane B432, smart-autobattle; 28 is mix-tracker's, 29 is grant-spheres's, 30 is B431
ability-unlearn's). Everything before stays (including API 28's draggable windows via shared `WindowDrag`, now also
styled cleanly across live Remastered/Classic look switches); older mods (`api <= 30`) see none of the API 31 additions
below: no `ffxu.autobattle`, no `ffxu.files`, no `ffxu.state.auto_battle`, no enemy trait fields on battlers, and no
`autobattle_turn` / `autobattle_changed` events.

### Auto-battle state & takeover (`ffxu.autobattle`)

FFXU lets one API 31 mod at a time take over the game's F4 auto-battle picker (`0x0133_d6e0 == 1`). When no mod owns
auto-battle — or while F4 is off — the game runs its unmodified vanilla auto-battle or manual menu. Turning F4 off
mid-battle hands control straight back to the player's manual battle menu on the same update.

| Name | What it does |
| --- | --- |
| `ffxu.state.auto_battle` | Read-only boolean: `true` while F4 auto-battle is active. |
| `ffxu.autobattle.take_over(on)` | Claims (`true`) or releases (`false`) the single auto-battle owner slot. Returns `true` on success, or `false, why` when another mod already owns it. Releasing (or unloading/reloading/stopping the owning mod) restores vanilla auto-battle at once. While battles are shared with other players the takeover [steps aside by itself](#api-version-70). |
| `ffxu.autobattle.owner()` | The `id` of the mod currently owning auto-battle, or `nil` when vanilla owns it. |
| `ffxu.autobattle.state()` | Read-only snapshot of the current battle turn (`nil` outside battle): `update`, `turn_seq`, `in_battle`, `auto_battle`, `override_active`, `turn_ready`, `command_missed`, `in_flight`, `swap_allowed`, `actor`, `actor_str`, `actor_mag`, `depth`, `window_kind`, `enemies` (each with `index`, `monster_id`, `flying`, `armored`, `stealable`, `chest`, `evasion`, `steal_count`, `steal_chance`, `steal_common`, `weak`, `absorb`, `immune`, `half`), `ctb` (array of `{actor, ticks}`), `commands` (available actions for `actor`: `{id, parent_id, window_kind, name, usable, is_item, is_overdrive, is_defend, is_steal, is_multi, is_damaging, is_heal, mp, count, power, formula}`), and `reserve` (bench party members: `{index, dead, stone, can_act, can_steal, can_mug, hp_pct}`). `party_thief` (an active member who can act now has Steal or Mug) and `party_thief_knows` (any active member has one) are set only under a takeover. |
| `ffxu.autobattle.hold(on)` / `ffxu.autobattle.held()` | Only the owner: it holds the open turn itself (its Pause). A hold suspends the native decision watchdog; `hold` returns `true`, or `false, why`. Released with the takeover. |
| `ffxu.autobattle.choose(turn_seq, choice)` | Submits one decision for `turn_seq` (owning mod only; returns `true` or `false, why`). `choice` is a table with `mode`: `"fallback"` (exact vanilla auto-battle pick), `"defend"` (Triangle/skip turn), `"command"` (`command` id or name, optional `parent` id, optional `target` battler index `0..27`), or `"swap"` (`member` reserve character index `0..7` to swap in via the Change window). |
| `ffxu.autobattle.register_condition(name, fn)` | Registers a named cross-mod condition (`custom:<name>`) callable by any API 31 mod via `eval_condition`. One handler per `name`; cleared when the registering mod stops or reloads. |
| `ffxu.autobattle.unregister_condition(name)` | Removes a condition registered by this mod. |
| `ffxu.autobattle.conditions()` | Read-only array of currently registered cross-mod condition names. |
| `ffxu.autobattle.eval_condition(name, ctx)` | Invokes the registered condition `name` with `ctx` under the event budget, returning its boolean result (`nil, why` if missing or errored). |

Events (API 31+):

- `autobattle_changed(on)` — fires when F4 auto-battle toggles on or off.
- `autobattle_turn(turn_seq, actor)` — fires once per active party turn while F4 is on and a turn is awaiting a pick.
- Nobody has to answer. A window left open with no decision for 300 game updates (and no `hold`) is given to
  the game's own auto-battle until it changes: `choose` then refuses that turn, so a mod that stops answering
  never hangs the battle. A turn still open when the takeover changes hands is announced again.
- The record costs nothing when it is not read. Native refreshes it only while a mod that can read it runs and
  (for `commands`, `reserve` and the thief flags) only under a takeover with F4 on; with F4 off and no takeover
  `state()` fetches it itself, once a frame at most.

### Enemy traits on battlers

In battle, API 31+ mods see read-only enemy trait fields on each monster entry in `ffxu.state.battlers` and
`ffxu.state.enemies`: `flying`, `armored`, `stealable`, `chest` (true for the Omega Ruins Treasure Chest fiend `m211`),
`evasion`, `steal_count`, `steal_chance`, `weak`, `absorb`, `immune`, `half`. Non-monster battlers carry `false` / `0`
and steady frames allocate zero extra GC blocks compared to API 30.

### Sandboxed mod data files (`ffxu.files`)

Each API 31+ mod gets a private folder `<data>/mod-data/<mod_id>/` for human-editable text files and logs (rules
profiles, JSONL battle logs) without exposing the rest of the filesystem. Paths are relative, forward-slash separated,
checked against `..`, leading slashes, drive letters, NULs, symlinks, and an extension allowlist (`.txt`, `.toml`,
`.json`, `.jsonl`). Up to 64 files per mod; regular files are capped at 256 KiB and `.jsonl` logs at 2 MiB (16 KiB per
append).

| Name | What it does |
| --- | --- |
| `ffxu.files.list([dir])` | Read-only array of relative file paths inside the mod's data folder (or subdirectory `dir`). |
| `ffxu.files.read(path)` | Reads a UTF-8 file from the mod's data folder (`nil, why` if missing or refused). |
| `ffxu.files.write(path, text)` | Writes (creating parent folders) a UTF-8 file inside the mod's data folder. |
| `ffxu.files.append(path, text)` | Appends UTF-8 text (e.g. a JSONL line) to a file inside the mod's data folder. |
| `ffxu.files.delete(path)` | Deletes a file inside the mod's data folder. |
| `ffxu.files.read_bundled(path)` | Read-only read of a bundled data file shipped inside the mod's own folder (e.g. `profiles/default.txt`). |

  Paths may not use Windows' reserved device names (`NUL.jsonl`, `CON.txt`, ...) whatever the extension.
  `write` replaces the file in one rename (a unique temporary beside it): never half written, never missing.
  `read` never reads past the cap, whatever the file does meanwhile; UTF-8 and UTF-16 marks are handled.

### Bundled mod: Smarter Autobattle (`smart-autobattle`)

FFXU ships **Smarter Autobattle** (`unity/FFXUnity/Assets/StreamingAssets/mods/smart-autobattle/`, `api = 55`, enabled
by default, not a cheat mod). When F4 is on, it claims `ffxu.autobattle` and evaluates its active profile's ordered
rules (editable `.txt` files under `<data>/mod-data/smart-autobattle/profiles/`):

- **Treasure Chest fiend protection** (default rules): while an Omega Ruins Treasure Chest (`m211`) is still stealable,
  only Steal or Mug may target it (never Attack or AoE); if the active actor cannot steal, a healthy reserve thief
  (Rikku or another party member with Steal/Mug who can act) is swapped in via `swap:thief`; if the chest is alongside
  a single remaining non-chest fiend, non-thieves Defend whenever the fiend's HP is unrevealed or within the actor's
  estimated max damage so the battle does not end before the chest is stolen. Once the chest is stolen, opened, or
  revealed as a Mimic, normal rules resume.
- **Role defaults**: Rikku prefers Mug (once learned) then Attack; Wakka prioritizes flying fiends; Auron prioritizes
  armored fiends. Every rule can be toggled or removed, and turning all rules off (or choosing the `plain` profile)
  submits `mode = "fallback"` — producing identical picks to vanilla F4 auto-battle.
- **In-battle control panel**: draggable, collapsible top-right window (position persisted via `ffxu.store`) with
  Pause/Resume (`P`), Step 1 Turn (`O`), profile switcher, and quick rule toggles, plus per-session JSONL battle logs
  (`logs/session-*.jsonl`), Battle Stats (last 20 battles), and non-auto-applied rule Suggestions on Esc › Mods.
- **Multiplayer**: while battles are shared with other players it is paused, by itself: its windows are closed, a field run
  stops, F4 is the game's own auto-battle, and Esc › Mods says so. Afterwards it goes on ([API 70](#api-version-70)).
  "Replace F4 auto-battle" switched off or on meanwhile counts from then on.
- **Auto-revive** (lane B523): the panel's `Auto-revive: on/off` checkbox (default on; also a Settings row) runs the
  standard routine in `lib/std.lua` before the profile's rules: a Phoenix Down on the first KO'd ally, else Life when
  it costs 1 MP. A KO'd Zombie is passed by: the game ignores a revive on one until Holy Water cures it, so the
  revive goes to the next KO'd member and no turn is spent on the Zombie. The panel shows only the boolean. Profiles can call the same routine with the `auto_revive` action — the checkbox is its only switch: off, no verb revives either
  (used by the default profile) and swap in a member who has a command with `swap_has:<command name>`.
- **Named-fiend conditions** (lane B523): `enemy:<name>` is true while a living enemy whose name contains `<name>`
  (case-insensitive) is up; `enemy:<name>+N` needs at least N of them; `ally_ko` is true while a party member is
  KO'd. The `ko` target names the first KO'd ally. The default profile uses them for the owner rules: Malboro →
  swap in who has Provoke, then Provoke it; Demonolith → Silence Buster before any physical attack (it answers
  Pharaoh's Curse); Qactuar → Mug before attacking, and Hastega when three or more are up.
- **Status conditions** (lane B523 review): `<id>` is a status as the host names it in `ffxu.state.battlers[].statuses`
  (`provoke`, `silence`, `haste`, `zombie`, ...). `enemy_status:<id>[+N]` is true while at least N living enemies have
  it (1 without `+N`); `enemy_status:<name>:<id>[+N]` counts only the enemies `enemy:<name>` counts.
  `enemy_not_status:` takes the same forms and is true while at least N such enemies do not have it, so a rule on a
  named fiend stays on until every one of them carries the status. `ally_status:<id>` is true while some living party
  member has it, `ally_not_status:<id>` while some lacks it. A rule whose `when` has `enemy_not_status:<name>:<id>`
  and whose target is `enemy:<name>` picks a matching enemy without the status first. The default profile's rules
  use them to stop once the job is done: Provoke and Silence Buster go to the Malboro or Demonolith that is not
  provoked or silenced yet and are not used when all are, the Provoke swap waits while every Malboro is provoked,
  and Hastega is not cast while the party is hasted. The names are the game's displayed enemy names, so a rule on
  one reads them as the set language shows them.
- **Flee the Magic Urn** (lane B575, [API 55](#api-version-55)): the `flee` action takes the game's own way out of a
  battle, never a cheat: the actor's usable Flee skill (the game's command `0x3018`), else a usable Smoke Bomb (`0x2028`),
  with no target (Flee opens no target window). An actor with neither passes the rule over (the reason is in the
  panel's skipped line), so the profile's next rule takes the turn. Two conditions go with it: `urn_battle` is true
  only in the two Magic Urn formations (`nagi05_06`, `nagi05_50`, by `ffxu.state.magic_urn.known`), and
  `mod_off:<id>` / `mod_on:<id>` ask whether another mod is on (`ffxu.mods.enabled`); an id over 64 characters no mod
  can have, so `mod_on:` of it is never true and `mod_off:` of it always is (the host is not asked). The default
  profile runs from the urn each turn until the escape lands (the game's roll is about 3 in 4), and Defends when
  nobody can flee: never a hit on an urn. While the Magic Urn helper mod is on the two rules stand back: a player who
  turned that helper on chose to fight. A profile saved before this change keeps its own text: Restore defaults, or
  add the two `urn_` lines, to get the rules.
- **Decide cost** (lane B523): a rule's `when` is compiled once and the turn's command/enemy facts are gathered once,
  so a rule evaluation is a few table reads; a 120-rule profile on an 8-enemy, 40-command turn stays inside the 4 ms
  event budget (timed in `SmartAutobattle2Tests`).

## API version 32

`api = 32` in `mod.toml` (lane B412, capture-float). Everything before stays. Older mods (`api <= 31`) see none of
it: no `ffxu.float_word`.

### Float words (`ffxu.float_word`)

A float word is a short tracked word that plays over a battler and floats away, the way OVERKILL does over a boss
(B338). The host runs the whole animation in real time (the same at ×1 and ×4): a soft ring closes in on the battler
(or a net draws shut), the word condenses out of it white-hot and settles at its colour, holds, then rises and fades.

```lua
ffxu.float_word(battler, "Captured", { style = "ring", duration = 1.2 })
```

`battler` is a battler index (`0..31`, as `ffxu.badges.set` takes it). `text` is 1 to 16 characters of printable ASCII,
shown in Cinzel, upper case. The optional `spec` table:

| Field | Default | What it does |
| --- | --- | --- |
| `style` | `"ring"` | What plays around the battler: `"ring"` (a soft ring closes in, lands as a seal, and a ripple goes out), `"net"` (a diamond lattice draws in and snaps shut, its knots flying out) or `"plain"` (no ring: the glow and the word only). |
| `color` | `"teal"` | The word's colour and its effect's: a `0xRRGGBB` number, `#rrggbb`, or a name: `teal`, `cyan`, `gold`, `amber` (`orange`), `green`, `crimson` (`red`), `doom` (`purple`), `muted`, `text` (`white`). |
| `size` | `30` | The capitals' height at 1080p, in pixels (`12..64`). |
| `spacing` | `0.18` | Tracking between letters, in em (`-0.1..1.0`). |
| `duration` | `0.9` | How long the settled word holds before it rises away, in seconds (`0.2..6`). |
| `rise` | `44` | How far it rises as it fades, in pixels at 1080p (`-100..200`). |
| `anchor` | `"center"` | Where over the battler: `"center"` (a little below half way down its body) or `"head"`. |
| `x`, `y` | `0`, `0` | An offset from the anchor, in pixels at 1080p (`y` is down). |
| `scale` | `1` | Grows or shrinks the whole thing (`0.5..2`). |
| `glow` | `1` | The strength of the effect around the word: `0` leaves the word alone, `2` is twice as bright (`0..2`). |

- It answers `true`. It answers `false` outside a battle (nothing is queued for a battle that is not on), with one
  exception: for 2.5 s after `battle_end` a word is still taken, because a mod words the battle's last capture in
  `battle_end`, when the capture and the battle's end reach it in one read (lane B478). The 2.5 s end early when
  the next battle begins, the room changes or every mod is unloaded (mods off, or all of them reloaded). Also
  `false` when every queue slot is taken by other mods (16 words at most wait at once). Either way the arguments
  are checked first: a bad one still stops the mod.
- A new word for the same battler replaces the mod's waiting one for it; a mod keeps at most 6 words waiting.
- The word follows its battler for 0.6 s, then stays where the battler last was. A word whose battler is not on
  screen when it starts is dropped: there is nothing to float over. Unless the battler left the screen within the
  last second (a fiend that died while one long frame ran): then the word starts where the battler was last drawn
  (lane B452). That place is the battler's own: a fiend of another kind listed under the same number since, not
  drawn yet, is not given it (the word is dropped as before). A place outlives the battle it was kept in (lane
  B478: the last capture's word, said in `battle_end`, starts where its fiend was last drawn) and is forgotten
  when a new battle begins or the room changes. Its second is counted without hitches: a long frame (a sound
  bank loading) is at most a quarter of a second of it, and a paused game none. Two fiends of one kind cannot be
  told apart by this.
- A word lasts `duration` + about 1.2 s. It does not end with its battle: it plays on to the end of its time over
  the battle's results (under the game's own screens; lane B478). It ends when its time is up, when the mod stops,
  with `ffxu.draw.clear()`, and when another battle begins or the room changes. The next battle ends it with or
  without a frame out of battle between the two, and so does another monster listed under its battler's number
  (lane B472).
- It costs nothing while none plays: no `update` or `frame` handler is needed. While one plays it allocates nothing.
  One thing is paid once: the frame in which the mods' shared HUD view is first created (in a battle, with its first
  badge, float or word) allocates about 160 KB (EditMode: a fresh view's first word), as any HUD view's creation does;
  a later word in the same view allocates nothing.
- **OVERKILL** (the bundled `boss-bars`, B338) is not a float word: its number, its word behind it and each letter's own
  burn keep their motion. Its letters go through the same layout and placement as float words, so both read as one
  family.

### The bundled mod: Capture helper

The bundled `capture-helper` uses it to say **CAPTURED 7/10** when a fiend dies captured (lane B452: the count after
the capture over `ffxu.state.arena.max`). The game counts a capture as
the fiend dies (`MsDamageCheckDeath`), and the host reads the arena's counts before the battler list, so the mod
knows by `enemies_changed` that a tracked fiend is gone and that its arena row's count rose. A mod can tell a capture
the same way: remember each fiend's `arena_id` and `captures` while it lives; when it is dead or gone and
`ffxu.state.arena.captures[arena_id + 1]` is higher, that is a capture. Which capture it was: a row owes one word for
each capture not yet said, so its count is compared with both the dying fiend's count when it was last seen alive and
the last count a word named. Two of a kind at 5 taken in one hit (5 to 7) say 6/10 and then 7/10, in battler order;
a kind captured twice in one battle gets its word each time; the capture that fills a row says 10/10. A float word
takes 16 characters at most (`CAPTURED 10/10` is 14): longer or unusable numbers give the word alone.

Its setting *Captured effect* (Settings › Mods) picks the word's style: *Soft ring* (`"ring"`, the default) or *Net*
(`"net"`). The word itself is the default one: teal, 30 px, held for 0.9 s.
## API version 33

`api = 33` in `mod.toml` (lane B449, auto-sale-marks). Everything in API 1 to 32 stays; a mod at `api = 32` or lower sees
none of the API 33 additions.

Gear the player marks for sale is remembered by what it is (name, owner, armour or weapon, slots and auto-abilities).
With the setting *Auto-mark gear for sale* on (the default), gear like it is marked for sale as soon as it arrives in
the inventory. A kind leaves the list as soon as one piece of it is unmarked or made a favourite, by the player or
by a mod: selling pieces keeps it on, which is the point of the list.

### Setting marks, the remembered list, and `equip_mark_changed`

| Name | What it does |
| --- | --- |
| `ffxu.equip_marks.set(slot, "sale"\|"favourite"\|"none")` | Sets the mark of the gear in `g_Equipment` slot `0..199` (or gear ID `0x5000..0x50c7`) as the player would in the Equipment page: `"sale"` puts the gear's kind on the remembered list; `"favourite"`, or `"none"` on gear that was for sale, takes the gear's kind off it. `"none"` clears any mark, a favourite too. Returns the mark name it was given. Throws when the slot holds no gear known to the game: an empty slot, no game, or no save loaded (the title still shows the last game's gear). |
| `ffxu.equip_marks.remembered()` | Read-only array of the remembered kinds, oldest first: `{ name_id, owner, is_armor, slots, abilities }`, the same fields as `all()`'s entries (at most 256). Cached per store version. |
| `ffxu.equip_marks.remember(fp)` | Puts a kind on the list. `fp` is a table like one entry of `remembered()` or `all()` (`name_id` and `owner` are required; `is_armor`, `slots` and `abilities` are optional). Returns `true` when the list changed. With no save loaded the list belongs to no save: it is written nowhere, and goes when a save is loaded. |
| `ffxu.equip_marks.forget(fp)` | Takes a kind off the list. Returns `true` when it was on it. |
| `ffxu.on("equip_mark_changed", fn)` | `fn(ev)` with `ev = { slot, mark, reason }`: `mark` is `"sale"`, `"favourite"` or `""` (none); `reason` is `"player"`, `"auto"` (the auto-sale watch) or `"mod"`. Raised once for every mark set, in the frame it was set, after that frame's `update`. A mark set inside an `equip_mark_changed` handler is announced in the next frame, never lost: a handler that answers every event with another mark makes one event a frame, not a loop. A mark removed by a sale or by a reconcile raises nothing. |

The automatic marks come from FFXU's own watch on `g_Equipment` (`dev-tools.md`, "Auto-mark gear for sale"): never on
gear somebody wears, gear the game does not count as owned, a favourite or gear already marked, and never again once
the player has unmarked a piece of its kind. Gear arrives in a free slot (a drop, a purchase, a chest, Bribe, Steal),
or by the results gear exchange, when a piece won takes a held piece's place with the inventory full. A piece changed
where it lies at any other time is the player's own piece (customized, renamed, an ability taken off): never new gear.
A list rebuilt or sorted, which writes a held piece where nothing stood, gains no copy: not new gear either.

## API version 34

`api = 34` in `mod.toml` (lane B445, room-flags). Everything in API 1 to 33 stays; a mod at `api = 33` or lower sees
none of the API 34 additions.

A room's event script decides whether a door, gate or lift is open by testing a byte of the save block. Some of those
bytes are one-way: the room sets them (a gate slams behind the player in Via Purifico, map 198) and nothing in the room
ever clears them, so the room places the object closed on every later visit. API 34 lists the running room's flags as
FFXU reads them from the room's own script, and lets a cheat mod set one.

| Name | What it does |
| --- | --- |
| `ffxu.save.room_flags()` | Read-only table, or `nil` with no game loaded: `{ ready, map, event, entrance, reason, flags }`. `ready` is false (with `reason`) when no field event script is running or it can't be read. `flags[i]` is `{ save_offset, var_offset, label, value, one_way, values, readers, writers }`: `save_offset` is the byte's offset in the save block (`g_SaveData`), `label` names the map groups it moves (`"Map group 8"`: the group a worker binds with `WorkerSetType4`, the meshes' `m_groupID`, not their object id) or the workers that test it, `values` the values the script compares it with, `one_way` is true when the room sets it and never clears it. `readers[j]` is `{ worker, kind, object, when, effects }` (`object` is the worker's map group, `nil` for a worker with none; `effects` names the door calls in the guarded code, such as `"SetPos"` or `"IdSetMapTable 48=1"`); `writers[j]` is `{ worker, kind, value }` (`value` is `nil` for a computed value). Only flags that guard a door, gate, lift or map-table call are listed, and only the room's own: a story counter or story flag another room's script also reads or writes (Mi'ihen's save + 0x285, Bikanel's + 0xc83, ...) is left out, since setting it could break the story there. |
| `ffxu.cheats.save_set_room_flag(map, save_offset, value [, reload] [, done])` | Cheat (`cheats = true`, Allow cheat mods on). Writes `value` (`-128..255`) to one listed flag of room `map` at the next frame boundary. Refused when the game is in another room, `save_offset` is not one of the room's listed flags, or it is a story byte other rooms share. With `reload = true` the room is re-entered by the entrance in the save block, so its scripts place the object anew (when the room cannot reload now, during a fade, a dialog or an effect, nothing is written and `done` gets the error); otherwise the change shows the next time the room loads. `done(r)` gets `{ ok, op = "set_room_flag", map, save_offset, label, value_before, value_after, changed, reloaded, reload_needed }` or `{ ok = false, error }`. Like every save edit, it changes the running game; the next in-game save keeps it. |

The bundled mod *Room Flags* (`StreamingAssets/mods/room-flags`, off until enabled, `cheats = true`) shows these on the
Esc › Mods page: one row a flag with *Set v* and *Set v & reload* buttons for the values the script tests.
## API version 35

`api = 35` in `mod.toml` (lane B422, grant-party-window). Everything in API 1 to 34
stays; a mod at `api = 34` or lower sees none of the API 35 additions.

### The Output box on the Mods page

Every mod's page in Esc › Mods has an **Output** box (lane B422), under its rows: what the mod's actions said, the
newest last, up to 8 lines, each whole (2,000 characters at most, then "…"), in a smaller font, scrolling when there is
more than fits. A line is added when an action answers something: what the mod said with `ffxu.ui.toast` while the menu
was open (whole, where the toast's own row shows 120 characters), or the reason a refused action gives. A refusal, or a
mod that stopped, is drawn in the error colour. **Clear** empties the box. A mod does nothing for it: older mods' pages
have it too.

### Windows over FFXU's Esc menu, a window's close box, and where it reopens (`ffxu.ui.window`)

| In the window's table | What it does |
| --- | --- |
| `"pc_menu"` in `show` | The window shows while FFXU's Esc menu is open, over the menu. A movie, the map, a save screen, the game's own Esc menu, a name entry or the sphere screen hide it, as they hide the other windows. |
| `closable = true` | A `[×]` at the right end of the title bar; it needs a title (without one there is no `[×]`). A click closes the window, as `ffxu.ui.close` does, then runs `on_close`. |
| `on_close = fn` | Runs after the player clicked the `[×]`, under the event budget: a mod brings its own state up to date there (a checkbox row, a key bind). It never runs when the mod closed the window itself. |
| `close_setting = "key"` | [API 41](#api-version-41). The key of one of the mod's own On/Off settings (`ffxu.ui.settings`). A click on the `[×]` turns that setting off, as Settings › Mods does: the value is saved, `ffxu.settings` follows and the setting's `on_change` runs; then `on_close` runs. For a window its setting shows: the `[×]` and the setting stay in step, and the window stays away until the player turns the setting on again. It needs `closable = true`. |
| `remember = true` | With `draggable = true`: where the player dragged the window is kept while the mod runs. Made again with no `drag_x` and `drag_y` of its own, the window reopens there, inside the screen. An ask of the mod's own still moves it, and a later call without `remember` forgets the place. With `collapsible = true` too, the fold is kept the same way (lane B538): the window reopens folded or open as the player left it, unless the mod's `collapsed` ask changed since. |

The drag is lane B409's (`WindowDrag`): a window is dragged by its title bar and stays inside the screen, 8 px from an
edge at the nearest and 48 px of it in view whatever its size.

### The table item (`"table"`)

```lua
{ "table", columns, rows, id = "party", size = 13, max_height = 0 }
```

A grid with a head: a column a label, numbers to the right, a bar under a cell, a colour a row. `columns` is an array
(at most 8): a string is a left-aligned column with that label; a table `{ label =, align = "left" | "center" | "right",
width = }` says more (`width` in pixels; 0, the default, is as wide as the column's widest text). The first column takes
the width the window has left and wraps its text there. `rows` is an array (at most 64) of rows; a row is an array of
cells, one a column (more are dropped), with fields of its own: `color` (its text colour), `muted = true` (drawn dim)
and `highlight = true` (a lighter background). A cell is:

- a string, or a number (whole ones plain, the rest with up to two decimals);
- a table `{ text =, color =, bar = }`: `text` (a string or a number), `color` the cell's own, and `bar` a number from
  0 to 1: a bar under the cell, that full.

A colour is a string: `#rgb`, `#rrggbb`, `#rrggbbaa`, or a name from `ModColors.Names` (`"gold"`, `"muted"`, ...).
`ffxu.ui.set(window, "party", rows)` sets the rows alone; the columns stay. Only what changed is drawn again: the same
rows cost nothing per frame. `max_height` (pixels) scrolls a long table inside the window.

### The party's progress, read-only (`ffxu.party.progress`)

`ffxu.party.progress()` answers an array of the seven party members, read-only (`nil` and a reason with no game loaded):
`{ index, name, joined, slv, slv_spent, slv_total, ap, ap_next }`. `index` is 0..6 and `name` is the save's own;
`joined` is true for a member in the party now; `slv` is the sphere levels to spend and `slv_spent` the ones used on the
grid (`slv_total` every one ever gained: their sum); `ap` is the AP toward the next sphere level and `ap_next` the AP
that level needs (0 at the last one). They are the game's own party data, read when a mod asks: a mod keeps none of it.
The table is the host's and is filled again at each call (copy what must outlive the call).

`ffxu.on("party_changed", fn)`: `fn()`, with no arguments, in the frame the party's progress changed (AP gained, a
sphere level spent or gained, a member joining) and once when a game loads. FFXU reads the party once a frame for it,
and only while some mod handles the event.

### Checkbox rows (`ffxu.menu.toggle`)

`ffxu.menu.toggle(id, label, fn[, opts])`: a checkbox row on the mod's page, placed as `ffxu.menu.action` places a row
(the rows without a section first, then each section's rows under its header), under the same rules for `id` and
`label`; the same `id` registers it again. Confirm runs `fn` under the event budget; its answer (`true` or `false`) is
the row's new state, and with no answer the state flips. `opts` holds `description`, `section` and `checked` (the state
as it is registered: the mod's own, as the host keeps none across a reload).

```lua
local open = false
ffxu.menu.toggle("status-window", "Show party status window", function()
  open = not open
  return open
end, { description = "A window with the party's sphere levels and AP.", checked = open })
```

### The bundled mod: Grant AP & Spheres

Its checkbox row opens the **Party Status** window: a table (Member, S.Lv, S.Lv total, AP to next S.Lv) from
`ffxu.party.progress()`, set again on `party_changed`; draggable, `closable`, `remember`, and shown in the field, in
battle and over the Esc menu (`StreamingAssets/mods/grant-ap/main.lua`, section 6).
## API version 36

`api = 36` in `mod.toml` (lane B457, save-editor-4: items, key items and Al Bhed Primers). Everything in API 1 to 35
stays; a mod at `api = 35` or lower sees none of the API 36 additions. (35 is lane B422's.)

### More of the save block, read-only

`ffxu.save.items()`, `ffxu.save.key_items()` and `ffxu.save.primers()` read the running game's save block the way
`ffxu.save.party()` does (API 26): a read-only table, `nil` with no game loaded.

| Call | What it returns |
| --- | --- |
| `ffxu.save.items()` | `{ capacity, used, free, first_free, held, ids }`. `held` is the bag in the game's order: `{ slot (0-based), item, count }` for each slot in use. `free` counts the slots the game treats as free and `first_free` is the first of them (`nil` when the bag is full). `ids` lists the 112 item ids, `0x2000..0x206f`. |
| `ffxu.save.key_items()` | `{ total, held, items }`: every key item of the loaded game's catalogue in id order, each `{ id (0xa000 on), held, story }`. `story` is true for the key items a shipped event script asks for by id (the celestial weapons' items and the Magus Sisters') and for the ones the game's own Aeons menu asks for (Summoner's Soul and Aeon's Soul, which show its Customize and Learn rows): releasing one takes a second press. Al Bhed Primers are key items too (`0xa004..0xa01d`). |
| `ffxu.save.primers()` | `{ known_mask, known_count, counter, primers }`: the 26 Al Bhed Primers, `primers[n] = { n (1..26), item, known, held }`. `known` is the letter the player has learned (the bit the Primer Helper reads) and `held` its key item. `counter` is the save's own count of primers picked up, which the editor leaves alone. |

### Editing them (cheat-gated)

Same gate, queue and answers as API 26's `ffxu.cheats.save_*`: each call is refused while **Allow cheat mods** is off,
in a battle, a cutscene or a locked menu, and runs at the next frame boundary; the edit lands in the running game and
in its next in-game save. A call returns `true` once queued, or `nil, reason` when refused, and `done(result)` runs
when the game has answered.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.save_set_item_count(item, count[, done])` | Sets item `0x2000..0x206f` to `count` (0..99) by the game's own `MsSaveItemUse`: a held item's count changes, a missing item goes to the first free slot (refused with "the inventory is full" when there is none), and count 0 removes it the way using the last one does. `result`: `ok, op, item, count_before, count_after, changed, added, removed, slot, slot_before`. |
| `ffxu.cheats.save_set_key_item(item, held[, confirm][, done])` | Holds or releases key item `item` (`0xa000` on). Releasing one with `story = true` is refused with "a key item the game checks for: press again to confirm" unless `confirm` is true, so a mod asks the player twice. `result`: `ok, op, item, held_before, held_after, changed, story`. |
| `ffxu.cheats.save_set_primer(n, known[, done])` | Primer `n` (1..26): learning holds its key item by the game's own `TkMsImportantSet` and its letter; forgetting releases both. The Primer Helper follows at once through `primers_changed`. `result`: `ok, op, n, item, known_before, known_after, held_before, held_after, changed, known_count`. |

Every `result` also has `name`: the item's or key item's name in the player's language, the one the toast shows.

### `ffxu.data.key_item_name`

| Call | What it does |
| --- | --- |
| `ffxu.data.key_item_name(id)` | The game's name of key item `id` (`0xa000` + the kernel key item table index) in the player's language, like `ffxu.data.item_name` (API 29); `nil, reason` with no game loaded, for an id outside `0xa000..0xa07f`, or for a blank catalogue record. Not cheat-gated: it reads the game's text, nothing of the save. |

The bundled **Save Editor** mod's **Items, Key Items & Primers** section (under "The bundled mod: Save Editor") is
built on these calls.

Tests: EditMode `SaveEditorTests` (the API 36 gate, read-only tables, the typed edit queue and its answers, refusal
toasts, the bundled mod's 7 sections, 0 B between events) and `NativeExports` (no new export); native rule tests in
`save_editor/items.rs` (exact bytes for an item count, an add and a removal, a key item bit, a primer bit and its
letter, the game's own item routine on the developers' saves, the catalogue walk against the shipped kernel table,
the story list rebuilt from the shipped event and battle scripts, and the key items the game's own Aeons menu routine
asks for). Live: `--selftest-save-editor-lists --devsave=108 --mods`
opens the window from Esc › Mods, sets a count, adds and removes an item, holds a key item, releases a story key item
on the second press, toggles a primer and watches the Primer Helper's window follow, then saves in game, reloads and
checks that every edit stayed.

## API version 37

`api = 37` in `mod.toml` (lane B436, jecht-sphere-map). Everything in API 1 to 36 stays; a mod at `api = 36` or lower
sees none of the API 37 additions. (API 34 is lane B445's, room-flags; API 35 is lane B422's, grant-party-window; API 36
is lane B457's, save-editor-4.)

A mod can put its own markers on the minimap and the room map, and can read the Jecht Spheres the rooms' event
scripts place. Both tables are read-only.

### Map markers (`ffxu.map_markers`)

| Name | What it does |
| --- | --- |
| `ffxu.map_markers.set(id, spec)` | Adds the mod's marker `id`, or replaces it when the mod set that `id` before. `id` is 1 to 48 letters, digits, `-` or `_`. `spec.room` (required) is the room's map number, an integer `0..65535`, as `ffxu.state.map` gives it. `spec.x`, `spec.y`, `spec.z` (required, finite numbers) are where it stands, in the game's field space (y down), as `ffxu.jecht_spheres` gives places. Optional: `icon` is `"star"` (the default: a lavender star unlike the game's own markers), `"chest"`, `"save"`, `"exit"` or `"primer"` (the game's own shape, in the mod's colour); `state` is `"active"` (the default) or `"done"` (drawn dimmed, a little over a third bright); `color` is a number `0xRRGGBB`, `"#rrggbb"` or one of the HUD palette's names (default `0xc6acff`, the mod colour); `size` is `0.5..2.5` against the icon's own size (default 1; clamped); `pinned` is `true` to keep it on the minimap's rim with a pointer when it lies beyond the edge (default `false`); `label` is a string or a number, 24 letters at most, drawn beside it in the room map as the exits' names are (never on the minimap; trimmed, and `nil` when empty). The room map names 24 things at most (below). Returns `true`. |
| `ffxu.map_markers.remove(id)` | Takes the mod's marker `id` away. `true` when the mod had it. |
| `ffxu.map_markers.clear()` | Takes every marker of the mod away. Returns how many there were. |
| `ffxu.map_markers.list()` | The mod's own markers, read-only, in the order they were added: rows `{ id, room, x, y, z, icon, state, color, label, pinned, size }`. Built once and kept until one of the mod's markers changes. |

The rules:

- **Each mod's markers are its own.** Ids belong to the mod: two mods may use one id, and a mod cannot see, replace or
  remove another's. A stopped mod's markers go with it.
- **Caps.** 16 markers a mod, over every room, and 64 over every mod. A 17th (or a 65th) `set` throws; setting a
  marker the mod already holds is never a new one.
- **Where they show.** In the room `spec.room` names, on the minimap and in the room map alike, and only while the
  game's *Markers* setting is on. Under fog of war a mod's marker is hidden like a chest. The room map's legend lists it as *Mod marker* while one is drawn.
  Markers of other rooms stay held for their room and are not drawn.
- **Names.** The room map names 24 things at most: the room's own (its exits) first, then the mods' markers with a
  `label`, in the order they were added. Every labelled marker of the room counts, also one that is out of the picture.
  A marker after those is still drawn, without its name.
- **Refusals.** A call that cannot be drawn throws (a `pcall` catches it) and changes nothing: a missing `room`, `x`,
  `y` or `z`; a `room` that is not a whole number in `0..65535`; a coordinate that is not a finite number; an unknown
  `icon`, `state` or `color`; a `size` or `label` of the wrong kind; an id with other letters than those above.

### The Jecht Spheres (`ffxu.jecht_spheres`)

| Name | What it does |
| --- | --- |
| `ffxu.jecht_spheres.here()` | The spheres the current room's event script places: `rows, "ok"`, read-only rows `{ x, y, z, bit, taken, shown }` in the script's order (at most 16; no room places more than one). `x, y, z` is where the sphere stands, in field space; `bit` is its bit of the save's sphere flags (`0..8`); `taken` is true when the save holds that bit; `shown` is true when the game shows the sphere now (not taken, and the story is past its script's gate, `story_progress > 1450`). `nil, "reading"` while the room's script is still being read: ask again next update. `nil, "none"` when no game runs or no archive is open (also before the first room). |
| `ffxu.jecht_spheres.progress()` | `taken, total, mask`: how many of the placed spheres the save holds, how many are placed (9), and which bits are placed (bit `n` of `mask` is sphere `n`'s flag: `0x1ff`). Nil with the reason when no game runs. Reads the save only: it answers while a room's script is still being read. |

Nothing is a list in FFXU. Each sphere's room, place and bit come from the room's own event script: a type-1
worker that gives its actor the memory sphere's model (`SetModel 0x5045`), keeps it hidden until the story is past
`1450` (the scene at Lake Macalania) and its own bit of the save's sphere flags is clear, then places and shows it;
its talk entry sets the bit and starts the memory scene. The census that proves it runs over every event script with
the game (`native/ffx-unity-core/src/jecht_spheres.rs`): nine spheres on bits 0 to 8, 13 props in all, and no other
script touches the two flag bytes. **The tenth** (lane B485, jecht-sphere-ten) is the one the story gives at Macalania
Woods - Spring: `mcfr0300` (map 248) writes story 1442 and changes into the Spring's memory `mamm0300` (map 338), and
that scene's exit writes story 1450 and returns to map 248. No script sets a bit for it and none counts a viewing (the
game's own "all spheres" latch comes at 9), and the placed nine wait behind the same value (`story_progress` greater
than 1450). So `progress()` counts it by its story value: held once `story_progress` is 1450 or more (API 42 below).
The recording Auron shows on the S.S. Winno (`swin0200`, story 380 to 400) is not the tenth: it places no sphere and
sets no bit. The byte next to the flags (`0xa92`) is not a sphere's: Cid's ship's scripts use it as a flag of their own
(`cdsp0700` sets it, `cdsp0000` reads and clears it). The key item *Jecht's Sphere* (`0xa020`) is never granted by
a script: a save holds it exactly once a placed sphere was watched.

| Bit | Area | Event script | Map | x | y | z |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0 | Besaid | `bsvr0000` | 17 | -147.837 | -35.161 | -3.406 |
| 1 | Thunder Plains | `kami0000` | 140 | 62.4 | -10.5 | 403.0 |
| 2 | Moonflow | `genk0600` | 235 | 186.859 | 0 | 13.668 |
| 3 | Mi'ihen Highroad | `mihn0400` | 115 | 90.764 | 22.88 | -1572.276 |
| 4 | Luca | `lchb1300` | 72 | 13.903 | -0.297 | 26.407 |
| 5 | S.S. Liki | `slik0300` | 154 | 10.986 | 0 | -7.824 |
| 6 | Mt. Gagazet | `mtgz0100` | 244 | -454.19 | -191.164 | 637.502 |
| 7 | Macalania Woods - South | `mcfr0000` | 110 | 210.053 | 69.284 | 133.272 |
| 8 | Mushroom Rock Road | `kino0500` | 128 | 140.326 | -160.595 | 47.951 |
| the tenth | Macalania Woods - Spring | `mamm0300` (the story's: no bit, no prop) | 338 | - | - | - |

A completionist mod (B400) reads the save's sphere flags through `progress()` rather than the save block itself: its
count is `taken`/`total`, and `mask` says which bits are the placed spheres'. For a mod at API 42 or later the count is
of the ten and a fourth answer says whether the story's sphere is held (API 42 below). `here()` gives one room's
spheres; the table above says which room each is in.

### The bundled mod: Jecht Spheres

`StreamingAssets/mods/jecht-spheres` (`api = 42`, on by default) marks with a star every sphere the current room's
event script places and the game shows now, on the minimap and in the room map, labelled `Jecht Sphere n/10` (`n`: the
spheres the save holds, of the ten; the markers stay the nine placed ones). A sphere still to take stays on the minimap's rim when it lies beyond the edge, as a
chest does. A sphere the save holds stays on the map, dimmed, or leaves it, as *Settings › Mods › Jecht Spheres ›
Collected spheres* says (*Dimmed*, the default; *Hidden*); a dimmed one is drawn only while it is inside the minimap's
edge (an opened chest is not pinned either), and always in the room map. Every marker follows the game's own
*Minimap markers* setting: off hides them.

**The count** (lane B477; ten since lane B485). In every room the mod shows how many of the ten spheres the save
holds (`n/10`: the nine the rooms place and the one the story gives at Macalania Woods):

- a small window in the field's bottom left corner, folded to its title `Jecht Spheres: n/10`; a click on the title
  unfolds a bar and a line saying that Macalania Woods's sphere comes with the story, and that fold holds until the
  window is closed. It is **off by default**: *Settings › Mods › Jecht Spheres › Count window* turns it on, and the
  window's `[×]` turns that setting off again (`close_setting`, API 41), so the card shows Off and the window stays
  away until the setting is turned on once more. The row's key is `counter`; it was `count_window` while the window
  was on by default (up to 1.1.0), and a saved file from then is not read as a choice for the new key, so every
  player starts with the window off;
- a checklist of all ten (lane B485), found or not, named by area, in the order the story reaches them: in the mod's
  card under *Settings › Mods* (its `list` row, API 42 below) and in a window the Esc › Mods action
  `Jecht Spheres: n/10 found` opens over the Esc menu when confirmed (`[x]` closes it; a second confirm closes it
  too). With no game running both say so, instead of showing a list;
- a toast `Jecht Sphere n/10` when a sphere is taken: one more than the last read, after a room that showed a sphere
  still to take (the watch below, or the next room's load when the pickup's scene leaves the room). A save that holds
  more spheres is not a sphere taken, and the first read after the mod loads never toasts.

It runs on events: `map_loaded`, the first update after the mod loads or reloads, and a change of a setting. Each
time, once the room's script has been read, the count is read once (for the window, the Esc › Mods line, the toast
and the label of the markers; the checklist is drawn from that read and reads nothing itself). Two update handlers
exist only while they have something to wait for, and go when it
is over: while the room's script is still being read (one ask an update, 240 updates at most), and while the room
shows a sphere the save does not hold yet (one count read every 16 updates, so a sphere taken in the room is toasted
and dims or leaves the map at once). In every other room nothing runs on an update.

## API version 38

`api = 38` in `mod.toml` (lane B483, walk-model-mod). Everything in API 1 to 37 stays; a mod at `api = 37` or lower
sees neither `ffxu.field` nor the `leader_changed` event. (API 39 is lane B484's, save-editor-2.)

A mod can choose who the player walks as in the field: another party member, or one of their outfits, drawn on the
field leader. **Drawing only.** The game's leader, its scripts, its party and the save never change; the choice is a
mod's, and goes when the mod stops.

### Who you walk as (`ffxu.field`)

| Name | What it does |
| --- | --- |
| `ffxu.field.set_leader_model(id[, outfit])` | Chooses the member `id` (`"tidus"`, `"yuna"`, `"auron"`, `"wakka"`, `"lulu"`, `"kimahri"`, `"rikku"`; any case) and, optionally, one of their outfits (`ffxu.field.members()` lists them). `nil` or `"tidus"` puts the story's leader back. Returns `true`, or `false, why` for an unknown member or outfit (the last choice stays). An `id` or `outfit` that is neither a string nor `nil` throws. Strings are cut to 32 letters. Costs 4. |
| `ffxu.field.leader_model()` | A read-only `{ id, outfit, story_model, shown_model, status }`: the chosen member (`"tidus"`: no choice), the outfit (`""`: their own clothes), the model the game asks for on the leader (`"c001"`), the model drawn on it now, and why: `"off"` (no choice), `"shown"`, `"loading"` (the chosen model is being read; the story's stays until it is ready), `"story"` (a cutscene, or a leader who is not Tidus), `"battle"`, `"minigame"` (a mini-game swapped the leader's model: the chocobo), `"no-rig"` (no rig map for the model). Built once per change. Costs 2. |
| `ffxu.field.members()` | Read-only rows `{ id, name, outfits = { { id, name, needs_x2 } } }` in the party's order, Tidus first. Costs 8. |
| `ffxu.on("leader_changed", fn)` | `fn(shown_model, status)` when the model drawn on the leader, or the reason, changes; never for the state the mod loaded in. |

The outfits: Yuna's `wedding` (the wedding dress), Yuna's `x2-gunner` and Rikku's `x2-thief` (FFX-2 models; they need
`FFX2_Data.vbf` beside the game, and fall back to the member's own clothes without it, as an outfit that fails to load
does).

The rules:

- **Which leader.** Only a leader the game draws as Tidus (`c001`, or the cutscene model `c101`). A room whose leader
  is someone else (Yuna in the Via Purifico, the airship, blitzball players) keeps it.
- **When.** While the player has control, and through every interaction that takes it (a talk, a chest, a save
  sphere, a shop, a lift ride): the leader stays on its slot and plays the interaction, so the walker stays too.
  Only a story scene — the script directs the shot, with a camera cut or a screen fade that lasts while the player
  has no control — puts the story's Tidus back, half a second after it (a fade that merely ends is no scene), and
  control back brings the walker back. A room change keeps it, a walk-in without control too (lane B573: right
  after a walked exit, the leader is found by the character the player led in the room before, while it walks or
  runs; a scene that fades into another room, or the room after a battle, gets the story's Tidus); a walked exit's
  fade is no scene, nor is a new room's entry (its fade-in and camera cut); a cut or a lasting fade after the entry
  still is. Battles and blitzball always draw the game's own party. Mini-games are judged by the leader, not by the
  game's state (lane B573): a game that takes the leader over swaps its model (the chocobo in the Calm Lands and
  the Remiem race), so the game's own is drawn (status `"minigame"` while the game's clock runs a race, `"story"`
  while just riding); the Jecht Shot's raw-pad loop plays Tidus's kicks, so the story's Tidus is drawn whatever
  the player flag says (status `"minigame"`), from the loop's first update until the player has control again, so
  a loop that leaves and returns between kicks never flips the leader; the loops the player walks Tidus through
  (Sin's icicles, Gagazet's ring throw, the Macalania Temple patrol, the butterfly and cactuar hunts, the Bevelle
  conveyor, the Thunder Plains lightning dodge) keep the walker, control or not. The maps where the PC port's own
  speed booster stays off (the chase of Sin, Home's escape) swap no model either: the walker stays while the player
  walks Tidus there. A save load starts its room over: the story's Tidus is drawn there until the player is flagged
  in the loaded room. When the walker goes, it stays drawn until the story's Tidus is ready (a few frames at
  most), so the leader never vanishes.
- **Both looks and HD.** Classic draws the member's standard model. Remastered draws the HD one when *High-detail
  field models* is on (the wedding dress is HD in Remastered either way); the cutscene model `c101` takes the HD one.
- **Posed from the leader.** The chosen model is posed from the game's Tidus through the canonical rig (as costume
  swaps are), so it walks, runs and turns with the leader's motions, and its feet stand where Tidus's would.
- **One choice.** The last mod to call `set_leader_model` holds it; a stopped mod's choice goes with it.
- **Another mod may draw over it.** While one overrides the leader's model ([API 71](#api-version-71)), as the bundled
  Multiplayer mod does in a room, the choice is kept and not drawn. `set_leader_model` still answers `true` and changes what
  comes back afterwards, so do nothing about it. `leader_model().override` says who draws what instead.

Why not the game's own leader switch: each room's event script makes its leader in worker 0's first entry
(`SetModel`, `SetPartyIndex`, `SetPlayer`) and then asks for that character's own motion ids, its cutscenes animate it
by worker, and the party index is saved. Changing that model or party index would ask another character for motions
it lacks and could reach the save, so FFXU leaves it alone and changes only what is drawn.

### The bundled mod: Walking model

`StreamingAssets/mods/walk-model` (`api = 72`, off by default: turn it on in *Settings › Mods*). *Settings › Mods ›
Walking model › Walk as* chooses: *Story (Tidus)*, Yuna, her wedding dress or FFX-2 Gunner, Auron, Wakka, Lulu,
Kimahri, Rikku or her FFX-2 Thief, Seymour, Jecht, Braska, Yunalesca, Cid, Maester Kinoc or Botta (default Yuna). An Esc › Mods line `Walking as: Yuna` says who, and why not when the
story's leader is drawn for now (`(battle shows the game's own party)`, `(loading)`, ...). Turning the mod off puts
Tidus back. While another mod draws the leader the line says so: `Walking as: Yuna (Multiplayer chooses for now)`. It runs
only on a setting's change and on `leader_changed`: nothing each update.

## API version 39

`api = 39` in `mod.toml` (lane B484, save-editor-2: the party's and the aeons' attributes). Everything in API 1 to 37
stays; a mod at `api = 38` or lower sees none of the API 39 additions. (38 is lane B483's walk-model-mod.)

### Attributes, read-only

`ffxu.save.stats(chr)` and `ffxu.save.abilities(chr)` read the running game's save block the way `ffxu.save.party()`
does (API 26): a read-only table, `nil` with no game loaded. `chr` is 0..17: 0 Tidus, 1 Yuna, 2 Auron, 3 Kimahri,
4 Wakka, 5 Lulu, 6 Rikku, 7 Seymour's guest record, 8 Valefor, 9 Ifrit, 10 Ixion, 11 Shiva, 12 Bahamut, 13 Anima,
14 Yojimbo, 15 Cindy, 16 Sandy, 17 Mindy. Any other index throws.

| Call | What it returns |
| --- | --- |
| `ffxu.save.stats(chr)` | `{ name, aeon, joined, hp, mp, max_hp, max_mp, kills }` and the eight stats `strength`, `defense`, `magic`, `magic_defense`, `agility`, `luck`, `evasion`, `accuracy`, each as worn (with gear). `base_<stat>` is the same before gear: what an edit sets. `min_<stat>` is the least an edit takes (the sphere grid's, or Yuna's stats for an aeon); `base_max_hp`, `min_max_hp`, `base_max_mp`, `min_max_mp` are the same for the maximums; `limit_max_hp` and `limit_max_mp` are the most with what is worn (9,999 and 999, or 99,999 and 9,999 with Break HP / MP Limit). Party members also have `ap`, `total_ap`, `slv`, `slv_spent`, `next_ap`, `overdrive_mode` and `overdrive_modes`: 17 rows `{ mode, name, learned, learnable, required, left }` (`left` is what the counter still needs, `nil` when it does not count; a learned mode is `0`). Aeons have `nil` there: their values follow Yuna's. |
| `ffxu.save.abilities(chr)` | `{ name, aeon, joined, tabs }`: the game's own ability pages of the character (skill, special, black, white; an aeon's own), each `{ tab, learned, abilities }`, an ability `{ cmd, name, learned, starting, grid, can_forget, refuse }`. `starting` and `grid` mark the ones a character starts with and the sphere grid teaches: they cannot be forgotten, and `refuse` says why (else `nil`). |

### Editing them (cheat-gated)

Same gate, queue and answers as API 26's `ffxu.cheats.save_*`: refused while **Allow cheat mods** is off, in a battle,
a cutscene or a locked menu; the edit runs at the next frame boundary through the game's own routines, lands in the
running game and in its next in-game save, and anything the game cannot hold is refused with a toast that says why.
A call returns `true` once queued, or `nil, reason` when refused, and `done(result)` runs when the game has answered.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.save_set_stat(chr, stat, value[, done])` | `stat` is `hp`, `mp`, `max_hp`, `max_mp` or one of the eight stat names. HP and MP are the current values (HP 0 is refused: it would knock the character out; never above the maximum). A maximum or a stat is set before gear, then the game's `MsSetSaveParam` works out what is worn: 9,999 HP and 999 MP at most unless Break HP / MP Limit is worn, a stat 255 at most and 1 at least (Evasion may be 0), and never below what the sphere grid gives (an aeon: Yuna's stats). `result` has `stat`, `value`, `value_before`, `value_after`, `base_before`, `base_after`, `hp_before` / `hp_after`, `mp_*`, `max_hp_*`, `max_mp_*`, `changed`. The game's own record is what `MsSetSaveParam` works out for it, so an edit moves only the value it names and survives a save and an in-game load (the bonus is what was written, and the load works the same out of it). A record holding values the game would not work out keeps them: the edit moves that one value by what the game moved it and no other value changes. A developer save at boot is the game's own record too: the frame the developers' loader copies its save block in, the menus' load path's rebuild of the sphere grid's totals runs (lane B490; before it the value before gear read as the bonus alone until the first in-game load: developer save 108 read Strength 15 where the game holds 55, and 55 after an in-game load). An aeon's record is the game's afterwards (its values are Yuna's; her other aeons take her new values at the next load or battle's end). |
| `ffxu.cheats.save_set_ap(chr, ap[, done])` | A party member's AP (0..999,999,999). Raising goes through the game's `MsSaveAddAP`, so the total AP grows too, and never levels up: AP that would reach the next S.Lv is refused. `result` has `ap_before` / `ap_after`, `total_ap_*`, `slv_*`, `next_ap`, `changed`. |
| `ffxu.cheats.save_set_slv(chr, slv[, done])` | A party member's S.Lv (0..99). `result` has `slv_before`, `slv_after`, `slv_spent`, `ap`, `next_ap`, `changed`. |
| `ffxu.cheats.save_set_kills(chr, kills[, done])` | The kill counter (0..99,999,999) of any character or aeon. `result` has `kills_before`, `kills_after`, `changed`. |
| `ffxu.cheats.save_set_overdrive_mode(chr, mode, learned[, done])` | A party member learns or forgets Overdrive mode `mode` (0..16) the game's way (learning sets its counter to 0, forgetting back to what it needs). Refused for a mode the character never learns, starts with or is using, and for the last one learned. `result` has `mode`, `learned`, `learned_before`, `modes_before`, `modes_after`, `left_after`, `changed`. |
| `ffxu.cheats.save_set_overdrive_current(chr, mode[, done])` | Switches a party member's Overdrive mode to one it has learned. `result` has `mode`, `mode_before`, `mode_after`, `changed`. |
| `ffxu.cheats.save_set_learned(chr, cmd, learned[, done])` | A character or aeon learns or forgets ability `cmd` (0x3000..0x305f) through `MsSetSaveCommand`. Starting abilities, ones the sphere grid teaches and the last learned one of a page stay: refused. `result` has `cmd`, `name` (the ability's), `tab`, `learned`, `learned_before`, `learned_in_tab`, `changed`. |

Every `result` also has `chr`, `name`, `aeon`, `joined` and `ok`. A character who has not joined (an aeon not yet
obtained) and Seymour's record are never edited.

The bundled **Save Editor** mod's **Party & Aeons: Attributes** section is built on these calls (under "The bundled
mod: Save Editor").

Tests: EditMode `SaveEditorStatsTests` (the API 39 gate, read-only tables, the typed edit queue and its answers,
refusal toasts, the bundled mod's 8 sections) and `SaveEditorTests`; native rule tests in `save_editor/stats.rs`
(exact bytes for every write, the game's limits and floors, its refusals, the game's own routines on the developers'
saves). Live: `--selftest-save-editor-attributes --devsave=108 --mods` opens the window from Esc › Mods, steps a
stat, HP and a maximum, teaches an ability, forgets it and teaches it again (a developer save at boot is the game's
own record since lane B490, so nothing the sphere grid teaches can be forgotten: the check teaches its own first),
saves in game, reloads and checks that every edit stayed.

## API version 40

`api = 40` in `mod.toml` (lane B487, mod-authors). Everything in API 1 to 39 stays; a mod at `api = 39` or lower sees
no `ffxu.authors`. (API 39 is lane B484's.)

| Name | What it does |
| --- | --- |
| `ffxu.authors` | read-only array of strings: the names in `authors = [...]` plus `author = "..."` (once each, trimmed, at most 8 names; a name past 60 characters is cut and ends "…"); empty with neither key |

`author` and `authors` are read at any API and shown as "by A, B" after the version on the mod's card in Settings › Mods.
In a Lua mod's `mod.toml` a wrong type is an error (`authors = "A"` too: write `authors = ["A"]`, the form
ffx-rust's own parse accepts); a file-only mod ignores a bad value.

## API version 41

`api = 41` in `mod.toml` (lane B473, mods-requests-2). Everything in API 1 to 40 stays; a mod at `api = 40` or lower
sees neither table, cannot take the event, and a window of its that passes `close_setting` is made without it, as
before. (API 38 is lane B483's, walk-model-mod; 39 is lane B484's, save-editor-2.)

| Name | What it does |
| --- | --- |
| `ffxu.state.arena.monsters[1..139]` | read-only: the arena list's own monster per row (its number in the kernel's list, so row 32 is `m123`); empty until the list was read, 0 for a row without a monster |
| `ffxu.state.arena_region` | read-only: `known` (`false` until the room's encounters and the arena list were both read: the title, no save loaded, or a failed read; a town reads as `known` with `area` 0, so gate on `area` 2+ to tell a region room), `area` (the Area Conquest area, 2 to 14; 0 outside regions with arena fiends) and `fiends`, an array of `{ row = <the arena list's row, 0-based>, name = "Ragora" }` in the list's order: every arena fiend of the region the room is in |
| `ffxu.on("arena_region_changed", fn)` | `fn()`, with no arguments, when the region changed: another room (at once; `known` stays `false` until its encounters were read), the region found, or the arena's list read |
| `close_setting = "key"` in a window's table | The window's `[×]` turns that On/Off setting of the mod off, as Settings › Mods does (a field of the window's table). The key's shape is checked when the window is made; if it is not one of the mod's On/Off settings when the player clicks, the click closes the window and the log says so. |

How the region is found: FFXU reads the room's random encounters from the game's battle fields (the enemy editor's own
read: every monster of every formation with a weight, in every group with a rate), once per room entered, on a thread.
The room lies in the Area Conquest area of the lowest arena row among those monsters, and the region's fiends are that
area's whole list. A room whose random encounters hold no arena fiend (a town, a boss room, the Monster Arena) has
`known = true`, `area = 0` and no fiends. The answer of a room left before it came is dropped. The names are the
kernel's, in the player's text language (`m123` without them). The arena list's monsters are read from the running game
once a save is loaded; the list itself does not change, and the counts are API 13's `arena.captures`.

Nothing is read while no running mod asks for API 41, and then one read a room: no work on an update. The bundled
arena-helper's Arena window ([the bundled mod: Arena helper](#the-bundled-mod-arena-helper)) is a window on this; its Region counter names the
region under the minimap.

```lua
-- name the first fiend of the region the arena does not hold 10 of
local function next_one()
  local r, arena = ffxu.state.arena_region, ffxu.state.arena
  for _, f in ipairs(r.fiends) do
    if (arena.captures[f.row + 1] or 0) < arena.max then return f.name .. " " .. arena.captures[f.row + 1] .. "/" .. arena.max end
  end
end
ffxu.on("arena_region_changed", function() ffxu.ui.toast(next_one() or "this room's region is done") end)
```

## API version 42

`api = 42` in `mod.toml` (lane B485, jecht-sphere-ten). Everything in API 1 to 41 stays; a mod at `api = 41` or lower
sees none of the API 42 additions. (API 41 is lane B473's, mods-requests-2.) Two additions, both made for the bundled
Jecht Spheres mod, which now counts ten spheres.

### `ffxu.jecht_spheres.progress()`: ten spheres, and whether the story's is held

The game counts nine Jecht Spheres: the nine its rooms' event scripts place (API 37's census). The tenth is the one the
story gives at Macalania Woods - Spring. No script sets a bit for it, so it is held once the story passed that scene:
`story_progress` is 1450 or more, the value the scene's own exit writes. From API 42 `progress()` returns four values:

```lua
local taken, total, mask, tenth = ffxu.jecht_spheres.progress()
```

| Answer | Meaning |
| --- | --- |
| `taken` | How many of the **ten** spheres the save holds: the placed ones and the story's. |
| `total` | 10. |
| `mask` | As before: bit `n` is set when placed sphere `n` is held (the table under API 37). The story's sphere has no bit. |
| `tenth` | `true` once the save's story holds the tenth sphere, else `false`. A boolean, never a number. |

Without a game it is still `nil, why`. A mod at API 37 to 41 keeps what it was promised: `taken` counts the placed nine
alone, `total` is 9, and there is no fourth answer.

### `ffxu.ui.settings`: the `list` row

A fourth `kind`, `list` (after `bool`, `choice` and `int`): a read-only checklist in the mod's *Settings › Mods* card.
It holds no value, is not saved, and has no cursor row: nothing on it can be chosen.

```lua
{
  key = "spheres", label = "Jecht Spheres", kind = "list",
  summary = function() return "7 / 10" end, -- optional: a short text at the right of the label
  rows = function() -- the checklist
    return { { text = "Besaid", found = true }, { text = "Luca", found = false } }
  end,
  empty = "No game is running: there is nothing to count yet.",
}
```

| Field | Meaning |
| --- | --- |
| `rows` | A function; needed. It returns an array of at most 16 rows, each a table `{ text = "...", found = true }` (`found` is `true`, `false` or left out, which is not found), in the order they are drawn: a small box, filled when found, then the text, dimmed when not found. It returns `nil` when there is nothing to list. |
| `summary` | A function; optional. It returns one short line (32 characters at most), drawn at the right of the label. |
| `empty` | A string; optional. The line drawn when `rows()` returns `nil` or an empty array, so the card never shows an empty list. Say why there: the bundled mod's is "No game is running: there is nothing to count yet." |

`rows()` and `summary()` run like the mod's other handlers: under its event budget, and the same failures stop it. A
`rows()` that returns anything but a table of `{ text, found }` rows (or `nil`) stops the mod, and the card shows the
reason where the list would be. Both are called when the card makes the row, and again each time *Settings › Mods* syncs
its cards: when it opens, and whenever a mod's state or settings change on it (a mod is loaded, switched on or off, or
stops; a setting changes). The page does not poll a card that stays as it is, and the mod is asked again **only after
its own code ran since the last call**: a handler, a task's slice, a menu action, a setting's `on_change`, another
mod's `eval_condition` of its condition. So the list shows what the mod's code last made: keep what it needs in the
mod's own variables, as the bundled mod keeps its last `progress()` read. A list that must follow something which
changes without any of the mod's handlers running needs a handler for it (`update` runs once a game update). Keep the
work out of both: a mod with an `update` handler is asked at every sync.

`kind = "list"` in a mod below API 42 stops the mod when it loads: `ffxu.ui.settings: kind 'list' is mod API 42`.

### The settings file keeps only what the player set

`<data>/mod-settings/<id>.toml` (API 14) used to be written with every declared row's current value, so a row the player
never touched was written too, and a default a mod changed later never reached that player. With API 42's host the file
holds only the rows the player set (and those an older file already held); every other row keeps the mod's default.
This is the host's doing and applies to every mod, whatever its `api`. When a default must reach everyone, change the
row's `key` too, as the count window of the bundled Jecht Spheres mod did (`count_window`, on by default, became
`counter`, off).

## API version 43

`api = 43` in `mod.toml` (lane B499, save-editor-3: the save's equipment and its auto-abilities). Everything in API 1
to 42 stays; a mod at `api = 42` or lower sees none of the API 43 additions. (API 42 is lane B485's
jecht-sphere-ten.)

### The save's gear, read-only

`ffxu.save.gear()` reads the running game's equipment table the way `ffxu.save.stats(chr)` does (API 39): a read-only
table, `nil` with no game loaded.

| Call | What it returns |
| --- | --- |
| `ffxu.save.gear()` | `{ capacity, used, gear }`: `capacity` is 200 (the save's equipment table), `used` how many slots hold a piece, `gear` one read-only row per piece in use in the game's order, each `{ slot, name_record, name, owner, armor, equipped_by, slots, used, abilities }`. `name` is the game's own name for the piece (the same lookup the equipment UI makes, in the player's language), `owner` who the piece belongs to, `armor` whether it is armour (else a weapon), `equipped_by` the character wearing it or `nil`, `slots` the piece's ability slot count (1..4), `used` how many of them hold an auto-ability, `abilities` the four auto-ability ids (an empty slot is `0` or `0x00ff`). It also has `valid_ability_ids`: `{ weapon, armor }`, the auto-abilities the game's customize list offers for each type — the only ids `save_set_gear_ability` accepts — and `ability_names`: each worn or valid auto-ability id mapped to the game's name of it (auto-ability ids are 0x8000-based kernel text ids, which `ffxu.data.item_name` does not take). |

### Editing them (cheat-gated)

Same gate, queue and answers as API 26's `ffxu.cheats.save_*`: refused while **Allow cheat mods** is off, in a battle,
a cutscene or a locked menu; the edit runs at the next frame boundary through the game's own save block, lands in the
running game and in its next in-game save, and anything the game cannot hold is refused with a toast that says why.
A call returns `true` once queued, or `nil, reason` when refused, and `done(result)` runs when the game has answered.
The native side owns every rule (`save_editor/gear.rs`).

| Call | What it does |
| --- | --- |
| `ffxu.cheats.save_set_gear_ability(slot, index, ability[, done])` | Puts auto-ability `ability` (0x8000..0x8fff, from `valid_ability_ids` for the piece's type) into ability slot `index` (1..4) of equipment slot `slot` (0..199). Refused for an empty equipment slot, an id the type does not take, an id the piece already holds in another ability slot (the game's customize list marks it taken), or an `index` beyond the piece's slot count. An edit to a piece a character wears rebuilds that wearer's derived stats the game's way (`MsSetSaveParam`), so they change at once. `result` has `slot`, `name_record` (the game's name lookup), `index`, `ability_before`, `ability_after`, `changed`, `wearers`, `rebuilt`. |
| `ffxu.cheats.save_clear_gear_ability(slot, index[, done])` | Empties ability slot `index` of equipment slot `slot`. Refused for an empty equipment slot or an `index` beyond the piece's slot count; clearing an empty ability slot changes nothing (`changed` false). `result` has `slot`, `name_record`, `index`, `changed`, `wearers`, `rebuilt`. |
| `ffxu.cheats.save_set_gear_slots(slot, slots[, done])` | Sets the piece's ability slot count to `slots` (1..4), never fewer than the auto-abilities it holds (the game's own rule) and never below its last filled ability slot (a Clear empties its slot in place, so an ability can sit past an empty one). `result` has `slot`, `name_record`, `slots_before`, `slots_after`, `used`, `changed`, `wearers`, `rebuilt`. |

No piece is created or deleted: the gear edits change what is already in the save, exact bytes at a time.

The bundled **Save Editor** mod's **Equipment & Auto-Abilities** section is built on these calls (under "The bundled
mod: Save Editor").

Tests: EditMode `SaveEditorGearTests` (the API 43 gate, the read-only gear tables, the typed edit queue and its
answers, refusal toasts, the bundled mod's gear section and window) and `SaveEditorTests`; native rule tests in
`save_editor/gear.rs` (every write's exact bytes, the type's valid list from the game's kaizou table, slot-count and
empty-slot refusals, the wearer rebuild on the developers' saves). Live:
`--selftest-save-editor-gear --devsave=108 --mods` opens the window from Esc › Mods, lists the save's gear, adds a
valid weapon auto-ability to Tidus's equipped weapon (the first the native rules let in; weapon abilities never move
field stats), saves in game, reloads and checks that the ability, the name record and the wearer's stats stayed.

## Live reload

A file watcher notes a change to any file in a mod's folder (the player's and the bundled one); a poll of each mod folder every 2 s stands behind it,
for when Linux's inotify watches run out. A quarter of a second after the last change (editors save in steps), at the
start of the next frame, that mod alone is reloaded:

- **gone**: its handlers, its panel and windows, its key binds, its pause hold, its Lua state (globals, upvalues,
  required modules);
- **kept**: `ffxu.store` (API 2); nothing else of its Lua state;
- **read again**: `mod.toml`, `settings.toml` and every script; a mod that failed gets another try;
- **other mods** are not touched. A new folder loads; a deleted one is unloaded.

A reload never happens inside a call: changes are noted on the watcher's thread and applied on the main thread
between frames.

## Examples

The repo's `samples/mods/` holds four; they are not shipped into the data folder. Copy a folder into `<data>/mods/`
to try it.

- `hello-ffxu`: a panel with the map's name, each party member's HP and the game speed, redrawn when it changes (API 1).
- `battle-log`: a toast at each battle's start and end, the end with its length and the party's HP (API 1).
- `widgets`: a window with every API 2 element, plus HP bars following each party member in battle (API 2).
- `anim-wave`: an original wave clip in place of Tidus's field idle and walk, on the person stand-in (API 6).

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

- EditMode `ModdingTests` (`ModdingApi41Tests.cs`, API 41, lane B473): the room's monsters from the battle fields'
  JSON, the region as its area's rows, the arena list's monsters read once, the room's region (one read a room, a late
  answer dropped, a failed read, nothing at the title, off), the Lua tables (read-only, absent at API 40), the event's
  gate, and the bundled Capture helper's region window (off by default, on with its setting, the counts follow a
  capture, it hides outside such regions, its `[×]` turns the setting off and it stays away until the setting is on
  again); `close_setting` (the key's shape, a window without a `[×]`, ignored at API 40, a key that is no On/Off
  setting is logged, and a click on a real `[×]` turns the setting off).
- EditMode `ModdingTests` (`ModdingApi35Tests.cs`) & `ModOutputViewTests` (API 35, lane B422): API 34 isolation; the
  table's columns (left, centre, right, a width), numbers right, bars, a cell's and a row's colour, a muted row, and
  0 B over 30 idle frames; the `[×]` closes the window and runs `on_close`; a remembered window reopens where the
  player left it, inside the screen; a drag past the screen keeps the window in it; `pc_menu` windows over the Esc menu
  alone; `ffxu.party.progress` (nil with no game, read-only, `party_changed` on a change only); checkbox rows; a
  toast's whole text. The Mods page's output box: a long result whole (never cut with "…"), the newest last, the last
  8 kept, Clear, the error colour, only on the mod's own page. Native `cheats::grant_ap_sphere_list_matches_the_kernel`
  counts the mod's rows (10 beside the sphere rows). Live: `--selftest-mod-actions` opens the window from its checkbox,
  reads it again after a grant, drags it, and closes and reopens it in place.
- EditMode `ModdingTests` (`ModdingApi38Tests.cs`) and `WalkModelTests` (API 38, lane B483): API 37 isolation and a
  read-only `ffxu.field`; `set_leader_model` chooses a member and outfit (any case) and refuses unknown ones with the
  reason, keeping the last; arguments of the wrong type throw; `members()` lists every member and outfit;
  `leader_changed` fires once a change and never for the start state; a stopped mod's choice goes. The rules: each
  member's model on Tidus, HD in Remastered only with the setting (and on `c101` always), outfits and their fallbacks,
  only `c001`/`c101` swapped, pool keys built once, the gate (control, a scripted scene, a room change, battle, the lightning dodge).
  The bundled mod: off by default, its row's default and choices, the Esc › Mods line and its reason, Story and
  turning it off put Tidus back. Live: `--selftest-walk-model`. Lane B541: a scene is a camera cut or a fade
  without control (15 game updates); talks, chests, save spheres and shops keep the walker. Live: `census`, `sphere`.
- EditMode `ModdingTests` (`ModdingApi37Tests.cs`, `JechtSphereCountTests.cs`) and native `jecht_spheres` tests
  (API 37, lane B436; the count, lane B477): API 36 isolation; `set` (a replace, each icon, a named and a `#rrggbb`
  colour, the size clamp, `done`), `list` rows (read-only, kept until a marker changes), `remove`, `clear`; 18
  refusals with nothing kept; each mod's markers its own, the map draws only the room's, and they go when the mod
  stops; 16 a mod and 64 over every mod; `here()` and `progress()` with rows, `reading`, `none` and no game; the
  bundled mod: the star, its label, Dimmed and Hidden, the count window and the Esc › Mods line in every room from
  one read a room load, the toast when a sphere is taken (in its room, or when the pickup's scene leaves the room)
  and none for a save that holds more spheres, the setting that shows and hides the window and the fold that holds,
  the count read every 16 updates only while the room has a sphere to take, the read's retry and its limit of 240
  updates, and no handler left in any other room. Native: the nine spheres are placed by their rooms' scripts (13
  props, no other touch of the flag bytes), the memory scenes count the viewings, the developers' saves agree with
  the scripts, and the flag read counts the placed bits only.
- EditMode `ModdingTests` (`JechtSphereCountTests.cs`, `ModdingApi42Tests.cs`) and native `jecht_spheres` tests (API
  42, lane B485): the tenth sphere is held once the story is 1450 or more (the script's own gate value; the 110
  developer saves); `progress()` from API 42 (`taken` of ten, the mask's nine bits, the fourth answer) and as API 37
  to 41 promised it; the `list` row (rows, summary, the empty line; refused below API 42); the settings file keeps
  only what the player set. The bundled mod: `n/10` with no S.S. Winno wording, the checklist of ten by area in the
  card and in the window over the Esc menu (or the line that says there is no game), the count window off until the
  player turns it on, and its `[×]` turning that setting off.
- EditMode `ModdingTests` (`ModdingApi33Tests.cs`) & `AutoSaleMarksTests` (API 33, lane B449 and its review): API 32
  isolation; `set`, `remembered`, `remember`, `forget`, and the calls that throw; a mark set inside an
  `equip_mark_changed` handler is announced next frame and never lost, and a handler that answers every event with a
  mark makes one event a frame; `set` needs a loaded save. The remembered list's rule (one piece unmarked or made a
  favourite takes its kind off; a sale keeps it); what the watch takes for an arrival (a free slot; the results gear
  exchange, never a piece customized, renamed, unlearned or moved where it lies; nothing compared under a load, a room
  change or the title; a whole table replaced); 0 B a frame; the marks file (the step up from version 1, a corrupt or newer
  file, marks and list each save's own). Native `equipment_table`: what moves the stamp, nothing kept until asked,
  and the cost of an update with nothing changed.
- EditMode `AbilitiesUnlearnTests` & native `ability_curator` tests (API 30, lane B431): API 29 isolation; read-only
  `ffxu.abilities` tables (nil with no game, names from the game's text); the cheat gate (no request reaches the game
  while cheats are off); ticket queueing, callback, toast and the short refusal; `keep_unlearned` validation and push;
  `page_action` registration, `CheckAbility` with the rules' reason and `RunPageAction`; the bundled `ability-curator`
  manifest and its per-character "Learn again" rows; the page's action button (greyed when refused or with cheats off,
  arms on the first press, runs on the second, lapses with time or a row change); the rebindable key (Z, pad West). Native:
  every refusal class, the game state gate, the typed edit through `MsSetSaveCommand`, the re-grant after a load and
  the kept set clearing it again outside battle.
- Native `autobattle` tests & EditMode `SmartAutobattleTests` (API 31, lane B432): native hook attachment to ported
  battle pad table entries, `"FXAB"` header/enemies/CTB/commands/reserve round-trip, fallback equivalence to ported
  vanilla auto-battle (`TOBtlGetMainPad` + `TOBtlGetTargetPad`), custom command submenu/target picking, party swap via
  Change window, single-choice-per-turn guard and instant F4-off handover; API 30 isolation, `ffxu.autobattle` takeover
  exclusivity, `ffxu.files` traversal/extension/size sandboxing, draggable windows in Remastered & Classic looks,
  bundled `smart-autobattle` default rules (Rikku Mug, Wakka flyers, Auron armored, all-off vanilla fallback, all four
  Treasure Chest `m211` rules, `turn == N` scripts and `custom:<name>` hooks, JSONL logging, 0 B/frame idle); and
  `--selftest-smart-autobattle=defaults|fallback-vanilla|fallback-mod|f4off|chest|modoff|loadmid|pausekey` live developer-save
  verification (lane B569: `pausekey` checks the panel names the pause key the mod was given, and that the real key pauses
  and resumes in battle).
- EditMode `CaptureFloatTests` & `ModHudFloatWordTests` (API 32, lane B412): API 31 isolation, `ffxu.float_word`
  arguments (defaults, clamps, colours, 16 refusals that stop the mod), the queue's limits and what clears it, the
  bundled capture-helper's word (a capture, a plain kill, a full row, the last capture of a row, two of a kind,
  the battle's end, its setting); the word over the middle of its battler, following it, holding its place, its
  rise, two words at once, its three ways of ending, what each style draws, the layout and the timing, the word
  counts and the HUD view's life (nothing drawn without a word; a group or a badge that arrives keeps the view), and
  0 B over 120 idle frames and 120 frames while a word plays; a word over a battler that left the screen within the
  last second starts where the battler was last drawn, and is dropped after that (lane B452, through the runtime's
  lookup and its `LastDrawnHeads`); the kept place answers for the fiend drawn there and for no other kind listed
  under its number since, and not after a new battle begins or the room changes (its review; since lane B478 a place outlives its battle's end); the
  capture-helper's word for a kind at 10 or more (never: such a row has no badge to count). Live: `--selftest-capture-helper ... --capture-kill`
  (one capture kill against the arena's counts; see `dev-tools.md`).
- EditMode, lane B478 (captured-last-fiend): the battle's last capture is worded when its death and the battle's end
  reach the mod in one read, and an uncaptured last fiend gets no word (`CaptureFloatTests`); a word is taken from
  `battle_end` until the next battle begins or every mod is unloaded; a word plays to the end of its time after
  its battle, with the mod HUD just over the results' backdrop (only the words are drawn while it is there: a
  mod's field HUD stays under the results) and back under the game's UI tier after it; a word and its kept place
  are not cut by a long frame (`ModHudFloatWordTests`, `UiOrderTests`). Live: `--capture-kill-all` in a
  one-fiend battle at ×1 and ×4 (see `dev-tools.md`).
- EditMode `ModdingTests` (API 29, `ModdingApi16Tests.cs`, lane B415): `ffxu.data.item_name` (the host's item-name
  lookup's text, `nil` with a reason for an id out of range, an item with no name or a host without names, absent
  from an API 28 mod), and the bundled grant-ap: its labels come from that lookup (no names: `item 0x2046 ×1`; names
  given: on the buttons, the rows and the descriptions; the rows are built again only when a name differs), every
  sphere of the item table granted at ×1 and ×99, and the rows split by label width on the real Lua (two 30-character
  names share a row and three do not; the width is counted in UTF-16 code units, as the host counts it; a name too
  long for a row of its own is cut once, alone; the rows there is no longer room for are removed).
  `ModActionsViewTests`: the selected row is scrolled fully into view after an expand. Native `cheats` test
  `grant_ap_sphere_list_matches_the_kernel`: the mod's 30 sphere IDs, read from its `main.lua`, against the game's
  kernel item table; that the mod writes none of the game's names; and that in every language the game folder has,
  each sphere's name fits on its button and in the descriptions, and the rows the mod builds from those names fit
  their label and the host's 32 entries a mod may add.
- EditMode `SaveEditorTests` & native `save_editor` tests (API 26, lane B416): API 25 isolation for `ffxu.save`,
  `ffxu.cheats.save_*`, and `ffxu.menu.section` `opts.cheats`; read-only party/Omega snapshots (nil with no game);
  cheat gate, ticket queueing, callback, toast width, and `ModActionsView` cheats-off collapsed/greyed section locking
  that unlocks on toggle; bundled `save-editor` manifest (`enabled = false`, `cheats = true`), 6 sections, and 0 B/frame
  between events; native rule tests for party `can_join` (`MsSetSavePlyJoin`), front/reserve swaps
  (`MsExchangeSaveParty`), `IN_PARTY` left-compaction, `TkMenuRefreshPartyList`, Kimahri's 12 Ronso Rages
  (`g_SaveSharedCommands` `+0x3d6d..+0x3d6e`, starting-Rage lock refusal, `st_number.bin` census), Omega Ruins chest
  bit writes & 4-cluster minigame reset, safety-gate refusals, and shipped VBF `omeg0000.ebp` / `omeg0100.ebp` chest
  census; `--selftest-save-editor --devsave=108 --mods` verifies live cheats-off/on section locking, Triangle menu
  party update, Kimahri Ronso Rage unlock -> save/reload -> battle Overdrive list -> lock, and Omega Ruins minigame +
  fixed chest open/reset/reload and save+reload persistence.
- EditMode `SaveEditorGearTests` & native `save_editor::gear` tests (API 43, lane B499): API 42 isolation for
  `ffxu.save.gear` and the three gear cheats (an older mod sees none); the read-only gear tables (nil with no game,
  rows with the game's own names, `equipped_by` `nil` or a character, `valid_ability_ids`); the typed edit queue and
  its answers (set/clear/slot-count `done` callbacks and toasts, bad arguments refused); the native refusals and their
  short toasts (an id the type does not take, a slot beyond the piece's count, a slot count below the abilities
  present); the bundled mod's gear section locked while cheat mods are off and its gear window's list and edit views
  (cards, ability-slot tabs, Clear, valid-ability cards, the slot-count strip); native rule tests for the kaizou
  table's valid lists, every write's exact bytes, and the wearer's stat rebuild (`MsSetSaveParam`) on the developers'
  saves; `--selftest-save-editor-gear --devsave=108 --mods` verifies the gear list, a valid weapon auto-ability added
  to Tidus's equipped weapon with the wearer's stats moving, and save+reload persistence.
- EditMode `OverheadBadgeTests` & `ModdingTests` (API 20, `OverheadBadgeTests.cs`): 104-byte FXBV parsing (`doom_counter`,
  `doom_counter_init`, `status_counters[13]`) and 88-byte fallback, Doom badge value matching the game counter across
  ticks in Remastered and Classic (bare pulsing digits only), finite turn-counted statuses in Remastered only (skipping
  `0xff` permanent and hit-absorbed Nul-elementals), zero-overlap badge row layout across 10 badges / narrow 4:3–21:9
  screens / UI scales, HUD and multi-fiend `TopReserve` clearance, smoothed head anchor jitter elimination & camera-cut
  snap, API 19 isolation & API 20 Lua validation, bundled `capture-helper` + `ronso-hint` + built-in ordering, and 0 B/frame
  steady-state allocation; `--selftest-overhead-badges` on `--devsave=82 --battle=57,0,1` verifies live Calm Lands
  Capture + Ronso + Doom tick, Remastered & Classic looks, jitter before/after, and 3-enemy battle cost.
- EditMode `PrimerScanTests` & `ModdingTests` (API 18, `ModdingApi18Tests.cs`): the primer bits decoded from a save
  file (none, some, all, only the 26 letter bits), the scan's union over both books, the autosaves and the quick saves
  at slots 200, 250, 472 and 1000 (newest first, the save holding the most, which saves hold each primer, one read a
  save, a full-size file with a bad check word skipped), `ffxu.primers.known/list/scan/last` (read-only cached tables, the `primers_scanned` event and callback, no
  game), `ffxu.cheats.learn_primers` (`"scanned"`, `"all"`, numbers, tables, cheat gates, no game, battle, one
  log/toast per grant, callback, the game thread's refusal, the waiting cap), `show = "sphere"` and
  `ffxu.state.compilation_sphere` (API 17 isolation, only sphere windows on that screen, the layer's place), and the
  bundled `primer-helper` (window, scan, rows, refusals, both learn buttons, nothing allocated between events);
  `FFXU_PRIMER_SCAN_DIR=<folder of developer saves>` adds the scan's time on them.
- EditMode `ModdingTests` (API 27, `ModdingApi27Tests.cs`, lane B399): `ffxu.places.name` (API 26 isolation, the
  game's name, "" for none, kept per mod and asked again when the language changes, bad indices, no game, no service,
  the 256-name cap, read-only), `on_fold` (called with the new state on each title click, not for an API 26 mod, a
  non-function refused), and the bundled `primer-helper` guide: `guide.lua`'s 26 primers once each in order with their
  numerals and known regions, the four missable ones; the grouping for primers I and II known (Known 2/26, the first 8
  regions in story order with counts, the rest as one line, a click opening one region's spots right under its row
  with the later regions after them (a click there opens one too), another closing it, an
  Esc › Mods row opening a region beyond the 8, a region gone when learnt, one line at 26/26, a place without a name);
  and the NavMap (map 382) window: field only, folded by default, the player's unfold kept across leaving and coming
  back, Esc › Mods folding it, left of the Airship Helper's window with a gap and clear of the game's list at 16:9 and
  21:9.
- EditMode `ModdingTests` (`ModdingCheatToastTests.cs`): a pickup feed in a laid-out panel measures every Primer
  Helper toast and every cheat's refusal (before the grant is queued and when the game thread says no): the toast is
  the mod's name and the reason first, every reason the host and the game can give is said short and shows whole
  after a bundled mod's name, the host's width estimate is never under what the row draws, and a long name or
  reason is cut with an ellipsis and never runs past the row; a count is its button's own. `PickupFeedTests` pins
  the row's one line (380 px, overflow hidden, an ellipsis).
- EditMode `ModdingTests` (`ModdingToastFitTests.cs`, lane B379): a mod's own `ffxu.ui.toast` text, a stopped mod, a
  refused clip registration and a cheat's answer are each cut to the pickup feed's row at a word's end and fit it as the
  feed's own font draws it; every toast comes through the host's one cut (read from the sources); the regular width
  table is never under what the row draws; and the bundled mods' toast texts fit the row or are listed with how they
  read cut. The review adds: the bold table held to the row's font character by character and on words (never under, not
  far over); 300 cut toasts, bold and regular, no wider than the row as its font draws them; the Esc menu's Mods page
  note showing the whole toast through `ModRuntime` and `Ui`; tags in a toast drawn as written; a name wider than the
  row; a toast that begins with a line break; and a sign never halved at the 120.
- Native `cheats` tests: the maps with no game are one list (`NO_GAME_MAPS`: before the game starts, the title, the
  opening and the attract movie, by `map_jump`'s names) that every gate and reader asks.
- EditMode `ModdingTests` (API 17, `ModdingApi17Tests.cs`): `ffxu.airship.destinations()` (read-only, no cheat gate,
  live found state, Search coordinates and Password entries, nil when no game loaded), `ffxu.cheats.unlock_airship`
  (single id/bit, batch, `"all"`, story/superboss bit rejection, cheat gates, one log/toast per grant, callback,
  native refusal), `show = "password"` and `ffxu.state.password_entry` (API 16 isolation, `ModWindowVisibility` showing
  beside airship password screen only and never during character/aeon rename), `AirshipDestinationText.ExtractLocatedName`,
  and bundled `airship-helper` visibility, gating, password toggle, and unlock checks; native `cheats` tests verify
  `SaveData + 0xc81` (`v3`) and `SaveData + 0x451..0x452` (`v5`) writes, story/visited bit preservation, safety gate
  refusals, and `hiku2100.ebp` script variable offsets; `--selftest-airship-helper` on `--devsave=108` verifies the
  live helper window, cheat-off refusal, unlock one, unlock all, password screen helper, and flying to an unlocked
  destination.
- EditMode `ModdingTests` (API 16, `ModdingApi16Tests.cs`) & `ModActionsViewTests`: `ffxu.menu.section`, `ffxu.menu.row`,
  sectioned `ffxu.menu.action`, `ffxu.menu.remove` on sections/rows, `ffxu.cheats.grant_item` (single item, sphere aliases,
  batch list, `{item, amount}` pairs, gates, refusal, callback, summary, API 15 isolation), collapsible section folding
  (click, Enter, Left/Right, persisted across republish), inline button navigation (Left/Right, Enter, click, hover
  description), button-aware filter flattening (including collapsed sections), and bundled `grant-ap` load & action checks.
- Native `cheats` tests (`tools/native.sh test cheats`): AP and item-grant rules (`MsSaveItemUse`, cap at 99, partial
  stack, full inventory refusal, request bounds, gate).
- EditMode `ModHostApi15OverkillTests` (API 15, `ModHostApi15OverkillTests.cs`): 88-byte FXBV parsing (overkill
  threshold/left, `SensorHidden` bit, `BitScan`, and 80-byte backward compatibility), a Lua test mod reading all API 15
  fields across unrevealed / Sensor / Scan / overkill / `NO_OVERKILL` transitions, API 14 isolation and read-only
  enforcement, and 0-allocation steady frames (`AllocCounter`) with head-motion parity against API 14.
- EditMode `ModdingTests` (API 12, `ModdingApi12Tests.cs`): `ffxu.menu.action` (add, replace, run, its argument checks
  and its cap), `ffxu.menu.remove`, a failing action, `ffxu.cheats.grant_ap` refused without `cheats = true`, refused
  with Allow cheat mods off (one log line, one toast, nothing sent), queued with both and answered (callback, log, toast),
  `who`/`amount`/waiting checks, the game's own refusal, `ffxu.cheats.members()`, the `cheats` manifest key, and the
  Mods page's list (grouping, order, filter); `ModActionsViewTests`: the Esc Mods row (before Quit, off without actions),
  one mod straight to its actions, 30 mods × 10 actions grouped with wrapping and Back, the filter across mods, a
  republish while open, Settings › Mods' two rows and its way to the same page, and the shut page doing nothing.
- Native `cheats` tests (`tools/native.sh test cheats`): the AP rule (a step pays at most the next level, the cut at 98,
  the rest dropped at 99, "next"), the gate's refusals and the result JSON.
- EditMode `BattleInfoTests`: API 11's `statuses`, `limit_bar`, `limit` and `limit_max` (read-only, absent from API 10
  mods, no more allocations a frame than an API 10 mod while the heads move), the encounters mod's Overdrive-only
  window and its HP bars hidden off screen.
- EditMode `ModdingTests`: API 13's `ffxu.state.arena` and `ffxu.state.capture` (read-only, absent from API 12
  mods), `ffxu.area_progress` (the at-least-once rule), `arena_id`/`captures` on enemies, `captures_changed`,
  `CaptureTracker`, and the bundled `capture-helper` mod's rules (off by default, no label without a Capture weapon,
  none at 10 or on non-arena enemies); native `capture` tests read the arena list, captures, the battle/field party's
  weapons and each enemy's arena fiend from a fake memory. API 10's `ffxu.state.kimahri` (`joined`, `in_battle`, `rages`, read-only), `ronso_rage` on
  `battlers`/`enemies` (nil on non-teachers, party and API 9 mods), `rage_learnt` and `enemies_changed` events, `bare`
  windows, `RonsoTracker`, and the bundled `ronso-hint` mod's rules; API 9's `ffxu.state.lightning`, `lightning` event,
  `under_minimap` anchor and `lightning-dodges`; API 8's `ffxu.menus.extra()` (the Aeons and Customize fields, read-only, nil while
  shut, absent from API 7 mods); API 7's `ffxu.blitz` (the match and team-menu fields, read-only, nil outside, absent
  from API 6 mods); API 6's `ffxu.anim` (registration and clearing, every refusal with its overlay error, a
  link out of the folder, another mod's motion, a reload that clears first and swaps the clip, rig and socket reads,
  the motion fields and event, absence from API 5 mods); `ClipOverrideTests`: the registry, the sampler's stretch
  and loop, the hokan weights, cuts, the fixed blend at ×4, the batch's clip layer on the stand-in (Classic
  bit-equal, a fade-out without a jump); API 5's `ffxu.fire` reads, bounded tuning, unload reset, and absence from API 4 mods; API 4's reads (read-only, charged, absent from API 3 mods); API 2's windows (every element, the spec checks, changed-only marks, clicks), the UI budget,
  images inside the folder, the store across reloads, its cap and its file, key binds and their refusals, the battlers
  (read-only, unscanned enemies hidden), API 2's events, bundled mods, an API 1 mod without API 2; and API 1's: the TOML
  subset, `mod.toml` (good, each missing field, a wrong api), the sandbox (each
  blocked library absent, a loop stopped within its budget, read-only state, `require` inside the folder), the
  order of handlers, events' arguments, reload without leaked handlers, an error stopping only its mod, the switch.
- `--selftest-mods=samples/mods --devsave=7` (docs/dev-tools.md): the samples and the bundled Encounter counter on the
  game, with a live edit of the counter's `main.lua` that keeps its store.
- `--selftest-ronso-hint=teach|no-teach|unjoined|cost` (docs/dev-tools.md): the bundled Ronso Rage hint mod on live
  developer-save battles (icon over teaching enemy, Lancet learning removes it, non-teaching enemy and pre-Kimahri
  save show no icon, and battle A/B/A/B cost).
- `--selftest-capture-helper=capture|no-capture` (docs/dev-tools.md): the bundled capture helper on live developer-save
  battles (labels exactly over the arena fiends under 10 with a Capture weapon given for the check, none without one,
  and battle A/B/A/B cost).
## API version 46

Lane B516 (magic-urn-helper): the Magic Urn battles' live pick and outcome, read from the game's own battle scripts'
shared storage. API 46 is B516's (43–45 belong to other lanes on ffxu-dev). It is a mod API addition because the rule
depends on a live per-battle value the game rolls at random: guessing it would be wrong four times in five, so FFXU
reads the same memory the game's own hit scripts read.

`ffxu.state.magic_urn` (read-only; absent, `nil`, below API 46): `{ known, scene, pick, outcome, hit_mask }`.

- `known`: `true` only in a Magic Urn battle — the urn formations `nagi05_06` (scene `0x01AE0006`, 28180486) and
  `nagi05_50` (scene `0x01AE0032`, 28180530) — once its shared storage was read. `false` in every other battle (Evrae's
  airship fight `hiku15_00` and Evrae Altana `stbv00_*` included), in the field, and before the battle's storage is set
  up. Nothing is read while no running mod asks for API 46, and only in battle in the urn formations.
- `scene`: `MsGetBattleScene` (`field << 16 | formation`), 0 outside an urn battle.
- `pick`: the battle's trap index, `0..4`. The urn at slot `20 + pick` (battle slots 20..24: slot 20 is `m202`, the
  real Magic Urn; 21..24 are `m255` copies) is the guaranteed Wrong! trap on its first hit. `m202`'s handler `e2` rolls
  `Random16() % 5` once per battle on the real urn's own turn (shared storage 1 at `+0x24`, `ATEL_WORKS + 0x24`), so
  before that roll this may still hold the prior value; the game's own hit scripts read the same memory, so mirroring
  it live is always right.
- `outcome`: the transient outcome at shared storage 1 `+0x28`: 100 at rest, `0..7` a Bingo! prize, 8 Wrong!.
- `hit_mask`: bits 0..4; bit `k` set means urn slot `20 + k` was already hit this battle. A second hit on an
  already-hit urn is always Wrong! (m202 `e3` `l28` on latch `v4` = storage3 `+0x10`; m255 `e3` `l28` on latch
  `v8` = storage3 `+0xc`), so a latched urn is spent. Read live per urn, each latch from the one worker of the urn
  that owns it (m202's worker 1, each m255's worker 0), exactly as `AtelGetRealVarAdrs` resolves storage 3; 0
  outside an urn battle. (B522 review: both workers of an urn carry its slot byte, but the other one has no
  private data, so its slice pointer is the next worker's, or the end of the area for the last urn. Read there,
  slot 24 counted as hit from the start of every battle.)

The event `magic_urn` (`ffxu.on("magic_urn", fn)`) fires only when `known`, `scene`, `pick`, `outcome` or `hit_mask`
changed, so the RIGHT badge is pure event: it costs nothing per update. The TARGET badge has no event (nothing
fires when the cursor moves), so the bundled mod polls `targeted` on `update`, but only while an urn battle runs:
it registers that handler when it first sees the fight and removes it when the fight ends, so on the field and in
every other battle the mod runs no Lua per update. Inside the fight the poll is five fixed row reads, no loop and
no call: about 23 GC blocks per update in this host, where each Lua value a table read produces is a heap
object (the lane's scan of the enemy list cost 68, on every update of the whole game). Zero would need an event
for the cursor, which the API does not have.
EditMode `BundledMagicUrnHelperTargetPollOnlyRunsInAnUrnBattleAndStaysSmall` holds both halves. A mod below API
46 cannot see the table
(`ffxu.state.magic_urn` is `nil`) and `ffxu.on("magic_urn", ...)` stops it with `'magic_urn' is mod API 46
(mod.toml says api = 45)`; an FFXU older than API 46 refuses the mod at load with `the mod needs mod API 46; this FFXU
runs API 45`, and runs nothing of it.

`ffxu.off` empties the handler's slot. A handler that removes one of another event's handlers (a `battle_end`
handler removing an `update` poll) leaves that slot to be dropped on that event's next dispatch; until then
`ModHost.Handles` still answers true for it (EditMode
`AHandlerRemovedFromAnotherEventsHandlerIsDroppedOnTheNextDispatch`).

The rule the bundled `magic-urn-helper` mod (a cheat, off by default) applies (B522): the right urn is the best
still-un-hit non-trap urn — the real urn (slot 20) first (it alone pays the rare prize table), then the lowest
living un-hit copy (21..24). A first hit on any un-hit non-trap urn is 75% Bingo! (`m202` `e3` l31, `m255` `e3`
l32: `Random16() % 4 == 0` is Wrong!, else a prize — rare for slot 20, common 0..7 for a copy), and a second hit
on an already-hit urn is always Wrong!, so once the badged urn is hit the badge walks down that order to the next
urn, until every non-trap urn has been hit (B522 owner lines: `pick 4, hit_mask 17` → slot 21; `hit_mask 29` →
slot 21 still; `hit_mask 31` → nothing). `pick` is rolled once per battle (`m202` worker1 `e2`, `v3` latch) and
never re-picked. A pick outside `0..4`, every non-trap urn already hit, or no living right urn shows nothing. The
mod registers a gold `RIGHT` badge (API 20, `ffxu.badges.set`) over that battler, which follows the drawn head
smoothly at any speed, and logs the pick, trap slot, real slot, right slot and outcome once per change. It also
registers a `TARGET` badge over the urn the target cursor is on, read from the battler's `targeted` flag (API 14;
no event fires when the cursor moves, so the mod polls it on `update` while the urn battle runs). Both badges are
drawn from the load on when the mod is switched on mid-fight: the host pushes the state before the mod's chunk runs.

## API version 47

`api = 47` in `mod.toml` (lane B518, save-editor-5: the save editor's blitzball players). Everything in API 1 to 46
stays; a mod at `api = 46` or lower sees none of the API 47 additions.

### Blitzball players, read-only

`ffxu.save.blitzball()` reads the running game's save block the way `ffxu.save.party()` does (API 26): a read-only
table, `nil` with no game loaded. Call it on open, `map_loaded`, an edit's answer or Refresh, not every frame.

| Field | What it holds |
| --- | --- |
| `players` | 60 (player ids `0..59`). |
| `teams` | The six teams, the Aurochs (team 5) first, then teams 0..4, from the save's team sizes and rosters (`BlitzballTeamSizes` `save+0x0c74`, `BlitzballTeamRosters` `save+0x1606`): `{ team, size, players }`. |
| `free_agents` | Every player id not on an active roster: the same player tables, with `team = 255`. |

Each player table is `{ player, team, level, slots, slots_by_level, max_slots, equipped, learned }`: `level` is the
saved level (`1..99`, `BlitzballPlayerLevels` `save+0x15ba`); `slots` is the tech slot count in use
(`BlitzballPlayerTechSlots` `save+0x157e`); `slots_by_level` is what the game sets from the level after a match (0
below level 3, then 1 to 5 at levels 3, 7, 12, 20 and 30); `max_slots` is 5; `equipped` is the five equipped tech ids
(`BlitzballPlayerTechs` `save+0x1452`; a slot may hold a leftover tech past the count in use; 0 is empty); `learned`
lists the learned tech ids in order (`BlitzballPlayerTechsLearnedPage1/2`, `save+0x11ec` and `save+0x12dc`: techs
1..30 and 31..60).

### Blitzball names (`ffxu.data`)

Not cheat-gated; the game's own localized text, `nil, reason` while no game is loaded or it has no such entry.

| Call | What it returns |
| --- | --- |
| `ffxu.data.blitz_player_name(id)` | The player's name (`id` `0..59`). |
| `ffxu.data.blitz_team_name(id)` | The team's name (`id` `0..5`, or `255` for the free agents). |
| `ffxu.data.blitz_tech_name(id)` | The tech's name (`id` `1..60`). |

### Editing them (cheat-gated)

Same gate, queue and answers as API 26's `ffxu.cheats.save_*`: refused while **Allow cheat mods** is off, with no
game, in battle, during a blitzball game, during a save or load, a room change, the sphere grid, a cutscene or a
locked menu. The native side owns every rule and writes exact bytes at the next frame boundary; a refusal comes back
as a toast that says why. A call returns `true` once queued, or `nil, reason` when refused, and `done(result)` runs
when the game has answered.

| Call | What it does |
| --- | --- |
| `ffxu.cheats.save_set_blitz_level(player, level[, done])` | Sets player `player`'s level (1..99) and its tech slot count the game's way (from the level, as the game does after a match). Leaves the equipped slots as they are. `result` has `player`, `name`, `level_before`, `level_after`, `slots_before`, `slots_after`, `changed`. |
| `ffxu.cheats.save_set_blitz_tech_learned(player, tech, learned[, done])` | Learns or forgets tech `tech` (1..60): one bit of one page word, writing only that word's changed bytes (the other bits, including a page's bit 0, stay). Forgetting a tech that is equipped also clears its equipped slots; `result` has `player`, `name`, `tech`, `learned_before`, `learned_after`, `changed`, and `cleared_slots` (the 0-based slot indices it cleared). |
| `ffxu.cheats.save_set_blitz_equipped(player, slot, tech[, done])` | Sets equipped slot `slot` (0..4) to tech `tech` (1..60), or clears it with `0`. A tech must be learned, the slot must be inside the slot count in use, and the tech must not already be in another slot; clearing an empty or leftover slot is allowed. `result` has `player`, `name`, `slot`, `tech_before`, `tech_after`, `changed`. |

The bundled **Save Editor** mod's **Blitzball: Players & Techs** section is built on these calls (under "The bundled
mod: Save Editor"). No team-size or roster edits are in this slice.

Tests: EditMode `SaveEditorBlitzTests` (the API 47 gate, read-only tables, the game's names, the typed edit queue and
its answers, refusal toasts, the bundled mod's blitzball window and clicks) and native `save_editor` tests in
`save_editor/blitz.rs` (exact bytes for every write, the slot-count rule, the game's refusals, the blitzball gate,
the developers' saves). Live: `--selftest-save-editor-blitz --devsave=108 --mods` raises Tidus's level, learns and
equips a tech, saves in game, reloads and checks that every edit stayed.

## API version 48

`api = 48` in `mod.toml` (lane B464, autobattle-editor: the flow window item). Everything in API 1 to 47
stays; a mod at `api = 47` or lower sees none of the API 48 additions.

Lane B464 (autobattle-editor): a `flow` window item — a flowchart built from plain data, drawn by FFXU, that lights
the route a decision took, and the Smarter Autobattle mod's own profile manager, rule editor and live chart on top of
it. A window item at `{ 'flow', graph, id = 'chart' }`, where `graph` is:

```lua
{
  width = 400, height = 0,           -- height 0 (or left out) takes what the layout needs
  nodes = {                            -- at most 240
    { id = 'start', label = 'Turn starts', shape = 'start', w = 104, h = 26 },
    { id = 'r1?', label = 'When: flying?', shape = 'diamond', w = 190, h = 44, muted = false },
    { id = 'r1a', label = 'Attack -> flyer', shape = 'box', w = 150, h = 30, color = '#84c8ba' },
    { id = 'end', label = 'Fallback', shape = 'end', w = 130, h = 26 },
  },
  edges = {                            -- at most 240; both ends must name a node of the graph
    { from = 'start', to = 'r1?', label = '', tone = 'plain' },   -- tone: plain | good | bad | gold
    { from = 'r1?', to = 'r1a', label = 'yes', tone = 'good' },
  },
  path = { 'start', 'r1?', 'r1a' },    -- node ids of the taken route, lit on the chart (a step may skip a box)
  on_click = function(id) end,         -- a click on a node, with its id
}
```

The host lays the graph out top-down by itself (a node's row is its longest path from a root; children sit under
their parents; the drawing is centred in its width) and scrolls it when the window's `max_height` caps it. Shapes:
`start` and `end` (round ends), `box`, `diamond` (rounded corners — UI Toolkit has no true diamond; the pointed
edges are drawn in attitude only). A node at most 400×80 px, a label one line of text. `ffxu.ui.set` with the item's
id and a fresh graph table updates it in place. An identical graph and path change nothing: the canvas is built
once per graph, a path change restyles the kept boxes (no layout, no new elements), and a frame where nothing
changed does nothing at all — zero allocation while idle, measured by the view's redraw counter in EditMode. A
graph sent again with the same nodes and edges in the same width is that graph: it is neither laid out nor built
again, so a mod that sends its whole chart with every turn's route keeps its boxes (only a changed graph is laid
out, and a changed graph or path marks the item changed). A graph past 240 nodes or 240 edges is cut to its first
of each (an edge to a node that was cut goes with it) and the
chart ends with a note saying how many more are not shown; the mod runs on. A flow item makes its window
interactive; below API 48 it stops the mod (`'flow' is mod API 48`).

The bundled **Smarter Autobattle** mod (now `api = 48`) uses it: the battle panel's [Editor] button (and Esc ›
Mods › Smarter Autobattle › Profiles › Editor) opens a profile manager — click a profile to make it the battle
profile; New/Copy/Rename/Delete (two presses)/Export/Import act on the window's selection, all through
`ffxu.files` in the mod's sandbox (`profiles/*.txt`, `export/*.txt`); the editor cycles a rule's character, when,
action and target, moves it up or down, toggles and deletes it, and adds a rule — saving the profile file on every
change; and the flow chart draws the active profile's rules in order, lighting the last turn's route (a decision
reports the 1-based index of the rule that won it; a click on a rule opens the editor on it). The chart sits in
scroll because the default profile's chart is taller than a settings window. The editor's windows show over the
Esc menu too, as they open from it. Import lists the profile files in the mod's `export/` folder: a profile from
anywhere is imported by putting its `.txt` there, under its own name or the next free one. A bundled profile the
player deleted or renamed stays gone (the mod's store remembers it). A profile with a line the game could not
read (a hand-edited file with a typo) is played as far as it reads and said in a toast (the lines are in the
log), and is not edited: the editor says so, and nothing is saved over the file until it is fixed by hand and
picked again. Deleting the profile in use makes its neighbour the battle profile and says so. Nothing that grows
with a profile is done in a click: a picked profile is read, and the rule lists, the chart and the Esc menu's rows
are built, a slice a frame by a `ffxu.task`, and each window is shown as soon as its own part is built (the profile
in use stays, whole, until the new one is read), so a long profile never stops the mod for an event's budget. A turn
is decided the same way: the turn's event, Resume, Step and the pause key only hand the open turn to a task, which
walks the rules 12 at a time (a slice a resume) and then lights the chart and takes the pick in its own resume; the
turn is held until then, and a Pause pressed meanwhile holds it. Nothing a click, a key or an event runs grows with
a profile, and a long one costs a few frames a turn where it stopped the mod before.

## API version 49

Mod API 49 (lane B400, the completionist mod) adds one read-only table, `ffxu.progress`. Nothing writes to the game;
the reads are host work, charged only for the ask itself, and a save (or NavMap cursor) that has not changed gives
back the very same Lua table — a window that polls every frame allocates nothing. (47 and 48 are other lanes': save-editor-5 and autobattle-editor; the gaps 43-45 are too.)

### `ffxu.progress.read()`: the save's completion state

```lua
local state, why = ffxu.progress.read()
if not state then ffxu.log(why) end
```

`state` is read-only: `valid`, `mirror` (the Celestial Mirror is upgraded), `primers_count`, `story`, `league_wins`,
and `groups` — one group per checklist set, each `{ id, done, total, members }` (plus extras noted below), each member
`{ id, done, missable, region }` with a region key from the NavMap destination list: a member sits under the row a
player takes for it (the primers' regions and missable marks are Primer Helper's guide's, and an EditMode test holds
the table to the guide). Some members carry `also`, the other region keys whose rows list them too: a primer the game
also puts in the desert while it is missing, a celestial weapon's crest or sigil in another region. The groups:
`primers` (26, four missable), `celestials` (7: done is held, read as held |
half | full because the game's held bit can stay clear after
the half step; `half`/`full` are on the member), `jecht` (10; the tenth is done from story 1450 on, the Spring scene
that hands it over), `aeons` (8: done is obtained, from the party save's own flags, bit 0 can be summoned and bit 4
ever was, the two bits `MsDebugFullSummon` sets, or the save's `+0xc7b` bit for Anima, Yojimbo and the Magus Sisters,
who count once for their three slots), `dark_aeons` (8, with `penance_unlocked` on the group: the save
holds Penance's unlock only, set by the last Dark Aeon's exit scene — the fight leaves no flag, so Penance is never a
member), `cloister` (6, Bevelle missable), `lightning` (1, `dodged`/`best` on the group), `chocobo` (4,
`min`/`sec`/`tenths`), `cactuar` (1), `arena` (3: a first capture, every capturable fiend at ten, every Arena
Creation beaten; `seen`/`maxed`/`creations` on the group), `airship` (9, API 17's catalog: the same `id` and `bit`
as `ffxu.airship.destinations()`, so a mod joins them for the game's own names). `nil, why` without a game or a save.
Native: `ffxu_completion_read` (`native/include/ffx_unity_completion.h`); the record's layout is asserted by both
sides, and one native test reads the game's own 110 developer saves and checks each group's structural rules on
every one of them (where the saves break a rule, the rule was wrong: the test documents those five cases).

### `ffxu.progress.navmap()`: the NavMap's selected destination

```lua
local nav, why = ffxu.progress.navmap()
if nav then ffxu.log(nav.destination .. " " .. nav.region) end
```

While the NavMap (the airship map, room `hi/hiku2100`) is open: `active`, `row`, `last_row`, `destination` (1..26),
`map` (the room the script changes to), and `region` (a region key; "" for an id the list never shows — the script
lists 25 ids, 26, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15, and never
12). A row's `destination` is what names it: the cursor's `row` moves as destinations unlock. Destination 16 is
its own region, `sin` (the row is the game's "Sin"); Bevelle's members (`region = "bevelle"`: Bahamut, its cloister
treasure, Primer XXII) sit under destination 18 (Highbridge), the row a player picks for Bevelle. Cached the same way;
`nil, why` while the NavMap is not open. The answer changes only when the cursor lands on another row.

"The cursor" is the one the player is moving (lane B572): with Settings › Interface › Airship map on Glass or Minimal,
FFXU's own destination screen covers the game's list and holds the game's list cursor still, so every field (`row`,
`last_row`, `destination`, `map`, `region`) follows FFXU's cursor instead; on "The game's" list it is the game's own
cursor, as before. Same fields, same meaning (the destination the player is looking at): no API version change. The
rows are the game's own list in the game's order under every look, so a `row` means the same row in each.

## API version 50

`api = 50` in `mod.toml` (lane B506, arena-helper). Everything in API 1 to 49 stays; a mod at `api = 49` or lower sees
none of the API 50 additions. (46 is lane B516's, magic-urn-helper; 47 is lane B518's, save-editor-5; 48 B464 is in
flight; 49 is lane B400's, the completionist mod: the section above.)

### Resizable mod windows (`ffxu.ui.window`)

`resizable = true` in the window's table lets the player drag the window's free corner to set its size: the lower right
one, or on a right or bottom anchor the one away from the edges the window keeps (`bottom_right`: the upper left). A
window that asks for it needs a title, and to be neither a `bare` window nor a battler follower (`follow`) — the same shape the
`[×]` needs; anything else is refused when the window is made. The resize is mouse-only: keyboard and pad sizing stays
with the game's own menus.

| Spec field | What it does |
| --- | --- |
| `resizable = true` | the grip in the window's free corner (a faint 14×14 mark) drags the size, and stays under the pointer on every anchor; the body becomes a scroll view, so the content lays out to the dragged size and a list that no longer fits scrolls |
| `min_width` / `min_height` | the smallest size, in UI pixels (96×64 when the spec names none, 16×16 at the least; the numbers must be numbers and `min` must not be over `max`) |
| `max_width` / `max_height` | the largest size (1600×1200 at most; `max_height = 0` stays API 28's "no cap") |

The size is saved with the position (`remember = true`) and comes back when the window reopens, and a changed ask
(`size_w` / `size_h`, like `drag_x` / `drag_y`) wins over the remembered one. The clamping is the same at every step:
never smaller than `min`, never bigger than `max` or the screen, at the current UI scale; a screen that shrunk under a
resized window keeps the whole window in view (its styles re-clamp) while the remembered size itself stays, so a bigger
screen brings it back whole. The room a resize may take is counted from the window's pinned edge: a dragged (or
under-minimap) window grows right and down from its top-left corner, a screen-anchored window grows away from its
anchor's pinned side (a `top_right` window's right edge stays put and the window grows leftward), and a `center`
anchor grows both ways. Once the player has dragged the window its grip is at the lower right. Re-asking the window without `resizable` drops the player's size and returns it to its
spec's.

A folded window ([`collapsible`](#api-version-24)) keeps its size (lane B538): folded, it is its title bar alone, and it
expands to that size again at the same place. The grip stays on the folded bar; a drag of it unfolds the window to the
size it had and sizes it from there (the bar's height is never stored).

```lua
-- a fiend list the player can widen, at least 200 wide
ffxu.ui.window('fiends', {
  title = 'Fiends', anchor = 'top_left', width = 240, height = 200, draggable = true, remember = true,
  resizable = true, min_width = 200, min_height = 120, max_width = 600,
  items = { { 'list', { 'Dingo', 'Condor', 'Water Flan' } } }, -- the rows are the second value; the list scrolls in the room it has
})
```

### `ffxu.state.arena.names`: every list row's fiend name

| Name | What it does |
| --- | --- |
| `ffxu.state.arena.names[1..139]` | read-only: the kernel's name of the arena list row's own fiend, in the player's text language ("Ragora"), `""` for a row without a fiend or before the list was read; writing is refused. A row's `m123` fallback (API 41's `arena_region`) is only when the name table could not be read. |

The names come with API 41's one-per-room read: the reader loads the whole language's monster-name table (the enemy
editor's own read, kept from room to room) and every list row's name fills from it, so the names are there from the
first room read on. A language change or a list read refreshes them, and the region's fiends (`ffxu.state.arena_region`
's `fiends`) follow. When the names fill or change, the `arena_region_changed` event (API 41) fires once more, so a
window's lists rebuild.

```lua
-- every fiend of the region, named, with its captures
local r, names, arena = ffxu.state.arena_region, ffxu.state.arena.names, ffxu.state.arena
for _, f in ipairs(r.fiends) do
  print(names[f.row + 1] .. " " .. (arena.captures[f.row + 1] or 0) .. "/" .. arena.max)
end
```

### `ffxu.state.arena.area_names`: the keeper screens' own area names

| Name | What it does |
| --- | --- |
| `ffxu.state.arena.area_names[area]` | read-only: the name the Monster Arena keeper's own screens show for the Area Conquest area (`area_names[12]` is "Kilika"), keyed by area id (2..14); the three areas whose cells open no keeper page of their own (the game's ids 11, 13 and 14) had no key here until API 52's host, which names them from the keeper's grid and the game's own rooms ([API version 52](#api-version-52)). Filled once the arena list was read (the game's own area table is what joins a keeper label to its id). |

The names come from the game's help project (`help/mon_boku`, the keeper screens' text) — never from FFXU's own
labels — so they follow the player's text language like `names` does. When a name fills or changes, the
`arena_region_changed` event (API 41) fires once more.

```lua
-- label each Area Conquest area the keeper names
for area = 2, 14 do
  local name = ffxu.state.arena.area_names[area]
  if name then print(area .. " " .. name) end
end
```

### The bundled mod: Arena helper

`StreamingAssets/mods/arena-helper` is FFXU's Arena window and Region counter (off by default; Settings › Mods turns
each part on). With *Arena window* on, a resizable draggable window in the field lists the monster arena by tab:
Regions, the thirteen Area Conquest areas, each with its done/total count by the completion rule
(`ffxu.area_completion`, API 52: a region is done only when every fiend has 10/10; "N unknown" under the count while
some of its fiends were never met), the region the room lies in first and marked, each area's fiends with their
captures once you pick one; Species, the Species Conquest fights; Creations, the arena's own three groups, won/total.
With *Region counter* on, a small chip under the minimap names the region the room lies in with the same count. Names
are `area_names`' (API 50, all thirteen since API 52); the creations groups keep structural FFXU labels. Both are
event-driven
(`arena_region_changed`, `captures_changed`) plus one draw as the mod loads: no update or frame handler. The
window's `[×]` turns its setting off (`close_setting`); its size and its fold are saved with its place (resizable +
`remember`; lane B538: folded, the window is its title bar alone, it comes back folded from a close, and it expands to
the size at the place the player left). A player who had capture-helper's *Region window* on gets *Arena window*
turned on once at the next start (the host migrates the setting; the player's own arena-helper choice wins, and
capture-helper's dead `window` key is dropped from its file so the migration runs at most once).

## API version 51

`api = 51` in `mod.toml` (lane B524, auto-run-until). Everything in API 1 to 50 stays; a mod at `api = 50` or lower sees
none of the API 51 additions.

### `ffxu.loop`: a field circle one mod drives

One mod at a time may ask the host to run the leader around a small circle in the field, on the room's walk mesh. The
host owns the single run (which mod, which radius) and its gates; the driver plans a ring of waypoints that stays on
open floor and clear of every exit, and steers the leader around it. The mod decides when to stop for its own reasons
(a condition it watches, a setting the player turned off); the host ends the run when the field itself makes it
impossible.

| Name | What it does |
| --- | --- |
| `ffxu.loop.start(spec)` | starts your circle; `spec.radius` is the circle's radius in world units (default 60, clamped to 20..120; a non-number or NaN radius means the default). Returns `true`, or `false, why`: `"<owner> has the loop"` when another mod runs it, `"in battle"`, `"a menu or cutscene is open"`, `"in a cutscene"`, `"battle results are showing"`, `"no player control"`. One mod running it may re-call `start` to change the radius. |
| `ffxu.loop.stop()` | ends your circle. Returns `true` (also when nothing runs); `false, why` when another mod's circle runs: `"<owner> has the loop"`. |
| `ffxu.loop.state()` | a fresh table `{ running = bool, paused = bool, owner = mod id or nil, radius = number }` (radius 0 while nothing runs; `paused` is true while a battle, its results page or a lost control holds the run still). |
| `ffxu.on('loop_changed', function(on, why) … end)` | fires only on a real transition: `on=true, why="started"`; while a run continues, `on=true, why="paused"` when a battle (its results page included) or a lost control holds it still (a lost control past a 30-update debounce) and `why="resumed"` when steering takes over again; `on=false` with why `"stopped"` (a mod's stop), `"menu"`, `"cutscene"`, `"no player control"`, `"room change"`, or a driver stop: `"no safe loop here"`, `"no path around the circle"`, `"stuck"`, `"player took over"`. |

A battle **pauses** a run (the ring is kept; steering resumes after it), and the battle results page — the battle's
tail, whose pages are message windows — **pauses** it the same way, whatever the results-skip setting (skipped or
waited-for): it never ends the run as a cutscene, and the driver's stick stays still through it. A run a host or
driver end stops is never silent: the mod gets a toast (`"<mod name>: auto-run: <why>"`, one row of the pickup
feed: the reason whole, the name what gives when the row is short) and the log names the reason
(`ffx auto-run: ended (<why>) for <mod id>`); a plain Stop press needs no toast. Each pause, each change
of what holds the run and each resume is logged too (`ffx auto-run: paused (<battle|results|no player control>)`,
`still paused (…)`, `resumed`). Losing player control also pauses it — a
trigger zone can take control and the leader away for a scripted beat — and ends it only if control stays lost for
about 900 game updates (~30 s). A scripted scene (messages up: talk, a chest dialogue, a cutscene beat), a menu or a room change **ends** it at once — the driver never steers through one. The driver also ends the run when no circle stays on the walk mesh clear of the exits here,
when the leader is stuck twice running, or when the player takes the stick, keys or pad back; a click-to-move walk
keeps the feet until it finishes, then the circle resumes. Stopping the owning mod releases its run silently (no
event: the mod is going away). Events are queued and delivered outside any mod call — once a frame from the host tick,
or at the end of a load — so a start or stop from inside a handler never resets that handler's budget.

```lua
-- run in circles until the region is fully captured
ffxu.on('captures_changed', function()
  local r, a = ffxu.state.arena_region, ffxu.state.arena
  if ffxu.loop.state().running and r.known and a.known then
    local max, all = a.max or 10, #r.fiends > 0
    for _, f in ipairs(r.fiends) do if (a.captures[f.row + 1] or 0) < max then all = false end end
    if all then ffxu.loop.stop() end
  end
end)
local ok, why = ffxu.loop.start()
if not ok then ffxu.ui.toast("Auto-run Until: " .. why) end
```

### The bundled mod: Smarter Autobattle's Auto-run Until

With auto-battle on in the field, Smarter Autobattle shows a small draggable *Auto-run Until* window: state and region
rows, a Start/Stop button, and the stop condition — *None* (run forever), *Captured all in this region* (every
capturable fiend of the room's region at the capture max) or *Item count*. Any menu, a room change or F4 off stops it;
the capture condition is checked on captures, region changes and battle end. The mod registers no `frame` or `update`
handler (the 0 B/frame idle rule stands): the host drives the walking, and the mod hears only events.

*Item count* (lane B564) adds rows under the condition: the watched item (`name ×count`, the party's first held item by
name until one is picked), *Stop at* `n` (1..99, default 99) with `-10 -1 +1 +10` tabs, a *Find* line and a picker of
every named item (`0x2000..0x206f`), held items first, then by name — the host's own list, one call
(`ffxu.mix.item_names`, API 53). With the pointer over the window, digits type the
goal (two digits typed within 1.5 s of play time make one number), and letters, space and `-` filter the picker
(Backspace or Delete erases); the keys still reach the game, as with every mod window. The run ends when the item's
count reaches the goal — on `mix_changed`, wherever the loot lands (a battle's results page included, since the host
now re-reads the bag every frame while any mod handles that event), never per frame. The goal or the item changed
while a run is on is checked at once: a goal tab clicked down to the count ends the run on that click, and so does
picking an item that is already at the goal. A key typed while a run is on is the player's own key as well: the host
ends the run for it (`Stopped: player took over`), so to lower the goal during a run click its `-` tabs rather than
typing. The stop toast and the status row name the item and the count (`Stopped: Potion ×20`); a condition already
met when Start is pressed ends the run at once, and Start is refused while no item is picked. A stop that lands while
a battle is up is a whole stop: nothing resumes when the battle ends. The choice (`ar_condition`, `ar_item`,
`ar_goal`) is kept in the mod's store with the other rows; a stored item id that is not in the game's item table (an
older file, a hand edit) is no choice: the row says so and Start asks for an item until one is picked.

## API version 52

`api = 52` in `mod.toml` (lane B537, arena-region-counts). Everything in API 1 to 51 stays; a mod at `api = 51` or
lower sees none of the API 52 additions.

### `ffxu.area_completion`: a region by the completion rule

One rule for a capture region's progress, wherever a mod shows it: **done = the area's fiends at the arena's maximum
(10 captures) over the fiends the area has**. A fiend caught once is known but not done, so an area with one fiend
at 9/10 is not done. `ffxu.area_progress` (API 13) stays what it was: the keeper's own test (one capture of each).

| Name | What it does |
| --- | --- |
| `done, total, unknown = ffxu.area_completion(area)` | `done`: the area's fiends at `arena.max` captures (a created fiend's 0/1 flag counts as done at 1, so the arena's own groups, areas 100 to 102, are never unknown); `total`: the fiends the area has; `unknown`: its fiends with no capture at all (never met), counted apart — an unknown fiend is not done and does not change `done`. `0, 0, 0` before the arena list was read and for an area the list has no fiend for. |

```lua
-- the room's region: "8/10", " · 2 unknown" while some of its fiends were never met, " (done)" at the max
local r = ffxu.state.arena_region
if r.known then
  local done, total, unknown = ffxu.area_completion(r.area)
  local text = done .. "/" .. total .. (unknown > 0 and " · " .. unknown .. " unknown" or "")
  if total > 0 and done >= total then text = text .. " (done)" end
  ffxu.log("region " .. r.area .. " " .. text)
end
```

### `ffxu.state.arena.area_names`: all thirteen areas

The three Area Conquest areas whose keeper cells open no page of their own (the game's ids 11, 13 and 14) are named
too now, in the player's language and from the game's own data: the label the keeper's own grid shows for the area
once it is unlocked, bound to its id through the game's rooms (the fiends each room rolls, the area they belong to,
the save-screen place the room lies in) — or, where no label binds, the place name of the area's rooms. No text is
copied into FFXU. The bundled Arena helper shows these names in its Regions tab and Region counter, and counts
every region by the completion rule. The bundled Completionist mod (`api = 52`, lane B572) uses the same names and
rule on the airship's "Left in <region>" card: each region with an unfinished capture area lists a line such as
"Monster Arena: Inside Sin captures, 6/10 fiends at ten" (area 9, the Stolen Fayth Cavern, is listed under the
Calm Lands row and area 4, Djose Road, under the Djose Highroad row; an unread name reads "Area N"). It logs one
`arena areas: ...` line with its area-to-region table beside the game's own name of each area, so a run checks it.

```lua
-- every Area Conquest area by name and completion
for area = 2, 14 do
  local done, total = ffxu.area_completion(area)
  print(area .. " " .. (ffxu.state.arena.area_names[area] or ("Area " .. area)) .. " " .. done .. "/" .. total)
end
```

## API version 53

`api = 53` in `mod.toml` (lane B564, autorun-item-stop). Everything in API 1 to 52 stays; a mod at `api = 52` or
lower sees none of the API 53 additions.

### `ffxu.mix.item_names`: every named item, sorted for a picker

| Name | What it does |
| --- | --- |
| `ffxu.mix.item_names()` | Read-only array of `{ id, name, lower }`: every named item of the game's item table (`0x2000..0x206f`), by its name in lower case, then by id. Empty with no game loaded. |

One call where a mod would read `ffxu.mix.item_name` once per item. That loop is costly inside a 4 ms event call:
every read charges the mod for the work behind its name, and with all 112 items the call ran past its budget on a
loaded box, which stops the mod (the bundled Auto-run Until picker's first draw, in lane B564's live run). Here FFXU
reads, sorts and wraps the names on its own time (the call's host credit), and the same Lua table comes back until
the game's language changes. An empty list is not kept: it is read again next time.

```lua
-- a picker of the game's items: the party's first, then the rest, both by name
local mine = {}
for _, it in ipairs(ffxu.mix.inventory().items) do mine[it.id] = it.count end
for pass = 1, 2 do
  for _, it in ipairs(ffxu.mix.item_names()) do
    if (pass == 1) == (mine[it.id] ~= nil) then show(it.name, mine[it.id]) end
  end
end
```

## API version 54

`api = 54` in `mod.toml` (lane B580, endgame-battle-ui). Everything in API 1 to 53 stays; a mod at
`api = 53` or lower sees none of the API 54 additions.

### `ffxu.cheats.clear_eternal_autolife`: take away a battle's eternal Auto-Life grant

| Name | What it does |
| --- | --- |
| `ffxu.cheats.clear_eternal_autolife([done])` | Clears the party's eternal Auto-Life grant in battle: the actor byte `+0x3b` the battle script set (the final battle's `MsSetEternalRelife`) and, while it was set, the statuses-2 (`+0x616`) Auto-Life bit `0x200`, on the party's actors (`0x00..0x13`) only. Queued on the game thread at the next frame boundary through `ffxu_clear_party_eternal_autolife`. Returns `true` (queued) or `false, reason` under the usual cheat gate (`cheats = true` and Settings › Mods › Allow cheat mods); refused outside a battle. `done({ ok, error? })` is called with the answer when given. A queued clear is silent (no toast, no log line), so a mod may ask every update; a refused ask is one log line and one toast as for the other cheats. |

Only the script's eternal grant is removed: Auto-Life from the spell, from gear or from an auto-ability
(actor byte `+0x3b` clear) keeps its bit, so a player who casts it later still gets it — for one
knockout, as Auto-Life normally works. Enemies are never touched: Yu Yevon's own auto-revive and the
pagodas' Auto-Life on it belong to the battle script and stay. The clear is idempotent: asking again
once nothing holds the grant does nothing.

```lua
-- the final battle without its free revives
ffxu.on("update", function()
  if not ffxu.state.battle then return end
  for _, e in ipairs(ffxu.state.enemies) do
    if e.monster_id == 0x1000 + 176 and not e.dead then -- Yu Yevon
      ffxu.cheats.clear_eternal_autolife()
    end
  end
end)
```

### The bundled mod: No eternal Auto-Life

`StreamingAssets/mods/no-auto-life` (`api = 54`, on by default, `cheats = true`) holds the option for the
Yu Yevon battle. In Settings › Mods it adds one bool row, **No eternal Auto-Life (Yu Yevon)** (default
off: the base game, nothing is cleared). With the row on — and Settings › Mods › **Allow cheat mods** on
too, as for every cheat — the mod calls `ffxu.cheats.clear_eternal_autolife()` on every update while Yu
Yevon (`monster_id` `0x1000 + 176`) is up in the battle, so a knocked-out party member stays down unless
Auto-Life comes from a spell, gear or an auto-ability. With cheat mods off the mod checks
`ffxu.cheats.allowed()` first: it shows one short toast the pickup row shows whole ("No eternal
Auto-Life needs cheat mods on.") and writes one log line, once a battle, and asks nothing while the gate is
off — so the battle plays as the base game and is never spammed with refusals. It keeps looking at the gate
every update: turning **Allow cheat mods** on mid-battle applies from the next update (the Yu Yevon battle is
the only one the option is for), and turning the option's own row off mid-battle stops the clears. Only an
ask the game itself refused ends the asking for that battle; the host's refusal toast and log line say why
(the mod adds nothing, since the gate is on). The row's description names the exact switch
(Settings › Mods › Allow cheat mods). In a battle that is shared with other players no cheat runs
([API 61](#api-version-61)): the one toast says that instead ("No eternal Auto-Life: battle is shared."), and the option
applies from the update in which the player plays alone again.

## API version 55

`api = 55` in `mod.toml` (lane B575, audit-small-fixes; 54 is lane B580's, endgame-battle-ui). Everything in API 1
to 54 stays; a mod at `api = 54` or lower sees none of the API 55 additions.

### `ffxu.mods.enabled`: whether another mod is on

| Name | What it does |
| --- | --- |
| `ffxu.mods.enabled(id)` | `true` when the mod `<id>` is on: the player's switch, as Esc › Mods shows it (or the manifest's default when the player has not chosen). A mod that is off, and a mod that is not installed, are `false`. |

Read-only. No mod could ask this before, so a bundled rule that must stand back while another mod runs had no way
to know; the first is the Smarter Autobattle default profile's Magic Urn rules (the bundled mod's section above),
with the `mod_off:<id>` and `mod_on:<id>` conditions. It is the player's switch, not "running": a mod that is on
and failed to load still counts as on, as the Mods page shows it on.

```lua
-- stand back while a helper mod is on
if ffxu.mods.enabled("magic-urn-helper") then return end
```

## API version 56

`api = 56` in `mod.toml` (lane B595, mp-net). Everything in API 1 to 55 stays; a mod at `api = 55` or lower sees none
of the API 56 additions.

### `ffxu.net`: one link to a multiplayer relay

A mod can hold one link to an `ffx-multiplayer` relay and exchange whole messages with it. A message is a **frame
body**: a Lua string with one character for each byte (0 to 255), whose first byte is the message's type. The relay's
protocol document says what is in each; FFXU does not look inside the mod's messages.

**Who may.** All of these, or every call answers `false, why`:

1. `mod.toml` says `net = true`.
2. The player turned on Settings › Mods › **Allow network mods** (off by default; `--allow-network-mods` turns it on for
   one run). Turning it off closes every link at once.
3. The run has a relay it can use: `--net-relay=URL`, else the player's own address (Settings › Mods › **Multiplayer
   relay**), else the public relay. `URL` is `tcp://host[:port]` (port 33333), `ws://host[:port]/path` or
   `wss://host[:port]/path`. A bad address is an error, never a fall back to the next one; so is a `--net-relay` without a
   value (`--net-relay=`, or `--net-relay URL` with a space).
4. A run nobody plays (`--selftest-*`, `--devsave=`, a benchmark, a picture run, `-batchmode`) ignores the player's address
   and the public relay, and takes only a `--net-relay` on this machine (`127.x.x.x`, `::1`, `localhost`).

| Name | What it does |
| --- | --- |
| `ffxu.net.allowed()` | `true`, or `false, why`: whether `connect` would be let through now |
| `ffxu.net.relay()` | The relay's name to show, `host[:port]` (the port only when it is not the scheme's own): the one the mod's link was made to, or without a link the one `connect` would take now. `false, why` when `connect` would be refused. It opens nothing. The path of the address is never told, since it can hold a secret, and a mod cannot change the relay. Added after the rest of API 56: a mod that must also run on an older FFXU asks `ffxu.net.relay and ffxu.net.relay()` |
| `ffxu.net.connect{ name =, color =, features = }` | starts a link and returns it at once, or `false, why`. `name`: 1 to 24 characters, no control characters. `color`: `0xRRGGBBAA`. `features`: what to ask the relay for, a sum of 1 (chat), 2 (boot id, the default) and 4 (host handover). Any other key is an error. One link a mod; one `connect` a second |
| `link:send(body)` | `true` when queued, else `false` and one word (below) |
| `link:poll([max])` | the received bodies, oldest first: a list of up to `max` (64 at most, the default), empty when there are none. It stops early after 1 MiB. A closed link still gives what came before its end |
| `link:state()` | the state's name (below) and a read-only `info` |
| `link:stats()` | `{ ping, jitter, queued, queued_bytes, waiting, resumes, sent, received }`. `ping` and `jitter` are ms, and nil before the first answer; `queued` is what the relay has not confirmed; `waiting` is what `poll` has not taken |
| `link:now()` | the relay's clock in ms, estimated, or nil before the first session |
| `link:close()` | sends what is queued, says goodbye (Bye) and ends the link. The others in the room see the player leave |
| `ffxu.on("net_state", function(state, why) end)` | the mod's own link changed its state |

`info` holds `player_id`, `handle`, `motd`, `features` (what the relay granted), `boot` (the relay's run, as 16 hex digits
in a string, or `""`), `session`, `resumed` and `why`. Player ids start at 1; before the first session it is 0.

| State | Meaning |
| --- | --- |
| `connecting` | no session yet, or the last one is lost and a new one is being made |
| `up` | messages flow |
| `quiet` | nothing heard for 5 s; messages are still taken |
| `resuming` | the connection broke; FFXU is bringing the same session back. `send` still works, in order |
| `closed` | the end: this link does nothing more. `why` says the reason; `connect` again for a new one |

**A lost connection.** The relay keeps a player's place for 30 s. FFXU reconnects by itself within that time, sends
what the relay missed and gives the mod what it missed, each message once and in order; the mod sees `resuming`, then
`up` with `info.resumed` true and the same `info.session`. When that fails, `net_state("connecting", why)` comes and then
`up` with a **higher `info.session`**: the mod has a new player id and is in no room, and what was queued for the old
session is dropped. So compare `info.session` at every `up`. An outage longer than those 30 s ends in `closed`: the mod
has to `connect` again.

A link that was up for 5 s is dialled again at once. A relay that takes the connection and closes it sooner is dialled
after 250 ms, then 500 ms, 1 s and every 2 s from then on, until a link has held for 5 s again.

**What `send` refuses.** `closed`; `offline` (no session yet); `type` (a message FFXU owns: Hello, Ping, ReportPing,
Resume, Ack, Bye, ReportLink; also Admin, and any type the protocol does not have); `size` (over 1 MiB); `rate` (over 250
messages or 900 KiB a second, under the relay's own limit); `full` (the relay has not confirmed the last 4,096
messages or 4 MiB); `bytes` (a character over 255).

**Keep polling.** The inbox holds 4,096 messages or 4 MiB. When it is full the link closes with `inbox full`; FFXU never
drops a single message in silence. Messages arrive while the game is paused or a room loads. `frame` runs while the
game is paused and `update` does not, so poll from `frame`. A `HostOffer` or `HostProbe` comes through `poll` like any
other message, and the mod has to answer it.

**What FFXU does itself.** The socket, TLS (a `wss://` certificate is always checked) and framing; Hello and the
session's token, which no mod and no log sees; a ping each second, confirmations, reconnecting and Bye. All of it runs
off the game's thread. A mod that stops, fails, reloads or is switched off says Bye, and so does the game when it quits.
A link closed while it is `resuming` is `closed` for the mod at once; FFXU then tries for up to 5 s to reach the relay
once more, only to say Bye. If it cannot (or the game quits, which waits half a second, or **Allow network mods** was
turned off, after which FFXU dials nothing), the others see a lost player until the relay's 30 s are over.

**When the relay ends it.** A message the relay cannot read ends the link for good, since sending it again would end the
next one too. So does an operator's kick or ban: the link closes with the relay's words and does not come back by itself.

**Reading bytes.** This Lua's `string.byte` answers 63 for a byte of 255; `string.unicode` answers every byte rightly.

```lua
-- mod.toml: api = 56, net = true
local link, why = ffxu.net.connect{ name = "Tidus" }
if not link then ffxu.log("no link: " .. why) return end
local session = 0
ffxu.on("net_state", function(state, why)
  local _, info = link:state()
  if state == "up" and info.session ~= session then
    session = info.session            -- a new session: in no room
    link:send("\2")                    -- ListRooms
  elseif state == "closed" then
    ffxu.ui.toast("Multiplayer: " .. why)
  end
end)
ffxu.on("frame", function()
  for _, body in ipairs(link:poll()) do
    if body:unicode() == 0x82 then    -- RoomList: a little-endian count comes first
      local low, high = body:unicode(2, 3)
      ffxu.log("rooms: " .. (low + high * 256))
    end
  end
end)
```

## API version 57

`api = 57` in `mod.toml` (lane B596, mp-bytes; 56 is lane B595's, mp-net). Everything in API 1 to 55 stays; a mod at
`api = 55` or lower sees none of the API 57 additions.

Three tables for mods that build and read messages: `ffxu.bytes` (binary data), `ffxu.json` and `ffxu.clock`. All of it
is pure computation: nothing reaches the game, a file or the network, so there is no setting to ask for and no gate.
Each call costs the mod's budget by the bytes it works through.

A **byte string** is a Lua string with one character per byte, 0 to 255. A character above 255 is an error in every
call that takes one, never cut to its low byte: text goes through `utf8`, `str16` or `to_utf8`. The mod's own mistakes
(a wrong type, a number that doesn't fit, a result over 1 MiB) are Lua errors; data that came from somewhere else and is
broken gives `nil, why` or a failed reader, never an error. Time still counts: a handler has its 4 ms, so look at a
peer's message's length (`#s`) before working through it, and refuse what is larger than your protocol needs.

### `ffxu.bytes.writer`: build a message

`ffxu.bytes.writer()` gives an empty writer. Every write gives the writer back, so calls chain. All numbers are
little-endian. A writer holds up to 1 MiB (1,048,576 bytes); a write past that is an error.

| Name | What it writes |
| --- | --- |
| `w:u8(n)`, `w:u16(n)`, `w:u32(n)` | A whole number from 0 to 255, 65535 or 4294967295. A fraction or a number out of range is an error, not wrapped. |
| `w:i8(n)`, `w:i16(n)`, `w:i32(n)` | A signed whole number of 1, 2 or 4 bytes. |
| `w:u64(v)` | 8 bytes. `v` is decimal text (`"18446744073709551615"`: 1 to 20 digits and nothing else), since a Lua number is exact only up to 2^53; a whole Lua number from 0 to 2^53 is taken too. |
| `w:f32(x)`, `w:f64(x)` | An IEEE float of 4 or 8 bytes; infinities and NaN too. `f32` rounds to the nearest float; a finite number too large for one is an error. |
| `w:bytes(s)` | A byte string as it is, without a length. |
| `w:utf8(text)` | Text as UTF-8, without a length. |
| `w:str16(text)` | A `u16` count of bytes, then the text as UTF-8 (up to 65535 bytes). |
| `w:len()` | The bytes written so far. |
| `w:str()` | The message as a byte string. The writer goes on: more can be written after it. |

### `ffxu.bytes.reader`: take a message apart

`ffxu.bytes.reader(s)` reads the byte string `s` (up to 1 MiB) from the front.

| Name | What it reads |
| --- | --- |
| `r:u8()`, `r:u16()`, `r:u32()`, `r:i8()`, `r:i16()`, `r:i32()`, `r:f32()`, `r:f64()` | The next number. |
| `r:u64()` | 8 bytes as decimal text. Compare it as text, or use `tonumber` when it is known to be small. |
| `r:bytes([n])` | The next `n` bytes as a byte string; without `n`, all that are left. |
| `r:utf8([n])` | The next `n` bytes as text; without `n`, all that are left. |
| `r:str16()` | Text behind its `u16` count. |
| `r:skip(n)` | Passes over `n` bytes; `true` when they were there. |
| `r:left()` | How many bytes are left; 0 once the reader has failed. |
| `r:pos()` | How many bytes were read. |
| `r:ok()` | `false` once a read has failed. |

A read that asks for more than is left, and text that isn't valid UTF-8, **fails the reader**: that read and every later
one give 0, `"0"` (`u64`) or `""`, and `r:ok()` stays `false`. No read raises an error for what the data holds. So read
a whole message without a check in between, then ask `r:ok()` once **before using any of it**.

### More of `ffxu.bytes`

| Name | What it does |
| --- | --- |
| `ffxu.bytes.to_utf8(text)` | The text's UTF-8 as a byte string. Half a surrogate pair (a name cut inside an emoji) becomes U+FFFD. |
| `ffxu.bytes.from_utf8(s)` | The text of UTF-8 bytes, or `nil, why` when they aren't valid. |
| `ffxu.bytes.deflate(s)` | `s` compressed: a raw deflate stream (RFC 1951, no zlib or gzip header). |
| `ffxu.bytes.inflate(s, max)` | A raw deflate stream expanded, or `nil, why`. `max` (0 to 1048576) must be given: the most bytes the result may have, so a small message can't expand into a huge one. `why` is `over the cap`, `the stream ends early`, `there is data after the stream`, `not a deflate stream` or `too many blocks for its data` (tens of thousands of blocks that hold next to nothing, or more than 64 blocks with codes of their own for under 256 bytes each: only a sender that flushes its encoder that often makes those). Give the smallest `max` that will do, and refuse an `s` longer than `max` first: up to 64 KiB each then fits a handler even for a hostile stream (about 1.5 ms; 3 ms when `s` is longer), 1 MiB does not (9 ms for an ordinary one, up to 45 ms for a hostile one), and a call past its time stops the mod. |
| `ffxu.bytes.fnv1a(s[, seed])` | The FNV-1a hash of `s`, 32 bits, as a number. `seed` (a hash so far) goes on from there: `fnv1a(b, fnv1a(a))` is `fnv1a(a .. b)`. For telling data apart, not for security. |
| `ffxu.bytes.mul32(a, b)` | The low 32 bits of `a * b`, 0 to 4294967295. A Lua number loses them in a large product. Negative numbers down to -2147483648 count as their 32 bits. |
| `ffxu.bytes.hex(s)` | `s` as lowercase hex, two digits a byte (up to 512 KiB of `s`). |
| `ffxu.bytes.unhex(h)` | The bytes of hex digits in either case with nothing between them, or `nil, why`. |

### `ffxu.json`

| Name | What it does |
| --- | --- |
| `ffxu.json.encode(v)` | `v` (`nil`, a boolean, a number, a string or a table) as JSON text, or `nil, why`. |
| `ffxu.json.decode(s)` | The value of JSON text, or `nil, why`; `why` ends in the place (`a value is missing at character 4`). |
| `ffxu.json.list([t])` | Marks `t` (or a new table) as a list and gives it back, so it is written `[]` when it is empty. |

- A table with the keys 1 to n and no gap is a list; a table whose keys are all text is an object; anything else (both
  kinds, a gap, another kind of key) is refused with `why`, so nothing is left out unsaid. An empty table is `{}` unless
  it was marked with `ffxu.json.list` or was decoded from a list (also when it was emptied since).
- A metatable is not looked at: a mod's own object is written with its own fields, not its class's. FFXU's read-only
  tables (`ffxu.state.party`) are written with what they show, except the lists made row by row as they are read (a save
  scan's): those are written empty, so copy the rows you want first. `motion_frame` of a party member or battler is
  worked out as it is read, so it is left out too: copy it into your own table if you need it.
- JSON `null` decodes to `nil`: an object lacks that name, and a list has a gap there. `encode` refuses a gap before
  a later entry (`[null,1]`), but nulls at the end leave no trace: `[1,null]` comes back as `[1]`, `[null]` as `[]`.
  A text that is only `null` gives `nil` without a `why`.
- Every number `encode` writes reads back as the same number, except that `-0` becomes `0`.
- `decode` costs by the characters and by the values. 64 KiB of tiny values can take longer than a handler's 4 ms,
  which stops the mod: check `#s` first, and keep a peer's JSON to a few KiB.
- Text is limited to 64 KiB (65,536 characters) both ways, and tables to 8 deep. NaN, infinities and functions are
  refused. An object's names are written in no promised order.
- Strict JSON only: no comments, single quotes or trailing commas. When a name is said twice the last one counts.
- The JSON is Lua text, not bytes: `ffxu.bytes.to_utf8(json)` before it goes into a binary message.

### `ffxu.clock`

`ffxu.clock.ms()` is a whole number of milliseconds that only goes up, for timeouts and round-trip times. Neither the
game's speed, a pause nor a change of the system's clock moves it. Its zero means nothing: use differences only, and
never compare it with another machine's.

### Example: a small message

A tag byte, a room number, a position, a 64-bit id and a name, then the same message compressed:

<!-- ModBytesTests runs this block: keep it whole and its log lines the same. -->
```lua
local POSITION = 7

local function build(p)
  return ffxu.bytes.writer():u8(POSITION):u16(p.room):f32(p.x):f32(p.z):u64(p.id):str16(p.name):str()
end

local function parse(s)
  local r = ffxu.bytes.reader(s)
  if r:u8() ~= POSITION then return nil, "another kind of message" end
  local p = { room = r:u16(), x = r:f32(), z = r:f32(), id = r:u64(), name = r:str16() }
  if not r:ok() then return nil, "cut short" end        -- one check covers every read above
  if r:left() > 0 then return nil, "too long" end
  return p
end

local msg = build{ room = 69, x = 1.5, z = -20.25, id = "9007199254740993", name = "Zoë" }
ffxu.log(#msg, ffxu.bytes.hex(msg:sub(1, 3)))           -- 25  074500

local p = parse(msg)
ffxu.log(p.room, p.x, p.z, p.id, p.name)                -- 69  1.5  -20.25  9007199254740993  Zoë
ffxu.log(parse(msg:sub(1, 10)))                         -- nil  cut short

local small = ffxu.bytes.deflate(msg:rep(20))
local back, why = ffxu.bytes.inflate(small, 4096)       -- at most 4096 bytes, whatever the sender claims
ffxu.log(back == msg:rep(20), why)                      -- true  nil
ffxu.log(ffxu.bytes.inflate(small, 100))                -- nil  over the cap
```

## API version 58

`api = 58` in `mod.toml` (lane B597, mp-text-input; 56 and 57 are the other multiplayer lanes'). Everything in API 1
to 55 stays; a mod at a lower `api` sees none of the API 58 additions.

### `text_input`: a field the player types into

A window item, for a room code, a password, a name or a chat line:

```lua
ffxu.ui.window("room", {
  title = "Join a room", width = 320, show = "always",
  items = {
    {"text_input", id = "code", placeholder = "Room code", max = 12, focus = true,
     on_change = function(text) code = text end,
     on_submit = function(text) join(text) end},
    {"text_input", id = "pass", placeholder = "Password", password = true},
    {"button", "Join", on_click = function() join(code) end},
  },
})
```

| Field | What it is |
| --- | --- |
| `id` | required, 1 to 64 characters, one field of that id in a window. The text, the caret and the focus belong to the id, not to the item's place: a chat may add a line above its field while the player types. |
| `value` | the text to put in the field (see below). |
| `placeholder` | the words of an empty field, dimmer than typed text, 120 characters at most. |
| `max` | the most characters it takes, 1 to 256, 64 by default. They are counted as `#text` counts them in a mod: most characters are one, an emoji is two (and is never cut in half). |
| `password` | `true` draws dots, and the text cannot be copied or cut to the clipboard. The mod still gets the text itself. |
| `focus` | `true` gives the field the keys when it appears, or when `focus` turns `true`. It waits while the window is hidden or something of FFXU's has the input (the loading screen, the Esc menu, a dialog), and a field that a movie or a menu hid has the keys again when it is back. It does not take them from another mod's field, and the player's Esc or click elsewhere ends it (see "Asking again" below). |
| `width` | in UI pixels; the window's width without it. |
| `on_change(text)` | the player changed the text. Called once a change, not for the mod's own `value` or `ffxu.ui.set`. |
| `on_submit(text)` | the player pressed Enter (once a press, however long it is held). |

Any printable character goes in; control characters, tabs, line ends and marks that draw nothing are dropped, from the
keyboard, from a paste and from `value` alike. Those marks are the zero-width space, the byte order mark, the soft hyphen,
the word joiner and the ones that turn the direction of the text (U+202A to U+202E and their like), so a pasted room code
is what it looks like. The zero-width joiner and non-joiner stay, since scripts and emoji are written with them. A `bare`
window takes no `text_input`, as it takes no button.

**The keys.** While a field has the keys, nothing else acts on them: not the game, not FFXU's shortcuts (F-keys
included), not a menu or tool of FFXU's that is open beside the window, not a key any mod has bound, not the window's
own `on_key`. A key still down when the field lets go stays from the game until it is released. It is the same the other
way: a key that was down already when the field got the keys (the bound key that opened a chat) does nothing in it until
it is released, or until another key is pressed.

| Input | What it does |
| --- | --- |
| click on a field | gives it the keys, with the caret at the end of its text; the next click puts the caret where it is |
| click anywhere else | takes them away; the game does not get that click |
| Esc | takes them away, and nothing else: the window stays and the Esc menu does not open |
| Enter | calls `on_submit`; the field keeps the keys unless the mod changes that |
| Tab, Shift+Tab | the window's next or previous field, round |
| pad Confirm (South) | gives the keys to the field under the mouse pointer, while the mouse is in use (moved in the last 2.5 s) |
| pad Cancel (East) | takes them away |

The typing comes from a keyboard: this version has no on-screen keyboard, and the mods' windows have no pad cursor, so
a player with only a pad cannot fill in a field. A field also lets go when its window closes, folds or is hidden (the
Esc menu, a movie, a save screen), and when its mod stops. When the game itself stops, its recovery screen covers the
windows: a field that has the keys then keeps them until no key but Esc, Enter or Tab came for one second, so the rest
of a chat line, or a held Backspace, does not press that screen's buttons.

Over the airship's password screen (`show` with `"password"`) a field works the same way. When it lets go, the screen's
own box has the keys again.

**`value`.** A redraw with the same `value` as the last one leaves the typing and the caret alone, so a window may be
rebuilt at any time with a constant `value`, or with the text `on_change` last gave. A `value` that is not the last one
passed replaces the text. To put a text in whatever was passed before, use
`ffxu.ui.set(window, id, text)`; this is how a chat empties its field after sending:

```lua
{"text_input", id = "line", max = 200, on_submit = function(text)
  send(text)
  ffxu.ui.set("chat", "line", "")
end}
```

A mod may filter from `on_change`, for example `ffxu.ui.set("room", "code", string.upper(text))`: the caret stays
where the player types.

**`ffxu.ui.focus(window [, id])`** gives the field `id` the keys, with the caret at the end of its text; without `id`
it takes them from whichever field of that window has them. It answers `true`, or `false` and why (no such window, no
`text_input` of that id). `true` means that the ask was taken, not that the field has the keys: it is looked at once,
at the end of the frame. It does nothing when the window is not on screen then, when another mod's field has the keys,
or when FFXU's own menus, dialogs or text boxes have the input. Each mod's asks are its own: one mod's ask changes
nothing of another's. It counts as a `ffxu.ui.*` call for the UI budget.

A window with `show = "pc_menu"` is over FFXU's Esc menu, which keeps its keys: neither `focus = true` nor
`ffxu.ui.focus` gives a field there the keys. The player's click does.

**Asking again.** Once the player left a mod's field (Esc, a click elsewhere, the pad's Cancel), that mod's asks,
`ffxu.ui.focus` and `focus = true` alike, are not heard until it has asked for nothing for one second. An ask made in
that second is dropped and starts the second again, so a mod that asks from `update` cannot keep the player in a field.
What the player does with the mod ends the wait at once: a click anywhere on its window (not the click that left the
field), a key it bound (`key`), a key over its window (`on_key`), or its action on the Mods page. So "press T to
chat" and a "Chat" button work straight after an Esc.

**Input methods.** Composed text (Japanese, Chinese, Korean) is what UI Toolkit gives a text field: the finished
characters arrive in `on_change`. While a character is being composed, Esc, Enter and Tab are left to the input method.
FFXU does not place the input method's candidate window. When the field loses the keys in the middle of a character (a
click elsewhere, the pad's Cancel, the window hidden), FFXU neither finishes nor keeps the unfinished part: `on_change`
has only had what was finished before. None of this has been tried with a real input method.

**The game's window.** A field keeps the keys when the player switches to another program, and typing goes on in it when
they come back.

## API version 59

`api = 59` in `mod.toml` (lane B599, mp-field-read). Everything in API 1 to 55 stays; a mod at `api = 58` or lower
sees none of the API 59 additions. All of it is read-only and needs no permission: it says what the screen already
shows. It is what a multiplayer mod needs for its Pose message, and any other mod may use it.

### `ffxu.state.leader`: the player's own character

| Field | What it is |
| --- | --- |
| `x`, `y`, `z` | As in API 1: the character the player walks with, in the **game's own field coordinates**. `y` points down (a higher place has a smaller `y`). FFXU mirrors them for its own scene, but never here, so there is no second set. |
| `yaw` | The facing in radians, in (-pi, pi]: the game's own angle. It turns about the vertical axis, and the character looks along `(math.cos(yaw), math.sin(yaw))` on the (`x`, `z`) plane: 0 is +`x`, pi/2 is +`z`. This is the Pose's `facing` as it stands. |
| `speed` | How fast it moves over the ground (`x`, `z`), in game units per second of the **game's** clock, smoothed over the last 0.2 s: the same at any game speed and frame rate. The desktop multiplayer mod measures by the wall clock, so a Pose sends `speed * ffxu.state.speed` (at game speed 2 the body covers twice the ground in a real second). A walk is about 24, a full run about 57; 0 at 0.2 s after it stops, and at once while the game is held (`ffxu.state.paused`: the Esc menu, a pause); `gait` and `motion` keep their last values then. A step faster than 400 units a second is a jump (a room's entrance, a script), not a walk: it starts again from 0. |
| `gait` | The game's own motion speed for it: 0 standing, about 37.7 at a full run, above 18 a run rather than a walk; never above 200. `-1` when it is not known. It is read live, so it can be one update newer than `x`, `y`, `z`. It is what the legs do, `speed` is what the body does: running against a wall has a gait and no speed. |
| `motion` | The motion playing, `character * 65536 + number`, as `motion` events give it. |
| `model` | The model's name in the game's files, for example `"c001"`. It is the game's own character: a walk model picked in FFXU does not change it. |
| `model_id` | The number the multiplayer mods know the character by: 1 Tidus, 2 Yuna, 3 Auron, 4 Kimahri, 5 Wakka, 6 Lulu, 7 Rikku, 8 Seymour (the detailed cutscene models too), and the game's own model id for Jecht (0x20EE), Braska (0x20FA), Yunalesca (0x20F8), Cid (0x2101), Kinoc (0x211B) and Botta (0x20AF). `nil` for any other model (a wetsuit, for one). |

All are `nil` while no character is the player's (the title, most scenes without a walk, a battle with no field
character) or when its place is no number. The host writes these numbers in
place, so a walking leader allocates nothing however many mods run; a
number a mod has read into a local or a table of its own never changes behind its back.

### `ffxu.state.scene`: what the player is in the middle of

| Field | Bit | True when |
| --- | --- | --- |
| `battle` | 1 | a battle runs, until it is decided: the results page after it is `menu`, with `no_player` until the field is back |
| `menu` | 2 | the game's main menu, a save or shop screen, the sphere grid, the name entry, FFXU's own Esc menu, or a battle's results page is open |
| `cutscene` | 4 | a movie plays; or there is a player character without the control and none of `battle`, `menu` and `dialog` says why. It can be set together with `loading`, as in the desktop mod: that mod takes a room change that began so for a script's, not for an exit walked into |
| `dialog` | 8 | a message window is open outside a battle's results page (with or without the control: a sign, a talk, a subtitle) |
| `loading` | 16 | a room change was asked for or is under way, or FFXU's loading screen is up. Characters or assets that load with no room change (the results page does it several times a second) do not count |
| `no_player` | 32 | no character is the player's; also before the game was first read |
| `free` | none set | `bits == 0`: the player can walk about |

`ffxu.state.scene.bits` is the sum, with the bits of the Pose's `state` byte, and can be sent as that byte. It is not
always the number the desktop mod would send: it differs in three ways, each a bit that is set in more cases here.

1. `cutscene` is also set by a movie, with or without a player character: a movie with nobody there is 36 here (4 + 32)
   and 32 on the desktop, which knows no movies.
2. `loading` also covers the room's own load after the request, and FFXU's loading screen. The desktop's is the request for a
   room change alone, which ends when the new room starts to load.
3. `menu` also covers the save screens, the sphere grid, the name entry and FFXU's Esc menu. The desktop's is the game's
   main menu mask alone (the field menu, the shops, the results page).

Bits can be set together (a talk in a battle is 9). Bit 64 (typing) belongs to a mod's own text box: FFXU never sets it,
so add it yourself. The table is looked at every frame, not only on a game update, so opening the Esc menu shows at once.

| Event | When |
| --- | --- |
| `scene_changed(bits, old_bits)` | The bits are not the last frame's. `ffxu.state.scene` already holds the new ones. Once a change, and never for the state the mod loaded in. |

A mod that loads with FFXU runs its file before the game was read, so `bits` is 32 there, and the first real state fires no
event: take it from `ffxu.state.scene.bits` in the first `update`. A mod reloaded during play has it at once.

The room of a Pose is `ffxu.state.room.id` (API 1): it is the game's own room number out of the save block, the same one
the desktop multiplayer mod sends, so there is no second id.

**During a room change** the id follows the game, not the request. `loading` is set as soon as the change is asked for, and
`room.id` still names the room being left while that room fades out (about 12 updates). It changes when the game sets the
new room up, which is also when the request ends. So the id at the first `loading` is not the destination: take the new
room from `map_loaded`, or from `room.id` once `loading` is clear. A Pose sent during the fade is right as it is: the player
still stands in the old room.

### `ffxu.field.actors()`: everybody in the room

A new read-only array on each call, the game's order, one row a character:

| Field | What it is |
| --- | --- |
| `slot` | The character's place in the game's own character table. It stays the same while the character lives, and it is the very number the desktop multiplayer mod counts by: nothing to convert. The array's index is not it. |
| `model` | The model's name, for example `"n023"`. A slot can be given to another character later: match on both. |
| `id` | The game's number for that model (`kind * 4096 + number`: 0 party, 1 monster, 2 person), for example 0x2017 for `"n023"`. The party's detailed models are 0x65 to 0x6C. It is the model key of the desktop mod's scene message as it stands. |
| `x`, `y`, `z`, `yaw` | Place and facing, in the same coordinates and radians as `ffxu.state.leader`. |
| `motion`, `frame` | The motion playing (`character * 65536 + number`) and where it is, in frames of 1/30 s. |
| `hidden` | An event, an effect or a battle hides it, or it is faded out. A character FFXU skips only because it is far from this player's camera is not hidden. |
| `player` | It is the player's own character (the one `ffxu.state.leader` describes). |

Party models, monsters and people only: no weapons, objects or aeons. At most 64 rows; the player's own is always one
of them (the desktop mod's scene message holds 48). A character whose place is no number is left out. The array is empty in
a battle and on its results page, during a room change and with no game loaded. It is built for each call: it
costs 16 steps and 40 more for each row, and allocates: about 110 small blocks a call and
135 more for each row. Read it once an update at most, and keep what you need in locals;
`ffxu.state.leader` costs nothing and is there for the player.

### Example: a Pose, once a second

```lua
-- mod.toml: api = 59. A multiplayer Pose, once a second of the game's clock.
local next_at = 0
ffxu.on("update", function()
  local st = ffxu.state
  local wait = next_at - st.game_time
  if wait > 0 and wait <= 1 then return end   -- more than 1: a load put the clock back
  next_at = st.game_time + 1
  local me = st.leader
  if not me.x then return end                 -- nobody to walk with: st.scene.no_player
  local pose = {
    room = st.room.id, x = me.x, y = me.y, z = me.z, facing = me.yaw,
    speed = me.speed * st.speed, gait = me.gait, state = st.scene.bits, model = me.model_id,
  }
  ffxu.log(string.format("room %d at %.1f %.1f %.1f facing %.2f speed %.1f gait %.1f state %d model %s",
    pose.room, pose.x, pose.y, pose.z, pose.facing, pose.speed, pose.gait, pose.state, tostring(pose.model)))
end)
```

## API version 60

`api = 60` in `mod.toml` (lane B600, mp-figures; 56 to 59 are the other multiplayer lanes'). Everything in earlier
versions stays; a mod at a lower `api` sees none of the additions below.

### `ffxu.field.figure`: other players in the room

A figure is a party member drawn beside the leader, moved by the poses the mod passes on as it receives them. It is
drawing only: no actor of the game, no collision, nothing the game's scripts can see and nothing in a save.

| Name | What it does |
| --- | --- |
| `ffxu.field.figure{ model, name, color, visible }` | Makes a figure and returns its handle, or `nil, why`. `model` is needed: 1 Tidus, 2 Yuna, 3 Auron, 4 Kimahri, 5 Wakka, 6 Lulu, 7 Rikku, and from [API 71](#api-version-71) on 8 Seymour, 0x20EE Jecht, 0x20FA Braska, from [API 72](#api-version-72) on 0x20F8 Yunalesca, 0x2101 Cid, 0x211B Maester Kinoc, 0x20AF Botta. `name` is the tag over the head (one line, cut to 24 letters, none when empty), `color` the tag's, `0xRRGGBBAA` (white), `visible` true unless given. |
| `f:pose{ t, room, x, y, z, facing, speed, gait }` | Passes on one received pose: `true`, or `false, why`. |
| `f:set{ name, color, model, visible }` | Changes what is given: `true`, or `false, why` and nothing is changed. A new model is swapped in when it is loaded. |
| `f:remove()` | Takes the figure out for good: `true`. Every later call on it answers `false, "removed"`. |

A pose's fields, all numbers, in the game's own coordinates (as `ffxu.state.leader`, y down):

- `t`: the sender's clock in milliseconds. Only its differences count, so it needs no agreement between machines.
- `room`: the map id the sender is in (`ffxu.state.map`), 0 to 65535.
- `x`, `y`, `z`: where the sender's leader stands.
- `facing`: radians, as the game keeps it (0 looks along +x, a quarter turn along +z), within 4 pi either way; 0 when left out.
- `speed`: units a second, 0 to 2000; 0 when left out.
- `gait`: the game's walking pace, 0 to 200: above 18 is a run and 0 is standing; left out (or -1), the host decides from
  `speed`.

What the host does with them:

- **Playout.** The figure is drawn 100 ms behind the newest pose and moves between poses on every frame, so 10 to 20
  poses a second are enough and late, doubled or reordered ones do no harm. Of two poses with the same `t` the one passed
  on last counts. When poses stop it goes on along its `facing` at its `speed` for 250 ms and then stands. A jump of more
  than 60 units is a teleport, not a slide. A standing player needs only about one pose a second. A `t` that goes back
  (the sender's clock was put back) is followed at once from 5 seconds, after four poses from one second, and after
  the time itself below that.
- **Silence.** The host never takes a silent figure out: it stands where its last pose left it until the mod hides or
  removes it, so watch for players who are gone.
- **Feet.** They stand on the room's walk mesh where one is within 4 units above or below the received height (the
  nearest, where there are several). Where the ground rises or falls away from a received height that does not follow it,
  they stay on that ground, and beside the walk mesh at the height of its nearest edge; where the received height leaves the ground
  (a lift, a ladder, a jump) they take the received height.
- **Moves.** The member's own standing, walking and running motions, faded from one to the next.
- **Rooms.** A figure shows only while its newest pose names the room the player is in.
- **Hidden** in a battle, blitzball, a cutscene, a movie, a room load (with the black a Remastered room is held under
  until its plants are ready), the game's full-screen menus, the save screens
  and the name entry. The tag also hides under the pause menu and the map, while its figure's head is off the screen, and
  where it would lie over the HUD.
- **Tags.** They stay whole on the screen and never lie on one another or on the leader's head: the nearest figure's tag
  keeps its place, the others move up (or down at the top of the screen), and a tag that moved up has a thin line in its
  colour down to its figure's head. A tag that would have to pass more than four others fades out until there is room.
  Tags show through scenery on purpose, so a friend behind a bush or a wall is found; they stand on a dark plate, and
  light colours read best on it.
- **Looks.** Classic draws the standard field model. Remastered draws the HD one while high-detail field models are
  on, else the standard one (also when the HD one cannot be made), with that look's light and shadows. Figures do not
  blink, have no blob shadow, and their cloth and hair do not swing.

A name is read for at most 256 characters, those that draw nothing included.

Limits: 8 figures a mod (`"too many figures"` for the ninth) and 16 over all mods. A stopped, reloaded or switched-off
mod's figures go at once. A model that is not in the list is `"model not supported yet"`. A field of the wrong kind
(text for a number) is an error of the mod; a number out of range is a refusal with its reason. Each call costs a few
steps of the mod's budget.

```lua
-- one figure walking a circle round the place the leader stood when the room was entered
local f, why = ffxu.field.figure{ model = 7, name = "Rikku", color = 0xFFAA33FF }
if not f then ffxu.log(why) return end
local at, room
ffxu.on("update", function()
  local s = ffxu.state
  if not s.leader.x then return end                   -- no leader in this room (yet)
  if room ~= s.map then room, at = s.map, { x = s.leader.x, y = s.leader.y, z = s.leader.z } end
  local t = os.clock() * 1000
  local a = t / 1000 * 0.8                            -- radians: 20 units out, 16 units a second
  f:pose{ t = t, room = room, x = at.x + 20 * math.cos(a), y = at.y, z = at.z + 20 * math.sin(a),
          facing = (a + math.pi / 2) % (2 * math.pi), speed = 16 }
end)
```

## API version 61

`api = 61` in `mod.toml` (lane B611, mp-battle-api). Everything in API 1 to 60 stays; a mod at `api = 60` or lower sees
none of the API 61 additions.

### `ffxu.battle_sync`: one battle in several games

Every game of a shared battle plays the whole battle itself, from the same start: the same random numbers, the host's
save, the same formation. After that only the players' commands travel. A hash after each turn shows whether the games
still agree. FFXU starts, holds and restores; the mod decides who plays whom and carries the messages over its
[`ffxu.net`](#api-version-56) link.

**Who may.** A call that does something needs all of these:

1. `mod.toml` says `net = true` and `shared_battle = true`. The second is a key of its own because a guest plays on the
   host's save.
2. The player turned on Settings › Mods › **Allow network mods**.
3. The mod holds the battle: `acquire()`, which needs the first two only. One mod at a time does.

Without them `acquire`, `arm`, `set_seats`, `apply_start`, `begin`, `go`, `command`, `plain` and `abort` answer
`false, why`, and `start_message`, `fiend` and `fiend_command`, which answer with a value, `nil, why`. `release` asks
only whether the mod holds the battle (`false, why`).

`supported`, `read_start`, `status` and `poll` only read, and ask for none of the three: any mod at `api = 61` or
higher may call them. `read_start` reads the bytes it is given, and tells neither the save nor the random numbers in
them. `poll` gives a mod that does not hold the battle an empty list.

| Name | What it does |
| --- | --- |
| `bs.supported()` | read-only `{ parity1, parity2, hash_no_cues, fiend_seats, overdrives, duel_auto_life, data_hash }`: what this game can do. `duel_auto_life`: a duel's opponent block may have the flag 0x80 ([Auto-Life](multiplayer-duels.md#auto-life)). `parity1` and `parity2` are the rules 1 and 2 of `arm`: use one only when every player's game has it. `overdrives`: this game can hold an Overdrive for the player who plays it and take their result, for a mod at `api = 64` or higher ([`ffxu.overdrive_sync`](#api-version-64)). `data_hash` is a digest of the commands, items and monster moves in memory, nil before the game has read them. It is worked out once for a running game, and again after a mod was loaded or stopped or changed its files. Two FFXU games with different ones play different battles |
| `bs.acquire()`, `bs.release()` | take and give back the shared battle. Releasing it ends the sharing |
| `bs.arm(role [, rules])` | `"host"`: this game's own battles are shared from now on and wait, loaded, for `go`. `"guest"`: `apply_start` may be used. `nil`: nothing is shared any more. `rules` is the host's byte, a sum of 1 (ParityV1: every game begins the battle from the same random numbers), 2 (ParityV2: the monsters choose from random numbers of their own, which nothing on the screen can change; 1 comes with it) and 128 (HashNoCues). Between FFXU games use 3. Needs an open link. A mod that is armed may arm again with another role or other rules, without `nil` in between; the seats stay. A battle of the player's own that waits then, before its `starting` was polled, is let go and played alone. Refused while a battle is shared |
| `bs.set_seats(t)` | who commands each actor: `t[slot]` is `"local"` (this player), `"remote"` (another one), `"host"` (nobody is left for it, the host decides) or `"ai"` (the game itself, as for a slot left out). Slots: party and aeons 0 to 17, monsters 20 to 27. It may change at any time |
| `bs.start_message{ battle =, flags =, seats = }` | host, after `starting`: the battle's Start as the protocol has it, or `nil, why`. `battle` is the number the players give it, `flags` the protocol's flag byte without the first strike, `seats[slot]` the player id of each actor. The random numbers and the save come from the game |
| `bs.read_start(body)` | what a Start says, read-only: `{ battle, label, map, formation, flags, rules, first_strike, seats, playable, why }`, or `nil, why` when it is none. `playable` is false, with `why`, for rules this game does not know |
| `bs.apply_start(body)` | guest: play it as soon as the game can. The player's own save is put away first; without that no battle starts |
| `bs.begin(label [, first_strike])` | begin a battle of this game's own, on the player's own save: below |
| `bs.go(battle)` | let the battle begin, once every game is `loaded`. It may come early. 0: whichever waits |
| `bs.command(turn, actor, block [, gil [, options]])` | the command for an actor's turn, 72 bytes from another player |
| `bs.plain(turn, actor [, options])` | the same with the choice left to the game: for a player whose time is up or who left |
| `bs.fiend(actor)` | what the monster in that slot can do now, for a window to choose from (below), or `nil, why` |
| `bs.fiend_command(actor, id [, targets])` | the 72-byte block for one of those moves, or `nil, why` |
| `bs.overdrive_result(body)` | from `api = 64` on: another player's Overdrive result, as it came: `true`, or `false, why`. The same as `ffxu.overdrive_sync.apply_result` ([API 64](#api-version-64)): it asks whether the mod holds the Overdrives (`arm` there), not the battle |
| `bs.poll([max])` | what happened, oldest first: a list of up to `max` events (64 at most, the default) |
| `bs.status()` | `{ owner, role, phase, battle, turn, actor, hash, borrowed, conflict }`. `phase`: `off`, `armed`, `asked`, `loading`, `loaded`, `running`. `conflict`: what `arm` would refuse for |
| `bs.abort([why])` | the running battle is shared no more and this player plays it on alone. The role and the seats stay for the next one |

`options` is `{ own = true }` for this player's own word (a command for a `local` actor is refused without it, since it
can only have come from another game) and `{ point = 2 }` for the actor's second menu point in that turn (a Switch out
and in again makes one). Without `point` it is the first that has no command yet. **The first command for a menu point
wins**; a second one is refused. A command that comes early waits for its menu point.

### Events

Every event has `kind` and `battle` (0 while a host has not numbered it).

| `kind` | Fields | Meaning |
| --- | --- | --- |
| `starting` | `label`, `rules`, `first_strike` (`"party"`, `"fiends"` or nil) | a shared battle starts here. A host sends its Start now |
| `loaded` | | it is loaded and waits for `go` |
| `began` | | it began |
| `turn` | `turn`, `actor`, `hash` | an actor's turn was accepted. Send the hash, and compare |
| `menu` | `turn`, `actor`, `point`, `seat` | that turn needs a command, from who has the `seat` |
| `local` | `turn`, `actor`, `point`, `block`, `gil` | this player chose in the game's menu. Send it to the others |
| `unfit` | `turn`, `actor`, `point`, `why` | the command given for that menu point is none the actor could have been given then. It was not used: the game chose, in every game alike. Nothing is to be sent |
| `ended` | `result` (`victory`, `escape`, `defeat`, `aborted`, `left`, `unknown`), `turn`, `hash` (the last turn's), `save_hash` | the battle is over. `save_hash` is for the protocol's End: of the save as the battle left it, before the results pay, without the play time; 0 where there is none to compare (a game over, `aborted`, `left`, `unknown`) |
| `restored` | `exit`, `spoils` (`gil`, `items[id]`, `ap[character]`) | a guest's own save is back, with what it won |
| `fault` | `why` | the battle is shared no more. The player was told |
| `refused` | `why` | the battle `begin` had answered `true` for did not begin after all |

`save_hash` came during [API 72](#api-version-72), after progress build 303, and mods of every version get it. An older
FFXU leaves it out (nil), API 72 or not: take `e.save_hash or 0`.

A `local` seat for a monster gives a `menu` event and no window, as the game has none for monsters: draw one from
`bs.fiend`, then give the block to `bs.command` with `{ own = true }` and send it.

**Beginning a battle.** `bs.begin(label, first_strike)` is for a battle that no step of the player's leads to: a fiend
of the mod's own that touched somebody. `label` is `map * 65536 + formation`, as `ffxu.encounters.zone` gives it
([API 63](#api-version-63)). `first_strike` is `"party"`, `"fiends"` or nil, where the game rolls for it as in any battle.
It is a random battle to the game, and `ffxu.encounters.set` and `hold` do not touch it.

- **Armed as `"host"`** the battle is shared as any other of this game's own: `starting` comes, and it waits for `go`.
- **Armed as `"guest"`** it is this player's alone and no event tells of it, for rooms where everybody fights for
  themselves.
- `true` means that the game was asked. It answers `false, why` while nothing is armed, a battle is shared or on its
  way, or the player is in a battle, a menu, a talk, a cutscene, a room load or a pause: another player's doing may
  call for a battle at any moment of this one's. So it does for a label the game's tables do not have, and for a host
  while `arm` would be refused.
- The game looks once more in the moment the battle would begin. If the player opened a menu or left the room by then,
  a `refused` event says so. Nothing is tried again.

**What a player who commands a monster can do.** `bs.fiend(actor)` is `{ actor, moves, targets }`. Each of `moves` is
`{ id, name, mp, usable, scope, targets }`: `scope` is `one`, `group`, `side`, `self` or `none`, and its `targets` are
the choices, each a list of the slots that would be hit. The outer `targets` are all slots any usable move reaches.
`fiend_command` takes one of these choices, or one slot of it as a number, and needs none where there is only one.

### What a guest risks, and the ways out

A guest plays on the host's save. FFXU keeps the player's own in memory, refuses every save and every edit meanwhile,
and puts it back whole after the battle, with the gil, the items and the AP of a win
([multiplayer-save-borrow.md](multiplayer-save-borrow.md)). None of this needs the mod:

- **The sharing ends**, every seat is the game's again and the player plays the battle on alone, when the mod stops, fails
  or is reloaded; when its link closes or comes back as another session (a connection that resumes ends nothing); when
  **Allow network mods** is turned off; when the player picks Esc › Quit… › **Leave the shared battle**; when the mod has
  not said `go` 300 s after the start (`apply_start`, a host's `starting`; a mod gives up itself, at the protocol's 120 s);
  when it leaves 1,024 events unread.
- **A win stays won.** When the sharing ends after the battle, with its results still open, or the host's next Start comes
  then, the player's own save is back once they are closed, with what the battle brought. That Start is tried for 12 s, like
  any other.
- **A load or the way to the title** leaves the battle, and the player's own save is back before either.
- **A start that finds no moment** (a menu is open, a room loads) is tried for 12 s and then given up with a `fault`.

**While a battle is shared** the game runs at ×1, nothing pauses it (the Esc menu opens over it), and the speed booster
and Supercharge are off. What the player had comes back afterwards. `ffxu.autobattle.take_over` and
`ffxu.data.override_file` are refused from `arm` on, `ffxu.cheats` and `ffxu.equip_marks.set` during the battle: the other
games would not have the change. A mod that plays the auto-battle is in nobody's way: it steps aside at `arm` and has
its takeover back once nothing is armed any more ([API 70](#api-version-70)). `arm` is refused, with its name, while a
mod replaces game files, or while file mods, the enemy editor's changes or Supercharge are in use. `start_message` and
`apply_start` ask again, as the player can switch one on later: a host should `abort` then, or the battle waits its 60
s.

**Other players are strangers.** FFXU checks a Start's every length and count, and of a command its length, its actor,
its entries, the ids and the target slots; the actor must have a seat of another player, and the turn may be at most 64
ahead. When its menu point comes, the command is held against the running battle: what the actor has, can pay for and can
aim at. One that does not fit becomes the game's own choice, with an `unfit` event. The mod checks what only it knows: that the sender is the one who has the seat, and that a Start came from the
host.

**Overdrives.** An Overdrive whose score is made while it plays (Tidus's timing, the reels) comes out differently in another
game, unless the mod shares it with [API 64](#api-version-64). When it does not, the hashes differ, and the mod should
`abort`.

**Not here yet:** members who join a running battle. Duels came with [API 73](#api-version-73).

### Example

A whole co-op battle for two players who are in one room already (joining one is `ffxu.net`'s part). The messages are the
protocol's own, on its battle channel: Start, Ready, Go, Cmd and Hash. The host plays the party's first member, the guest
the other two.

<!-- ModBattleSyncApiTests runs this block with two games: keep it whole. -->
```lua
-- mod.toml: api = 61, net = true, shared_battle = true, and [settings] host = true on one side, false on the other
local bs, host = ffxu.battle_sync, ffxu.settings.host
local link = assert(ffxu.net.connect{ name = host and "Tidus" or "Yuna" })
local START, READY, GO, CMD, HASH = 1, 2, 3, 4, 5
local number, hashes = 0, {}

local function send(payload)          -- Relay: channel 3, to everyone in the room, no flags
  link:send(ffxu.bytes.writer():u8(6):u8(3):u32(0):u8(0):bytes(payload):str())
end
local function short(kind, battle, a, b)
  send(ffxu.bytes.writer():u8(kind):u32(battle):u32(a):u32(b):str())
end

ffxu.on("net_state", function(state)
  if state ~= "up" or bs.status().role then return end
  assert(bs.acquire())
  local ok, why = bs.arm(host and "host" or "guest", host and 3 or nil)
  if not ok then ffxu.ui.toast("Not sharing battles: " .. why) return end
  local mine, theirs = host and "local" or "remote", host and "remote" or "local"
  bs.set_seats{ [0] = mine, [1] = theirs, [2] = theirs }
end)

local here = {}                       -- what happens in this game
function here.starting()
  hashes = {}
  if not host then return end
  number = number + 1
  send(assert(bs.start_message{ battle = number, flags = 1, seats = { [0] = 1, [1] = 2, [2] = 2 } }))
end
function here.loaded(e) if not host then short(READY, e.battle, 0, 0) end end
function here.turn(e) hashes[e.turn] = e.hash short(HASH, e.battle, e.turn, e.hash) end
here["local"] = function(e)
  send(ffxu.bytes.writer():u8(CMD):u32(e.battle):u32(e.turn):u8(e.actor):bytes(e.block):i32(e.gil):str())
end
function here.ended(e) ffxu.log("battle " .. e.battle .. ": " .. e.result) end
function here.restored(e) ffxu.log("my own save is back, and " .. e.spoils.gil .. " gil") end
function here.fault(e) ffxu.log("shared no more: " .. e.why) end

local there = {}                      -- what the other game says
there[START] = function(r, body)
  if host then return end
  local ok, why = bs.apply_start(body)
  if not ok then ffxu.log("cannot join this battle: " .. why) end
end
there[READY] = function(r) if host then local battle = r:u32() bs.go(battle) short(GO, battle, 0, 0) end end
there[GO] = function(r) if not host then bs.go(r:u32()) end end
there[CMD] = function(r)
  local battle, turn, actor, block, gil = r:u32(), r:u32(), r:u8(), r:bytes(72), r:i32()
  if r:ok() and battle == bs.status().battle then bs.command(turn, actor, block, gil) end
end
there[HASH] = function(r)
  local battle, turn, hash = r:u32(), r:u32(), r:u32()
  if hashes[turn] and hashes[turn] ~= hash then bs.abort("the games came apart in turn " .. turn) end
end

ffxu.on("frame", function()           -- not "update", which waits while a room loads
  for _, message in ipairs(link:poll()) do
    local r = ffxu.bytes.reader(message)
    if r:u8() == 0x89 then            -- Relayed: from, channel, flags, sequence, time, and the payload
      local from, channel = r:u32(), r:u8()
      r:skip(17)
      local body = r:bytes()
      local act = r:ok() and channel == 3 and there[body:unicode(1)]
      if act then act(ffxu.bytes.reader(body:sub(2)), body) end
    end
  end
  for _, e in ipairs(bs.poll()) do
    if here[e.kind] then here[e.kind](e) end
  end
end)
```

A real mod also checks who a message is `from`, puts a limit on every wait (the protocol's are 12 s for a start, 120 s from
it for `go` and the player's own time for a turn, after which `bs.plain` goes to all), and compares the hash the other game
sent first too.

## API version 62

Marks of players and spots: map markers with a heading and a time to live, and labels that stand in the 3D field. Nothing
here writes to the game; it is only drawn over it, so no permission is needed. Each call counts against the handler's
budget.

### Map markers: players, pings and waypoints

`ffxu.map_markers.set(id, spec)` (API 37) takes more in a mod of API 62 or newer:

| Field | What it does |
| --- | --- |
| `icon` | Also `"player"` (an arrow with a `heading`, a ring without one; cyan; drawn smaller while it is right beside the player's own arrow), `"ping"` (a coral dot; with a `ttl` a small ring spreads from it, without one it is still) and `"waypoint"` (a pin whose tip stands on the spot; green). `color` changes any of them. These three are drawn exactly where they stand: the map moves crowded chests and people apart, but not them. A `"player"` lies over the other two whichever was set first, and a ping under a player's arrow has a larger ring, so it still shows. |
| `heading` | The way it faces, in radians: 0 is the field's +x, and it turns towards +z, as the game's own yaw does. `"player"` turns with it; every other icon stays upright and gets a small pointer beside it. On the minimap's rim the pointer shows the way to the marker instead. |
| `over_fog` | `true` draws it where the map's fog still hides the room (default `false`: it shows once that part is uncovered). |
| `pinned` | As before, but `true` by default for `"player"`, `"ping"` and `"waypoint"`: beyond the minimap's edge they stay on its rim. |
| `ttl` | Seconds until it goes by itself (over 0; an hour at most). It fades over its last second. Setting the marker again starts the time again, and setting it without a `ttl` makes it stay. The time is real time: a pause does not stop it and the game's speed does not change it, so a ping lasts as long for every player. |

A mod of API 62 or newer may hold 64 markers over every room, and all mods together 128. While fewer than 128 are held in
all, older mods keep their own limits: 16 a mod and 64 between them. The room map still names 24 things at most (API 37). A `set` past a limit raises an error, as before; a marker whose `ttl` is over has freed
its place. Rows of `ffxu.map_markers.list()` also have `heading`, `over_fog` and `ttl` (as it was given, not what is left).

### `ffxu.world.label`: a label in the field

`ffxu.world.label(spec)` stands a short text, an icon or both over a point of the 3D field, and returns its handle.

| Field | What it does |
| --- | --- |
| `x`, `y`, `z` | The point, in the game's field space (y down), as `ffxu.map_markers` takes it. The label stands just over it, so take a person's height (about 18) off `y` for a name over a head. Required. |
| `room` | The room it stands in, as `ffxu.state.map` gives it (default: the room of this moment; needed while no room is known, as when the mod's file runs at start-up). In other rooms the label is kept and not drawn. |
| `text` | A string or a number, one line of at most 24 characters; a longer one is cut, and the last of the 24 is then an ellipsis. Drawn as it is: tags in it mean nothing. |
| `icon` | A map marker's icon name, `"star"` to `"waypoint"`. A label needs a `text` or an `icon`. |
| `color` | `0xRRGGBB`, `"#rrggbb"` or a HUD palette name, for the text and the icon (default near white). |
| `size` | `0.5..2` against the usual size (default 1; clamped). |

| Name | What it does |
| --- | --- |
| `label:set(spec)` | Changes the fields `spec` names and keeps the others; `icon = false` and `text = ""` take that part away. `true`, or `false, why` when the label was removed. |
| `label:remove()` | Takes it away. `true`, or `false` when it was gone already. |

- A mod may hold 32 labels over every room; one more gives `false, why`, and so does a label without `room` while no room is
  known. All of a mod's labels go when it stops.
- A label gets smaller with the distance, down to a readable size. Walls do not hide it. Labels that would lie on one
  another (two of one spot) stand over one another, the older one lowest.
- Labels are hidden in battles and their results, under menus, the room map, movies and save screens, and while a room
  loads; in a cutscene or a talk they fade out, and when a room fades in from black they come up with the picture. They are drawn under the game's own windows, take no clicks, and one that
  would lie over the minimap, another part of the HUD, a mod's HUD group or its anchored window is not drawn until it is clear.
- A wrong field raises an error and changes nothing. `set` is cheap: a moving player's label can be set every update.

<!-- ModWorldMarks tests run this block: keep it whole. -->
```lua
local HEAD = 18                                   -- about a person's height; y points down
local label

local function moved(p)                           -- when a peer's new place arrives
  ffxu.map_markers.set("peer", { room = p.room, x = p.x, y = p.y, z = p.z, icon = "player", heading = p.yaw,
    label = p.name, over_fog = true })
  if label then
    label:set{ room = p.room, x = p.x, y = p.y - HEAD, z = p.z }
  else
    label = ffxu.world.label{ room = p.room, x = p.x, y = p.y - HEAD, z = p.z, text = p.name, icon = "player" } or nil
  end
end

local function pinged(p)                          -- a spot someone points at, for five seconds
  ffxu.map_markers.set("ping", { room = p.room, x = p.x, y = p.y, z = p.z, icon = "ping", ttl = 5, over_fog = true })
end

-- The file itself runs before the game was read (ffxu.state.map is -1 then): the first marks wait for a room.
ffxu.on("room_enter", function(room)
  local peer = { room = room, x = 0, y = 0, z = 40, yaw = 0, name = "Lulu" }
  moved(peer)
  pinged(peer)
end)
```

## API version 63

`api = 63` in `mod.toml` (lane B614, mp-encounters). What players who walk together need of the game: a guest without
random battles of their own, a random battle that waits until the others know of it, and a way to the host's room.
Everything before stays; a mod at `api = 62` or lower sees none of it.

**Who may.** Reading (`enabled`, `zone`) needs no permission. Every other call answers `false, why` unless `mod.toml` says
`shared_battle = true` and the player turned on Settings › Mods › **Allow network mods**. `shared_battle` needs `net = true`
beside it: without it the mod does not load. No relay is needed, so a mod whose link is down can still let go.

| Name | What it does |
| --- | --- |
| `ffxu.encounters.enabled()` | `true` when random battles can come, else `false` and who says no: `"game"` (its own switch, or a script of the room that has them off now), `"player"` (the encounter booster), `"gear"` (somebody wears No Encounters) or the id of a mod. `nil, why` while no game runs. It does not say whether this place has any: that is `zone`. |
| `ffxu.encounters.set(on)` | `false`: no random battles while this mod runs. `true`: the mod takes that back. |
| `ffxu.encounters.hold(on)` | `true`: a random battle that comes waits, and `encounter_roll` tells this mod. `false`: the one that waits now starts, and later ones start as always. One mod at a time: `false, "<id> holds them"` for another. |
| `ffxu.encounters.zone([room])` | The random battles of a room (`ffxu.state.map`'s number; the player's own room without one), from the game's own tables, or `nil, why`. Read-only: below. |
| `ffxu.field.warp(room, entrance)` | Takes the player to an entrance of a room (0 without one). `true` when the game was asked, else `false, why`: below. |

| Event | When |
| --- | --- |
| `encounter_roll(label, seconds)` | A random battle waits, for `seconds` more at most. Only the mod that holds is told, once a battle. `label` names it as `map * 65536 + formation` (`nil` if it cannot be read). |

**Nothing stays behind.** FFXU never writes the game's own switch. While a mod says no, FFXU answers the game's roll with "no
battle", and when the mod stops, fails, reloads or is switched off, or mods or the player's switch go off, the game's own
word counts again at once: also when a script changed it meanwhile. After the player's switch went off and on again, a mod
has to ask again.

**A held battle always starts.** It waits 8 seconds at most, of real time, and then starts by itself. It starts at once when
its mod lets go or stops, for whatever reason. While it waits, the player cannot open the field menu and no other battle
comes; a room change drops it, as the game does with any battle that has not begun. `hold(false)` followed by `hold(true)`
starts this one and holds the next.

**Story battles are never touched**, by `set` or by `hold`: neither those a script starts nor a formation a script forces.

**A zone** is `{ room, map, groups }`. `map` is the number the game's encounters go by, which is not the room's (`nil`, with
no groups, for a room without random battles). Each group is a part of the room: `rate` (0: only scripts start its
battles), `level` (the battle map) and `formations`, each `{ id, weight, label }`. A formation's chance is its `weight`
against the group's sum; no battle comes while the sum is 0. Where the player is it is the weight now, which the room's
script may have changed; for any other room it is the default, which the game sets when the room is entered. In a few rooms
every default is 0 (86 to 88, 267, 268 and 335), and room 223's script moves its battles to other maps, which `zone` does
not tell.

**`warp` answers the player's choice and nothing else.** Call it from the mod's own key or button, never from a message or a
timer: another player must not be able to move this one. It is refused in a battle, a menu, a cutscene, a talk, a room
load or a pause, for the title and opening rooms (23, 348, 349), for the game over screen (292), for 399 (it resets the
game), for the Eternal Calm scenes (393 to 398, which end the game here), for the leftover rooms 0, 1 and 2 (no way leads
out of 0) and 230, 240, 321 and 352 (the game never leads there), for 365 (a scene on a snowmobile with no way out,
which the autosave would load again), for rooms the game cannot load, and for an entrance the room does not have. A room
it accepts can still be wrong for the story: the game's scripts run there as they would for anyone who walked in.

<!-- ModEncounters tests run this block: keep it whole. -->
```lua
-- mod.toml: api = 63, net = true, shared_battle = true
local enc = ffxu.encounters
local host = { room = 97, entrance = 0 }          -- where the host is, as their last message said
local following = false

ffxu.keys.bind("follow", "H", "Follow the host")
ffxu.keys.bind("join", "J", "Go to the host's room")

ffxu.on("key", function(name)
  if name == "follow" then                        -- a guest has no random battles of their own
    local ok, why = enc.set(following)
    if ok then following = not following end
    ffxu.log(ok and (following and "following" or "on my own") or "no: " .. why)
  elseif name == "join" then                      -- only ever on the player's own key
    local ok, why = ffxu.field.warp(host.room, host.entrance)
    ffxu.log(ok and "on the way" or "cannot go: " .. why)
  end
end)

-- a host: each random battle waits until the guests know of it
local ok, why = enc.hold(true)
if not ok then ffxu.log("no: " .. why) end

ffxu.on("encounter_roll", function(label, seconds)
  ffxu.log("battle " .. tostring(label) .. " waits " .. seconds .. " s at most")
  -- send the label to the guests here, and do this when they have answered:
  enc.hold(false)                                 -- this one starts now
  enc.hold(true)                                  -- the next one waits again
end)
```

## API version 64

`api = 64` in `mod.toml` (lane mp-overdrive). Everything before stays; a mod at `api = 63` or lower sees none of it.

### `ffxu.overdrive_sync`: the Overdrives of a shared battle

The score of an Overdrive is made while it plays: Tidus's timing, Auron's buttons, Lulu's turns, Wakka's reels. In a
battle several games play together only the player who commands the character may play it. That game tells the result;
every other game holds the Overdrive at the point where it asks for the score, with nothing to press, and goes on with
the same score and from the same place of the battle's random numbers.

**Who may.** `mod.toml` says `net = true` and `shared_battle = true`, and the player turned on Settings › Mods › **Allow
network mods**: the same gate, with the same reasons, as for [`ffxu.battle_sync`](#api-version-61) and
[`ffxu.encounters`](#api-version-63). Otherwise every call answers `false, why` (`nil, why` where it gives a value), but for
`poll` and `status`, which only read. One mod at a time holds the Overdrives: the one that called `arm`.

**Beside `ffxu.battle_sync`.** `bs.supported().overdrives` is true in a game that has this API, for the players to compare.
`bs.overdrive_result(body)` is `od.apply_result(body)` under another name. The two are held apart: `bs.acquire` does not
hold the Overdrives and `od.arm` does not hold the battle. So when the sharing ends before the battle does (a `fault` event,
`bs.abort`, `bs.release`), call `od.disarm()` too: else the Overdrives of a battle that is played on alone still wait for a
result, up to `timeout` each.

| Name | What it does |
| --- | --- |
| `od.arm{ actors =, battle =, timeout = }` | holds the Overdrives for this mod: `true`, or `false, why`. `actors`: the characters played **here**, a list of 0 (Tidus) to 6 (Rikku), empty for none. `battle`: the room's number for the battle that runs shared, else for the next one. `timeout`: seconds a held Overdrive waits for its result, 1 to 600 (default 60). Call it again when the seats change or a new battle gets its number. It takes effect at the next battle's start: a battle that runs already when the first `arm` comes is not shared |
| `od.disarm()` | lets go of them |
| `od.apply_result(body)` | gives this game another player's result, as it came: `true`, or `false, why`. It may come before this game's Overdrive has begun, and then counts even if the character's seat moves to this game first. The first one for an Overdrive counts |
| `od.poll([max])` | what happened since the last call, oldest first (below) |
| `od.status()` | `{ armed, owner, queued, battle, chr, seq, remote, open }`: `chr` to `open` only while a mini-game is up (`open` in seconds), `queued` the results that wait for their Overdrive |
| `od.encode_limit(t)`, `od.decode_limit(body)` | a **Limit** body (22 bytes) from and to `{ battle, chr, seq, count, x, y }`; `nil, why` for one no mini-game gives |
| `od.encode_reel(t)`, `od.decode_reel(body)` | a **Reel** body (302 bytes) from and to `{ battle, chr = 4, seq, symbols, time, start, brnd }` |

`od` stands for `ffxu.overdrive_sync`. A result's `body` in an event is ready to send, so most mods need no codec call.

| Event (`kind`) | Fields |
| --- | --- |
| `overdrive_open` | `battle`, `chr`, `seq`, `remote`: a mini-game began. `remote` is true when another player plays it. `seq` counts the character's mini-games in this battle, from 1 |
| `overdrive_result` | the same, and `count`, `x` (the time left), `y` (the limit), `from`, `send`. With `send` true the result is this game's to tell, and `body` is the message |
| `overdrive_off` | `why`: this mod no longer holds the Overdrives, though it did not ask for that |

`battle` is nil for a battle the mod gave no number. `from` is `"player"` (played here), `"owner"` (applied),
`"timeout"` (nobody's in time), `"release"` (the sharing ended) or `"handover"` (the character's seat came to this game
while it was held: a miss this game decides for all, so `send` is true).

**The messages** are the desktop multiplayer mod's, on its battle channel, little-endian. Limit: `u8 11`, `u32 battle`,
`u8 chr` (0, 2 or 5), `i32 seq`, `i32 count` (0 a miss, 1 a hit, Lulu's hits up to 16), `f32 x`, `f32 y`. Reel: `u8 12`,
`u32 battle`, `u8 4`, `i32 seq`, 12 symbols, `f32 time`, `f32 start`, 68 `u32` random words. Any other length, a number that
is not finite or symbols that break the rule below are refused, here and once more by the native side before the game sees
them. Whether the **sender** may play that character is for the mod to check.

**The 12 symbols** are four spins of three, one for each of Wakka's reels: Element (symbols 1 to 3), Attack (4 to 6), Status
(7 to 9) and Aurochs (10 to 12). A spin that ran has three symbols of 0 to 10, one that did not has 255 three times. A mix of
the two in one spin is refused, and so are reels where no spin ran. The game fills only the spin of the reels that were
chosen, so Attack Reels begin with `255, 255, 255`. A result without the spin of the reels that are up in this game is no
result: `apply_result` answers `false, why`, one that came early is dropped, and the reels go on waiting.

**A miss** has `count` 0. Another host may send one with `x` and `y` both 0. It is applied unchanged, so all games that apply
it stay the same, but it is not harmless: the game divides Tidus's and Auron's damage by twice the limit, and with a limit
of 0 the hit comes out as -9999, which heals the foe. A miss FFXU decides has the mini-game's own limit as `y` and does a
miss's damage. Only the one at a `"handover"` is sent; after a `"timeout"` or a `"release"` it is this game's alone, and the
battles may differ from there on. In a room with other hosts, use a long `timeout` and let the host decide.

**A battle never waits for good.** Without a result in time a held Overdrive is a miss, and Wakka's reels stop by
themselves. So it is when the mod disarms, stops, fails, reloads or is switched off, when **Allow network mods** goes off,
when the player loads a save, and when FFXU itself stops answering for 10 s. The rest of that battle is then played here.

```lua
-- mod.toml: api = 64, net = true, shared_battle = true
local od = ffxu.overdrive_sync

-- The host's start came: the room's number for the battle, and the characters this player commands.
function shared_battle_begins(battle, mine)
  local ok, why = od.arm{ actors = mine, battle = battle }
  if not ok then ffxu.log("overdrives are not shared: " .. why) end
end

-- A message from the player who commands the character (kind 11 or 12).
function from_peer(body)
  local ok, why = od.apply_result(body)
  if not ok then ffxu.log("result refused: " .. why) end
end

local function send(body) ffxu.log("to the others: " .. #body .. " bytes") end -- ffxu.net's link:send goes here

ffxu.on("frame", function()
  for _, e in ipairs(od.poll()) do
    if e.kind == "overdrive_open" and e.remote then
      ffxu.ui.toast("Another player plays this Overdrive")
    elseif e.kind == "overdrive_result" and e.body then
      send(e.body)
    end
  end
end)
```

## API version 65

`api = 65` in `mod.toml` (lane B609, mp-place). Everything before stays; a mod at `api = 64` or lower sees neither
addition. Both are read-only and need no permission: the place's name is in `map_name` already.

| Name | What it is |
| --- | --- |
| `ffxu.state.place` | The game's index of the place the player is in, a whole number 1..1023: the number `ffxu.places.name(index)` ([API 27](#api-version-27)) takes. `nil` while there is none (before the game runs, or the game has set none). |

| Event | When |
| --- | --- |
| `place_changed(place, old_place)` | The index changed. `nil` stands for none. `ffxu.state.place` and `map_name` already hold the new place. Once a change; an equal reading or a change of the text language alone fires nothing. |

**Which place it is.** What the save screens would call a save made now: the place the game's script has forced, while
it forces one, else the save's own place. It is not the room number (`ffxu.state.map`), and it can change inside one
room.

**When it is read.** With `map_name`, in the same step, so `ffxu.places.name(ffxu.state.place)` and
`ffxu.state.map_name` always agree (`map_name` is `""` when `place` is nil, or when the game has no name for the place).
FFXU reads the two on a game update: at once when the room changes, else at most every 0.25 s. There is no other rule
for a load: if the game sets the place while a room loads, both change then, and if it does not, neither does. The game
often sets it first, so `place_changed` can come while `ffxu.state.map` is still the old room and before `map_loaded`,
and a load may pass through another place on its way (26, 25, 26 was seen): the game rewrites its index while the player
is put in the room. A mod that tells others where the player is should wait until `ffxu.state.scene.loading` is false
and the place has stood for about a second. While the game is held nothing is read, and both keep their values.

**At the start.** A mod that loads with FFXU runs its file before the game was read, so `place` is nil there and the
first place comes as `place_changed(place, nil)`; the same goes for switching mods off and on. A mod reloaded during
play has the place at once and gets no event for it. So read `ffxu.state.place` once when the file runs, then follow
the event. In the frame of a change `update` handlers run first and already see the new place.

```lua
-- mod.toml: api = 65. Says where the player is, now and at each change.
local function say()
  local place = ffxu.state.place
  if place then
    ffxu.log("place " .. place .. ": " .. (ffxu.places.name(place) or "?"))
  else
    ffxu.log("no place")
  end
end
say()
ffxu.on("place_changed", say)
```

## API version 66

`api = 66` in `mod.toml` (lane ui-api66-wire). It changes how a mod's windows are read and drawn, and adds controls the
player works. A mod at `api = 65` or lower keeps every rule, field and colour it had: to move one, raise its `api` and
read this section, since a spec with a mistake in it is now an error.

### A whole window, checked first

`ffxu.ui.window(id, spec)` checks the whole spec before it changes anything. A mistake is an error that names the
window, the item and the field, and leaves the window as it was:

```
window 'party', item 'hp' (#3): 'bold' must be true or false
```

- Every field takes its own type: `bold = 1` and `size = "15"` are errors. Text fields take numbers too.
- A field nothing reads is told once in the log (`unknown field 'colour'`) and is no error. So is a picked row that is
  not there, and rows past a cap; the item's last line then says how many are missing.
- An item's `id` may be used once in a window. Items that hold something the player changes need one: `checkbox`,
  `choice`, `number`, `text_input`, and any item with `selected` or a labelled section with `collapsed`.
- A window has at most 48 items at its top level, and 160 with those in sections, lines and columns.
- A gap in a table of rows or items (`{ "a", nil, "c" }`) is an error: Lua stops counting there.

`ffxu.ui.window(id, stamp, build)` runs `build()` for the spec only when `stamp`, a text or a number, is another than
the last one. Join everything the window shows into the stamp. The window is built again after `ffxu.ui.close`, after a
draw without a stamp, and after a `build()` that failed.

### Who has the last word: the ask rule

A `value`, `selected` or `collapsed` in a spec is an *ask*, kept by the item's `id`:

| What happens | What is shown |
| --- | --- |
| The same ask as last time | what the player made of it |
| Another ask | the ask |
| The field is left out | what is there |
| `ffxu.ui.set` | what it says, always |

So a mod may draw its window again at any time without undoing the player's change. To refuse a change, call
`ffxu.ui.set` with the old value: repeating the old value in the spec does nothing. A window that is closed forgets all
of it.

### Controls

| Item | Fields | Handler |
| --- | --- | --- |
| `{"checkbox", label, id =}` | `value` (true or false) | `on_change(value, id)` |
| `{"choice", label, id =, options =}` | `options`: texts, or `{ id =, label =, disabled = }`; `value`: an option's id (a text is its own id) | `on_change(option_id, id)` |
| `{"number", label, id =}` | `value`, `min`, `max`, `step` (1), `slider`, `format` | `on_change(n, id)` |

- **Checkbox.** A click anywhere on its row turns it.
- **Choice.** The box opens the options under it, in the window; `‹` and `›` step without opening, past disabled options
  and round. Picking what is picked already is no change.
- **Number.** `−` and `+` step, and repeat while held at the menus' own speed. `slider = true` adds a track and needs
  `min` and `max`. `on_change` comes once, when the player lets go, and not when the number is what it was. `format` is
  Lua's own for one number, as `"%d%%"` or `"%.1f s"`. With `min` equal to `max` the number is shown without its
  buttons.
- **Narrow windows and columns.** A choice or a number with too little room beside its label stands under it. With less
  still a number's track goes (its buttons and value stay), and so do a choice's `‹` and `›` (its box still opens). In
  the narrowest a number's `+` and `−` stand over and under its value.
- **Keyboard and pad.** While the mouse is in use and the pointer is on a control, the player's Confirm presses it (a
  checkbox, a choice, an open choice's option) and Left and Right step it (a choice, a number; held, a number repeats).
  Its label and its value are parts of it. A mouse that was not moved, pressed or scrolled for 2.5 s is not in use.
  Neither the game nor FFXU gets that press. The control has a gold frame meanwhile. Over the Esc menu and beside the
  password screen the keys stay that screen's, and the mouse alone works a control. There is no cursor that walks from
  item to item yet, so a control is always reached with the pointer.

### Items that hold items

| Item | Holds | Fields |
| --- | --- | --- |
| `{"section", label, items =}` | items and lines | `collapsed`, `hint`, `color`, `max_height`, `stick_to_end`, `width`, `grow`, `on_toggle(collapsed, id)` |
| `{"line", items =}` | single items, side by side | `align` (`"left"`, `"center"`, `"right"`) |
| `{"columns", items =}` | sections, side by side | none of its own |

A press on a section's head folds what it holds, and the host keeps the fold. A section without a label has no head: a
plain group. With `max_height` it scrolls, and with `stick_to_end = true` as well it stays at its end while the player
is there (a chat). In columns a section has its `width`, or a share of the rest by its `grow`. Controls in one section
share a label column, so they line up.

`disabled = true` on any item dims it and stops its handler; on an item that holds others it covers them all. `help` on
any item is a short text shown beside it while the pointer is on it, disabled or not.

### The items that were there

- Handlers get the item's id last, nil when it has none: `on_click(id)` for a button, `on_click(tab_id, id)` for tabs,
  `on_select(row, row_id, id)` for lists, cards and tables, `on_click(node_id, id)` for a chart, `on_change(text, id)`
  and `on_submit(text, id)` for a text field. `ffxu.ui.settings` keeps its `on_change(key, value)`.
- **Rows** of a `list` may be `{ id =, label =, disabled = }`; cards and a table's rows take `id` and `disabled`.
  `selected` is a row's number or its id. A pick by id goes with its row when the rows change.
- **Tabs**: with `selected = tab_id` the host moves the highlight. A mod that marks its tabs with `active` still does
  so itself. `style = "chips"` draws them smaller and rounder.
- **Text**: up to 1,000 characters; `role` is `"heading"`, `"note"`, `"good"`, `"warn"` or `"muted"`; `wrap = false`
  keeps it on one line that ends in an ellipsis.
- **Button**: `role` is `"primary"` or `"danger"`. **Text field**: a label as its second value.
- **Table**: `on_select`; a column's `grow` is its share of the width the others leave. Cells past the columns are told
  once in the log.
- **Chart**: a node without an `h` is as tall as its words need in its `w` (26 at the least).
- **Window**: `preset = "tool"` turns on `draggable`, `collapsible`, `closable` and `remember`, each of which the spec may
  still set to false; `layer = "under"` or `"over"` puts it under or over the battle's HUD; `remember` no longer needs
  `draggable`; `keys = { J = fn }` names keys that are the window's while the pointer is on it and the mouse is in use:
  the game does not get them, and `on_key` gets the others. A window with a `height` scrolls what does not fit in it.

### Both looks

A window is drawn in the colours of the look the player has, Remastered or Classic, and changes with F7. A colour by name
(`gold`, `muted`, ...) is the look's own; a hex colour is what it says. No text is smaller than 14 units, about 11 pixels
at 720p. A mod sets no padding, corner or font.

### `ffxu.ui.set`, wider

```lua
ffxu.ui.set("w", "size", 120)                                  -- the item's value
ffxu.ui.set("w", "rules", { "one", "two" })                    -- its rows
ffxu.ui.set("w", "go", { label = "Wait", disabled = true })    -- some of its fields, by the spec's names
ffxu.ui.set("w", { hp = true, size = 100, side = "left" })     -- several items, one UI call
```

A table with a first element, or an empty one, means rows. The plain value of a list, cards or tabs is the picked row, a
section's is its fold (or, a text, its label). It returns true, or nil and why; then nothing changed, in none of several
items. `items` cannot be set: draw the window again.

### `ffxu.ui.confirm(spec)`: a question

`{ title =, text =, ok =, cancel =, danger =, on_ok =, on_cancel = }`; `title` and `on_ok` are needed. FFXU draws the
box over everything of the mods', holds the game's input, and starts on Cancel. It opens only inside a handler the
player caused (a click, a change, a key, a menu row), one at a time, and not from an `on_cancel`: else it returns nil
and why. It goes without an answer when its mod stops or something covers the screen. A text field the player was
typing in has the keys again after it, unless the handler gives them to another (`ffxu.ui.focus`).

### `ffxu.clipboard.set(text)`: copy

Puts a text on the player's clipboard, also only inside a handler the player caused. True, or nil and why. There is no
way to read the clipboard.

### Example: a settings window

```lua
-- mod.toml: api = 66, keep_store = true
local ui, store = ffxu.ui, ffxu.store
local DEFAULTS = { hp = true, size = 100, side = "left" }
store.opts = store.opts or { hp = true, size = 100, side = "left" }
local opts = store.opts

local function keep(value, id) opts[id] = value end -- one handler serves every control

local function reset()
  ui.confirm({ title = "Back to the defaults?", ok = "Reset", danger = true, on_ok = function()
    for id, value in pairs(DEFAULTS) do opts[id] = value end
    ui.set("options", DEFAULTS) -- three items, one UI call
  end })
end

local function show()
  ui.window("options", {
    title = "Label options", width = 380, show = "field", preset = "tool",
    items = {
      { "section", "Labels", id = "labels", items = {
        { "checkbox", "Show HP", id = "hp", value = opts.hp, on_change = keep },
        { "number", "Size", id = "size", value = opts.size, min = 50, max = 200, step = 5, slider = true,
          format = "%d%%", on_change = keep },
        { "choice", "Side", id = "side", value = opts.side, on_change = keep,
          options = { { id = "left", label = "Left" }, { id = "right", label = "Right" } } },
      } },
      { "line", align = "right", items = {
        { "button", "Defaults", id = "reset", role = "danger", on_click = reset, help = "Asks first." } } },
    },
  })
end
ffxu.menu.action("options", "Label options", show)
```

### Not there yet

The [×] still closes a window for good (`on_close` may keep a flag, so that the next draw does not bring it back). There
is no `ui.get` and no `ui.open`; `ui.scroll` takes cards and a number of units only. A table's head scrolls with its
rows. A press on a window does not bring it to the front, and a window without `max_height` may be taller than the
screen.

## API version 67

`api = 67` in `mod.toml` (lanes menu-instant-select and menu-instant-select-lists; 66 is another lane's). Everything before stays; a mod at `api = 66`
or lower does not see `ffxu.game_menu`. No permission is needed: a mod can only do what the player's own keys can.

`ffxu.game_menu` is **the game's own menu that is up**. It is not `ffxu.menu`, the mod's rows on the Esc › Mods page.

| Call | What it does |
| --- | --- |
| `ffxu.game_menu.state()` | The menu that is up as a read-only table, or `nil, why` when none FFXU knows is. |
| `ffxu.game_menu.select(index [, opts])` | Puts the menu's cursor on entry `index`. `true`, or `false, why`. |
| `ffxu.game_menu.trigger(index [, opts])` | The same, and confirms the entry. `true`, or `false, why`. |

| Field of `state()` | What it is |
| --- | --- |
| `open` | `true` |
| `kind` | Which menu: see below. |
| `index`, `count` | The entry under the cursor and how many there are. **The first entry is 1**, so `index` goes straight back into `select`. (`ffxu.progress.navmap().row` counts from 0.) |
| `first`, `visible` | The first entry shown and how many are shown at once, for a list that scrolls. |
| `selectable` | Whether `select` takes it now. `false` while the menu is busy: opening, scrolling, played by a tutorial. |
| `triggerable` | Whether `trigger` does too. `false` with `selectable` `true`: the menu can only be moved in. |
| `picked` | `airship_confirm`: the entry of the list the question is about. `item_sort` and `gear_sort`: the first of the two entries, once it is taken up. Not there otherwise. |

| `kind` | The menu |
| --- | --- |
| `airship_list` | The airship's list of destinations. `ffxu.progress.navmap()` ([API 49](#api-version-49)) says which place is under its cursor. |
| `airship_menu` | The airship's List / Input / Search. |
| `airship_confirm` | The airship's "travel here?" question. Read only: these calls cannot answer it, so the flight stays the player's choice. |
| `main_menu` | The Triangle menu itself. Which entries it has, and so their order, depends on the story: Items is first until the Sphere Grid opens (`ffxu.state.story` 67, `0x43`), then it is Sphere Grid, Items, Abilities, Overdrive, Equipment and the rest. Equipment joins at 210 (`0xd2`). `state()` gives the index and the count only, not which entry is which. |
| `menu_tabs` | The bar along the top of Items, Aeons, Overdrive and the shops. Items opens in its Use list (`items`): its bar has the cursor after a Cancel, which no call here presses. |
| `items` | Triangle › Items › Use. |
| `item_sort` | Items › Sort › Manual. Two triggers make a swap: the entry to move, then where to. |
| `gear_sort` | Items › Sort Equipment › Manual, the same way. |
| `key_items` | Items › Key Items. Select only. |
| `abilities` | Triangle › Abilities: the command list. |
| `equipment` | Triangle › Equipment: the list of weapons or armour of the slot that is open. |
| `overdrives` | Triangle › Overdrive › Overdrives. Select only. |
| `overdrive_modes` | Triangle › Overdrive › Overdrive Modes. |
| `aeon_growth` | Triangle › Aeons › Abilities: what the aeon can be taught. |
| `aeon_stats` | Triangle › Aeons › Attributes. |
| `customize_gear` | Triangle › Customize: the piece of gear. |
| `customize_abilities` | Triangle › Customize: the ability to put on it. |
| `gear_shop_buy` | A weapon shop's Buy list. |
| `gear_shop_sell` | A weapon shop's Sell list. |
| `item_shop_buy` | An item shop's Buy list. |
| `item_shop_sell` | An item shop's Sell list. |
| `dialog_choice` | A choice in a dialog window. Select only: the cursor goes to an answer, and the player gives it. |

An entry is one of the game's own list, in the game's order: where an FFXU page shows it in another order (favourites
first), `index` still counts the game's. In a list of two columns the entries count across: 1 and 2 are the first line.

Later versions may add kinds. Not among them: yes/no questions, amounts, the choice of a party member or a target,
Config, Formation, the save list, battle lists and the sphere grid.

**One step.** The cursor goes straight to the entry in one of the game's updates: no keys are pressed for the entries
between, and the game's cursor sound does not play. A trigger is the game's own Confirm on the entry: it sounds as the
player's does, and what the game refuses the player (a greyed item, gear that is worn) it refuses here, with its buzzer.
FFXU's own pages use the same step for a click on a far entry.

**`true` means it was asked.** The game does it in one of its next updates, so read `state()` in a later `update`. The
game can still refuse then (it was busy just that moment, or the entry cannot be confirmed); the menu is then as it was.
A key the player presses in that very update goes first, and the request waits for the next one.

**`opts.kind`** names the menu the index is for: `select(3, { kind = "airship_list" })` is refused when another menu is
up. Without it the index is for whichever menu is up.

**Refusals** (`false, why`): no known menu is open; another one than `opts.kind`; an index past the entries; the menu
is a question, or busy; a trigger where a Confirm does nothing (`triggerable` is `false`); another screen has the input (the Esc menu, a window that captures it); the game is paused; a
shared multiplayer battle. An index that is not a whole number is an error, not a refusal.

**FFXU's airship screen** (Settings › Interface › Airship map on Glass or Minimal) stands in front of the game's list.
There `state()` gives its cursor and the entries it shows, and `select` and `trigger` act on it, exactly as the player's
own pick does.

`state()` is cheap: an unchanged menu gives back the very same table, and FFXU makes nothing new for it. What is left is
what the interpreter takes for any call into FFXU (a few hundred bytes).

```lua
-- mod.toml: api = 67. A key that opens the question for the last entry of the airship's list.
ffxu.keys.bind("last", "Digit9", "Last destination")
ffxu.on("key", function(name)
  if name ~= "last" then return end
  local menu, why = ffxu.game_menu.state()
  if not menu then return ffxu.log(why) end
  local ok, refused = ffxu.game_menu.trigger(menu.count, { kind = "airship_list" })
  ffxu.log(ok and ("asked for entry " .. menu.count) or refused)
end)
```

```lua
-- mod.toml: api = 67. Two keys for any open list: its first and its last entry. Nothing is confirmed.
ffxu.keys.bind("first", "Digit7", "First entry")
ffxu.keys.bind("last", "Digit8", "Last entry")
ffxu.on("key", function(name)
  local menu = ffxu.game_menu.state()
  if not menu or not menu.selectable then return end
  if name == "first" then ffxu.game_menu.select(1, { kind = menu.kind }) end
  if name == "last" then ffxu.game_menu.select(menu.count, { kind = menu.kind }) end
end)
```

```lua
-- mod.toml: api = 67. On the tab bar of Triangle › Items, one key goes to the last key item. Each step waits for its menu.
local steps = {
  { "menu_tabs", 4 }, -- Key Items. The other pages' bars have fewer entries, so they refuse it.
}
local at, waited = nil, 0
ffxu.keys.bind("keys", "Digit0", "Last key item")
ffxu.on("key", function(name)
  if name == "keys" then at, waited = 1, 0 end
end)
ffxu.on("update", function()
  if not at then return end
  waited = waited + 1
  if waited > 240 then at = nil return end -- the menu never came: give up
  local menu = ffxu.game_menu.state()
  if not menu or not menu.selectable then return end
  local step = steps[at]
  if step then
    if menu.kind == step[1] and ffxu.game_menu.trigger(step[2], { kind = step[1] }) then at = at + 1 end
  elseif menu.kind == "key_items" then
    ffxu.game_menu.select(menu.count, { kind = "key_items" })
    at = nil
  end
end)
```

## API version 68

`api = 68` in `mod.toml` (lane mp-fiends-host). Everything before stays; a mod at `api = 67` or lower sees none of the
additions below. No permission is needed: the ground's shape is read, and figures are drawing only.

### The walkable floor

Three questions about the ground of the room the player is in, in the game's own coordinates (as `ffxu.state.leader`:
y grows downwards). They are for things a mod moves over the field itself, such as fiends.

| Call | What it does |
| --- | --- |
| `ffxu.field.floor(x, y, z)` | The height of the walkable floor at `x`, `z`: `y, true`, or `nil, false, why`. Of several floors over one spot (a bridge over a road) the one nearest `y`, at most 60 units above or below it. |
| `ffxu.field.floor_nearest(x, y, z [, max_radius])` | The nearest place to stand, `x, y, z`, or `nil, why`: the spot itself where it has a floor near `y`, else the nearest edge within `max_radius` (0 to 200, 60 when left out). Heights count as much as ways, so beside a bridge it is the bridge and not the road below. |
| `ffxu.field.floor_step(x, y, z, dx, dz)` | One step over the ground from there by `dx`, `dz` (each within 200): where it ends, `x, y, z` with the floor's height, or `nil, why` when the straight way leaves the walkable floor. |

- **Where the player may walk** is what counts: parts of the walk mesh that keep the player out are no floor, and the parts
  a room's scripts open and close follow the game. People and objects in the way are not seen.
- **A step follows the ground.** It never crosses a gap, drops off a ledge onto a floor below or climbs a cliff (steeper
  than about 72 degrees for more than 10 units), however far it goes. When it is refused, turn and try another way.
- **The floor is read in the background** when a mod first asks in a room: for a moment the answer is `nil` with
  `"the room's floor is not read yet"`. Ask again in a later `update`. In a battle, on the title or in a room
  load it is `nil` with the reason.
- An argument that is not a number is an error of the mod. A number that is no place (NaN, infinite, over 100000) is
  refused with its reason.
- **Cost.** `floor` charges 20 steps of the mod's budget, `floor_step` 100, `floor_nearest` 100 and one for each unit of
  its radius. FFXU makes nothing new for the search; the answers cost what any call's do.

### Fiends for `ffxu.field.figure`

`ffxu.field.figure{ fiend = N, name, color, visible }` makes a fiend instead of a party member: `N` is the number of a
monster's model, 1 to 999 (`9` for `m009`; `ffxu.data.monster(id).model` names the model of a monster). Its handle is the one
of [API 60](#api-version-60), and so is everything it says about poses, playout, rooms, hiding, feet and tags.

- `f:set{ fiend = N }` makes it another fiend. A figure stays what it was made as: `f:set{ model = 1 }` on a fiend answers
  `false, "this figure is a fiend"`, and the other way round. Giving both `model` and `fiend` is an error, and so is a `fiend`
  that is not a number; a number that cannot be one is refused with `"fiend must be 1 to 999"`.
- **Motion.** A fiend plays the motion it stands in, also while it moves, so it slides rather than steps. Only three models'
  files name a walk and a run (`m112`, `m124`, `m250`), and those are not played yet. The few models without a stance that fits
  them (parts, props, `m248` to `m250`) keep their rest pose.
- **On the ground.** Pose a fiend at the floor's height and it stands on it. Many models have their origin in the middle of
  the body, so the host looks for the lowest point of the whole stance (or of the rest pose) once and raises the model until that
  rests on the ground. Do not add a height of your own for this. A model that is over the ground of itself is left there,
  never pulled down.
- **Flyers** are raised the same way, so a bird beats its wings with its feet or tail just over the ground. To let one hover, pose it
  more than 4 units over the floor (a smaller `y`): its lowest point is then that far up. Nearer than that a figure is set on
  the ground.
- **Tags** hang over the highest point the stance reaches, with or without a skinned body.
- **A number the game has no monster for**, or a model that cannot be made, is drawn as a ring on the ground where the fiend
  would be, with its tag. The call itself succeeds: the model is read later.
- **Blank models.** `m143`, `m146`, `m149`, `m160`, `m161`, `m255` and `m272` to `m274` are placeholders in the game's own files,
  a single triangle without a size: only the tag shows, and no ring.
- **Limits:** 16 fiends a mod and 24 over all mods, beside the 8 and 16 party members (`"too many figures"`).
- **Loading.** At most 4 different models are read at once and 32 kept in memory, over all mods; fiends of one number share theirs. The
  others wait their turn, and a number changed again before its turn is never read. A model a figure shows is never
  dropped; of the others the one unused for longest goes first and is read again when it is next asked for. Until its new model is
  there a fiend keeps the old one, and a new fiend is not seen.
- Both looks draw the same model, with that look's light and shadows.

```lua
-- mod.toml: api = 68. One fiend that roams the ground near the leader.
local fiend, why = ffxu.field.figure{ fiend = 9, name = "Roamer", color = 0xFF8866FF }
if not fiend then ffxu.log(why) return end
local at, room                                        -- where it is, and in which room
local heading, steps, due = 0, 0, 0
ffxu.on("update", function()
  local s, now = ffxu.state, os.clock()
  if room ~= s.map then room, at = s.map, nil end
  if not s.leader.x or now < due then return end
  due = now + 0.1                                     -- ten poses a second are enough
  if not at then                                      -- a place to stand near the leader
    local x, y, z = ffxu.field.floor_nearest(s.leader.x + 40, s.leader.y, s.leader.z)
    if not x then return end                          -- the floor is not read yet, or there is none
    at = { x = x, y = y, z = z }
  end
  if steps <= 0 then heading, steps = math.random() * 2 * math.pi, 30 end
  steps = steps - 1
  local x, y, z = ffxu.field.floor_step(at.x, at.y, at.z, 1.6 * math.cos(heading), 1.6 * math.sin(heading))
  if x then at.x, at.y, at.z = x, y, z else steps = 0 end   -- a wall or a ledge: another way next time
  fiend:pose{ t = now * 1000, room = room, x = at.x, y = at.y, z = at.z, facing = heading, speed = x and 16 or 0 }
end)
```

## API version 69

`api = 69` in `mod.toml` (lane mp-scene-actors). Everything before stays; a mod at `api = 68` or
lower does not see these calls. No permission is needed: they change who is seen where in this room, for as long as the
mod holds them. Nothing of it is written to a save, and the scripts of the room do not notice (below).

A mod may **borrow** characters of the room, **pose** them, and **hide the player's own character**: to show here what a
friend's game shows (its people at their marks, playing their motions), or to walk about as somebody of the room.

| Call | What it does |
| --- | --- |
| `ffxu.field.borrow_actor(slot, id)` | Borrows the character in `slot` whose model number is `id`: both as [`ffxu.field.actors()`](#api-version-59) gives them. `true`, or `false, why`. Costs 32. |
| `ffxu.field.pose_actor(slot, pose)` | The pose it has from the game's next update on, until the next pose. `true`, or `false, why`: a refused pose changes nothing. Costs 24. |
| `ffxu.field.release_actor(slot)` | Gives it back. `true`, or `false, why`. Costs 8. |
| `ffxu.field.release_all_actors()` | Gives back all this mod borrowed; the leader stays as he is. Always `true`. Costs 8. |
| `ffxu.field.set_leader_hidden(hidden)` | `true`: the player's own character, and what he carries, is not drawn. He still walks, and doors, talks and encounters find him. `false` shows him again and is never refused. `true`, or `false, why`. Costs 8. |
| `ffxu.field.borrowed_actors()` | A new read-only array of what is borrowed now, by whichever mod (below). Costs 16, and 40 a row. |

| Field of `pose` | What it is |
| --- | --- |
| `x`, `y`, `z`, `yaw` | Needed. Place and facing, in the coordinates and radians of `ffxu.state.leader`: at most 100,000 from 0 on each axis, and 4 pi. |
| `motion` | The motion to play, `character * 65536 + number`, as `actors()` gives it. A motion this room has not loaded is not played: the character keeps the one it has, and `no_motion` says so. |
| `gait` | 0 to 200, as `ffxu.state.leader.gait`: the character's own stand, walk or run for that speed, wherever `motion` is not given or not loaded. -1 is as if it was not given. |
| `frame` | Where in the motion it is, in frames. Set once for each pose, and only when it lies inside what plays; between poses the motion goes on by itself. |
| `clip_start`, `clip_end` | Both or neither, in frames: only this part of the motion plays, from `clip_start` to just before `clip_end`. It starts at `clip_start` when the motion or the part is another one than in the last pose, and goes on when both are the same. An end past the motion's own is its end; a part with none of its frames is the whole motion. Left out: the whole motion as the game plays it. Without a `motion` it is a part of the one the character has; a `gait` always plays whole. |
| `loops` | Rounds left to play, 0 for ever, up to 32,767. Set once for each pose. After the last one the character stands still on the last whole frame: with 1 a clip plays once and holds, also when it is posed again and again. Not given: a part plays for ever, a whole motion as it is made. |
| `hidden` | `true` hides it, `false` shows it, also when its script hides it. Not given: as its script has it. |

| Field of `borrowed_actors()` | What it is |
| --- | --- |
| `[i].slot`, `[i].id` | Who. |
| `[i].held` | The game has handed it over. Until then (an update at most) it was only asked for. |
| `[i].posed`, `[i].no_motion` | It was posed; the motion last asked for is not loaded here. |
| `leader_hidden` | The player's own character is hidden. |
| `mine` | This mod is the one that holds them. |
| `ended` | Why everything last went back from this mod without being asked: `"room_change"`, `"battle"`, `"control"`, `"no_field"` or `"silence"`. `nil` while it holds something, and before. |

**One mod at a time.** While a mod holds a character or hides the leader, the others are refused, with its name in the
reason. At most 48 characters.

**Who can be borrowed**: the party's models, people and monsters (`actors()` lists no others) that stand by themselves.
Refused: a slot with somebody else in it than `id`, the player's own character, one that another carries, and one the game
animates outside its motions. `true` means it was asked: if it went away in that very moment the row is gone from
`borrowed_actors()` in the next update.

**While it is borrowed** the character's script goes on, but it neither moves nor turns the character, and what it plays is
not seen. From the first pose with a motion on, the script's own motion stands still at the frame it was at. A script that
waits for its motion to end therefore waits, and does not run ahead. Nobody bumps into the character, it stands on no ground
(`y` is taken as it is), and it cannot be talked to. A pose is not smoothed: send one each `update` for a smooth walk. A slot
can be given to another character later: match on `slot` and `id`.

**Giving back** puts the character where its script wants it by then, which is where it stood unless the script moved it.
Its own motion goes on where it stood still: the same frame, the same part of the motion, the same rounds left. If the script
started another one meanwhile, that one plays.

**The hidden leader** is still followed by FFXU's own cameras (Third person, First person), and WASD still walks him there.

**Everything goes back by itself**, and the leader is seen again:

- when the mod stops: an error, a reload, switched off, unloaded, over its budget;
- at a room change, and at a battle, before either begins;
- when the player loses the control: a scene, a talk, a movie, and the game's own menus. Borrow again once
  `ffxu.state.scene.free` is true;
- after 10 seconds in which FFXU itself did not answer the game.

A refusal while it cannot be done says why: no field room, a battle, a room change, no control.

### Example: walk as somebody of the room

```lua
-- mod.toml: api = 69. A key that lets you walk as the nearest person of the room, and stop again.
ffxu.keys.bind("walk_as", "Digit8", "Walk as somebody here")
local slot

local function stop()
  ffxu.field.release_all_actors()
  ffxu.field.set_leader_hidden(false)
  slot = nil
end

local function nearest(me)
  local best, best_d
  for _, a in ipairs(ffxu.field.actors()) do
    local d = (a.x - me.x) ^ 2 + (a.z - me.z) ^ 2
    if not a.player and not a.hidden and d < 40 ^ 2 and (not best or d < best_d) then best, best_d = a, d end
  end
  return best
end

ffxu.on("key", function(name)
  if name ~= "walk_as" then return end
  if slot then return stop() end
  local me = ffxu.state.leader
  local who = me.x and nearest(me)
  if not who then return ffxu.log("nobody is near") end
  local ok, why = ffxu.field.borrow_actor(who.slot, who.id)
  if not ok then return ffxu.log(why) end
  slot = who.slot
  ffxu.field.set_leader_hidden(true)
end)

ffxu.on("update", function()
  local me = ffxu.state.leader
  if not slot or not me.x then return end
  local ok = ffxu.field.pose_actor(slot, { x = me.x, y = me.y, z = me.z, yaw = me.yaw, gait = me.gait })
  if not ok then stop() end                -- a door, a battle or a talk took everything back
end)
```

## API version 70

Lane mp-autobattle-step-aside. While battles are shared with other players' games (`ffxu.battle_sync`,
[API 61](#api-version-61)) no mod plays the auto-battle: the other games would not have its choices. FFXU used to refuse the
sharing then. Now the mod's takeover **steps aside** and comes back by itself.

These two are there for **every mod at `api = 31` or higher**, not only at 70: FFXU may take the takeover of any of them
away, so each can hear of it. A mod that also runs on an older FFXU asks `ffxu.api >= 70` first, since `ffxu.on` raises an
error for an event it does not know.

| Name | What it does |
| --- | --- |
| `ffxu.autobattle.suspended()` | `true` while no mod may play the auto-battle, from `ffxu.battle_sync.arm("host")` or `arm("guest")` until nothing is armed. It is up to date at once. |

| Event | When |
| --- | --- |
| `autobattle_suspended(suspended)` | That changed: `true`, the auto-battle is the game's own now; `false`, mods may play it again. It comes with the next frame, also while the game is paused. Arming again with another role or other rules is no change. When it changed and changed back between two frames it comes once, with what holds now. |

**At `true`** the takeover is gone already, and a `hold` with it: `owner()` is nil, `choose` and `hold` answer
`false, why`, and `take_over(true)` answers `false, "Not during a shared multiplayer battle."`. F4 goes on as the game's own
auto-battle, except in a [duel](#duels), which has none. Drop the turn you hold and close your windows.
`autobattle_changed` and `autobattle_turn` still come.

**At `false`** the mod that had the takeover has it again, and a turn that is open is announced again. A `hold` is not given
back: call `hold(true)` again if you still want it. It does not come back to a mod that called `take_over(false)` meanwhile,
stopped or was reloaded, nor when there is no game to take it from. Such a mod, or one that was loaded meanwhile, may call
`take_over(true)` now. For the owner that call changes nothing but to announce an open turn again, so a mod can simply always
make it.

```lua
-- mod.toml: api = 31. Takes the auto-battle over whenever it may.
local function take()
  if ffxu.autobattle.suspended() then return end -- the event comes when it is over
  local ok, why = ffxu.autobattle.take_over(true)
  if not ok then ffxu.log(why) end
end
take()
ffxu.on("autobattle_suspended", function(suspended)
  if suspended then ffxu.log("paused") else take() end
end)
ffxu.on("autobattle_turn", function(turn_seq)
  if ffxu.autobattle.owner() == ffxu.id then ffxu.autobattle.choose(turn_seq, { mode = "fallback" }) end
end)
```

## API version 71

`api = 71` in `mod.toml` (lane B618, mp-avatars-and-model-override). Everything before stays; a mod at `api = 70` or lower sees
none of it but the new fields of `leader_model()`.

### Drawing the leader over another mod's choice

A mod that must decide for a while how the player's character looks, as a multiplayer room does, **overrides** the walking
model. What a walking-model mod chose with `set_leader_model` ([API 38](#api-version-38)) is kept, not replaced, and comes
back by itself.

| Name | What it does |
| --- | --- |
| `ffxu.field.override_leader_model(id[, outfit])` | Draws the leader as the member `id`, in one of their outfits or their own clothes, over any choice of `set_leader_model`. `"tidus"` is the story's own leader, whoever was chosen. `nil` ends this mod's override. `true`, or `false, why` for an unknown member or outfit, and nothing changes. An argument that is neither a string nor `nil` throws. Costs 4. |

- **It ends** with `nil`, and with the mod: stopped, switched off, reloaded or failed. Then the choice under it is drawn
  again, as it is by then: the walking-model mod may have changed it meanwhile.
- **Several mods.** Each has one override. The one that began last is drawn; when it ends, the one before it is. Another
  `id` for an override that is under another one does not lift it.
- **The same rules** as for a choice say when it is drawn: only on a leader the game draws as Tidus, never in a battle or
  a story scene. It is drawing only, and nothing of it is saved.
- **Costumes.** An override is the member in their own clothes unless it names an outfit, whatever *Settings › Graphics ›
  Character models* says. Those costumes go on being drawn on the game's own Yuna and Rikku; figures
  ([API 60](#api-version-60)) never wear them.

`leader_model()` has three more fields, for **every mod at `api = 38` or higher**, since FFXU may now draw something else than
any of them chose. `id` and `outfit` stay the choice, also while it is overridden.

| Field | What it is |
| --- | --- |
| `owner` | The id of the mod whose choice `id` is; `nil` without a choice. |
| `override` | `{ id, outfit, owner, owner_name }`: what is drawn over the choice and the mod that wants it, by id and by name; `nil` while nothing is. |
| `costumes` | `{ yuna, rikku }`: the outfits chosen in *Settings › Graphics › Character models* (`"wedding"`, `"x2-gunner"`, `"x2-thief"`), `""` for their FFX clothes. |

`leader_changed` also comes when an override begins, changes or ends.

So an alternate model is in use when `id ~= "tidus"` or `outfit ~= ""`, and a costume when one of `costumes` is not `""`.

### People of the story

`set_leader_model`, `override_leader_model` and `ffxu.field.figure` also take three people who are not in the party, and
`ffxu.field.members()` lists them after the party. Each row there has a `model_id` too: the number for `figure{ model = }`, which
is `ffxu.state.leader.model_id` and what the multiplayer mods send.

| `id` | `model_id` | |
| --- | --- | --- |
| `"seymour"` | 8 | with a high-detail model, as the party |
| `"jecht"` | 0x20EE | the game has one model of him; both looks draw it |
| `"braska"` | 0x20FA | the same |

They stand, walk and run with their own motions. For a mod at `api = 70` or lower they do not exist: `set_leader_model` answers
`false, why`, `figure` `nil, "model not supported yet"`. Four more came with [API 72](#api-version-72).

```lua
-- mod.toml: api = 71. While its key is on, everybody is Jecht, whatever another mod chose.
local on = false
ffxu.keys.bind("jecht", "K", "Walk as Jecht")
ffxu.on("key", function(name)
  if name ~= "jecht" then return end
  on = not on
  local before = ffxu.field.leader_model()
  local ok, why = ffxu.field.override_leader_model(on and "jecht" or nil)
  if not ok then return ffxu.log(why) end
  ffxu.log(on and "Jecht instead of " .. before.id or "back to " .. before.id)
end)
```

## API version 72

`api = 72` in `mod.toml` (lane mp-full-avatar-roster). Everything in earlier versions stays; a mod at `api = 71` sees none of
the additions below.

### Four more people of the story

`set_leader_model`, `override_leader_model` and `ffxu.field.figure` take these too, and `ffxu.field.members()` lists them last.
With them there are all fourteen the web version and the desktop multiplayer mod have, under the same numbers.

| `id` | `name` | `model_id` | |
| --- | --- | --- | --- |
| `"yunalesca"` | Yunalesca | 0x20F8 | the game gives her no run: where others run she walks, faster (not as the leader in Classic, see below) |
| `"cid"` | Cid | 0x2101 | |
| `"kinoc"` | Maester Kinoc | 0x211B | the `id` is not the `name` in small letters |
| `"botta"` | Botta | 0x20AF | |

As the leader in the Classic look everybody moves with Tidus's motions, so there Yunalesca runs, with his. Her faster walk is
what the leader does in Remastered, and a figure in both looks.

The game has one model of each, which both looks draw. Take the `id` and the `model_id` from `members()`, or write them down;
do not make one out of the `name`. For a mod at `api = 71` they do not exist: `set_leader_model` and `override_leader_model`
answer `false, why`, `figure` `nil, "model not supported yet"`.

```lua
-- mod.toml: api = 72. K goes round everybody there is to walk as.
local all, at = ffxu.field.members(), 1
ffxu.keys.bind("next", "K", "Walk as the next one")
ffxu.on("key", function(name)
  if name ~= "next" then return end
  at = at % #all + 1
  local ok, why = ffxu.field.set_leader_model(all[at].id)
  ffxu.log(ok and "Walking as " .. all[at].name or why)
end)
```

### More choices in a settings row

A `kind = "choice"` row of `ffxu.ui.settings` keeps its first 32 `choices`, and the mod's log says how many it left out. For a
mod at `api = 71` or lower it goes on keeping 16, without a word.

## API version 73

`api = 73` in `mod.toml` (lane mp-duel-engine). Everything in earlier versions stays; a mod at `api = 72` sees none of the
additions below.

### Duels

Calls of [`ffxu.battle_sync`](#api-version-61) for the mod that holds the shared battle. Three party
members of one player fight three of another's. Both games play it from one Start: the challenger's makes it, sends it,
waits for Ready and says Go, and is driven from it as the other game is. What the players agree on beforehand
(challenge, draft, records) is the mod's. The rules are in [multiplayer-duels.md](multiplayer-duels.md).

| Name | What it does |
| --- | --- |
| `bs.duel_supported()` | `true`, or `false, why`. Any mod may ask |
| `bs.duel_party()` | `{ pool, front }`: `pool[character]` is true for everyone who can be picked, `front` the three in front (255: nobody) |
| `bs.duel_extract_team(picks, bracket)` | this player's team as bytes, as a Records message carries it: stats cut to the bracket, gear, items, and the sphere grid's sums. Or `nil, why` |
| `bs.duel_playable(team)` | whether a battle can be fought with a team's bytes: ask before showing another player's. `true`, or `false, why` |
| `bs.duel_prepare_start{ battle =, rules =, challenger =, accepter =, block =, team_a = }` | the challenger's Start as bytes, or `nil, why`: this player is busy, or their save is not what `team_a` showed any more. Nothing starts yet |
| `bs.start_duel(body, { challenger =, accepter =, block =, team_a = })` | plays that Start, in both games. `true`, or `false, why` when it is not the duel this player agreed to |
| `bs.duel_dropped(from, reason)`, `bs.duel_left(player)` | a Dropped of its battle came, this game's own too; a member left the room. `true` when that ended the duel |
| `bs.duel_forfeit()` | this player gives up: lost after Go, called off before |
| `bs.duel_state()` | `{ id, active, team, a, b, result, winner }` of the duel, the last one's after it, or nil. `team` and `winner` are `"a"` (the challenger's) or `"b"`, `a` and `b` lists of characters |

`challenger` and `accepter` are player ids, `block` the opponent block's bytes as this game made it from the draft and
the records, `team_a` the challenger's team as its Records had it. `start_duel` holds the Start against them, so give
what your player saw, never what came with the Start. `read_start` has the Start's own block as `opponent`. It says
`playable = false` for a duel, since `apply_start` plays none.

`start_duel` arms and seats by itself, and what was armed before is armed again afterwards. From there it is any shared
battle, with the same events, `go`, `command` and `plain`. Call `go` when the relay brings the Go back, in the
challenger's game too: whoever is out before it calls the duel off, whoever is out after it has lost. One more event:

| `kind` | Fields | Meaning |
| --- | --- | --- |
| `duel` | `turn`, `result`, `winner`, `tell` | how it ended, once: `a_wins`, `b_wins`, `draw`, `a_forfeits`, `b_forfeits` or `called_off`. `tell`: the other game does not know it yet, so send a Dropped. It comes with the deciding blow, some seconds before `ended` (which says `victory` to both players) |

**The first result stays.** Once a duel is decided nobody can lose it by leaving: `duel_forfeit` answers `false, "the duel is
decided"`, `duel_dropped` and `duel_left` answer `false`, and a link that is lost then changes nothing.

**No auto-battle plays in a duel**, since it would take the other team, who are party members, for friends. A mod's steps
aside ([API 70](#api-version-70)), and the game's own (F4) goes off when the duel's battle starts and cannot be switched on
until it is over. It stays off afterwards, until the player presses F4 again.

A duel costs and wins nothing: each player's own save is back as it was, whatever ended it. When the sharing ends in the
middle of one (`abort`, a lost link, the mod stops), this player has left the duel, and nobody plays on alone.

## Live reload

A file watcher notes a change to any file in a mod's folder (the player's and the bundled one); a poll of each mod folder every 2 s stands behind it,
for when Linux's inotify watches run out. A quarter of a second after the last change (editors save in steps), at the
start of the next frame, that mod alone is reloaded:

- **gone**: its handlers, its panel and windows, its key binds, its pause hold, its Lua state (globals, upvalues,
  required modules);
- **kept**: `ffxu.store` (API 2); nothing else of its Lua state;
- **read again**: `mod.toml`, `settings.toml` and every script; a mod that failed gets another try;
- **other mods** are not touched. A new folder loads; a deleted one is unloaded.

A reload never happens inside a call: changes are noted on the watcher's thread and applied on the main thread
between frames.

## Examples

The repo's `samples/mods/` holds four; they are not shipped into the data folder. Copy a folder into `<data>/mods/`
to try it.

- `hello-ffxu`: a panel with the map's name, each party member's HP and the game speed, redrawn when it changes (API 1).
- `battle-log`: a toast at each battle's start and end, the end with its length and the party's HP (API 1).
- `widgets`: a window with every API 2 element, plus HP bars following each party member in battle (API 2).
- `anim-wave`: an original wave clip in place of Tidus's field idle and walk, on the person stand-in (API 6).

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

- EditMode `ModBattleSyncDuelTests`, `SharedBattleDuelTests`, `StartCodecDuelTests` (API 73, lane mp-duel-engine): the
  challenger's way from its party to the verdict and the accepter's from the Start; what is refused; every way out, with the
  player's save back byte for byte; the Start's bytes.
- EditMode `ModdingTests` (`ModdingApi72Tests.cs`), `ReserveIdleTests`, `RemoteFigureTests`, `WalkModelTests` and
  `WalkModelFigurePoseTests` (API 72, lane mp-full-avatar-roster): all fourteen as members and figures, and the ones an older mod
  sees; a shared motion read for each model's own bones; who has no run walks, also when first seen running; 32 choices in a row;
  the bundled Walking model mod with everybody in its row; the example above run as written. Native (`ffx-import` `chars`): the
  channel map of a model's file, and with the game each of the six story models that borrow motions in every frame of theirs.
- EditMode `ModdingTests` (`ModdingApi71Tests.cs`), `WalkModelTests`, `RemoteFigureTests`, `MultiplayerPresenceTests` and
  `MultiplayerModTests` (API 71, lane B618): an override keeps the choice and gives it back when it ends and however its mod
  stops; the order of several; what an older mod sees; the bundled Walking model mod under one; the story's people as members
  and figures, their motions read from their skeleton's group; the Multiplayer mod's override through every way out of a room;
  its avatars on their lines; the example above run as written.
- EditMode `AutoBattleStepAsideTests` (API 70, lane mp-autobattle-step-aside): the takeover gone at `arm` and back after every
  way the sharing ends; what still refuses `arm`, with the takeover untouched; who does not get it back; the event once a change,
  with nothing allocated while nothing changes; Smarter Autobattle's windows, held turn and field run; it and the bundled
  multiplayer mod together in Co-op, Fiend Master and with visible fiends; the example above run as written.
- EditMode `WalkMeshFloorTests`, `RemoteFigureFiendTests` and `ModdingTests` (`ModFiendsHost*Tests.cs`), API 68, lane
  mp-fiends-host: the floor on made-up walk meshes (slopes, a bridge over a road, ledges, gaps, steps, cliffs, closed and
  switched parts, broken files) against a search of the whole mesh, with nothing allocated; the three calls' answers,
  refusals and errors; a room's floor read once and forgotten with the room; which numbers are fiends, their limits beside
  the party's, the stance named by every monster's file (with the game), its pose; the example above run as written.
  `RemoteFigureFiendSeatTests`: a stance or rest pose that reaches into the ground is raised by its lowest point, one over it
  is not lowered, parts without a skin count for the ground and the tag. `RemoteFigureFiendModelsTests`: going through every
  monster reads 4 at once and keeps 32, a shown model stays, a dropped one's mesh, material and texture are destroyed.
  `RemoteFigureFiendCensusTests` measures every monster over every frame of its stance; it needs the game and
  `FFXU_HD_CENSUS_DIR`, an import cache's `chr` folder with the `mNNN.glb` files, and is skipped without them.
- EditMode `ModdingTests` (`ModGameMenuTests.cs`, API 67, lanes menu-instant-select and menu-instant-select-lists):
  `ffxu.game_menu.state` for each menu, its first entry 1, every kind named here, `select`/`trigger` asking for the right
  row, every refusal before the game is asked, an unchanged menu read without making anything, and the three examples
  above run as written.
- EditMode `ModdingTests` (`ModdingApi66WindowTests.cs`, `ModdingApi66ControlsTests.cs`, `ModdingApi66AskTests.cs`, API
  66, lane ui-api66-wire): a bad spec changes nothing; the ask rule for each kind that has one; every form of `ui.set` and
  its refusals; the stamp; each control with the mouse, the keys and the pad, and that the game gets none of those
  presses; sections, lines and columns laid out; every part's colour in both looks and after F7; an idle frame with every
  kind allocates nothing; an API 65 window as it was; the question and the clipboard; the example above, read out of this
  file and run. `ModUiSchemaTests`, `ModUiThemeTests`, `ModUiConfirmTests` and `ModClipboardGateTests` test the parts alone.
- EditMode `ModdingTests` (`ModPlaceTests.cs`, API 65, lane B609): `state.place` for an index, 0, -1 and one past the
  dictionary, absent at API 64, in step with `map_name` through changes, an unnamed place and a new text language;
  an equal reading asks for no name and allocates nothing; `place_changed` once a change, its arguments' order, nil for
  none, refused at API 64; a reloaded mod has the place and no event, and mods switched off forget it; the example
  above, read out of this file and run.
- EditMode `OverdriveSyncTests` (API 64, lane mp-overdrive): Limit and Reel against bytes spelled out by hand; all four of
  Wakka's reels sent and applied; every other length, kind, character, count and symbol, half a spin, no spin, NaN and the
  infinities refused, 20,000 bodies of noise read or refused without an error; the gate's refusals, the same as API 61's and
  63's, one mod at a time, the battle's number; `bs.overdrive_result` answering as `apply_result` does; every way a mod stops
  lets go; the API 64 section's example, run as it is written. Native:
  `overdrive_sync` unit tests, and `tests/overdrive_sync.rs` on the real game: an owner's battle, the same without the
  sync, and a watcher's have equal state hashes (Swordplay, Bushido, Fury, Element Reels and Attack Reels).
- EditMode `ModEncountersTests` (API 63, lane B614): `shared_battle` in `mod.toml` and its refusal without `net`; who says
  no to random battles; `set` and `hold` behind both keys; every way out, one test each (the mod itself, stop, error,
  reload, folder gone, mod off, mods off, the player's switch), for the switch and for a held battle; `encounter_roll` once a
  battle and to the holding mod only; a zone's shape; `warp`'s refusals; the example above, read out of this file and run.
  The native side (`encounter_gate.rs`, `encounters.rs`, `map_jump.rs`): the veto and the hold on the game's own functions,
  the 8 s limit, story battles and forced slots let through, labels and entrances against the game's tables.
- EditMode `ModdingTests` (`ModFieldReadTests.cs`, API 59, lane B599): `leader.yaw` and `state.scene` absent at API
  58; the leader followed, gone and back; speed, gait, motion, model and number out of a made-up snapshot, the
  speed on the game's clock (a repeated update, three updates in a frame, a stop, a jump, a load); a number read earlier kept while the host rewrites its own; the scene
  bits' rule case by case, the names against the bits, read-only; `scene_changed` once a change, not for the state a mod loaded in, refused at API
  58; the example above, read out of this file and run; and a walking leader allocates no block more than
  a standing one, nor API 59 more than API 58. `ffxu.field.actors()`: who is
  in it, hidden or not, the player's own kept in a crowd of 80, empty outside the field and on a battle's results page,
  fresh and read-only, a full list every update inside the budget. `loading` from a room change and not from other
  loads; no way round a read-only table gives the host's own number; what a scene change and an actor row allocate.
- EditMode `ModBytesTests` (API 57, lane B596, mp-bytes): every number type at its limits and the refusals past them,
  bytes written against bytes spelled out by hand, short reads and bad UTF-8 (the reader stays failed), the 1 MiB cap;
  deflate against streams made by zlib, the inflate cap, cut, trailing and broken streams, streams of empty blocks
  (refused by a count of blocks); published FNV-1a vectors;
  JSON both ways, its limits and the texts it refuses; the clock on a set time; `string.byte`/`string.char` over 0 to
  255; the API 57 section's example, run as it is written; all of it absent at API 55.
- EditMode `ModdingTests` (`ModdingApi41Tests.cs`, API 41, lane B473): the room's monsters from the battle fields'
  JSON, the region as its area's rows, the arena list's monsters read once, the room's region (one read a room, a late
  answer dropped, a failed read, nothing at the title, off), the Lua tables (read-only, absent at API 40), the event's
  gate; `close_setting` (the key's shape, a window without a `[×]`, ignored at API 40, a key that is no On/Off
  setting is logged, and a click on a real `[×]` turns the setting off).
- EditMode `ModNet*Tests` (API 56, lane B595): the gates (the key, the switch, the relay's address, an automated run
  reaching nothing but this machine); TCP framing; the session against a scripted relay and a clock the test moves
  (resume, resend, counts, quiet, a full inbox, Bye, the token said nowhere); the link's limits; the Lua calls, what
  ends a link and who hears `net_state`. `tools/tests/net_relay_tests.sh` runs them with a real relay on this machine
  (`FFXU_TEST_RELAY_BIN`): TCP and WebSocket, connections cut under load with no message lost, the relay's own protocol
  vectors, and a self-signed certificate refused. Without it those cases skip.
- EditMode `NoAutoLifeApi54Tests` (API 54, lane B580): `ffxu.cheats.clear_eternal_autolife` absent at API 53;
  refused without `cheats = true` and with Allow cheat mods off (nothing reaches the game, one log line
  and the answer); queued silently when allowed, with its `done` table; the game's own refusal said once.
  The bundled `no-auto-life` mod: off by default (the base game: Yu Yevon up, no call), the clear each
  update with its row on, never outside that battle (in the field, another battle, Yu Yevon down) and,
  with cheat mods off, exactly one ask-free toast and one log line over twenty updates (the toast latches
  per battle, cleared at battle end or by an update with no battle; a refused ask with the gate on latches
  too, with one toast: the host's refusal, naming the reason; with the gate on: one ask per update, no
  toast; the toast is asserted whole by `ModHost.ModToast`, uncut). The row off mid-battle stops the asks;
  the gate turned on mid-battle starts them at the next update, and off again stays silent.
  Native `actor_hsv` test: the slice rule
  clears `+0x3b` and the statuses-2 bit only where the eternal grant was set (spell/gear Auto-Life keeps
  its bit), idempotent.
- EditMode `ModdingTests` (`ArenaHelperTests.cs`, API 50, lane B506, arena-helper): the bundled Arena helper — the
  Arena window opens only with its setting on and is field-only, draggable, remembered, closable and collapsible, no
  update or frame handler; the Regions tab (thirteen areas, the room's region first and marked, keeper names where
  the keeper screens have them, the zero flag, no flag and no dimming where the list has no fiends); picking an area
  lists its fiends with captures/arena-max (the full one dimmed), picking again folds the list away with the pick
  still marked; unread names fall back to "row N", N being the row's 1-based place in the arena list; the Species tab
  groups the rows over 1001; the Creations tab counts the arena's own groups; the Region counter chip under the
  minimap hides outside regions; the `[×]` turns the setting off and stays away; and capture-helper's Region window
  migrates to it once (the player's own arena-helper choice wins, nothing moves without the old setting, the dead
  key leaves capture-helper's file).
- EditMode `AutoRunItemStopTests` (lane B564, API 53): the Auto-run Until window's Item count rows, the stop rule
  below, at and above the goal, the goal or the item changed while the run is on, a count that drops to nothing,
  loot ending the run on a battle's results page and while the battle is up, the choice kept in the store and an
  old store's unknown item id, no allocation per update while it runs (the host's bag read for `mix_changed`
  inside the measured window), `ffxu.mix.item_names` from Lua (absent at API 52), and that every call the window
  makes stays under the budget's free steps with all 112 items named.
- EditMode `ModdingTests` (`ModdingTests.cs`, `ArenaHelperTests.cs`, `ModdingApi50Tests.cs`, API 52, lane B537,
  arena-region-counts): `ModState.AreaCompletion` on number-only rows (a region with one fiend at 9/10 is not done;
  unknown fiends counted apart; created rows by their win flag; nothing before the list was read),
  `ffxu.area_completion` from Lua (absent at API 51); the Arena helper's Regions tab and Region counter by the
  completion rule ("8/10" with no dimming, "4/9 · 2 unknown", a done region dimmed, a never-met one flagged "0") and
  the names of the areas no keeper page lists from `area_names`; `area_names` taking the names of areas 11, 13 and
  14 under a keeper label's own name, following a language change. Native `arena_names` tests
  (`tools/native.sh test arena_names`): the conditional-cell and name-branch rules on synthetic bytes, the
  same-place rule on made-up names, and with the game: every language names areas 11, 13 and 14 by the keeper
  grid's own label or its rooms' place name. Live: `--selftest-arena-helper=window` and `=counter` check the drawn
  counts against the rule.
- EditMode `ModdingTests` (`ModdingFoldViewTests.cs`, lane B538, mod-window-collapse): a folded framed window is its
  title bar alone, per window kind (a spec's `height`, a resizable player's size, a `max_height` cap, auto height, the
  Blitz style: 59 px and 44 px bars) and expands to its height again; the bundled Arena window's spec (420) and a
  player's size (520); the fold is remembered like the size and stays on its anchor (a reopen comes back folded, the
  same ask holds it, a changed ask wins), only while the window remembers and stays collapsible; a window resized but
  never dragged reopens on its anchor, not at 0,0; a folded window still drags, closes and resizes (the grip's drag
  unfolds it); a folded and an expanded window tick without allocating.
- EditMode `ModdingTests` (`ModdingApi35Tests.cs`) & `ModOutputViewTests` (API 35, lane B422): API 34 isolation; the
  table's columns (left, centre, right, a width), numbers right, bars, a cell's and a row's colour, a muted row, and
  0 B over 30 idle frames; the `[×]` closes the window and runs `on_close`; a remembered window reopens where the
  player left it, inside the screen; a drag past the screen keeps the window in it; `pc_menu` windows over the Esc menu
  alone; `ffxu.party.progress` (nil with no game, read-only, `party_changed` on a change only); checkbox rows; a
  toast's whole text. The Mods page's output box: a long result whole (never cut with "…"), the newest last, the last
  8 kept, Clear, the error colour, only on the mod's own page. Native `cheats::grant_ap_sphere_list_matches_the_kernel`
  counts the mod's rows (10 beside the sphere rows). Live: `--selftest-mod-actions` opens the window from its checkbox,
  reads it again after a grant, drags it, and closes and reopens it in place.
- EditMode `ModdingTests` (`ModdingApi38Tests.cs`) and `WalkModelTests` (API 38, lane B483): API 37 isolation and a
  read-only `ffxu.field`; `set_leader_model` chooses a member and outfit (any case) and refuses unknown ones with the
  reason, keeping the last; arguments of the wrong type throw; `members()` lists every member and outfit;
  `leader_changed` fires once a change and never for the start state; a stopped mod's choice goes. The rules: each
  member's model on Tidus, HD in Remastered only with the setting (and on `c101` always), outfits and their fallbacks,
  only `c001`/`c101` swapped, pool keys built once, the gate (control, a scripted scene, a room change, battle, the lightning dodge).
  The bundled mod: off by default, its row's default and choices, the Esc › Mods line and its reason, Story and
  turning it off put Tidus back. Live: `--selftest-walk-model`. Lane B541: a scene is a camera cut or a fade
  without control (15 game updates); talks, chests, save spheres and shops keep the walker. Live: `census`, `sphere`.
- EditMode `ModdingTests` (`ModdingApi37Tests.cs`, `JechtSphereCountTests.cs`) and native `jecht_spheres` tests
  (API 37, lane B436; the count, lane B477): API 36 isolation; `set` (a replace, each icon, a named and a `#rrggbb`
  colour, the size clamp, `done`), `list` rows (read-only, kept until a marker changes), `remove`, `clear`; 18
  refusals with nothing kept; each mod's markers its own, the map draws only the room's, and they go when the mod
  stops; 16 a mod and 64 over every mod; `here()` and `progress()` with rows, `reading`, `none` and no game; the
  bundled mod: the star, its label, Dimmed and Hidden, the count window and the Esc › Mods line in every room from
  one read a room load, the toast when a sphere is taken (in its room, or when the pickup's scene leaves the room)
  and none for a save that holds more spheres, the setting that shows and hides the window and the fold that holds,
  the count read every 16 updates only while the room has a sphere to take, the read's retry and its limit of 240
  updates, and no handler left in any other room. Native: the nine spheres are placed by their rooms' scripts (13
  props, no other touch of the flag bytes), the memory scenes count the viewings, the developers' saves agree with
  the scripts, and the flag read counts the placed bits only.
- EditMode `SaveEditorBlitzTests` (API 47, lane B518): API 46 isolation for `ffxu.save.blitzball`, the three cheat
  calls and the three data names; read-only blitzball tables (Aurochs first, the free agents with team 255, nil with
  no game); bad arguments throw; the typed edit queue with answers, toasts and cleared equipped slots; the refusal
  toasts' short forms; the bundled save-editor's blitzball section and window (team tabs, player cards, level steps,
  learn/forget, the five equipped slots and Clear; other teams and free agents; a slot past the count in use). Native
  `save_editor::blitz` tests: exact bytes for level + slot count, tech bits set/clear preserving other bits, equipped
  slot write, refusals (unlearned tech, slot past the count, duplicate tech), the blitzball game gate, and the
  developers' saves' invariants. Live: `--selftest-save-editor-blitz --devsave=108 --mods`.
- EditMode `ModdingTests` (`ModdingApi47Tests.cs`) (API 48, lane B464): a `flow` item lays out, lights a path and
  reports a node click; an API 47 mod is refused (`'flow' is mod API 48`); a row wider than the canvas stays inside
  it; an unchanged graph does not rebuild. The bundled Smarter Autobattle mod (`api = 48`): profile manager, rule
  editor and live chart. A second window on a taken anchor steps aside instead of covering the first. Live:
  `--selftest-smart-autobattle=editor`.
- EditMode `ModdingTests` (`ModdingB464ReviewTests.cs`) (review of lane B464), each one red before its fix: the
  chart holds a 50-rule profile and a graph past the caps is cut and says so; the editor's windows open over the
  Esc menu; a deleted or renamed bundled profile stays gone across a restart; Import takes what is in the export
  folder; names the sandbox refuses are not offered; a profile with an unreadable line is refused (editor and
  battle panel) and edited again once fixed; a refused write is told as one; deleting the profile in use says
  which one took over; a window hidden with its cascade step is back on its anchor; the editor's stack stays
  inside 1280×720, 1920×1080 and 2738×1338 with every title bar on show and does not drift over twelve
  close-and-open rounds; FFXU's own panels and the blitz cards keep their glass; an idle frame with the editor
  open allocates nothing; a 50-rule profile is picked and edited (cycle, toggle, move, delete) without stopping the
  mod, and every window shows the same rules; a 119-rule profile's turn is decided by a task, a slice a resume, and
  its chart keeps its boxes when only the route changes; Resume, Step and the pause key decide nothing in the click
  or the press (the owner's report of 2026-12-18), and the mod is not stopped under the smallest event budget; the
  mod's pause and step keys take their next free choice and the panel names them; `ffxu.keys.bind` answers with the
  key it bound; a pick
  leaves the profile in use whole until the new one is read (a second pick supersedes, an edit keeps it, nothing is
  saved under a deleted name); a save writes the profile text it always did; a `max_height` window fits its
  layer with its frame in both looks (read as layout plus translate, after a live still); a 63-rule list is its own
  clipped scroll area and the rule's buttons keep their place; in battle a window the player works in draws over the
  battle HUD and out of it every window is back under the game's UI (`UiOrderTests` pins the layer's place); a window
  that asks `avoid_hud` stays under the battle HUD, buttons or not; and a window that changes size after its first
  layout stays on its anchor.
- EditMode `ModdingTests` (`JechtSphereCountTests.cs`, `ModdingApi42Tests.cs`) and native `jecht_spheres` tests (API
  42, lane B485): the tenth sphere is held once the story is 1450 or more (the script's own gate value; the 110
  developer saves); `progress()` from API 42 (`taken` of ten, the mask's nine bits, the fourth answer) and as API 37
  to 41 promised it; the `list` row (rows, summary, the empty line; refused below API 42); the settings file keeps
  only what the player set. The bundled mod: `n/10` with no S.S. Winno wording, the checklist of ten by area in the
  card and in the window over the Esc menu (or the line that says there is no game), the count window off until the
  player turns it on, and its `[×]` turning that setting off.
- EditMode `ModdingTests` (`ModdingApi33Tests.cs`) & `AutoSaleMarksTests` (API 33, lane B449 and its review): API 32
  isolation; `set`, `remembered`, `remember`, `forget`, and the calls that throw; a mark set inside an
  `equip_mark_changed` handler is announced next frame and never lost, and a handler that answers every event with a
  mark makes one event a frame; `set` needs a loaded save. The remembered list's rule (one piece unmarked or made a
  favourite takes its kind off; a sale keeps it); what the watch takes for an arrival (a free slot; the results gear
  exchange, never a piece customized, renamed, unlearned or moved where it lies; nothing compared under a load, a room
  change or the title; a whole table replaced); 0 B a frame; the marks file (the step up from version 1, a corrupt or newer
  file, marks and list each save's own). Native `equipment_table`: what moves the stamp, nothing kept until asked,
  and the cost of an update with nothing changed.
- EditMode `AbilitiesUnlearnTests` & native `ability_curator` tests (API 30, lane B431): API 29 isolation; read-only
  `ffxu.abilities` tables (nil with no game, names from the game's text); the cheat gate (no request reaches the game
  while cheats are off); ticket queueing, callback, toast and the short refusal; `keep_unlearned` validation and push;
  `page_action` registration, `CheckAbility` with the rules' reason and `RunPageAction`; the bundled `ability-curator`
  manifest and its per-character "Learn again" rows; the page's action button (greyed when refused or with cheats off,
  arms on the first press, runs on the second, lapses with time or a row change); the rebindable key (Z, pad West). Native:
  every refusal class, the game state gate, the typed edit through `MsSetSaveCommand`, the re-grant after a load and
  the kept set clearing it again outside battle.
- Native `autobattle` tests & EditMode `SmartAutobattleTests` (API 31, lane B432): native hook attachment to ported
  battle pad table entries, `"FXAB"` header/enemies/CTB/commands/reserve round-trip, fallback equivalence to ported
  vanilla auto-battle (`TOBtlGetMainPad` + `TOBtlGetTargetPad`), custom command submenu/target picking, party swap via
  Change window, single-choice-per-turn guard and instant F4-off handover; API 30 isolation, `ffxu.autobattle` takeover
  exclusivity, `ffxu.files` traversal/extension/size sandboxing, draggable windows in Remastered & Classic looks,
  bundled `smart-autobattle` default rules (Rikku Mug, Wakka flyers, Auron armored, all-off vanilla fallback, all four
  Treasure Chest `m211` rules, `turn == N` scripts and `custom:<name>` hooks, JSONL logging, 0 B/frame idle); and
  `--selftest-smart-autobattle=defaults|fallback-vanilla|fallback-mod|f4off|chest|modoff|loadmid|pausekey` live developer-save
  verification (lane B569: `pausekey` checks the panel names the pause key the mod was given, and that the real key pauses
  and resumes in battle).
- EditMode `CaptureFloatTests` & `ModHudFloatWordTests` (API 32, lane B412): API 31 isolation, `ffxu.float_word`
  arguments (defaults, clamps, colours, 16 refusals that stop the mod), the queue's limits and what clears it, the
  bundled capture-helper's word (a capture, a plain kill, a full row, the last capture of a row, two of a kind,
  the battle's end, its setting); the word over the middle of its battler, following it, holding its place, its
  rise, two words at once, its three ways of ending, what each style draws, the layout and the timing, the word
  counts and the HUD view's life (nothing drawn without a word; a group or a badge that arrives keeps the view), and
  0 B over 120 idle frames and 120 frames while a word plays; a word over a battler that left the screen within the
  last second starts where the battler was last drawn, and is dropped after that (lane B452, through the runtime's
  lookup and its `LastDrawnHeads`); the kept place answers for the fiend drawn there and for no other kind listed
  under its number since, and not after a new battle begins or the room changes (its review; since lane B478 a place outlives its battle's end); the
  capture-helper's word for a kind at 10 or more (never: such a row has no badge to count). Live: `--selftest-capture-helper ... --capture-kill`
  (one capture kill against the arena's counts; see `dev-tools.md`).
- EditMode, lane B478 (captured-last-fiend): the battle's last capture is worded when its death and the battle's end
  reach the mod in one read, and an uncaptured last fiend gets no word (`CaptureFloatTests`); a word is taken from
  `battle_end` until the next battle begins or every mod is unloaded; a word plays to the end of its time after
  its battle, with the mod HUD just over the results' backdrop (only the words are drawn while it is there: a
  mod's field HUD stays under the results) and back under the game's UI tier after it; a word and its kept place
  are not cut by a long frame (`ModHudFloatWordTests`, `UiOrderTests`). Live: `--capture-kill-all` in a
  one-fiend battle at ×1 and ×4 (see `dev-tools.md`).
- EditMode `ModdingTests` (API 29, `ModdingApi16Tests.cs`, lane B415): `ffxu.data.item_name` (the host's item-name
  lookup's text, `nil` with a reason for an id out of range, an item with no name or a host without names, absent
  from an API 28 mod), and the bundled grant-ap: its labels come from that lookup (no names: `item 0x2046 ×1`; names
  given: on the buttons, the rows and the descriptions; the rows are built again only when a name differs), every
  sphere of the item table granted at ×1 and ×99, and the rows split by label width on the real Lua (two 30-character
  names share a row and three do not; the width is counted in UTF-16 code units, as the host counts it; a name too
  long for a row of its own is cut once, alone; the rows there is no longer room for are removed).
  `ModActionsViewTests`: the selected row is scrolled fully into view after an expand. Native `cheats` test
  `grant_ap_sphere_list_matches_the_kernel`: the mod's 30 sphere IDs, read from its `main.lua`, against the game's
  kernel item table; that the mod writes none of the game's names; and that in every language the game folder has,
  each sphere's name fits on its button and in the descriptions, and the rows the mod builds from those names fit
  their label and the host's 40 entries a mod may add.
- EditMode `SaveEditorTests` & native `save_editor` tests (API 26, lane B416): API 25 isolation for `ffxu.save`,
  `ffxu.cheats.save_*`, and `ffxu.menu.section` `opts.cheats`; read-only party/Omega snapshots (nil with no game);
  cheat gate, ticket queueing, callback, toast width, and `ModActionsView` cheats-off collapsed/greyed section locking
  that unlocks on toggle; bundled `save-editor` manifest (`enabled = false`, `cheats = true`), 6 sections, and 0 B/frame
  between events; native rule tests for party `can_join` (`MsSetSavePlyJoin`), front/reserve swaps
  (`MsExchangeSaveParty`), `IN_PARTY` left-compaction, `TkMenuRefreshPartyList`, Kimahri's 12 Ronso Rages
  (`g_SaveSharedCommands` `+0x3d6d..+0x3d6e`, starting-Rage lock refusal, `st_number.bin` census), Omega Ruins chest
  bit writes & 4-cluster minigame reset, safety-gate refusals, and shipped VBF `omeg0000.ebp` / `omeg0100.ebp` chest
  census; `--selftest-save-editor --devsave=108 --mods` verifies live cheats-off/on section locking, Triangle menu
  party update, Kimahri Ronso Rage unlock -> save/reload -> battle Overdrive list -> lock, and Omega Ruins minigame +
  fixed chest open/reset/reload and save+reload persistence.
- EditMode `OverheadBadgeTests` & `ModdingTests` (API 20, `OverheadBadgeTests.cs`): 104-byte FXBV parsing (`doom_counter`,
  `doom_counter_init`, `status_counters[13]`) and 88-byte fallback, Doom badge value matching the game counter across
  ticks in Remastered and Classic (bare pulsing digits only), finite turn-counted statuses in Remastered only (skipping
  `0xff` permanent and hit-absorbed Nul-elementals), zero-overlap badge row layout across 10 badges / narrow 4:3–21:9
  screens / UI scales, HUD and multi-fiend `TopReserve` clearance, smoothed head anchor jitter elimination & camera-cut
  snap, API 19 isolation & API 20 Lua validation, bundled `capture-helper` + `ronso-hint` + built-in ordering, and 0 B/frame
  steady-state allocation; `--selftest-overhead-badges` on `--devsave=82 --battle=57,0,1` verifies live Calm Lands
  Capture + Ronso + Doom tick, Remastered & Classic looks, jitter before/after, and 3-enemy battle cost.
- EditMode `PrimerScanTests` & `ModdingTests` (API 18, `ModdingApi18Tests.cs`): the primer bits decoded from a save
  file (none, some, all, only the 26 letter bits), the scan's union over both books, the autosaves and the quick saves
  at slots 200, 250, 472 and 1000 (newest first, the save holding the most, which saves hold each primer, one read a
  save, a full-size file with a bad check word skipped), `ffxu.primers.known/list/scan/last` (read-only cached tables, the `primers_scanned` event and callback, no
  game), `ffxu.cheats.learn_primers` (`"scanned"`, `"all"`, numbers, tables, cheat gates, no game, battle, one
  log/toast per grant, callback, the game thread's refusal, the waiting cap), `show = "sphere"` and
  `ffxu.state.compilation_sphere` (API 17 isolation, only sphere windows on that screen, the layer's place), and the
  bundled `primer-helper` (window, scan, rows, refusals, both learn buttons, nothing allocated between events);
  `FFXU_PRIMER_SCAN_DIR=<folder of developer saves>` adds the scan's time on them.
- EditMode `ModdingTests` (API 27, `ModdingApi27Tests.cs`, lane B399): `ffxu.places.name` (API 26 isolation, the
  game's name, "" for none, kept per mod and asked again when the language changes, bad indices, no game, no service,
  the 256-name cap, read-only), `on_fold` (called with the new state on each title click, not for an API 26 mod, a
  non-function refused), and the bundled `primer-helper` guide: `guide.lua`'s 26 primers once each in order with their
  numerals and known regions, the four missable ones; the grouping for primers I and II known (Known 2/26, the first 8
  regions in story order with counts, the rest as one line, a click opening one region's spots right under its row
  with the later regions after them (a click there opens one too), another closing it, an
  Esc › Mods row opening a region beyond the 8, a region gone when learnt, one line at 26/26, a place without a name);
  and the NavMap (map 382) window: field only, folded by default, the player's unfold kept across leaving and coming
  back, Esc › Mods folding it, left of the Airship Helper's window with a gap and clear of the game's list at 16:9 and
  21:9.
- EditMode `ModdingTests` (`ModdingCheatToastTests.cs`): a pickup feed in a laid-out panel measures every Primer
  Helper toast and every cheat's refusal (before the grant is queued and when the game thread says no): the toast is
  the mod's name and the reason first, every reason the host and the game can give is said short and shows whole
  after a bundled mod's name, the host's width estimate is never under what the row draws, and a long name or
  reason is cut with an ellipsis and never runs past the row; a count is its button's own. `PickupFeedTests` pins
  the row's one line (380 px, overflow hidden, an ellipsis).
- EditMode `ModdingTests` (`ModdingToastFitTests.cs`, lane B379): a mod's own `ffxu.ui.toast` text, a stopped mod, a
  refused clip registration and a cheat's answer are each cut to the pickup feed's row at a word's end and fit it as the
  feed's own font draws it; every toast comes through the host's one cut (read from the sources); the regular width
  table is never under what the row draws; and the bundled mods' toast texts fit the row or are listed with how they
  read cut. The review adds: the bold table held to the row's font character by character and on words (never under, not
  far over); 300 cut toasts, bold and regular, no wider than the row as its font draws them; the Esc menu's Mods page
  note showing the whole toast through `ModRuntime` and `Ui`; tags in a toast drawn as written; a name wider than the
  row; a toast that begins with a line break; and a sign never halved at the 120.
- Native `cheats` tests: the maps with no game are one list (`NO_GAME_MAPS`: before the game starts, the title, the
  opening and the attract movie, by `map_jump`'s names) that every gate and reader asks.
- EditMode `ModdingTests` (API 17, `ModdingApi17Tests.cs`): `ffxu.airship.destinations()` (read-only, no cheat gate,
  live found state, Search coordinates and Password entries, nil when no game loaded), `ffxu.cheats.unlock_airship`
  (single id/bit, batch, `"all"`, story/superboss bit rejection, cheat gates, one log/toast per grant, callback,
  native refusal), `show = "password"` and `ffxu.state.password_entry` (API 16 isolation, `ModWindowVisibility` showing
  beside airship password screen only and never during character/aeon rename), `AirshipDestinationText.ExtractLocatedName`,
  and bundled `airship-helper` visibility, gating, password toggle, and unlock checks; native `cheats` tests verify
  `SaveData + 0xc81` (`v3`) and `SaveData + 0x451..0x452` (`v5`) writes, story/visited bit preservation, safety gate
  refusals, and `hiku2100.ebp` script variable offsets; `--selftest-airship-helper` on `--devsave=108` verifies the
  live helper window, cheat-off refusal, unlock one, unlock all, password screen helper, and flying to an unlocked
  destination.
- EditMode `ModdingTests` (API 16, `ModdingApi16Tests.cs`) & `ModActionsViewTests`: `ffxu.menu.section`, `ffxu.menu.row`,
  sectioned `ffxu.menu.action`, `ffxu.menu.remove` on sections/rows, `ffxu.cheats.grant_item` (single item, sphere aliases,
  batch list, `{item, amount}` pairs, gates, refusal, callback, summary, API 15 isolation), collapsible section folding
  (click, Enter, Left/Right, persisted across republish), inline button navigation (Left/Right, Enter, click, hover
  description), button-aware filter flattening (including collapsed sections), and bundled `grant-ap` load & action checks.
- Native `cheats` tests (`tools/native.sh test cheats`): AP and item-grant rules (`MsSaveItemUse`, cap at 99, partial
  stack, full inventory refusal, request bounds, gate).
- EditMode `ModHostApi15OverkillTests` (API 15, `ModHostApi15OverkillTests.cs`): 88-byte FXBV parsing (overkill
  threshold/left, `SensorHidden` bit, `BitScan`, and 80-byte backward compatibility), a Lua test mod reading all API 15
  fields across unrevealed / Sensor / Scan / overkill / `NO_OVERKILL` transitions, API 14 isolation and read-only
  enforcement, and 0-allocation steady frames (`AllocCounter`) with head-motion parity against API 14.
- EditMode `ModdingTests` (API 12, `ModdingApi12Tests.cs`): `ffxu.menu.action` (add, replace, run, its argument checks
  and its cap), `ffxu.menu.remove`, a failing action, `ffxu.cheats.grant_ap` refused without `cheats = true`, refused
  with Allow cheat mods off (one log line, one toast, nothing sent), queued with both and answered (callback, log, toast),
  `who`/`amount`/waiting checks, the game's own refusal, `ffxu.cheats.members()`, the `cheats` manifest key, and the
  Mods page's list (grouping, order, filter); `ModActionsViewTests`: the Esc Mods row (before Quit, off without actions),
  one mod straight to its actions, 30 mods × 10 actions grouped with wrapping and Back, the filter across mods, a
  republish while open, Settings › Mods' two rows and its way to the same page, and the shut page doing nothing.
- Native `cheats` tests (`tools/native.sh test cheats`): the AP rule (a step pays at most the next level, the cut at 98,
  the rest dropped at 99, "next"), the gate's refusals and the result JSON.
- EditMode `BattleInfoTests`: API 11's `statuses`, `limit_bar`, `limit` and `limit_max` (read-only, absent from API 10
  mods, no more allocations a frame than an API 10 mod while the heads move), the encounters mod's Overdrive-only
  window and its HP bars hidden off screen.
- EditMode `ModdingTests`: API 13's `ffxu.state.arena` and `ffxu.state.capture` (read-only, absent from API 12
  mods), `ffxu.area_progress` (the at-least-once rule), `arena_id`/`captures` on enemies, `captures_changed`,
  `CaptureTracker`, and the bundled `capture-helper` mod's rules (off by default, no label without a Capture weapon,
  none at 10 or on non-arena enemies); native `capture` tests read the arena list, captures, the battle/field party's
  weapons and each enemy's arena fiend from a fake memory. API 10's `ffxu.state.kimahri` (`joined`, `in_battle`, `rages`, read-only), `ronso_rage` on
  `battlers`/`enemies` (nil on non-teachers, party and API 9 mods), `rage_learnt` and `enemies_changed` events, `bare`
  windows, `RonsoTracker`, and the bundled `ronso-hint` mod's rules; API 9's `ffxu.state.lightning`, `lightning` event,
  `under_minimap` anchor and `lightning-dodges`; API 8's `ffxu.menus.extra()` (the Aeons and Customize fields, read-only, nil while
  shut, absent from API 7 mods); API 7's `ffxu.blitz` (the match and team-menu fields, read-only, nil outside, absent
  from API 6 mods); API 6's `ffxu.anim` (registration and clearing, every refusal with its overlay error, a
  link out of the folder, another mod's motion, a reload that clears first and swaps the clip, rig and socket reads,
  the motion fields and event, absence from API 5 mods); `ClipOverrideTests`: the registry, the sampler's stretch
  and loop, the hokan weights, cuts, the fixed blend at ×4, the batch's clip layer on the stand-in (Classic
  bit-equal, a fade-out without a jump); API 5's `ffxu.fire` reads, bounded tuning, unload reset, and absence from API 4 mods; API 4's reads (read-only, charged, absent from API 3 mods); API 2's windows (every element, the spec checks, changed-only marks, clicks), the UI budget,
  images inside the folder, the store across reloads, its cap and its file, key binds and their refusals, the battlers
  (read-only, unscanned enemies hidden), API 2's events, bundled mods, an API 1 mod without API 2; and API 1's: the TOML
  subset, `mod.toml` (good, each missing field, a wrong api), the sandbox (each
  blocked library absent, a loop stopped within its budget, read-only state, `require` inside the folder), the
  order of handlers, events' arguments, reload without leaked handlers, an error stopping only its mod, the switch.
- `--selftest-mods=samples/mods --devsave=7` (docs/dev-tools.md): the samples and the bundled Encounter counter on the
  game, with a live edit of the counter's `main.lua` that keeps its store.
- `--selftest-ronso-hint=teach|no-teach|unjoined|cost` (docs/dev-tools.md): the bundled Ronso Rage hint mod on live
  developer-save battles (icon over teaching enemy, Lancet learning removes it, non-teaching enemy and pre-Kimahri
  save show no icon, and battle A/B/A/B cost).
- `--selftest-capture-helper=capture|no-capture` (docs/dev-tools.md): the bundled capture helper on live developer-save
  battles (labels exactly over the arena fiends under 10 with a Capture weapon given for the check, none without one,
  and battle A/B/A/B cost).
