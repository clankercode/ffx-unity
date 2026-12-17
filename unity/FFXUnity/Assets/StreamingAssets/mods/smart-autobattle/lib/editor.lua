-- Smarter Autobattle (lane B464, API 48): profile manager, rule editor and live rule-flow chart.
-- Three windows the battle panel, the Esc › Mods page and each other open:
--   manager — profiles in the mod sandbox: create, copy, rename, delete, export, import, edit
--   editor  — the active profile's rules: pick a row, cycle its fields, move it, add, delete
--   flow    — the rules as a flowchart; a turn's route through it lights up, a click opens the rule
-- The sandbox has no rename, so rename is copy + delete. There is no text field, so new profiles
-- get fresh names (profile-1, profile-2, ...). Every edit saves as soon as it happens.

local M = {}

-- The cycles the editor walks (the engine's own roster and the documented targets; whens offer
-- single terms of the engine's '+'-ANDed expression — edit the .txt for full chains).
local CHARACTERS = {
  "any", "tidus", "yuna", "auron", "kimahri", "wakka", "lulu", "rikku",
  "valefor", "ifrit", "ixion", "shiva", "bahamut", "anima", "yojimbo", "cindy", "sandy", "mindy",
}
local ACTIONS = {
  "fallback", "defend", "steal_chest", "steal_prefer_mug", "swap:thief",
  "cmd:Attack", "cmd:Steal", "cmd:Mug", "cmd:Cure", "cmd:Cura", "cmd:Potion",
  "cmd:Hi-Potion", "cmd:X-Potion", "cmd:Pray",
}
local WHENS = {
  "always", "chest_stealable", "chest_needs_thief", "chest_last_fiend",
  "enemy_stealable", "enemy_flying", "enemy_armored", "enemy_poisoned", "enemy_zombie",
  "enemy_sealable", "ally_hp_below:35", "ally_hp_below:50", "ally_hp_below:75",
  "turn == 1", "turn == 2", "turn == 3",
  "cmd_available:Mug", "cmd_available:Steal",
}
local TARGETS = {
  "default", "first", "lowest_hp", "highest_hp", "flyer", "armored", "stealable",
  "chest", "ally_lowest_hp", "ally_first",
}

local function profile_path(name) return "profiles/" .. name .. ".txt" end
local function export_path(name) return "export/" .. name .. ".txt" end

-- First free name from a stem (profile-1, profile-1-2, ...): create/copy/rename/import never
-- silently overwrite a profile the player may still want.
local function free_name(app, stem)
  local existing = {}
  local names = app:list_profiles()
  for i = 1, #names do existing[names[i]] = true end
  if not existing[stem] then return stem end
  local k = 2
  while existing[stem .. "-" .. k] do k = k + 1 end
  return stem .. "-" .. k
end

local function next_value(current, values)
  local cur = tostring(current or ""):lower()
  for i = 1, #values do
    if values[i]:lower() == cur then return values[(i % #values) + 1] end
  end
  return values[1]
end

local function rule_row(i, r)
  local state = r.enabled and "[on]" or "[off]"
  return string.format("%d %s %s: %s\n-> %s [%s]", i, state, r.character or "any",
    r.when or "always", r.action or "fallback", r.target or "default")
end

-- The chart's graph: start, one diamond and action box a rule (muted when the rule is off), the
-- vanilla fallback at the end, and the last decision as the lit route (app.flow_live, kept by
-- main.lua). Node ids: a rule's diamond is r<i>?, its action box r<i>a.
local function build_graph(app)
  local nodes, edges = {}, {}
  nodes[#nodes + 1] = { id = "start", label = "Turn starts", shape = "start", w = 104, h = 26 }
  for i = 1, #app.rules do
    local r = app.rules[i]
    local who = (r.character == "any" or not r.character) and "Any"
      or (r.character:sub(1, 1):upper() .. r.character:sub(2))
    nodes[#nodes + 1] = {
      id = "r" .. i .. "?", shape = "diamond", w = 190, h = 44, muted = r.enabled == false,
      label = "When: " .. (r.when or "always"):gsub(" %+", " +\n") .. " (" .. who .. ")",
    }
    nodes[#nodes + 1] = {
      id = "r" .. i .. "a", shape = "box", w = 150, h = 30, muted = r.enabled == false,
      label = (r.action or "fallback") .. " -> " .. (r.target or "default"),
    }
    edges[#edges + 1] = { from = i == 1 and "start" or ("r" .. (i - 1) .. "?"), to = "r" .. i .. "?", label = i > 1 and "no" or nil }
    edges[#edges + 1] = { from = "r" .. i .. "?", to = "r" .. i .. "a", label = "yes", tone = "good" }
  end
  nodes[#nodes + 1] = { id = "end", label = "Fallback (vanilla)", shape = "end", w = 130, h = 26 }
  edges[#edges + 1] = { from = #app.rules > 0 and ("r" .. #app.rules .. "?") or "start", to = "end", label = #app.rules > 0 and "no" or nil }

  local path = {}
  local d = app.flow_live
  if d and d.rule_index and d.rule_index >= 1 and d.rule_index <= #app.rules then
    path = { "start", "r" .. d.rule_index .. "?", "r" .. d.rule_index .. "a" }
  elseif d and d.fallback then
    path = { "start" }
    for i = 1, #app.rules do path[#path + 1] = "r" .. i .. "?" end
    path[#path + 1] = "end"
  elseif d and d.chest_guard then
    path = { "start", "end" }
  end
  return { width = 430, nodes = nodes, edges = edges, path = path }
end

function M.new(app)
  return setmetatable({
    app = app,
    manager_open = false,
    editor_open = false,
    flow_open = false,
    manager_profile = app.profile_name or "default",
    rule_idx = 1,
    delete_armed = nil,
    last_chart_sig = "",
  }, { __index = M })
end

-- Which profile the manager's buttons act on: its selection (the active profile to begin with,
-- then whatever New/Copy/Rename/Import just made).
function M:manager_sel()
  local app = self.app
  local names = app:list_profiles()
  for i = 1, #names do
    if names[i] == self.manager_profile then return names[i], i end
  end
  self.manager_profile = app.profile_name or names[1]
  for i = 1, #names do
    if names[i] == self.manager_profile then return names[i], i end
  end
  return names[1], 1
end

-- -- Profile manager -----------------------------------------------------------------------------

function M:open_manager()
  self.manager_open = true
  self.manager_profile = self.manager_profile or self.app.profile_name
  self:refresh_manager()
end

function M:close_manager()
  self.manager_open = false
  self.delete_armed = nil
  ffxu.ui.close("manager")
end

function M:refresh_manager()
  local app = self.app
  if not self.manager_open then return end
  local names = app:list_profiles()
  local cur, curi = self:manager_sel()
  local rows = {}
  for i = 1, #names do rows[i] = names[i] end

  local armed = self.delete_armed == cur
  ffxu.ui.window("manager", {
    title = "Autobattle Profiles",
    anchor = "center", area = "safe", x = 0, y = 0, width = 320,
    show = "always", max_height = 540, closable = true,
    on_close = function() self.manager_open = false; self.delete_armed = nil end,
    items = {
      { "text", "Click a name to make it the battle profile; the buttons work on "
        .. tostring(cur) .. ":", size = 12, color = "muted" },
      {
        "list", rows, id = "profiles", selected = curi or 0,
        on_select = function(idx)
          local n = names[idx]
          if n then
            self.manager_profile = n
            self.delete_armed = nil
            app:select_profile(n)
            self:refresh_manager()
            self:refresh_editor()
            self:refresh_flow()
          end
        end,
      },
      { "button", "New Profile", id = "new", color = "accent", on_click = function() self:manager_new() end },
      { "button", "Copy " .. tostring(cur), id = "copy", on_click = function() self:manager_copy() end },
      { "button", "Rename", id = "rename", on_click = function() self:manager_rename() end },
      { "button", armed and ("Delete " .. tostring(cur) .. "?") or "Delete", id = "delete",
        color = armed and "bad" or "gold", on_click = function() self:manager_delete() end },
      { "button", "Export", id = "export", on_click = function() self:manager_export() end },
      { "button", "Import", id = "import", on_click = function() self:manager_import() end },
      { "text", "Open " .. tostring(cur) .. ":", size = 12, color = "muted" },
      { "button", "Edit Rules...", id = "edit", on_click = function() self:open_editor(cur) end },
      { "button", "Rule Flow...", id = "flow", on_click = function() self:open_flow(cur) end },
    },
  })
end

function M:manager_new()
  local app = self.app
  local name = free_name(app, "profile-1")
  local text = "# Smarter Autobattle profile: " .. name .. "\n"
    .. "# Format: [on|off] <id> | <character> | <when> | <action> | <target>\n"
    .. "# First matching rule wins; no match plays the game's own auto-battle pick.\n"
    .. "on fallback_rule | any | always | fallback | default\n"
  ffxu.files.write(profile_path(name), text)
  self.manager_profile = name
  self.delete_armed = nil
  ffxu.ui.toast("Smarter Autobattle: new profile " .. name)
  self:refresh_manager()
end

function M:manager_copy()
  local app = self.app
  local src = self:manager_sel()
  if not src then return end
  local text = ffxu.files.read(profile_path(src))
  if not text then return end
  local dst = free_name(app, src .. "-copy")
  ffxu.files.write(profile_path(dst), text)
  self.manager_profile = dst
  self.delete_armed = nil
  self:refresh_manager()
end

function M:manager_rename()
  local app = self.app
  local src = self:manager_sel()
  if not src then return end
  local text = ffxu.files.read(profile_path(src))
  if not text then return end
  -- a copy renames back to its base's name: profile-1-copy -> profile-1-renamed
  local base = src:gsub("%-copy$", "")
  local dst = free_name(app, base .. "-renamed")
  ffxu.files.write(profile_path(dst), text)
  ffxu.files.delete(profile_path(src))
  self.manager_profile = dst
  self.delete_armed = nil
  if src == app.profile_name then app:load_profile(dst) end
  self:refresh_manager()
end

function M:manager_delete()
  local app = self.app
  local cur, curi = self:manager_sel()
  if not cur then return end
  if self.delete_armed ~= cur then
    self.delete_armed = cur
    self:refresh_manager()
    return
  end
  ffxu.files.delete(profile_path(cur))
  self.delete_armed = nil
  -- selection falls to the profile above the deleted one (or the first that remains)
  local names = app:list_profiles()
  self.manager_profile = names[math.max(1, (curi or 2) - 1)] or names[1]
  if cur == app.profile_name then app:load_profile(self.manager_profile) end
  self:refresh_manager()
end

function M:manager_export()
  local app = self.app
  local cur = self:manager_sel()
  if not cur then return end
  local text = ffxu.files.read(profile_path(cur))
  if not text then return end
  ffxu.files.write(export_path(cur), text)
  ffxu.ui.toast("Smarter Autobattle: exported " .. cur)
  self:refresh_manager()
end

function M:manager_import()
  local app = self.app
  local cur = self:manager_sel()
  if not cur then return end
  local text = ffxu.files.read(export_path(cur))
  if not text then
    ffxu.ui.toast("Smarter Autobattle: no export for " .. cur)
    return
  end
  -- import under a fresh name, never silently over an existing profile
  local dst = free_name(app, cur .. "-imported")
  ffxu.files.write(profile_path(dst), text)
  self.manager_profile = dst
  ffxu.ui.toast("Autobattle: imported " .. dst)
  self:refresh_manager()
end

-- -- Rule editor -----------------------------------------------------------------------------------
-- The editor edits the active profile (opening it for another profile activates that profile
-- first, like picking it in the manager). Each change saves at once, via the app's own verbs.

function M:open_editor(profile_name, rule_index)
  local app = self.app
  if profile_name and profile_name ~= app.profile_name then app:select_profile(profile_name) end
  self.editor_open = true
  if rule_index then self.rule_idx = rule_index end
  if self.rule_idx < 1 or self.rule_idx > #app.rules then self.rule_idx = 1 end
  self:refresh_editor()
end

function M:close_editor()
  self.editor_open = false
  ffxu.ui.close("editor")
end

function M:refresh_editor()
  local app = self.app
  if not self.editor_open then return end
  local rules = app.rules
  if self.rule_idx > #rules then self.rule_idx = math.max(1, #rules) end
  if self.rule_idx < 1 then self.rule_idx = 1 end
  local rows = {}
  for i = 1, #rules do rows[i] = rule_row(i, rules[i]) end
  local r = rules[self.rule_idx]
  local items = {
    { "text", "Editing " .. tostring(app.profile_name) .. " — changes save at once", size = 13, color = "accent", bold = true },
    {
      "list", rows, id = "rules", selected = self.rule_idx,
      on_select = function(idx)
        self.rule_idx = idx
        self:refresh_editor()
      end,
    },
  }
  if r then
    local idx = self.rule_idx
    local function cycle(field, values)
      local rule = app.rules[idx]
      if rule then
        rule[field] = next_value(rule[field], values)
        app:save_profile()
        app.ui:refresh_menu()
        app.ui:refresh_window(true)
      end
      self:refresh_editor()
      self:refresh_flow()
    end
    items[#items + 1] = { "text", "Rule " .. idx .. " (" .. (r.id or "?") .. "):", size = 13, bold = true }
    items[#items + 1] = { "button", "On/Off: " .. (r.enabled and "on" or "off"), id = "f-enabled",
      on_click = function() app:toggle_rule(idx); self:refresh_editor(); self:refresh_flow() end }
    items[#items + 1] = { "button", "Character: " .. tostring(r.character or "any"), id = "f-character",
      on_click = function() cycle("character", CHARACTERS) end }
    items[#items + 1] = { "button", "When: " .. (r.when or "always"), id = "f-when",
      on_click = function() cycle("when", WHENS) end }
    items[#items + 1] = { "button", "Action: " .. (r.action or "fallback"), id = "f-action",
      on_click = function() cycle("action", ACTIONS) end }
    items[#items + 1] = { "button", "Target: " .. (r.target or "default"), id = "f-target",
      on_click = function() cycle("target", TARGETS) end }
    items[#items + 1] = { "button", "Move Up", id = "r-up", on_click = function() self:editor_move(-1) end }
    items[#items + 1] = { "button", "Move Down", id = "r-down", on_click = function() self:editor_move(1) end }
    items[#items + 1] = { "button", "Delete Rule", id = "r-del", color = "bad",
      on_click = function() app:delete_rule(self.rule_idx); self:refresh_editor(); self:refresh_flow() end }
  else
    items[#items + 1] = { "text", "(no rules — add one below)", size = 13, color = "muted" }
  end
  items[#items + 1] = { "button", "Add Rule", id = "add", color = "accent", on_click = function() self:editor_add() end }
  ffxu.ui.window("editor", {
    title = "Edit Profile: " .. tostring(app.profile_name),
    anchor = "center", area = "safe", x = 0, y = 0, width = 460,
    show = "always", max_height = 760, closable = true,
    on_close = function() self.editor_open = false end,
    items = items,
  })
end

function M:editor_add()
  local app = self.app
  -- a unique id (new_rule, new_rule-2, ...) so the .txt stays valid however often it is pressed
  local taken = {}
  for i = 1, #app.rules do taken[app.rules[i].id] = true end
  local id = "new_rule"
  local k = 2
  while taken[id] do id = "new_rule-" .. k; k = k + 1 end
  app:add_rule_preset({ id = id, character = "any", when = "always", action = "fallback", target = "default" })
  self.rule_idx = #app.rules
  self:refresh_editor()
  self:refresh_flow()
end

function M:editor_move(delta)
  local app = self.app
  local idx = self.rule_idx
  app:move_rule(idx, delta)
  if delta < 0 and idx > 1 then self.rule_idx = idx - 1 end
  if delta > 0 and idx < #app.rules then self.rule_idx = idx + 1 end
  self:refresh_editor()
  self:refresh_flow()
end

-- -- Live flow chart -------------------------------------------------------------------------------

function M:open_flow(profile_name)
  local app = self.app
  if profile_name and profile_name ~= app.profile_name then app:select_profile(profile_name) end
  self.flow_open = true
  self.last_chart_sig = ""
  self:refresh_flow()
end

function M:close_flow()
  self.flow_open = false
  ffxu.ui.close("flow")
end

function M:refresh_flow()
  local app = self.app
  if not self.flow_open then return end
  local graph = build_graph(app)
  -- rebuild only when the rules or the lit route change: an open chart costs nothing a frame
  local sig = tostring(app.profile_name) .. "|" .. #app.rules
  for i = 1, #app.rules do
    local r = app.rules[i]
    sig = sig .. "|" .. (r.enabled and "1" or "0") .. ":" .. tostring(r.character)
      .. ":" .. tostring(r.when) .. ":" .. tostring(r.action) .. ":" .. tostring(r.target)
  end
  sig = sig .. "#" .. table.concat(graph.path, ",")
  if sig == self.last_chart_sig then return end
  self.last_chart_sig = sig

  graph.on_click = function(id)
    local num = id:match("^r(%d+)")
    if num then self:open_editor(app.profile_name, tonumber(num)) end
  end
  ffxu.ui.window("flow", {
    title = "Rule Flow: " .. tostring(app.profile_name),
    anchor = "center", area = "safe", x = 0, y = 0, width = 480,
    show = "always", max_height = 760, closable = true,
    on_close = function() self.flow_open = false end,
    items = {
      { "text", "First matching rule wins. Click a rule to edit it.", size = 12, color = "muted" },
      -- no item cap: the chart scrolls inside the window, so a long profile never clips its end
      { "flow", graph, id = "chart" },
    },
  })
end

return M
