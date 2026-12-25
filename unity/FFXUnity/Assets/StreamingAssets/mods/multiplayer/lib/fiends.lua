-- Visible fiends: the random battles of a room as fiends that walk about in it, the same ones for every player. The room's
-- host moves them (fiends.field) and says where they are on channel 4, the others draw what it says, and who is touched by
-- one has the battle. Here are the messages, the fiends' own rules as plain Lua, and what joins both to the game.
--
-- Payloads, little-endian. A Set (kind 1, sticky): u8 1, u16 room, u8 n, then n fiends of 28 bytes: u16 id, u32 label
-- (map * 65536 + formation), f32 x y z facing, u8 mood, u32 hunter, u8 hidden. A targeted Set (6): the same with u8 6, and
-- after the last fiend one u32, the player they all chase. Spawn (3): u16 id. Zone (4, sticky): u16 room, u16 map, u8 n,
-- n of u8 formation, u8 weight. Carry (5, a Hunt's hunter to the host): u8 formation. Kind 2 is retired.
-- A facing on the wire is 0 along +z and a quarter turn along +x. Everywhere else here, as in a Pose and for a figure, it is
-- the game's: 0 along +x, a quarter turn along +z. Only set:read and row, which read and write a fiend, know of the wire's.
local bytes = ffxu.bytes
local fiends = {}

fiends.CHANNEL = 4
fiends.SET, fiends.RETIRED, fiends.SPAWN, fiends.ZONE, fiends.CARRY, fiends.TARGETED = 1, 2, 3, 4, 5, 6
fiends.IDLE, fiends.WANDER, fiends.CHASE, fiends.STUNNED, fiends.GONE = 0, 1, 2, 3, 4
-- A Carry of no formation: the zone decides.
fiends.BY_ZONE = 0xFF
-- The most fiends in a Set and formations in a Zone.
fiends.FIENDS, fiends.FORMATIONS = 32, 16

local SET, RETIRED, SPAWN, ZONE, CARRY, TARGETED = 1, 2, 3, 4, 5, 6
local HEAD, EACH = 4, 28
-- The longest payload there is, and with the 27 bytes a Relayed has before it.
fiends.LONGEST = HEAD + EACH * fiends.FIENDS + 4
fiends.MOST = 27 + fiends.LONGEST
-- No game has a place or an angle beyond this.
local FAR = 1000000
local abs = math.abs
-- The wire's facing is this less the game's, and the other way round.
local QUARTER = math.pi / 2
local CHASE = fiends.CHASE

-- ---- the messages ----------------------------------------------------------------------------------------------------

-- A Set that is read a few fiends at a time: { kind, room, fiends, ids, target }, whole once read() has answered true.
local set = {}
set.__index = set

-- Begins to read a payload of kind 1 or 6: its count must be allowed and be the payload's length to the byte. Nil and why.
function fiends.open(payload)
  local size = #payload
  if size < HEAD then return nil, "it is cut short" end
  local kind, n = payload:unicode(1), payload:unicode(4)
  if n > fiends.FIENDS then return nil, "it has " .. n .. " fiends" end
  if size ~= HEAD + EACH * n + (kind == TARGETED and 4 or 0) then return nil, "it has another length than its count says" end
  local r = bytes.reader(payload)
  r:skip(1)
  local room = r:u16()
  r:skip(1)
  return setmetatable({ kind = kind, room = room, fiends = {}, ids = {}, n = n, reader = r }, set)
end

-- Reads up to `most` fiends more. True when that was all, false when there are more, nil and why when one cannot be: then
-- nothing of the Set counts.
function set:read(most)
  local r, list = self.reader, self.fiends
  for i = #list + 1, math.min(#list + most, self.n) do
    local f = { id = r:u16(), label = r:u32(), x = r:f32(), y = r:f32(), z = r:f32(), facing = r:f32(), mood = r:u8(), hunter = r:u32() }
    local hidden = r:u8()
    -- (a NaN fails every comparison)
    if not (abs(f.x) <= FAR and abs(f.y) <= FAR and abs(f.z) <= FAR and abs(f.facing) <= FAR) then return nil, "a fiend is nowhere" end
    if f.mood > 4 or hidden > 1 then return nil, "a fiend has a mood or a mark that is none" end
    f.hidden, f.facing = hidden == 1, QUARTER - f.facing
    if f.mood == CHASE then self.chase = true end
    list[i], self.ids[f.id] = f, true
  end
  if #list < self.n then return false end
  if self.kind == TARGETED then self.target = r:u32() end
  self.reader = nil
  return true
end

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end
local function place(v) return type(v) == "number" and abs(v) <= FAR end
local function turned(v) return type(v) == "number" and abs(QUARTER - v) <= FAR end

local read, write = {}, {}

read[SET] = function(payload)
  local got, why = fiends.open(payload)
  if not got then return nil, why end
  local all
  all, why = got:read(fiends.FIENDS)
  if not all then return nil, why end
  return got
end
read[TARGETED] = read[SET]

read[RETIRED] = function() return nil, "retired" end

read[SPAWN] = function(payload)
  if #payload ~= 3 then return nil, "it has another length than a Spawn" end
  local a, b = payload:unicode(2, 3)
  return { kind = SPAWN, id = a + b * 0x100 }
end

read[ZONE] = function(payload)
  local n = #payload >= 6 and payload:unicode(6)
  if not n or n > fiends.FORMATIONS or #payload ~= 6 + 2 * n then return nil, "it has another length than its count says" end
  local r = bytes.reader(payload)
  r:skip(1)
  local zone = { kind = ZONE, room = r:u16(), map = r:u16(), formations = {} }
  r:skip(1)
  for i = 1, n do zone.formations[i] = { formation = r:u8(), weight = r:u8() } end
  return zone
end

read[CARRY] = function(payload)
  if #payload ~= 2 then return nil, "it has another length than a Carry" end
  return { kind = CARRY, formation = (payload:unicode(2)) }
end

-- The message in a payload, a table with its `kind`; else nil and why: "retired" and "unknown" kinds are nobody's fault,
-- all else is no message of the protocol. Never raises, whatever the bytes are.
function fiends.decode(payload)
  if #payload == 0 then return nil, "it is empty" end
  local by = read[(payload:unicode(1))]
  if not by then return nil, "unknown" end
  if #payload > fiends.LONGEST and by ~= read[RETIRED] then return nil, "it is too long" end
  return by(payload)
end

-- One fiend of a Set as it goes out.
local function row(w, f)
  w:u16(f.id):u32(f.label):f32(f.x):f32(f.y):f32(f.z):f32(QUARTER - f.facing):u8(f.mood):u32(f.hunter or 0):u8(f.hidden and 1 or 0)
end

write[SET] = function(m)
  local list = m.fiends
  if not (whole(m.room, 0xFFFF) and type(list) == "table" and #list <= fiends.FIENDS) then return nil end
  if m.kind == TARGETED and not whole(m.target, 0xFFFFFFFF) then return nil end
  local w = bytes.writer():u8(m.kind):u16(m.room):u8(#list)
  for i = 1, #list do
    local f = list[i]
    if not (whole(f.id, 0xFFFF) and whole(f.label, 0xFFFFFFFF) and place(f.x) and place(f.y) and place(f.z) and turned(f.facing)
      and whole(f.mood, 4) and whole(f.hunter or 0, 0xFFFFFFFF)) then return nil end
    row(w, f)
  end
  if m.kind == TARGETED then w:u32(m.target) end
  return w:str()
end
write[TARGETED] = write[SET]

write[SPAWN] = function(m) return whole(m.id, 0xFFFF) and bytes.writer():u8(SPAWN):u16(m.id):str() or nil end

write[ZONE] = function(m)
  local list = m.formations
  if not (whole(m.room, 0xFFFF) and whole(m.map, 0xFFFF) and type(list) == "table" and #list <= fiends.FORMATIONS) then return nil end
  local w = bytes.writer():u8(ZONE):u16(m.room):u16(m.map):u8(#list)
  for i = 1, #list do
    if not (whole(list[i].formation, 0xFF) and whole(list[i].weight, 0xFF)) then return nil end
    w:u8(list[i].formation):u8(list[i].weight)
  end
  return w:str()
end

write[CARRY] = function(m) return whole(m.formation, 0xFF) and bytes.writer():u8(CARRY):u8(m.formation):str() or nil end

-- The payload of a message as decode() gives it, or nil for one nobody would read.
function fiends.encode(m)
  local by = write[m.kind]
  if not by then return nil end
  return by(m)
end

-- The Set of a host who runs the fiends no more: sticky, it takes the place of the last one the relay keeps for later joiners.
function fiends.empty(room) return fiends.encode{ kind = SET, room = room, fiends = {} } end

-- ---- the fiends' own rules --------------------------------------------------------------------------------------------

-- Units and units a second. All clients go by the same numbers, since they show and tell of the same fiends.
fiends.CONTACT, fiends.SIGHT, fiends.LOSE, fiends.REVEAL = 26, 240, 420, 110
fiends.WALK, fiends.RUN = 38, 118
fiends.NEAREST, fiends.FARTHEST, fiends.CLEAR = 200, 480, 90
-- After an overkill they keep away this long; after any other battle they stand still for a moment, so that the way back
-- into the field is no ambush (ms).
fiends.AWAY_MS, fiends.CALM_MS = 8000, 2500
-- One that has caught another player in a Wander room stays with them so long at most (ms): their own game begins the battle,
-- and only once it has heard that the fiend is beside them.
fiends.CAUGHT_MS = 1000

local CONTACT2, SIGHT2, LOSE2, CLEAR2 = 26 * 26, 240 * 240, 420 * 420, 90 * 90
local IDLE, WANDER, STUNNED, GONE = 0, 1, 3, 4
-- A touch across this much height is none: one of the two is on a bridge.
local STOREY = 24
-- One that stays with a player it caught comes no nearer than this, so that it still is on one side of them.
local BEHIND = 2
-- A step longer than this is a door or a script, not a walk.
local JUMP = 60
-- How far the players walk until the next fiend comes, and how far from them it does: after a battle that was won, one that
-- was fled from (sooner and nearer), and an overkill.
local NORMAL = { 150, 400, 200, 480 }
local FLED = { 60, 150, 200, 300 }
local OVERKILL = { 400, 700, 380, 480 }
-- Places tried in one step; how far from a try the ground may be.
local TRIES, GROUND = 3, 60
-- How far from a fiend the floor it stands on may be.
local FEET = 5
-- One that is this far from everybody for so long goes, or the room would fill with fiends nobody meets.
local LOST2, LOST_MS = 960 * 960, 10000
-- The way round a corner: these turns off the straight way are tried (cos, sin), first the side that went last.
local C45, C75, S75 = math.cos(math.pi / 4), math.cos(math.pi / 2.4), math.sin(math.pi / 2.4)
local TURN = 2 * math.pi

-- Who strikes first when f and p { x, z, facing } touch: "party" for a player who comes from behind it, "fiends" for one
-- that caught a player from behind, nil for nobody.
function fiends.strike(f, p)
  local dx, dz = p.x - f.x, p.z - f.z
  local d = math.sqrt(dx * dx + dz * dz)
  if d < 0.01 then return nil end
  if f.mood == CHASE then
    -- (the player looks away from it)
    return (dx * math.cos(p.facing) + dz * math.sin(p.facing)) / d > 0.5 and "fiends" or nil
  end
  return (dx * math.cos(f.facing) + dz * math.sin(f.facing)) / d < -0.5 and "party" or nil
end

local field = {}
field.__index = field

-- The fiends of one room of the game, on the host. opts.random(): 0 up to 1. opts.floor: { nearest(x, y, z, radius),
-- step(x, y, z, dx, dz) }, both answer a place on the ground or nil (API 68); without them the ground is flat.
function fiends.field(opts)
  local floor = opts.floor or {}
  local self = setmetatable({ random = opts.random or math.random, nearest = floor.nearest, ground = floor.step, list = {}, max = 4,
    chasing = true, hidden = false, pacing = true, still = false, last = 0, calm = 0, away = 0, walked = 0, was = {}, at = 0, tries = 0,
    map = 0, formations = {}, total = 0 }, field)
  self:next_by(NORMAL)
  return self
end

function field:between(a, b) return a + (b - a) * self.random() end

-- How the next one comes.
function field:next_by(how)
  self.how, self.walked, self.need, self.close, self.by = how, 0, self:between(how[1], how[2]), how == FLED, nil
end

-- The random battles of the place: its encounter map, and { formation, weight } of each.
function field:zone(map, formations)
  self.map, self.formations, self.total = map, formations, 0
  for _, f in ipairs(formations) do self.total = self.total + f.weight end
end

-- One of the zone's formations, by its weight, or nil.
function field:pick()
  local at = self.random() * self.total
  for _, f in ipairs(self.formations) do
    at = at - f.weight
    if at < 0 then return f.formation end
  end
end

-- Puts a fiend there.
function field:add(formation, x, y, z, facing)
  self.last = self.last % 0xFFFF + 1
  local f = { id = self.last, label = self.map * 0x10000 + formation, x = x, y = y, z = z, facing = facing, mood = IDLE,
    hidden = self.hidden, pause = 0, leg = 0, far = 0, side = 1 }
  self.list[#self.list + 1] = f
  return f
end

function field:remove(f)
  for i, one in ipairs(self.list) do if one == f then table.remove(self.list, i) return end end
end

-- It has caught a player who begins the battle themselves: it stays with them for a while and is nobody else's.
function field:keep(f, id) f.kept, f.left, f.gap = id, fiends.CAUGHT_MS, math.huge end

-- One of those in a round; true when it goes: their battle is on, or did not come.
function field:follow(f)
  local players, ms = self.players, self.ms
  f.left = f.left - ms
  if f.left <= 0 then return true end
  for i = 1, #players do
    local p = players[i]
    if p.id == f.kept then
      if p.fights then return true end
      local dx, dz = p.x - f.x, p.z - f.z
      local d = math.sqrt(dx * dx + dz * dz)
      -- It stands and looks as it did, for that says who strikes first, but goes after who gets away from it: right behind
      -- them and by their own way, whether there is a floor to ask or not.
      if d > BEHIND and (f.mood == CHASE or d > f.gap + 1) then
        local part = math.min(fiends.RUN * ms / 1000, d - BEHIND) / d
        f.x, f.y, f.z, f.facing = f.x + dx * part, f.y + (p.y - f.y) * part, f.z + dz * part, math.atan2(dz, dx)
        if f.mood == CHASE then self.after = self.after or p.id end -- (whom others still run at comes first)
      else f.gap = math.min(f.gap, d) end
      return false
    end
  end
  return false
end

-- The battle with one of them (nil: another battle) is over and the players are back in the field: "won", "fled", "lost"
-- or nil, and whether one was overkilled.
function field:over(f, result, overkill)
  if f then self:remove(f) end
  self.calm = fiends.CALM_MS
  if not self.pacing then return end
  if result == "fled" then self:next_by(FLED)
  elseif result == "won" and overkill then
    self:next_by(OVERKILL)
    self.calm, self.away = 0, fiends.AWAY_MS
  end
end

-- Goes `far` units along (cx, cz), a direction. False when there is no ground that way.
function field:go(f, cx, cz, far)
  local x, y, z
  if self.ground then
    self.tries = self.tries + 1
    x, y, z = self.ground(f.x, f.y, f.z, cx * far, cz * far)
    if not x then return false end
  else x, y, z = f.x + cx * far, f.y, f.z + cz * far end
  f.x, f.y, f.z = x, y, z
  return true
end

-- After go() has said no: is something in the way? Not when there is no floor to ask at all, as while the player here is in a
-- battle or the room's floor is not read yet: then there is none under its own feet either, and it stands where it is.
function field:blocked(f)
  if not self.floored then
    self.asked, self.floored = true, not self.nearest or self.nearest(f.x, f.y, f.z, FEET) ~= nil
  end
  return self.floored
end

-- The same as go(), and round what is in the way as far as that goes on in about the direction.
function field:go_round(f, cx, cz, far)
  if self:go(f, cx, cz, far) then return true end
  if not self.ground or not self:blocked(f) then return false end
  for i = 0, 3 do
    local c, s, side = i < 2 and C45 or C75, i < 2 and C45 or S75, i % 2 == 0 and f.side or -f.side
    s = s * side
    if self:go(f, cx * c - cz * s, cx * s + cz * c, far) then f.side = side return true end
  end
  return false
end

-- Walks a while, stands a while.
function field:wander(f, ms)
  if f.mood ~= WANDER and f.mood ~= IDLE then f.pause, f.leg = math.max(f.pause, 600), 0 end
  if f.pause > 0 then
    f.pause, f.mood = f.pause - ms, IDLE
    return
  end
  f.mood = WANDER
  local looked = f.facing
  if f.leg <= 0 then f.leg, f.facing = self:between(2000, 6000), self:between(-math.pi, math.pi) end
  local far = fiends.WALK * ms / 1000
  if not self:go(f, math.cos(f.facing), math.sin(f.facing), far) then
    if not self:blocked(f) then
      f.mood, f.facing, f.leg = IDLE, looked, 0
      return
    end
    -- back from the wall, more or less
    f.facing = (f.facing + math.pi + self:between(-1.2, 1.2) + math.pi) % TURN - math.pi
    self:go(f, math.cos(f.facing), math.sin(f.facing), far)
  end
  f.leg = f.leg - ms
  if f.leg <= 0 then f.pause = self:between(1000, 3000) end
end

-- A new one, out of reach of who has walked for it and clear of everybody, when the ground there allows it.
function field:appear(players, by)
  local how = self.how
  for _ = 1, TRIES do
    local way, far = self:between(0, TURN), self:between(how[3], how[4])
    local x, y, z = by.x + math.cos(way) * far, by.y, by.z + math.sin(way) * far
    if self.nearest then x, y, z = self.nearest(x, y, z, GROUND) end
    if x then
      local d2 = (x - by.x) ^ 2 + (z - by.z) ^ 2
      local clear = d2 >= how[3] * how[3] and d2 <= how[4] * how[4]
      for i = 1, clear and #players or 0 do
        local p = players[i]
        if (x - p.x) ^ 2 + (z - p.z) ^ 2 < CLEAR2 then clear = false break end
      end
      local formation = clear and self:pick()
      if formation then
        self:next_by(NORMAL)
        return self:add(formation, x, y, z, self:between(-math.pi, math.pi))
      end
    end
  end
end

-- `ms` go by, in three parts, so that a round of many fiends can take several frames: round(), then move() until it answers
-- true, then grow(). players: { id, x, y, z, facing, out, fights } of everybody who is in the room; out: who is in a menu, a
-- talk or a battle (fights), is neither chased nor touched, but no fiend appears beside them.
function field:round(ms, players)
  local was, free, xs, zs, n, by, far = self.was, {}, {}, {}, 0, nil, 0
  local aim, chased = nil, self.aim and self.aim.id
  for i = 1, #players do
    local p = players[i]
    if not p.out then
      local x, z, w = p.x, p.z, was[p.id]
      n = n + 1
      free[n], xs[n], zs[n] = p, x, z
      if p.id == chased then aim = p end
      if not w then was[p.id] = { x = x, z = z }
      else
        local d2 = (x - w.x) ^ 2 + (z - w.z) ^ 2
        if d2 > far and d2 <= JUMP * JUMP then far, by = d2, p end
        w.x, w.z = x, z
      end
    end
  end
  local calm, away = self.calm > 0, self.away > 0
  self.ms, self.free, self.xs, self.zs, self.players = ms, free, xs, zs, players
  self.resting, self.leaving, self.harmless = calm, away, calm or away or self.still
  self.aim = not self.harmless and self.chasing and aim or nil
  self.at, self.after, self.best, self.best_aim, self.nearest_one = #self.list, nil, math.huge, math.huge, nil
  self.floored = false -- (asked when a way is refused, until the answer is yes: once a round where there is a floor)
  self.calm, self.away = math.max(self.calm - ms, 0), math.max(self.away - ms, 0)
  if by and not self.still then self.walked, self.by = self.walked + math.sqrt(far), by end
end

-- Moves `most` fiends of the round, the last first. True when all have moved; or false and the touch { fiend, player, strike }
-- there is, which ends the round.
function field:move(most)
  local list, free, xs, zs, ms, aim = self.list, self.free, self.xs, self.zs, self.ms, self.aim
  local n = #free
  if self.at > #list then self.at = #list end
  while self.at > 0 and most > 0 do
    local i = self.at
    local f = list[i]
    local x, z, near, who = f.x, f.z, math.huge, nil
    for j = 1, f.kept and 0 or n do
      local dx, dz = xs[j] - x, zs[j] - z
      local d2 = dx * dx + dz * dz
      if d2 < near then near, who = d2, j end
    end
    who = free[who]
    if near <= CONTACT2 and not self.harmless and (not self.ground or abs(who.y - f.y) <= STOREY) then
      self.at, self.target = 0, f.mood == CHASE and who.id or nil
      return false, { fiend = f, player = who.id, strike = fiends.strike(f, who) }
    end
    self.at, most = i - 1, most - 1
    if near < self.best then self.best, self.nearest_one = near, who end
    f.far = who and near > LOST2 and f.far + ms or 0
    if f.kept then if self:follow(f) then table.remove(list, i) end
    elseif f.far >= LOST_MS then table.remove(list, i)
    elseif self.resting then f.mood = STUNNED
    elseif self.leaving and who then
      local d = math.max(math.sqrt(near), 0.01)
      local cx, cz = (x - who.x) / d, (z - who.z) / d
      f.mood, f.facing = WANDER, math.atan2(cz, cx)
      self:go_round(f, cx, cz, fiends.WALK * ms / 1000)
    else
      local dx, dz, d2
      if aim then
        dx, dz = aim.x - x, aim.z - z
        d2 = dx * dx + dz * dz
        if d2 < self.best_aim then self.best_aim = d2 end
      end
      if aim and (d2 <= SIGHT2 or f.mood == CHASE and d2 <= LOSE2) then
        local d = math.max(math.sqrt(d2), 0.01)
        f.mood, f.facing, self.after = CHASE, math.atan2(dz, dx), aim.id
        if not self.ground then f.y = aim.y end
        self:go_round(f, dx / d, dz / d, math.min(fiends.RUN * ms / 1000, d))
      else self:wander(f, ms) end
    end
  end
  if self.at > 0 then return false end
  -- all of them are after one player: who is nearest to any, and that one until somebody else is clearly nearer
  self.target = self.after
  if self.best < self.best_aim * 0.75 then self.aim = self.nearest_one end
  return true
end

-- Has somebody walked far enough for a new one?
function field:grows() return self.by ~= nil and self.walked >= self.need and #self.list < self.max and self.total > 0 end
function field:grow()
  if self:grows() then self:appear(self.players, self.by) end
  self.by = nil
end

-- All three at once; answers the touch.
function field:step(ms, players)
  self:round(ms, players)
  local _, touch = self:move(#self.list + 1)
  if touch then return touch end
  self:grow()
end

-- ---- in a room of players ---------------------------------------------------------------------------------------------

-- What a game says in its Pose (caps2) that it can do, and what the rules need of every player.
fiends.CAPS2_FIEND_MASTER, fiends.CAPS2_VISIBLE_FIENDS, fiends.CAPS2_HUNT = 0x10, 0x20, 0x30
-- The room's modes that matter here (lib/room.lua's numbers): in a Wander room everybody fights alone.
fiends.HUNT, fiends.WANDER_ROOM = 3, 4
-- The most fiends that are drawn, the nearest ones.
fiends.DRAWN = 16

-- The host moves them and tells of them this often (ms), of a chase this often, and of fiends that stand still this often.
-- A chase that is not told again is over after HOLD_MS; a host who says nothing for SILENT_MS has no fiends any more.
local STEP_MS, CHASE_MS, KEEP_MS, HOLD_MS, SILENT_MS = 100, 300, 1000, 500, 5000
-- The longest time one step makes up for.
local LONGEST_STEP = 250
-- How often the room's rules and members are looked at, and how soon after something changed; how often its settings may be read anew (a host may send 4 KiB of
-- them many times a second); how often random battles are asked off again after a refusal, and the zone is read again.
local LOOK_MS, SOON_MS, SETTINGS_MS, AGAIN_MS, ZONE_MS = 500, 100, 250, 2000, 5000
-- How long a player who has just come may be without a Pose.
local GRACE_MS = 5000
-- A battle that was asked for and does not begin in this time will not.
local BEGIN_MS = 10000
-- The messages of so many who are no members (yet) are kept.
local STRANGERS = 8
-- A model or a map that had no room is asked again after this long.
local REFUSED_MS = 10000
local STICKY, OTHERS = 1, 0
-- The bits of ffxu.state.scene in which no fiend is drawn, and the one of a battle.
local BATTLE, LOADING, NO_PLAYER = 1, 16, 32
local HIDDEN = BATTLE + LOADING + NO_PLAYER
-- The bits of a Pose's state with which a player is out of reach: all but Typing (64), for the chat is no place to hide.
fiends.OUT = 0xFF - 64
local OUT = fiends.OUT
local REVEAL2, KEPT2 = 110 * 110, 140 * 140

-- What each part of a frame takes in steps, measured in EditMode (a test holds every tick to them).
-- TICK: any tick. LOOK: at the rules, and that a member. ZONING: the zone read, and that each formation over MOST_LOOKED. ROUND: a round begun, and that a member. MOVE: a fiend moved, and that a player. TRY:
-- another way tried. GROW: a new fiend. ROW: a fiend written. SAY: a message sent. OPEN: one opened. READ: a fiend read.
-- SCAN: a fiend looked at for drawing. PICK: who of them is drawn, and that each chosen and each shown. DRAW: one drawn.
-- ERASE: one taken away. FIGHT: a battle asked for. CHANGE: another room of the game or another host. BEGIN: a Set to write
-- or a look at whom to draw begun. OFFER: a message taken in.
local TICK, LOOK, LOOK_EACH, ZONING, ZONING_EACH = 780, 420, 100, 4600, 20
local ROUND, ROUND_EACH, MOVE, MOVE_EACH, TRY, GROW = 350, 270, 860, 30, 230, 1800
local ROW, SAY, OPEN, READ = 190, 350, 820, 190
local SCAN, PICK, PICK_EACH, PICK_SHOWN, DRAW, ERASE, FIGHT, CHANGE = 120, 420, 50, 25, 480, 130, 700, 420
local BEGIN, OFFER = 150, 45
-- ASK: whether there is a floor. FOUGHT: one looked up that we have fought.
local ASK, FOUGHT = 150, 20
-- The most a tick may take, and the least that some frame must give it now and then: settings of 4 KiB are unpacked and read
-- in one go (room:unread() says 5,396 at most), and so is a zone (`owed` asks for it). USUAL: when its caller does not say.
fiends.WORK = 6300
local USUAL = 5500
-- Then what was taken in since the last tick counts too, all over FEW, but so much is always left, and what is done at once and found no
-- room gets it after so many ticks at the latest.
local LEAST, PATIENCE, FEW = 1500, 3, 30

-- So many formations of a room are looked at, over all its groups.
local MOST_LOOKED = 32

-- The random battles of a room as { map, formations = { { formation, weight, monsters }, ... } }, from what
-- ffxu.encounters.zone answers: API 63's groups (all that the room has: which part a player is in it does not say) or the
-- list of formations itself. Nil for a room without any; and how many formations it had.
function fiends.zone_of(zone)
  if type(zone) ~= "table" or not zone.map then return nil, 0 end
  local out, by, looked, n = {}, {}, 0, 0
  local function take(formations)
    n = n + (formations and #formations or 0)
    for _, f in ipairs(formations or {}) do
      looked = looked + 1
      if looked > MOST_LOOKED then return end
      local id = f.formation or f.id
      if id <= 0xFF and f.weight > 0 then
        local one = by[id]
        if one then one.weight = math.min(one.weight + f.weight, 0xFF)
        elseif #out < fiends.FORMATIONS then
          one = { formation = id, weight = math.min(f.weight, 0xFF), monsters = f.monsters }
          out[#out + 1], by[id] = one, one
        end
      end
    end
  end
  take(zone.formations)
  for _, group in ipairs(zone.groups or {}) do if (group.rate or 1) > 0 then take(group.formations) end end
  return #out > 0 and { map = zone.map, formations = out } or nil, n
end

local visible = {}
visible.__index = visible

-- opts.room: a lib/room.lua room. opts.send(message): true when the link took it. opts.pose(id): a member's newest Pose
-- (lib/avatars.lua's `last`), or nil. opts.own(): the caps2 our own Pose carries (all of the mod's; this file's part of it
-- unless given). opts.api: { encounters, battle_sync, field, world, map_markers }, ffxu's own unless given; what is
-- missing in it is done without. opts.random, opts.log(text).
function fiends.new(opts)
  local api = opts.api or { encounters = ffxu.encounters, battle_sync = ffxu.battle_sync, field = ffxu.field, world = ffxu.world,
    map_markers = ffxu.map_markers }
  local self = setmetatable({ room = opts.room, send = opts.send, pose = opts.pose, own = opts.own, api = api,
    random = opts.random or math.random, log = opts.log or ffxu.log, work = 0, owed = 0, stopped = false }, visible)
  -- (a kind no message has: the room may send on the channel then, and keeps nothing of it; that is offer()'s)
  opts.room:open(fiends.CHANNEL, -1, fiends.MOST)
  self.views, self.shown, self.reserved, self.map_full = {}, 0, 0, 0
  self:forget()
  self:start()
  return self
end

-- Nothing of a room of players is known.
function visible:forget()
  self.inbox, self.taken, self.strangers, self.big, self.behind = {}, 0, 0, 0, 0
  self.absent, self.rules, self.settings_ms, self.fought, self.mine, self.draws = {}, nil, 0, {}, {}, false
  self.rests = {} -- until when a player of a Wander room is not touched, by their id
  self.broken, self.refused_why, self.look_ms, self.looked_ms, self.ask_ms, self.owes, self.here = nil, nil, 0, -math.huge, 0, nil, nil
end

-- After stop() it goes on again. `models`: the monster a formation is shown as, by its label: its first one, from the zone or
-- from the last battle with it; none while nobody knows.
function visible:start()
  self.models, self.refused, self.stopped, self.look_ms, self.zone_ms = {}, {}, false, 0, 0
end

-- The caps2 bits this part answers for: the game can be asked for its zones, for no random battles and for a battle.
function visible:caps2()
  local e, b = self.api.encounters, self.api.battle_sync
  return e and e.set and e.zone and b and b.begin and fiends.CAPS2_VISIBLE_FIENDS or 0
end

-- What the room's rule needs of every player.
function visible:needs() return self.room.mode == fiends.HUNT and fiends.CAPS2_HUNT or fiends.CAPS2_VISIBLE_FIENDS end

-- The players whose game cannot do what the rule needs, or has not said that it can. Who only watches does not count.
function visible:lacking()
  local out, need, room, now = {}, self:needs(), self.room, self.now or 0
  for _, id in ipairs(room.order or {}) do
    local m = room.members[id]
    if not m.spectator then
      local caps
      if id == room.me then caps = self.own and self.own() or self:caps2()
      else
        local p = self.pose(id)
        caps = p and p.caps2
        if caps then self.absent[id] = nil
        else
          -- one who comes while the fiends walk gets a while to say it
          local since = self.absent[id] or now
          self.absent[id] = since
          caps = self.on and now - since < GRACE_MS and need or 0
        end
      end
      if bit32.band(caps, need) ~= need then out[#out + 1] = m end
    end
  end
  return out
end

-- ---- what is drawn ----------------------------------------------------------------------------------------------------

local COLORS = { [CHASE] = 0xFF5A3C, [STUNNED] = 0x9A9A9A }
local CRIMSON = 0xE0413A
local NONE = {}
-- The highest number a model has (API 68).
local MODELS = 999

-- Takes a figure or a label (or nil) away. One that cannot be taken away stops nothing: the others go all the same.
function fiends.take_away(handle) if handle then pcall(handle.remove, handle) end end
local take_away = fiends.take_away

local function erase(self, id, v)
  take_away(v.figure)
  take_away(v.label)
  if v.marked then pcall(self.api.map_markers.remove, v.marker) end
  self.views[id], self.shown = nil, self.shown - 1
end

-- Takes them all out of the field and off the map.
function visible:hide()
  self.pass, self.fresh = nil, true
  if self.shown == 0 then return end
  for id, v in pairs(self.views) do erase(self, id, v) end
end

-- A figure of that model, or nil: there is none, or no room for one just now.
function visible:figure(model, name, color)
  local make = self.api.field and self.api.field.figure
  -- (a monster's id is 0x1000 and its model's number, which is what a figure takes)
  local number = model and bit32.band(model, 0xFFF) or 0
  if not make or number < 1 or number > MODELS or (self.refused[model] or 0) > self.now then return nil end
  local figure = make{ kind = "fiend", fiend = number, name = name, color = color * 0x100 + 0xFF, visible = true }
  if figure then return figure end
  self.refused[model] = self.now + REFUSED_MS
  return nil
end

-- Moves one, and makes it what it is now.
local function draw(self, v, f, seen, t, room)
  local me, model = self.target == self.room.me, self.models[f.label]
  if v.mood ~= f.mood or v.me ~= me or v.model ~= model or v.seen ~= seen then
    if v.figure and v.model ~= model then v.figure:remove() v.figure = nil end
    v.mood, v.me, v.model, v.seen = f.mood, me, model, seen
    v.name, v.spec.color = f.mood == CHASE and me and "!" or "", COLORS[f.mood] or CRIMSON
    if v.figure then v.figure:set{ name = v.name, color = v.spec.color * 0x100 + 0xFF, visible = seen } end
  end
  if seen and not v.figure then
    v.figure = self:figure(model, v.name, v.spec.color)
    if v.figure and v.label then v.label:remove() v.label = nil end
  end
  local x, y, z, at, spec = f.x, f.y, f.z, v.at, v.spec
  if v.figure then
    -- (one that has not moved stands, whatever it is about to do)
    at.speed = (at.x ~= x or at.z ~= z) and at.x and (f.mood == CHASE and fiends.RUN or fiends.WALK) or 0
    at.t, at.room, at.x, at.y, at.z, at.facing = t, room, x, y, z, f.facing % TURN
    v.figure:pose(at)
  elseif self.api.world then
    if seen then
      local label = { room = room, x = x, y = y - 18, z = z, text = v.name == "" and "Fiend" or "Fiend!", color = spec.color }
      if v.label then v.label:set(label) else v.label = self.api.world.label(label) or nil end
    elseif v.label then v.label:remove() v.label = nil end
  end
  local map = self.api.map_markers
  if not map then return end
  if seen and self.rules.minimap_fiends then
    if self.map_full > self.now then return end
    spec.room, spec.x, spec.y, spec.z = room, x, y, z
    if pcall(map.set, v.marker, spec) then v.marked = true
    else self.map_full = self.now + 1000 end -- it takes no more: it says so with an error
  elseif v.marked then
    v.marked = false
    map.remove(v.marker)
  end
end

-- Who is here and to be seen, of the next `n` in the list.
local function scan(self, p, n)
  local list, chosen, far, views, x, z, all = p.list, p.chosen, p.far, self.views, p.x, p.z, p.all
  for i = p.i + 1, p.i + n do
    local f = list[i]
    local dx, dz = f.x - x, f.z - z
    local d2 = dx * dx + dz * dz
    if f.mood < GONE then
      local seen = all or not f.hidden or d2 <= REVEAL2
      -- (one that has just gone out of sight keeps its figure: it may be back in the next moment)
      if seen or d2 <= KEPT2 and views[f.id] then
        local k = #chosen + 1
        chosen[k], far[k] = { f = f, d2 = d2, seen = seen }, d2
      end
      if d2 <= CONTACT2 and p.alone and not p.touched and f.mood < STUNNED and self.fought[f.id] ~= f.label
        and abs(f.y - p.y) <= STOREY then p.touched = f end
    end
  end
  p.i = p.i + n
end

-- Of more than there is room for the nearest; the others go.
local function pick(self, p)
  local chosen, far, views, most = p.chosen, p.far, self.views, fiends.DRAWN - self.reserved
  local limit = math.huge
  if #chosen > most then table.sort(far) limit = far[most] end
  local kept, stay = {}, {}
  for i = 1, #chosen do
    local c = chosen[i]
    if c.d2 <= limit and #kept < most and not stay[c.f.id] then kept[#kept + 1], stay[c.f.id] = c, true end
  end
  p.kept, p.gone = kept, {}
  for id in pairs(views) do if not stay[id] then p.gone[#p.gone + 1] = id end end
end

-- ---- battles ----------------------------------------------------------------------------------------------------------

-- Is a battle on, on its way or just over?
function visible:busy()
  return self.touched ~= nil or self.fighting or (self.calm_ms or 0) > self.now
    or self.field ~= nil and (self.field.calm > 0 or self.field.away > 0)
end

-- Asks the game for the battle of a touch: once, until it is over or did not come. fiend: the one touched, or nil.
function visible:fight(label, strike, fiend, player)
  local ok, why = self.api.battle_sync.begin(label, strike)
  if not ok then
    why = tostring(why)
    if self.refused_why ~= why then self.log("a fiend's battle did not begin: " .. why) end
    self.refused_why = why
    self:rest()
    return false
  end
  self.touched = { fiend = fiend, player = player, at = self.now }
  return true
end

-- The fiends stand still for a moment, and nobody has a battle with one.
function visible:rest()
  self.calm_ms = self.now + fiends.CALM_MS
  if self.field and self.room.mode ~= fiends.WANDER_ROOM then self.field.calm = math.max(self.field.calm, fiends.CALM_MS) end
end

-- The game would not begin it after all: it says so later than fight() asked.
function visible:not_begun(why)
  if not self.touched or self.fighting then return end
  self.log("a fiend's battle did not begin: " .. tostring(why))
  self.touched = nil
  self:rest()
end

-- The game's event: "won", "fled" or "lost".
function visible:battle_end(result) if self.touched then self.touched.result = result end end

-- Follows the battle that is on, and sees its end.
local function follow(self, bits)
  local touched = self.touched
  if bit32.band(bits, BATTLE) ~= 0 then
    self.fighting = true
    if self.now < (self.watch_ms or 0) then return end
    self.watch_ms = self.now + 250
    local enemies, label = self.state.enemies, self.state.battle_scene
    local first = enemies and enemies[1]
    if first and label and label > 0 and not self.models[label] then self.models[label] = first.monster_id end
    if touched and not touched.overkill then
      for i = 1, math.min(enemies and #enemies or 0, 8) do if enemies[i].overkill then touched.overkill = true break end end
    end
  elseif self.fighting then
    if bits ~= 0 then return end -- its results are still up
    self.fighting, self.touched = false, nil
    self:rest()
    -- (in a Wander room nobody else had a part in it, and their fiends go on)
    if self.field and self.room.mode ~= fiends.WANDER_ROOM then
      self.moving, self.rows = false, nil -- (the list is another one now)
      if touched then self.field:over(touched.fiend, touched.result, touched.overkill) else self.field:over(nil) end
    end
  elseif touched and self.now - touched.at >= BEGIN_MS then
    self.touched = nil
    self:rest()
  end
end

-- ---- the rule ---------------------------------------------------------------------------------------------------------

-- Tells the others; false when the link takes no more just now.
local function say(self, payload, flags)
  local message = payload and self.room:relay(fiends.CHANNEL, OTHERS, flags, payload)
  return message ~= nil and self.send(message) == true
end

-- Not the host's part any more. The relay keeps our last Set for whoever comes later: an empty one takes its place.
local function give_up(self)
  if not self.field then return end
  self.owes, self.field, self.said_zone, self.touched = fiends.empty(self.said_room or self.here or 0), nil, nil, nil
end

-- The game has its random battles back. When the call raises they are still off, and it is made again (tick).
local function give_back(self)
  if not self.quiet then return end
  self.quiet, self.ask_ms = not pcall(self.api.encounters.set, true), 0
  if self.quiet then self.back_ms = (self.now or 0) + LOOK_MS end
end

-- No fiends (any more). The random battles come first: whatever goes wrong after it, the game has them.
local function off(self)
  give_back(self)
  self.on, self.host, self.set, self.reading, self.target = false, nil, nil, nil, nil
  give_up(self)
  self.touched = nil
  self:hide()
end

-- The mod stops, or this part of it.
function visible:stop()
  off(self)
  if self.owes and self.room:joined() then say(self, self.owes, STICKY) end
  self.owes, self.stopped = nil, true
end

-- The room's events, as lib/room.lua names them; id: the member's, for theirs.
function visible:event(name, id)
  if name == "left" or name == "joined" then
    off(self)
    self:forget()
  elseif name == "member_left" then
    if self.inbox[id] and self.inbox[id].stranger then self.strangers = self.strangers - 1 end
    self.inbox[id], self.absent[id], self.rests[id] = nil, nil, nil
  elseif name == "member_joined" then self.said_zone = nil end -- (the relay kept our last Set for them, not the zone)
  -- (soon, but not on every frame of a flood)
  self.look_ms = math.min(self.look_ms, self.looked_ms + SOON_MS)
end

-- Is there room for something that is done at once? If not, one of the next ticks makes it (`big`), or a flood could
-- keep it out for ever.
local function fits(self, price)
  if self.work + price > self.most then
    self.owed, self.big = self.owed + price, math.max(self.big, price)
    return false
  end
  self.work = self.work + price
  return true
end

-- How many of `n` things there is room for; `owed` says when it is not all.
local function share(self, price, n)
  if n == 0 then return 0 end
  local k = math.floor((self.most - self.work) / price)
  if k >= n then k = n
  else self.owed, k = self.owed + price, math.max(k, 0) end
  self.work = self.work + price * k
  return k
end

-- Reads the zone of the room we are in: its formations and the models they are shown as. On the host it is the fiends' too.
local function read_zone(self)
  self.zone_ms = self.now + ZONE_MS
  local zone, n = fiends.zone_of((self.api.encounters.zone(self.here)))
  self.zone = zone
  self.work = self.work + ZONING_EACH * math.max(n - MOST_LOOKED, 0)
  for _, f in ipairs(zone and zone.formations or {}) do
    local label = zone.map * 0x10000 + f.formation
    if f.monsters and f.monsters[1] and not self.models[label] then self.models[label] = f.monsters[1] end
  end
  if self.field then self.field:zone(zone and zone.map or 0, zone and zone.formations or {}) end
end

-- Are two zones the same to the others? (A room's script may change the weights.)
local function same(a, b)
  if not a or not b or a.map ~= b.map or #a.formations ~= #b.formations then return a == b end
  for i, f in ipairs(a.formations) do
    if f.formation ~= b.formations[i].formation or f.weight ~= b.formations[i].weight then return false end
  end
  return true
end

-- Looks at the rules, the members and the game: do fiends walk?
local function look(self)
  local room, now = self.room, self.now
  -- (they may be 4 KiB, and so about the most that is ever done at once: fiends.WORK. Until then the last ones count.)
  local unread = room:unread()
  if unread and now >= self.settings_ms and fits(self, unread) then
    self.settings_ms, unread = now + SETTINGS_MS, nil
    room:settings()
  end
  local settings = room:known()
  self.rules = settings and settings.values or self.rules
  if not self.rules or not fits(self, LOOK + LOOK_EACH * room:count()) then return end
  self.looked_ms, self.look_ms = now, unread and math.max(self.settings_ms, now) or now + LOOK_MS
  if room.host == 0 and room.pending and room.pending.reason ~= 6 then return end -- it is being settled who hosts
  local rules = self.rules
  local wanted = room.host ~= 0 and (room.mode == fiends.HUNT or rules.overworld_fiends) and self:caps2() ~= 0 and #self:lacking() == 0
  if not wanted then
    if (self.on or self.quiet) and not fits(self, CHANGE + ERASE * self.shown) then self.look_ms = now return end
    if self.on or self.quiet then off(self) end
    return
  end
  local encounters = self.api.encounters
  if now >= self.ask_ms then
    -- (asked again and again: when the player turns network mods off, FFXU lets go of it without a word)
    self.ask_ms = now + AGAIN_MS
    self.quiet = encounters.set(false) == true
    if not self.quiet then if self.on then off(self) end return end
  end
  if not self.quiet then return end
  self.on = true
  -- (nobody's fiends where the game or the player would have no battles; our own "off" is why it says no otherwise)
  local enabled, who = true, nil
  if encounters.enabled then enabled, who = encounters.enabled() end
  self.still = not enabled and who ~= ffxu.id
  local field = self.field
  if not field then return end
  field.max, field.chasing, field.hidden, field.pacing = rules.max_fiends, rules.chasing_fiends, rules.hidden_fiends, rules.flee_and_overkill_pacing
  field.still = self.still
end

-- ---- each frame -------------------------------------------------------------------------------------------------------

-- Everybody who is in our room of the game, as the field takes them.
local function here_now(self)
  local out, room, state = {}, self.room, self.state
  local me = state.leader
  local alone = room.mode == fiends.WANDER_ROOM
  for _, id in ipairs(room.order) do
    local m = room.members[id]
    if m.spectator then -- nobody's prey
    elseif id == room.me then
      local mine = self.mine
      if me.x then
        mine.x, mine.y, mine.z, mine.facing, mine.out = me.x, me.y, me.z, me.yaw or 0,
          state.scene.bits ~= 0 or id == self.hunter or alone and self:busy_alone()
      else mine.out = true end
      if mine.x then mine.id = id out[#out + 1] = mine end
    else
      local p = not m.gone and self.pose(id)
      -- (who has no character just now, as in a battle, says where they last stood: that place is kept clear)
      if p and p.room == self.here then
        local busy, fights, rests = bit32.band(p.state, OUT) ~= 0, bit32.band(p.state, BATTLE) ~= 0, self.rests[id]
        rests = rests ~= nil and rests > self.now
        -- (who fights alone has a rest once they are back from it and its results, as we do: their game begins no battle then)
        if alone and (fights or busy and rests) then self.rests[id] = self.now + fiends.CALM_MS end
        out[#out + 1] = { id = id, x = p.x, y = p.y, z = p.z, facing = p.facing, fights = fights, out = busy or rests or id == self.hunter }
      end
    end
  end
  return out
end

-- Do we play, or only watch?
function visible:plays()
  local us = self.room.members[self.room.me]
  return us ~= nil and not us.spectator
end

-- In a Wander room our own battle does not stop the others' fiends.
function visible:busy_alone() return self.touched ~= nil or (self.calm_ms or 0) > self.now end

-- The host's part and the drawing, in turn; each answers whether it is done, and goes on from there in the next frame.
local jobs = {}

-- A round of the field, begun every STEP_MS and moved on as far as there is work for; answers whether it is over.
local function round(self, alone)
  local field, now, room = self.field, self.now, self.room
  if room.pending or not alone and (self.fighting or self.touched) then
    self.moving = false
    return true
  end
  if not self.moving then
    if now < self.step_ms then return true end
    if not fits(self, ROUND + ROUND_EACH * room:count()) then return false end
    local ms, late = math.min(math.max(now - (self.stepped_ms or now - STEP_MS), 1), LONGEST_STEP), now - self.step_ms
    self.stepped_ms, self.step_ms, self.moving = now, now + STEP_MS - (late < STEP_MS and late or 0), true
    field:round(ms, here_now(self))
  end
  local left = #field.list
  if field.at < left then left = field.at end
  local price, done, touch = MOVE + MOVE_EACH * #field.free, left == 0, nil
  while left > 0 and not touch and fits(self, price) do
    field.tries = 0
    done, touch = field:move(1)
    left = left - 1
    -- (one is in the price; who stands at a wall tries more, and asks for the floor)
    self.work = self.work + TRY * math.max(field.tries - 1, 0)
    if field.asked then self.work, field.asked = self.work + ASK, false end
  end
  if left == 0 and not touch then done = field:move(0) end
  if touch then
    self.moving = false
    self.work = self.work + FIGHT
    if not alone then self:fight(touch.fiend.label, touch.strike, touch.fiend, touch.player)
    -- who touched it has it for themselves
    elseif touch.player ~= room.me then
      field:keep(touch.fiend, touch.player)
      self.rests[touch.player] = now + fiends.CAUGHT_MS + fiends.CALM_MS
    elseif self:fight(touch.fiend.label, touch.strike, nil, touch.player) then field:remove(touch.fiend) end
  elseif not done then return false
  else
    if field:grows() and not fits(self, GROW) then return false end
    field:grow()
    self.moving = false
  end
  self.fresh, self.untold = true, true
  if self.target ~= field.target then self.target, self.chase_ms = field.target, 0 end
  return true
end

-- Tells the others: the zone when it is another, each new fiend, and where all of them are, for a chase with its target too.
local function tell(self)
  local field, now, room, zone = self.field, self.now, self.room, self.zone
  if zone and not self.said_zone then
    if not fits(self, SAY + 130 * #zone.formations) then return false end
    self.said_zone = say(self, fiends.encode{ kind = ZONE, room = self.here, map = zone.map, formations = zone.formations }, STICKY)
  end
  local list, rows = field.list, self.rows
  if not rows then
    if not (self.untold and #list > 0) and now < self.keep_ms then return true end
    if not fits(self, BEGIN) then return false end
    rows = { w = bytes.writer(), i = 0 }
    self.rows, self.untold = rows, false
  end
  local n = share(self, ROW, #list - rows.i)
  for i = rows.i + 1, rows.i + n do row(rows.w, list[i]) end
  rows.i = rows.i + n
  if rows.i < #list then return false end
  local chase = self.target ~= nil and now >= self.chase_ms
  if not fits(self, chase and 2 * SAY or SAY) then return false end
  local body = rows.w:str()
  self.rows = nil
  if chase and say(self, bytes.writer():u8(TARGETED):u16(self.here):u8(#list):bytes(body):u32(self.target):str(), 0) then
    self.chase_ms = now + CHASE_MS
  end
  if say(self, bytes.writer():u8(SET):u16(self.here):u8(#list):bytes(body):str(), STICKY) then
    self.keep_ms, self.said_room = now + KEEP_MS, self.here
  end
  -- (one a time: they seldom come together)
  for i = 1, #list do
    if not list[i].told then
      list[i].told, self.work = say(self, fiends.encode{ kind = SPAWN, id = list[i].id }, 0), self.work + SAY
      break
    end
  end
  return true
end

function jobs.host(self)
  if bit32.band(self.state.scene.bits, LOADING) ~= 0 then return true end
  -- (where they are is told between two rounds, so that no Set holds one fiend twice)
  if not self.rows and not round(self, self.room.mode == fiends.WANDER_ROOM) then return false end
  if self.room.pending then return true end
  return tell(self)
end

-- Draws from the host's field or a guest's last Set. A pass once begun is ended before the next, so that none waits for ever
-- however often news come.
function jobs.draw(self)
  if self.hidden then return true end
  local p = self.pass
  if not p then
    if not self.fresh then return true end
    if not fits(self, BEGIN) then return false end
    local field, set, me = self.field, self.set, self.state.leader
    p = { list = field and { unpack(field.list) } or set and set.fiends or NONE, i = 0, chosen = {}, far = {}, t = field and self.now or set and set.t or 0,
      x = me.x or 0, y = me.y or 0, z = me.z or 0, all = self.hunter ~= nil and self.hunter == self.room.me,
      -- in a Wander room a guest has the battle of the fiend they touch themselves; the host takes it out of the field
      alone = not field and me.x ~= nil and self.room.mode == fiends.WANDER_ROOM and self.state.scene.bits == 0 and self:plays()
        and not self.still and not self:busy_alone() }
    self.fresh, self.pass = false, p
  end
  if not p.kept then
    local left = #p.list - p.i
    local n = share(self, SCAN, left)
    if n > 0 then scan(self, p, n) end
    if n < left or not fits(self, PICK + PICK_EACH * #p.chosen + PICK_SHOWN * self.shown) then return false end
    pick(self, p)
    p.i = 0
  end
  if p.touched then
    if not fits(self, FIGHT) then return false end
    local f, me = p.touched, { x = p.x, z = p.z, facing = self.state.leader.yaw or 0 }
    p.touched = nil
    if self:has(f.label) and self:fight(f.label, fiends.strike(f, me), nil, self.room.me) then self.fought[f.id] = f.label end
  end
  local gone, views = p.gone, self.views
  for i = #gone, #gone - share(self, ERASE, #gone) + 1, -1 do
    erase(self, gone[i], views[gone[i]])
    gone[i] = nil
  end
  if #gone > 0 then return false end
  local n = share(self, DRAW, #p.kept - p.i)
  for i = p.i + 1, p.i + n do
    local c = p.kept[i]
    local v = views[c.f.id]
    if not v then
      v = { marker = "fiend-" .. c.f.id, at = {}, spec = { icon = "ping", over_fog = true, pinned = false } }
      views[c.f.id], self.shown = v, self.shown + 1
    end
    draw(self, v, c.f, c.seen, p.t, self.here)
  end
  p.i = p.i + n
  if p.i < #p.kept then return false end
  self.pass = nil
  return true
end

-- The kind of a Relayed on this channel by its length, for the lengths no other kind has: a look at the text costs by it.
local KINDS = {}
for n = 2, fiends.FIENDS do KINDS[27 + HEAD + EACH * n], KINDS[27 + HEAD + EACH * n + 4] = SET, TARGETED end
-- The lengths at which the text must be looked at, and the kinds somebody waits for. (Not a Zone: it tells what the host's
-- fiends may be, and every game reads the random battles of its place itself.)
local SHORT, HEARD = {}, { [SET] = SET, [TARGETED] = TARGETED, [CARRY] = CARRY }
for size = 28, 27 + HEAD + EACH + 4 do SHORT[size] = true end

-- A message on channel 4 as it comes: the whole Relayed and whom it is from. The newest of each kind and member waits to be
-- read, and the older one is gone, so a flood costs no more than this look.
function visible:offer(from, body)
  local kind, of = KINDS[#body], self.inbox[from]
  if kind and of then -- (what a flood is made of: as short as can be)
    of[kind], of.last, self.taken = body, kind, self.taken + 1
    return
  end
  if not kind then
    kind = SHORT[#body] and HEARD[body:unicode(28)]
    if not kind then return end
  end
  self.taken = self.taken + 1
  if not of then
    -- (who is no member yet may be one whose arrival was not read; so many of those, and no more)
    local stranger = not (self.room.members and self.room.members[from])
    if stranger then
      if self.strangers >= STRANGERS then return end
      self.strangers = self.strangers + 1
    end
    of = { stranger = stranger }
    self.inbox[from] = of
  end
  of[kind] = body
  -- (which of the two came last)
  if kind == SET or kind == TARGETED then of.last = kind end
end

-- The payload of a member's newest message of a kind, once, and the relay's time of it; nil without one.
function visible:take(from, kind)
  local of = self.inbox[from]
  local body = of and of[kind]
  if not body then return nil end
  of[kind] = nil
  local r = bytes.reader(body)
  r:skip(15) -- type u8, from u32, channel u8, flags u8, seq u64
  local t = tonumber(r:u64())
  local payload = r:bytes(r:u32())
  return r:ok() and payload or nil, t
end

-- A guest reads what the host says, the older of a Set and a targeted one first, as far as there is work for; the rest of a
-- long one in the next frame.
local function listen(self)
  local host = self.room.host
  local of = self.inbox[host]
  while true do
    local got = self.reading
    if not got then
      if not of then return end
      local kind = of[SET] and SET
      if of[TARGETED] and (not kind or of.last == SET) then kind = TARGETED end
      if not kind or not fits(self, OPEN) then return end
      local payload, t = self:take(host, kind)
      if payload and #payload > 0 then
        local first = payload:unicode(1)
        got = (first == SET or first == TARGETED) and fiends.open(payload) or nil
        if got then
          got.t = t
          if got.room ~= self.here then got.n, got.kind = 0, SET end -- they walk somewhere else
        end
        self.reading = got
      end
    end
    if got then
      local left = got.n - #got.fiends
      local n = share(self, READ, left)
      local all = false
      if n > 0 or left == 0 then all = got:read(n) end
      if all == false then return end
      self.reading = nil
      if all then
        got.at, self.set, self.fresh = self.now, got, true
        -- (the host counts from 1 again whenever it comes into a room: who is not in this Set is gone for good)
        for id in pairs(self.fought) do
          self.work = self.work + FOUGHT
          if not got.ids[id] then self.fought[id] = nil end
        end
        if got.kind == TARGETED and got.target then self.target, self.target_ms = got.target, self.now + HOLD_MS
        elseif not got.chase then self.target = nil
        elseif self.target then self.target_ms = self.now + HOLD_MS end
      end
    end
  end
end

-- Is a label one of the random battles of the place we are in? The host's word alone sends nobody into a battle.
function visible:has(label)
  local zone = self.zone
  if not zone or math.floor(label / 0x10000) ~= zone.map then return false end
  for _, f in ipairs(zone.formations) do if f.formation == label % 0x10000 then return true end end
  return false
end

local function frame(self)
  local room, state, now = self.room, self.state, self.now
  local bits, here = state.scene.bits, state.room.id
  local hidden = bit32.band(bits, HIDDEN) ~= 0
  local other = room.host ~= self.host and (room.host ~= 0 or not room.pending)
  if (here ~= self.here or hidden and not self.hidden) and not fits(self, CHANGE + ERASE * self.shown) then return end
  if here ~= self.here then
    -- another room of the game: other fiends
    self:hide()
    self.here, self.set, self.reading, self.target, self.touched, self.fighting = here, nil, nil, nil, nil, false
    self.zone, self.zone_ms, self.said_zone, self.fought = nil, 0, nil, {}
    if self.field then self.field = nil self:begin_field() end
  end
  follow(self, bits)
  if now >= self.look_ms then look(self) end
  if self.owes and say(self, self.owes, STICKY) then self.owes = nil end
  if not self.on then return end
  if other then
    -- somebody else moves them now
    if not fits(self, CHANGE + ERASE * self.shown) then return end
    self:hide()
    self.host, self.set, self.reading, self.target, self.fought = room.host, nil, nil, nil, {}
    give_up(self)
    if room:is_host() then
      self.owes = nil
      self:begin_field()
    end
  end
  if hidden ~= self.hidden then
    if hidden then
      self:hide()
      if not self.field then self.target = nil end
    end
    self.hidden, self.fresh = hidden, true
  end
  -- (a room's script may change the weights, which only the host goes by)
  if now >= self.zone_ms and (self.field or not self.zone) and bit32.band(bits, LOADING) == 0 and fits(self, ZONING) then
    local before = self.zone
    read_zone(self)
    if not same(before, self.zone) then self.said_zone = nil end
  end
  if self.field then
    -- each frame begins with the one the last had no room for
    if self.draws then self.draws = jobs.draw(self) and not jobs.host(self)
    else self.draws = jobs.host(self) and not jobs.draw(self) end
    return
  end
  if self.target and now >= self.target_ms then self.target, self.fresh = nil, true end
  if self.set and now - self.set.at >= SILENT_MS then self.set, self.fresh = nil, true end
  if hidden then
    -- (nothing is drawn and nobody runs at us, but who is gone meanwhile must be known when we are back. While a room loads
    -- it waits: the newest may be of the room we come to.)
    if bit32.band(bits, LOADING) == 0 then listen(self) end
    self.target = nil
    return
  end
  if self.draws then
    self.draws = false
    if jobs.draw(self) then listen(self) end
    return
  end
  listen(self)
  self.draws = not jobs.draw(self)
end

-- We host: a field of our own, with the rules as they are.
function visible:begin_field()
  local ground = self.api.field or {}
  self.field = fiends.field{ random = self.random, floor = { nearest = ground.floor_nearest, step = ground.floor_step } }
  self.step_ms, self.stepped_ms, self.moving, self.rows, self.keep_ms, self.chase_ms, self.zone_ms, self.look_ms = 0, nil, false, nil, 0, 0, 0, 0
  self.field.still = true -- until the next look has said otherwise
  if self.zone then self.field:zone(self.zone.map, self.zone.formations) end
end

-- Once a frame, after the poses were read. now: ffxu.clock.ms(). state: ffxu.state. most: the steps it may take (WORK).
-- Answers what it took by its own count; `owed` is what found no room. Whatever goes wrong in here ends the fiends until the
-- next room of players, not the mod, and the game has its random battles back.
function visible:tick(now, state, most)
  if not most then
    most = math.min(math.max(USUAL - OFFER * (self.taken - FEW), LEAST), USUAL)
    local needs = self.big > 0 and math.min(TICK + self.big, fiends.WORK) or 0
    self.behind = needs > most and self.behind + 1 or 0
    if self.behind > PATIENCE then most, self.behind = needs, 0 end
  end
  self.now, self.state, self.most, self.work, self.owed, self.taken, self.big = now, state, most, TICK, 0, 0, 0
  if self.quiet and not self.on and now >= self.back_ms then give_back(self) end
  if self.stopped or not self.room:joined() or self.room.replaying then return self.work end
  if self.broken then
    if self.owes and say(self, self.owes, STICKY) then self.owes = nil end
    return self.work
  end
  local ok, why = pcall(frame, self)
  if not ok then
    self.broken = tostring(why)
    self.log("the fiends stopped: " .. self.broken)
    pcall(off, self)
  end
  return self.work
end

return fiends
