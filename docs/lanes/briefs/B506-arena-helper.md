# B506 arena-helper: a bundled mod that does the arena keeper's job in a window, plus a region counter in the field

Owner request (2026-12-17, in chat): "Write an Arena Helper plugin that provides a dragable/resizable window
(toggleable in settings) that provides the same functionality as the guy in the calm lands arena (particularly wrt
regions, listing fiends and their capture counts). The window should stick around on the screen in the world (outside
battle). Also should have an option to show a persistent counter in overworld showing the number of fiends captured for
that region (and what region the room is in). While this has some overlap with captures helper, I want to keep the
battle animations separate."

## What is known

- Lua mods: `docs/modding.md` (read it all once; the API sections are versioned). ffxu-dev is at **API 42**; lanes
  running now take 43 (B499 save-editor-3) and 44 (B400 completionist). Take **45**, say so in docs/modding.md, and
  if ffxu-dev has moved past 44 when you merge, take the next free number and say which.
- What exists for this (read the docs' own sections, not only this list):
  - `ffxu.state.arena` (API 13/41): `known`, `captures[1..139]` (0..10), `areas[1..139]` (Area Conquest area 2..14;
    100..102 the arena's creations), `species[1..139]` (Species Conquest group, 1000 = none), `monsters[1..139]`,
    `max` = 10; event `captures_changed`.
  - `ffxu.state.arena_region` (API 41): `known`, `area` (2..14, 0 outside regions with arena fiends), `fiends`
    `{row, name}` in the list's order; event `arena_region_changed`.
  - `done, total = ffxu.area_progress(area)`: the keeper's own Area Conquest test (at least one of each).
  - Windows: `ffxu.ui` windows/groups with anchors (incl. `under_minimap`), drag, saved positions, `closable`,
    `close_setting` (API 41: `[×]` turns the mod's own setting off), `ffxu.ui.settings` for the mod's settings.
  - Fiend names come from the game's text in the player's language (as `arena_region.fiends[].name`). Region (area)
    names: use the game's own strings the arena keeper's screen shows (find them; lane B289 arena-ui read the arena's
    screens, BACKLOG "## B289"); never copy game text into git.
- The bundled `capture-helper` mod (`StreamingAssets/mods/capture-helper/`, `main.lua` battle badges + capture
  float, `region.lua` a small "Captures here" field window behind its "Region window" setting). The owner wants the
  battle effects kept apart from this new mod.
- Pattern for a bigger bundled mod with windows and settings: `jecht-spheres`, `primer-helper`, `airship-helper`,
  `mix-tracker` (read one fully before you start).

## Do

1. **API 45: resizable mod windows.** A window spec option (e.g. `resizable = true` with `min_width/min_height/
   max_width/max_height`): a grip in the lower-right corner (mouse drag; keyboard/pad users keep the default size),
   the size saved and restored with the position the same way, clamped to the screen at every UI scale and window
   size, and the content laid out to the new size (a list scrolls when it doesn't fit). Generic, for every mod, with
   EditMode tests (clamp, save/restore, min/max, refusal of bad values with the overlay error like other spec checks)
   and docs. No per-frame allocations while idle.
2. **New bundled mod `arena-helper`** (`StreamingAssets/mods/arena-helper/`, off by default like the other helpers,
   `api = 45`, `author = "FFXU"`), with settings:
   - *Arena window* (On/Off): the main window, draggable and resizable, closable with `close_setting`. Shown in the
     field (world) whenever the setting is on; hidden in battle, cutscenes the game controls and full-screen menus;
     comes back where it was. Contents, as the keeper's own screens give them:
     - **Regions**: every Area Conquest region (2..14), each with its name and `done/total` (at least one captured)
       and a mark when complete; the current room's region first or highlighted. Selecting a region lists its fiends
       with `captures/10`, dimmed at 10, the ones with 0 stand out.
     - **Species** (second tab or toggle): each Species Conquest group with its fiends and counts, in the same way.
     - **Creations**: which of the arena's own creations (areas 100..102 rows) are unlocked, as the keeper tells it,
       from the same state; nothing invented.
     - Mouse, keyboard and pad as every FFXU list (the menus' cursor and scrolling rules).
   - *Region counter* (On/Off): a small persistent chip in the field, e.g. `Calm Lands · 7/12` (region name and the
     Area Conquest count for the region the room is in), hidden outside regions with arena fiends, in battle and in
     cutscenes; anchored under the minimap by default, draggable. Updates on `arena_region_changed` and
     `captures_changed` only.
3. **Overlap with capture-helper:** move the field "Region window" out of capture-helper into arena-helper (the
   Arena window covers it); capture-helper keeps only the battle badges and the capture float. A player who had
   capture-helper's Region window on gets arena-helper's Arena window on once (one-time migration, the way settings
   migrations do it); say how in docs/modding.md and the mod's header.
4. **Cost:** event-driven like `region.lua`: no work per frame while nothing changes; the window rebuilds only on an
   event, a click or a resize. Measure the field's main-thread work with both windows on vs off (mean/p95).
5. **Tests that fail first:** the API 45 resize rules (EditMode), the mod's pure Lua parts (sorting, counts, region
   list from a stub state) the way other bundled mods test theirs (`ModdingTests` / the mod test runner), the
   migration from capture-helper's setting, and the bundled-mod census tests.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|ModActions|ModHud|ModWindow|BundledMods|CaptureHelper|LuaApi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it. The API is shared mod
  code: run the full EditMode suite once at the end.
- Native only if you add a read (`tools/native.sh clippy`, `test linux`, `build linux` + `install-unity linux`).
- Live, hidden on x-boss via tools/xleft.sh with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-helper`, developer
  saves only (one late-game save with captures, e.g. `--devsave=108`; one in a region with arena fiends): a self-test
  that opens the Arena window, resizes it, switches regions/tabs, turns the counter on, walks into another region (or
  warps) and checks the counter's text changes, with PASS lines. Pictures of the window (small, large, after resize)
  and of the counter under the minimap at 1280×720 and 2974×1338, both looks, for the lead (you don't read images:
  list each picture and what it should show in the REPORT).

## Not this lane

Battle effects (capture-helper's). Changing the game's arena screens (B289).

Runner: DeepSeek-Flash at max effort (trial, the owner's pick); Opus-high review; the lead checks the pictures.
