-- Magic Urn helper (FFXU's own Lua mod, API 46): in a Magic Urn battle, registers a gold RIGHT badge in the shared
-- over-head badge row above the one urn that is not the trap, following its head (the shared badge row anchors to
-- the drawn head itself, smoothly at any speed). Purely event-driven (magic_urn, battle_start, enemies_changed,
-- battle_end, room_enter): no per-update work and 0 B of GC a frame while it waits.
--
-- The rule comes from the game's own battle scripts (m202 and m255, formations nagi05_06 and nagi05_50):
--   * slots 20..24 hold five urns: slot 20 is m202 (the real Magic Urn), slots 21..24 are m255 copies.
--   * the scripts share storage 1 (monster ctrl work 3 + 0x30 = ATEL_WORKS): pick at +0x24, outcome at +0x28.
--     m202's turn rolls pick = Random16() % 5 once per battle; the urn at slot 20 + pick is the guaranteed Wrong!
--     trap (m255 e3 compares pick with its slot index; m202 e3 checks pick == 0).
--   * so the right urn is the real urn (slot 20) unless pick == 0 (the real urn is then the trap), when the lowest
--     living un-hit copy (21..24) is right. A second hit on any urn is always Wrong!, so once the right urn has been hit
--     it is spent: slot 20 simply clears (a copy is a strictly worse bet: only the real urn pays the rare prize
--     table), while on pick 0 the badge moves to the next un-hit copy. A pick outside 0..4, every non-trap urn
--     already hit, or no living right urn shows nothing: never guess. (The battler's
--     `targetable` field is only true while a target pick is open, so the living m202/m255 of these scenes are the
--     urns; both scenes are gated by the native read, so Evrae's never-targetable m255 never reaches here.)
-- The pick is read live from game memory by FFXU (ffxu.state.magic_urn); it never moves within a battle, and may
-- still hold the prior value until m202's first turn rolls it, which the game's own hit scripts also read.

local SCENE_NAGI05_06 = 0x01AE0006
local SCENE_NAGI05_50 = 0x01AE0032
local FIRST_SLOT = 20
local REAL_SLOT = 20
local LAST_SLOT = 24
local M202 = 0x1000 + 202
local M255 = 0x1000 + 255
local BADGE_ID = "urn"

local shown = nil -- the battler index currently badged, or nil
local logged = nil

local function is_urn_scene(scene)
  return scene == SCENE_NAGI05_06 or scene == SCENE_NAGI05_50
end

-- The pure rule: the right urn's slot for a battle snapshot, or nil.
-- snapshot = { battle, known, scene, pick, hit_mask, urns = { [slot] = true } }
-- hit_mask bit (slot - 20) set means that urn was already hit this battle: a second hit is always Wrong!.
local function is_hit(snapshot, slot)
  local mask = snapshot.hit_mask
  return type(mask) == "number" and mask ~= math.floor(mask) == false and (math.floor(mask) % (2 ^ (slot - FIRST_SLOT + 1))) >= (2 ^ (slot - FIRST_SLOT))
end

local function right_slot(snapshot)
  if not snapshot.battle or not snapshot.known or not is_urn_scene(snapshot.scene) then return nil end
  local pick = snapshot.pick
  if type(pick) ~= "number" or pick < 0 or pick > 4 or pick ~= math.floor(pick) then return nil end
  local trap = FIRST_SLOT + pick
  local function alive_unhit(slot)
    return snapshot.urns[slot] == true and slot ~= trap and not is_hit(snapshot, slot)
  end
  if pick == 0 then
    for slot = 21, LAST_SLOT do
      if alive_unhit(slot) then return slot end
    end
    return nil
  end
  if alive_unhit(REAL_SLOT) then return REAL_SLOT end
  return nil
end

local function snapshot()
  local s = ffxu.state
  local u = s.magic_urn
  local urns = {}
  for _, e in ipairs(s.enemies) do
    local id = e.monster_id
    if (id == M202 or id == M255) and e.enemy and not e.dead then
      urns[e.index] = true
    end
  end
  return {
    battle = s.battle == true,
    known = u ~= nil and u.known == true,
    scene = u ~= nil and u.scene or 0,
    pick = u ~= nil and u.pick or -1,
    hit_mask = u ~= nil and u.hit_mask or 0,
    outcome = u ~= nil and u.outcome or 0,
    urns = urns,
  }
end

local function clear_badge()
  if shown ~= nil then
    ffxu.badges.remove(shown, BADGE_ID)
    shown = nil
  end
end

local function log_once(key, text)
  if logged == key then return end
  logged = key
  ffxu.log(text)
end

local function refresh()
  local snap = snapshot()
  local slot = right_slot(snap)
  if slot ~= nil then
    if shown ~= slot then
      clear_badge()
      shown = slot
      ffxu.badges.set(slot, BADGE_ID, { text = "RIGHT", priority = 200, color = "gold", show = "battle" })
    end
    log_once("urn " .. snap.scene .. " " .. snap.pick .. " " .. slot .. " " .. snap.hit_mask .. " " .. snap.outcome,
      string.format("magic-urn-helper: scene %d pick %d trap slot %d real slot 20 right slot %d hit_mask %d outcome %d",
        snap.scene, snap.pick, FIRST_SLOT + snap.pick, slot, snap.hit_mask, snap.outcome))
  else
    clear_badge()
    if snap.battle and snap.known then
      log_once("none " .. snap.scene .. " " .. snap.pick .. " " .. snap.hit_mask,
        string.format("magic-urn-helper: scene %d pick %d hit_mask %d: no right urn", snap.scene, snap.pick, snap.hit_mask))
    elseif snap.battle and is_urn_scene(snap.scene) then
      log_once("wait " .. snap.scene,
        string.format("magic-urn-helper: scene %d pick not read yet", snap.scene))
    end
  end
end

local function ended()
  clear_badge()
  logged = nil
end

ffxu.on("magic_urn", refresh)
ffxu.on("battle_start", refresh)
ffxu.on("enemies_changed", refresh)
ffxu.on("battle_end", ended)
ffxu.on("room_enter", refresh)
