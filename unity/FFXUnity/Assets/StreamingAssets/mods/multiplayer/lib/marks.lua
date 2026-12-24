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

-- ---- on the map and in the field -------------------------------------------------------------------------------------

-- What a frame's marks take in steps, measured in EditMode (a test holds every tick to them). TICK: any tick. LOOKING: who
-- is to be seen, and that for each arrow there is or comes. ARROW: one moved. SORTING: a message as it comes. HEARING: one
-- read, and SEEKING it, a member. CHECKING: a look at the pings and waypoints, for each and one more. DRAWING: one of them.
-- TAKING: a mark or an arrow taken away.
marks.TICK, marks.LOOKING, marks.LOOKING_EACH, marks.ARROW = 530, 280, 50, 290
marks.SORTING, marks.HEARING, marks.SEEKING, marks.CHECKING, marks.DRAWING, marks.TAKING = 110, 560, 42, 110, 330, 150
-- So many arrows move a frame, in turn: with all seven others in sight each still moves on every second frame.
marks.ARROWS = 4
-- A member has a ping and a waypoint at most. With so many more standing, which are then of members who left, no mark is
-- read until a look took some away: so a look is never a long one, however many come, mark and leave.
marks.SPARE = 8
-- So many of them are looked at a frame, in turn: all that the eight who play can have.
marks.LOOKS = 16
-- Nothing is marked while we are in a battle or between two rooms.
local HIDDEN = Pose.BATTLE + Pose.LOADING
-- An arrow goes from pose to pose in the time between them, within these (ms); further than JUMP units it does not glide.
local QUICKEST, SLOWEST, JUMP = 50, 200, 60
local HALF, TURN = math.pi, 2 * math.pi
-- We ping and move our waypoint at most this often (ms). Of the others' pings one a member in EACH_MS is shown, and MANY a
-- second of all together.
local PING_MS, POINT_MS, EACH_MS, MANY = 2000, 500, 1500, 4
-- A ping points this far ahead of us; a press this near our waypoint takes it away (units).
local AHEAD, NEAR = 30, 20
-- A mark the map had no room for is tried again after this long.
local AGAIN_MS = 1000
local STICKY, DANGER = 1, 1
-- The room keeps the newest message of a member and channel, and a ping must not push out a waypoint nobody has read. So as
-- they come (marks:sort) the two kinds go to channels of their own in there, which no message from the relay can name.
local PINGS, POINTS = 0x106, 0x206

-- room: a lib/room.lua room. avatars: lib/avatars.lua, which knows who is to be seen from where we are, and where.
-- send(message): true when the link took it. relay_ms(): the relay's clock, or nil while it is not known.
function marks.new(room, avatars, send, relay_ms)
  room:open(marks.CHANNEL, marks.KIND, marks.MOST)
  room:open(PINGS, marks.KIND, marks.MOST)
  room:open(POINTS, marks.KIND, marks.MOST)
  local self = setmetatable({ room = room, avatars = avatars, send = send, relay_ms = relay_ms, arrows = {}, list = {}, turn = 0,
    -- the pings and waypoints that stand, by marker id and in a list, wherever they are. `wake`: when to look at them all
    -- again (0: something changed). `left` of them are still to look at, from the one at `at` down and round.
    spots = {}, standing = {}, wake = math.huge, left = 0, at = 0, owed = 0, seq = 0, ping_ms = 0, point_ms = 0,
    inbox = room.opened[marks.CHANNEL], pings = room.opened[PINGS], points = room.opened[POINTS] }, marks)
  self.hear = function(member, body) self:heard(member, body) end
  self:reset()
  return self
end

-- Takes everything off the map and out of the field; what is still to be seen comes back with the next ticks.
function marks:hide()
  if not self.active then return end
  ffxu.map_markers.clear()
  for _, spot in ipairs(self.standing) do
    if spot.label then spot.label:remove() end
    spot.label, spot.shown = nil, false
  end
  self.arrows, self.list, self.active, self.wake = {}, {}, false, 0
end

-- Another room of players, or none: nobody has marked anything.
function marks:reset()
  self:hide()
  self.spots, self.standing, self.wake, self.left = {}, {}, math.huge, 0
  self.newest = {} -- by member: the number of their last waypoint message, a clear's too
  self.pinged = {} -- by member: when their last ping was shown
  self.recent, self.oldest = {}, 1 -- when the last MANY of all were shown, in turn
end

-- Takes one ping or waypoint off the map and out of the field.
local function erase(spot)
  if not spot.shown then return end
  ffxu.map_markers.remove(spot.marker)
  if spot.label then spot.label:remove() end
  spot.label, spot.shown = nil, false
end

