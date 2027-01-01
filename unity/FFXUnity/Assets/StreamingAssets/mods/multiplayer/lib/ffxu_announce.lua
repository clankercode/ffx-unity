-- How FFXU players know each other in a room. Each sends one sticky relay on FFXU's own channel, 0xF0, when it has joined;
-- the relay keeps it for whoever joins later, and every other client drops the channel unread. Who sends none plays another
-- game (the desktop mod, the web version): that member's Pose says what it can do (lib/battle_proto.lua's rules_of). Nobody is
-- left or refused for having sent none.
--
-- Payload: "FFXU", u8 version, u8 count and as many names (u16 length, UTF-8) of battle features, u8 length and the bytes
-- of the game data's hash. A later version only adds to the end: what follows is ignored.
--
-- Version 2: shared battles go by the desktop mod's rules, and are named "coop2" for it (lib/battle_proto.lua, which also says
-- who may share a battle with whom). The payload is the same.
local bytes = ffxu.bytes
local announce = {}
announce.__index = announce

announce.MAGIC, announce.VERSION = "FFXU", 2
-- The battle features this game can play and its data's hash, as lib/battle_proto.lua sets them: none without
-- ffxu.battle_sync, so nobody may count on one.
announce.FEATURES, announce.DATA_HASH = {}, ""
-- The modes besides Wander this version shares battles in: Co-op, and with fiend seats (FIENDS) Fiend Master.
announce.COOP, announce.FIEND_MASTER = 1, 2
announce.FIENDS = false
-- "Too fast" from the relay within SAID_MS of our announce may mean that it dropped it unread: it goes out again AGAIN_MS
-- later. (The relay does not say which message it dropped. Said twice does no harm: a sticky relay replaces the last.)
announce.SAID_MS, announce.AGAIN_MS = 3000, 1000
-- The most features one announce may name: more is no announce.
announce.MOST = 16

function announce.encode(features, data_hash)
  local w = bytes.writer()
  w:bytes(announce.MAGIC):u8(announce.VERSION):u8(#features)
  for _, name in ipairs(features) do w:str16(name) end
  return w:u8(#data_hash):bytes(data_hash):str()
end

-- { version, features = { name = true }, data_hash }, or nil when it is no announce.
function announce.decode(payload)
  local r = bytes.reader(payload)
  if r:bytes(4) ~= announce.MAGIC then return nil end
  local out = { version = r:u8(), features = {} }
  local count = r:u8()
  if count > announce.MOST then return nil end
  for _ = 1, count do
    local name = r:str16()
    if not r:ok() then return nil end
    out.features[name] = true
  end
  out.data_hash = r:bytes(r:u8())
  if not r:ok() or out.version == 0 then return nil end
  return out
end

-- room: a lib/room.lua room. send(message). clock(): milliseconds that only go up.
function announce.new(room, send, clock) return setmetatable({ room = room, send = send, clock = clock }, announce) end

-- Tells the room, once: when the join's replay is over. An announce the link refuses (its rate, a full queue) stays owed
-- and goes out from tick().
function announce:say()
  self.owed = self.room:joined()
  self:pay()
end

function announce:pay()
  if not self.owed or self.not_before and self.clock() < self.not_before then return end
  local m = self.room:relay(self.room.ANNOUNCE, 0, 1, announce.encode(announce.FEATURES, announce.DATA_HASH))
  if not m or self.send(m) then self.owed, self.not_before, self.said_ms = false, nil, self.clock() end
end

-- The relay dropped a message of ours for its rate. True when that may have been the announce, which is then owed again.
function announce:dropped()
  local now = self.clock()
  if not self.said_ms or now - self.said_ms > announce.SAID_MS then return false end
  self.owed, self.not_before, self.said_ms = true, now + announce.AGAIN_MS, nil
  return true
end

-- May this version stay in a room of this mode? In one of shared battles only when this game can play them.
function announce.plays(mode, wander)
  return mode == wander or #announce.FEATURES > 0 and (mode == announce.COOP or announce.FIENDS and mode == announce.FIEND_MASTER)
end

-- A payload from a member (the room's "announce" event). One that does not read marks nobody.
function announce:heard(member, payload)
  local said = announce.decode(payload)
  if said then member.ffxu = said end
  return said ~= nil
end

function announce:reset() self.owed, self.not_before, self.said_ms = false, nil, nil end

-- Once a frame.
function announce:tick() self:pay() end

return announce
