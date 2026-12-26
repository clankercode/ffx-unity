-- Smarter Autobattle (lane B524, API 51): the field "Auto-run Until" window.
--
-- While F4 auto-battle is on in the field, a small draggable window offers Start/Stop and an
-- until-condition (None — run forever; Captured all in this region — every fiend of the room's
-- arena region at the capture max; Item count — lane B564: a held item's count reaching a number,
-- for farming drops until a stock is full). Start hands the walking to FFXU's field loop driver
-- (ffxu.loop, API 51), which runs the leader in a circle that stays on the walk mesh and clear of
-- the exits; the battles F4 fights on the way are the point. The run stops on the condition, on any
-- menu, on a room change and when F4 goes off — the host ends it for a menu, a scripted scene
-- (talk, a chest, a cutscene beat), a room change and a long lost control, and pauses it through a
-- battle, its results page (a battle's tail, skipped or waited for alike) or a short lost control
-- (the status then reads Paused). A stop is news only while a run is on: a room entered or a menu
-- opened between runs leaves the last line as it was. Event-driven only: no update or frame
-- handler (the 0 B/frame rule), one draw per relevant event, state kept in ffxu.store.
--
-- The item-count condition: the window gains the item and its count, the goal's buttons, a search
-- line and a picker of the game's items (the ones the party holds first, then the rest, by name).
-- Keys typed while the pointer is over the window set the goal (digits) or filter the picker
-- (letters); the window API has no text field, so this is its on_key, and the keys still reach
-- the game. The count is read on the inventory-changed event (mix_changed: the host re-reads the
-- bag every frame while a mod handles it, so loot that lands on the results page or back in the
-- field is news before the next battle) and after each battle; never per frame. The choice is
-- kept in the store like the other rows (ar_item, ar_goal).
local M = {}

local ID = "autorun"

local NONE, CAPTURED, ITEM = 1, 2, 3
local CONDITIONS = { "None — run forever", "Captured all in this region", "Item count" }

-- The goal: the count a run stops at (1..99).
local GOAL_DEFAULT, GOAL_MIN, GOAL_MAX = 99, 1, 99
-- Digits typed this close together (seconds of play time) make one number: "5", "0" is 50.
local GOAL_DIGIT_SECONDS = 1.5
local QUERY_MAX = 24
local PICK_MAX_HEIGHT = 150
local SEARCH_HINT = "(type to search)"
local NO_PICK = "(pick an item)"
local NO_MATCH = "No item matches"
local ITEMS_FIRST, ITEMS_LAST = 0x2000, 0x206f -- the game's item table

-- The goal's buttons, as one strip: each id is the change it makes.
local GOAL_STEPS = { { id = "-10", label = "-10" }, { id = "-1", label = "-1" },
  { id = "+1", label = "+1" }, { id = "+10", label = "+10" } }

-- Keys that mean a character of the search. A key's name is the Input System's (ModWindows.Keys):
-- letters arrive as "A".."Z", digits as "Digit1".."Digit0" or "Numpad0".."Numpad9".
local KEY_CHARS = { Space = " ", Minus = "-", NumpadMinus = "-" }

function M.new(app)
  return setmetatable({
    app = app,
    open = false,
    last_sig = "",
    note = nil, -- why the last run ended, one line ("Stopped: ..."), until the next start
    query = "", -- the picker's typed filter
    typed = nil, -- the digits being typed into the goal (at most two)
    typed_at = 0, -- when the last of them was typed (ffxu.state.play_time)
    held_bag = {}, -- what the party holds, by item id (held_counts)
    held_inv = false, -- the inventory table held_bag was read from (false: none yet)
    pick_ids = nil, -- the picker's rows this draw: row -> item id
  }, { __index = M })
end

local function condition(self)
  local c = self.app.store.ar_condition
  if c == CAPTURED then return CAPTURED end
  if c == ITEM then return ITEM end
  return NONE
end

local function clamp_goal(n)
  if type(n) ~= "number" or n ~= n then return GOAL_DEFAULT end
  n = math.floor(n)
  if n < GOAL_MIN then return GOAL_MIN end
  if n > GOAL_MAX then return GOAL_MAX end
  return n
end

local function goal(self) return clamp_goal(self.app.store.ar_goal) end

-- The region's fiends at the capture max: done, total, and the first completed fiend's name (the
-- status names what finished, e.g. "Fiend B 10/10 of 2").
local function region_progress()
  local s = ffxu.state
  local r = s.arena_region
  if not s.arena or not s.arena.known or not r or not r.known then return 0, 0, nil end
  local max = s.arena.max or 10
  local done, finished = 0, nil
  for i = 1, #r.fiends do
    local f = r.fiends[i]
    if (s.arena.captures[f.row + 1] or 0) >= max then
      done = done + 1
      if not finished then finished = f.name end
    end
  end
  return done, #r.fiends, finished
end

local function captured_all()
  local done, total = region_progress()
  return total > 0 and done >= total
end

-- ---- the item-count condition (lane B564) ---------------------------------------------------------------------

-- How many of item <id> the party holds; nil when no game is loaded. An item the party lacks is 0.
local function held(inv, id)
  if inv == nil then return nil end
  local c = inv.counts and inv.counts[id]
  if c and c > 0 then return c end
  return 0
end

-- The game's items, ready for a picker: every named record of the item table (112 at most), by name (lower
-- case, then id). The host reads, sorts and keeps the list per language (ffxu.mix.item_names, API 53) on its
-- own time. Reading one name per item here was this window's first draw: 112 host calls inside one 4 ms event
-- call, each charging the mod for the work behind its name, and on a loaded box the call ran past its budget,
-- which stops the mod (the lane's live run). With no game loaded the list is empty, and read again next time.
local NO_ITEMS = {}

local function catalogue()
  return ffxu.mix.item_names() or NO_ITEMS
end

local function item_label(id)
  local name = ffxu.mix.item_name(id)
  if name and name ~= "" then return name end
  return string.format("item 0x%04x", id)
end

local function chosen_id(self)
  local id = self.app.store.ar_item
  if type(id) == "number" and id == id and id >= ITEMS_FIRST and id <= ITEMS_LAST then return math.floor(id) end
  return nil
end

-- The window shows only in the field with F4 on (show = "field" keeps it out of battle, cutscenes
-- and full-screen menus too), and not while battles are shared with other players (main.lua's
-- app:step_aside stops a run then).
local function wanted(self)
  local s = ffxu.state
  return not self.app.mp_suspended and s.auto_battle and not s.battle and not s.menu and not s.movie and not s.paused
end

function M.close(self)
  if self.open then
    ffxu.ui.close(ID)
    self.open = false
    self.last_sig = ""
  end
end

function M.stop(self, why)
  -- Only this mod's run can stop. A room entered or a menu opened while none is on (the save's own
  -- room_enter at load, a menu between runs) is not news: it must not write "Stopped: ..." over
  -- "Stopped" or over why the last run really ended (lane B553 review: both live stills read
  -- "Stopped: room change" before Start was ever pressed).
  local loop = ffxu.loop.state()
  if not loop.running or loop.owner ~= ffxu.id then return end
  if why then self.note = why end
  ffxu.loop.stop()
