-- Smarter Autobattle (lane B432, API 31): bundled Lua mod.
-- Event-driven (zero update/frame polling -> 0 B/frame when idle).
local Rules = require("lib.rules")
local Logger = require("lib.logger")
local Ui = require("lib.ui")
local Editor = require("lib.editor")
local Autorun = require("lib.autorun") -- lane B524: the field "Auto-run Until" window (API 51)
local Index = require("lib.ruleindex") -- lane B544: the rules by character, so a turn does not look at every rule
Rules.use_index(Index)

local BUNDLED_PROFILES = { "default", "steal-first", "boss-safe", "plain" }

local app = {
  store = ffxu.store,
  override_enabled = ffxu.settings.override_vanilla ~= false,
  log_vanilla = ffxu.settings.log_vanilla == true,
  paused = ffxu.settings.start_paused == true,
  auto_revive = ffxu.settings.auto_revive ~= false, -- lane B523: the panel checkbox (default on)
  profile_name = ffxu.store.profile or "default",
  rules = {},
  last_action = nil,
  next_preview = nil,
  held_turn_seq = nil,
  held_actor = nil,
  deciding_seq = nil, -- the open turn a task is deciding (app:release_turn); the game's turn is held meanwhile
  step_seq = nil,     -- the held turn a Step was pressed for: that one is taken, and the mod stays paused
  keys = {},          -- the keys that were bound (bind_key below): what the panel and its hints name
  editor = nil,        -- lane B464: profile manager / rule editor / live flow (lib.editor)
  flow_live = nil,     -- lane B464: the last decision's chart route { rule_index | fallback }
  -- B464 review: what is drawn from the rules, and from which rules (see app:redraw below)
  rules_version = 0,   -- up by one with every change of the rules (an edit, a move, another profile)
  panel_rows = {},     -- the battle panel's rule rows, one a rule (Rules.panel_row)
  editor_rows = {},    -- the rule editor's rows, one a rule (Rules.editor_row)
  rules_enabled = 0,   -- how many rules are on
  rows_version = -1,   -- the rules_version panel_rows, editor_rows and rules_enabled were built from
  flow_graph = nil,    -- the chart's nodes and edges (without the lit route)
  flow_version = -1,
  dirty = {},          -- the parts asked for and not built yet
  redrawing = false,   -- the redraw task is running or queued
  panel_pending = false, -- a panel refresh asked for in a click; done in a task (lane B523)
  load_seq = 0,        -- up by one with every profile read started: one begun before is not adopted
  loading = nil,       -- the name of the profile being read, while one is
  load_kind = nil,     -- "pick", or "replace" when the profile in use no longer exists (see rules_changed)
  battle_turn = 0,
  actor_turns = {},
  battle_logging = false,
  -- Battles are shared with other players' games (multiplayer): FFXU has taken the auto-battle back until they are not,
  -- and this mod is paused (app:step_aside, app:come_back). It may have been loaded into that.
  mp_suspended = ffxu.autobattle.suspended(),
}

-- Whether the auto-battle is this mod's now: the player wants it, and no battles are shared. (FFXU is asked, not
-- mp_suspended: a task or a click may come in the frame before autobattle_suspended does.)
function app:plays()
  return self.override_enabled and not ffxu.autobattle.suspended()
end

app.logger = Logger.new(app.store)
app.ui = Ui.new(app)
app.editor = Editor.new(app)
app.autorun = Autorun.new(app)

local function profile_path(name)
  return "profiles/" .. name .. ".txt"
end

-- A name the sandbox will read back: the characters ffxu.files takes in a path segment, and not one of the
-- reserved device names it refuses. A profile file with any other name sits in the folder unseen: it could not
-- be opened, edited or exported, so it is never offered.
local function usable_name(name)
  if type(name) ~= "string" or name == "" or #name > 100 then return false end
  if not name:match("^[A-Za-z0-9._-]+$") then return false end
  local stem = name:match("^[^.]*"):upper()
  if stem == "CON" or stem == "PRN" or stem == "AUX" or stem == "NUL" then return false end
  if #stem == 4 and (stem:sub(1, 3) == "COM" or stem:sub(1, 3) == "LPT") and stem:sub(4, 4):match("^%d$") then
    return false
  end
  return true
end

local function deleted_key(name) return "profile_deleted_" .. name end

local function is_bundled(name)
  for i = 1, #BUNDLED_PROFILES do
    if BUNDLED_PROFILES[i] == name then return true end
  end
  return false
end

-- Called when a profile file is deleted (Delete, and Rename, which is copy + delete). A bundled one is
-- remembered in the store, so the seeding below never brings it back.
function app:note_profile_deleted(name)
  name = tostring(name or "")
  if is_bundled(name) then self.store[deleted_key(name)] = true end
