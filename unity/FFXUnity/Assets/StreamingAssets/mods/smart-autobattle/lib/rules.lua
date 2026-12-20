-- Smarter Autobattle (lane B432, API 31): data-driven rules engine, scripts/macros,
-- treasure-chest protection, and human-editable text profile parser/serializer.
local M = {}

-- Lane B523: shared battle routines profiles call (`auto_revive`, `swap_has:<name>`); see lib/std.lua.
local Std = require("lib.std")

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
local KNOWN_ACTIONS = { fallback = true, defend = true, ["swap:thief"] = true, steal_chest = true, steal_prefer_mug = true, auto_revive = true,
  flee = true }

-- A known action may also be a routine verb with an argument: swap_has:<command> (lane B523) swaps in a
-- reserve member known to have that command.
local function known_action(act_l)
  if KNOWN_ACTIONS[act_l] then return true end
  if act_l:sub(1, 4) == "cmd:" then return true end
  local what = act_l:match("^swap_has:(.+)$")
  return what ~= nil and #what > 0
end

-- Lane B575: the `flee` action takes the game's own way out, never a cheat: the Flee skill (kernel command
-- 0x3018, on each character's second page once learnt; "Aid party's escape from battle") or, without it, a
-- Smoke Bomb (item 0x2028). Both are flown through the real command window, as a player's pick is.
M.FLEE_COMMAND = 0x3018
M.SMOKE_BOMB = 0x2028
-- A mod id is 64 characters at most (the host's ModManifest.ValidId), and the host refuses to look a longer one up
-- (it throws): a `mod_on:` / `mod_off:` term with a longer id is answered at the parse, never asked (B575 review).
M.MOD_ID_MAX = 64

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
        if not known_action(act_l) then bad = 'unknown action "' .. action .. '"' end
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

-- Find a usable command in the actor's live menu catalog by name or numeric id. <by_name>/<by_id> are the
-- turn's maps (see command_maps): with them the lookup is one table read, without them it walks the catalog
-- as before (callers outside a decide, tests included).
function M.find_command(commands, want, by_name, by_id)
  if not commands or not want then return nil end
  local num = tonumber(want)
  if num and by_id then return by_id[num] end
  -- The maps hold usable commands only, exactly what the scan below matches, so a miss in a supplied map
  -- is definitive: return it instead of rescanning the whole catalog (lower-casing every name) for a
  -- command that is not there. With no maps at all (callers outside a decide) the scan is unchanged.
  if by_name then return by_name[lower(tostring(want))] end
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

-- One turn's command maps: usable commands by lower-cased name and by id, built once per decide (not once
-- per rule term). A name/id the actor has twice keeps the first, as the walk found first before.
function M.command_maps(commands)
  local by_name, by_id = {}, {}
  if commands then
    for i = 1, #commands do
      local c = commands[i]
      if c.usable then
        if c.name then
          local key = lower(c.name)
          if not by_name[key] then by_name[key] = c end
        end
        if c.id and not by_id[c.id] then by_id[c.id] = c end
      end
    end
  end
  return by_name, by_id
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

-- Lane B575: the actor's own way out for the `flee` action: the usable Flee skill, else a usable Smoke Bomb;
-- nil when the actor has neither (not learnt, none left, or a battle that allows no escape and greys it).
-- <by_id> is the turn's map of usable commands (command_maps), as find_command takes.
function M.find_flee_command(commands, by_id)
  local flee = M.find_command(commands, M.FLEE_COMMAND, nil, by_id)
  if flee then return flee, "Flee" end
  local bomb = M.find_command(commands, M.SMOKE_BOMB, nil, by_id)
  if bomb then return bomb, "Smoke Bomb" end
  return nil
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

-- Whether battler <b> (a ffxu.state.battlers entry) has the status <id> (lower-case: "zombie", "provoke",
-- "haste"). `statuses` is the host's read-only list of them (API 11); a battler with no list has none.
function M.has_status(b, id)
  local list = b and b.statuses
  if not list then return false end
  for i = 1, #list do
    if list[i] == id then return true end
  end
  return false
end

