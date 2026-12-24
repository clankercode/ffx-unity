-- Marks on the map and in the field (API 62): pings and waypoints, one MapMark on channel 6 each.
--
-- Payload, little-endian, 23 bytes: u8 1, u8 op (0 ping, 1 set the waypoint, 2 clear it), u8 style (0 here, 1 danger),
-- u8 seconds to live (8 for a ping, else 0), u16 seq, u16 room, f32 x y z, u8 kind and u16 id of what it snapped to.
local bytes = ffxu.bytes
local marks = {}
marks.__index = marks

marks.CHANNEL, marks.KIND, marks.SIZE = 6, 1, 23
marks.PING, marks.SET, marks.CLEAR = 0, 1, 2
-- How long a ping stands, in seconds. Every client uses the same number, and a mark that says another is none.
marks.TTL = 8
-- The longest relay on the channel that is read, its 27 bytes of header and the tail of a later version included.
marks.MOST = 128

local PLACE_MOST = 100000
local TAIL_MOST = marks.MOST - 27
local abs = math.abs

-- ---- the message -----------------------------------------------------------------------------------------------------

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end
-- (a NaN fails the comparison)
local function place(v) return type(v) == "number" and abs(v) <= PLACE_MOST end

-- The payload of a mark { op, seq, room, x, y, z, style, snap_kind, snap_id } (the last three 0 when not given), or nil for
-- one no client would read. The seconds to live go by the op.
function marks.encode(m)
  local style, kind, id = m.style or 0, m.snap_kind or 0, m.snap_id or 0
  if not (whole(m.op, marks.CLEAR) and whole(style, 0xFF) and whole(m.seq, 0xFFFF) and whole(m.room, 0xFFFF)
    and place(m.x) and place(m.y) and place(m.z) and whole(kind, 0xFF) and whole(id, 0xFFFF)) then return nil end
  return bytes.writer():u8(marks.KIND):u8(m.op):u8(style):u8(m.op == marks.PING and marks.TTL or 0):u16(m.seq):u16(m.room)
    :f32(m.x):f32(m.y):f32(m.z):u8(kind):u16(id):str()
end

-- The mark in a payload, or nil: cut short, far too long, another kind or op, a time to live that is not its op's, or a
-- place no game has. Unknown styles and snaps are kept as they came: they read as a plain mark at x, y, z.
function marks.decode(payload)
  if #payload < marks.SIZE or #payload > TAIL_MOST then return nil end
  local r = bytes.reader(payload)
  if r:u8() ~= marks.KIND then return nil end
  local m = {
    op = r:u8(), style = r:u8(), ttl_s = r:u8(), seq = r:u16(), room = r:u16(), x = r:f32(), y = r:f32(), z = r:f32(),
    snap_kind = r:u8(), snap_id = r:u16(),
  }
  if m.op > marks.CLEAR or m.ttl_s ~= (m.op == marks.PING and marks.TTL or 0) then return nil end
  if not (place(m.x) and place(m.y) and place(m.z)) then return nil end
  return m
end

return marks
