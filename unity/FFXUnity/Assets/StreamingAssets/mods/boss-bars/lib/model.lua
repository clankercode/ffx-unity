-- Pure battle state machine for boss-bars (boss latch, co-bosses, R7 threat,
-- helpers, form transitions, kills/overkills, enemy OD hold, fiend plates, and
-- HP visibility rule). Zero dependency on ffxu globals so EditMode tests can
-- exercise it directly.

local cat = require("lib.catalog")

local M = {}
M.MAX_BOSSES = 4
M.MAX_HELPERS = 4
M.LEAD = 1.25
M.HOLD_MS = 6000
M.JOINT_SAFETY_MS = 90000
M.LATE_DMG_WINDOW_MS = 600

function M.new()
  return {
    battle = 0,
    scene = 0,
    open = false,
    inside_sin = false,
    main = nil,
    co = {},
    helpers = {},
    primary = 1,
    primary_since = 0,
    row = {},
    threat = {},
    dmg_accum = {},
    dmg_accum_at = {},
    overkill_seen = {},
    overkill_seen_at = {},
    joint_until = -1e18,
    od_held = {},
    fiends = {},
    fiend_seen = {},
    events = {},
  }
end

local function clone_bar(b)
  return {
    slot = b.slot,
    monster_id = b.monster_id,
    name = b.name,
    hp = b.hp,
    max_hp = b.max_hp,
    stage = b.stage,
    stages = b.stages,
    present = b.present,
    revealed = b.revealed,
    targeted = b.targeted,
    scene = b.scene,
    kill_seq = b.kill_seq,
    kill_shown = b.kill_shown,
    kill_overkill = b.kill_overkill,
  }
end

function M.battle_start(st, scene, now_ms)
  st.battle = st.battle + 1
  st.scene = scene or 0
  st.open = true
  st.inside_sin = false
  st.main = nil
  st.co = {}
  st.helpers = {}
  st.primary = 1
  st.primary_since = now_ms or 0
  st.row = {}
  st.threat = {}
  st.dmg_accum = {}
  st.dmg_accum_at = {}
  st.overkill_seen = {}
  st.overkill_seen_at = {}
  st.joint_until = -1e18
  st.od_held = {}
  st.fiends = {}
  st.fiend_seen = {}
  st.events = {}
  st._by_slot = {}
  st._active_slots = {}
end

function M.battle_end(st)
  st.open = false
  st.joint_until = -1e18
end

function M.drop(st)
  st.open = false
  st.scene = 0
  st.inside_sin = false
  st.main = nil
  st.co = {}
  st.helpers = {}
  st.primary = 1
  st.row = {}
  st.threat = {}
  st.dmg_accum = {}
  st.dmg_accum_at = {}
  st.overkill_seen = {}
  st.overkill_seen_at = {}
  st.joint_until = -1e18
  st.od_held = {}
  st.fiends = {}
  st.fiend_seen = {}
  st.events = {}
  st._by_slot = {}
  st._active_slots = {}
end

function M.is_hp_visible(hp_visibility, revealed)
  if hp_visibility == "sensor" then
    return revealed == true
  end
  return true
end

function M.note_action(st, cmd, now_ms)
  if not st.open then return end
  if cat.is_joint_cmd(cmd) then
    st.joint_until = (now_ms or 0) + M.JOINT_SAFETY_MS
  else
    st.joint_until = -1e18
  end
end

function M.note_turn_start(st)
  st.joint_until = -1e18
end

local function boss_at(st, idx)
  if idx == 1 then return st.main end
  return st.co[idx - 1]
end