-- One that was cleared: it is not to be seen any more, and the next look takes it from the list.
local function forget(self, spot)
  erase(spot)
  spot.ends, self.wake = 0, 0
end

-- A member is gone from the room. What they marked goes with the next look: it is of a stay that is over (spot.member), also
-- when they are back by then. Not here, where a room that leaves and joins all the time would cost a frame too much.
function marks:drop(id) self.newest[id], self.pinged[id] = nil, nil end

-- Sets a marker; false when the map takes no more (it holds 128 over all mods, and says so with an error).
function marks:put(id, spec)
  local ok, why = pcall(ffxu.map_markers.set, id, spec)
  if ok then self.active = true
  elseif not self.refused then
    self.refused = true
    ffxu.log("a mark is not drawn: " .. tostring(why))
  end
  return ok
end

-- ---- pings and waypoints ---------------------------------------------------------------------------------------------

-- A member's ping or waypoint stands here now, in place of their last one, until `ends`.
local function stand(self, id, icon, m, ends)
  local marker = icon .. "-" .. id
  local spot = self.spots[marker]
  if not spot then
    spot = { marker = marker, spec = { icon = icon, over_fog = true } }
    self.spots[marker], self.standing[#self.standing + 1] = spot, spot
  end
  if m.room ~= self.here then erase(spot) end
  local spec = spot.spec
  spec.room, spec.x, spec.y, spec.z = m.room, m.x, m.y, m.z
  spot.member, spot.danger, spot.ends, spot.changed, self.wake = self.room.members[id], m.style == DANGER, ends, true, 0
end

-- A body on our channel has just come in: it goes where its kind waits.
function marks:sort(body)
  local a, b, c, d = body:unicode(2, 5)
  local op, of = body:unicode(29), self.room.waiting[a + b * 0x100 + c * 0x10000 + d * 0x1000000]
  if op == marks.PING then of[PINGS], self.pings.any = body, true
  else of[POINTS], self.points.any = body, true end
  of[marks.CHANNEL], self.inbox.any = nil, false
end

-- The newest ping or waypoint message of a member: a whole Relayed. One that does not read changes nothing, and who only
-- watches marks nothing.
function marks:heard(member, body)
  local id = member.id
  if id == self.room.me or member.spectator then return end
  local r = bytes.reader(body)
  r:skip(15) -- type u8, from u32, channel u8, flags u8, seq u64
  local server_ms = tonumber(r:u64())
  local m = marks.decode(r:bytes(r:u32()))
  if not m then return end
  local now = self.now
  if m.op == marks.PING then
    -- one that was long on its way has less of its time left, and a clock that is off gives nobody more
    local left = marks.TTL * 1000 - math.max((self.relay_ms() or server_ms) - server_ms, 0)
    local last, one = self.pinged[id], self.recent[self.oldest]
    if left <= 0 or last and now - last < EACH_MS or one and now - one < 1000 then return end
    self.pinged[id], self.recent[self.oldest], self.oldest = now, now, self.oldest % MANY + 1
    return stand(self, id, "ping", m, now + left)
  end
  local newest = self.newest[id]
  local ahead = newest and (m.seq - newest) % 0x10000 -- the numbers go round
  if ahead and (ahead == 0 or ahead >= 0x8000) then return end
  self.newest[id] = m.seq
  if m.op == marks.SET then return stand(self, id, "waypoint", m, math.huge) end
  local spot = self.spots["waypoint-" .. id]
  if spot then forget(self, spot) end
end

-- Draws one that is new, moved, or of a member with another name or colour.
local function draw(self, spot, now)
  local spec, member, name = spot.spec, spot.member, spot.member.name
  spot.name, spot.color, spot.changed = name, member.color, false
  if member.id == self.room.me then name = "You" end
  if spot.danger then name = "Danger! " .. name end
  -- one table says both: each call reads the fields it knows
  spec.label, spec.text, spec.color = name, name, math.floor(member.color / 0x100)
  spec.ttl = spot.ends < math.huge and (spot.ends - now) / 1000 or nil
  spot.shown = true
  if spot.label then spot.label:set(spec) else spot.label = ffxu.world.label(spec) or nil end
  self.active = true
  return self:put(spot.marker, spec)
end

-- Is there a mark to read, and a place for it?
local function hears(self) return (self.pings.any or self.points.any) and #self.standing < 2 * self.room:count() + marks.SPARE end

-- Is there something to look at?
local function due(self, now) return #self.standing > 0 and (self.left > 0 or now >= self.wake) end

-- Looks at what stands, LOOKS of them at most: what is over goes, what is to be seen `here` (nil: nothing is) and is not
-- drawn as it should be is drawn. It goes as far as there is work for and the next frame goes on from there, so every one
-- gets its look however full the frames are and however often something changes meanwhile. Only with work for one at least.
local function check(self, now, here, work, most_work)
  local standing, members = self.standing, self.room.members
  if now >= self.wake then self.left, self.wake = #standing, math.huge end
  local i, wake, most = self.at, self.wake, math.min(self.left, marks.LOOKS)
  -- (so many that one of them can be drawn or taken away too)
  local n, done = math.min(most, math.floor((most_work - work - marks.DRAWING) / marks.CHECKING) - 1), 0
  work = work + marks.CHECKING * (1 + n)
  while done < n do
    if i < 1 or i > #standing then i = #standing end
    local spot = standing[i]
    local member = spot.member
    if now >= spot.ends or members[member.id] ~= member or member.spectator then
      if work + marks.TAKING > most_work then break end
      work = work + marks.TAKING
      erase(spot)
      self.spots[spot.marker] = nil
      table.remove(standing, i)
    else
      if spot.ends < wake then wake = spot.ends end
      if spot.spec.room == here and (spot.changed or not spot.shown or spot.name ~= member.name or spot.color ~= member.color) then
        if work + marks.DRAWING > most_work then break end
        work = work + marks.DRAWING
        if not draw(self, spot, now) then spot.changed, wake = true, math.min(wake, now + AGAIN_MS) end
      end
    end
    i, done = i - 1, done + 1
  end
  self.at, self.left, self.wake = i, self.left - done, wake
  if done < most then self.owed = self.owed + marks.CHECKING * (1 + most - done) + marks.DRAWING end
  return work
end

-- ---- ours ------------------------------------------------------------------------------------------------------------

local KEYS = {
  { "ping", "Multiplayer: ping the spot ahead of you", { "Comma", "Digit9" } },
  { "waypoint", "Multiplayer: set or clear your waypoint", { "Semicolon", "Digit0" } },
}
local KEY_NAMES = { Comma = ",", Semicolon = ";", Digit9 = "9", Digit0 = "0" }

-- Takes the keys, once, with the first room: who never plays with others keeps them all.
function marks:bind()
  if self.keys then return end
  self.keys = {}
  for _, key in ipairs(KEYS) do
    for _, choice in ipairs(key[3]) do
      local ok, bound = ffxu.keys.bind(key[1], choice, key[2])
      if ok then self.keys[#self.keys + 1] = key[1] .. " [" .. (KEY_NAMES[bound] or bound) .. "]" break end
    end
  end
  if #self.keys > 0 then ffxu.ui.toast("Multiplayer keys: " .. table.concat(self.keys, ", ")) end
end

-- Tells the others; false when the link takes no more just now, and then nothing is shown here either.
local function tell(self, m, flags)
  m.seq = (self.seq + 1) % 0x10000
  local payload = marks.encode(m)
  local message = payload and self.room:relay(marks.CHANNEL, 0, flags, payload)
  if not message or not self.send(message) then return false end
  self.seq = m.seq
  return true
end

-- One of our keys went down, in a room whose others can be told. s: ffxu.state.
function marks:press(name, now, s)
  local me, id = s.leader, self.room.me
  local us = self.room.members[id] -- (nil when a relay at fault said that we left, and nothing of the room's end)
  if s.scene.bits ~= 0 or not me.x or not us or us.spectator then return end
  if name == "ping" and now >= self.ping_ms then
    local m = { op = marks.PING, room = s.room.id, x = me.x + math.cos(me.yaw) * AHEAD, y = me.y, z = me.z + math.sin(me.yaw) * AHEAD }
    if not tell(self, m, 0) then return end
    self.ping_ms = now + PING_MS
    stand(self, id, "ping", m, now + marks.TTL * 1000)
  elseif name == "waypoint" and now >= self.point_ms then
    local m = { op = marks.SET, room = s.room.id, x = me.x, y = me.y, z = me.z }
    local spot = self.spots["waypoint-" .. id]
    local at = spot and spot.ends > now and spot.spec
    if at and at.room == m.room and (at.x - m.x) ^ 2 + (at.z - m.z) ^ 2 <= NEAR * NEAR then
      m.op, m.x, m.y, m.z = marks.CLEAR, at.x, at.y, at.z
    end
    if not tell(self, m, STICKY) then return end
    self.point_ms = now + POINT_MS
    if m.op == marks.CLEAR then forget(self, spot) else stand(self, id, "waypoint", m, math.huge) end
  end
end

-- ---- the others as arrows --------------------------------------------------------------------------------------------

local function add_arrow(self, id, now)
  local a = { id = id, marker = "player-" .. id, since = now, took = 0, spec = { icon = "player", over_fog = true } }
  self.arrows[id], self.list[#self.list + 1] = a, a
end

-- Moves one arrow. f: the figure's record of its member. p: their newest pose. a.again: when to ask the map once more that
-- had no room for it, also for a member who stands still.
local function move(self, a, f, p, now)
  local q, spec, same = a.pose or p, a.spec, a.name == f.name and a.color == f.color and not (a.again and now >= a.again)
  if q == p and a.still and same then return end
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
      elseif same then a.pose = p return end -- a pose that only says "still here"
    end
  end
  if a.still then a.took = 0 end
  a.pose, a.name, a.color = p, f.name, f.color
  spec.room, spec.x, spec.y, spec.z, spec.heading, spec.label, spec.color = p.room, x, y, z, facing, a.name, math.floor(a.color / 0x100)
  if self:put(a.marker, spec) then a.again = nil else a.still, a.again = true, now + AGAIN_MS end
end

-- ---- each frame ------------------------------------------------------------------------------------------------------

-- What the next tick may take.
function marks:cost(now)
  local cost = marks.TICK + marks.LOOKING + marks.LOOKING_EACH * #self.list + marks.ARROW * math.min(math.max(#self.list, 1), marks.ARROWS)
  if hears(self) then cost = cost + marks.HEARING + marks.SEEKING * self.room:count() end
  if due(self, now) then cost = cost + marks.DRAWING + marks.CHECKING * (1 + math.min(#self.standing, marks.LOOKS)) end
  return cost
end

-- Is there anything that should not wait for long?
function marks:waits(now) return hears(self) or due(self, now) end

-- Once a frame in a room, after the poses were read. here: the game's room we are in. bits: ffxu.state.scene's. `work` so
-- far, answers the work then: nothing is done that would bring it over `most_work`, and `owed` says what that would have
-- taken.
function marks:tick(now, here, bits, work, most_work)
  local avatars, version = self.avatars, self.room.version
  self.now, self.owed, work = now, 0, work + marks.TICK
  local hidden = bit32.band(bits, HIDDEN) ~= 0
  if self.active and (hidden or here ~= self.here) then
    -- (it can wait: FFXU draws no mark of another room, and none in a battle)
    local hiding = marks.TAKING * (1 + #self.standing)
    if work + hiding > most_work then self.owed = hiding return work end
    self:hide()
    work = work + hiding
  end
  -- (only when one of them changed: a look that is due on every frame of a battle would keep main.lua from reading the link)
  if here ~= self.here or hidden ~= self.hidden or version ~= self.seen then
    self.here, self.hidden, self.seen, self.wake = here, hidden, version, 0
  end
  if hears(self) then
    local hearing = marks.HEARING + marks.SEEKING * self.room:count()
    if work + hearing > most_work then self.owed = hearing
    else
      work = work + hearing
      -- (one a frame, the two kinds in turn while both wait)
      self.point = self.points.any and not (self.point and self.pings.any)
      self.room:newest(self.point and POINTS or PINGS, self.hear, 1)
    end
  end
  -- (while nothing is to be seen too: those who come, mark and leave during a long battle must not add up)
  if due(self, now) then
    local least = marks.DRAWING + 2 * marks.CHECKING
    if work + least > most_work then self.owed = self.owed + least
    else work = check(self, now, not hidden and here or nil, work, most_work) end
  end
  if hidden then return work end
  -- (while the look at who is there has been put off, who has an arrow may have no figure any more)
  local figures, last, arrows, list = avatars.figures, avatars.last, self.arrows, self.list
  if avatars.here ~= here or avatars.seen ~= version or not next(figures) and #list == 0 then return work end
  local looking = marks.LOOKING + marks.LOOKING_EACH * #list
  if work + looking > most_work then
    self.owed = self.owed + looking
    return work
  end
  work = work + looking
  for i = #list, 1, -1 do
    local a = list[i]
    local f = figures[a.id]
    if not f or not f.visible then
      if work + marks.TAKING > most_work then
        self.owed = self.owed + marks.TAKING
        return work
      end
      work = work + marks.TAKING
      ffxu.map_markers.remove(a.marker)
      arrows[a.id] = nil
      table.remove(list, i)
    end
  end
  for id, f in pairs(figures) do
    if f.visible and not arrows[id] then
      if work + marks.LOOKING_EACH > most_work then
        self.owed = self.owed + marks.LOOKING_EACH
        return work
      end
      work = work + marks.LOOKING_EACH
      add_arrow(self, id, now)
    end
  end
  local n = math.min(#list, marks.ARROWS)
  if work + n * marks.ARROW > most_work then
    self.owed = self.owed + n * marks.ARROW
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
