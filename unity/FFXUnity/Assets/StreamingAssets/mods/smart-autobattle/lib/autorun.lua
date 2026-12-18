-- Smarter Autobattle (lane B524, API 51): the field "Auto-run Until" window.
--
-- While F4 auto-battle is on in the field, a small draggable window offers Start/Stop and an
-- until-condition (None — run forever; or Captured all in this region — every fiend of the room's
-- arena region at the capture max). Start hands the walking to FFXU's field loop driver
-- (ffxu.loop, API 51), which runs the leader in a circle that stays on the walk mesh and clear of
-- the exits; the battles F4 fights on the way are the point. The run stops on the condition, on any
-- menu, on a room change and when F4 goes off — the host ends it for a menu, a scripted scene
-- (talk, a chest, a cutscene beat), a room change and a long lost control, and pauses it through a
-- battle, its results page (a battle's tail, skipped or waited for alike) or a short lost control
-- (the status then reads Paused). A stop is news only while a run is on: a room entered or a menu
-- opened between runs leaves the last line as it was. Event-driven only: no update or frame
-- handler (the 0 B/frame rule), one draw per relevant event, state kept in ffxu.store.
local M = {}

local ID = "autorun"
local CONDITIONS = { "None — run forever", "Captured all in this region" }

function M.new(app)
  return setmetatable({
    app = app,
    open = false,
    last_sig = "",
    note = nil, -- why the last run ended, one line ("Stopped: ..."), until the next start
  }, { __index = M })
end

local function condition(self)
  local c = self.app.store.ar_condition
  if c == 2 then return 2 end
  return 1
end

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

-- The window shows only in the field with F4 on (show = "field" keeps it out of battle, cutscenes
-- and full-screen menus too).
local function wanted(self)
  local s = ffxu.state
  return s.auto_battle and not s.battle and not s.menu and not s.movie and not s.paused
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

  local sig = table.concat({
    status, area_name, tostring(done), tostring(total), tostring(condition(self)),
    tostring(running), tostring(app.store.ar_folded or false),
    tostring(app.store.ar_drag_x or 0), tostring(app.store.ar_drag_y or 0),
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
    items = {
      { "row", "State", status, id = "ar-status", bold = true },
      { "row", "Region", area_name .. " · " .. done .. "/" .. total .. " at max", id = "ar-region" },
      { "button", running and "Stop" or "Start", id = "ar-toggle",
        color = running and "gold" or "good",
        on_click = function() self:toggle() end },
      { "list", CONDITIONS, id = "ar-condition", selected = condition(self),
        on_select = function(idx)
          app.store.ar_condition = idx == 2 and 2 or 1
          self:check_condition()
          self:refresh(true)
        end },
      { "text", "Any menu, room change or F4 off stops it.", size = 12, color = "muted" },
    },
  }
  if app.store.ar_has_drag then
    spec.drag_x = app.store.ar_drag_x or 0
    spec.drag_y = app.store.ar_drag_y or 0
  end

  ffxu.ui.window(ID, spec)
  self.open = true
end

function M.toggle(self)
  local loop = ffxu.loop.state()
  if loop.running and loop.owner == ffxu.id then
    self.note = "Stopped"
    ffxu.loop.stop()
  else
    self.note = nil
    local ok, why = ffxu.loop.start()
    if not ok then
      self.note = "Stopped: " .. tostring(why)
      ffxu.ui.toast("Auto-run Until: " .. tostring(why))
    end
  end
  self:refresh(true)
end

-- The until-condition, checked whenever captures or the region may have changed. Stopping here is
-- the mod's own call (ffxu.loop.stop); the host's gates are the safety net under it.
function M.check_condition(self)
  if condition(self) ~= 2 then return end
  if not ffxu.loop.state().running then return end
  if captured_all() then
    self.note = "Stopped: Captured all in this region"
    ffxu.loop.stop()
    ffxu.ui.toast("Auto-run Until: captured all in this region")
    ffxu.log("auto-run: stopped (captured all in this region)")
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