end

-- Seed the bundled profiles into <data>/mod-data/smart-autobattle/profiles/ on first run. Not over one the
-- player deleted or renamed (see note_profile_deleted): before, they came back at every mod load, so deleting
-- one in the manager lasted only until the next game start. A bundled profile a later build adds still seeds.
local function seed_bundled_profiles()
  for i = 1, #BUNDLED_PROFILES do
    local name = BUNDLED_PROFILES[i]
    local path = profile_path(name)
    if not app.store[deleted_key(name)] and not ffxu.files.read(path) then
      local bundled = ffxu.files.read_bundled(path)
      if bundled then ffxu.files.write(path, bundled) end
    end
  end
end

-- Sorted names (without .txt) of the profile files directly in the mod's <sub> folder that the sandbox can
-- read back; anything else there is passed over.
function app:list_txt_names(sub)
  local found = ffxu.files.list(sub) or {}
  local prefix = "^" .. sub .. "/([^/]+)%.txt$"
  local names, seen = {}, {}
  for i = 1, #found do
    local n = found[i]:match(prefix)
    if n and usable_name(n) and not seen[n] then
      seen[n] = true
      names[#names + 1] = n
    end
  end
  table.sort(names)
  return names
end

function app:list_profiles()
  local names = self:list_txt_names("profiles")
  if #names == 0 then return { "default" } end
  return names
end

-- Reads profile <name> and makes it the battle profile. The profile in use stays, whole, until the new one has
-- been read, so nothing is ever half of each. <opts.sync> reads at once (boot, under the load budget); otherwise
-- the file is read a slice a frame by a task (ffxu.task, API 23). <opts.tell> is "profile" or "reloaded" for a
-- toast naming the profile that became active (nothing is toasted without it). <opts.kind> is "replace" when the
-- profile in use no longer exists (it was deleted or renamed): see rules_changed.
function app:load_profile(name, opts)
  opts = opts or {}
  local path = profile_path(name)
  local text = ffxu.files.read(path) or ffxu.files.read_bundled(path)
  if not text then
    name = "default"
    text = ffxu.files.read(profile_path("default")) or ffxu.files.read_bundled(profile_path("default")) or ""
  end
  if opts.sync then
    local rules, problems = Rules.parse_profile(text)
    self:adopt_profile(name, rules, problems, opts.tell, true)
    return
  end
  self.load_seq = self.load_seq + 1
  local seq = self.load_seq
  self.loading, self.load_kind = name, opts.kind or "pick"
  local function read()
    local rules, problems = Rules.parse_profile(text, function()
      ffxu.yield()
      return seq == app.load_seq
    end)
    if seq == app.load_seq then self:adopt_profile(name, rules, problems, opts.tell) end
  end
  if ffxu.task(read) == true then return end
  -- no task free (a mod has 8): read at once, as before there were slices, rather than never
  self:adopt_profile(name, Rules.parse_profile(text), opts.tell)
end

-- Makes <rules> (as Rules.parse_profile read them) the battle profile, under the name <name>. A profile with
-- lines the game could not read is used as far as it reads.
function app:adopt_profile(name, rules, problems, tell, sync)
  self.profile_name = name
  self.store.profile = name
  self.rules = rules
  self.rules_version = self.rules_version + 1
  Rules.reindex(self.rules) -- lane B544: the rules in use are another table now
  if problems and #problems > 0 then
    -- A typo in a profile is told, never silently ignored (details go to the log).
    for i = 1, #problems do ffxu.log("profile " .. tostring(name) .. ": " .. problems[i]) end
    ffxu.ui.toast("Smarter Autobattle: profile has " .. #problems .. (#problems == 1 and " bad line" or " bad lines"))
    self.profile_problems = problems
  else
    self.profile_problems = nil
  end
  if tell == "profile" then ffxu.ui.toast("Smarter Autobattle: profile " .. name)
  elseif tell == "reloaded" then ffxu.ui.toast("Smarter Autobattle: reloaded " .. name) end
  self.loading, self.load_kind = nil, nil
  if sync then self:redraw_now("rows", "menu") else self:redraw("rows", "flow", "menu") end
end

-- -- Redraw: a slice a frame ------------------------------------------------------------------------------
-- Nothing that grows with a profile is drawn in the handler that changed something. A handler changes the
-- rules, saves, and asks for what is out of date (app:redraw). One background task builds what was asked for,
-- a bounded slice a resume, and shows a window as soon as its own part is built. A window is only ever shown
-- from parts built from the rules as they are now (app.rules_version): while a part is being rebuilt its window
-- stays as it was, whole and of one profile. Before (B464 review) one click on a 50-rule profile redrew the
-- Esc menu, the battle panel, the editor and the chart on the spot: 15 ms in the click, over an event's budget,
-- and the mod was stopped.
local ROWS_A_SLICE = 12       -- rules whose rows are built before a resume must end
local FLOW_A_SLICE = 8       -- rules whose chart nodes are built before a resume must end
local SLICE_SECONDS = 0.0015  -- a resume yields once it has run this long (os.clock; where the clock is coarse
                              -- the counts above are the limit)
local REDRAW_ORDER = { "rows", "flow", "menu" }

-- Asks for parts to be built and shown from the rules as they are now: "rows" (the rule lists of the battle
-- panel and of the rule editor), "flow" (the chart's graph) and "menu" (Esc > Mods > Smarter Autobattle).
-- Asking again before the task has run is still one round.
function app:redraw(...)
  for i = 1, select("#", ...) do self.dirty[(select(i, ...))] = true end
  if self.redrawing then return end
  self.redrawing = true
  if ffxu.task(function() self:redraw_round(true) end) == true then return end
  self:redraw_round(false) -- no task free (a mod has 8): built now, as before there were slices, rather than never
end

-- Boot only: built on the spot, under the load budget, so the first frame has its rows and its menu.
function app:redraw_now(...)
  for i = 1, select("#", ...) do self.dirty[(select(i, ...))] = true end
  self:redraw_round(false)
end

function app:redraw_round(sliced)
  local t0 = os.clock()
  while true do
    local part = nil
    for i = 1, #REDRAW_ORDER do
      if self.dirty[REDRAW_ORDER[i]] then part = REDRAW_ORDER[i] break end
    end
    if not part then break end
    self.dirty[part] = nil
    t0 = self:redraw_part(part, sliced, t0)
    if sliced and os.clock() - t0 >= SLICE_SECONDS then
      ffxu.yield()
      t0 = os.clock()
    end
  end
  self.redrawing = false
end

-- Builds one part and shows it. Returns the slice's clock, restarted after a yield.
function app:redraw_part(part, sliced, t0)
  local rules = self.rules
  local version = self.rules_version
  -- After rule <i>: yields once this resume has run its slice (the clock is looked at every fourth rule), and
  -- must at every <every> rules, where the clock is coarse. True when the rules changed meanwhile (a click):
  -- then this part is asked for again, and built from the rules as they are now.
  local function pause(i, every)
    if not sliced then return false end
    if i % every ~= 0 and (i % 4 ~= 0 or os.clock() - t0 < SLICE_SECONDS) then return false end
    ffxu.yield()
    t0 = os.clock()
    return version ~= self.rules_version
  end
  if part == "rows" then
    local panel, editor, enabled = {}, {}, 0
    for i = 1, #rules do
      local r = rules[i]
      panel[i] = Rules.panel_row(r)
      editor[i] = Rules.editor_row(i, r)
      if r.enabled then enabled = enabled + 1 end
      if pause(i, ROWS_A_SLICE) then self:redraw(part) return t0 end
    end
    if version ~= self.rules_version then self:redraw(part) return t0 end
    self.panel_rows, self.editor_rows = panel, editor
    self.rules_enabled, self.rows_version = enabled, version
    self.ui:refresh_window(true)
    self.editor:refresh_editor()
  elseif part == "flow" then
    -- start, then a diamond (the rule's "when") and an action box a rule, muted when the rule is off, then the
    -- vanilla fallback. Node ids: a rule's diamond is r<i>?, its action box r<i>a (lib.editor clicks them).
    local nodes, edges = {}, {}
    nodes[1] = { id = "start", label = "Turn starts", shape = "start", w = 104, h = 26 }
    for i = 1, #rules do
      local r = rules[i]
      local who = (r.character == "any" or not r.character) and "Any"
        or (r.character:sub(1, 1):upper() .. r.character:sub(2))
      local muted = r.enabled == false
      nodes[#nodes + 1] = {
        id = "r" .. i .. "?", shape = "diamond", w = 190, h = 44, muted = muted,
        label = "When: " .. (r.when or "always"):gsub(" %+", " +\n") .. " (" .. who .. ")",
      }
      nodes[#nodes + 1] = {
        id = "r" .. i .. "a", shape = "box", w = 150, h = 30, muted = muted,
        label = (r.action or "fallback") .. " -> " .. (r.target or "default"),
      }
      edges[#edges + 1] = { from = i == 1 and "start" or ("r" .. (i - 1) .. "?"), to = "r" .. i .. "?", label = i > 1 and "no" or nil }
      edges[#edges + 1] = { from = "r" .. i .. "?", to = "r" .. i .. "a", label = "yes", tone = "good" }
      if pause(i, FLOW_A_SLICE) then self:redraw(part) return t0 end
    end
    if version ~= self.rules_version then self:redraw(part) return t0 end
    nodes[#nodes + 1] = { id = "end", label = "Fallback (vanilla)", shape = "end", w = 130, h = 26 }
    edges[#edges + 1] = { from = #rules > 0 and ("r" .. #rules .. "?") or "start", to = "end", label = #rules > 0 and "no" or nil }
    local graph = { width = 430, nodes = nodes, edges = edges, path = {} }
    graph.on_click = function(id) self.editor:chart_click(id) end
    self.flow_graph, self.flow_version = graph, version
    self.editor:refresh_flow()
  elseif part == "menu" then
    self.ui:build_menu()
  end
  return t0
end

-- True when <part> is built from the rules as they are now. Otherwise asks for it (app:redraw) and returns
-- false: what asked keeps what it shows until the part is built.
function app:ensure(part)
  local built = part == "rows" and self.rows_version or self.flow_version
  if built == self.rules_version then return true end
  self:redraw(part)
  return false
end

-- True while the active profile can be edited. One with lines this game could not read (a hand-edited file
-- with a typo) is used as far as it reads, told in a toast, and left alone: see save_profile.
function app:profile_editable()
  local problems = self.profile_problems
  return problems == nil or #problems == 0
end

function app:save_profile()
  -- Never write over a file that holds lines this game could not read: the text the player wrote would go
  -- with the first edit. Nothing is saved until the file is fixed by hand and the profile picked again.
  if not self:profile_editable() then
    local name = tostring(self.profile_name)
    ffxu.log("profile " .. name .. ": " .. #self.profile_problems
      .. " line(s) could not be read; nothing is saved over it until profiles/" .. name .. ".txt is fixed")
    self:load_profile(self.profile_name) -- back to what the file holds
    ffxu.ui.toast("Smarter Autobattle: profile not saved")
    return false, "profile has lines that could not be read"
  end
  local text = Rules.serialize_profile(self.profile_name, self.rules)
  local ok, why = ffxu.files.write(profile_path(self.profile_name), text)
  if not ok then
    ffxu.log("could not save profile " .. tostring(self.profile_name) .. ": " .. tostring(why or "unknown error"))
    ffxu.ui.toast("Smarter Autobattle: profile not saved")
  end
  return ok == true, why
end

function app:select_profile(name, opts)
  opts = opts or {}
  opts.tell = "profile"
  self:load_profile(name, opts)
end

function app:reload_active_profile()
  self:load_profile(self.profile_name, { tell = "reloaded" })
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

-- One place for "the rules changed": saved at once, and everything drawn from the rules is asked for
-- (app:redraw). An edit keeps the profile in use: one picked a moment before, still being read, is not adopted
-- (the windows showed, and the click was made on, the profile in use). Only when that profile no longer exists
-- (it was deleted or renamed) is the edit dropped: nothing is saved under a name that was just deleted.
function app:rules_changed()
  -- lane B544: first, before anything below can return: the rules in use changed in place (a rule's character or
  -- its place changed), so the rules are indexed again at the next turn
  Rules.reindex(self.rules)
  if self.loading then
    if self.load_kind == "replace" then return false end
    self.load_seq = self.load_seq + 1 -- the read in flight ends without adopting
    self.loading, self.load_kind = nil, nil
  end
  self.rules_version = self.rules_version + 1
  self:save_profile()
  self:redraw("rows", "flow", "menu")
  return true
end

function app:toggle_rule(idx)
  local r = self.rules[idx]
  if not r then return end
  r.enabled = not r.enabled
  self:rules_changed()
end

-- The rule editor's field buttons (lib.editor): one field of rule <idx> to <value>.
function app:set_rule_field(idx, field, value)
  local r = self.rules[idx]
  if not r then return end
  r[field] = value
  self:rules_changed()
end

function app:move_rule(idx, delta)
  local dst = idx + delta
  if dst < 1 or dst > #self.rules then return end
  self.rules[idx], self.rules[dst] = self.rules[dst], self.rules[idx]
  self:rules_changed()
end

function app:delete_rule(idx)
  if not self.rules[idx] then return end
  table.remove(self.rules, idx)
  self:rules_changed()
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
  if self:rules_changed() and self:profile_editable() then
    ffxu.ui.toast("Smarter Autobattle: added " .. preset.id)
  end
end

function app:set_all_rules(on)
  for i = 1, #self.rules do self.rules[i].enabled = on end
  if not self:rules_changed() or not self:profile_editable() then return end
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
    if self:rules_changed() and self:profile_editable() then
      ffxu.ui.toast("Smarter Autobattle: defaults restored")
    end
  end
end

function app:reset_position()
  self.store.drag_x = 0
  self.store.drag_y = 0
  self.store.has_drag = false
  -- Synchronous: an Esc-menu action, not per-turn work, and refresh_window draws nothing when the panel is closed.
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
-- The hold is on too while a task decides a turn that is not paused: until the decision is submitted the turn
-- is the mod's to take (B464 review: a turn is no longer decided in the event itself).
local function sync_hold()
  if (app.paused or app.deciding_seq ~= nil) and app:plays() then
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
  -- knows is shared, not copied: what a member was seen to have is a fact (learned from its own catalog),
  -- not a turn count a preview must not commit (lane B523). decide_inner writes memo.knows, so seed it here.
  if m.knows == nil then m.knows = {} end
  return { chest_index = m.chest_index, chest_wait = m.chest_wait, knows = m.knows }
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

-- Decides the open turn and submits it, or only shows what it would do (paused, and no Step pressed for this
-- turn: the turn stays held). app:release_later starts it in a task: the walk through the rules yields every
-- Rules.DECIDE_A_SLICE rules, so no one call of it grows with a profile, and none is near an event's budget.
--
-- Before (B464 review; the owner's report of 2026-12-18) this was the autobattle_turn handler itself, and what
-- Resume and Step ran in their click: the whole walk, the chart and the pick in one call. On the default profile
-- that was 7,200 steps, 4 ms with the chart open; on one of 119 rules 79,000 steps and 24 ms, and the host
-- stopped the mod for going over its budget ("on_click: over its 4 ms budget"), which took its windows with
-- it.
--
-- The walk always counts the chest wait on a copy of the memo (preview_memo): a decision is a turn only once it
-- is submitted, and until then a Pause holds it. The copy is counted on the real memo at the submit.
function app:release_turn(turn_seq, actor, sliced)
  local function done() self:end_deciding(turn_seq) end
  -- The turn went (the battle ended, F4 went off), or battles are shared since a moment ago: then it is not ours.
  local function gone() return self.held_turn_seq ~= turn_seq or ffxu.autobattle.suspended() end
  if gone() then return done() end
  local ab = ffxu.autobattle.state()
  if not ab or not ab.in_battle or not ab.auto_battle or not ab.turn_ready or ab.turn_seq ~= turn_seq then
    return done()
  end
  self.logger:observe_enemies(ab, ffxu.state.enemies)
  local function pause()
    ffxu.yield()
    return not gone()
  end
  local function held_back()
    return self.paused and self.step_seq ~= turn_seq
  end
  local bturn = self.battle_turn + 1
  local aturn = (self.actor_turns[actor] or 0) + 1
  self.chest_memo = self.chest_memo or {}
  -- Post-land fix (B523): the decide's gathering (enemy/command facts, the chest scan and the auto-revive
  -- routine) runs before its first slice yields, so on a 120-rule profile with a big battle it shared one
  -- resume with that slice and reached 20,501 steps -- past the host's free-work floor, where a loaded
  -- machine stops the mod for its 4 ms budget. The walk's own slices were already 3,496 steps; the gathered
  -- facts are the turn's setup, not the walk, so they get a resume of their own: yield here, before them.
  -- The gathering measured about 17,000 steps by itself, so decide also slices it at <pause> checkpoints
  -- between its scans (see decide_inner); no resume carries gathering and walk together.
  -- Nothing is re-read after the yield: <ab> and the arguments below are locals, and self.rules is whatever
  -- profile is in use when the walk resumes -- an edit in between bumps rules_version and is picked up by
  -- that walk whole, as an edit before meant.
  if sliced and not pause() then return done() end
  -- Lane B575: two more facts a profile may ask for (the Magic Urn rules): whether this is an urn battle, by
  -- API 46's own read, and which mods are on (API 55: asked only when a `mod_on:` or `mod_off:` term is met).
  local urn = ffxu.state.magic_urn
  local opts = {
    auto_revive = self.auto_revive,
    urn_battle = urn ~= nil and urn.known == true,
    mod_on = ffxu.mods and ffxu.mods.enabled or nil,
  }
  local decision = Rules.decide(self.rules, ab, ffxu.state.battlers, ffxu.state.enemies, aturn, bturn,
    preview_memo(), sliced and pause or nil, opts)
  if not decision then return done() end -- ended by a pause: the next resume of the task is not this turn's
  -- In a task the walk and the tail (the submit, the log line and the panel) are two resumes, always, so no
  -- resume carries both: a 119-rule profile's last slice with them on top of it was 18,000 steps, most of an
  -- event's free step count, and on a loaded machine the tail alone took a task over its 4 ms budget and
  -- stopped the mod (lane B523). The split first held only when the walk had been cut or had run long, so a
  -- walk that ended in its first slice — a rule among the first Rules.DECIDE_A_SLICE matched, as the default
  -- profile's auto-revive does on any turn with a member KO'd — still ran the tail on top of itself: one
  -- resume of about 21,000 steps on an 8-enemy, 41-command turn, past the host's free step count, where
  -- a loaded machine can stop the mod for its time (lane B523 review). pause() yields, and the task comes back
  -- to this line with the decision made: nothing of the walk runs again.
  if sliced and not pause() then return done() end
  -- Held: paused, and no Step pressed for this turn. Asked again after the walk, so a Pause pressed while a long
  -- profile was being walked holds the turn too.
  if held_back() then
    note_flow(decision)
    self.last_skipped = skipped_text(decision)
    self.next_preview = format_pick(actor, decision)
    done()
    self.ui:refresh_window(true)
    return
  end
  Rules.count_turn(self.chest_memo, Rules.collect_enemies(ab, ffxu.state.enemies), decision)

  self.battle_turn = bturn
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
    if decision.is_flee then
      -- A refused Flee must not turn into the vanilla pick: on a Magic Urn that is a hit (lane B575). Defend.
      ffxu.log("choose rejected (" .. tostring(why) .. "), defending")
      decision = { mode = "defend", rule_id = decision.rule_id, rule_index = decision.rule_index,
        label = "Defend (flee refused)" }
    else
      ffxu.log("choose rejected (" .. tostring(why) .. "), using fallback")
      decision = { mode = "fallback", rule_id = "fallback", label = "Fallback", fallback = true }
    end
    note_flow(decision)
    ok = ffxu.autobattle.choose(turn_seq, { mode = decision.mode })
  end

  if ok then
    if decision.mode ~= "swap" then
      self.actor_turns[actor] = aturn
    end
    self.held_turn_seq = nil
    self.held_actor = nil
    self.step_seq = nil
    self.last_action = format_pick(actor, decision)
    self.next_preview = self.paused and ("Paused — press Step" .. Ui.key_hint(self, "step")) or "Waiting for next turn"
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
  end
  -- not ok: both submits were refused; the turn stays where it is (held), for a Step or a Resume to try again
  done()
  if ok then
    -- The panel is its own resume when this is a task: the next frame's (lane B523 review). Drawn on top of the
    -- submit, that resume was 21,000 steps on an 8-enemy, 41-command turn (the window's whole spec is charged
    -- to the mod), past the host's free step count; after a cut walk the same tail alone was 7,450. The deciding
    -- state ends above, before the yield, so a Step or a Pause in the frame between sees the turn as taken.
    -- Without a task it is drawn here, in the turn's own call, as before.
    if sliced then ffxu.yield() end
    self:refresh_panel_now()
  end
end

-- Hands the open turn to a task that decides it (app:release_turn). What a turn's own event, Resume and Step
-- run: this, never the decision itself. The turn is held from here until it is submitted, so the game's own
-- auto-battle does not take it meanwhile. A second call for a turn already being decided is nothing.
function app:release_later()
  local seq = self.held_turn_seq
  if seq == nil or self.deciding_seq == seq then return end
  self.deciding_seq = seq
  sync_hold()
  local actor = self.held_actor
  if ffxu.task(function() self:release_turn(seq, actor, true) end) == true then return end
  self:release_turn(seq, actor, false) -- no task free (a mod has 8): decided here in one go, as before there were slices
end

function app:end_deciding(turn_seq)
  if self.deciding_seq == turn_seq then
    self.deciding_seq = nil
    sync_hold()
  end
end

-- The Auto-revive checkbox (lane B523): a plain boolean; the routine (lib/std.lua) runs before the
-- profile's rules while it is on. Turning it on while a turn is held re-decides that turn.
function app:set_auto_revive(v)
  self.auto_revive = v == true
  -- ffxu.settings is the host's read-only table: a write here threw and stopped the mod (lane B523). The
  -- checkbox's own state is this field; the declared auto_revive setting (Settings › Mods) persists the
  -- player's choice across restarts, and its on_change lands here too.
  self:refresh_panel_now()
  if self.auto_revive and self.held_turn_seq ~= nil and not self.paused then self:release_later() end
end

-- Ask for the battle panel to be redrawn in a task, never in the click that changed it (lane B523): the
-- refresh builds all the panel's items and calls ffxu.ui.window, a whole window rebuild under the click's
-- event budget; on a loaded machine it alone took the call over 4 ms, the host stopped the mod and its
-- windows went with it. One task, coalesced: further asks while it runs are already covered by its draw.
-- Handlers that ARE the turn (the held preview in release_turn, the look change) draw on the spot instead:
-- their caller is a task or an event whose budget is not the click's, and the panel must show the new state
-- before the next frame reads it.
function app:refresh_panel_later()
  if self.panel_pending then return end
  self.panel_pending = true
  local function draw()
    self.panel_pending = false
    self.ui:refresh_window(true)
  end
  if ffxu.task(draw) == true then return end
  self.panel_pending = false
  draw()
end

-- The panel draw with the click's own change applied first (lane B523): toggle_pause, step_once and the
-- Auto-revive checkbox toggle the field, then draw it here, synchronously, in the same call that changed it.
-- The refresh itself is one window rebuild (a few hundred steps on the default panel), far inside the
-- click's event budget; deferring it to a task left the panel reading the old state until the next resume
-- (B464's tests and the Esc menu read the new label at once). The heavy work stays out of the click: the
-- decide runs in its task, and the rows/chart rebuilds run in the redraw task.
function app:refresh_panel_now()
  self.panel_pending = false
  self.ui:refresh_window(true)
end

function app:toggle_pause()
  self.paused = not self.paused
  sync_hold()
  self:redraw("menu")
  if not self.paused then self:release_later() end
  self:refresh_panel_now()
end

-- One turn while paused: the turn that is open now is decided and taken (by a task, app:release_later); the
-- mod stays paused, and the next turn is held again.
function app:step_once()
  self.paused = true
  self.step_seq = self.held_turn_seq
  sync_hold()
  self:redraw("menu")
  self:release_later()
  self:refresh_panel_now()
end

local function sync_takeover()
  local want = app.override_enabled
  -- not while battles are shared: it is asked for when they are not any more (app:come_back)
  if want and ffxu.autobattle.suspended() then return end
  local ok, why = ffxu.autobattle.take_over(want)
  if not ok then
    ffxu.log("take_over(" .. tostring(want) .. ") refused: " .. tostring(why))
  end
  sync_hold()
end

-- Battles are shared with other players' games from now on (Co-op, Fiend Master, visible fiends): FFXU has taken the
-- auto-battle back, since the other games would not have this mod's choices. All that waits for a turn is dropped, and
-- the windows go. F4 is the game's own auto-battle meanwhile.
function app:step_aside()
  self.mp_suspended = true
  self.held_turn_seq, self.held_actor = nil, nil
  self.deciding_seq, self.step_seq = nil, nil
  self.next_preview = nil
  self.ui:close_window()
  self.autorun:stop("Stopped: multiplayer")
  self.autorun:close()
  self:redraw("menu")
  ffxu.log("paused: battles are shared with other players")
end

-- They are shared no more. FFXU gave the takeover back if this mod had it; it is asked for all the same, for a mod that
-- was loaded or switched on meanwhile.
function app:come_back()
  if self.mp_suspended then ffxu.log("on again: battles are not shared any more") end
  self.mp_suspended = false
  if self.override_enabled then sync_takeover() end
  self:redraw("menu")
  self.ui:refresh_window(true)
  self.autorun:refresh(true)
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
      app:redraw("menu") -- its head says "paused during multiplayer" only while this is on
      app:refresh_panel_later()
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
      app:redraw("menu") -- the Esc menu's row reads Pause or Resume
      if not app.paused then app:release_later() end -- a turn held until now is the mod's to take
    end,
  },
  {
    key = "auto_revive",
    label = "Auto-revive KO'd allies",
    kind = "bool",
    default = true,
    description = "Revive a KO'd ally before the profile's rules: Phoenix Down first, then Life only at 1 MP.",
    on_change = function(_, v) app:set_auto_revive(v == true) end,
  },
})

-- The mod's keys (Settings › Controls, under its name). P and O are the mod's own choices, but a key belongs
-- to whoever holds it: FFXU's free camera took P (lane B497, "Pause game") and the mix tracker has O, and a
-- bind that is refused leaves the key with its holder. The mod went on showing "Pause [P]" for a key it did not
-- have (the owner's report of 2026-12-18: "[P] didn't work"). Each bind takes its first choice that is free,
-- and the panel and its hints name the key that was bound (Ui.key_hint). FFXU's log says which choice was
-- refused and why. T and G are the Sphere Grid's (Grid Stats and Auto-fill, lane B569): this mod's pause key
-- had T, and "[T] key doesn't work for grid stats" (the owner, 2026-12-18). So the choices go on past them.
-- A key the player saved for the action in settings.toml ([keys]) stands in for every choice asked for: when FFXU
-- now refuses it (T since lane B569), the action ends without a key, nothing is taken, and the log says who holds
-- it and where to pick another (B569 review).
local function bind_key(name, label, choices)
  local bound, own
  local why = {}
  for i = 1, #choices do
    local asked = choices[i]
    local ok, info = ffxu.keys.bind(name, asked, label)
    if ok == true then
      -- the host answers with the key it bound: the player's own, if settings.toml names one, else the choice asked for
      bound = info or asked
      if i == 1 and bound ~= asked then own = true end
      break
    end
    local refused = tostring(info or "taken")
    why[#why + 1] = refused
    -- a refusal that names another key than the one asked for is the player's own key's: the choices left would
    -- be refused the same way
    if refused:sub(1, #asked + 1) ~= asked .. " " then
      own = true
      break
    end
  end
  app.keys[name] = bound
  if not bound then
    ffxu.log("no key for '" .. name .. "': " .. table.concat(why, "; ")
      .. (own and " (the player's own key under [keys] in settings.toml: pick a free one there)" or "")
      .. "; the battle panel's buttons do it")
  elseif own then
    ffxu.log("key for '" .. name .. "': " .. bound .. ", the player's own (settings.toml)")
  elseif #why > 0 then
    ffxu.log((#why == 1 and "key " or "keys ") .. table.concat(choices, ", ", 1, #why) .. " for '" .. name .. "'"
      .. (#why == 1 and " is taken (" or " are taken (") .. table.concat(why, "; ") .. "); bound " .. bound .. " instead")
  end
end

bind_key("pause", "Smarter Autobattle: Pause / Resume", { "P", "Y", "L", "Numpad0" })
bind_key("step", "Smarter Autobattle: Step 1 turn", { "O", "L", "Y", "Numpad0" })

-- Events (zero update/frame polling -> 0 B/frame when idle!).
ffxu.on("autobattle_suspended", function(suspended)
  if suspended then app:step_aside() else app:come_back() end
end)

ffxu.on("autobattle_changed", function(on)
  if not on then
    app.held_turn_seq = nil
    app.held_actor = nil
    app.deciding_seq = nil -- a decision in flight is not this mod's turn any more
    app.ui:close_window()
  else
    if ffxu.state.battle and not app.battle_logging and not app.mp_suspended
      and (app.override_enabled or app.log_vanilla) then
      app.battle_logging = true
      app.logger:start_battle(app.profile_name, not app.override_enabled)
    end
    -- Synchronous: once per F4 toggle, not per turn, and the panel must exist the moment auto-battle is on.
    app.ui:refresh_window(true)
  end
end)

ffxu.on("autobattle_turn", function(turn_seq, actor)
  if not app:plays() then return end
  if not app.battle_logging then
    app.battle_logging = true
    app.logger:start_battle(app.profile_name, false)
  end
  -- The turn is decided by a task (app:release_turn), never in this event: a long profile's walk through the
  -- rules was over an event's budget, and the host stopped the mod (B464 review). Paused, the task only shows
  -- what it would do. A Step is for the turn that is open when it is pressed.
  if not ffxu.autobattle.state() then return end
  app.step_seq = nil
  app.held_turn_seq, app.held_actor = turn_seq, actor
  app:release_later()
end)

ffxu.on("battle_start", function()
  app.flow_live = nil
  app.battle_turn = 0
  app.actor_turns = {}
  app.held_turn_seq = nil
  app.held_actor = nil
  app.step_seq = nil
  app.deciding_seq = nil
  app.last_action = nil
  app.next_preview = nil
  app.last_skipped = nil
  app.chest_memo = {}
  if app.editor then app.editor:refresh_flow() end -- the last battle's route is not this one's
  app.paused = ffxu.settings.start_paused == true
  -- A sharing that ended with the game itself (back to the title) gave the takeover to nobody: there was no game to take
  -- it from. The first battle of the next game asks again.
  if app:plays() and ffxu.autobattle.owner() == nil then sync_takeover() else sync_hold() end
  app.battle_logging = false
  -- (no log of a shared battle: most of its turns are other players')
  if ffxu.state.auto_battle and not app.mp_suspended and (app.override_enabled or app.log_vanilla) then
    app.battle_logging = true
    app.logger:start_battle(app.profile_name, not app.override_enabled)
  end
  -- Synchronous: once per battle start, so the panel is already there when the first turn is read.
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
    app:redraw("menu")
  end
  app.held_turn_seq = nil
  app.held_actor = nil
  app.deciding_seq = nil
  app.ui:close_window()
end)

ffxu.on("key", function(name)
  if not ffxu.state.battle or not ffxu.state.auto_battle or not app:plays() then return end
  if name == "pause" then app:toggle_pause()
  elseif name == "step" then app:step_once() end
end)

ffxu.on("look_changed", function()
  if app.ui.window_open then app.ui:refresh_window(true) end
end)

-- Boot: seed profile files, load active profile, claim takeover when enabled (not while battles are shared).
seed_bundled_profiles()
app:load_profile(app.profile_name, { sync = true })
sync_takeover()
app.autorun:wire() -- lane B524: field window + run stops (its own handlers)
