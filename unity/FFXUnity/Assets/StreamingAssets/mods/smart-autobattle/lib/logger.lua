-- Smarter Autobattle (lane B432, API 31): JSONL battle logger, last-20 stats, and log-based suggestions.
local M = {}

local MAX_HISTORY = 20

local function json_escape(s)
  s = tostring(s or "")
  s = s:gsub("\\", "\\\\"):gsub('"', '\\"'):gsub("\n", "\\n"):gsub("\r", "\\r"):gsub("\t", "\\t")
  return '"' .. s .. '"'
end

function M.encode_json(v)
  local tv = type(v)
  if tv == "nil" then return "null" end
  if tv == "boolean" then return v and "true" or "false" end
  if tv == "number" then
    if v ~= v or v == math.huge or v == -math.huge then return "0" end
    if math.floor(v) == v then return string.format("%d", v) end
    return string.format("%.3f", v)
  end
  if tv == "string" then return json_escape(v) end
  if tv == "table" then
    local n = #v
    if n > 0 then
      local parts = {}
      for i = 1, n do parts[i] = M.encode_json(v[i]) end
      return "[" .. table.concat(parts, ",") .. "]"
    end
    local keys = {}
    for k in pairs(v) do keys[#keys + 1] = k end
    table.sort(keys, function(a, b) return tostring(a) < tostring(b) end)
    local parts = {}
    for i = 1, #keys do
      local k = keys[i]
      parts[#parts + 1] = json_escape(tostring(k)) .. ":" .. M.encode_json(v[k])
    end
    return "{" .. table.concat(parts, ",") .. "}"
  end
  return "null"
end

function M.new(store)
  store.history = store.history or {}
  store.battle_seq = store.battle_seq or 0
  local stamp = os.date("%Y%m%d-%H%M%S")
  local self = setmetatable({
    store = store,
    session_file = "logs/session-" .. stamp .. ".jsonl",
    active = nil,
  }, { __index = M })
  return self
end

function M.start_battle(self, profile, vanilla)
  self.store.battle_seq = (self.store.battle_seq or 0) + 1
  self.active = {
    id = self.store.battle_seq,
    profile = profile or "default",
    vanilla = vanilla == true,
    turns = 0,
    damage = 0,
    kills = 0,
    steals = 0,
    steal_fails = 0,
    misses = 0,
    low_hp_seen = false,
    rule_hits = {},
    enemy_alive = {},
    enemy_steals = {},
    enemy_names = {},
    enemy_flying = {},
    enemy_armored = {},
    pending_steal = nil,
    last_actor = nil,
    last_actor_name = nil,
    last_target = nil,
    last_target_name = nil,
    steal_fails_by = {},
    flyer_hits = 0,
    flyer_misses = 0,
    armored_hits = 0,
  }
end

function M.observe_enemies(self, ab_state, state_enemies)
  local b = self.active
  if not b then return end
  local now_alive = {}
  if state_enemies then
    for i = 1, #state_enemies do
      local e = state_enemies[i]
      b.enemy_names[e.index] = e.name
      if not e.dead then
        now_alive[e.index] = true
        b.enemy_alive[e.index] = true
      elseif b.enemy_alive[e.index] then
        b.enemy_alive[e.index] = false
        b.kills = b.kills + 1
      end
    end
  end
  -- Count enemy removed from battlefield mid-battle as killed.
  for idx, was in pairs(b.enemy_alive) do
    if was and not now_alive[idx] then
      b.enemy_alive[idx] = false
      b.kills = b.kills + 1
    end
  end
  if ab_state and ab_state.enemies then
    for i = 1, #ab_state.enemies do
      local ae = ab_state.enemies[i]
      if ae.flying then b.enemy_flying[ae.index] = true end
      if ae.armored then b.enemy_armored[ae.index] = true end
      local prev = b.enemy_steals[ae.index] or 0
      local cur = ae.steal_count or 0
      if cur > prev then
        b.steals = b.steals + (cur - prev)
        b.enemy_steals[ae.index] = cur
        if b.pending_steal and b.pending_steal.target == ae.index then
          b.pending_steal.succeeded = true
        end
      end
    end
  end
  -- Check if any party member dropped below 35% HP.
  if ffxu and ffxu.state and ffxu.state.battlers then
    for i = 1, #ffxu.state.battlers do
      local m = ffxu.state.battlers[i]
      if not m.enemy and not m.dead and m.hp and m.max_hp and m.max_hp > 0 then
        if (m.hp * 100 / m.max_hp) < 35 then b.low_hp_seen = true end
      end
    end
  end
end

local function flush_pending_steal(b)
  if not b or not b.pending_steal then return end
  if not b.pending_steal.succeeded then
    b.steal_fails = b.steal_fails + 1
    local key = (b.pending_steal.actor_name or "?") .. " on " .. (b.pending_steal.target_name or "?")
    b.steal_fails_by[key] = (b.steal_fails_by[key] or 0) + 1
  end
  b.pending_steal = nil
end

function M.record_turn(self, info)
  local b = self.active
  if not b then return end
  flush_pending_steal(b)
  b.turns = b.turns + 1
  local rid = info.rule or "fallback"
  b.rule_hits[rid] = (b.rule_hits[rid] or 0) + 1
  b.last_actor = info.actor
  b.last_actor_name = info.actor_name
  b.last_target = info.target
  b.last_target_name = info.target_name
  if info.is_steal and info.target then
    b.pending_steal = {
      actor_name = info.actor_name,
      target = info.target,
      target_name = info.target_name,
      succeeded = false,
    }
  end
  if ffxu and ffxu.files and ffxu.files.append then
    ffxu.files.append(self.session_file, M.encode_json({
      type = "turn",
      battle = b.id,
      turn = b.turns,
      actor = info.actor,
      actor_name = info.actor_name or "",
      command = info.command or "",
      target = info.target,
      target_name = info.target_name or "",
      rule = rid,
      mode = info.mode or "command",
      vanilla = b.vanilla,
    }))
  end
end

function M.record_damage(self, who, amount, kind)
  local b = self.active
  if not b then return end
  if who >= 20 then
    if kind == "hp" or kind == "overkill" then
      b.damage = b.damage + (amount or 0)
      if b.last_actor == 4 and b.enemy_flying[who] then b.flyer_hits = b.flyer_hits + 1 end
      if b.last_actor == 2 and b.enemy_armored[who] then b.armored_hits = b.armored_hits + 1 end
    elseif kind == "miss" then
      b.misses = b.misses + 1
      if b.last_actor == 4 and b.enemy_flying[who] then b.flyer_misses = b.flyer_misses + 1 end
    end
  end
end

function M.finish_battle(self, duration_s, result)
  local b = self.active
  if not b then return nil end
  flush_pending_steal(b)
  self.active = nil
  if b.turns == 0 and b.damage == 0 and b.kills == 0 then return nil end
  local summary = {
    type = "battle",
    battle = b.id,
    profile = b.profile,
    vanilla = b.vanilla,
    result = result or "won",
    duration_s = math.floor((duration_s or 0) * 10 + 0.5) / 10,
    turns = b.turns,
    damage = b.damage,
    kills = b.kills,
    steals = b.steals,
    steal_fails = b.steal_fails,
    misses = b.misses,
    low_hp = b.low_hp_seen,
    flyer_hits = b.flyer_hits,
    flyer_misses = b.flyer_misses,
    armored_hits = b.armored_hits,
    steal_fails_by = b.steal_fails_by,
  }
  if ffxu and ffxu.files and ffxu.files.append then
    ffxu.files.append(self.session_file, M.encode_json(summary))
  end
  local h = self.store.history
  h[#h + 1] = summary
  while #h > MAX_HISTORY do table.remove(h, 1) end
  return summary
end

function M.stats(self)
  local h = self.store.history or {}
  local s = {
    battles = #h, won = 0, fled = 0, lost = 0,
    turns = 0, damage = 0, kills = 0, steals = 0, steal_fails = 0, misses = 0,
    low_hp_battles = 0, flyer_hits = 0, flyer_misses = 0, armored_hits = 0,
    steal_fails_by = {},
  }
  for i = 1, #h do
    local e = h[i]
    if e.result == "won" then s.won = s.won + 1
    elseif e.result == "fled" then s.fled = s.fled + 1
    else s.lost = s.lost + 1 end
    s.turns = s.turns + (e.turns or 0)
    s.damage = s.damage + (e.damage or 0)
    s.kills = s.kills + (e.kills or 0)
    s.steals = s.steals + (e.steals or 0)
    s.steal_fails = s.steal_fails + (e.steal_fails or 0)
    s.misses = s.misses + (e.misses or 0)
    if e.low_hp then s.low_hp_battles = s.low_hp_battles + 1 end
    s.flyer_hits = s.flyer_hits + (e.flyer_hits or 0)
    s.flyer_misses = s.flyer_misses + (e.flyer_misses or 0)
    s.armored_hits = s.armored_hits + (e.armored_hits or 0)
    if e.steal_fails_by then
      for k, v in pairs(e.steal_fails_by) do
        s.steal_fails_by[k] = (s.steal_fails_by[k] or 0) + v
      end
    end
  end
  return s
end

-- Simple log-driven suggestions (shown to user, never applied unasked).
function M.suggestions(self)
  local s = M.stats(self)
  local out = {}
  for k, n in pairs(s.steal_fails_by) do
    if n >= 3 then
      out[#out + 1] = {
        id = "steal_fail_" .. k,
        text = string.format("%s failed %d times — consider disabling Steal/Mug for this foe", k, n),
      }
    end
  end
  if s.flyer_hits > 0 then
    out[#out + 1] = {
      id = "wakka_flyers",
      text = string.format("Wakka hit flyers %d time(s) (%d miss(es))", s.flyer_hits, s.flyer_misses),
    }
  end
  if s.armored_hits > 0 then
    out[#out + 1] = {
      id = "auron_armored",
      text = string.format("Auron hit armored fiends %d time(s)", s.armored_hits),
    }
  end
  if s.low_hp_battles >= 2 then
    out[#out + 1] = {
      id = "add_heal_rule",
      text = string.format("Party dropped below 35%% HP in %d battles — consider adding a Cure/Potion rule", s.low_hp_battles),
      preset = { enabled = true, id = "heal_potion", character = "any", when = "ally_hp_below:35 + cmd_available:Potion", action = "cmd:Potion", target = "ally_lowest_hp" },
    }
  end
  if #out == 0 then
    out[#out + 1] = {
      id = "none",
      text = s.battles == 0
        and "Fight battles with F4 on to gather observations."
        or string.format("Observed %d battle(s), %d turns, %d steals — no issues spotted.", s.battles, s.turns, s.steals),
    }
  end
  return out
end

return M
