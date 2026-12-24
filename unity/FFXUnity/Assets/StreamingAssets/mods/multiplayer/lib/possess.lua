-- Possess: walking as somebody of the room. Our own character walks on, hidden, and the person stands where it stands; the
-- others see the same person of their own game walk there.
--
-- It travels in every Pose (channel 1): u8 slot at byte 36 (0 to 127, 255: nobody) and u16 key at 37, the person's place in
-- the game's table and their model. It is a state and no event: whoever joins later or missed a message knows it with the
-- next Pose. Two who want the same person: the lower player id has them.
--
-- Whatever ends it, our character is shown and the person goes back to their own script: step_out() and let_go() are the
-- only ways, and every reason to stop goes through them.
local Pose = require("lib.pose")
local possess = {}
possess.__index = possess

possess.REACH, possess.TALK = 40, 30 -- units, on the flat
possess.STALE_MS = 10000
local MOST_SLOT = 127
-- One of our menus holds the others' people as they are for this long; anything more of ours gives them back.
local MENU_MS = 500
-- Who was refused or taken back is asked again after this long, a member whose person we do not have after this long, and the
-- room is looked at this often at most.
local LATER_MS, MISSING_MS, LOOK_MS = 2000, 1000, 100
-- With one of these a player is not in the field, whatever place the pose has.
local AWAY = Pose.BATTLE + Pose.LOADING + Pose.NO_PLAYER
local band = bit32.band
-- Who a party model is: the scenes have models of their own for them.
local CHARACTER = {}
for i = 1, 8 do CHARACTER[i], CHARACTER[0x64 + i] = i, i end

local function within(a, b, units)
  local x, z = a.x - b.x, a.z - b.z
  return x * x + z * z <= units * units
end

-- Is somebody near enough to talk with? Both have x and z.
function possess.in_talk_range(a, b) return within(a, b, possess.TALK) end

-- A Pose's payload (Pose.encode, all 40 bytes) with whom we walk as in it: stamp(payload, possess:fields()).
function possess.stamp(payload, slot, key)
  return payload:sub(1, 36) .. ffxu.bytes.writer():u8(slot):u16(key):str() .. payload:sub(40)
end

-- room: a lib/room.lua room. deps, the game's side (lane mp-scene-actors):
--   actors(): who is in our room, as ffxu.field.actors().
--   borrow_npc(slot, key): stops the person's script and takes them: true, or false when they are busy or not in that slot
--     now.
--   pose_npc(slot, pose): where they walk (x, y, z, facing, speed, gait), with their own stand, walk and run; true, or false
--     when they are not ours any more. With t (ms) FFXU plays the poses out as a figure's; without, it is now.
--   release_npc(slot): gives them back as they were. For somebody who is gone meanwhile: nothing.
--   set_leader_hidden(on): hides our own character, which walks on, or shows it; false when the game does not.
--   clock_ms(). And two that may be missing: taken(slot): plays a part in a scene (mirror:has). changed(): somebody walks as
--   another one now.
function possess.new(room, deps)
  return setmetatable({
    room = room, deps = deps,
    poses = {}, -- by member: their last pose, `at` when it came
    npcs = {}, -- by slot: { key, id: the member who walks as them, pose: the last one passed on }
    wait = {}, -- by slot: when to ask for them again
    missing = {}, -- by member: { slot, key, till } of whom they walk as and we do not have
    hidden = false, -- did we hide our own character? It stays true until the game has shown it again
    at = {}, -- our own pose for the person, filled anew each frame
    -- walk: { slot, key } while we walk as somebody. why: what ended it last.
  }, possess)
end

local function changed(self) if self.deps.changed then self.deps.changed() end end

local function show(self)
  if self.hidden and self.deps.set_leader_hidden(false) ~= false then self.hidden = false end
end

-- We are ourselves again. Nothing happens when we were.
function possess:step_out(why)
  local walk = self.walk
  if not walk then return end
  self.walk, self.why = nil, why
  show(self)
  self.deps.release_npc(walk.slot)
  changed(self)
end

local function give_back(self, slot)
  self.npcs[slot] = nil
  self.deps.release_npc(slot)
end

-- Everybody the others walk as goes back.
local function let_go(self)
  if not next(self.npcs) then return end
  for slot in pairs(self.npcs) do give_back(self, slot) end
  changed(self)
end

-- The game's room we are in: nobody comes along into another one.
local function enter(self, here)
  if self.here == here then return end
  self:step_out()
  let_go(self)
  self.here, self.wait, self.missing, self.looked_ms = here, {}, {}, nil
end