local function boss_count(st)
  return st.main and (1 + #st.co) or 0
end

local function is_boss_slot(st, slot)
  if st.main and st.main.slot == slot then return true end
  for i = 1, #st.co do
    if st.co[i].slot == slot then return true end
  end
  return false
end

local function is_helper_slot(st, slot)
  for i = 1, #st.helpers do
    if st.helpers[i].slot == slot then return true end
  end
  return false
end

-- Record an overkill word/flag cue (from ffxu.on("damage", who, 0, "overkill"))
function M.note_overkill(st, target_slot, now_ms)
  if not st.open or not target_slot then return end
  st.overkill_seen[target_slot] = true
  st.overkill_seen_at[target_slot] = now_ms
end

-- Record a damage event (from ffxu.on("damage", ...))
function M.note_damage(st, target_slot, amount, attacker_slot, target_enemy, now_ms)
  if not st.open or not amount or amount <= 0 then return end
  if target_enemy then
    st.dmg_accum[target_slot] = (st.dmg_accum[target_slot] or 0) + amount
    st.dmg_accum_at[target_slot] = now_ms
  elseif attacker_slot and attacker_slot >= 20 and attacker_slot <= 27 then
    -- Enemy hit the party -> R7 threat score
    local joint = (now_ms or 0) < st.joint_until
    if joint and st.main and is_boss_slot(st, attacker_slot) then
      local living = 0
      local n = boss_count(st)
      for i = 1, n do
        local b = boss_at(st, i)
        if b and b.present and b.hp > 0 then living = living + 1 end
      end
      if living > 0 then
        local share = amount / living
        for i = 1, n do
          local b = boss_at(st, i)
          if b and b.present and b.hp > 0 then
            st.threat[b.slot] = (st.threat[b.slot] or 0) + share
          end
        end
        return
      end
    end
    st.threat[attacker_slot] = (st.threat[attacker_slot] or 0) + amount
  end
end

local function has_pagoda(enemies)
  for i = 1, #enemies do
    if cat.is_pagoda(enemies[i].monster_id) then return true end
  end
  return false
end

local function co_candidate(a, inside_sin)
  return (a.max_hp or 0) > 1
    and not cat.is_pagoda(a.monster_id)
    and cat.rank(a.monster_id, inside_sin) == 1
end

local function pick_main(enemies, inside_sin)
  local best_idx, best_rank = nil, 9999
  for i = 1, #enemies do
    local a = enemies[i]
    if (a.max_hp or 0) > 1 and not cat.is_pagoda(a.monster_id) then
      local r = cat.rank(a.monster_id, inside_sin)
      if r then
        if not best_idx or r < best_rank then
          best_idx, best_rank = i, r
        elseif r == best_rank then
          local b = enemies[best_idx]
          local at = a.targetable == true
          local bt = b.targetable == true
          if (at ~= bt and at) or (at == bt and a.slot < b.slot) then
            best_idx = i
          end
        end
      end
    end
  end
  return best_idx
end

local function make_bar(a, scene, is_main)
  local stages = is_main and cat.stages(a.monster_id) or 0
  return {
    slot = a.slot,
    monster_id = a.monster_id,
    name = cat.bar_name(a.monster_id, a.name),
    hp = math.max(0, a.hp or 0),
    max_hp = a.max_hp or 0,
    stage = 1,
    stages = stages,
    present = true,
    revealed = a.revealed == true,
    targeted = a.targeted == true,
    scene = scene,
    kill_seq = 0,
    kill_shown = 0, kill_hp = 0,
    kill_overkill = false,
    kill_from_dmg = false,
  }
end

local function expire_slot_cues(st, slot, now_ms)
  if not now_ms then return end
  local da = st.dmg_accum_at[slot]
  if da and (now_ms - da) > M.LATE_DMG_WINDOW_MS then
    st.dmg_accum[slot] = 0
    st.dmg_accum_at[slot] = nil
  end
  local oa = st.overkill_seen_at[slot]
  if oa and (now_ms - oa) > M.LATE_DMG_WINDOW_MS then
    st.overkill_seen[slot] = nil
    st.overkill_seen_at[slot] = nil
  end
end

local function absorb_pending_hit_dmg(st, rec, slot, now_ms)
  local dealt = st.dmg_accum[slot] or 0
  if dealt <= 0 then return end
  local rem = rec.pending_hit_rem or 0
  if rem > 0 and (not now_ms or not rec.pending_hit_at or (now_ms - rec.pending_hit_at) <= M.LATE_DMG_WINDOW_MS) then
    if dealt <= rem then
      rec.pending_hit_rem = rem - dealt
      st.dmg_accum[slot] = 0
      st.dmg_accum_at[slot] = nil
    else
      st.dmg_accum[slot] = dealt - rem
      rec.pending_hit_rem = 0
    end
  elseif rem > 0 then
    rec.pending_hit_rem = 0
  end
end

--- B580: the number a kill shows. A boss's overkill shows the whole blow (B338: the damage dealt when it is
--- larger than the HP the bar had). A part chip (a helper of a multi-part boss) stands for one part: an
--- all-enemies blow is the boss's number, not the part's, so a part never shows more HP than it had.
function M.kill_shown_value(role_tag, dealt, hp_before)
  if role_tag == "helper" then return hp_before end
  return (dealt >= hp_before) and dealt or hp_before