end

-- What the party holds, by item id: a plain table, rebuilt only when the host's inventory is a new one (the
-- bag's version or the language changed: the same Lua table comes back while neither did). The picker and the
-- item row read this; one read of the host's bag per entry was the other half of the slow first draw.
function M.held_counts(self, inv)
  if inv ~= self.held_inv then
    local mine = {}
    if inv then
      for i = 1, #inv.items do
        local it = inv.items[i]
        mine[it.id] = it.count
      end
    end
    self.held_bag, self.held_inv = mine, inv
  end
  return self.held_bag
end

-- The condition's rows (lane B564): the item and its count, the goal and its buttons, the search
-- line and the picker. Returns what a later draw compares: the watched item as the status line
-- shows it while a run is on, and everything the rows show that can change.
local function item_rows(self)
  local rows = {}
  local inv = ffxu.mix.inventory()
  local list = catalogue()
  local mine = self:held_counts(inv)
  local id = chosen_id(self)
  local n = goal(self)
  local item_text = NO_PICK
  if id then
    -- nil with no game loaded; an item the party lacks is 0.
    local count = inv and (mine[id] or 0) or nil
    item_text = item_label(id) .. (count and (" ×" .. count) or "")
  end
  rows[#rows + 1] = { "row", "Item", item_text, id = "ar-item" }
  rows[#rows + 1] = { "row", "Stop at", tostring(n), id = "ar-goal" }
  local tabs = {}
  for i = 1, #GOAL_STEPS do
    local step = GOAL_STEPS[i]
    local up = step.id:sub(1, 1) == "+"
    tabs[i] = { id = step.id, label = step.label,
      disabled = (up and n >= GOAL_MAX) or (not up and n <= GOAL_MIN) }
  end
  rows[#rows + 1] = { "tabs", tabs, id = "ar-goal-steps",
    on_click = function(step_id) self:nudge(step_id) end }
  rows[#rows + 1] = { "text", "Hover and type: digits set the number, letters find an item.",
    size = 12, color = "muted", id = "ar-type-hint" }
  rows[#rows + 1] = { "row", "Find", self.query ~= "" and self.query or SEARCH_HINT, id = "ar-search" }

  -- The picker: the party's items first, then the rest, by name; a typed filter keeps the matches.
  local q = self.query
  local cards, ids, selected = {}, {}, 0
  for pass = 1, 2 do
    for i = 1, #list do
      local it = list[i]
      local count = mine[it.id]
      if (pass == 1) == (count ~= nil) and (q == "" or it.lower:find(q, 1, true) ~= nil) then
        cards[#cards + 1] = { badge = count and ("×" .. count) or "", title = it.name }
        ids[#ids + 1] = it.id
        if it.id == id then selected = #cards end
      end
    end
  end
  if #cards == 0 then cards[1] = { badge = "", title = NO_MATCH, muted = true } end
  self.pick_ids = ids
  rows[#rows + 1] = { "cards", cards, id = "ar-pick", max_height = PICK_MAX_HEIGHT, selected = selected,
    on_select = function(row) self:pick(self.pick_ids and self.pick_ids[row]) end }
  local watching = id and item_text or ""
  local sig = watching .. "\n" .. tostring(inv and inv.version or -1) .. "\n" .. q .. "\n"
    .. table.concat(ids, ",") .. "\n" .. n
  return rows, watching, sig
end

function M.refresh(self, force)
  local app = self.app
  if not wanted(self) then
    M.close(self)
    return
  end

  local loop = ffxu.loop.state()
  local running = loop.running and loop.owner == ffxu.id
  local done, total, finished = region_progress()
  local region = ffxu.state.arena_region
  local area = region and region.area or 0
  local area_name = "Area " .. area
  local names = ffxu.state.arena and ffxu.state.arena.area_names
  if names and names[area] and names[area] ~= "" then area_name = names[area] end

  local status
  if running then
    -- A resumed/paused loop_changed refreshes this; no frame handler is needed to learn it.
    status = loop.paused and "Paused…" or "Running…"
  elseif self.note then
    status = self.note
  else
    status = "Stopped"
  end
  if finished then
    -- A capturing status names what finished, as the count does ("Fiend B 10/10 of 2").
    status = status .. " · " .. finished .. " captured"
  end

  -- The item-count condition's rows come after the condition list (and before the footer).
  local extra, item_sig = nil, ""
  if condition(self) == ITEM then
    local watching
    extra, watching, item_sig = item_rows(self)
    if running and watching ~= "" then status = status .. " · " .. watching end
  end

  local rows = {
    { "row", "State", status, id = "ar-status", bold = true },
    { "row", "Region", area_name .. " · " .. done .. "/" .. total .. " at max", id = "ar-region" },
    { "button", running and "Stop" or "Start", id = "ar-toggle",
      color = running and "gold" or "good",
      on_click = function() self:toggle() end },
    { "list", CONDITIONS, id = "ar-condition", selected = condition(self),
      on_select = function(idx)
        app.store.ar_condition = idx == CAPTURED and CAPTURED or (idx == ITEM and ITEM or NONE)
        self:default_item()
        self:check_condition()
        self:refresh(true)
      end },
  }
  if extra then
    for i = 1, #extra do rows[#rows + 1] = extra[i] end
  end
  rows[#rows + 1] = { "text", "Any menu, room change or F4 off stops it.", size = 12, color = "muted" }

  local sig = table.concat({
    status, area_name, tostring(done), tostring(total), tostring(condition(self)),
    tostring(running), tostring(app.store.ar_folded or false),
    tostring(app.store.ar_drag_x or 0), tostring(app.store.ar_drag_y or 0),
    item_sig,
  }, "\n")
  if not force and self.open and sig == self.last_sig then return end
  self.last_sig = sig

  local spec = {
    title = "Auto-run Until",
    anchor = "top_right",
    area = "safe",
    x = 0,
    y = 120,
    width = 240,
    show = "field",
    avoid_hud = true,
    collapsible = true,
    collapsed = app.store.ar_folded == true,
    draggable = true,
    on_fold = function(folded) app.store.ar_folded = folded end,
    on_move = function(dx, dy)
      app.store.ar_drag_x = dx
      app.store.ar_drag_y = dy
      app.store.ar_has_drag = true
    end,
    on_key = function(key) self:on_key(key) end,
    items = rows,
  }
  if app.store.ar_has_drag then
    spec.drag_x = app.store.ar_drag_x or 0
    spec.drag_y = app.store.ar_drag_y or 0
  end

  ffxu.ui.window(ID, spec)
  self.open = true
end

-- The condition is Item count and no item is chosen yet: the party's first item by name is
-- taken (the picker's first row), so the row is usable at once; with an empty bag nothing is
-- picked and Start says so.
function M.default_item(self)
  if condition(self) ~= ITEM or chosen_id(self) then return end
  local inv = ffxu.mix.inventory()
  if not inv then return end
  local list = catalogue()
  local mine = self:held_counts(inv)
  for i = 1, #list do
    local id = list[i].id
    if mine[id] then
      self.app.store.ar_item = id
      return
    end
  end
end

-- A goal button: the step's change, kept inside 1..99.
function M.nudge(self, step_id)
  local change = tonumber(tostring(step_id or ""))
  if change == nil then return end
  self.app.store.ar_goal = clamp_goal(goal(self) + change)
  self.typed = nil
  self:check_condition()
  self:refresh(true)
end

-- A digit typed over the window: the start of a number (two digits at most), or the next digit of
-- one being typed.
function M.type_goal(self, digit)
  local now = ffxu.state.play_time or 0
  local entry = digit
  if self.typed and #self.typed < 2 and now >= self.typed_at and now - self.typed_at <= GOAL_DIGIT_SECONDS then
    entry = self.typed .. digit
  end
  self.typed, self.typed_at = entry, now
  local value = tonumber(entry) or 0
  if value >= GOAL_MIN then self.app.store.ar_goal = clamp_goal(value) end
  self:check_condition()
  self:refresh(true)
end

-- Keys pressed while the pointer is over the window (the window's on_key). Only the Item count
-- condition reads them: digits set the goal, letters (and space, hyphen) filter the picker, and
-- Backspace/Delete take the last letter of the filter away. The keys still reach the game.
function M.on_key(self, key)
  if condition(self) ~= ITEM or type(key) ~= "string" then return end
  local digit = key:match("^Digit(%d)$") or key:match("^Numpad(%d)$")
  if digit then return self:type_goal(digit) end
  if key == "Backspace" or key == "Delete" then
    self.query = self.query:sub(1, -2)
  else
    local ch = KEY_CHARS[key] or key:match("^([A-Z])$")
    if not ch then return end
    if #self.query < QUERY_MAX then self.query = self.query .. ch:lower() end
  end
  self:refresh(true)
end

-- A row of the picker was clicked: that item is the one watched.
function M.pick(self, id)
  if type(id) ~= "number" then return end
  self.app.store.ar_item = id
  self:check_condition()
  self:refresh(true)
end

function M.toggle(self)
  local loop = ffxu.loop.state()
  if loop.running and loop.owner == ffxu.id then
    self.note = "Stopped"
    ffxu.loop.stop()
  else
    self.note = nil
    if condition(self) == ITEM and not chosen_id(self) then
      self.note = "Stopped: no item picked"
      ffxu.ui.toast("Auto-run Until: pick an item first")
      self:refresh(true)
      return
    end
    local ok, why = ffxu.loop.start()
    if not ok then
      self.note = "Stopped: " .. tostring(why)
      ffxu.ui.toast("Auto-run Until: " .. tostring(why))
    else
      -- A condition that holds already ends the run at once: no battle for a stock that is full,
      -- or for a region that is captured. Checked here too because nothing else will change.
      self:check_condition()
    end
  end
  self:refresh(true)
end

-- The until-condition, checked whenever captures, the region or the inventory may have changed and
-- after each battle. Stopping here is the mod's own call (ffxu.loop.stop); the host's gates are
-- the safety net under it.
function M.check_condition(self)
  local c = condition(self)
  local loop = ffxu.loop.state()
  if not loop.running or loop.owner ~= ffxu.id then return end
  if c == CAPTURED then
    if captured_all() then
      self.note = "Stopped: Captured all in this region"
      ffxu.loop.stop()
      ffxu.ui.toast("Auto-run Until: captured all in this region")
      ffxu.log("auto-run: stopped (captured all in this region)")
    end
  elseif c == ITEM then
    local id = chosen_id(self)
    if not id then return end
    local count = held(ffxu.mix.inventory(), id)
    local at = goal(self)
    -- The stop rule: the count reaching the goal ends the run; an item the party lacks (count 0)
    -- never does while the goal is 1 or more; an unknown count (no game) is no reason to stop.
    if count ~= nil and count >= at then
      local name = item_label(id)
      self.note = "Stopped: " .. name .. " ×" .. count
      ffxu.loop.stop()
      -- No "reached": with the longest item name the row must still hold the item and its count whole.
      ffxu.ui.toast("Auto-run Until: " .. name .. " ×" .. count)
      ffxu.log(string.format("auto-run: stopped (item count: %s %d, the goal being %d)", name, count, at))
    end
  end
end

-- The events the window and the run live by. Registered here, in this module, so main.lua needs no
-- new handlers (lane B524 keeps its diff to the mod minimal).
function M.wire(self)
  ffxu.on("autobattle_changed", function(on)
    if not on then
      M.stop(self, "Stopped: auto-battle off")
      M.close(self)
    else
      self:refresh(true)
    end
  end)
  ffxu.on("captures_changed", function()
    self:check_condition()
    self:refresh(false)
  end)
  ffxu.on("arena_region_changed", function()
    self:check_condition()
    self:refresh(false)
  end)
  ffxu.on("mix_changed", function()
    -- The party's items changed (a drop landed, a Steal, an item used): the item count's moment.
    self:check_condition()
    self:refresh(false)
  end)
  ffxu.on("battle_end", function()
    self:check_condition()
    self:refresh(true)
  end)
  ffxu.on("loop_changed", function(on, why)
    -- The host's echo of this mod's own stop() is "stopped": the reason was noted when the mod
    -- stopped (menu opened, room change, the condition), and the echo must not write
    -- "Stopped: stopped" over it (it lands one poll later, which is why no test saw it).
    if not on and why and why ~= "stopped" then self.note = "Stopped: " .. why end
    self:refresh(true)
  end)
  ffxu.on("menu_open", function()
    M.stop(self, "Stopped: menu opened")
    self:refresh(true)
  end)
  ffxu.on("room_enter", function()
    M.stop(self, "Stopped: room change")
    self:refresh(true)
  end)
  self:refresh(true)
end

return M
