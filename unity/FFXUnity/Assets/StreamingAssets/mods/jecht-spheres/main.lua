-- Jecht Spheres (FFXU's own Lua mod, API 42): on the minimap and the room map, marks every Jecht Sphere the current
-- room's event script places and the game shows now (the save does not hold its bit and the story is past its gate);
-- a sphere the save holds stays dimmed, or leaves the map, as the Collected spheres setting says (Settings › Mods).
-- A sphere still to take is kept on the minimap's rim when it lies beyond the edge, as a chest is; a taken one is not.
-- Where each placed sphere stands, and its bit, comes from the room's own script through ffxu.jecht_spheres.
-- Ten spheres: the nine the rooms place and the tenth, which the story gives at Macalania Woods (docs/modding.md, API
-- 42). How many the save holds, of ten, is a checklist of all ten (found or not, by area, in the order the story
-- reaches them) in the mod's Settings › Mods card and in a window its Esc › Mods action opens over the Esc menu; a
-- toast "Jecht Sphere n/10" when one is taken; and, off by default (Settings › Mods › Count window turns it on), a
-- small window in the field's bottom left corner, folded to its title "Jecht Spheres: n/10"; its [x] turns that
-- setting off again (close_setting, API 41).
-- Each count is one line in the log ("Jecht Spheres: 2 of 10 held: 1 placed, the story's true"), once a count.
-- Event-driven: map_loaded, the first update after the mod loads or reloads, and a setting change. An update handler
-- runs only while it has something to wait for: while the room's script is still being read, and while the room
-- shows a sphere the save does not hold yet (a count read every 16 updates, so a sphere taken in this room dims or
-- leaves the map at once). In every other room nothing runs on an update: the checklist is drawn from the last read.

local WATCH_EVERY = 16 -- updates between two count reads while a sphere of the room is still to take
local READ_TRIES = 240 -- updates to wait for the room's script to be read, then none until the next room
local WINDOW = "jecht-count" -- the count window's id
local LIST = "jecht-list" -- the checklist window's id
local ACTION = "count" -- the id of the Esc › Mods action
local NO_COUNT = "Jecht Spheres: not counted yet" -- the Esc › Mods line while no game gives a count
local NO_GAME = "No game is running: there is nothing to count yet." -- the checklist while no game gives a count
local STORY_LINE = "Macalania Woods's sphere comes with the story."
local ACTION_TEXT = "Which of the ten Jecht Spheres the save holds, by area: a checklist over the Esc menu."

-- The checklist, in the order the story first reaches each area. `bit` is a placed sphere's bit in the mask progress()
-- gives; the tenth has none: the story gives it, and progress()'s fourth answer says when the save holds it.
local SPHERES = {
  { bit = 0, area = "Besaid" },
  { bit = 5, area = "S.S. Liki" },
  { bit = 4, area = "Luca" },
  { bit = 3, area = "Mi'ihen Highroad" },
  { bit = 8, area = "Mushroom Rock Road" },
  { bit = 2, area = "Moonflow" },
  { bit = 1, area = "Thunder Plains" },
  { bit = 7, area = "Macalania Woods - South" },
  { story = true, area = "Macalania Woods - Spring" },
  { bit = 6, area = "Mt. Gagazet" },
}

local wait_left = 0 -- updates left to wait for the room's script (0: not waiting)
local since = 0 -- updates since the last count read
local taken_seen = -1 -- the count progress() gave when the room was marked last (-1: none)
local last_taken = -1 -- the count of the last read, whatever it was for (-1: none yet)
local armed = false -- the room read last showed a sphere still to take (a sphere taken since is toasted)
local shown = "" -- the title the count window is open with ("" : not open)
local list_open = false -- the checklist window is open
local held, total, mask, tenth -- the last read (held nil: no game gave a count)
local line = NO_COUNT -- the label the Esc › Mods action is registered with
local watch -- the update handler of a room that still has a sphere to take (below)
local report -- the Esc › Mods action (below)

-- The ten as the save holds them: one row a sphere, found or not.
local function checklist()
  local rows = {}
  for i, s in ipairs(SPHERES) do
    local found
    if s.story then found = tenth == true else found = mask ~= nil and math.floor(mask / 2 ^ s.bit) % 2 == 1 end
    rows[i] = { text = s.area, found = found }
  end
  return rows
end

-- The checklist window, over the Esc menu (API 35): made again with the rows as they are now.
local function show_list()
  local items
  if held == nil then
    items = { { "text", NO_GAME, size = 14, color = "muted" } }
  else
    local rows = {}
    for i, s in ipairs(checklist()) do
      rows[i] = { s.text, s.found and "[x]" or "[ ]", muted = not s.found }
    end
    items = {
      { "bar", held / total, label = "Found", value = held .. "/" .. total, height = 5 },
      { "table", { "Sphere", "Found" }, rows, id = "spheres", size = 14, max_height = 0 },
      { "text", STORY_LINE, size = 12, color = "muted" },
    }
  end
  ffxu.ui.window(LIST, {
    title = held and ("Jecht Spheres: " .. held .. "/" .. total) or "Jecht Spheres: not counted yet",
    show = "pc_menu",
    closable = true,
    width = 300,
    on_close = function() list_open = false end,
    items = items,
  })
  list_open = true
end

local function hide_list()
  if not list_open then return end
  ffxu.ui.close(LIST)
  list_open = false
end

-- Shows the count: the window, folded to its title (only while the Count window setting is on), the Esc › Mods line,
-- and the checklist window while it is open. The window is asked for again only when its title changed or it was
-- closed, the line only when its label did: the same count costs nothing to show again. The window's [x] turns the
-- Count window setting off, as Settings › Mods does (close_setting, API 41): its on_change comes here through sync.
local function draw()
  if held == nil or ffxu.settings.counter == false then
    if shown ~= "" then
      ffxu.ui.close(WINDOW)
      shown = ""
    end
  else
    local title = "Jecht Spheres: " .. held .. "/" .. total
    if title ~= shown then
      ffxu.ui.window(WINDOW, {
        title = title,
        anchor = "bottom_left",
        show = "field",
        width = 230,
        collapsible = true,
        collapsed = true, -- the same ask every time: a click on the title holds until the window is closed
        closable = true,
        close_setting = "counter", -- the [x] turns "Count window" off: Settings > Mods turns the window on again
        on_close = function() shown = "" end,
        avoid_hud = true,
        items = {
          { "bar", held / total, label = "Found", value = held .. "/" .. total, height = 5 },
          { "text", "Nine the rooms place. " .. STORY_LINE, size = 12, color = "muted" },
        },
      })
      shown = title
    end
  end
  local label = held and ("Jecht Spheres: " .. held .. "/" .. total .. " found") or NO_COUNT
  if label ~= line then
    ffxu.menu.action(ACTION, label, report, ACTION_TEXT)
    line = label
  end
  if list_open then show_list() end
end

-- Reads the count once and shows it; `open` says whether the room shows a sphere still to take. One more sphere than
-- the last read, after a room that showed one to take, is a sphere taken: it is toasted.
local logged = "" -- the line the log last got (one a count, not one a read)

-- The count as one line for the log (the game's log file): where it comes from.
local function say(why)
  local text
  if held == nil then
    text = "Jecht Spheres: no count (" .. tostring(why) .. ")"
  else
    local placed = 0 -- the placed spheres the save holds (the mask's bits)
    for bit = 0, 8 do
      if math.floor(mask / 2 ^ bit) % 2 == 1 then placed = placed + 1 end
    end
    text = string.format("Jecht Spheres: %d of %d held: %d placed, the story's %s", held, total, placed, tostring(tenth == true))
  end
  if text ~= logged then
    ffxu.log(text)
    logged = text
  end
end

local function count(open)
  local why
  held, total, mask, tenth, why = ffxu.jecht_spheres.progress()
  say(why)
  if held ~= nil and armed and last_taken >= 0 and held == last_taken + 1 then
    ffxu.ui.toast("Jecht Sphere " .. held .. "/" .. total)
  end
  last_taken = held or -1
  armed = open
  draw()
  return held, total
end

-- Esc › Mods action: reads the count again, then the checklist over the Esc menu (a second confirm closes it).
function report()
  count(armed) -- the room's own state stays as it was
  if list_open then hide_list() else show_list() end
end

-- The list row of Settings › Mods (API 42) reads nothing of its own: both answers come from the last read.
local function list_rows()
  if held == nil then return nil end
  return checklist()
end

local function list_summary()
  if held == nil then return "" end
  return held .. " / " .. total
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
    local label = held and ("Jecht Sphere " .. held .. "/" .. total) or "Jecht Sphere"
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

-- Esc › Mods action (API 12): the checklist, read again when the player confirms it.
ffxu.menu.action(ACTION, NO_COUNT, report, ACTION_TEXT)

-- Settings › Mods rows: what happens to a sphere the save already holds (API 14); whether the count window shows (off
-- by default); and the checklist of the ten (API 42's list row).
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
    key = "counter",
    label = "Count window",
    description = "A small count of the spheres found, bottom left in the field. Off by default; its [x] turns " ..
      "it off. Esc › Mods and this checklist always have the count.",
    kind = "bool",
    default = false,
    on_change = function() sync() end,
  },
  {
    key = "spheres",
    label = "Jecht Spheres",
    description = "Which of the ten spheres the save holds, by area. " .. STORY_LINE,
    kind = "list",
    rows = list_rows,
    summary = list_summary,
    empty = NO_GAME,
  },
})