end


local function emit_late_kill_update(st, rec, slot, role_tag, ok_now, revealed, now_ms)
  expire_slot_cues(st, slot, now_ms)
  local dealt = st.dmg_accum[slot] or 0
  if dealt <= 0 and not (ok_now and not rec.kill_overkill) then return false end
  st.dmg_accum[slot] = 0
  st.dmg_accum_at[slot] = nil
  st.overkill_seen[slot] = nil
  st.overkill_seen_at[slot] = nil
  local upgraded = false
  if dealt > 0 then
    if not rec.kill_from_dmg then
      rec.kill_from_dmg = true
      if dealt > (rec.kill_shown or 0) then
        rec.kill_shown = dealt
        upgraded = true
      end
    else
      rec.kill_shown = (rec.kill_shown or 0) + dealt
      upgraded = true
    end
    -- B580: a part chip's number stays the HP the part had (see M.kill_shown_value)
    if role_tag == "helper" then rec.kill_shown = rec.kill_hp or rec.kill_shown end
  end
  if ok_now and not rec.kill_overkill then
    rec.kill_overkill = true
    upgraded = true
  end
  if not upgraded then return false end
  st.events[#st.events + 1] = {
    type = rec.kill_overkill and "overkill" or "kill",
    role = role_tag,
    slot = slot,
    value = rec.kill_shown or 0,
    revealed = revealed,
    promote = true,
  }
  return true
end

