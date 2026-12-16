-- Jecht Spheres (FFXU's own Lua mod, API 37): on the minimap and the room map, marks every Jecht Sphere the current
-- room's event script places and the game shows now (the save does not hold its bit and the story is past its gate);
-- a sphere the save holds stays dimmed, or leaves the map, as the Collected spheres setting says (Settings › Mods).
-- A sphere still to take is kept on the minimap's rim when it lies beyond the edge, as a chest is; a taken one is not.
-- The spheres, their places and their bits all come from the room's own script through ffxu.jecht_spheres: nothing
-- is listed here.
-- It also shows how many are found, in every room: a small window in the field's bottom left corner, folded to its
-- title "Jecht Spheres: n/9" (a click on the title unfolds it; Settings › Mods › Count window takes it away), the
-- same count as an Esc › Mods action that reads it again, and a toast "Jecht Sphere n/9" when a sphere is taken.
-- Event-driven: map_loaded, the first update after the mod loads or reloads, and a setting change. An update handler
-- runs only while it has something to wait for: while the room's script is still being read, and while the room
-- shows a sphere the save does not hold yet (a count read every 16 updates, so a sphere taken in this room dims or
-- leaves the map at once). In every other room nothing runs on an update.

local WATCH_EVERY = 16 -- updates between two count reads while a sphere of the room is still to take
local READ_TRIES = 240 -- updates to wait for the room's script to be read, then none until the next room
local WINDOW = "jecht-count" -- the count window's id
local ACTION = "count" -- the id of the Esc › Mods action
local NO_COUNT = "Jecht Spheres: not counted yet" -- the Esc › Mods line while no game gives a count
local ACTION_TEXT = "How many of the 9 placed Jecht Spheres the save holds. The S.S. Winno's sphere is not counted." ..
  " Confirm to read it again."

local wait_left = 0 -- updates left to wait for the room's script (0: not waiting)
local since = 0 -- updates since the last count read
local taken_seen = -1 -- the count progress() gave when the room was marked last (-1: none)
local last_taken = -1 -- the count of the last read, whatever it was for (-1: none yet)
local armed = false -- the room read last showed a sphere still to take (a sphere taken since is toasted)
local shown = "" -- the title the count window is open with ("" : not open)
local line = NO_COUNT -- the label the Esc › Mods action is registered with
local watch -- the update handler of a room that still has a sphere to take (below)
local report -- the Esc › Mods action (below)

-- Shows the count: the window, folded to its title, and the Esc › Mods line. The window is asked for again only when
-- its title changed or it was closed, the line only when its label did: the same count costs nothing to show again.
local function draw(taken, total)
  if taken == nil or ffxu.settings.count_window == false then
    if shown ~= "" then
      ffxu.ui.close(WINDOW)
      shown = ""
    end
  else
    local title = "Jecht Spheres: " .. taken .. "/" .. total
    if title ~= shown then
      ffxu.ui.window(WINDOW, {
        title = title,
        anchor = "bottom_left",
        show = "field",
        width = 230,
        collapsible = true,
        collapsed = true, -- the same ask every time: a click on the title holds until the window is closed
        avoid_hud = true,
        items = {
          { "bar", total > 0 and taken / total or 0, label = "Found", value = taken .. "/" .. total, height = 5 },
          { "text", "The " .. total .. " spheres the rooms place. The S.S. Winno's is not counted.", size = 12,
            color = "muted" },
        },
      })
      shown = title
    end
  end
  local label = taken and ("Jecht Spheres: " .. taken .. "/" .. total .. " found") or NO_COUNT
  if label ~= line then
    ffxu.menu.action(ACTION, label, report, ACTION_TEXT)
    line = label
  end
end

-- Reads the count once and shows it; `open` says whether the room shows a sphere still to take. One more sphere than
-- the last read, after a room that showed one to take, is a sphere taken: it is toasted.
local function count(open)
  local taken, total = ffxu.jecht_spheres.progress()
  if taken ~= nil and armed and last_taken >= 0 and taken == last_taken + 1 then
    ffxu.ui.toast("Jecht Sphere " .. taken .. "/" .. total)
  end
  last_taken = taken or -1
  armed = open
  draw(taken, total)
  return taken, total
end

-- Esc › Mods action: reads the count again and says it in a toast (or that no game gives a count: the host's own
-- reasons are both a game that is not running, and one short line fits the feed's row).
function report()
  local taken, total = count(armed) -- the room's own state stays as it was
  ffxu.ui.toast("Jecht Spheres: " .. (taken and (taken .. "/" .. total .. " found") or "no game is running"))
end

-- Marks the room again from scratch: none of the room before's are kept. True once the room's spheres are marked
-- (or it has none); false while its script is still being read.
local function sync()
  ffxu.map_markers.clear()
  taken_seen = -1
  local rows, how = ffxu.jecht_spheres.here()
  if how == "reading" then return false end
  local open = false -- the room shows a sphere still to take
  local mark = {}
  if rows ~= nil then
    local keep_taken = ffxu.settings.collected ~= "hide"
    for _, s in ipairs(rows) do
      if s.shown or (s.taken and keep_taken) then
        mark[#mark + 1] = s
        open = open or s.shown
      end
    end
  end
  -- One count read for all of it: the window, the Esc › Mods line, the toast, the label of the markers.
  local taken, total = count(open)
  taken_seen = taken or -1
  if #mark > 0 then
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
  -- Watch the count only while a sphere of this room is still to take.
  ffxu.off("update", watch)
  if open then
    since = 0
    ffxu.on("update", watch)
  end
  return true
end

-- While the room shows a sphere still to take: one count read every WATCH_EVERY updates. A sphere taken in this
-- room is toasted at once, then marked again (dimmed, or gone), and the label counts again.
function watch()
  since = since + 1
  if since < WATCH_EVERY then return end
  since = 0
  local taken = count(true)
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

-- Esc › Mods action (API 12): the count, read again when the player confirms it.
ffxu.menu.action(ACTION, NO_COUNT, report, ACTION_TEXT)

-- Settings › Mods rows (API 14): what happens to a sphere the save already holds, and whether the count window shows.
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
  {
    key = "count_window",
    label = "Count window",
    description = "Show how many spheres are found in a small window in the field, folded to its title. Esc › Mods " ..
      "always has the count.",
    kind = "bool",
    default = true,
    on_change = function() sync() end,
  },
})
