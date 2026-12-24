-- The scene mirror (channel 7): while a member's game plays a scene, whoever stands in the same room of the game sees it
-- played by the characters of their own room. This part is the message.
--
-- Payload, little-endian: u8 1, u32 tick, u16 room, u8 flags (1: the scene is over), u8 n (48 at most), then n times 39
-- bytes: u8 slot, u16 key, f32 x y z facing, u32 motion, i32 frame, u8 flags (1 hidden, 2 clip, 4 lead, 8 held), i32 clip
-- start, i32 clip end, i16 loops, u8 motion serial. Frames are in 256ths. Nothing may follow.
--
-- In Lua an actor is a row as ffxu.field.actors() gives it (slot, id: the key, x, y, z, yaw, motion, frame, hidden), with
-- what a scene has more: lead (the sender's own character), clip (only the frames clip_start to clip_end play, `loops`
-- times), held (that clip is over and stands on its last frame) and serial (another number when a motion starts again).
local bytes = ffxu.bytes
local mirror = {}
mirror.__index = mirror

mirror.CHANNEL, mirror.KIND = 7, 1
mirror.HEAD, mirror.ROW, mirror.ACTORS = 9, 39, 48
mirror.SIZE = mirror.HEAD + mirror.ACTORS * mirror.ROW -- the longest payload
local HEAD, ROW, ACTORS = mirror.HEAD, mirror.ROW, mirror.ACTORS

-- The squares of the farthest place and facing any game sends.
local PLACE_2, FACING_2 = 100000 ^ 2, (4 * math.pi) ^ 2
local LEAST_I32, MOST_I32 = -0x80000000, 0x7FFFFFFF
-- An actor's flags by their byte; a byte that is not here has a bit nobody defined.
local FLAGS = {}
for i = 0, 15 do FLAGS[i] = { hidden = i % 2 == 1, clip = i % 4 > 1, lead = i % 8 > 3, held = i > 7 } end

-- Can it stand there? A NaN fails every comparison.
local function stands(x, y, z, yaw)
  return x * x <= PLACE_2 and y * y <= PLACE_2 and z * z <= PLACE_2 and yaw * yaw <= FACING_2
end

-- Begins to read a payload: { tick, room, ended, n, rows (none yet), by (the rows by slot) }, or nil when its first bytes or
-- its length are no scene's.
local function open(payload)
  local size = #payload
  if size < HEAD or size > mirror.SIZE then return nil end
  local r = bytes.reader(payload)
  local kind, tick, room, flags, n = r:u8(), r:u32(), r:u16(), r:u8(), r:u8()
  if kind ~= mirror.KIND or flags > 1 or size ~= HEAD + n * ROW then return nil end
  return { reader = r, tick = tick, room = room, ended = flags == 1, n = n, rows = {}, by = {} }
end

-- Reads up to `most` rows more; false when one of them cannot be, and then nothing of the frame counts.
local function read(frame, most)
  local r, rows, by = frame.reader, frame.rows, frame.by
  for i = #rows + 1, math.min(#rows + most, frame.n) do
    local slot, id, x, y, z, yaw = r:u8(), r:u16(), r:f32(), r:f32(), r:f32(), r:f32()
    local motion, at, flags = r:u32(), r:i32(), FLAGS[r:u8()]
    local first, last, loops, serial = r:i32(), r:i32(), r:i16(), r:u8()
    if not flags or by[slot] or not stands(x, y, z, yaw) then return false end
    -- a clip runs forwards, and its frame is one past the end at most
    if flags.clip and (first < 0 or last < first or at > last + 256) then return false end
    local row = {
      slot = slot, id = id, x = x, y = y, z = z, yaw = yaw, motion = motion, frame = at / 256, hidden = flags.hidden,
      clip = flags.clip, lead = flags.lead, held = flags.held, clip_start = first / 256, clip_end = last / 256,
      loops = loops, serial = serial,
    }
    rows[i], by[slot] = row, row
  end
  return true
end

-- The whole frame of a payload, or nil. (The receiver reads one in slices instead: 48 rows are more than a frame's work.)
function mirror.decode(payload)
  local frame = open(payload)
  return frame and read(frame, ACTORS) and frame or nil
end

-- Frames as 256ths; one that is no number, or too far, is the first.
local function fixed(frames)
  local v = math.floor((frames or 0) * 256 + 0.5)
  return v >= LEAST_I32 and v <= MOST_I32 and v or 0
end

-- Writes an actor; false for one nobody could read, and then nothing is written.
local function put(w, a, lead)
  local slot, id, x, y, z, yaw = a.slot, a.id, a.x, a.y, a.z, a.yaw
  if slot > 0xFF or id > 0xFFFF or not stands(x, y, z, yaw) then return false end
  local clip = a.clip
  w:u8(slot):u16(id):f32(x):f32(y):f32(z):f32(yaw):u32(a.motion):i32(fixed(a.frame))
    :u8((a.hidden and 1 or 0) + (clip and 2 or 0) + (lead and 4 or 0) + (a.held and 8 or 0))
    :i32(fixed(a.clip_start)):i32(fixed(a.clip_end)):i16(a.loops or 0):u8(a.serial or 0)
  return true
end

-- The payload with `n` rows that were written already (none: "").
local function payload(tick, room, ended, n, rows)
  return bytes.writer():u8(mirror.KIND):u32(tick):u16(room):u8(ended and 1 or 0):u8(n):bytes(rows):str()
end

-- The payload of { tick, room, ended, rows }, or nil when a row cannot be sent or there are too many.
function mirror.encode(frame)
  local w, rows = bytes.writer(), frame.rows or {}
  if #rows > ACTORS then return nil end
  for _, row in ipairs(rows) do if not put(w, row, row.lead) then return nil end end
  return payload(frame.tick, frame.room, frame.ended, #rows, w:str())
end

return mirror