local function observe_bar(st, bar, by_slot, is_main, role_tag, now_ms)
  expire_slot_cues(st, bar.slot, now_ms)
  local a = by_slot[bar.slot]
  if not a then
    local dealt = st.dmg_accum[bar.slot] or 0
    local ok_seen = st.overkill_seen[bar.slot] == true
    -- A killed boss/co-boss/helper can leave STAT_INBATTLE (+0xdc8 = 0) on the same tick its HP hits 0:
    -- when damage or an overkill cue landed on this live slot, finish the kill and float its damage.
    if bar.hp > 0 and (dealt > 0 or ok_seen) then
      st.dmg_accum[bar.slot] = 0
      st.dmg_accum_at[bar.slot] = nil
      st.overkill_seen[bar.slot] = nil
      st.overkill_seen_at[bar.slot] = nil
      bar.pending_hit_rem = 0
      local shown = M.kill_shown_value(role_tag, dealt, bar.hp)
      bar.kill_hp = bar.hp
      bar.hp = 0
      bar.present = false
      bar.targeted = false
      bar.kill_seq = bar.kill_seq + 1
      bar.kill_shown = shown
      bar.kill_overkill = ok_seen
      bar.kill_from_dmg = dealt > 0
      st.events[#st.events + 1] = {
        type = ok_seen and "overkill" or "kill",
        role = role_tag,
        slot = bar.slot,
        value = shown,
        revealed = bar.revealed,
      }
      return true
    end
    -- Late overkill or late g_BtlNumbers damage arriving after a vanished kill updates the live float in place.
    if bar.hp <= 0 and bar.kill_seq > 0 then
      if emit_late_kill_update(st, bar, bar.slot, role_tag, ok_seen, bar.revealed, now_ms) then
        return true
      end
    end
    if bar.present then
      bar.present = false
      bar.targeted = false
      return true
    end
    return false
  end

  local hp = math.max(0, a.hp or 0)
  local max_hp = bar.max_hp
  local stage = bar.stage
  local stages = bar.stages
  local new_max = false
  if (a.max_hp or 0) > 1 and a.max_hp ~= bar.max_hp then
    max_hp = a.max_hp
    new_max = true
    if is_main then
      stage = stage + 1
      if stages > 0 and stage > stages then stages = stage end
    end
  end

  if hp == bar.hp and hp > 0 and not new_max then
    absorb_pending_hit_dmg(st, bar, bar.slot, now_ms)
  end

  local revealed = a.revealed == true
  local targeted = a.targeted == true
  local ok_seen = st.overkill_seen[bar.slot] == true
  local ok_now = (a.overkill == true) or ok_seen
  local pending_dealt = st.dmg_accum[bar.slot] or 0
  local late_update = bar.hp <= 0 and hp <= 0 and bar.kill_seq > 0
    and ((not bar.kill_overkill and ok_now) or pending_dealt > 0)
  local changed = (hp ~= bar.hp) or (max_hp ~= bar.max_hp) or (not bar.present)
    or (stage ~= bar.stage) or (revealed ~= bar.revealed) or (targeted ~= bar.targeted)
    or late_update

  if not changed then return false end

  local prev_hp = bar.hp
  local dealt = st.dmg_accum[bar.slot] or 0
  if hp ~= bar.hp or max_hp ~= bar.max_hp then
    st.dmg_accum[bar.slot] = 0
    st.dmg_accum_at[bar.slot] = nil
  end
  if ok_seen and not late_update then
    st.overkill_seen[bar.slot] = nil
    st.overkill_seen_at[bar.slot] = nil
  end

  local new_max_kills = new_max and (is_main or cat.is_pagoda(bar.monster_id))
  local killed = prev_hp > 0 and (hp <= 0 or (new_max_kills and (dealt > 0 or ok_now)))

  if killed then
    bar.pending_hit_rem = 0
    local shown = M.kill_shown_value(role_tag, dealt, prev_hp)
    bar.kill_hp = prev_hp
    bar.kill_seq = bar.kill_seq + 1
    bar.kill_shown = shown
    bar.kill_overkill = ok_now
    bar.kill_from_dmg = dealt > 0
    st.events[#st.events + 1] = {
      type = bar.kill_overkill and "overkill" or "kill",
      role = role_tag,
      slot = bar.slot,
      value = shown,
      revealed = revealed or bar.revealed,
    }
  elseif late_update then
    emit_late_kill_update(st, bar, bar.slot, role_tag, ok_now, revealed or bar.revealed, now_ms)
  elseif not new_max then
    local delta = hp - prev_hp
    if delta < 0 then
      local mag = -delta
      if dealt > mag then mag = dealt end
      if dealt <= 0 then
        bar.pending_hit_rem = (bar.pending_hit_rem or 0) + mag
        bar.pending_hit_at = now_ms
      else
        bar.pending_hit_rem = 0
      end
      st.events[#st.events + 1] = {
        type = "hit",
        role = role_tag,
        slot = bar.slot,
        value = mag,
        revealed = revealed or bar.revealed,
      }
    elseif delta > 0 then
      bar.pending_hit_rem = 0
      st.events[#st.events + 1] = {
        type = "heal",
        role = role_tag,
        slot = bar.slot,
        value = delta,
        revealed = revealed or bar.revealed,
      }
    end
  end

  if is_main and stage > bar.stage then
    st.events[#st.events + 1] = {
      type = "phase",
      slot = bar.slot,
      from_stage = bar.stage,
      to_stage = stage,
      stages = stages,
      to_final = (stages > 1 and stage >= stages),
    }
  end

  bar.hp = hp
  bar.max_hp = max_hp
  bar.stage = stage
  bar.stages = stages
  bar.present = true
  bar.revealed = revealed
  bar.targeted = targeted
  return true
end

