-- Smarter Autobattle (lane B432, API 31): bundled Lua mod.
-- Event-driven (zero update/frame polling -> 0 B/frame when idle).
local Rules = require("lib.rules")
local Logger = require("lib.logger")
local Ui = require("lib.ui")
local Editor = require("lib.editor")

local BUNDLED_PROFILES = { "default", "steal-first", "boss-safe", "plain" }

local app = {
  store = ffxu.store,
  override_enabled = ffxu.settings.override_vanilla ~= false,
  log_vanilla = ffxu.settings.log_vanilla == true,
  paused = ffxu.settings.start_paused == true,
  profile_name = ffxu.store.profile or "default",
  rules = {},
  last_action = nil,
  next_preview = nil,
  held_turn_seq = nil,
  held_actor = nil,
  editor = nil,        -- lane B464: profile manager / rule editor / live flow (lib.editor)
  flow_live = nil,     -- lane B464: the last decision's chart route { rule_index | fallback }
  battle_turn = 0,
  actor_turns = {},
  battle_logging = false,
}

app.logger = Logger.new(app.store)
app.ui = Ui.new(app)
app.editor = Editor.new(app)

local function profile_path(name)
  return "profiles/" .. name .. ".txt"
end

-- Seed bundled profiles into <data>/mod-data/smart-autobattle/profiles/ on first run.
local function seed_bundled_profiles()
  for i = 1, #BUNDLED_PROFILES do
    local name = BUNDLED_PROFILES[i]
    local path = profile_path(name)
    local existing = ffxu.files.read(path)
    if not existing then
      local bundled = ffxu.files.read_bundled(path)
      if bundled then ffxu.files.write(path, bundled) end
    end
  end
end

