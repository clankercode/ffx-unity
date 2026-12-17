-- The Region counter (FFXU's Arena helper, API 50): in the field, a small draggable chip under the
-- minimap that names the region the room lies in (its keeper-screen name, or FFXU's structural
-- "Area N" where the keeper screens have none) with the game's own captured/total count; it sizes
-- itself to the name, so no region name is ever cut off. It hides
-- outside Area Conquest regions (a town, the Monster Arena), and show = "field" keeps it out of
-- battle, cutscenes and full-screen menus; it comes back where it was left (remember). Event-driven
-- (arena_region_changed, captures_changed) plus one draw as the mod loads: no update or frame
-- handler, no per-update work. No [x]: Settings > Mods turns the "Region counter" setting off.

local ID = "arena-counter"

local shown = ffxu.settings.counter == true

-- What the chip shows now: nil while it is closed.
local drawn

local function hide()
  if drawn then ffxu.ui.close(ID) drawn = nil end
end

-- The region's name: the keeper screens' own where they have one, else FFXU's structural name.
local function name(s, area)
  local names = s.arena.area_names
  local n = names and names[area]
  if n ~= nil and n ~= "" then return n end
  return "Area " .. area
end

local function draw()
  local s = ffxu.state
  local r = s.arena_region
  -- known is true wherever the room's read resolved, with area 0 outside the Area Conquest
  -- areas (2..14): a town or the arena, where the chip hides.
  if not shown or r == nil or not r.known or (r.area or 0) < 2 or not s.arena.known then hide() return end
  local done, total = ffxu.area_progress(r.area)
  -- the title is in the key: a keeper name arriving after the region event must redraw too
  local key = name(s, r.area) .. "/" .. r.area .. "/" .. done .. "/" .. total
  if key == drawn then return end
  drawn = key
  -- no width: the chip sizes to its title text (the longest region name), within the screen clamp
  ffxu.ui.window(ID, {
    title = name(s, r.area), anchor = "under_minimap",
    show = "field", avoid_hud = true,
    draggable = true, remember = true,
    items = { { "text", done .. "/" .. total, size = 13 } },
  })
end

-- The setting ("Region counter", in main.lua) turning on or off.
local function set(value)
  shown = value == true
  draw()
end

ffxu.on("arena_region_changed", draw)
ffxu.on("captures_changed", draw)

draw()

return set