local function step_primary(st, now_ms)
  if not st.main or #st.co == 0 then return false end
  local n = boss_count(st)
  if st.primary > n then st.primary = 1 end
  local top = nil
  for i = 1, n do
    local b = boss_at(st, i)
    if b and b.present and b.hp > 0 then
      local s = st.threat[b.slot] or 0
      if not top or s > (st.threat[boss_at(st, top).slot] or 0) then
        top = i
      end
    end
  end
  if not top then return false end
  local cur = boss_at(st, st.primary)
  local was = st.primary
  if not (cur and cur.present and cur.hp > 0) then
    st.primary = top
    st.primary_since = now_ms or 0
  else
    local cur_score = st.threat[cur.slot] or 0
    local top_score = st.threat[boss_at(st, top).slot] or 0
    if top ~= st.primary and top_score > cur_score * M.LEAD and ((now_ms or 0) - st.primary_since) >= M.HOLD_MS then
      st.primary = top
      st.primary_since = now_ms or 0
    end
  end
  if st.primary ~= was then
    for i = 1, #st.row do
      if st.row[i] == st.primary then
        st.row[i] = was
        break
      end
    end
    st.events[#st.events + 1] = { type = "primary_swap", from = was, to = st.primary }
    return true
  end
  return false
end

local function update_od(st, enemies)
  local changed = false
  for i = 1, #enemies do
    local a = enemies[i]
    local cur = st.od_held[a.slot]
    -- review B429: the gauge belongs to the monster, not the slot. When another monster takes a slot (a wave, a
    -- replacement), the last one's shown gauge is dropped: the new one waits for the game's own bar like any other
    if cur and cur.mid ~= a.monster_id then
      st.od_held[a.slot] = nil
      cur = nil
      changed = true
    end
    local charge = a.od or 0
    local max_od = a.od_max or 0
    -- lane B429: the game's limit-bar flag drops during summons, aeon attacks and aeon overdrives; a gauge the bars
    -- have shown stays open (and keeps filling) while its owner lives, so it follows the bars' visibility
    local alive = (a.hp or 0) > 0
    local shown = max_od >= 1 and alive and (a.od_shown == true or (cur ~= nil and cur.has))
    if shown then
      local full = charge >= max_od
      if not cur then
        st.od_held[a.slot] = { has = true, mid = a.monster_id, charge = charge, max = max_od, full = full, open = true }
        changed = true
      elseif not cur.has or cur.charge ~= charge or cur.max ~= max_od or cur.full ~= full or not cur.open then
        cur.has = true
        cur.charge = charge
        cur.max = max_od
        cur.full = full
        cur.open = true
        changed = true
      end
    elseif cur and cur.has then
      if alive and max_od == 0 and not a.od_shown then
        if cur.open then
          cur.open = false
          changed = true
        end
      end
    end
  end
  return changed
end

-- enemies: array of { slot, monster_id, name, hp, max_hp, revealed, targetable, targeted, overkill, od, od_max, od_shown, on_screen }
function M.update(st, enemies, now_ms)
  local ev = st.events
  for i = #ev, 1, -1 do ev[i] = nil end
  if not st.open then return false end

  local by_slot = st._by_slot
  if not by_slot then by_slot = {}; st._by_slot = by_slot end
  for k in pairs(by_slot) do by_slot[k] = nil end
  for i = 1, #enemies do
    by_slot[enemies[i].slot] = enemies[i]
  end

  local changed = false
  if not st.main then
    local sin = has_pagoda(enemies)
    local m_idx = pick_main(enemies, sin)
    if m_idx then
      st.inside_sin = sin
      local m = enemies[m_idx]
      st.main = make_bar(m, st.scene, true)
      local lead1 = cat.rank(m.monster_id, sin) == 1
      local co, helpers = {}, {}
      for i = 1, #enemies do
        if i ~= m_idx then
          local h = enemies[i]
          if (h.max_hp or 0) > 1 and cat.listed(h.monster_id, sin) then
            if lead1 and co_candidate(h, sin) then
              if h.targetable and #co < (M.MAX_BOSSES - 1) then
                co[#co + 1] = make_bar(h, st.scene, false)
              end
            else
              helpers[#helpers + 1] = make_bar(h, st.scene, false)
            end
          end
        end
      end
      table.sort(co, function(x, y) return x.slot < y.slot end)
      table.sort(helpers, function(x, y)
        local rx = cat.rank(x.monster_id, sin) or 99
        local ry = cat.rank(y.monster_id, sin) or 99
        if rx ~= ry then return rx < ry end
        return x.slot < y.slot
      end)
      while #helpers > M.MAX_HELPERS do table.remove(helpers) end
      st.co = co
      st.helpers = helpers
      st.dmg_accum = {}
      st.dmg_accum_at = {}
      st.overkill_seen = {}
      st.overkill_seen_at = {}
      st.primary = 1
      st.primary_since = now_ms or 0
      st.row = {}
      for i = 1, #co do st.row[i] = i + 1 end
      changed = true
    end
  else
    if observe_bar(st, st.main, by_slot, true, "main", now_ms) then changed = true end
    for i = 1, #st.co do
      if observe_bar(st, st.co[i], by_slot, false, "co", now_ms) then changed = true end
    end
    -- Late-joining rank-1 co-boss (Anima summoned by Seymour)
    if cat.rank(st.main.monster_id, st.inside_sin) == 1 and #st.co < (M.MAX_BOSSES - 1) then
      for i = 1, #enemies do
        local a = enemies[i]
        if a.targetable and (a.hp or 0) > 0 and co_candidate(a, st.inside_sin)
            and not is_boss_slot(st, a.slot) and not is_helper_slot(st, a.slot) then
          st.co[#st.co + 1] = make_bar(a, st.scene, false)
          table.sort(st.co, function(x, y) return x.slot < y.slot end)
          local added = 1
          for k = 1, #st.co do if st.co[k].slot == a.slot then added = k + 1 break end end
          if st.primary >= added then st.primary = st.primary + 1 end
          for k = 1, #st.row do if st.row[k] >= added then st.row[k] = st.row[k] + 1 end end
          st.row[#st.row + 1] = added
          changed = true
          if #st.co >= (M.MAX_BOSSES - 1) then break end
        end
      end
    end
    for i = 1, #st.helpers do
      if observe_bar(st, st.helpers[i], by_slot, false, "helper", now_ms) then changed = true end
    end
  end

  if step_primary(st, now_ms) then changed = true end
  if update_od(st, enemies) then changed = true end

  -- Fiends: ordinary enemies (not latched boss/co/helper, not listed boss/pagoda)
  local active_slots = st._active_slots
  if not active_slots then active_slots = {}; st._active_slots = active_slots end
  for k in pairs(active_slots) do active_slots[k] = nil end
  for i = 1, #enemies do
    local a = enemies[i]
    local is_boss_actor = is_boss_slot(st, a.slot) or is_helper_slot(st, a.slot)
      or cat.is_pagoda(a.monster_id) or cat.listed(a.monster_id, st.inside_sin)
    if not is_boss_actor and (a.max_hp or 0) > 0 then
      expire_slot_cues(st, a.slot, now_ms)
      local prev = st.fiends[a.slot]
      -- Enemies in battlers are already filtered by !NotTarget (stat_cursor != 0);
      -- do not gate live on a.targetable, which turns false whenever the player opens a party-only target menu (Cure/Potion).
      local live = (a.hp or 0) > 0 and not (a.dead == true)
      if live then
        active_slots[a.slot] = true
        local respawned = prev ~= nil and (not prev.live or prev.monster_id ~= a.monster_id)
        if respawned then
          st.dmg_accum[a.slot] = 0
          st.dmg_accum_at[a.slot] = nil
          st.overkill_seen[a.slot] = nil
          st.overkill_seen_at[a.slot] = nil
          st.fiend_seen[a.slot] = { last_hp = a.hp, seen = a.targeted == true }
          prev.kill_seq = 0
          prev.kill_shown = 0
          prev.kill_overkill = false
          prev.kill_from_dmg = false
          prev.pending_kill_hp = nil
          prev.vanished_at = nil
          prev.pending_hit_rem = 0
          prev.pending_hit_at = nil
          prev.wave_gen = (prev.wave_gen or 0) + 1
        end
        local seen = st.fiend_seen[a.slot]
        if not seen then
          seen = { last_hp = a.hp, seen = false }
          st.fiend_seen[a.slot] = seen
        end
        if a.targeted or (seen.last_hp and a.hp < seen.last_hp) then
          seen.seen = true
        end
        seen.last_hp = a.hp

        if prev and prev.monster_id == a.monster_id and prev.live then
          if a.hp == prev.hp then
            absorb_pending_hit_dmg(st, prev, a.slot, now_ms)
          end
          local dealt = st.dmg_accum[a.slot] or 0
          if a.hp ~= prev.hp then
            st.dmg_accum[a.slot] = 0
            st.dmg_accum_at[a.slot] = nil
          end
          local delta = a.hp - prev.hp
          if delta < 0 then
            local mag = -delta
            if dealt > mag then mag = dealt end
            if dealt <= 0 then
              prev.pending_hit_rem = (prev.pending_hit_rem or 0) + mag
              prev.pending_hit_at = now_ms
            else
              prev.pending_hit_rem = 0
            end
            st.events[#st.events + 1] = { type = "hit", role = "fiend", slot = a.slot, value = mag, revealed = a.revealed == true }
          elseif delta > 0 then
            prev.pending_hit_rem = 0
            st.events[#st.events + 1] = { type = "heal", role = "fiend", slot = a.slot, value = delta, revealed = a.revealed == true }
          end
        end
        local name = a.name or ""
        local rev = a.revealed == true
        local targ = a.targeted == true
        local on_scr = a.on_screen == true
        if prev then
          if prev.monster_id ~= a.monster_id or prev.name ~= name or prev.hp ~= a.hp
              or prev.max_hp ~= a.max_hp or not prev.live or prev.revealed ~= rev
              or prev.targeted ~= targ or prev.on_screen ~= on_scr or prev.seen ~= seen.seen then
            prev.monster_id = a.monster_id
            prev.name = name
            prev.hp = a.hp
            prev.max_hp = a.max_hp
            prev.live = true
            prev.revealed = rev
            prev.targeted = targ
            prev.on_screen = on_scr
            prev.seen = seen.seen
            changed = true
          end
        else
          st.fiends[a.slot] = {
            slot = a.slot,
            monster_id = a.monster_id,
            name = name,
            hp = a.hp,
            max_hp = a.max_hp,
            live = true,
            revealed = rev,
            targeted = targ,
            on_screen = on_scr,
            seen = seen.seen,
            wave_gen = 1,
          }
          changed = true
        end
      elseif prev and prev.live and prev.monster_id == a.monster_id then
        local dealt = st.dmg_accum[a.slot] or 0
        st.dmg_accum[a.slot] = 0
        st.dmg_accum_at[a.slot] = nil
        local ok_now = (a.overkill == true) or (st.overkill_seen[a.slot] == true)
        st.overkill_seen[a.slot] = nil
        st.overkill_seen_at[a.slot] = nil
        prev.pending_hit_rem = 0
        local killed = (a.hp or 0) <= 0
        if killed then
          local shown = (dealt >= prev.hp) and dealt or prev.hp
          prev.kill_seq = (prev.kill_seq or 0) + 1
          prev.kill_shown = shown
          prev.kill_overkill = ok_now
          prev.kill_from_dmg = dealt > 0
          prev.pending_kill_hp = nil
          st.events[#st.events + 1] = {
            type = ok_now and "overkill" or "kill",
            role = "fiend",
            slot = a.slot,
            value = shown,
            revealed = (a.revealed == true) or prev.revealed,
          }
        end
        prev.hp = 0
        prev.live = false
        prev.targeted = false
        changed = true
      elseif prev and not prev.live and prev.monster_id == a.monster_id and (prev.kill_seq or 0) > 0 then
        local ok_now = (a.overkill == true) or (st.overkill_seen[a.slot] == true)
        if emit_late_kill_update(st, prev, a.slot, "fiend", ok_now, (a.revealed == true) or prev.revealed, now_ms) then
          changed = true
        end
      end
    end
  end

  -- Mark any vanished fiends as non-live: only emit a kill float when damage or an overkill cue actually landed
  -- (so escapes, Bribe, Ejection, Petrify-shatter, and scripted despawns such as Sinscales never emit phantom floats),
  -- while preserving pending_kill_hp for up to LATE_DMG_WINDOW_MS in case g_BtlNumbers arrives 1-3 ticks late.
  for slot, f in pairs(st.fiends) do
    expire_slot_cues(st, slot, now_ms)
    if f.live and not active_slots[slot] then
      local dealt = st.dmg_accum[slot] or 0
      local ok_seen = st.overkill_seen[slot] == true
      f.pending_hit_rem = 0
      if dealt > 0 or ok_seen then
        st.dmg_accum[slot] = 0
        st.dmg_accum_at[slot] = nil
        st.overkill_seen[slot] = nil
        st.overkill_seen_at[slot] = nil
        local shown = (dealt >= f.hp) and dealt or f.hp
        if shown > 0 then
          f.kill_seq = (f.kill_seq or 0) + 1
          f.kill_shown = shown
          f.kill_overkill = ok_seen
          f.kill_from_dmg = dealt > 0
          f.pending_kill_hp = nil
          st.events[#st.events + 1] = {
            type = ok_seen and "overkill" or "kill",
            role = "fiend",
            slot = slot,
            value = shown,
            revealed = f.revealed,
          }
        end
      else
        f.pending_kill_hp = f.hp
        f.vanished_at = now_ms
      end
      f.hp = 0
      f.live = false
      f.targeted = false
      changed = true
    elseif not f.live and (f.kill_seq or 0) > 0 then
      local ok_seen = st.overkill_seen[slot] == true
      if emit_late_kill_update(st, f, slot, "fiend", ok_seen, f.revealed, now_ms) then
        changed = true
      end
    elseif not f.live and f.pending_kill_hp and f.pending_kill_hp > 0 then
      if now_ms and f.vanished_at and (now_ms - f.vanished_at) > M.LATE_DMG_WINDOW_MS then
        f.pending_kill_hp = nil
        f.vanished_at = nil
      else
        local dealt = st.dmg_accum[slot] or 0
        local ok_seen = st.overkill_seen[slot] == true
        if dealt > 0 or ok_seen then
          st.dmg_accum[slot] = 0
          st.dmg_accum_at[slot] = nil
          st.overkill_seen[slot] = nil
          st.overkill_seen_at[slot] = nil
          local shown = (dealt >= f.pending_kill_hp) and dealt or f.pending_kill_hp
          f.pending_kill_hp = nil
          f.vanished_at = nil
          f.kill_seq = (f.kill_seq or 0) + 1
          f.kill_shown = shown
          f.kill_overkill = ok_seen
          f.kill_from_dmg = dealt > 0
          st.events[#st.events + 1] = {
            type = ok_seen and "overkill" or "kill",
            role = "fiend",
            slot = slot,
            value = shown,
            revealed = f.revealed,
          }
          changed = true
        end
      end
    end
  end

  return changed
end

function M.ending(st)
  if not st.open then return true end
  if not st.main then return true end
  if st.main.hp > 0 then return false end
  if st.main.stages > 1 and st.main.stage < st.main.stages then return false end
  for i = 1, #st.co do
    if st.co[i].present and st.co[i].hp > 0 then return false end
  end
  for i = 1, #st.helpers do
    local h = st.helpers[i]
    if h.present and h.hp > 0 and not cat.is_pagoda(h.monster_id) then return false end
  end
  return true
end

function M.bosses(st)
  if not st.main then return {} end
  local out = { st.main }
  for i = 1, #st.co do out[#out + 1] = st.co[i] end
  return out
end

function M.lead(st)
  return boss_at(st, st.primary)
end

function M.od_for(st, slot)
  return st.od_held[slot]
end

return M