function app:list_profiles()
  local found = ffxu.files.list("profiles") or {}
  local names, seen = {}, {}
  for i = 1, #found do
    local n = found[i]:match("^profiles/([^/]+)%.txt$")
    if n and not seen[n] then
      seen[n] = true
      names[#names + 1] = n
    end
  end
  if #names == 0 then return { "default" } end
  table.sort(names)
  return names
end

function app:load_profile(name)
  local path = profile_path(name)
  local text = ffxu.files.read(path) or ffxu.files.read_bundled(path)
  if not text then
    name = "default"
    text = ffxu.files.read(profile_path("default")) or ffxu.files.read_bundled(profile_path("default")) or ""
  end
  self.profile_name = name
  self.store.profile = name
  local problems
  self.rules, problems = Rules.parse_profile(text)
  if problems and #problems > 0 then
    -- A typo in a profile is told, never silently ignored (details go to the log).
    for i = 1, #problems do ffxu.log("profile " .. tostring(name) .. ": " .. problems[i]) end
    ffxu.ui.toast("Smarter Autobattle: profile has " .. #problems .. (#problems == 1 and " bad line" or " bad lines"))
    self.profile_problems = problems
  else
    self.profile_problems = nil
  end
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
end

function app:save_profile()
  local text = Rules.serialize_profile(self.profile_name, self.rules)
  local ok, why = ffxu.files.write(profile_path(self.profile_name), text)
  if not ok then
    ffxu.log("could not save profile " .. tostring(self.profile_name) .. ": " .. tostring(why or "unknown error"))
    ffxu.ui.toast("Smarter Autobattle: profile not saved")
  end
  return ok == true, why
end

function app:select_profile(name)
  self:load_profile(name)
  ffxu.ui.toast("Smarter Autobattle: profile " .. self.profile_name)
end

function app:reload_active_profile()
  self:load_profile(self.profile_name)
  ffxu.ui.toast("Smarter Autobattle: reloaded " .. self.profile_name)
end

function app:cycle_profile()
  local list = self:list_profiles()
  local idx = 1
  for i = 1, #list do
    if list[i] == self.profile_name then idx = i break end
  end
  local next_name = list[(idx % #list) + 1] or "default"
  self:select_profile(next_name)
end

function app:toggle_rule(idx)
  local r = self.rules[idx]
  if not r then return end
  r.enabled = not r.enabled
  self:save_profile()
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
end

function app:move_rule(idx, delta)
  local dst = idx + delta
  if dst < 1 or dst > #self.rules then return end
  self.rules[idx], self.rules[dst] = self.rules[dst], self.rules[idx]
  self:save_profile()
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
end

function app:delete_rule(idx)
  if not self.rules[idx] then return end
  table.remove(self.rules, idx)
  self:save_profile()
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
end

function app:add_rule_preset(preset)
  self.rules[#self.rules + 1] = {
    enabled = true,
    id = preset.id,
    character = preset.character,
    when = preset.when,
    action = preset.action,
    target = preset.target,
  }
  self:save_profile()
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
  ffxu.ui.toast("Smarter Autobattle: added " .. preset.id)
end

function app:set_all_rules(on)
  for i = 1, #self.rules do self.rules[i].enabled = on end
  self:save_profile()
  self.ui:refresh_menu()
  self.ui:refresh_window(true)
  if on then
    ffxu.ui.toast("Smarter Autobattle: all rules ON")
  else
    ffxu.ui.toast("Smarter Autobattle: all rules OFF")
  end
end

function app:restore_defaults()
  local bundled = ffxu.files.read_bundled(profile_path("default"))
  if bundled then
    self.rules = Rules.parse_profile(bundled)
    self:save_profile()
    self.ui:refresh_menu()
    self.ui:refresh_window(true)
    ffxu.ui.toast("Smarter Autobattle: defaults restored")
  end
end

function app:reset_position()
  self.store.drag_x = 0
  self.store.drag_y = 0
  self.store.has_drag = false
  self.ui:refresh_window(true)
end

local function target_label(idx)
  if not idx then return "Default" end
  local battlers = ffxu.state.battlers or {}
  for i = 1, #battlers do
    if battlers[i].index == idx then return battlers[i].name end
  end
  return "#" .. tostring(idx)
end

local function format_pick(actor, decision)
  local aname = Rules.actor_name(actor, ffxu.state.battlers)
  if decision.mode == "swap" then
    return string.format("%s: %s [%s]", aname, decision.label or "Swap", decision.rule_id or "")
  elseif decision.mode == "defend" then
    return string.format("%s: Defend [%s]", aname, decision.rule_id or "")
  elseif decision.mode == "fallback" then
    return string.format("%s: Attack [fallback]", aname)
  end
  local tgt = decision.target and (" -> " .. target_label(decision.target)) or ""
  return string.format("%s: %s%s [%s]", aname, decision.label or tostring(decision.command), tgt, decision.rule_id or "")
end

-- Pause holds the open turn natively: without the hold the game's own auto-battle takes a turn that
-- nobody decides (see native MAX_WAIT_UPDATES).
local function sync_hold()
  if app.paused and app.override_enabled then
    local ok, why = ffxu.autobattle.hold(true)
    if not ok and app.hold_refused ~= why then
      app.hold_refused = why
      ffxu.log("autobattle hold refused: " .. tostring(why))
    end
  else
    ffxu.autobattle.hold(false)
    app.hold_refused = nil
  end
end

-- The copy of the chest wait a preview may count on without changing the real one.
local function preview_memo()
  local m = app.chest_memo
  if not m then return nil end
  return { chest_index = m.chest_index, chest_wait = m.chest_wait }
end

local function skipped_text(d)
  if not d or not d.skipped or #d.skipped == 0 then return nil end
  local parts = {}
  for i = 1, #d.skipped do
    parts[#parts + 1] = tostring(d.skipped[i].id) .. " (" .. tostring(d.skipped[i].why) .. ")"
  end
  return table.concat(parts, "; ")
end

-- The window keeps to the first reason and how many more there are; the log has them all.
local function skipped_short(d)
  if not d or not d.skipped or #d.skipped == 0 then return nil end
  local first = d.skipped[1]
  local s = tostring(first.id) .. ": " .. tostring(first.why)
  local cut = 44
  while cut > 0 and s:byte(cut + 1) ~= nil and s:byte(cut + 1) >= 0x80 and s:byte(cut + 1) < 0xC0 do cut = cut - 1 end
  if s:len() > cut then s = s:sub(1, cut) .. "…" end
  if #d.skipped > 1 then s = s .. " +" .. (#d.skipped - 1) end
  return s
end

-- lane B464: the route a decision takes through the rule-flow chart (see lib.editor).
local function note_flow(decision)
  app.flow_live = {
    rule_index = decision.rule_index,
    fallback = decision.fallback == true,
    chest_guard = decision.chest_guard == true,
  }
  if app.editor then app.editor:refresh_flow() end
end

-- lane B464 (test hook): pretend rule <key> (r<i>) just decided, so the chart lights its route.
function sab_test_decide(key)
  local idx = tostring(key or ""):match("^r(%d+)$")
  if not idx then return end
  app.flow_live = { rule_index = tonumber(idx) }
  if app.editor then app.editor:refresh_flow() end
end

function app:execute_turn(turn_seq, actor)
  local ab = ffxu.autobattle.state()
  if not ab or not ab.in_battle or not ab.auto_battle or not ab.turn_ready or ab.turn_seq ~= turn_seq then
    return
  end
  self.logger:observe_enemies(ab, ffxu.state.enemies)

  self.battle_turn = self.battle_turn + 1
  local aturn = (self.actor_turns[actor] or 0) + 1
  self.chest_memo = self.chest_memo or {}
  local decision = Rules.decide(self.rules, ab, ffxu.state.battlers, ffxu.state.enemies, aturn, self.battle_turn, self.chest_memo)
  note_flow(decision)
  self.last_skipped = skipped_text(decision)
  self.last_skipped_short = skipped_short(decision)
  if self.last_skipped and self.last_skipped ~= self.last_skipped_logged then
    self.last_skipped_logged = self.last_skipped
    ffxu.log("skipped: " .. self.last_skipped)
  end
  if decision.given_up then
    ffxu.log("chest: no steal came for " .. tostring(Rules.CHEST_WAIT_TURNS) .. " turns, fighting on")
  end

  -- Submit decision (strictly once per turn_seq; fallback if command rejected).
  local ok, why = ffxu.autobattle.choose(turn_seq, {
    mode = decision.mode,
    command = decision.command,
    parent = decision.parent,
    target = decision.target,
    member = decision.member,
  })
  if not ok then
    ffxu.log("choose rejected (" .. tostring(why) .. "), using fallback")
    decision = { mode = "fallback", rule_id = "fallback", label = "Fallback", fallback = true }
    note_flow(decision)
    ok = ffxu.autobattle.choose(turn_seq, { mode = "fallback" })
  end

  if ok then
    if decision.mode ~= "swap" then
      self.actor_turns[actor] = aturn
    end
    self.held_turn_seq = nil
    self.held_actor = nil
    self.last_action = format_pick(actor, decision)
    self.next_preview = self.paused and "Paused — press Step [O]" or "Waiting for next turn"
    local is_steal = decision.command ~= nil and (decision.label == "Steal" or decision.label == "Mug")
    if ab.commands and decision.command then
      for i = 1, #ab.commands do
        if ab.commands[i].id == decision.command and ab.commands[i].is_steal then
          is_steal = true
          break
        end
      end
    end
    if self.battle_logging then
      self.logger:record_turn({
        actor = actor,
        actor_name = Rules.actor_name(actor, ffxu.state.battlers),
        command = decision.label or tostring(decision.command or decision.mode),
        target = decision.target,
        target_name = decision.target and target_label(decision.target) or "",
        rule = decision.rule_id,
        mode = decision.mode,
        is_steal = is_steal,
      })
    end
    self.ui:refresh_window(false)
  end
end

function app:toggle_pause()
  self.paused = not self.paused
  sync_hold()
  self.ui:refresh_menu()
  if not self.paused and self.held_turn_seq then
    self:execute_turn(self.held_turn_seq, self.held_actor)
  else
    self.ui:refresh_window(true)
  end
end

function app:step_once()
  if not self.paused then
    self.paused = true
  end
  sync_hold()
  if self.held_turn_seq then
    self:execute_turn(self.held_turn_seq, self.held_actor)
  else
    self.ui:refresh_window(true)
  end
end

local function sync_takeover()
  local want = app.override_enabled
  local ok, why = ffxu.autobattle.take_over(want)
  if not ok then
    ffxu.log("take_over(" .. tostring(want) .. ") refused: " .. tostring(why))
  end
  sync_hold()
end

-- Settings › Mods declarative rows (API 14).
ffxu.ui.settings({
  {
    key = "override_vanilla",
    label = "Replace F4 auto-battle",
    kind = "bool",
    default = true,
    description = "When on, Smarter Autobattle replaces the game's F4 auto-battle routine.",
    on_change = function(_, v)
      app.override_enabled = v == true
      sync_takeover()
      app.ui:refresh_window(true)
    end,
  },
  {
    key = "log_vanilla",
    label = "Log vanilla auto-battle",
    kind = "bool",
    default = false,
    description = "Also record JSONL battle logs when fighting under the game's own F4 auto-battle.",
    on_change = function(_, v) app.log_vanilla = v == true end,
  },
  {
    key = "start_paused",
    label = "Start battles paused",
    kind = "bool",
    default = false,
    description = "Hold the first auto-battle pick each battle until Resume or Step.",
    on_change = function(_, v)
      app.paused = v == true
      sync_hold()
    end,
  },
})

-- Free keybinds (Settings › Controls).
ffxu.keys.bind("pause", "P", "Smarter Autobattle: Pause / Resume")
ffxu.keys.bind("step", "O", "Smarter Autobattle: Step 1 turn")

-- Events (zero update/frame polling -> 0 B/frame when idle!).
ffxu.on("autobattle_changed", function(on)
  if not on then
    app.held_turn_seq = nil
    app.held_actor = nil
    app.ui:close_window()
  else
    if ffxu.state.battle and not app.battle_logging and (app.override_enabled or app.log_vanilla) then
      app.battle_logging = true
      app.logger:start_battle(app.profile_name, not app.override_enabled)
    end
    app.ui:refresh_window(true)
  end
end)

ffxu.on("autobattle_turn", function(turn_seq, actor)
  if not app.override_enabled then return end
  if not app.battle_logging then
    app.battle_logging = true
    app.logger:start_battle(app.profile_name, false)
  end
  local ab = ffxu.autobattle.state()
  if not ab then return end
  app.logger:observe_enemies(ab, ffxu.state.enemies)
  if app.paused then
    app.held_turn_seq = turn_seq
    app.held_actor = actor
    local aturn = (app.actor_turns[actor] or 0) + 1
    local preview = Rules.decide(app.rules, ab, ffxu.state.battlers, ffxu.state.enemies, aturn, app.battle_turn + 1, preview_memo())
    note_flow(preview)
    app.last_skipped = skipped_text(preview)
    app.next_preview = format_pick(actor, preview)
    app.ui:refresh_window(true)
    return
  end
  app:execute_turn(turn_seq, actor)
end)

ffxu.on("battle_start", function()
  app.flow_live = nil
  app.battle_turn = 0
  app.actor_turns = {}
  app.held_turn_seq = nil
  app.held_actor = nil
  app.last_action = nil
  app.next_preview = nil
  app.last_skipped = nil
  app.chest_memo = {}
  app.paused = ffxu.settings.start_paused == true
  sync_hold()
  app.battle_logging = false
  if ffxu.state.auto_battle and (app.override_enabled or app.log_vanilla) then
    app.battle_logging = true
    app.logger:start_battle(app.profile_name, not app.override_enabled)
  end
  app.ui:refresh_window(true)
end)

ffxu.on("turn", function(actor, name)
  if not app.battle_logging then return end
  local ab = ffxu.autobattle.state()
  if ab then app.logger:observe_enemies(ab, ffxu.state.enemies) end
  -- When logging vanilla F4 auto-battle (override_enabled == false), log each party turn too.
  if not app.override_enabled and ffxu.state.auto_battle and actor < 20 then
    app.logger:record_turn({
      actor = actor,
      actor_name = name or Rules.actor_name(actor, ffxu.state.battlers),
      command = "Attack (vanilla)",
      rule = "vanilla",
      mode = "vanilla",
    })
  end
end)

ffxu.on("enemies_changed", function()
  if not app.battle_logging then return end
  app.logger:observe_enemies(ffxu.autobattle.state(), ffxu.state.enemies)
end)

ffxu.on("damage", function(who, amount, kind)
  if not app.battle_logging then return end
  app.logger:record_damage(who, amount, kind)
end)

ffxu.on("battle_end", function(seconds, result)
  if app.battle_logging then
    app.logger:observe_enemies(ffxu.autobattle.state(), ffxu.state.enemies)
    app.logger:finish_battle(seconds, result)
    app.battle_logging = false
    app.ui:refresh_menu()
  end
  app.held_turn_seq = nil
  app.held_actor = nil
  app.ui:close_window()
end)

ffxu.on("key", function(name)
  if not ffxu.state.battle or not ffxu.state.auto_battle or not app.override_enabled then return end
  if name == "pause" then app:toggle_pause()
  elseif name == "step" then app:step_once() end
end)

ffxu.on("look_changed", function()
  if app.ui.window_open then app.ui:refresh_window(true) end
end)

-- Boot: seed profile files, load active profile, claim takeover when enabled.
seed_bundled_profiles()
app:load_profile(app.profile_name)
sync_takeover()
