-- The Pose: where a player is and how they move, one sticky relay on channel 1 (the relay's protocol document, section 3).
-- This file has the message and who sends ours.
--
-- Payload, little-endian: u8 1, u32 tick, u16 room, f32 x y z facing speed, u8 anim, u8 state (29 bytes); then tails, each
-- read only when all of it is there: u16 model, f32 gait (35); u8 caps (36); u8 slot, u16 key (39); u8 caps2 (40).
local bytes = ffxu.bytes
local pose = {}

pose.CHANNEL, pose.KIND = 1, 1
pose.BASE, pose.AVATAR, pose.CAPS, pose.POSSESS, pose.SIZE = 29, 35, 36, 39, 40
-- The state bits; ffxu.state.scene.bits has all but the last, which is a mod's own to add.
pose.BATTLE, pose.MENU, pose.CUTSCENE, pose.DIALOG, pose.LOADING, pose.NO_PLAYER, pose.TYPING = 1, 2, 4, 8, 16, 32, 64
-- The longest relay on the channel that is read, its 27 bytes of header and tails of later versions included.
pose.MOST = 256
pose.NOBODY = 0xFF -- the possess slot of a player who walks as themselves

local PLACE_MOST, FACING_MOST, SPEED_MOST, GAIT_MOST = 100000, 4 * math.pi, 2000, 200
local abs = math.abs

-- Can this pose be drawn? A NaN fails every comparison.
function pose.valid(p)
  return abs(p.x) <= PLACE_MOST and abs(p.y) <= PLACE_MOST and abs(p.z) <= PLACE_MOST and abs(p.facing) <= FACING_MOST
    and p.speed >= 0 and p.speed <= SPEED_MOST
end

-- The payload of a pose, always all 40 bytes. What it claims comes beside the pose, whatever that itself says: caps, caps2,
-- and the slot and key of the person we walk as; nothing without. (A host turns rules of the room on by those two bytes.)
function pose.encode(p, caps, caps2, slot, key)
  return bytes.writer():u8(pose.KIND):u32(p.tick):u16(p.room):f32(p.x):f32(p.y):f32(p.z):f32(p.facing):f32(p.speed)
    :u8(p.anim):u8(p.state):u16(p.model):f32(p.gait):u8(caps or 0):u8(slot or pose.NOBODY):u16(key or 0):u8(caps2 or 0):str()
end

-- The pose in a payload, or nil: too short, another kind, or a place, a facing or a speed no game sends. A tail never makes
-- it nil, and neither do bytes after the last one.
function pose.decode(payload)
  if #payload < pose.BASE then return nil end
  local r = bytes.reader(payload)
  if r:u8() ~= pose.KIND then return nil end
  local p = {
    tick = r:u32(), room = r:u16(), x = r:f32(), y = r:f32(), z = r:f32(), facing = r:f32(), speed = r:f32(),
    anim = r:u8(), state = r:u8(), model = 0, gait = -1, caps = 0, caps2 = 0,
  }
  if not pose.valid(p) then return nil end
  if #payload >= pose.AVATAR then
    p.model = r:u16()
    local gait = r:f32()
    -- an infinite gait is as unknown as a NaN or a negative one
    if gait >= 0 and gait < math.huge then p.gait = math.min(gait, GAIT_MOST) end
  end
  if #payload >= pose.CAPS then p.caps = r:u8() end
  if #payload >= pose.POSSESS then
    local slot, key = r:u8(), r:u16()
    if slot < 128 and key > 0 then p.slot, p.key = slot, key end
  end
  if #payload >= pose.SIZE then p.caps2 = r:u8() end
  return p
end

-- ---- ours, to the others ---------------------------------------------------------------------------------------------

-- At most this often while something changes, and this often when nothing does (in a battle too): the others then know we
-- are still there. The relay keeps the last one for whoever joins later (sticky).
pose.HZ, pose.KEEP_MS = 15, 1000
local STEP_MS = 1000 / pose.HZ
local STICKY = 1

local sender = {}
sender.__index = sender

-- The one the mod is sending with. A claim that changed (duels on or off) asks it to speak on the next tick.
local live

-- room: a lib/room.lua room with the channel opened. send(message): true when the link took it. claims(): caps, caps2, slot
-- and key as pose.encode takes them, for the whole mod (lib/extras.lua); without it nothing is claimed.
function pose.sender(room, send, claims)
  local self = setmetatable({ room = room, send = send, claims = claims }, sender)
  live = self
  return self
end

-- The claims changed. The next tick says so, rather than waiting out the keep-alive or the 15 Hz gap.
function pose.soon()
  if not live then return end
  live.sent, live.next_ms = nil, nil
end

-- A new room: its members have seen nothing of us.
function sender:reset() self.sent, self.sent_ms, self.next_ms, self.claimed = nil, nil, nil, nil end

-- Our pose now, or nil before there was a player to speak of. s: ffxu.state.
function sender:read(s, typing, model)
  local me, bits = s.leader, s.scene.bits + (typing and pose.TYPING or 0)
  local speed, gait = 0, -1
  if me.x then
    self.x, self.y, self.z, self.facing = me.x, me.y, me.z, me.yaw
    -- the leader's speed is the game clock's, the Pose's the wall clock's; and while the game is held it keeps its last one
    if not s.paused then speed, gait = math.min(me.speed * s.speed, SPEED_MOST), me.gait end
  elseif not self.x then return nil end
  return { room = s.room.id, x = self.x, y = self.y, z = self.z, facing = self.facing, speed = speed, anim = 0, state = bits,
    model = model, gait = gait }
end

-- Is it another pose for those who look? Less than these steps nobody sees, and standing still is no such step.
local function changed(a, b)
  return a.room ~= b.room or a.state ~= b.state or a.model ~= b.model
    or abs(a.x - b.x) > 0.02 or abs(a.y - b.y) > 0.02 or abs(a.z - b.z) > 0.02 or abs(a.facing - b.facing) > 0.01
    or abs(a.speed - b.speed) > 1 or (a.speed == 0) ~= (b.speed == 0)
    or abs(a.gait - b.gait) > 1 or (a.gait == 0) ~= (b.gait == 0)
end

-- Once a frame. now: ffxu.clock.ms(). A pose the link refuses counts as not sent: the next turn tries the one of then.
function sender:tick(now, s, typing, model)
  if self.next_ms and now < self.next_ms then return end
  local p = self:read(s, typing, model)
  if not p or not pose.valid(p) then return end
  local caps, caps2, slot, key = 0, 0, pose.NOBODY, 0
  if self.claims then caps, caps2, slot, key = self.claims() end
  local claimed = caps + caps2 * 0x100 + slot * 0x10000 + key * 0x1000000 -- (another claim is news too)
  if self.sent and now - self.sent_ms < pose.KEEP_MS and claimed == self.claimed and not changed(p, self.sent) then return end
  -- a frame rarely falls on the 15th of a second: a late turn does not delay the ones after it
  local late = self.next_ms and now - self.next_ms or STEP_MS
  self.next_ms = now + STEP_MS - (late < STEP_MS and late or 0)
  p.tick = now % 0x100000000
  local message = self.room:relay(pose.CHANNEL, 0, STICKY, pose.encode(p, caps, caps2, slot, key))
  if message and self.send(message) then self.sent, self.sent_ms, self.claimed = p, now, claimed end
end

return pose
