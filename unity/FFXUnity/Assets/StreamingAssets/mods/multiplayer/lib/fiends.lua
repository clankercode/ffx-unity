-- Visible fiends: the random battles of a room as fiends that walk about in it, the same ones for every player. The room's
-- host moves them (fiends.field) and says where they are on channel 4, the others draw what it says, and who is touched by
-- one has the battle. Here are the messages, the fiends' own rules as plain Lua, and what joins both to the game.
--
-- Payloads, little-endian. A Set (kind 1, sticky): u8 1, u16 room, u8 n, then n fiends of 28 bytes: u16 id, u32 label
-- (map * 65536 + formation), f32 x y z facing, u8 mood, u32 hunter, u8 hidden. A targeted Set (6): the same with u8 6, and
-- after the last fiend one u32, the player they all chase. Spawn (3): u16 id. Zone (4, sticky): u16 room, u16 map, u8 n,
-- n of u8 formation, u8 weight. Carry (5, a Hunt's hunter to the host): u8 formation. Kind 2 is retired.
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

-- ---- the messages ----------------------------------------------------------------------------------------------------

-- A Set that is read a few fiends at a time: { kind, room, fiends, target }, whole once read() has answered true.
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
  return setmetatable({ kind = kind, room = room, fiends = {}, n = n, reader = r }, set)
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
    f.hidden = hidden == 1
    list[i] = f
  end
  if #list < self.n then return false end
  if self.kind == TARGETED then self.target = r:u32() end
  self.reader = nil
  return true
end

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end
local function place(v) return type(v) == "number" and abs(v) <= FAR end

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

write[SET] = function(m)
  local list = m.fiends
  if not (whole(m.room, 0xFFFF) and type(list) == "table" and #list <= fiends.FIENDS) then return nil end
  if m.kind == TARGETED and not whole(m.target, 0xFFFFFFFF) then return nil end
  local w = bytes.writer():u8(m.kind):u16(m.room):u8(#list)
  for i = 1, #list do
    local f = list[i]
    local hunter = f.hunter or 0
    if not (whole(f.id, 0xFFFF) and whole(f.label, 0xFFFFFFFF) and place(f.x) and place(f.y) and place(f.z) and place(f.facing)
      and whole(f.mood, 4) and whole(hunter, 0xFFFFFFFF)) then return nil end
    w:u16(f.id):u32(f.label):f32(f.x):f32(f.y):f32(f.z):f32(f.facing):u8(f.mood):u32(hunter):u8(f.hidden and 1 or 0)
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

return fiends
