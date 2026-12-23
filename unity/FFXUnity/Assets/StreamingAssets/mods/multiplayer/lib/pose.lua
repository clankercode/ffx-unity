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
pose.NOBODY = 0xFF -- the possess slot of a player who walks as themselves

local PLACE_MOST, FACING_MOST, SPEED_MOST, GAIT_MOST = 100000, 4 * math.pi, 2000, 200
local abs = math.abs

-- Can this pose be drawn? A NaN fails every comparison.
function pose.valid(p)
  return abs(p.x) <= PLACE_MOST and abs(p.y) <= PLACE_MOST and abs(p.z) <= PLACE_MOST and abs(p.facing) <= FACING_MOST
    and p.speed >= 0 and p.speed <= SPEED_MOST
end

-- The payload of a pose, always all 40 bytes. It claims no capability: both of those bytes stay 0 until this mod can do
-- what a bit says (a host turns shared-battle rules on by them).
function pose.encode(p)
  return bytes.writer():u8(pose.KIND):u32(p.tick):u16(p.room):f32(p.x):f32(p.y):f32(p.z):f32(p.facing):f32(p.speed)
    :u8(p.anim):u8(p.state):u16(p.model):f32(p.gait):u8(0):u8(pose.NOBODY):u16(0):u8(0):str()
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

return pose