-- The party members who are KO'd and can be revived (the `ally_ko` condition, lib/std.lua's revive list),
-- party order. A KO'd Zombie is left out: the game ignores Life and Phoenix Down on a Zombie until Holy Water
-- cures it, so a revive spent there is lost, turn after turn (lane B523 review).
-- Whether enemy entry <e> is one that the `enemy:<name>` term for <want> counts (nil: every enemy): the enemy's
-- lower-cased name contains <want>. The turn's name map (ctx.enemy_names, built once a decide) is read first.
function M.enemy_named(ctx, e, want)
  if want == nil then return true end
  local nm = ctx.enemy_names and ctx.enemy_names[e.index] or lower(e.name)
  return nm ~= nil and nm:find(want, 1, true) ~= nil
end

function M.collect_ko(state_battlers)
  local out = {}
  if not state_battlers then return out end
  for i = 1, #state_battlers do
    local b = state_battlers[i]
    if not b.enemy and b.dead and not M.has_status(b, "zombie") then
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
-- and the rest in order, as before; the answer is the same (lane B544). Without one every rule is asked, in order.
function M.chest_guard_enabled(rules)
  -- Post-land fix (B523): the answer depends only on this rules table's text. Cache it keyed by the table
  -- itself plus a fingerprint of every rule's when, enabled and target -- the three fields the scan reads --
  -- so an in-place editor edit (flip, retype, retarget) invalidates it, and a profile load (a new table)
  -- misses by identity. The scan runs once per distinct profile text, then a decide asks in one table read:
  -- a 120-rule profile no longer pays a full-profile string scan inside the first resume of each turn.
  local key = M._guard_key
  if key and key.rules == rules then
    local stamp = #rules
    if key.stamp == stamp then
      local same = true
      for i = 1, #rules do
        if key.rows[i] ~= rules[i].when or key.flags[i] ~= rules[i].enabled or key.tgts[i] ~= rules[i].target then same = false break end
      end
      if same then return key.value end
    end
  end
  local rows, flags, tgts = {}, {}, {}
  for i = 1, #rules do
    local r = rules[i]
    rows[i] = r.when
    flags[i] = r.enabled
    tgts[i] = r.target
  end
  local value
  if Index then value = Index.chest_guard(M, rules) else value = M.chest_guard_scan(rules) end
  M._guard_key = { rules = rules, stamp = #rules, rows = rows, flags = flags, tgts = tgts, value = value }
  return value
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

-- The compiled form of one `when` term (lane B523): the string work (trim, lower, patterns) is done once,
-- when the term is first asked for, and cached on the rule; a decide then only reads fields. A term compiles
-- to a table { kind = ..., ... } (kind "always" for the empty/true words). The cache lives on the rule table
-- (r._terms) so an edited rule recompiles: the editor sets r.when directly, and a decide sees when ~= the
-- cached source. Serialization and the panel rows read r.when, never the cache.
local function compile_term(term)
  local t = trim(term)
  local tl = lower(t)
  if tl == "" or tl == "always" or tl == "true" then return { kind = "always", text = t } end

  local op, nstr = tl:match("^turn%s*([=<>]+)%s*(%d+)$")
  if op and nstr then return { kind = "turn", op = op, n = tonumber(nstr), text = t } end

  if tl == "chest_stealable" then return { kind = "chest_stealable", text = t } end
  if tl == "chest_needs_thief" then return { kind = "chest_needs_thief", text = t } end
  if tl == "chest_last_fiend" then return { kind = "chest_last_fiend", text = t } end
  if tl == "ally_ko" then return { kind = "ally_ko", text = t } end
  if tl == "enemy_flying" then return { kind = "enemy_flying", text = t } end
  if tl == "enemy_armored" then return { kind = "enemy_armored", text = t } end
  if tl == "enemy_stealable" then return { kind = "enemy_stealable", text = t } end

  local elem = tl:match("^enemy_weak:([a-z]+)$")
  if elem then return { kind = "enemy_weak", bit = M.ELEMENT_BITS[elem], text = t } end

  local e_pct = tl:match("^enemy_hp_below:(%d+)$")
  if e_pct then return { kind = "enemy_hp_below", lim = tonumber(e_pct), text = t } end

  local a_pct = tl:match("^ally_hp_below:(%d+)$")
  if a_pct then return { kind = "ally_hp_below", lim = tonumber(a_pct), text = t } end

  -- enemy:<name>[+N]: at least N living enemies whose name contains <name> (plain find, one entry per
  -- battle actor; the +N default is 1, so `enemy:qactuar` is "a Qactuar is up" and `enemy:qactuar+3` is
  -- the owner's three-Qactuars case). The name is lower-cased once here; the per-enemy match reads the
  -- turn's name map (ctx.enemy_names), built once a decide.
  local ename, ecount = tl:match("^enemy:(.+)%+(%d+)$")
  if ename then return { kind = "enemy_count", name = ename, n = tonumber(ecount), text = t } end
  ename = tl:match("^enemy:(.+)$")
  if ename then return { kind = "enemy_count", name = ename, n = 1, text = t } end

  -- Status terms (lane B523 review). <id> is a status as the host names it (ffxu.state.battlers[].statuses:
  -- "provoke", "silence", "haste", "zombie", ...). `enemy_status:<id>[+N]` is true while at least N living
  -- enemies have it (1 without +N); with a name, `enemy_status:<name>:<id>[+N]`, only the enemies `enemy:<name>`
  -- counts do. `enemy_not_status:` takes the same forms and is true while at least N such enemies do not have
  -- it, so a rule on a named fiend stays on until every one of them carries the status. `ally_status:<id>`:
  -- some living party member has it; `ally_not_status:<id>`: some lacks it.
  local sname, sid, scount = tl:match("^enemy_status:([a-z_]+):([a-z_]+)%+(%d+)$")
  if sid then return { kind = "enemy_status", name = sname, id = sid, n = tonumber(scount), text = t } end
  sid, scount = tl:match("^enemy_status:([a-z_]+)%+(%d+)$")
  if sid then return { kind = "enemy_status", id = sid, n = tonumber(scount), text = t } end
  sname, sid = tl:match("^enemy_status:([a-z_]+):([a-z_]+)$")
  if sid then return { kind = "enemy_status", name = sname, id = sid, n = 1, text = t } end
  sid = tl:match("^enemy_status:([a-z_]+)$")
  if sid then return { kind = "enemy_status", id = sid, n = 1, text = t } end
  sname, sid, scount = tl:match("^enemy_not_status:([a-z_]+):([a-z_]+)%+(%d+)$")
  if sid then return { kind = "enemy_not_status", name = sname, id = sid, n = tonumber(scount), text = t } end
  sid, scount = tl:match("^enemy_not_status:([a-z_]+)%+(%d+)$")
  if sid then return { kind = "enemy_not_status", id = sid, n = tonumber(scount), text = t } end
  sname, sid = tl:match("^enemy_not_status:([a-z_]+):([a-z_]+)$")
  if sid then return { kind = "enemy_not_status", name = sname, id = sid, n = 1, text = t } end
  sid = tl:match("^enemy_not_status:([a-z_]+)$")
  if sid then return { kind = "enemy_not_status", id = sid, n = 1, text = t } end
  sid = tl:match("^ally_status:([a-z_]+)$")
  if sid then return { kind = "ally_status", id = sid, text = t } end
  sid = tl:match("^ally_not_status:([a-z_]+)$")
  if sid then return { kind = "ally_not_status", id = sid, text = t } end

  -- Lane B575: `urn_battle` is true in a Magic Urn battle (API 46's own read of the two urn formations);
  -- `mod_on:<id>` / `mod_off:<id>` ask whether another mod is on (API 55).
  if tl == "urn_battle" then return { kind = "urn_battle", text = t } end

  -- (a Lua pattern has no alternation: one pattern for each of the two)
  local mod_id = tl:match("^mod_on:([a-z0-9_%-]+)$")
  -- An id no mod can have (M.MOD_ID_MAX) is told here: `mod_on:` of it is never true, `mod_off:` of it always is
  -- (no such mod is on).
  if mod_id then
    if #mod_id > M.MOD_ID_MAX then return { kind = "never", text = t } end
    return { kind = "mod_on", id = mod_id, text = t }
  end
  mod_id = tl:match("^mod_off:([a-z0-9_%-]+)$")
  if mod_id then
    if #mod_id > M.MOD_ID_MAX then return { kind = "always", text = t } end
    return { kind = "mod_off", id = mod_id, text = t }
  end

  local cmd_name = t:match("^[Cc][Mm][Dd]_[Aa][Vv][Aa][Ii][Ll][Aa][Bb][Ll][Ee]:(.+)$")
  if cmd_name then return { kind = "cmd_available", want = trim(cmd_name), text = t } end

  local custom_name = t:match("^[Cc][Uu][Ss][Tt][Oo][Mm]:([a-z0-9_%-]+)$")
  if custom_name then return { kind = "custom", name = custom_name, text = t } end

  return { kind = "never", text = t }
end

-- The clauses of a `when`: what sits between its '+' signs, each trimmed, with a `+N` count kept on the term
-- it belongs to (`enemy:qactuar+3` and `enemy_status:provoke+2` and `enemy_not_status:` terms are one term each). None for no `when`.
local function split_when(src)
  local out = {}
  if src == nil or trim(src) == "" then return out end
  for term in (trim(src) .. "+"):gmatch("([^+]*)%+") do
    local piece = trim(term)
    if piece:match("^%d+$") and #out > 0 then
      local prev = lower(out[#out])
      if prev:sub(1, 6) == "enemy:" or prev:sub(1, 13) == "enemy_status:"
          or prev:sub(1, 17) == "enemy_not_status:" then
        out[#out] = out[#out] .. "+" .. piece
      else
        out[#out + 1] = piece
      end
    else
      out[#out + 1] = piece
    end
  end
  return out
end

-- The compiled terms of a rule's `when` (its ANDed '+' terms), cached on the rule by source text. Also cached is
-- the status a `enemy_not_status:<name>:<id>` term wants absent: the rule's `enemy:<name>` target pick prefers an
-- enemy without it (lane B523 review).
local function rule_terms(r)
  local src = r.when
  if r._terms_src == src then return r._terms end
  local clauses = split_when(src)
  local terms, avoid = {}, nil
  for i = 1, #clauses do
    terms[i] = compile_term(clauses[i])
    if avoid == nil and terms[i].kind == "enemy_not_status" and terms[i].name ~= nil then avoid = terms[i].id end
  end
  r._terms, r._terms_src, r._avoid = terms, src, avoid
  return terms
end

-- Evaluate one compiled term against the turn's ctx. The per-turn aggregates live on the ctx (built once a
-- decide: has_flyer, cmd_by_name/cmd_by_id, enemy_names, ko), so a term is a table read or, for the enemy
-- scans, one pass over the enemy facts the ctx already gathered.
local function eval_compiled(term, ctx)
  local kind = term.kind
  if kind == "always" then return true end
  if kind == "turn" then
    local cur = ctx.actor_turn or 1
    local op, want = term.op, term.n
    if op == "==" or op == "=" then return cur == want end
    if op == "<=" then return cur <= want end
    if op == ">=" then return cur >= want end
    if op == "<" then return cur < want end
    if op == ">" then return cur > want end
    return false
  end
  if kind == "chest_stealable" then
    return ctx.stealable_chest ~= nil and ctx.actor_steal_cmd ~= nil
  end
  if kind == "chest_needs_thief" then
    return ctx.stealable_chest ~= nil and ctx.actor_steal_cmd == nil and ctx.reserve_thief ~= nil
  end
  if kind == "chest_last_fiend" then
    if ctx.stealable_chest == nil then return false end
    -- The wait for a steal was given up: fight on, the last non-chest fiend is fair game.
    if ctx.chest_given_up then return false end
    if ctx.non_chest_count == 0 then return true end
    if ctx.non_chest_count == 1 then
      local atk = M.find_command(ctx.commands, 0x3000, ctx.cmd_by_name, ctx.cmd_by_id)
        or M.find_command(ctx.commands, "Attack", ctx.cmd_by_name, ctx.cmd_by_id)
      return M.would_kill_enemy(ctx.sole_non_chest, ctx.actor_str, ctx.actor_mag, atk)
    end
    return false
  end
  if kind == "ally_ko" then
    return ctx.ko ~= nil and #ctx.ko > 0
  end
  if kind == "enemy_flying" then return ctx.has_flyer == true end
  if kind == "enemy_armored" then return ctx.has_armored == true end
  if kind == "enemy_stealable" then return ctx.has_stealable == true end
  if kind == "enemy_weak" then
    local bit = term.bit
    if not bit then return false end
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and bit32.band(e.weak, bit) ~= 0 then return true end
    end
    return false
  end
  if kind == "enemy_hp_below" then
    local lim = term.lim
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and e.hp and e.max_hp and e.max_hp > 0 then
        if (e.hp * 100 / e.max_hp) < lim then return true end
      end
    end
    return false
  end
  if kind == "ally_hp_below" then
    local lim = term.lim
    for i = 1, #ctx.allies do
      local a = ctx.allies[i]
      if a.hp and a.max_hp and a.max_hp > 0 and (a.hp * 100 / a.max_hp) < lim then
        return true
      end
    end
    return false
  end
  if kind == "enemy_count" then
    local want, need = term.name, term.n
    local count = 0
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and M.enemy_named(ctx, e, want) then
        count = count + 1
        if count >= need then return true end
      end
    end
    return false
  end
  if kind == "enemy_status" or kind == "enemy_not_status" then
    -- One pass over the living enemies (a chest is never counted): how many of the ones the term counts have
    -- the status (ctx.statuses, the battlers that have any, by index), or lack it; true at the Nth.
    local want, need, id = term.name, term.n, term.id
    local positive = kind == "enemy_status"
    local count = 0
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if not e.chest_stealable and M.enemy_named(ctx, e, want)
          and M.has_status(ctx.statuses and ctx.statuses[e.index], id) == positive then
        count = count + 1
        if count >= need then return true end
      end
    end
    return false
  end
  if kind == "ally_status" or kind == "ally_not_status" then
    local id = term.id
    local positive = kind == "ally_status"
    for i = 1, #ctx.allies do
      if M.has_status(ctx.allies[i], id) == positive then return true end
    end
    return false
  end
  if kind == "urn_battle" then return ctx.urn_battle == true end
  if kind == "always" then return true end
  if kind == "mod_on" then return ctx.mod_on ~= nil and ctx.mod_on(term.id) == true end
  if kind == "mod_off" then return ctx.mod_on == nil or ctx.mod_on(term.id) ~= true end
  if kind == "cmd_available" then
    return M.find_command(ctx.commands, term.want, ctx.cmd_by_name, ctx.cmd_by_id) ~= nil
  end
  if kind == "custom" then
    if ffxu and ffxu.autobattle and ffxu.autobattle.eval_condition then
      local plain_ctx = {
        actor = ctx.actor,
        actor_turn = ctx.actor_turn,
        battle_turn = ctx.battle_turn,
        enemy_count = #ctx.enemies,
        ally_count = #ctx.allies,
        has_chest = ctx.stealable_chest ~= nil,
      }
      local matched, custom_target = ffxu.autobattle.eval_condition(term.name, plain_ctx)
      if matched and custom_target then ctx.custom_target = custom_target end
      return matched == true
    end
    return false
  end
  return false
end

-- Evaluate a single condition clause (terms separated by '+' are ANDed), as the tests and older callers ask:
-- compiles the one term (uncached: a context built by hand has no rule to cache on) and evaluates it.
local function eval_single_term(term, ctx)
  return eval_compiled(compile_term(term), ctx)
end

-- Turns the chest rules hold back without any steal coming before they give up and fight on: a party
-- with nobody who can Steal or Mug must not defend forever in front of a chest.
M.CHEST_WAIT_TURNS = 8
-- "Why skipped" lines kept for one decision (shown in the window and the log).
M.MAX_SKIPPED = 2
-- Rules a decide walks before it may end and be taken up again by its task's next resume (app:release_turn in
-- main.lua): at most this many failing `when`s run in any one call. Lane B523: three — with twelve, a slice of
-- rules whose `when`s read the host's tables under load came too close to twenty thousand steps in one resume
-- for comfort, the host's free-work floor past which a busy machine can stop the mod for its budget. The walk is
-- only ever cheaper for it, and a decided turn is still decided in a handful of resumes.
-- Post-land fix (B523): the worst turn's clock is all resumes, so the slice is now one rule. A 3-rule slice
-- cost 3,496 MoonSharp steps but about 0.8 ms of wall under load (host table reads are native calls, not
-- instructions), and a 120-rule non-matching walk is forty of them: 38 ms clean, over the 50 ms budget alone
-- whenever the box was busy. One ruled slice keeps every resume a few hundred steps and brings the whole
-- decision back under the clock; a deciding walk still ends on its first matching rule, so short profiles
-- lose nothing but a resume or two.
M.DECIDE_A_SLICE = 1

function M.chest_wait_exhausted(memo, stealable_chest)
  if not memo or not stealable_chest then return false end
  return memo.chest_index == stealable_chest.index and (memo.chest_wait or 0) > M.CHEST_WAIT_TURNS
end

-- The first clause of an ANDed `when` that is false for `ctx`, or nil when the whole `when` holds (and for none).
-- One walk: decide_inner walked every `when` that failed twice, once for the answer and once for the reason,
-- which was most of what a turn cost on a profile nothing in it matched (B464 review). With a rule table the
-- walk runs its compiled terms (lane B523: built once, cached on the rule); with a bare expression (tests) it
-- compiles on the spot.
local function when_fails(expr, ctx, rule)
  if rule then
    local terms = rule_terms(rule)
    for i = 1, #terms do
      if not eval_compiled(terms[i], ctx) then return terms[i].text end
    end
    return nil
  end
  local clauses = split_when(expr)
  for i = 1, #clauses do
    if not eval_single_term(clauses[i], ctx) then return clauses[i] end
  end
  return nil
end

function M.first_failed_term(expr, ctx) return when_fails(expr, ctx) end

-- The compiled terms of <expr>, for tests and the editor's condition list (lane B523).
function M.compile_when(expr)
  local clauses = split_when(expr)
  local terms = {}
  for i = 1, #clauses do terms[i] = compile_term(clauses[i]) end
  return terms
end

local last_skipped
local function note_skip(ctx, id, why)
  local list = ctx.skipped
  if #list < M.MAX_SKIPPED then list[#list + 1] = { id = tostring(id), why = tostring(why) } end
  last_skipped = list
end

-- A short reason for the first `when` term that failed. Nil when the rule is merely out of place: a chest
-- term in a battle with no chest to steal from, or after the chest wait was given up.
-- The status id at the end of a failed status term, without its `+N` count.
local function status_of(rest) return (rest:gsub("%+%d+$", "")):match("([a-z_]+)$") end

local function skip_reason(term, ctx)
  term = term or "when is false"
  if term:sub(1, 6) == "chest_" and (ctx.stealable_chest == nil or ctx.chest_given_up) then return nil end
  if term == "chest_stealable" then return "no chest to steal or no Steal" end
  if term == "chest_needs_thief" then return "no reserve thief" end
  if term == "chest_last_fiend" then return "a non-chest fiend is still up" end
  if term:sub(1, 17) == "enemy_not_status:" then return "they all have " .. status_of(term:sub(18)) end
  if term:sub(1, 13) == "enemy_status:" then return "none has " .. status_of(term:sub(14)) end
  if term:sub(1, 16) == "ally_not_status:" then return "they all have " .. term:sub(17) end
  if term:sub(1, 12) == "ally_status:" then return "none has " .. term:sub(13) end
  if term:sub(1, 6) == "enemy_" then return "no such enemy" end
  if term:sub(1, 14) == "cmd_available:" then return "no " .. term:sub(15) .. " command" end
  local tl = lower(term)
  -- Lane B575: an urn rule in any other battle is merely out of place, as a chest term is with no chest: the
  -- default profile's two urn rules must not fill the two-slot list in every fight that is not an urn's.
  if tl == "urn_battle" and ctx.urn_battle ~= true then return nil end
  if tl == "urn_battle" then return "not a Magic Urn battle" end
  if tl:sub(1, 7) == "mod_on:" and #tl > 7 + M.MOD_ID_MAX then
    return "no mod has an id over " .. tostring(M.MOD_ID_MAX) .. " characters"
  end
  if tl:sub(1, 7) == "mod_on:" then return tl:sub(8) .. " is off" end
  if tl:sub(1, 8) == "mod_off:" then return tl:sub(9) .. " is on" end
  return term .. " is false"
end

function M.eval_when(expr, ctx) return when_fails(expr, ctx) == nil end


-- Pick a target index for `target_spec` given `cmd` and active chest protection.
function M.pick_target(target_spec, ctx, cmd, protect_chest, rule)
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
  elseif sl == "ko" then
    if ctx.ko and #ctx.ko > 0 then return ctx.ko[1].index end
  elseif sl:sub(1, 6) == "enemy:" then
    local want = sl:sub(7)
    -- Given the rule that picks, its `enemy_not_status:<name>:<id>` term tells which of these enemies is still
    -- wanted: one without the status comes first (Provoke goes to the Malboro that is not provoked yet).
    local avoid = nil
    if rule ~= nil and rule.when ~= nil then rule_terms(rule); avoid = rule._avoid end
    local first = nil
    for i = 1, #ctx.enemies do
      local e = ctx.enemies[i]
      if eligible(e) and lower(e.name):find(want, 1, true) then
        if not avoid or not M.has_status(ctx.statuses and ctx.statuses[e.index], avoid) then return e.index end
        first = first or e.index
      end
    end
    return first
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
local function decide_inner(rules, ab_state, state_battlers, enemies, actor_turn, battle_turn, memo, pause, opts)
  local actor = ab_state.actor
  local commands = ab_state.commands or {}
  -- Post-land fix (B523): gathering this turn's facts reads the host's read-only tables field by field;
  -- on a big battle (8 enemies, a 40-command catalog) it is most of a resume by itself (about 17,000
  -- steps measured, before the walk's first slice of DECIDE_A_SLICE rules added its 3,496). Slice the
  -- gathering at the same checkpoints as the walk: <pause> yields between the battler scan and the
  -- command maps, so no one resume carries both halves. A pause that says stop ends the decide with nil,
  -- as a walk slice does; nothing of the turn counts.
  local allies = M.collect_allies(state_battlers)
  local stealable_chest, non_chest_count, sole_non_chest = count_chest_state(enemies)
  -- Lane B544: the walk steps with the index (lib/ruleindex.lua): among the rules it has written down it looks
  -- only at the ones that are the actor's or "any"'s, in profile order, and past them at every one, as without an
  -- index it does everywhere.
  local advance = step_next
  local looked = 0 -- rules looked at so far: a slice (DECIDE_A_SLICE) is so many of them
  if Index then advance = Index.advancer(M, rules, actor) end
  local protect_chest = M.chest_guard_enabled(rules) and not M.chest_wait_exhausted(memo, stealable_chest)
  if pause and not pause() then return nil end

  local cmd_by_name, cmd_by_id = M.command_maps(commands)
  -- The turn's enemy facts, gathered once (lane B523): whether a flyer/armored/stealable fiend is up, and each
  -- enemy's lower-cased name by index for the `enemy:<name>` terms. The chest facts exclude a stealable chest
  -- from flying/armored, as the terms did before.
  local has_flyer, has_armored, has_stealable = false, false, false
  local enemy_names = {}
  for i = 1, #enemies do
    local e = enemies[i]
    if e.name then enemy_names[e.index] = lower(e.name) end
    if not e.chest_stealable then
      if e.flying then has_flyer = true end
      if e.armored then has_armored = true end
    end
    if e.stealable then has_stealable = true end
  end

  -- The battlers that carry statuses, by index (the entries whose `statuses` the host filled): read by the
  -- status terms and by the target pick, gathered once here (lane B523 review).
  local statuses = {}
  for i = 1, #(state_battlers or {}) do
    local b = state_battlers[i]
    if b.statuses then statuses[b.index] = b end
  end

  if pause and not pause() then return nil end
  local ctx = {
    actor = actor,
    actor_str = ab_state.actor_str or 30,
    actor_mag = ab_state.actor_mag or 20,
    actor_turn = actor_turn or 1,
    battle_turn = battle_turn or 1,
    commands = commands,
    cmd_by_name = cmd_by_name,
    cmd_by_id = cmd_by_id,
    enemies = enemies,
    enemy_names = enemy_names,
    has_flyer = has_flyer,
    has_armored = has_armored,
    has_stealable = has_stealable,
    allies = allies,
    ko = M.collect_ko(state_battlers),
    statuses = statuses,
    ab_state = ab_state,
    knows = (memo and memo.knows) or {},
    stealable_chest = stealable_chest,
    non_chest_count = non_chest_count,
    sole_non_chest = sole_non_chest,
    actor_steal_cmd = M.find_steal_command(commands, false),
    reserve_thief = M.find_healthy_reserve_thief(ab_state),
    skipped = {},
    chest_given_up = M.chest_wait_exhausted(memo, stealable_chest),
    urn_battle = opts ~= nil and opts.urn_battle == true,
    mod_on = opts and opts.mod_on or nil,
  }
  -- ctx.knows is memo.knows itself when the memo carries one (preview_memo shares it): learning is a fact
  -- about the party, not a turn count, so it is kept either way. Only a memo with none gets the new table.
  if memo and memo.knows == nil then memo.knows = ctx.knows end
  if pause and not pause() then return nil end
  Std.learn(ctx, actor, commands)

  -- The Auto-revive checkbox (lane B523): when on, the standard revive routine runs before the profile's
  -- own rules, so a revive never waits behind a damaging rule. The profile verb of the same name still
  -- works when the checkbox is off (the script said so explicitly); the UI shows only the boolean.
  if opts and opts.auto_revive then
    local d = Std.auto_revive(ctx)
    if d then return d end
  end

  local i = 1
  while i <= #rules do
    local r = rules[i]
    -- lane B544: where the walk goes from here is asked for as the rule is reached, before it is looked at (the
    -- index writes a rule down when a walk reaches it, also when the walk then ends on it)
    local next_i = advance(i)
    looked = looked + 1
    if r.enabled and M.matches_character(r.character, actor) then
      ctx.custom_target = nil
      local failed = when_fails(r.when, ctx, r)
      if failed == nil then
        local act = trim(r.action)
        local act_l = lower(act)

        if act_l == "fallback" then
          return { mode = "fallback", rule_id = r.id, label = "Fallback (vanilla)" }
        elseif act_l == "defend" then
          return { mode = "defend", rule_id = r.id, label = "Defend" }
        elseif act_l == "flee" then
          -- The game's own pick, with no target: Flee opens none. Without a way out the rule is passed over
          -- (the reason is noted), so the profile's next rule takes the turn.
          local cmd, how = M.find_flee_command(commands, cmd_by_id)
          if not cmd then note_skip(ctx, r.id, "no usable Flee or Smoke Bomb") end
          if cmd then
            return {
              mode = "command",
              command = cmd.id,
              parent = cmd.parent_id,
              target = nil,
              rule_id = r.id,
              label = how,
              is_flee = true,
            }
          end
        elseif act_l == "auto_revive" then
          -- The standard revive routine (lib/std.lua): Phoenix Down first, then Life at 1 MP. The battle
          -- panel's Auto-revive checkbox (opts.auto_revive) is the one switch for it (lane B523, owner:
          -- the battle panel carries a plain yes/no, default yes): off means no revive, from the implicit
          -- pre-rules run or from this verb in a profile. Without opts (a scripted decide) the verb runs.
          if opts and opts.auto_revive == false then
            note_skip(ctx, r.id, "auto-revive is off (battle panel checkbox)")
          else
            local d = Std.auto_revive(ctx)
            if d then
              d.rule_id = r.id
              return d
            end
            note_skip(ctx, r.id, "no Phoenix Down or 1-MP Life for a KO'd ally")
          end
        elseif act_l:sub(1, 9) == "swap_has:" then
          local want = trim(act:sub(10))
          -- The actor himself has it: swapping would waste the turn. Pass, and the profile's next rule
          -- (the use itself) takes it.
          local d = nil
          if cmd_by_name[lower(want)] then
            note_skip(ctx, r.id, "already has " .. want)
          else
            d = Std.swap_for(ctx, want)
          end
          if d then
            d.rule_id = r.id
            return d
          end
          note_skip(ctx, r.id, ab_state.swap_allowed and ("no reserve member known to have " .. want) or "party swap not allowed now")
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
            local tgt = M.pick_target(r.target, ctx, cmd, protect_chest, r)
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
          local cmd = M.find_command(commands, want, cmd_by_name, cmd_by_id)
          if not cmd then note_skip(ctx, r.id, tostring(want) .. " not usable") end
          if cmd then
            -- Chest guard: never use an AoE/multi-target damaging move while a chest can still be stolen from.
            local skip_aoe = protect_chest and stealable_chest ~= nil and cmd.is_multi and cmd.is_damaging and not cmd.is_steal
            if skip_aoe then note_skip(ctx, r.id, "hits several targets while a chest is unspoiled") end
            if not skip_aoe then
              local tgt = M.pick_target(r.target, ctx, cmd, protect_chest, r)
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
    local atk = M.find_command(commands, 0x3000, cmd_by_name, cmd_by_id) or M.find_command(commands, "Attack", cmd_by_name, cmd_by_id)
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
function M.decide(rules, ab_state, state_battlers, state_enemies, actor_turn, battle_turn, memo, pause, opts)
  local enemies = M.collect_enemies(ab_state, state_enemies)
  local chest = count_chest_state(enemies)
  local given_up = M.chest_wait_exhausted(memo, chest)
  last_skipped = nil
  local d = decide_inner(rules, ab_state, state_battlers, enemies, actor_turn, battle_turn, memo, pause, opts)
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
