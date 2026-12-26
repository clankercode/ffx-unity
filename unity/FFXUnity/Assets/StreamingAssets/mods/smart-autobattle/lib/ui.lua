-- Smarter Autobattle (lane B432, API 31): draggable in-battle window, Esc › Mods editor & battle stats UI.
local M = {}

local RULE_PRESETS = {
    { id = "auto_revive", character = "any", when = "ally_ko", action = "auto_revive", target = "ko", label = "Auto-revive (Phoenix Down first)" },
  { id = "chest_steal",   character = "any",   when = "chest_stealable",                     action = "steal_chest", target = "chest",          label = "Chest: Steal" },
  { id = "chest_swap",    character = "any",   when = "chest_needs_thief",                   action = "swap:thief",  target = "default",        label = "Chest: Swap thief" },
  { id = "chest_protect", character = "any",   when = "chest_last_fiend",                    action = "defend",      target = "default",        label = "Chest: Protect last" },
  { id = "rikku_mug",     character = "rikku", when = "cmd_available:Mug + enemy_stealable", action = "cmd:Mug",     target = "stealable",      label = "Rikku: Mug" },
  { id = "wakka_flyer",   character = "wakka", when = "enemy_flying",                        action = "cmd:Attack",  target = "flyer",          label = "Wakka: Flyer" },
  { id = "auron_armored", character = "auron", when = "enemy_armored",                       action = "cmd:Attack",  target = "armored",        label = "Auron: Armored" },
  { id = "t1_steal",      character = "rikku", when = "turn == 1 + enemy_stealable",         action = "cmd:Steal",   target = "stealable",      label = "T1 Steal" },
  { id = "heal_potion",   character = "any",   when = "ally_hp_below:35 + cmd_available:Potion", action = "cmd:Potion", target = "ally_lowest_hp", label = "Heal: Potion <35%" },
  { id = "heal_cure",     character = "yuna",  when = "ally_hp_below:45 + cmd_available:Cure",   action = "cmd:Cure",   target = "ally_lowest_hp", label = "Yuna: Cure <45%" },
}

function M.new(app)
  return setmetatable({
    app = app,
    window_open = false,
    last_sig = "",
    menu_ids = {},
  }, { __index = M })
end

function M.close_window(self)
  if self.window_open then
    ffxu.ui.close("panel")
    self.window_open = false
    self.last_sig = ""
  end
end

-- Update the draggable in-battle window (only while the mod plays the auto-battle and F4 is on, in battle).
-- "Why was a rule skipped" (at most a few words) beside the next pick, when there is one.
local function skipped_suffix(app)
  local s = app.last_skipped_short
  if not s or s == "" then return "" end
  return "   [skipped: " .. s .. "]"
end