-- Is this pose of a member's one that counts now, in our room?
local function here_now(self, id, p, now)
  if p.room ~= self.here or now - p.at > possess.STALE_MS or band(p.state, AWAY) ~= 0 then return false end
  local member = self.room.members[id]
  return member ~= nil and not member.gone and not member.spectator
end

-- The player's own character, whose doubles nobody walks as.
local function own(actors)
  for i = 1, #actors do
    local a = actors[i]
    if a.player then return CHARACTER[a.id] or a.id end
  end
end

-- Why nobody can walk as this one, or nil. me: own().
local function unfit(self, a, me)
  local id, slot = a.id, a.slot
  local kind = math.floor(id / 0x1000) -- 0 the party's models, 2 people
  if a.player or slot > MOST_SLOT or id == 0 or kind ~= 0 and kind ~= 2 or (CHARACTER[id] or id) == me then
    return "Nobody can walk as them."
  end
  if a.hidden then return "They are not to be seen." end
  if self.deps.taken and self.deps.taken(slot) then return "They play a part in a scene." end
end

-- ---- as whom we walk -------------------------------------------------------------------------------------------------

-- Slot and key for our Pose; 255 and 0 for nobody.
function possess:fields()
  local walk = self.walk
  if walk then return walk.slot, walk.key end
  return Pose.NOBODY, 0
end

-- Why we cannot walk as anybody now, or nil.
local function not_now(self, state)
  if not self.room:joined() or self.room.replaying then return "You are in no room." end
  if self.walk then return "You walk as somebody already." end
  if state.scene.bits ~= 0 or not state.leader.x then return "Not now." end
end

-- The nearest person we could walk as (or the one in `slot`): { slot, id, distance }, or nil and why. Only the game knows who
-- is busy: step_in() may still be refused. For a window that is open: it looks at everybody, so a few times a second will do.
function possess:nearest(state, slot)
  local why = not_now(self, state)
  if why then return nil, why end
  enter(self, state.room.id)
  local actors, leader, now = self.deps.actors(), state.leader, self.deps.clock_ms()
  local me, claimed, best, least = own(actors), {}, nil, possess.REACH ^ 2
  for id, p in pairs(self.poses) do
    if p.slot and id ~= self.room.me and here_now(self, id, p, now) then claimed[p.slot] = p.key end
  end
  local nearest = math.huge -- of those who cannot be
  why = "Nobody is near enough."
  for i = 1, #actors do
    local a = actors[i]
    if not a.player and (not slot or a.slot == slot) then
      local x, z = a.x - leader.x, a.z - leader.z
      local far = x * x + z * z
      if far <= least then
        local no = claimed[a.slot] == a.id and "Somebody else walks as them already." or unfit(self, a, me)
        if not no then best, least = a, far
        elseif far < nearest then nearest, why = far, no end
      end
    end
  end
  if not best then return nil, why end
  return { slot = best.slot, id = best.id, distance = math.sqrt(least) }
end

-- The player's own press: walks as the nearest person, or the one in `slot`. True, or false and why not.
function possess:step_in(state, slot)
  local who, why = self:nearest(state, slot)
  if not who then return false, why end
  if self.npcs[who.slot] then give_back(self, who.slot) end -- (a friend has let go of them since the last tick)
  if not self.deps.borrow_npc(who.slot, who.id) then return false, "They are busy." end
  if self.deps.set_leader_hidden(true) == false then
    self.deps.release_npc(who.slot)
    return false, "The game does not hide your own character."
  end
  self.hidden, self.walk, self.why = true, { slot = who.slot, key = who.id }, nil
  changed(self)
  return true
end

-- Our person goes where we go.
local function walk_on(self, state)
  local me, at = state.leader, self.at
  at.x, at.y, at.z, at.facing, at.speed, at.gait = me.x, me.y, me.z, me.yaw, me.speed * state.speed, me.gait
  if not self.deps.pose_npc(self.walk.slot, at) then self:step_out("They had something else to do.") end
end

-- ---- as whom the others walk -----------------------------------------------------------------------------------------

-- A member's newest pose, as lib/pose.lua reads it, with t: the relay's clock.
function possess:heard(id, p)
  p.at = self.deps.clock_ms()
  self.poses[id] = p
end

