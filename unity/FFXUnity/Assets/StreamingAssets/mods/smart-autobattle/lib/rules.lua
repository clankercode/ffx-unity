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
function M.parse_profile(text)
  local rules = {}
  if type(text) ~= "string" then return rules end
  for raw in (text .. "\n"):gmatch("([^\r\n]*)\r?\n") do
    local line = trim(raw)
    if #line > 0 and line:sub(1, 1) ~= "#" then
      local state, rest = line:match("^(on)%s+(.+)$")
      if not state then
        state, rest = line:match("^(off)%s+(.+)$")
      end
      if state and rest then
        local parts = {}
        for part in (rest .. "|"):gmatch("([^|]*)|") do
          parts[#parts + 1] = trim(part)
        end
        if #parts >= 4 then
          local id = parts[1]
          local character = lower(parts[2])
          local when_expr = parts[3]
          local action = parts[4]
          local target = parts[5] and #parts[5] > 0 and parts[5] or "default"
          if #id > 0 and #action > 0 then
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
    end
  end
  return rules
end

function M.serialize_profile(name, rules)
  local out = {
    "# Smarter Autobattle profile: " .. tostring(name or "custom"),
    "# Format: [on|off] <id> | <character> | <when> | <action> | <target>",
  }
  for i = 1, #rules do
    local r = rules[i]
    out[#out + 1] = string.format("%s %-15s | %-5s | %-35s | %-11s | %s",
      r.enabled and "on" or "off",
      r.id or ("rule_" .. i),
      r.character or "any",
      r.when or "always",
      r.action or "fallback",
      r.target or "default")
  end
  return table.concat(out, "\n") .. "\n"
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
  if formula == 1 or cmd.id == 0x3000 then
    -- FFX physical base: (str^3 / 32 + 32) * power / 16; x2.0 covers critical + variance
    local base = ((str * str * str) / 32.0 + 32.0) * (power / 16.0)
    return math.max(100, math.ceil(base * 2.0))
  elseif formula == 2 or formula == 3 then
    -- FFX magical base: power * (mag^2 / 6 + power) / 4; x1.5 covers weakness + variance
    local base = power * ((mag * mag) / 6.0 + power) / 4.0
    return math.max(100, math.ceil(base * 1.5))
  end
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

function M.chest_guard_enabled(rules)
  for i = 1, #rules do
    local r = rules[i]
    if r.enabled and (r.when:find("chest_", 1, true) ~= nil or r.target == "chest") then
      return true
    end
  end
  return false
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

function M.eval_when(expr, ctx)
  if not expr or trim(expr) == "" then return true end
  for term in (expr .. "+"):gmatch("([^+]*)+") do
    if not eval_single_term(term, ctx) then return false end
  end
  return true
end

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
function M.decide(rules, ab_state, state_battlers, state_enemies, actor_turn, battle_turn)
  local actor = ab_state.actor
  local commands = ab_state.commands or {}
  local enemies = M.collect_enemies(ab_state, state_enemies)
  local allies = M.collect_allies(state_battlers)
  local stealable_chest, non_chest_count, sole_non_chest = count_chest_state(enemies)
  local protect_chest = M.chest_guard_enabled(rules)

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
  }

  for i = 1, #rules do
    local r = rules[i]
    if r.enabled and M.matches_character(r.character, actor) then
      ctx.custom_target = nil
      if M.eval_when(r.when, ctx) then
        local act = trim(r.action)
        local act_l = lower(act)

        if act_l == "fallback" then
          return { mode = "fallback", rule_id = r.id, label = "Fallback (vanilla)" }
        elseif act_l == "defend" then
          return { mode = "defend", rule_id = r.id, label = "Defend" }
        elseif act_l == "swap:thief" then
          local thief = ctx.reserve_thief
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
              }
            end
          end
        elseif act_l:sub(1, 4) == "cmd:" then
          local want = trim(act:sub(5))
          local cmd = M.find_command(commands, want)
          if cmd then
            -- Chest guard: never use an AoE/multi-target damaging move while a chest can still be stolen from.
            local skip_aoe = protect_chest and stealable_chest ~= nil and cmd.is_multi and cmd.is_damaging and not cmd.is_steal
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
              }
            end
          end
        end
      end
    end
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

return M
