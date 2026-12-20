-- Smarter Autobattle (lane B464, API 48): profile manager, rule editor and live rule-flow chart.
-- Three windows the battle panel, the Esc › Mods page and each other open:
--   manager — profiles in the mod sandbox: create, copy, rename, delete, export, import, edit
--   editor  — the active profile's rules: pick a row, cycle its fields, move it, add, delete
--   flow    — the rules as a flowchart; a turn's route through it lights up, a click opens the rule
-- The sandbox has no rename, so rename is copy + delete. There is no text field, so new profiles
-- get fresh names (profile-1, profile-2, ...). Every edit saves as soon as it happens; what is drawn from
-- the rules (both rule lists, the chart, the Esc menu) is built a slice a frame afterwards by main.lua
-- (app:redraw), never in the click.
-- Import lists the profile files in the mod's export folder: a profile from anywhere (a friend's, the
-- game's own mods/smart-autobattle/profiles folder) is imported by putting its .txt there.
-- Every write and delete goes through what the sandbox answers: a refused file is told, never shown
-- as a profile that exists. And a profile with lines the game could not read is not edited at all.

local M = {}

-- The windows show over FFXU's Esc menu too (API 35): Esc › Mods › Profiles › Editor opens them while
-- that menu is up. With "always" alone they opened hidden under it.
local SHOW = { "always", "pc_menu" }