-- Who walks as whom, by slot: the lowest player of each, of the people we have already. The others are the second answer, a
-- list of { id, slot, key } or nil. It ends our own walk for a lower player, and for a talk with our person in another's game,
-- where they must stand still.
local function wanted(self, state, now)
  local want, asks, me, npcs = {}, nil, self.room.me, self.npcs
  for id, p in pairs(self.poses) do
    if id ~= me and here_now(self, id, p, now) then
      local slot, key, walk = p.slot, p.key, self.walk
      local ours = walk and slot == walk.slot and key == walk.key
      if ours and id < me then self:step_out("Somebody else walks as them now.")
      elseif walk and band(p.state, Pose.DIALOG) ~= 0 and possess.in_talk_range(p, state.leader) then
        self:step_out("Somebody talks with them.")
      end
      if slot and not (ours and id > me) then
        local npc = npcs[slot]
        if npc and npc.key == key then
          if not want[slot] or id < want[slot] then want[slot] = id end
        elseif now >= (self.wait[slot] or 0) then
          local missing = self.missing[id]
          if not missing or missing.slot ~= slot or missing.key ~= key or now >= missing.till then
            asks = asks or {}
            asks[#asks + 1] = { id = id, slot = slot, key = key }
          end
        end
      end
    end
  end
  return want, asks
end

-- Looks who of those is in our room and can be walked as; they are wanted too then.
local function ask(self, want, asks, now)
  local by, me, actors = {}, nil, self.deps.actors()
  for _, who in ipairs(asks) do by[who.slot] = true end
  for i = 1, #actors do
    local a = actors[i]
    if a.player then me = CHARACTER[a.id] or a.id end
    if by[a.slot] then by[a.slot] = a end
  end
  self.looked_ms = now
  for _, who in ipairs(asks) do
    local slot, id = who.slot, who.id
    local a = by[slot]
    if a ~= true and a.id == who.key and not unfit(self, a, me) then
      if not want[slot] or id < want[slot] then want[slot] = id end
    else
      who.till = now + MISSING_MS
      self.missing[id] = who
    end
  end
end

local function show_others(self, want, now)
  local npcs, poses, other = self.npcs, self.poses, false
  for slot, npc in pairs(npcs) do
    local id = want[slot]
    if not id or poses[id].key ~= npc.key then
      give_back(self, slot)
      other = true
    end
  end
  for slot, id in pairs(want) do
    local npc, p = npcs[slot], poses[id]
    if not npc and now >= (self.wait[slot] or 0) then
      if self.deps.borrow_npc(slot, p.key) then
        npc = { key = p.key }
        npcs[slot] = npc
      else self.wait[slot] = now + LATER_MS end
    end
    if npc and npc.pose ~= p then
      if npc.id ~= id then npc.id, other = id, true end
      npc.pose = p
      if not self.deps.pose_npc(slot, p) then
        self.wait[slot], other = now + LATER_MS, true
        give_back(self, slot)
      end
    end
  end
  if other then changed(self) end
end

-- ---- what main.lua calls ---------------------------------------------------------------------------------------------

-- Another room of players, or none.
function possess:reset()
  self:step_out()
  let_go(self)
  self.poses, self.wait, self.missing, self.looked_ms, self.menu_ms = {}, {}, {}, nil, nil
end

-- A member is gone from the room.
function possess:drop(id)
  self.poses[id], self.missing[id] = nil, nil
  local slot = self:plays(id)
  if slot then
    give_back(self, slot)
    changed(self)
  end
end

-- Once a frame, in a room or not (a game that would not show our character is asked again). state: ffxu.state.
function possess:tick(state)
  if self.hidden and not self.walk then show(self) end
  if not self.room:joined() or self.room.replaying then
    self:step_out()
    let_go(self)
    return
  end
  enter(self, state.room.id)
  local bits, now = state.scene.bits, self.deps.clock_ms()
  if bits ~= 0 or not state.leader.x then
    self:step_out()
    if bits == Pose.MENU then
      self.menu_ms = self.menu_ms or now
      if now - self.menu_ms <= MENU_MS then return end
    end
    let_go(self)
    self.looked_ms = nil
    return
  end
  self.menu_ms = nil
  if next(self.poses) then
    local want, asks = wanted(self, state, now)
    if asks and (not self.looked_ms or now - self.looked_ms >= LOOK_MS) then ask(self, want, asks, now) end
    if next(want) or next(self.npcs) then show_others(self, want, now) end
  elseif next(self.npcs) then let_go(self) end
  if self.walk then walk_on(self, state) end
end

-- The slot of the person a member walks as in our game, or nil: then their own figure is to be seen.
function possess:plays(id)
  for slot, npc in pairs(self.npcs) do if npc.id == id then return slot end end
  return nil
end

-- Is this person of our room somebody's, ours or another's?
function possess:has(slot) return self.npcs[slot] ~= nil or self.walk ~= nil and self.walk.slot == slot end

-- For the window: { slot, key: whom we walk as, or nil; why: what ended it last, or nil }.
function possess:status()
  local walk = self.walk
  return { slot = walk and walk.slot, key = walk and walk.key, why = self.why }
end

return possess
