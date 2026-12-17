-- Magic Urn helper (FFXU's own Lua mod, API 46): in a Magic Urn battle, registers a gold RIGHT badge in the shared
-- over-head badge row above the right urn, following its head (the shared badge row anchors to the drawn head
-- itself, smoothly at any speed), plus a TARGET badge above the urn the target cursor is on (the game's own
-- `targeted` flag, API 14) so the player can tell which urn they are aiming at. The RIGHT badge is event-driven
-- (magic_urn, battle_start, enemies_changed, battle_end, room_enter). The TARGET badge has no event (nothing
-- fires when the cursor moves), so the mod polls `targeted` on `update` -- but only while an urn battle runs:
-- the handler is registered when the mod first sees the fight and removed when it ends, so the field and every
-- other battle run no Lua of this mod per update (B522 review: a permanent poll was a Lua call and GC blocks on
-- every game update of the whole game). Inside the fight the poll is five fixed reads, one per urn row: no loop,
-- no call, and a badge call only when the cursor moved. (It still makes about 23 small GC blocks per update: in
-- this host every Lua value a table read produces is a heap object. Zero needs an event for the cursor, which
-- the mod API does not have.)
--
-- The rule comes from the game's own battle scripts (m202 and m255, formations nagi05_06 and nagi05_50):
--   * slots 20..24 hold five urns: slot 20 is m202 (the real Magic Urn), slots 21..24 are m255 copies.
--   * the scripts share storage 1 (monster ctrl work 3 + 0x30 = ATEL_WORKS): pick at +0x24, outcome at +0x28.
--     m202 worker1 e2 rolls pick = Random16() % 5 once per battle (latched by v3, so it never re-picks);
--     the urn at slot 20 + pick is the guaranteed Wrong! trap (m202 e3 checks pick == 0 at l27; m255 e3
--     compares pick with its slot index at l31/l69, l36/l74, l41/l79, l46/l84).
--   * a first hit on any un-hit non-trap urn is 75% Bingo! (m202 e3 l31: Random16() % 4 == 0 is Wrong!,
--     else the rare prize table; m255 e3 l32 etc.: same 25% Wrong!, else a common prize 0..7). A second
--     hit on an already-hit urn is always Wrong! (m202 e3 l28 / m255 e3 l28 on their hit latches).
--   * so the right urn is the best still-un-hit non-trap urn: the real urn (slot 20) first (it alone pays
--     the rare table), then the lowest living un-hit copy (21..24). Once the badged urn is hit it is spent
--     and the badge moves to that next urn, until every non-trap urn has been hit (B522: the owner's
--     hit_mask 17/29 lines). A pick outside 0..4, every non-trap urn already hit, or no living right urn
--     shows nothing: never guess. (The battler's `targetable` field is only true while a target pick is
--     open, so the living m202/m255 of these scenes are the urns; both scenes are gated by the native
--     read, so Evrae's never-targetable m255 never reaches here.)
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
local TARGET_ID = "urn-target"

-- The same read-only views for the mod's life: the host fills them in before every handler runs.
local state = ffxu.state
local enemies = state.enemies

local shown = nil -- the battler index currently badged RIGHT, or nil
local targeted_shown = nil -- the battler index currently badged TARGET, or nil
local polling = false -- whether the update handler is registered
-- The poll's rows: this fight's urns as views of the enemy list, at most five (slots 20..24), or `none` where the
-- fight has no urn. refresh() re-reads them on every event that can change the enemy list; the poll then only
-- reads their flags.
local none = {}
local r1, r2, r3, r4, r5 = none, none, none, none, none
local logged = nil

local function is_urn_scene(scene)
  return scene == SCENE_NAGI05_06 or scene == SCENE_NAGI05_50
end

-- The pure rule: the right urn's slot for a battle snapshot, or nil.
-- snapshot = { battle, known, scene, pick, hit_mask, urns = { [slot] = true } }
-- hit_mask bit (slot - 20) set means that urn was already hit this battle: a second hit is always Wrong!.
local function is_hit(snapshot, slot)
  local mask = snapshot.hit_mask
  if type(mask) ~= "number" or mask ~= math.floor(mask) or mask < 0 then return false end
  return math.floor(mask) % (2 ^ (slot - FIRST_SLOT + 1)) >= (2 ^ (slot - FIRST_SLOT))
end

local function right_slot(snapshot)
  if not snapshot.battle or not snapshot.known or not is_urn_scene(snapshot.scene) then return nil end
  local pick = snapshot.pick
  if type(pick) ~= "number" or pick < 0 or pick > 4 or pick ~= math.floor(pick) then return nil end
  local trap = FIRST_SLOT + pick
  local function alive_unhit(slot)
    return snapshot.urns[slot] == true and slot ~= trap and not is_hit(snapshot, slot)
  end
  -- Best remaining bet: the real urn first (it alone pays the rare table), then the lowest copies.
  -- A hit urn is spent (a second hit is always Wrong!), so the badge walks down this order as urns
  -- are hit, until none is left (B522).
  if alive_unhit(REAL_SLOT) then return REAL_SLOT end
  for slot = 21, LAST_SLOT do
    if alive_unhit(slot) then return slot end
  end
  return nil
end

local function snapshot()
  local u = state.magic_urn
  local urns = {}
  for _, e in ipairs(enemies) do
    local id = e.monster_id
    if (id == M202 or id == M255) and e.enemy and not e.dead then
      urns[e.index] = true
    end
  end
  return {
    battle = state.battle == true,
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

local function clear_target()
  if targeted_shown ~= nil then
    ffxu.badges.remove(targeted_shown, TARGET_ID)
    targeted_shown = nil
  end
end

-- The TARGET badge's poll: the urn under the target cursor, from the game's own `targeted` flag (API 14, the
-- flag boss bars expand on). It runs only while an urn battle runs (refresh registers and removes it). Five
-- fixed reads in slot order, no loop (a Lua loop costs more than the reads here) and no call; a badge call only
-- when the cursor moved. The battle flag is read first, so a fight that ends without its battle_end event still
-- drops the badge.
local function on_update()
  local slot = nil
  if state.battle ~= true then slot = nil
  elseif r1.targeted == true then slot = r1.index
  elseif r2.targeted == true then slot = r2.index
  elseif r3.targeted == true then slot = r3.index
  elseif r4.targeted == true then slot = r4.index
  elseif r5.targeted == true then slot = r5.index end
  if slot == targeted_shown then return end
  clear_target()
  if slot ~= nil then
    targeted_shown = slot
    ffxu.badges.set(slot, TARGET_ID, { text = "TARGET", priority = 100, color = "#66ccff", show = "battle" })
  end
end

local function stop_polling()
  if polling then
    ffxu.off("update", on_update)
    polling = false
  end
  r1, r2, r3, r4, r5 = none, none, none, none, none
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
        string.format("magic-urn-helper: scene %d pick %d hit_mask %d: no right urn", snap.scene, snap.pick,
          snap.hit_mask))
    elseif snap.battle and is_urn_scene(snap.scene) then
      log_once("wait " .. snap.scene,
        string.format("magic-urn-helper: scene %d pick not read yet", snap.scene))
    end
  end
  -- TARGET: poll the cursor only inside an urn battle this build can read (the RIGHT badge's gate without the
  -- pick). Anywhere else -- the field, other battles -- the handler is gone, so nothing of this mod runs per update.
  if snap.battle and snap.known and is_urn_scene(snap.scene) then
    -- The poll's rows: this fight's urns from the enemy list (a copy per event, so a row re-bound to another
    -- battler is picked up here, where the list is current).
    local n = 0
    r1, r2, r3, r4, r5 = none, none, none, none, none
    for _, e in ipairs(enemies) do
      local id = e.monster_id
      if (id == M202 or id == M255) and not e.dead and n < 5 then
        n = n + 1
        if n == 1 then r1 = e
        elseif n == 2 then r2 = e
        elseif n == 3 then r3 = e
        elseif n == 4 then r4 = e
        else r5 = e end
      end
    end
    if not polling then
      polling = true
      ffxu.on("update", on_update)
    end
  else
    stop_polling()
    clear_target()
  end
end

local function ended()
  clear_badge()
  clear_target()
  stop_polling()
  logged = nil
end

-- The host pushes the state before this chunk runs, so a mod switched on mid-fight (or reloaded there) draws its
-- badges at once; the handlers below keep them current.
refresh()

ffxu.on("magic_urn", refresh)
ffxu.on("battle_start", refresh)
ffxu.on("enemies_changed", refresh)
ffxu.on("battle_end", ended)
ffxu.on("room_enter", refresh)
