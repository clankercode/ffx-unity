-- Duels: a player's party against another player's, agreed on channel 9 of the relay. This file has the messages, the
-- records that travel, and the way from a challenge to the battle's Start. It draws nothing and fights nothing.
--
-- Nothing joins it to the mod yet: until the game can fight a duel, main.lua drops the channel and claims no capability.
local bytes = ffxu.bytes
local duels = {}
duels.__index = duels

duels.CHANNEL = 9

-- The bytes that build(w, value) writes, when decode() takes them back; else nil and why. So the rules stand once, in the
-- decoders, and nothing goes out that a reader would refuse. (The writer raises on a value its field does not hold.)
local function written(build, decode, value)
  local w = bytes.writer()
  local ok, why = pcall(build, w, value)
  if not ok then return nil, "it does not fit: " .. tostring(why) end
  local raw = w:str()
  ok, why = decode(raw)
  if not ok then return nil, why end
  return raw
end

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

local function build_message(w, m)
  local kind = m.kind
  w:u8(kind):u32(m.id)
  if kind == duels.CHALLENGE then w:u32(m.to):u8(m.mode):u8(m.bracket):u8(m.flags):u8(m.starter):u16(m.recipe)
  elseif kind == duels.ACCEPT then w:u8(m.starter):u16(m.recipe)
  elseif kind == duels.DECLINE then w:u8(m.reason)
  elseif kind == duels.PICK then w:u8(m.seq):u8(m.chr)
  elseif kind == duels.RECORDS then
    local packed = bytes.deflate(m.team)
    w:u8(m.n):u32(#packed):bytes(packed)
  end
end

-- The payload of a message, a table as decode() gives one (a Records' team as raw bytes), or nil and why.
function duels.encode(m) return written(build_message, duels.decode, m) end

-- ---- a team's records, and the opponent block of a duel's Start ----------------------------------------------------------

-- A team, as Records carry it and as the opponent block ends: u8 2 (the layout's version), u8 n (1 to 3), n records, the
-- commands the party shares (32 bytes), the bag: 112 item ids u16, then 112 counts u8. A record: chr u8, ply_save (148
-- bytes), the weapon and the armour worn (22 bytes each, all 0 for none), the abilities learnt (12), the name (20), the
-- sums, u8 n and n weapons owned, u8 n and n pieces of armour (22 bytes each, sixteen of a kind at most). Sums: what the
-- character's own grid gives, already cut to the bracket: hp u32, mp u32, eight stats u8 (Str Def Mag MDef Agi Luck Eva Acc).
-- Everything but the numbers named here stays the raw bytes it is, the owned pieces of a kind as one string: they are the
-- game's own.
duels.TEAM_VERSION = 2
-- The stage every duel is fought on: map << 16 | formation.
duels.STAGE_LABEL = 0x01A90005

local PIECE, MOST_PIECES, SHARED, BAG_IDS, BAG_COUNTS = 0x16, 16, 0x20, 0xE0, 0x70
local PARTS = { { "ply_save", 0x94 }, { "weapon", PIECE }, { "armour", PIECE }, { "abi_map", 12 }, { "name", 0x14 } }
-- The game keeps the sums' HP and MP as signed numbers, never below 0.
local MOST_SUM = 0x7FFFFFFF
-- Where a ply_save names the weapon and the armour worn, a character of the string each, and what it says for none.
local WORN, NOTHING_WORN = 0x2D + 1, 0xFF
local MOST_BLOCK = MOST_TEAM + 11 + 16 * MOST_IN_TEAM

local function read_sums(r, into)
  into.hp, into.mp = r:u32(), r:u32()
  into.stats = { r:u8(), r:u8(), r:u8(), r:u8(), r:u8(), r:u8(), r:u8(), r:u8() }
  return into.hp <= MOST_SUM and into.mp <= MOST_SUM and into or nil
end

local function read_pieces(r)
  local n = r:u8()
  return n <= MOST_PIECES and r:bytes(n * PIECE) or nil
end

local function read_record(r)
  local record = { chr = r:u8() }
  if record.chr > LAST_CHARACTER then return nil, "no such character" end
  for i = 1, #PARTS do record[PARTS[i][1]] = r:bytes(PARTS[i][2]) end
  if not read_sums(r, record) then return nil, "sums below 0" end
  record.weapons = read_pieces(r)
  record.armours = record.weapons and read_pieces(r)
  if not record.armours then return nil, "more than " .. MOST_PIECES .. " pieces of a kind" end
  -- the piece worn leads the ones owned
  local weapon, armour = record.ply_save:unicode(WORN, WORN + 1)
  if weapon ~= NOTHING_WORN and record.weapons:sub(1, PIECE) ~= record.weapon
    or armour ~= NOTHING_WORN and record.armours:sub(1, PIECE) ~= record.armour then
    return nil, "what is worn is not the first owned"
  end
  return record
end

-- The team { records, shared, bag_ids, bag_counts } in its raw bytes, or nil and why. No count in it is followed further than
-- its limit, and no byte is left over.
function duels.decode_team(raw)
  if #raw > MOST_TEAM then return nil, "the team is too long" end
  local r = bytes.reader(raw)
  local version, n = r:u8(), r:u8()
  if version ~= duels.TEAM_VERSION then return nil, "a team of version " .. version end
  if n == 0 or n > MOST_IN_TEAM then return nil, "a team has one to three characters" end
  local records, seen = {}, {}
  for i = 1, n do
    local record, why = read_record(r)
    if not r:ok() then return nil, "the team is cut short" end
    if not record then return nil, why end
    if seen[record.chr] then return nil, "a character is there twice" end
    records[i], seen[record.chr] = record, true
  end
  local team = { records = records, shared = r:bytes(SHARED), bag_ids = r:bytes(BAG_IDS), bag_counts = r:bytes(BAG_COUNTS) }
  if not r:ok() then return nil, "the team is cut short" end
  if r:left() > 0 then return nil, "bytes after the team" end
  return team
end

-- `count` bytes, no more and no less, or an error for written() to catch.
local function put(w, s, count)
  if #s ~= count then error("a part has " .. #s .. " bytes, not " .. count, 0) end
  w:bytes(s)
end

local function put_sums(w, sums)
  w:u32(sums.hp):u32(sums.mp)
  for i = 1, 8 do w:u8(sums.stats[i]) end
end

local function put_pieces(w, owned) w:u8(#owned / PIECE):bytes(owned) end

local function build_team(w, team)
  w:u8(duels.TEAM_VERSION):u8(#team.records)
  for _, record in ipairs(team.records) do
    w:u8(record.chr)
    for i = 1, #PARTS do put(w, record[PARTS[i][1]], PARTS[i][2]) end
    put_sums(w, record)
    put_pieces(w, record.weapons)
    put_pieces(w, record.armours)
  end
  put(w, team.shared, SHARED)
  put(w, team.bag_ids, BAG_IDS)
  put(w, team.bag_counts, BAG_COUNTS)
end

-- The raw bytes of a team, or nil and why.
function duels.encode_team(team) return written(build_team, duels.decode_team, team) end

-- The opponent block of a Start whose rules have the duel bit: { mode, bracket, id, chars, flags, sums, team }, or nil and why
-- it is no duel. `chars` are the challenger's characters in the order they were picked, `sums` theirs (their records are the
-- Start's own save block), `team` the other player's. On the wire: mode u8 (0, party against party; the others are
-- reserved), bracket u8, id u32, u8 n, n chr u8, flags u8 (0; bit 0 is kept for aeons), n sums, the team. `raw` is the block
-- alone: the Start goes on with the two bytes of its encounter, which its own reader takes off the end.
function duels.decode_block(raw)
  if #raw > MOST_BLOCK then return nil, "the block is too long" end
  local r = bytes.reader(raw)
  local block = { mode = r:u8(), bracket = r:u8(), id = r:u32(), chars = {}, sums = {} }
  local n, seen = r:u8(), {}
  if block.mode ~= 0 then return nil, "no such mode" end
  if block.id == 0 then return nil, "the id is no duel's" end
  if n == 0 or n > MOST_IN_TEAM then return nil, "a team has one to three characters" end
  for i = 1, n do
    local chr = r:u8()
    if chr > LAST_CHARACTER or seen[chr] then return nil, "no such character, or one twice" end
    block.chars[i], seen[chr] = chr, true
  end
  block.flags = r:u8()
  if block.flags ~= 0 then return nil, "flags of a later version" end
  for i = 1, n do
    block.sums[i] = read_sums(r, {})
    if not block.sums[i] then return nil, "sums below 0" end
  end
  if not r:ok() then return nil, "the block is cut short" end
  local team, why = duels.decode_team(r:bytes())
  if not team then return nil, why end
  for _, record in ipairs(team.records) do
    if seen[record.chr] then return nil, "a character is on both teams" end
  end
  block.team = team
  return block
end

local function build_block(w, block)
  w:u8(block.mode):u8(block.bracket):u32(block.id):u8(#block.chars)
  for _, chr in ipairs(block.chars) do w:u8(chr) end
  w:u8(block.flags)
  for i = 1, #block.chars do put_sums(w, block.sums[i]) end
  build_team(w, block.team)
end

-- The bytes of an opponent block, or nil and why.
function duels.encode_block(block) return written(build_block, duels.decode_block, block) end

return duels
