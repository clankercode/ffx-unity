-- Jecht Spheres (FFXU's own Lua mod, API 37): on the minimap and the room map, marks every Jecht Sphere the current
-- room's event script places and the game shows now (the save does not hold its bit and the story is past its gate);
-- a sphere the save holds stays dimmed, or leaves the map, as the Collected spheres setting says (Settings › Mods).
-- A sphere still to take is kept on the minimap's rim when it lies beyond the edge, as a chest is; a taken one is not.
-- The spheres, their places and their bits all come from the room's own script through ffxu.jecht_spheres: nothing
-- is listed here.
-- Event-driven: map_loaded, the first update after the mod loads or reloads, and a setting change. An update handler
-- runs only while it has something to wait for: while the room's script is still being read, and while the room
-- shows a sphere the save does not hold yet (a count read every 16 updates, so a sphere taken in this room dims or
-- leaves the map at once). In every other room nothing runs on an update.

local WATCH_EVERY = 16 -- updates between two count reads while a sphere of the room is still to take
local READ_TRIES = 240 -- updates to wait for the room's script to be read, then none until the next room

local wait_left = 0 -- updates left to wait for the room's script (0: not waiting)
local since = 0 -- updates since the last count read
local taken_seen = -1 -- the count progress() gave when the room was marked last (-1: none)
local watch -- the update handler of a room that still has a sphere to take (below)

-- Marks the room again from scratch: none of the room before's are kept. True once the room's spheres are marked
-- (or it has none); false while its script is still being read.
local function sync()
  ffxu.map_markers.clear()
  taken_seen = -1
  local rows, how = ffxu.jecht_spheres.here()
  if how == "reading" then return false end
  local open = false -- the room shows a sphere still to take
  if rows ~= nil then
    local keep_taken = ffxu.settings.collected ~= "hide"
    local mark = {}
    for _, s in ipairs(rows) do
      if s.shown or (s.taken and keep_taken) then
        mark[#mark + 1] = s
        open = open or s.shown
      end
    end
    if #mark > 0 then
      local taken, total = ffxu.jecht_spheres.progress()
      taken_seen = taken or -1
      local label = taken and ("Jecht Sphere " .. taken .. "/" .. total) or "Jecht Sphere"
      local room = ffxu.state.map
      for _, s in ipairs(mark) do
        ffxu.map_markers.set("sphere-" .. s.bit, {
          room = room,
          x = s.x,
          y = s.y,
          z = s.z,
          icon = "star",
          state = s.taken and "done" or "active",
          pinned = not s.taken, -- a sphere still to take stays on the minimap's rim when it lies beyond the edge
          label = label,
        })
      end
    end
  end
  -- Watch the count only while a sphere of this room is still to take.
  ffxu.off("update", watch)
  if open then
    since = 0
    ffxu.on("update", watch)
  end
  return true
end

-- While the room shows a sphere still to take: one count read every WATCH_EVERY updates. A sphere taken in this
-- room is then marked again (dimmed, or gone), and the label counts again.
function watch()
  since = since + 1
  if since < WATCH_EVERY then return end
  since = 0
  local taken = ffxu.jecht_spheres.progress()
  if taken ~= taken_seen then sync() end
end

-- While the room's script is still being read: ask again each update, READ_TRIES times at most.
local function retry()
  wait_left = wait_left - 1
  if sync() or wait_left <= 0 then ffxu.off("update", retry) end
end

local function entered()
  ffxu.off("update", retry) -- one left over from the room before
  ffxu.off("update", watch) -- the room before's; sync adds it again if this room has a sphere to take
  wait_left = READ_TRIES
  if not sync() then ffxu.on("update", retry) end
end

ffxu.on("map_loaded", entered)

-- The first update marks what is already running when the mod loads or reloads, then unregisters itself.
local function first()
  ffxu.off("update", first)
  entered()
end

ffxu.on("update", first)

-- Settings › Mods row (API 14): what happens to a sphere the save already holds.
ffxu.ui.settings({
  {
    key = "collected",
    label = "Collected spheres",
    description = "Dimmed: a sphere the save holds stays on the map, dimmed. Hidden: it leaves the map.",
    kind = "choice",
    choices = { "dim", "hide" },
    labels = { "Dimmed", "Hidden" },
    default = "dim",
    on_change = function() sync() end,
  },
})
