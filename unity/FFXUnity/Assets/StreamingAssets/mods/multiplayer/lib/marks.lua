-- Marks on the map and in the field (API 62): the others in our room as arrows, and pings and waypoints, one MapMark on
-- channel 6 each. All of the mod's map markers are made here: hide() takes them with one call.
--
-- Payload, little-endian, 23 bytes: u8 1, u8 op (0 ping, 1 set the waypoint, 2 clear it), u8 style (0 here, 1 danger),
-- u8 seconds to live (8 for a ping, else 0), u16 seq, u16 room, f32 x y z, u8 kind and u16 id of what it snapped to.
local Pose = require("lib.pose")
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

-- ---- on the map ------------------------------------------------------------------------------------------------------

-- What a frame's marks take in steps, measured in EditMode: looking who is to be seen, and one arrow moved.
marks.LOOKING, marks.ARROW = 260, 290
-- So many arrows move a frame, in turn: with all seven others in sight each still moves on every second frame.
marks.ARROWS = 4
-- Nothing is marked while we are in a battle or between two rooms.
local HIDDEN = Pose.BATTLE + Pose.LOADING
-- An arrow goes from pose to pose in the time between them, within these (ms); further than JUMP units it does not glide.
local QUICKEST, SLOWEST, JUMP = 50, 200, 60
local HALF, TURN = math.pi, 2 * math.pi

-- room: a lib/room.lua room. avatars: lib/avatars.lua, which knows who is to be seen from where we are, and where.
function marks.new(room, avatars)
  return setmetatable({ room = room, avatars = avatars, arrows = {}, list = {}, turn = 0, owed = 0 }, marks)
end

-- Takes everything off the map; what is still to be seen comes back with the next tick.
function marks:hide()
  if not self.active then return end
  ffxu.map_markers.clear()
  self.arrows, self.list, self.active = {}, {}, false
end

-- Another room of players, or none.
function marks:reset() self:hide() end

-- A member is gone from the room, or not to be seen.
function marks:drop(id)
  local a = self.arrows[id]
  if not a then return end
  ffxu.map_markers.remove(a.marker)
  self.arrows[id] = nil
  for i, other in ipairs(self.list) do if other == a then table.remove(self.list, i) break end end
end

-- Sets a marker; false when the map takes no more (it holds 128 over all mods, and says so with an error).
function marks:put(id, spec)
  local ok, why = pcall(ffxu.map_markers.set, id, spec)
  if not ok and not self.refused then
    self.refused = true
    ffxu.log("a mark is not drawn: " .. tostring(why))
  end
  return ok
end

function marks:add(id, now)
  local a = { id = id, marker = "player-" .. id, since = now, took = 0, spec = { icon = "player", over_fog = true } }
  self.arrows[id], self.list[#self.list + 1], self.active = a, a, true
end

-- Moves one arrow. f: the figure's record of its member. p: their newest pose.
local function move(self, a, f, p, now)
  local q, spec = a.pose or p, a.spec
  if q == p and a.still and a.name == f.name and a.color == f.color then return end
  local x, y, z, facing, part = q.x, q.y, q.z, q.facing, (now - a.since) / a.took
  a.still = not (part < 1)
  if part < 1 then
    local left = 1 - part
    x, y, z, facing = x - a.dx * left, y - a.dy * left, z - a.dz * left, facing - a.turn * left
  end
  if q ~= p then
    local dx, dy, dz, turn = p.x - x, p.y - y, p.z - z, (p.facing - facing + HALF) % TURN - HALF -- the short way round
    if dx * dx + dz * dz > JUMP * JUMP then x, y, z, facing, a.still = p.x, p.y, p.z, p.facing, true
    else
      a.still = dx == 0 and dy == 0 and dz == 0 and turn == 0
      if not a.still then
        a.dx, a.dy, a.dz, a.turn = dx, dy, dz, turn
        a.since, a.took = now, math.min(math.max(p.t - q.t, QUICKEST), SLOWEST)
      elseif a.name == f.name and a.color == f.color then a.pose = p return end -- a pose that only says "still here"
    end
  end
  if a.still then a.took = 0 end
  a.pose, a.name, a.color = p, f.name, f.color
  spec.room, spec.x, spec.y, spec.z, spec.heading, spec.label, spec.color = p.room, x, y, z, facing, a.name, math.floor(a.color / 0x100)
  if not self:put(a.marker, spec) then a.still = true end -- a map that is full is asked again with the next pose
end

-- What the next tick may take.
function marks:cost() return marks.LOOKING + marks.ARROW * math.min(math.max(#self.list, 1), marks.ARROWS) end

-- Once a frame, after the poses were read, while there are figures or something is marked (`active`). here: the game's room
-- we are in. bits: ffxu.state.scene's. `work` so far, answers the work then: nothing is done that would bring it over
-- `most_work`, and `owed` says what that would have taken.
function marks:tick(now, here, bits, work, most_work)
  local avatars, list = self.avatars, self.list
  self.owed = 0
  local hidden = bit32.band(bits, HIDDEN) ~= 0
  if hidden or here ~= self.here then
    self:hide()
    self.here, list = here, self.list
  end
  -- (who is to be seen may still be another room's, when that look has been put off)
  if hidden or avatars.here ~= here then return work end
  local figures, last, arrows = avatars.figures, avatars.last, self.arrows
  if self.seen ~= self.room.version then
    self.seen = self.room.version
    for id in pairs(arrows) do if not figures[id] then self:drop(id) end end
  end
  for id, f in pairs(figures) do
    if not f.visible then if arrows[id] then self:drop(id) end
    elseif not arrows[id] then self:add(id, now) end
  end
  local n = math.min(#list, marks.ARROWS)
  work = work + marks.LOOKING
  if work + n * marks.ARROW > most_work then
    self.owed = n * marks.ARROW
    return work
  end
  for _ = 1, n do
    self.turn = self.turn % #list + 1
    local a = list[self.turn]
    move(self, a, figures[a.id], last[a.id], now)
  end
  return work + n * marks.ARROW
end

return marks
