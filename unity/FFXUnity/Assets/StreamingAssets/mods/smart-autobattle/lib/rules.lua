-- Smarter Autobattle (lane B432, API 31): data-driven rules engine, scripts/macros,
-- treasure-chest protection, and human-editable text profile parser/serializer.
local M = {}

M.CHARACTER_IDS = {
  tidus = 0, yuna = 1, auron = 2, kimahri = 3, wakka = 4, lulu = 5, rikku = 6,
  valefor = 8, ifrit = 9, ixion = 10, shiva = 11, bahamut = 12, anima = 13, yojimbo = 14,
  cindy = 15, sandy = 16, mindy = 17,
}

M.CHARACTER_NAMES = {
  [0] = "Tidus", [1] = "Yuna", [2] = "Auron", [3] = "Kimahri",
  [4] = "Wakka", [5] = "Lulu", [6] = "Rikku",
  [8] = "Valefor", [9] = "Ifrit", [10] = "Ixion", [11] = "Shiva",
  [12] = "Bahamut", [13] = "Anima", [14] = "Yojimbo",
  [15] = "Cindy", [16] = "Sandy", [17] = "Mindy",
}

M.ELEMENT_BITS = {
  fire = 1,
  ice = 2,
  lightning = 4,
  water = 8,
  holy = 16,
}

local function trim(s)
  if type(s) ~= "string" then return "" end
  return (s:gsub("^%s+", ""):gsub("%s+$", ""))
end

local function lower(s)
  return type(s) == "string" and s:lower() or ""
end

function M.actor_name(idx, battlers)
  if battlers then
    for i = 1, #battlers do
      if battlers[i].index == idx and battlers[i].name and #battlers[i].name > 0 then
        return battlers[i].name
      end
    end
  end
  return M.CHARACTER_NAMES[idx] or ("Actor " .. tostring(idx))
end

-- Parse a plain-text profile file into an ordered list of rule tables.
local KNOWN_ACTIONS = { fallback = true, defend = true, ["swap:thief"] = true, steal_chest = true, steal_prefer_mug = true }

-- Parses a profile. Returns the rules and, second, the lines that were dropped and why
-- ("line 12 unknown action \"xyz\""): a typo must be told, never silently ignored.
-- <pause> (optional, and only from inside a task) is called every LINES_A_SLICE lines: it yields, and by
-- returning false ends the parse with the rules read so far (B464 review: a long profile is read a slice a
-- frame, see app.load_profile in main.lua).
M.LINES_A_SLICE = 8

