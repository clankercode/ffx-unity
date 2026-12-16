-- Region window (FFXU's Capture helper, API 41): in the field, the arena fiends of the region the room lies in, each
-- with the count the arena holds over the most it keeps (Ragora 3/10); fiends at the maximum are dimmed. It hides
-- outside regions with arena fiends (a town, the Monster Arena, a room of story battles), is off until its setting
-- ("Region window") is turned on, and is dragged and reopened where it was left like the other mod windows. Its [x]
-- closes it for this room: the next room brings it back.
--
-- ffxu.state.arena_region changes when the room's region changes (arena_region_changed: another room, or the region
-- becoming known); the counts are ffxu.state.arena.captures (captures_changed). Purely event-driven, plus one draw
-- as the mod loads or reloads (the state is pushed before a mod's chunk runs, so the region may be known already):
-- no update or frame handler, no per-update work.
-- main.lua requires this file: the saved setting values exist when a mod's chunks run.

local ID = "capture-region"
local TITLE = "Captures here"

local shown = ffxu.settings.window == true

-- What the window shows now: nil while it is closed.
local drawn
-- The room whose window the player closed with [x].
local closed_in

local function hide()
  if drawn then ffxu.ui.close(ID) drawn = nil end
end

local function draw()
  local s = ffxu.state
  local r = s.arena_region
  if closed_in == s.map or not shown or r == nil or not r.known or #r.fiends == 0 then hide() return end
  local arena = s.arena
  local key, items = r.area .. "/" .. #r.fiends, {}
  for i, f in ipairs(r.fiends) do
    local n = arena.captures[f.row + 1] or 0
    local done = n >= arena.max
    key = key .. ";" .. n .. (done and "d" or "")
    items[#items + 1] = { "row", f.name, n .. "/" .. arena.max, id = "fiend" .. i, color = done and "muted" or nil }
  end
  if key == drawn then return end
  drawn = key
  ffxu.ui.window(ID, {
    title = TITLE, anchor = "top_right", y = 56, width = 210,
    show = "field", avoid_hud = true,
    draggable = true, remember = true, closable = true, collapsible = true,
    on_close = function() drawn = nil closed_in = s.map end,
    items = items,
  })
end

-- The setting ("Region window", in main.lua) turning on or off.
local function set(value)
  shown = value == true
  closed_in = nil
  draw()
end

ffxu.on("arena_region_changed", draw)
ffxu.on("captures_changed", draw)

draw()

return set
