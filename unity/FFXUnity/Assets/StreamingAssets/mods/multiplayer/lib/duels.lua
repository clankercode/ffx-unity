-- Duels: a player's party against another player's, agreed on channel 9 of the relay. This file has the messages, the
-- records that travel, and the way from a challenge to the battle's Start. It draws nothing and fights nothing.
--
-- Nothing joins it to the mod yet: until the game can fight a duel, main.lua drops the channel and claims no capability.
local bytes = ffxu.bytes
local duels = {}
duels.__index = duels

duels.CHANNEL = 9

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end

-- ---- channel 9, the messages -------------------------------------------------------------------------------------------

-- Little-endian, to everyone in the room (the sender too), never kept. Every one is its kind u8 and its duel's id u32, and
-- then: 1 Challenge: to u32, mode u8, bracket u8, flags u8, starter u8, recipe u16. 2 Accept: starter u8, recipe u16.
-- 3 Decline: reason u8. 4 Pick: seq u8, chr u8. 5 Records: n u8, length u32, a team in raw deflate. 6 Rematch and
-- 7 Ready: nothing more. Rematch is reserved: it reads, and nobody acts on it.
duels.CHALLENGE, duels.ACCEPT, duels.DECLINE, duels.PICK, duels.RECORDS, duels.REMATCH, duels.READY = 1, 2, 3, 4, 5, 6, 7

-- Why a Decline: the last three are a reader's findings, WITHDRAWN any player's own way out.
duels.DECLINED, duels.TIMEOUT, duels.BUSY, duels.LEFT, duels.UNSUPPORTED = 0, 1, 2, 3, 4
duels.WITHDRAWN, duels.BAD_RECORDS, duels.SHARED_SAVE, duels.UPDATE_NEEDED = 5, 6, 7, 8

-- A Challenge's flag for the records' layout of today (version 2 of a team).
duels.RECORDS_V2 = 1
-- The Pick of a player with nobody left to choose.
duels.PASS = 0xFF

local SIZES = {
  [duels.CHALLENGE] = 15, [duels.ACCEPT] = 8, [duels.DECLINE] = 6, [duels.PICK] = 7, [duels.REMATCH] = 5, [duels.READY] = 5,
}
-- What comes before the deflated team in Records, and the most that team may have packed and unpacked (three records with
-- sixteen weapons and sixteen pieces of armour each).
local RECORDS_HEAD, MOST_PACKED, MOST_TEAM = 10, 4096, 3211
local LAST_CHARACTER, MOST_IN_TEAM = 6, 3

-- The payload of a message { kind, id, ... } (a Records' team as raw bytes), or nil and why: nothing goes out that a reader
-- would refuse.
function duels.encode(m)
  local kind = m.kind
  if not SIZES[kind] and kind ~= duels.RECORDS then return nil, "no such kind of message" end
  if not whole(m.id, 0xFFFFFFFF) or m.id == 0 then return nil, "the id is no duel's" end
  local w = bytes.writer():u8(kind):u32(m.id)
  if kind == duels.CHALLENGE then
    if not (whole(m.to, 0xFFFFFFFF) and whole(m.mode, 0xFF) and whole(m.bracket, 0xFF) and whole(m.flags, 0xFF)
      and whole(m.starter, 0xFF) and whole(m.recipe, 0xFFFF)) then return nil, "a challenge's field does not fit" end
    w:u32(m.to):u8(m.mode):u8(m.bracket):u8(m.flags):u8(m.starter):u16(m.recipe)
  elseif kind == duels.ACCEPT then
    if not (whole(m.starter, 0xFF) and whole(m.recipe, 0xFFFF)) then return nil, "an answer's field does not fit" end
    w:u8(m.starter):u16(m.recipe)
  elseif kind == duels.DECLINE then
    if not whole(m.reason, duels.UPDATE_NEEDED) then return nil, "no such reason" end
    w:u8(m.reason)
  elseif kind == duels.PICK then
    if not whole(m.seq, 0xFF) or not whole(m.chr, LAST_CHARACTER) and m.chr ~= duels.PASS then return nil, "no such pick" end
    w:u8(m.seq):u8(m.chr)
  elseif kind == duels.RECORDS then
    if not whole(m.n, MOST_IN_TEAM) or m.n == 0 then return nil, "a team has one to three characters" end
    if type(m.team) ~= "string" or #m.team > MOST_TEAM then return nil, "that is no team" end
    local packed = bytes.deflate(m.team)
    if #packed > MOST_PACKED then return nil, "the team is too long" end
    w:u8(m.n):u32(#packed):bytes(packed)
  end
  return w:str()
end

local function u32(a, b, c, d) return a + b * 0x100 + c * 0x10000 + d * 0x1000000 end

-- The message in a payload, or nil and why. Each has one length and no tail. A Records' team comes unpacked, as raw bytes
-- (decode_team reads it): exactly one stream, which ends where the message does and stops at the longest team there is.
-- (A short message is looked at as characters, all at once: a reader's call for every field takes three times the work.)
function duels.decode(payload)
  local size = #payload
  if size > RECORDS_HEAD + MOST_PACKED then return nil, "it is too long" end
  local kind, i0, i1, i2, i3, a, b, c, d, e, f, g, h, i, j = payload:unicode(1, SIZES[duels.CHALLENGE])
  if kind == duels.RECORDS then
    if size <= RECORDS_HEAD then return nil, "it is cut short" end
  elseif not SIZES[kind] then return nil, "no such kind of message"
  elseif size ~= SIZES[kind] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  local m = { kind = kind, id = u32(i0, i1, i2, i3) }
  if m.id == 0 then return nil, "the id is no duel's" end
  if kind == duels.CHALLENGE then
    m.to, m.mode, m.bracket, m.flags, m.starter, m.recipe = u32(a, b, c, d), e, f, g, h, i + j * 0x100
  elseif kind == duels.ACCEPT then m.starter, m.recipe = a, b + c * 0x100
  elseif kind == duels.DECLINE then
    if a > duels.UPDATE_NEEDED then return nil, "no such reason" end
    m.reason = a
  elseif kind == duels.PICK then
    if b > LAST_CHARACTER and b ~= duels.PASS then return nil, "no such character" end
    m.seq, m.chr = a, b
  elseif kind == duels.RECORDS then
    if a == 0 or a > MOST_IN_TEAM then return nil, "a team has one to three characters" end
    if u32(b, c, d, e) ~= size - RECORDS_HEAD then return nil, "records: the length is not the stream's" end
    local team, why = bytes.inflate(payload:sub(RECORDS_HEAD + 1), MOST_TEAM)
    if not team then return nil, "records: " .. why end
    m.n, m.team = a, team
  end
  return m
end

return duels