function M.parse_profile(text, pause)
  local rules, problems = {}, {}
  if type(text) ~= "string" then return rules, problems end
  local lineno = 0
  for raw in (text .. "\n"):gmatch("([^\r\n]*)\r?\n") do
    lineno = lineno + 1
    if pause and lineno % M.LINES_A_SLICE == 0 and not pause() then return rules, problems end
    local line = trim(raw)
    if #line > 0 and line:sub(1, 1) ~= "#" then
      local state, rest = line:match("^(on)%s+(.+)$")
      if not state then
        state, rest = line:match("^(off)%s+(.+)$")
      end
      local bad = nil
      local parts = {}
      if not state then
        bad = 'must start with "on " or "off "'
      else
        for part in (rest .. "|"):gmatch("([^|]*)|") do
          parts[#parts + 1] = trim(part)
        end
        if #parts < 4 then bad = "needs at least: id | character | when | action" end
      end
      local id = parts[1] or ""
      local character = lower(parts[2] or "")
      local when_expr = parts[3]
      local action = parts[4]
      local target = parts[5] and #parts[5] > 0 and parts[5] or "default"
      if not bad and (#id == 0 or #action == 0) then bad = "id and action must not be empty" end
      if not bad and character ~= "" and character ~= "any" and character ~= "*"
          and not tonumber(character) and not M.CHARACTER_IDS[character] then
        bad = 'unknown character "' .. character .. '"'
      end
      if not bad then
        local act_l = lower(trim(action))
        if not KNOWN_ACTIONS[act_l] and act_l:sub(1, 4) ~= "cmd:" then bad = 'unknown action "' .. action .. '"' end
      end
      if bad then
        problems[#problems + 1] = "line " .. lineno .. " " .. bad
      else
        rules[#rules + 1] = {
          enabled = (state == "on"),
          id = id,
          character = character,
          when = when_expr,
          action = action,
          target = target,
        }
      end
    end
  end
  return rules, problems
end

-- One rule's line, as string.format gives it: B464 found it the same text, line for line, as joins with a pad a
-- column, and quicker joined (5 us a row against 35). But the joins were most of the work a click may do before
-- the host holds it to its time (ModBudget.FreeSteps), and a click that changes one rule saves the whole profile
-- in the click: on 119 rules that was the edge, and a loaded machine took the click over its 4 ms, which stopped
-- the mod and took its windows with it (lane B544). One string.format a row is about a third of the joins' steps.
-- The widths pad a column as the pads did: spaces behind a shorter value, a longer one left as it is.
local LINE = "%s%-15s | %-5s | %-35s | %-11s | %s"

-- The text of a profile. `stringy` sends each value through tostring first.
local function profile_text(name, rules, stringy)
  local out = {
    "# Smarter Autobattle profile: " .. tostring(name or "custom"),
    "# Format: [on|off] <id> | <character> | <when> | <action> | <target>",
  }
  for i = 1, #rules do
    local r = rules[i]
    local id, who, when, act, target = r.id or ("rule_" .. i), r.character or "any", r.when or "always",
      r.action or "fallback", r.target or "default"
    if stringy then
      id, who, when, act, target = tostring(id), tostring(who), tostring(when), tostring(act), tostring(target)
    end
    out[#out + 1] = string.format(LINE, r.enabled and "on " or "off ", id, who, when, act, target)
  end
  return table.concat(out, "\n") .. "\n"
end

function M.serialize_profile(name, rules)
  -- A rule of the app has strings (parse_profile and the editor make them) or nothing, and string.format takes a
  -- number as its text too: that is the quick way. A rule made in Lua may carry something else (a boolean), which
  -- string.format refuses: then every value goes through tostring, as the pads had it. The second run raises again
  -- whatever was wrong with `rules` itself, as the one run did before.
  local ok, text = pcall(profile_text, name, rules, false)
  if ok then return text end
  return profile_text(name, rules, true)
end

-- One rule as one row of the battle panel's list, and of the rule editor's. Both lists are built by
-- app:redraw (main.lua), a slice a frame, not in the click that changed the rules.
function M.panel_row(r)
  local who = (r.character == "any" or not r.character or r.character == "") and "Any"
    or (r.character:sub(1, 1):upper() .. r.character:sub(2))
  return (r.enabled and "[ON] " or "[OFF] ") .. who .. ": " .. r.action .. " (" .. r.id .. ")"
end

function M.editor_row(i, r)
  return i .. " " .. (r.enabled and "[on]" or "[off]") .. " " .. (r.character or "any") .. ": " .. (r.when or "always")
    .. "\n-> " .. (r.action or "fallback") .. " [" .. (r.target or "default") .. "]"
end

function M.matches_character(rule_char, actor_idx)
  if not rule_char or rule_char == "" or rule_char == "any" or rule_char == "*" then
    return true
  end
  local num = tonumber(rule_char)
  if num then return num == actor_idx end
  return M.CHARACTER_IDS[lower(rule_char)] == actor_idx
end

-- Find a usable command in the actor's live menu catalog by name or numeric id.
function M.find_command(commands, want)
  if not commands or not want then return nil end
  local num = tonumber(want)
  local want_l = lower(tostring(want))
  for i = 1, #commands do
    local c = commands[i]
    if c.usable then
      if num and c.id == num then return c end
      if lower(c.name) == want_l then return c end
    end
  end
  return nil
end

-- Find a usable steal command on the actor. Prefer non-damaging Steal for chests unless prefer_mug is true.
function M.find_steal_command(commands, prefer_mug)
  if not commands then return nil end
  local steal_only, mug_cmd = nil, nil
  for i = 1, #commands do
    local c = commands[i]
    if c.usable and (c.is_steal or lower(c.name) == "steal" or lower(c.name) == "mug") then
      if c.is_damaging or lower(c.name) == "mug" then
        mug_cmd = mug_cmd or c
      else
        steal_only = steal_only or c
      end
    end
  end
  if prefer_mug then return mug_cmd or steal_only end
  return steal_only or mug_cmd
end

-- Build enriched living enemy list combining ffxu.state.enemies and ffxu.autobattle.state().enemies.
function M.collect_enemies(ab_state, state_enemies)
  local by_idx = {}
  if state_enemies then
    for i = 1, #state_enemies do
      local se = state_enemies[i]
      by_idx[se.index] = se
    end
  end
  local out = {}
  local src = (ab_state and ab_state.enemies) or {}
  for i = 1, #src do
    local ae = src[i]
    local se = by_idx[ae.index]
    local dead = se and se.dead or false
    local hp = se and se.hp or nil
    local max_hp = se and se.max_hp or nil
    local raw_hp = se and se.raw_hp or nil
    local raw_max_hp = se and se.raw_max_hp or nil
    if not dead and (raw_hp == nil or raw_hp > 0) then
      local chest = ae.chest or (ae.monster_id == 0x10d3)
      local chest_stealable = chest and (ae.steal_count == 0)
      local stealable = chest_stealable or (ae.stealable and ae.steal_count == 0)
      out[#out + 1] = {
        index = ae.index,
        name = (se and se.name) or ("Enemy " .. tostring(ae.index)),
        monster_id = ae.monster_id,
        flying = ae.flying or false,
        armored = ae.armored or false,
        chest = chest,
        chest_stealable = chest_stealable,
        stealable = stealable,
        steal_count = ae.steal_count or 0,
        steal_chance = ae.steal_chance or 0,
        evasion = ae.evasion or 0,
        weak = ae.weak or 0,
        absorb = ae.absorb or 0,
        immune = ae.immune or 0,
        half = ae.half or 0,
        hp = hp,
        max_hp = max_hp,
        raw_hp = raw_hp,
        raw_max_hp = raw_max_hp,
        revealed = se and se.revealed or false,
      }
    end
  end
  return out
end

function M.collect_allies(state_battlers)
  local out = {}
  if not state_battlers then return out end
  for i = 1, #state_battlers do
    local b = state_battlers[i]
    if not b.enemy and not b.dead then
      out[#out + 1] = b
    end
  end
  return out
end

-- Conservative upper-bound damage estimate used to avoid killing the last non-chest fiend
-- while a Treasure Chest can still be stolen from (Owner note 2, rule 3).
function M.estimate_max_damage(actor_str, actor_mag, cmd)
  if not cmd then return 9999 end
  if cmd.is_heal or cmd.is_defend then return 0 end
  if cmd.is_damaging == false and cmd.id ~= 0x3000 then return 0 end
  local str = actor_str or 30
  local mag = actor_mag or 20
  local power = (cmd.power and cmd.power > 0) and cmd.power or 16
  local formula = cmd.formula or 1
  -- Err high, never low. The game (ffx-battle damage.rs): formulas 1-2 physical with the user's strength,
  -- 3-4 magical with magic; a command carrying the weapon's stats (Attack) gets the weapon's attack as its
  -- power. On top of the base go the most the roll can add: variance 271/256, a critical hit x2 (physical),
  -- an elemental weakness x1.5, and five steps of Cheer or Focus (+5).
  if formula == 1 or formula == 2 or cmd.id == 0x3000 then
    local s = str + 5
    local base = ((s * s * s) / 32.0 + 30) * (power / 16.0)
    return math.max(100, math.ceil(base * 2.0 * (271.0 / 256.0) * 1.5))
  elseif formula == 3 or formula == 4 then
    local g = mag + 5
    local base = power * ((g * g) / 6.0 + power) / 4.0
    return math.max(100, math.ceil(base * (271.0 / 256.0) * 1.5))
  end
  -- Anything else (overdrives, mixes, special formulas): assume it can kill.
  return 9999
end

function M.would_kill_enemy(enemy, actor_str, actor_mag, cmd)
  if not enemy then return false end
  -- If enemy HP is not revealed by Sensor/Scan, conservatively assume a damaging move could kill.
  if enemy.hp == nil then return true end
  local max_dmg = M.estimate_max_damage(actor_str, actor_mag, cmd)
  return enemy.hp <= max_dmg
end

function M.find_healthy_reserve_thief(ab_state)
  if not ab_state or not ab_state.swap_allowed or not ab_state.reserve then return nil end
  -- Prefer a living, actionable reserve member who knows Steal (or Mug), Rikku first if tied.
  local best = nil
  for i = 1, #ab_state.reserve do
    local r = ab_state.reserve[i]
    if r.can_act and not r.dead and not r.stone and (r.can_steal or r.can_mug) then
      if r.index == 6 then return r.index end
      if not best then best = r.index end
    end
  end
  return best
end

-- Lane B544: the rules by character (lib/ruleindex.lua), so that a turn does not look at every rule. main.lua
-- hands it over once it is loaded (M.use_index) and says when the profile in use changed (M.reindex). While there
-- is none (the rules run on their own: tests, tools), every rule is looked at on every turn, as before.
local Index = nil

--- Lane B544: hands over the index by character (lib/ruleindex.lua).
function M.use_index(index) Index = index end

--- Lane B544: says that <rules>, the profile in use, changed in place or is another one. It is indexed again at
--- the next turn, not here. Every change of the app's rules goes through app:rules_changed or app:adopt_profile.
function M.reindex(rules)
  if Index then Index.changed(rules) end
end

-- Without an index a turn steps to the next rule.
local function step_next(i) return i + 1 end

-- Every rule asked, in order (as the decide always did before the index).
function M.chest_guard_scan(rules)
  for i = 1, #rules do
    local r = rules[i]
    if r.enabled and (r.when:find("chest_", 1, true) ~= nil or r.target == "chest") then
      return true
    end
  end
  return false
end

-- Whether a rule that is on protects a chest. With the index the rules it wrote down that may be are asked again,
-- and the rest in order, as before; the answer is the same (lane B544).
function M.chest_guard_enabled(rules)
  if Index then return Index.chest_guard(M, rules) end
  return M.chest_guard_scan(rules)
end

local function count_chest_state(enemies)
  local stealable_chest = nil
  local non_chest_count = 0
  local sole_non_chest = nil
  for i = 1, #enemies do
    local e = enemies[i]
    if e.chest_stealable then
      if not stealable_chest then stealable_chest = e end
    elseif not e.chest then
      non_chest_count = non_chest_count + 1
      sole_non_chest = e
    end
  end
  return stealable_chest, non_chest_count, sole_non_chest
end

-- Evaluate a single condition clause (terms separated by '+' are ANDed).
local function eval_single_term(term, ctx)
  local t = trim(term)
  local tl = lower(t)
  if tl == "" or tl == "always" or tl == "true" then return true end

  -- Turn script/macro conditions: turn == N, turn <= N, turn >= N
  local op, nstr = tl:match("^turn%s*([=<>]+)%s*(%d+)$")
  if op and nstr then
    local want = tonumber(nstr)
    local cur = ctx.actor_turn or 1
    if op == "==" or op == "=" then return cur == want end
    if op == "<=" then return cur <= want end
    if op == ">=" then return cur >= want end
    if op == "<" then return cur < want end
    if op == ">" then return cur > want end
    return false
  end

  if tl == "chest_stealable" then
    return ctx.stealable_chest ~= nil and ctx.actor_steal_cmd ~= nil
  end
  if tl == "chest_needs_thief" then
    return ctx.stealable_chest ~= nil and ctx.actor_steal_cmd == nil and ctx.reserve_thief ~= nil
  end
  if tl == "chest_last_fiend" then
    if ctx.stealable_chest == nil then return false end
    -- The wait for a steal was given up: fight on, the last non-chest fiend is fair game.
    if ctx.chest_given_up then return false end
    if ctx.non_chest_count == 0 then return true end
    if ctx.non_chest_count == 1 then
      local atk = M.find_command(ctx.commands, 0x3000) or M.find_command(ctx.commands, "Attack")
      return M.would_kill_enemy(ctx.sole_non_chest, ctx.actor_str, ctx.actor_mag, atk)
    end
    return false
  end

  if tl == "enemy_flying" then
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if e.flying and not e.chest_stealable then return true end
    end
    return false
  end
  if tl == "enemy_armored" then
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if e.armored and not e.chest_stealable then return true end
    end
    return false
  end
  if tl == "enemy_stealable" then
    for i = 1, #ctx.enemies do
      if ctx.enemies[i].stealable then return true end
    end
    return false
  end

  local elem = tl:match("^enemy_weak:([a-z]+)$")
  if elem then
    local bit = M.ELEMENT_BITS[elem]
    if not bit then return false end
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and bit32.band(e.weak, bit) ~= 0 then return true end
    end
    return false
  end

  local e_pct = tl:match("^enemy_hp_below:(%d+)$")
  if e_pct then
    local lim = tonumber(e_pct)
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and e.hp and e.max_hp and e.max_hp > 0 then
        if (e.hp * 100 / e.max_hp) < lim then return true end
      end
    end
    return false
  end

  local a_pct = tl:match("^ally_hp_below:(%d+)$")
  if a_pct then
    local lim = tonumber(a_pct)
    for i = 1, #ctx.allies do
      local a = ctx.allies[i]
      if a.hp and a.max_hp and a.max_hp > 0 and (a.hp * 100 / a.max_hp) < lim then
        return true
      end
    end
    return false
  end

  local cmd_name = t:match("^[Cc][Mm][Dd]_[Aa][Vv][Aa][Ii][Ll][Aa][Bb][Ll][Ee]:(.+)$")
  if cmd_name then
    return M.find_command(ctx.commands, trim(cmd_name)) ~= nil
  end

  local custom_name = t:match("^[Cc][Uu][Ss][Tt][Oo][Mm]:([a-z0-9_%-]+)$")
  if custom_name and ffxu and ffxu.autobattle and ffxu.autobattle.eval_condition then
    local plain_ctx = {
      actor = ctx.actor,
      actor_turn = ctx.actor_turn,
      battle_turn = ctx.battle_turn,
      enemy_count = #ctx.enemies,
      ally_count = #ctx.allies,
      has_chest = ctx.stealable_chest ~= nil,
    }
    local matched, custom_target = ffxu.autobattle.eval_condition(custom_name, plain_ctx)
    if matched and custom_target then ctx.custom_target = custom_target end
    return matched == true
  end

  return false
end

-- Turns the chest rules hold back without any steal coming before they give up and fight on: a party
-- with nobody who can Steal or Mug must not defend forever in front of a chest.
M.CHEST_WAIT_TURNS = 8
-- "Why skipped" lines kept for one decision (shown in the window and the log).
M.MAX_SKIPPED = 2
-- Rules a decide walks before it may end and be taken up again by its task's next resume (app:release_turn in
-- main.lua): at most this many failing `when`s, about 4,000 steps, run in any one call.
M.DECIDE_A_SLICE = 12

function M.chest_wait_exhausted(memo, stealable_chest)
  if not memo or not stealable_chest then return false end
  return memo.chest_index == stealable_chest.index and (memo.chest_wait or 0) > M.CHEST_WAIT_TURNS
end

-- The first clause of an ANDed `when` that is false for `ctx`, or nil when the whole `when` holds (and for none).
-- One walk: decide_inner walked every `when` that failed twice, once for the answer and once for the reason,
-- which was most of what a turn cost on a profile nothing in it matched (B464 review).
local function when_fails(expr, ctx)
  if expr == nil then return nil end
  local whole = trim(expr)
  if whole == "" then return nil end
  for term in (whole .. "+"):gmatch("([^+]*)%+") do
    local failed = trim(term)
    if not eval_single_term(failed, ctx) then return failed end
  end
  return nil
end

function M.first_failed_term(expr, ctx) return when_fails(expr, ctx) end

local last_skipped
local function note_skip(ctx, id, why)
  local list = ctx.skipped
  if #list < M.MAX_SKIPPED then list[#list + 1] = { id = tostring(id), why = tostring(why) } end
  last_skipped = list
end

-- A short reason for the first `when` term that failed. Nil when the rule is merely out of place: a chest
-- term in a battle with no chest to steal from, or after the chest wait was given up.
local function skip_reason(term, ctx)
  term = term or "when is false"
  if term:sub(1, 6) == "chest_" and (ctx.stealable_chest == nil or ctx.chest_given_up) then return nil end
  if term == "chest_stealable" then return "no chest to steal or no Steal" end
  if term == "chest_needs_thief" then return "no reserve thief" end
  if term == "chest_last_fiend" then return "a non-chest fiend is still up" end
  if term:sub(1, 6) == "enemy_" then return "no such enemy" end
  if term:sub(1, 14) == "cmd_available:" then return "no " .. term:sub(15) .. " command" end
  return term .. " is false"
end

function M.eval_when(expr, ctx) return when_fails(expr, ctx) == nil end

-- Pick a target index for `target_spec` given `cmd` and active chest protection.
function M.pick_target(target_spec, ctx, cmd, protect_chest)
  local spec = trim(target_spec or "default")
  local sl = lower(spec)
  local is_steal = cmd and (cmd.is_steal or lower(cmd.name) == "steal" or lower(cmd.name) == "mug")
  local forbid_chest = protect_chest and ctx.stealable_chest ~= nil and not is_steal

  if ctx.custom_target then
    if not (forbid_chest and ctx.stealable_chest and ctx.custom_target == ctx.stealable_chest.index) then
      return ctx.custom_target
    end
  end

  local function eligible(e)
    if forbid_chest and e.chest_stealable then return false end
    return true
  end

  if sl == "chest" then
    if ctx.stealable_chest then return ctx.stealable_chest.index end
    return nil
  end
  if sl == "flyer" or sl == "flying" then
    for i = 1, #ctx.enemies do
      if eligible(ctx.enemies[i]) and ctx.enemies[i].flying then return ctx.enemies[i].index end
    end
  elseif sl == "armored" then
    for i = 1, #ctx.enemies do
      if eligible(ctx.enemies[i]) and ctx.enemies[i].armored then return ctx.enemies[i].index end
    end
  elseif sl == "stealable" then
    for i = 1, #ctx.enemies do
      if eligible(ctx.enemies[i]) and ctx.enemies[i].stealable then return ctx.enemies[i].index end
    end
  elseif sl == "lowest_hp" then
    local best, best_hp = nil, nil
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if eligible(e) then
        local hp = e.hp or e.raw_hp or 99999999
        if best_hp == nil or hp < best_hp then
          best, best_hp = e.index, hp
        end
      end
    end
    if best then return best end
  elseif sl == "ally_lowest_hp" then
    local best, best_pct = nil, 200
    for i = 1, #ctx.allies do
      local a = ctx.allies[i]
      if a.hp and a.max_hp and a.max_hp > 0 then
        local pct = a.hp * 100 / a.max_hp
        if pct < best_pct then best, best_pct = a.index, pct end
      end
    end
    if best then return best end
  elseif sl:sub(1, 5) == "weak:" then
    local bit = M.ELEMENT_BITS[sl:sub(6)]
    if bit then
      for i = 1, #ctx.enemies do
        local e = ctx.enemies[i]
        if eligible(e) and bit32.band(e.weak, bit) ~= 0 then return e.index end
      end
    end
  elseif sl:sub(1, 6) == "enemy:" then
    local want = sl:sub(7)
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if eligible(e) and lower(e.name):find(want, 1, true) then return e.index end
    end
  end

  -- "first" or fallback when chest must be avoided
  if sl == "first" or forbid_chest then
    for i = 1, #ctx.enemies do
      if eligible(ctx.enemies[i]) then return ctx.enemies[i].index end
    end
    return nil
  end
  return nil -- default game target
end

-- Decide the action for the current party turn.
-- Returns `{ mode, command?, parent?, target?, member?, rule_id, label }`.
local function decide_inner(rules, ab_state, state_battlers, enemies, actor_turn, battle_turn, memo, pause)
  local actor = ab_state.actor
  local commands = ab_state.commands or {}
  local allies = M.collect_allies(state_battlers)
  local stealable_chest, non_chest_count, sole_non_chest = count_chest_state(enemies)
  -- Lane B544: the walk steps with the index (lib/ruleindex.lua): among the rules it has written down it looks
  -- only at the ones that are the actor's or "any"'s, in profile order, and past them at every one, as without an
  -- index it does everywhere.
  local advance = step_next
  local looked = 0 -- rules looked at so far: a slice (DECIDE_A_SLICE) is so many of them
  if Index then advance = Index.advancer(M, rules, actor) end
  local protect_chest = M.chest_guard_enabled(rules) and not M.chest_wait_exhausted(memo, stealable_chest)

  local ctx = {
    actor = actor,
    actor_str = ab_state.actor_str or 30,
    actor_mag = ab_state.actor_mag or 20,
    actor_turn = actor_turn or 1,
    battle_turn = battle_turn or 1,
    commands = commands,
    enemies = enemies,
    allies = allies,
    stealable_chest = stealable_chest,
    non_chest_count = non_chest_count,
    sole_non_chest = sole_non_chest,
    actor_steal_cmd = M.find_steal_command(commands, false),
    reserve_thief = M.find_healthy_reserve_thief(ab_state),
    skipped = {},
    chest_given_up = M.chest_wait_exhausted(memo, stealable_chest),
  }

  local i = 1
  while i <= #rules do
    local r = rules[i]
    -- lane B544: where the walk goes from here is asked for as the rule is reached, before it is looked at (the
    -- index writes a rule down when a walk reaches it, also when the walk then ends on it)
    local next_i = advance(i)
    looked = looked + 1
    if r.enabled and M.matches_character(r.character, actor) then
      ctx.custom_target = nil
      local failed = when_fails(r.when, ctx)
      if failed == nil then
        local act = trim(r.action)
        local act_l = lower(act)

        if act_l == "fallback" then
          return { mode = "fallback", rule_id = r.id, label = "Fallback (vanilla)" }
        elseif act_l == "defend" then
          return { mode = "defend", rule_id = r.id, label = "Defend" }
        elseif act_l == "swap:thief" then
          local thief = ctx.reserve_thief
          if thief == nil then
            note_skip(ctx, r.id, ab_state.swap_allowed and "no reserve member can act and Steal" or "party swap not allowed now")
          end
          if thief ~= nil then
            return {
              mode = "swap",
              member = thief,
              rule_id = r.id,
              label = "Swap -> " .. M.actor_name(thief, state_battlers),
            }
          end
        elseif act_l == "steal_chest" or act_l == "steal_prefer_mug" then
          local cmd = M.find_steal_command(commands, act_l == "steal_prefer_mug")
          if not cmd then note_skip(ctx, r.id, act_l == "steal_prefer_mug" and "no usable Mug or Steal" or "no usable Steal") end
          if cmd then
            local tgt = M.pick_target(r.target, ctx, cmd, protect_chest)
            if tgt ~= nil then
              return {
                mode = "command",
                command = cmd.id,
                parent = cmd.parent_id,
                target = tgt,
                rule_id = r.id,
                label = cmd.name,
                is_steal = cmd.is_steal == true,
              }
            end
          end
        elseif act_l:sub(1, 4) == "cmd:" then
          local want = trim(act:sub(5))
          local cmd = M.find_command(commands, want)
          if not cmd then note_skip(ctx, r.id, tostring(want) .. " not usable") end
          if cmd then
            -- Chest guard: never use an AoE/multi-target damaging move while a chest can still be stolen from.
            local skip_aoe = protect_chest and stealable_chest ~= nil and cmd.is_multi and cmd.is_damaging and not cmd.is_steal
            if skip_aoe then note_skip(ctx, r.id, "hits several targets while a chest is unspoiled") end
            if not skip_aoe then
              local tgt = M.pick_target(r.target, ctx, cmd, protect_chest)
              -- If chest guard requires avoiding the chest and no non-chest enemy exists, Defend instead of attacking chest!
              if protect_chest and stealable_chest ~= nil and not cmd.is_steal and not cmd.is_heal and tgt == nil then
                return { mode = "defend", rule_id = r.id .. ":chest_guard", label = "Defend (chest)" }
              end
              -- Don't kill the sole remaining non-chest fiend while a chest can still be stolen from.
              if protect_chest and stealable_chest ~= nil and not cmd.is_steal and not cmd.is_heal
                  and non_chest_count == 1 and sole_non_chest and tgt == sole_non_chest.index
                  and M.would_kill_enemy(sole_non_chest, ctx.actor_str, ctx.actor_mag, cmd) then
                return { mode = "defend", rule_id = r.id .. ":keep_alive", label = "Defend (keep fiend alive)" }
              end
              return {
                mode = "command",
                command = cmd.id,
                parent = cmd.parent_id,
                target = tgt,
                rule_id = r.id,
                label = cmd.name,
                is_steal = cmd.is_steal == true,
              }
            end
          end
        end
      elseif #ctx.skipped < M.MAX_SKIPPED then
        -- Why a rule was passed over is read only while the list of them has room: it is two rules long, and a
        -- profile nothing matches fills it with its first two.
        local why = skip_reason(failed, ctx)
        if why then note_skip(ctx, r.id, why) end
      end
    end
    i = next_i
    -- The decide may end after a slice (DECIDE_A_SLICE rules looked at): in a task a slice is a resume. False from
    -- the pause function ends it without a decision (see app:release_turn in main.lua).
    if pause and i <= #rules and looked % M.DECIDE_A_SLICE == 0 and not pause() then return nil end
  end

  -- Final safety check: if chest protection is enabled and a chest is stealable, never let
  -- vanilla fallback blindly attack the chest or kill the last non-chest fiend.
  if protect_chest and stealable_chest ~= nil then
    if non_chest_count == 0 then
      return { mode = "defend", rule_id = "chest_guard", label = "Defend (chest)" }
    end
    local atk = M.find_command(commands, 0x3000) or M.find_command(commands, "Attack")
    if non_chest_count == 1 and sole_non_chest and M.would_kill_enemy(sole_non_chest, ctx.actor_str, ctx.actor_mag, atk) then
      return { mode = "defend", rule_id = "chest_guard", label = "Defend (keep fiend alive)" }
    end
    -- Redirect default Attack away from the chest onto a living non-chest enemy.
    if atk then
      for i = 1, #enemies do
        if not enemies[i].chest_stealable then
          return {
            mode = "command",
            command = atk.id,
            parent = atk.parent_id,
            target = enemies[i].index,
            rule_id = "chest_avoid",
            label = atk.name,
          }
        end
      end
    end
  end

  -- No rules matched (or all rules disabled): exact vanilla F4 auto-battle fallback.
  return { mode = "fallback", rule_id = "fallback", label = "Fallback (vanilla)" }
end

--- One turn's decision. `memo` (optional, one per battle) carries the chest wait: the chest rules hold
--- back only while a steal can still come (CHEST_WAIT_TURNS turns without one), then fight on. `pause`
--- (optional) is called after every DECIDE_A_SLICE rules: it yields (a task's resume) and says whether to go
--- on; a decide that ended there answers nil, and nothing of the turn counts.
function M.decide(rules, ab_state, state_battlers, state_enemies, actor_turn, battle_turn, memo, pause)
  local enemies = M.collect_enemies(ab_state, state_enemies)
  local chest = count_chest_state(enemies)
  local given_up = M.chest_wait_exhausted(memo, chest)
  last_skipped = nil
  local d = decide_inner(rules, ab_state, state_battlers, enemies, actor_turn, battle_turn, memo, pause)
  if d == nil then return nil end
  -- lane B464: which rule decided (1-based), for the live rule-flow chart; the chest-guard
  -- returns carry their rule's id with a ":..." suffix, the after-loop ones do not
  local base = tostring(d.rule_id or ""):match("^[^:]+")
  if Index then
    local at = Index.rule_position(rules, base)
    if at then d.rule_index = at end
  else
    for i = 1, #rules do
      if rules[i].id == base then d.rule_index = i break end
    end
  end
  if d.rule_id == "chest_guard" or d.rule_id == "chest_avoid" then d.chest_guard = true end
  if d.mode == "fallback" and not d.rule_index then d.fallback = true end
  d.skipped = last_skipped or {}
  if given_up then d.given_up = true end
  M.count_turn(memo, enemies, d)
  return d
end

--- Counts one decided turn on the chest wait (the tail of M.decide on its own): a turn that was decided on a
--- copy of the memo, as a paused preview, and is taken after all is counted here, on the real one.
function M.count_turn(memo, enemies, d)
  if not memo then return end
  local chest = count_chest_state(enemies)
  if not chest then
    memo.chest_index, memo.chest_wait = nil, 0
  else
    if memo.chest_index ~= chest.index then memo.chest_index, memo.chest_wait = chest.index, 0 end
    if d.is_steal then memo.chest_wait = 0 else memo.chest_wait = (memo.chest_wait or 0) + 1 end
  end
end

return M