-- The cycles the editor walks (the engine's own roster and the documented targets; whens offer
-- single terms of the engine's '+'-ANDed expression — edit the .txt for full chains).
local CHARACTERS = {
  "any", "tidus", "yuna", "auron", "kimahri", "wakka", "lulu", "rikku",
  "valefor", "ifrit", "ixion", "shiva", "bahamut", "anima", "yojimbo", "cindy", "sandy", "mindy",
}
local ACTIONS = {
  "fallback", "defend", "flee", "steal_chest", "steal_prefer_mug", "swap:thief",
  "cmd:Attack", "cmd:Steal", "cmd:Mug", "cmd:Cure", "cmd:Cura", "cmd:Potion",
  "cmd:Hi-Potion", "cmd:X-Potion", "cmd:Pray",
  "auto_revive", "swap_has:Provoke", "cmd:Provoke", "cmd:Silence Buster", "cmd:Hastega",
}
local WHENS = {
  "always", "chest_stealable", "chest_needs_thief", "chest_last_fiend",
  "urn_battle", "mod_off:magic-urn-helper", "mod_on:magic-urn-helper",
  "enemy_stealable", "enemy_flying", "enemy_armored",
  "enemy_status:poison", "enemy_status:zombie", "enemy_status:haste", "enemy_not_status:poison",
  "ally_status:haste", "ally_not_status:haste",
  "ally_hp_below:35", "ally_hp_below:50", "ally_hp_below:75",
  "turn == 1", "turn == 2", "turn == 3",
  "cmd_available:Mug", "cmd_available:Steal",
  "ally_ko", "enemy:malboro", "enemy:demonolith", "enemy:qactuar", "enemy:qactuar+3",
  "enemy_not_status:malboro:provoke", "enemy_not_status:demonolith:silence",
}
local TARGETS = {
  "default", "first", "lowest_hp", "flyer", "armored", "stealable", "chest", "ally_lowest_hp", "ko",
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

-- One place for every profile write. The sandbox answers false when it refuses a file (the mod's folder is
-- at its file cap, a name it will not take): the refusal is told, and the caller does not go on to show
-- a profile that was not made.
local function write_profile(path, text)
  local ok, why = ffxu.files.write(path, text)
  if not ok then
    ffxu.log("could not write " .. path .. ": " .. tostring(why or "unknown error"))
    ffxu.ui.toast("Smarter Autobattle: profile not saved")
    return false
  end
  return true
end

-- One place for every profile delete, the same way.
local function delete_profile(path)
  local ok, why = ffxu.files.delete(path)
  if not ok then
    ffxu.log("could not delete " .. path .. ": " .. tostring(why or "unknown error"))
    ffxu.ui.toast("Smarter Autobattle: delete failed")
    return false
  end
  return true
end

-- The profile files directly in the mod's export folder, by name: what Import offers.
local function import_files(app)
  return app:list_txt_names("export")
end

local function next_value(current, values)
  local cur = tostring(current or ""):lower()
  for i = 1, #values do
    if values[i]:lower() == cur then return values[(i % #values) + 1] end
  end
  return values[1]
end

-- Which route is lit, as a key that changes exactly when the chart's path does (see refresh_flow).
local function route_key(app)
  local d = app.flow_live
  if not d then return "" end
  if d.rule_index and d.rule_index >= 1 and d.rule_index <= #app.rules then return "rule" .. d.rule_index end
  if d.fallback then return "fallback" end
  if d.chest_guard then return "chest" end
  return ""
end

-- The lit route (node ids) that route_key names: the rule's diamond and action box, every diamond for the
-- vanilla fallback, or the chest guard's short way to the end.
local function flow_path(app)
  local d = app.flow_live
  if not d then return {} end
  local n = #app.rules
  if d.rule_index and d.rule_index >= 1 and d.rule_index <= n then
    return { "start", "r" .. d.rule_index .. "?", "r" .. d.rule_index .. "a" }
  elseif d.fallback then
    local path = { "start" }
    for i = 1, n do path[#path + 1] = "r" .. i .. "?" end
    path[#path + 1] = "end"
    return path
  elseif d.chest_guard then
    return { "start", "end" }
  end
  return {}
end

function M.new(app)
  return setmetatable({
    app = app,
    manager_open = false,
    editor_open = false,
    flow_open = false,
    manager_profile = app.profile_name or "default",
    import_open = false,
    rule_idx = 1,
    delete_armed = nil,
    last_chart_version = -1, -- the rules_version and the route the chart was last shown from
    last_chart_route = nil,
  }, { __index = M })
end

-- Which profile the manager's buttons act on: its selection (the active profile to begin with,
-- then whatever New/Copy/Rename/Import just made).
function M:manager_sel(names)
  local app = self.app
  names = names or app:list_profiles()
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
  self:close_import()
  ffxu.ui.close("manager")
end

function M:refresh_manager()
  local app = self.app
  if not self.manager_open then return end
  local names = app:list_profiles()
  local cur, curi = self:manager_sel(names)
  local rows = {}
  for i = 1, #names do rows[i] = names[i] end

  local armed = self.delete_armed == cur
  ffxu.ui.window("manager", {
    title = "Autobattle Profiles",
    anchor = "center", area = "safe", x = 0, y = 0, width = 320,
    show = SHOW, max_height = 540, closable = true,
    on_close = function() self.manager_open = false; self.delete_armed = nil; self:close_import() end,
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
            -- the profile is read a slice a frame (app.select_profile; a pick while it is being read reads again:
            -- the file may have been fixed by hand), and an open editor and chart change with it
            app:select_profile(n)
            self:refresh_manager()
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
  self.delete_armed = nil
  if not write_profile(profile_path(name), text) then
    self:refresh_manager()
    return
  end
  self.manager_profile = name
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
  if not write_profile(profile_path(dst), text) then return end
  self.manager_profile = dst
  self.delete_armed = nil
  self:refresh_manager()
end

-- Rename is copy + delete, so the profile is never lost: the copy is written first, and the old file
-- goes only when that worked. A rename of the battle profile keeps it as the battle profile.
function M:manager_rename()
  local app = self.app
  local src = self:manager_sel()
  if not src then return end
  local text = ffxu.files.read(profile_path(src))
  if not text then return end
  -- a copy renames back to its base's name: profile-1-copy -> profile-1-renamed
  local base = src:gsub("%-copy$", "")
  local dst = free_name(app, base .. "-renamed")
  if not write_profile(profile_path(dst), text) then return end
  self.manager_profile = dst
  self.delete_armed = nil
  if not delete_profile(profile_path(src)) then
    -- both files are there now; the copy under its new name is what the manager shows
    self:refresh_manager()
    return
  end
  app:note_profile_deleted(src)
  -- a renamed battle profile is read again as its new name, and an open editor and chart with it
  if src == app.profile_name then app:select_profile(dst, { kind = "replace" }) end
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
  self.delete_armed = nil
  if not delete_profile(profile_path(cur)) then
    self:refresh_manager()
    return
  end
  app:note_profile_deleted(cur)
  -- selection falls to the profile above the deleted one (or the first that remains)
  local names = app:list_profiles()
  self.manager_profile = names[math.max(1, (curi or 2) - 1)] or names[1]
  local active_gone = cur == app.profile_name
  if active_gone then
    -- another profile is the battle profile from here: said, as picking one is, and an open editor and
    -- chart change with it (app.select_profile)
    app:select_profile(self.manager_profile, { kind = "replace" })
  end
  self:refresh_manager()
end

function M:manager_export()
  local cur = self:manager_sel()
  if not cur then return end
  local text = ffxu.files.read(profile_path(cur))
  if not text then return end
  if not write_profile(export_path(cur), text) then return end
  ffxu.ui.toast("Smarter Autobattle: exported " .. cur)
  self:refresh_manager()
end

-- -- Import: a window listing the profile files in the mod's export folder ---------------------------------
-- Before, Import read export/<the selected profile>.txt and nothing else could be brought in. The folder
-- is where a profile from anywhere is put (a friend's, a backup, the game's own
-- mods/smart-autobattle/profiles folder): a click on a name imports that file.

function M:manager_import()
  local files = import_files(self.app)
  self.import_open = true
  local items = {}
  if #files == 0 then
    items[#items + 1] = { "text", "No profile files to import.", size = 13, bold = true }
    items[#items + 1] = { "text", "Put a profile .txt into this mod's export folder, then press Import again:"
      .. " mod-data/smart-autobattle/export/", size = 12, color = "muted" }
  else
    local rows = {}
    for i = 1, #files do rows[i] = files[i] end
    items[#items + 1] = { "text", "Click a file to import it as a profile (under its own name, or the next free one):",
      size = 12, color = "muted" }
    items[#items + 1] = {
      "list", rows, id = "import-files", selected = 0,
      on_select = function(idx)
        local stem = files[idx]
        if stem then self:do_import(stem) end
      end,
    }
  end
  items[#items + 1] = { "button", "Back", id = "back", on_click = function() self:close_import() end }
  ffxu.ui.window("import", {
    title = "Import a Profile",
    anchor = "center", area = "safe", x = 0, y = 0, width = 380,
    show = SHOW, closable = true,
    on_close = function() self.import_open = false end,
    items = items,
  })
end

function M:close_import()
  self.import_open = false
  ffxu.ui.close("import")
end

function M:do_import(stem)
  local app = self.app
  local text = ffxu.files.read(export_path(stem))
  if not text then
    ffxu.log("could not read " .. export_path(stem))
    ffxu.ui.toast("Smarter Autobattle: import failed")
    self:close_import()
    self:refresh_manager()
    return
  end
  -- import under a fresh name, never silently over an existing profile
  local dst = free_name(app, stem)
  if write_profile(profile_path(dst), text) then
    self.manager_profile = dst
    self.delete_armed = nil
    ffxu.ui.toast("Autobattle: imported " .. dst)
  end
  self:close_import()
  self:refresh_manager()
end

-- -- Rule editor -----------------------------------------------------------------------------------
-- The editor edits the active profile (opening it for another profile activates that profile
-- first, like picking it in the manager). Each change saves at once, via the app's own verbs.

function M:open_editor(profile_name, rule_index)
  local app = self.app
  -- like picking it in the manager (one already being read is not read again)
  if profile_name and profile_name ~= app.profile_name and app.loading ~= profile_name then app:select_profile(profile_name) end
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
  -- The rows are the app's (Rules.editor_row), built by app:redraw from the rules as they are now; while they
  -- are being built again the window stays as it was.
  if not app:ensure("rows") then return end
  local rows = app.editor_rows
  local rules = app.rules
  if self.rule_idx > #rules then self.rule_idx = math.max(1, #rules) end
  if self.rule_idx < 1 then self.rule_idx = 1 end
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
  local problems = app.profile_problems
  local unreadable = problems ~= nil and #problems > 0
  if unreadable then
    -- A profile with a line the game could not read is not edited: the first change would save the rules
    -- as they were read, and the line the player wrote would be gone from the file. It says so instead.
    local name = tostring(app.profile_name)
    items[#items + 1] = { "text", name .. " has " .. #problems .. (#problems == 1 and " line" or " lines")
      .. " the game could not read (they are in the log). Nothing is edited or saved until profiles/"
      .. name .. ".txt is fixed by hand and the profile is picked again.", size = 13, color = "bad" }
  elseif r then
    local idx = self.rule_idx
    -- each button is one of the app's verbs: it saves, and asks for the windows to be drawn again (app.redraw)
    local function cycle(field, values)
      local rule = app.rules[idx]
      if rule then app:set_rule_field(idx, field, next_value(rule[field], values)) end
    end
    items[#items + 1] = { "text", "Rule " .. idx .. " (" .. (r.id or "?") .. "):", size = 13, bold = true }
    items[#items + 1] = { "button", "On/Off: " .. (r.enabled and "on" or "off"), id = "f-enabled",
      on_click = function() app:toggle_rule(idx) end }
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
      on_click = function() app:delete_rule(self.rule_idx) end }
  else
    items[#items + 1] = { "text", "(no rules — add one below)", size = 13, color = "muted" }
  end
  if not unreadable then
    items[#items + 1] = { "button", "Add Rule", id = "add", color = "accent", on_click = function() self:editor_add() end }
  end
  ffxu.ui.window("editor", {
    title = "Edit Profile: " .. tostring(app.profile_name),
    anchor = "center", area = "safe", x = 0, y = 0, width = 460,
    show = SHOW, max_height = 760, closable = true,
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
end

function M:editor_move(delta)
  local app = self.app
  local idx = self.rule_idx
  app:move_rule(idx, delta)
  if delta < 0 and idx > 1 then self.rule_idx = idx - 1 end
  if delta > 0 and idx < #app.rules then self.rule_idx = idx + 1 end
end

-- A click on the chart (main.lua gives the graph this function): a rule's node opens that rule in the editor.
function M:chart_click(id)
  local num = id:match("^r(%d+)")
  if num then self:open_editor(self.app.profile_name, tonumber(num)) end
end

-- -- Live flow chart -------------------------------------------------------------------------------

function M:open_flow(profile_name)
  local app = self.app
  if profile_name and profile_name ~= app.profile_name and app.loading ~= profile_name then app:select_profile(profile_name) end
  self.flow_open = true
  self.last_chart_version = -1 -- the window was closed: shown again whatever the rules
  self:refresh_flow()
end

function M:close_flow()
  self.flow_open = false
  ffxu.ui.close("flow")
end

function M:refresh_flow()
  local app = self.app
  if not self.flow_open then return end
  -- The graph is the app's (app.flow_graph): built by app:redraw when the rules change, a slice a frame. The
  -- chart is shown again only when the rules change or the lit route does, so an open chart costs nothing a
  -- frame, and a turn's route is lit on the turn itself (the route is a handful of node ids). While a new graph
  -- is being built the chart stays as it was.
  if not app:ensure("flow") then return end
  local version, route = app.rules_version, route_key(app)
  if version == self.last_chart_version and route == self.last_chart_route then return end
  self.last_chart_version, self.last_chart_route = version, route
  local graph = app.flow_graph
  graph.path = flow_path(app)
  local items = {
    { "text", "First matching rule wins. Click a rule to edit it.", size = 12, color = "muted" },
  }
  local problems = app.profile_problems
  local unread = (problems ~= nil and #problems > 0) and #problems or 0
  if unread > 0 then
    -- the chart is what the game read: say that some of the file was not read, or the chart reads as all there is
    items[#items + 1] = { "text", unread .. " line(s) of this profile the game could not read (they are in the log)."
      .. " The chart shows the rules that were read; nothing is saved until profiles/"
      .. tostring(app.profile_name) .. ".txt is fixed by hand.", size = 12, color = "bad" }
  end
  -- no item cap: the chart scrolls inside the window, so a long profile never clips its end
  items[#items + 1] = { "flow", graph, id = "chart" }
  ffxu.ui.window("flow", {
    title = "Rule Flow: " .. tostring(app.profile_name),
    anchor = "center", area = "safe", x = 0, y = 0, width = 480,
    show = SHOW, max_height = 760, closable = true,
    on_close = function() self.flow_open = false end,
    items = items,
  })
end

return M