-- " [T]" for the key bound to <name> (Settings › Controls lists the mod's keys), or nothing when none is: a
-- key that was refused is not the mod's to name.
function M.key_hint(app, name)
  local key = app.keys and app.keys[name]
  return key and (" [" .. key .. "]") or ""
end

-- The same for a sentence's end: " (key: T).", or a full stop alone.
local function key_note(app, name)
  local key = app.keys and app.keys[name]
  return key and (" (key: " .. key .. ").") or "."
end

function M.refresh_window(self, force)
  local app = self.app
  local show = ffxu.state.battle and ffxu.state.auto_battle and app:plays()
  if not show then
    M.close_window(self)
    return
  end

  -- the rule rows are the app's (Rules.panel_row), built by app:redraw from the rules as they are now
  if not app:ensure("rows") then return end
  local rule_rows = app.panel_rows
  local enabled_count = app.rules_enabled

  local state_text = app.paused and "Paused (Step ready)" or (enabled_count == 0 and "Running (Vanilla fallback)" or "Running")
  local state_color = app.paused and "gold" or "good"
  local last_text = app.last_action or "—"
  local next_text = app.next_preview or (app.paused and "Waiting for turn..." or "Auto")
  local title = "Smarter Autobattle · " .. (app.profile_name or "default")

  local sig = table.concat({
    title, state_text, last_text, next_text,
    tostring(app.paused), tostring(app.auto_revive), tostring(app.store.folded or false),
    tostring(app.store.drag_x or 0), tostring(app.store.drag_y or 0),
    table.concat(rule_rows, "|"),
  }, "\n")
  if not force and self.window_open and sig == self.last_sig then return end
  self.last_sig = sig

  local items = {
    { "row", "State", state_text, id = "state", color = state_color, bold = true },
    { "row", "Last", last_text, id = "last" },
    { "row", "Next", next_text .. skipped_suffix(app), id = "next", color = "accent" },
    { "button", (app.paused and "Resume" or "Pause") .. M.key_hint(app, "pause"), id = "pause",
      color = app.paused and "good" or "gold", on_click = function() app:toggle_pause() end },
    { "button", "Step 1 Turn" .. M.key_hint(app, "step"), id = "step", color = "accent",
      on_click = function() app:step_once() end },
    { "button", (app.auto_revive and "Auto-revive: on" or "Auto-revive: off"), id = "auto_revive",
      color = app.auto_revive and "good" or "muted",
      on_click = function() app:set_auto_revive(not app.auto_revive) end },
    { "button", "Profile: " .. (app.profile_name or "default") .. " ▸",
      on_click = function() app:cycle_profile() end },
    { "button", "Editor: Profiles, Rules & Flow", id = "editor", color = "good",
      on_click = function() if app.editor then app.editor:open_manager() end end },
    { "text", "Quick rules (click or 1-9 to toggle):", size = 13, color = "muted" },
  }

  if #rule_rows > 0 then
    items[#items + 1] = {
      "list", rule_rows,
      selected = 0,
      on_select = function(idx) app:toggle_rule(idx) end,
    }
  else
    items[#items + 1] = { "text", "(No rules — vanilla auto-battle)", size = 13, color = "muted" }
  end

  local spec = {
    title = title,
    anchor = "top_right",
    area = "safe",
    x = 0,
    y = 44,
    width = 310,
    show = "battle",
    avoid_hud = true,
    collapsible = true,
    collapsed = app.store.folded == true,
    draggable = true,
    on_fold = function(folded)
      app.store.folded = folded
    end,
    on_move = function(dx, dy)
      app.store.drag_x = dx
      app.store.drag_y = dy
      app.store.has_drag = true
    end,
    on_key = function(key)
      local bound = app.keys or {}
      if key == "Space" or (bound.pause and key == bound.pause) then
        app:toggle_pause()
      elseif key == "Enter" or (bound.step and key == bound.step) then
        app:step_once()
      else
        local d = key:match("^Digit([1-9])$") or key:match("^([1-9])$")
        if d then app:toggle_rule(tonumber(d)) end
      end
    end,
    items = items,
  }
  if app.store.has_drag then
    spec.drag_x = app.store.drag_x or 0
    spec.drag_y = app.store.drag_y or 0
  end

  ffxu.ui.window("panel", spec)
  self.window_open = true
end

-- Esc › Mods › Smarter Autobattle is rebuilt by the app's redraw task (app:redraw "menu"), a frame or so
-- after the change that asked for it, not in the click.
function M.refresh_menu(self)
  self.app:redraw("menu")
end

-- Builds Esc › Mods › Smarter Autobattle (controls, profiles, rule editor, battle stats, suggestions).
function M.build_menu(self)
  local app = self.app
  for i = 1, #self.menu_ids do
    ffxu.menu.remove(self.menu_ids[i])
  end
  self.menu_ids = {}
  local function track(id) self.menu_ids[#self.menu_ids + 1] = id end

  -- 1. Controls (their head says why nothing happens while battles are shared with other players; with "Replace F4
  -- auto-battle" off nothing of this mod is paused, and nothing goes on afterwards)
  local paused = app.mp_suspended and app.override_enabled
  ffxu.menu.section("sab-controls", paused and "Controls - paused during multiplayer" or "Controls", { collapsed = false,
    description = paused
      and "Battles are shared with other players now, so F4 is the game's own auto-battle. This mod goes on by itself afterwards."
      or "Pause/step, window position, and quick resets (works with keys, mouse, and gamepad)." })
  track("sab-controls")
  ffxu.menu.row("sab-ctrl-run", "Execution", {
    { id = "pause", label = app.paused and "Resume" or "Pause", fn = function() app:toggle_pause() end, description = "Hold or resume the next auto-battle pick" .. key_note(app, "pause") },
    { id = "step", label = "Step 1 Turn", fn = function() app:step_once() end, description = "Run a single turn while paused" .. key_note(app, "step") },
    { id = "auto_revive", label = app.auto_revive and "Auto-revive: on" or "Auto-revive: off",
      fn = function() app:set_auto_revive(not app.auto_revive) end,
      description = "Revive a KO'd ally first (Phoenix Down, then 1-MP Life); default on" },
    { id = "reset-pos", label = "Reset Window Pos", fn = function() app:reset_position() end, description = "Return the draggable window to top-right." },
  }, { section = "sab-controls" })
  track("sab-ctrl-run")
  ffxu.menu.row("sab-ctrl-rules", "All Rules", {
    { id = "all-off", label = "All Off (Vanilla)", fn = function() app:set_all_rules(false) end, description = "Disable every rule to replicate plain game auto-battle." },
    { id = "all-on", label = "All On", fn = function() app:set_all_rules(true) end, description = "Enable every rule in the active profile." },
    { id = "restore", label = "Restore Defaults", fn = function() app:restore_defaults() end, description = "Reset active profile to the default rule set." },
  }, { section = "sab-controls" })
  track("sab-ctrl-rules")

  -- 2. Profiles
  ffxu.menu.section("sab-profiles", "Profiles (" .. (app.profile_name or "default") .. ")", { collapsed = false, description = "Stored as editable .txt files in mod-data/smart-autobattle/profiles/." })
  track("sab-profiles")
  local prof_btns = {}
  local plist = app:list_profiles()
  for i = 1, math.min(#plist, 6) do
    local p = plist[i]
    prof_btns[#prof_btns + 1] = {
      id = "p-" .. p,
      label = (p == app.profile_name and "* " or "") .. p,
      fn = function() app:select_profile(p) end,
      description = "Activate profile '" .. p .. "'",
    }
  end
  prof_btns[#prof_btns + 1] = {
    id = "reload-files",
    label = "Reload Files",
    fn = function() app:reload_active_profile() end,
    description = "Re-read the active profile .txt file from disk.",
  }
  ffxu.menu.row("sab-prof-pick", "Active Profile", prof_btns, { section = "sab-profiles" })
  track("sab-prof-pick")
  ffxu.menu.row("sab-prof-editor", "Editor", {
    { id = "manager", label = "Profile Manager", fn = function() if app.editor then app.editor:open_manager() end end, description = "Create, copy, rename, delete, export and import profiles (Import lists the .txt files in the mod's export folder)." },
    { id = "rules", label = "Rule Editor", fn = function() if app.editor then app.editor:open_editor(app.profile_name) end end, description = "Change a rule's character, condition, action, target and order." },
    { id = "chart", label = "Rule Flow Chart", fn = function() if app.editor then app.editor:open_flow(app.profile_name) end end, description = "The rules as a flowchart; a turn's route lights up." },
  }, { section = "sab-profiles" })
  track("sab-prof-editor")

  -- 3. Active Rules (editable in-game with keyboard/gamepad/mouse)
  ffxu.menu.section("sab-rules", "Rules (" .. #app.rules .. ")", { collapsed = false, description = "First matching rule wins; unmatched turns fall back to plain game auto-battle." })
  track("sab-rules")
  local max_rules_shown = math.min(#app.rules, 12)
  for i = 1, max_rules_shown do
    local r = app.rules[i]
    local idx = i
    local row_id = "sab-rule-" .. i
    ffxu.menu.row(row_id, i .. ". " .. r.id .. " (" .. r.character .. ")", {
      { id = "tog", label = r.enabled and "ON" or "OFF", fn = function() app:toggle_rule(idx) end, description = r.when .. " -> " .. r.action .. " [" .. r.target .. "]" },
      { id = "up", label = "Up", fn = function() app:move_rule(idx, -1) end, description = "Move rule higher priority." },
      { id = "dn", label = "Down", fn = function() app:move_rule(idx, 1) end, description = "Move rule lower priority." },
      { id = "del", label = "Del", fn = function() app:delete_rule(idx) end, description = "Delete this rule from the profile." },
    }, { section = "sab-rules", description = r.when .. " -> " .. r.action .. " (" .. r.target .. ")" })
    track(row_id)
  end

  local add_btns1, add_btns2 = {}, {}
  for i = 1, #RULE_PRESETS do
    local p = RULE_PRESETS[i]
    local btn = {
      id = "add-" .. p.id,
      label = "+ " .. p.label,
      fn = function() app:add_rule_preset(p) end,
      description = p.character .. ": " .. p.when .. " -> " .. p.action .. " [" .. p.target .. "]",
    }
    if i <= 5 then add_btns1[#add_btns1 + 1] = btn else add_btns2[#add_btns2 + 1] = btn end
  end
  ffxu.menu.row("sab-add-1", "Add Rule", add_btns1, { section = "sab-rules" })
  track("sab-add-1")
  if #add_btns2 > 0 then
    ffxu.menu.row("sab-add-2", "Add More", add_btns2, { section = "sab-rules" })
    track("sab-add-2")
  end

  -- 4. Battle Stats (last 20 battles)
  local st = app.logger:stats()
  ffxu.menu.section("sab-stats", string.format("Battle Stats (Last %d)", st.battles), { collapsed = true, description = "Summary of the last 20 logged battles (JSONL under mod-data/smart-autobattle/logs/)." })
  track("sab-stats")
  ffxu.menu.action("sab-stats-sum",
    string.format("%d battles (%dW/%dF/%dL) · %d turns · %d steals", st.battles, st.won, st.fled, st.lost, st.turns, st.steals),
    function()
      ffxu.log(string.format("Log: %s (%d dmg, %d kills)", app.logger.session_file, st.damage, st.kills))
      ffxu.ui.toast("Smarter Autobattle: stats logged")
    end,
    { section = "sab-stats", description = string.format("Total damage: %d | Kills: %d | Steal fails: %d | Misses: %d | File: %s", st.damage, st.kills, st.steal_fails, st.misses, app.logger.session_file) })
  track("sab-stats-sum")

  local hist = app.store.history or {}
  local shown = 0
  for i = #hist, math.max(1, #hist - 4), -1 do
    local b = hist[i]
    shown = shown + 1
    local rid = "sab-hist-" .. shown
    ffxu.menu.action(rid,
      string.format("#%d %s · %dt · %ddmg · %dk · %ds [%s]", b.battle or i, b.result or "?", b.turns or 0, b.damage or 0, b.kills or 0, b.steals or 0, b.vanilla and "vanilla" or (b.profile or "default")),
      function() ffxu.log(string.format("Battle #%d: %.1fs (%s)", b.battle or i, b.duration_s or 0, b.result or "?")) end,
      { section = "sab-stats", description = string.format("Duration %.1fs, misses %d, steal fails %d", b.duration_s or 0, b.misses or 0, b.steal_fails or 0) })
    track(rid)
  end

  -- 5. Suggestions (from log, never applied unasked)
  local suggs = app.logger:suggestions()
  ffxu.menu.section("sab-sugg", string.format("Suggestions (%d)", #suggs), { collapsed = true, description = "Observations from your battle log — never applied automatically." })
  track("sab-sugg")
  for i = 1, math.min(#suggs, 4) do
    local sg = suggs[i]
    local rid = "sab-sugg-" .. i
    if sg.preset then
      ffxu.menu.row(rid, sg.text, {
        { id = "apply", label = "Add Rule", fn = function() app:add_rule_preset(sg.preset) end, description = "Explicitly add this suggested rule to your active profile." },
      }, { section = "sab-sugg" })
    else
      ffxu.menu.action(rid, sg.text, function() ffxu.log("Suggestion: " .. sg.text) end, { section = "sab-sugg" })
    end
    track(rid)
  end
end

return M
