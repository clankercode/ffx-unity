-- Duels: a player's party against another player's, agreed on channel 9 of the relay. This file has the messages, the
-- records that travel, and the way from a challenge to the battle's Start. It draws nothing and fights nothing.
--
-- lib/extras.lua joins it to the mod once the game can fight a duel: until then the room drops the channel and nothing is claimed.
local Pose = require("lib.pose")
local bytes = ffxu.bytes
local duels = {}
duels.__index = duels

duels.CHANNEL = 9

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end

-- The bytes that build(w, value) writes, or nil and why. (The writer raises on a value its field does not hold.)
local function built(build, value)
  local w = bytes.writer()
  local ok, why = pcall(build, w, value)
  if not ok then return nil, "it does not fit: " .. tostring(why) end
  return w:str()
end

-- The same, when decode() takes them back. So the rules stand once, in the decoders, and nothing goes out that a reader would
-- refuse.
local function written(build, decode, value)
  local raw, why = built(build, value)
  if not raw then return nil, why end
  local ok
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

-- Why a Decline: the last three are a reader's findings, WITHDRAWN any player's own way out. One of a later version reads too,
-- and is a no like any other.
duels.DECLINED, duels.TIMEOUT, duels.BUSY, duels.LEFT, duels.UNSUPPORTED = 0, 1, 2, 3, 4
duels.WITHDRAWN, duels.BAD_RECORDS, duels.SHARED_SAVE, duels.UPDATE_NEEDED = 5, 6, 7, 8

-- A Challenge's flag for the records' layout of today (version 2 of a team).
duels.RECORDS_V2 = 1
-- FFXU's own flag of an opponent block: whom Auto-Life brings back is not out, and their team fights on. By the desktop mod's
-- rule, which all others play by, a team has lost the moment its last one falls. They refuse a block with a flag, so it is set
-- only for a player whose FFXU said "duel_auto_life" in its announce.
duels.AUTO_LIFE = 0x80
-- The Pick of a player with nobody left to choose.
duels.PASS = 0xFF

local SIZES = {
  [duels.CHALLENGE] = 15, [duels.ACCEPT] = 8, [duels.DECLINE] = 6, [duels.PICK] = 7, [duels.REMATCH] = 5, [duels.READY] = 5,
}
-- What comes before the deflated team in Records, and the most that team may have packed and unpacked (three records with
-- sixteen weapons and sixteen pieces of armour each).
local RECORDS_HEAD, MOST_PACKED, MOST_TEAM = 10, 4096, 3211
local LAST_CHARACTER, MOST_IN_TEAM = 6, 3
-- The longest message that is no Records, and the length that only a Decline has.
local MOST_SHORT, A_NO = SIZES[duels.CHALLENGE], SIZES[duels.DECLINE]
-- (the same for who routes the channel, and the longest message there is)
duels.SHORT, duels.LONGEST = MOST_SHORT, RECORDS_HEAD + MOST_PACKED

local function u32(a, b, c, d) return a + b * 0x100 + c * 0x10000 + d * 0x1000000 end

-- The message in a payload, or nil and why. Each has one length and no tail. A Records' team comes unpacked, as raw bytes
-- (decode_team reads it): exactly one stream, which ends where the message does and stops at the longest team there is.
-- (A short message is looked at as characters, all at once: a reader's call for every field takes three times the work.)
function duels.decode(payload)
  local size = #payload
  if size > RECORDS_HEAD + MOST_PACKED then return nil, "it is too long" end
  local kind, i0, i1, i2, i3, a, b, c, d, e, f, g, h, i, j = payload:unicode(1, MOST_SHORT)
  if kind == duels.RECORDS then
    if size <= RECORDS_HEAD then return nil, "it is cut short" end
  elseif not SIZES[kind] then return nil, "no such kind of message"
  elseif size ~= SIZES[kind] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  local m = { kind = kind, id = u32(i0, i1, i2, i3) }
  if kind == duels.CHALLENGE then
    m.to, m.mode, m.bracket, m.flags, m.starter, m.recipe = u32(a, b, c, d), e, f, g, h, i + j * 0x100
  elseif kind == duels.ACCEPT then m.starter, m.recipe = a, b + c * 0x100
  elseif kind == duels.DECLINE then m.reason = a
  elseif kind == duels.PICK then m.seq, m.chr = a, b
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
-- Where duels take place, as the game labels a battle: its map in the upper half, its formation in the lower.
duels.STAGE_LABEL = 0x01A90005

local PIECE, MOST_PIECES, SHARED, BAG_IDS, BAG_COUNTS = 0x16, 16, 0x20, 0xE0, 0x70
local PARTS = { { "ply_save", 0x94 }, { "weapon", PIECE }, { "armour", PIECE }, { "abi_map", 12 }, { "name", 0x14 } }
-- The game keeps the sums' HP and MP as signed numbers, never below 0.
local MOST_SUM = 0x7FFFFFFF
-- Where a ply_save names the weapon and the armour worn, a character of the string each: a slot of the 200 a save has, or none.
local WORN, NOTHING_WORN, SLOTS = 0x2D + 1, 0xFF, 200
local EMPTY_PIECE = ("\0"):rep(PIECE)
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
-- it is no duel. `chars`: whom the challenger picked, first pick first. `sums`: what the grid gives each of those; the rest of
-- them comes earlier in the Start, inside its save. `team`: all of the accepter's side. On the wire: mode u8 (0, party against
-- party; the others are reserved), bracket u8, id u32, u8 n, n chr u8, flags u8 (0 or
-- AUTO_LIFE; bit 0 is kept for aeons), n sums, the team. `raw` is the block alone: the Start goes on with the two bytes of its encounter, which its own reader takes off the end.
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
  if block.flags ~= 0 and block.flags ~= duels.AUTO_LIFE then return nil, "flags of a later version" end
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

-- ---- the draft -----------------------------------------------------------------------------------------------------------

-- Whose turn each pick is: "a" the challenger's team, "b" the other player's.
duels.ORDER = { "a", "b", "b", "a", "a", "b" }

-- A draft with nobody picked: `seq` picks made, the characters of each team in the order they were picked, who is taken, and
-- `log`, every pick as it came (a PASS too).
function duels.draft() return { seq = 0, a = {}, b = {}, taken = {}, log = {} } end

-- Makes a pick; true, or false and why not ("done", "turn", "seq", "character", "taken"), and then nothing has changed. After
-- the sixth the draft is `done`, and `failed` when a team has nobody.
function duels.take_pick(draft, side, seq, chr)
  if draft.done then return false, "done" end
  if side ~= duels.ORDER[draft.seq + 1] then return false, "turn" end
  if seq ~= draft.seq then return false, "seq" end
  if chr ~= duels.PASS then
    if not whole(chr, LAST_CHARACTER) then return false, "character" end
    if draft.taken[chr] then return false, "taken" end
    draft[side][#draft[side] + 1], draft.taken[chr] = chr, true
  end
  draft.seq, draft.log[seq + 1] = seq + 1, chr
  draft.done = draft.seq == #duels.ORDER
  draft.failed = draft.done and (#draft.a == 0 or #draft.b == 0)
  return true
end

-- The pick of a player who made none: their front line first, then the lowest there is, else a pass. party: `pool`, a set of
-- the characters they have now, and `front`, the three in front (0xFF for nobody).
function duels.auto_pick(party, taken)
  for i = 1, 3 do
    local chr = party.front[i]
    if chr and party.pool[chr] and not taken[chr] then return chr end
  end
  for chr = 0, LAST_CHARACTER do if party.pool[chr] and not taken[chr] then return chr end end
  return duels.PASS
end

-- ---- from a challenge to the Start ---------------------------------------------------------------------------------------

-- A Pose's capabilities: this game plays duels; and its player takes none now (which counts only beside the first).
duels.CAPS_PVP, duels.CAPS_DUELS_OFF = 0x40, 0x80
local CAPS_PARITY, CAPS_PARITY2 = 0x02, 0x04
-- The state bits of a Pose whose player cannot take a challenge now, besides a battle: their game would answer that it is busy.
local THEIRS_BUSY = Pose.MENU + Pose.CUTSCENE + Pose.DIALOG + Pose.LOADING + Pose.NO_PLAYER
-- The bits of a Start's rules that those two stand for. The first is a must: without it the two games' random numbers part.
local RULE_PARITY, RULE_PARITY2, RULE_NO_CUES = 1, 2, 0x80
-- The bit of a Start's rules for a duel. With a rally call, pursuers or a full party beside it the Start is an error.
duels.RULE = 0x20
function duels.is_duel(rules) return bit32.band(rules, 0x3C) == duels.RULE end

-- The levels the stats may be cut to; 0 is no cut.
duels.BRACKETS = { [0] = true, [30] = true, [50] = true, [70] = true, [100] = true }

-- Reasons of the battle channel's Dropped that a duel gives or reads: the player left; no load of the challenger's; no Go for
-- the other; a timeout only proposed, which a Go the relay ordered first makes void (its second number is the reason proposed);
-- no room for a battle now; a duel's Start refused; the opponent fell silent.
duels.DROP_LEFT, duels.DROP_NO_LOAD, duels.DROP_NO_GO, duels.DROP_PROPOSED = 1, 5, 6, 8
duels.DROP_BUSY, duels.DROP_REFUSED, duels.DROP_SILENT = 9, 10, 11

-- How long, in milliseconds: an answer, and the challenger's wait for it (longer, for a yes of the last moment is still on its
-- way, and the other clock began later too); a pick; the records; both Readies; from those to the Start, and until the challenger
-- gives it up, and the other player; the load. A message of the other player's may come STALL_MS past its time.
duels.CHALLENGE_MS, duels.OFFER_MS = 20000, 22000
duels.PICK_MS, duels.RECORDS_MS, duels.PREVIEW_MS, duels.STALL_MS = 15000, 15000, 30000, 10000
duels.COUNTDOWN_MS, duels.START_MS, duels.NO_START_MS, duels.LOAD_MS = 3000, 30000, 33000, 120000

-- How long an opponent may say nothing in the fight: twice the room's time for a turn (`seconds`, 0 for none).
function duels.silence_ms(seconds) return seconds == 0 and 90000 or math.max(20000, seconds * 2000) end

-- What a frame reads at most: HEARD messages of a duelist (in a whole duel each sends seven), STRANGER of anybody else (a
-- challenge, taken back, and another) and STRANGERS of all of those together, so that no crowd drowns the two. The rest of a
-- flood is lost unread. One challenge a frame is looked into, and none in a frame that did a piece of dear work (WORK below).
-- A no that says nothing here is passed over and pushes nothing out: one of ours that comes back, and the opponent's to
-- somebody else (the desktop mod answers every challenge at once, so whoever keeps asking them has us hear a no each time).
-- Dear work waits for a light frame: at most CALM messages of the opponent, where PASSED of those noes weigh as much as one,
-- and fewer than STRANGERS of the others. When it was the others who made it wait, the next frame reads none of theirs: a
-- crowd that never stops holds a duel up by a frame a piece. An opponent who never stops holds up only their own duel, until
-- its time is up; with noes alone that takes over CALM * PASSED in every frame, and the relay lets a member send 300 messages
-- a second.
local HEARD, STRANGER, STRANGERS, CALM, PASSED = 8, 3, 8, 2, 8
-- The time between two noes to the same player, one no a frame. (Only the last challenge of a player is answered.)
local AGAIN_MS = 500

local EVERYONE = 0xFFFFFFFF

-- deps, all of the game and the mod:
--   room               a lib/room.lua room
--   clock()            milliseconds that only go up
--   duels_supported    true once the game can fight a duel. Until then nothing is claimed, and nothing on the channel read,
--                      sent or answered.
--   relay(channel, target, flags, payload)   true, or false and why
--   caps(id)           the capabilities in a member's last Pose, nil without one; ours for our own id. A duel needs the parity
--                      rules (0x02) of both, so our Pose has to claim them too.
--   state(id)          the state bits in a member's last Pose, nil without one (may be missing: nobody is known to be busy)
--   busy()             in a battle, a scene or a menu
--   shared_save()      the party is a host's, from a shared battle
--   shared_battle()    a shared battle of the room runs, whoever is in it (may be missing: none does)
--   no_cues()          may the hash of this duel leave the sound cues out: does every game in the room say so? (may be missing: no)
--   auto_life(id)      do our game and this player's both know AUTO_LIFE? (may be missing: no)
--   playable(team)     can the game load a team, given as raw bytes? True, or false and why. (may be missing: what is asked here is
--                      then all that is)
--   party()            { pool, front }, as auto_pick() has it
--   team(chars, bracket)   our team's records for the characters picked, cut to the bracket: raw bytes, or a table as decode_team()
--                      gives. The records are in the order of `chars` (the order of the picks, not the party's), and each wears a
--                      weapon. Any other team, or nil, calls the duel off.
--   start(start)       the challenger's game enters the stage and sends the Start; true, or false and why. start: id, label,
--                      rules (the duel's bit and the parity bits both advertise), challenger, accepter, seats (a player's id
--                      for each character), block (the opponent block's bytes). A save changed since the preview (gear, a
--                      name, an item used, a shared command) gets the Start refused, so look first, and answer false for one.
--   drop(reason, of)   sends a Dropped of the duel's battle, to everyone: its two numbers (`of` is 0 but for a proposal: 8 of 6);
--                      true when the link took it
--   on(event, what)    a phase's name and the duel, whenever something of it changed; "closed" and how it ended: id, phase,
--                      other, `reason` (a Decline's; nil for a battle that could not start or is over), `by` (who ended it),
--                      `winner` (a player's id, of a fight that was won)
--
-- `duel` is the one duel this player is in, or nil: id, phase, other, challenger, accepter, bracket, draft, teams (a, b), raws
-- (the bytes of those two, as Records had them), ready (by player). `duels_off` is the player's own switch. The phases:
--   offered    we challenged and wait             asked      they did, and our player has not answered
--   draft      picks in turn                      records    each side's go to the other
--   preview    both teams are there to look at    armed      both said Ready: the countdown, then the Start
--   loading    the Start is out                   fighting   after the challenger's Go
--
-- What the battle layer checks itself. In a Start, before takes_start(), which sees nothing of it but its rules and the block:
--   label              STAGE_LABEL
--   flags              Scripted (2) alone
--   seats              the challenger's id at each of draft.a, the accepter's at each of draft.b, 0 at every other actor
--   encounter bytes    both 0, the two behind the block
--   save block         a deflate stream of exactly 0x68C0 bytes, unpacked
--   the team in it     the team of the preview, no other. For each of teams.a.records the same ply_save, the gear it names,
--                      the gear owned (the piece worn first, then in the save's order, up to sixteen of a kind) and the name;
--                      and of teams.a the shared commands and the bag, for both teams fight with the challenger's items
-- Where one of them is wrong it calls takes_start(from, rules, nil): that ends the duel, and gives the reason to drop out with.
-- And in both teams, before a load: each piece's own fields (in use, not hidden, whose, weapon or armour, a weapon's model).
-- Here a team is refused only when somebody wears no weapon, or a slot that no save has.
--
-- The Go: the challenger's duel ends at once when LOAD_MS are over (duel.since is when the load began), even with its own Go
-- still on the way. The other game would then have won a fight that this one called off. So send no Go that may not be back by
-- then: a round trip before the end is too late.
--
-- A step counts when the relay brings its message back, to both games in one order: so neither is ever a step ahead for long,
-- and messages that cross mean the same to both. Only a no counts at once.
function duels.new(deps)
  local self = setmetatable({ deps = deps, room = deps.room, duels_off = false }, duels)
  -- the last challenge of each member that is not looked into yet (false: taken back), and the members in the order they came
  self.callers, self.line = {}, {}
  self.noes = {} -- by player: the no they are owed ({ id, reason, after }), `after` the time it may go out
  -- since the last tick: the messages read, by player; how many were strangers'; and whose are not read any more. `hushed`: no
  -- stranger is read in this frame, for the work the last one put off.
  self.counts, self.strange, self.deaf, self.hushed = {}, 0, {}, false
  -- by the opponent's id: how the one no of theirs begins that is not passed over; and the noes passed over since the last
  -- tick
  self.ends, self.passed = {}, 0
  self.seq = math.floor(deps.clock()) % 0xFFFF
  return self
end

-- The capabilities to put in our Pose.
function duels:caps()
  if self.deps.duels_supported ~= true then return 0 end
  return duels.CAPS_PVP + (self.duels_off and duels.CAPS_DUELS_OFF or 0)
end

local function say(self, m)
  local payload, why = duels.encode(m)
  if not payload then return false, why end
  return self.deps.relay(duels.CHANNEL, EVERYONE, 0, payload)
end

local function enter(self, phase)
  local duel = self.duel
  duel.phase, duel.since = phase, self.deps.clock()
  self.deps.on(phase, duel)
end

local function close(self, how)
  local duel = self.duel
  self.duel, self.past, self.ends = nil, duel.id, {}
  how.id, how.phase, how.other = duel.id, duel.phase, duel.other
  self.deps.on("closed", how)
end

-- From now on the opponent's noes to others are passed over, unless a challenge of their own waits: they may take it back.
local function pass_over(self)
  local duel = self.duel
  if duel and not self.callers[duel.other] then self.ends[duel.other] = duel.no end
end

-- Ends our duel with a Decline, which goes out later when the link does not take it now. `shown`: the reason for our own
-- player, where it is another.
local function call_off(self, reason, shown)
  local duel = self.duel
  if not say(self, { kind = duels.DECLINE, id = duel.id, reason = reason }) then
    self.noes[duel.other], self.owing = { id = duel.id, reason = reason, after = 0 }, true
  end
  close(self, { reason = shown or reason, by = self.room.me })
end

local open

-- Why this room carries no duel of ours with a member, or nil: anybody plays in Wander and in Fiend Master, in Co-op the host and
-- a guest, and nobody in Hunt; who watches never does. (The desktop mod's rule, which both games ask.)
local function barred(room, member)
  local me = room.members[room.me]
  if not me or me.spectator or member.spectator then return "Who watches can't duel." end
  if room.mode == room.COOP then
    return room.me ~= room.host and member.id ~= room.host and "In Co-op only the host can duel, or be challenged." or nil
  end
  return room.mode ~= room.WANDER and room.mode ~= room.FIENDS and "No duels in this kind of room." or nil
end

-- Why a member can't be challenged, whatever our player is doing just now; nil when they can.
function duels:bar(to)
  local room, deps = self.room, self.deps
  local member = room.members and room.members[to]
  local caps = member and deps.caps(to) or 0
  if deps.duels_supported ~= true then return "This version can't duel yet." end
  if not member or room.replaying or to == room.me then return "They are not in the room." end
  local bar = barred(room, member)
  if bar then return bar end
  if bit32.band(deps.caps(room.me) or 0, CAPS_PARITY) == 0 then return "This game can't duel right now." end
  if bit32.band(caps, duels.CAPS_PVP) == 0 or bit32.band(caps, CAPS_PARITY) == 0 then return member.name .. " can't duel." end
  if bit32.band(caps, duels.CAPS_DUELS_OFF) ~= 0 then return member.name .. " isn't taking duels right now." end
  if member.gone then return member.name .. " is away." end
  local state = deps.state and deps.state(to) or 0
  if bit32.band(state, Pose.BATTLE) ~= 0 then return member.name .. " is in a battle." end
  if bit32.band(state, THEIRS_BUSY) ~= 0 then return member.name .. " is busy (a menu, a scene or a talk)." end
end

-- Challenges a member. The duel's id, or false and why not. opts.bracket: one of BRACKETS (50).
function duels:challenge(to, opts)
  local room, deps = self.room, self.deps
  local bracket = opts and opts.bracket or 50
  local bar = self:bar(to)
  if bar then return false, bar end
  if room.mode == room.FIENDS and deps.shared_battle and deps.shared_battle() then return false, "Not while the room's battle runs." end
  if self.duel then return false, "You are in a duel already." end
  if deps.shared_save() then return false, "Your party is the host's. Load your own save to duel." end
  if deps.busy() then return false, "Not in a battle, a scene or a menu." end
  if not duels.BRACKETS[bracket] then return false, "No such level." end
  self.seq = self.seq % 0xFFFF + 1
  local id = room.me % 0x10000 * 0x10000 + self.seq
  local ok, why = say(self, {
    kind = duels.CHALLENGE, id = id, to = to, mode = 0, bracket = bracket, flags = duels.RECORDS_V2, starter = 0, recipe = 0,
  })
  if not ok then return false, why end
  open(self, id, room.me, to, bracket)
  return id
end

-- Our duel with this id in one of these phases, or nil and why not.
local function ours(self, id, phases)
  local duel = self.duel
  if not duel or duel.id ~= id then return nil, "That duel is over." end
  if not phases[duel.phase] then return nil, "Not now." end
  return duel
end

local ASKED, PREVIEW = { asked = true }, { preview = true }
local BEFORE = { offered = true, asked = true, draft = true, records = true, preview = true, armed = true }

-- Our player says yes to a challenge. Nothing else does.
function duels:accept(id)
  local duel, why = ours(self, id, ASKED)
  if not duel then return false, why end
  if duel.accepted then return false, "You said yes." end
  if self.deps.busy() then return false, "Not in a battle, a scene or a menu." end
  local ok
  ok, why = say(self, { kind = duels.ACCEPT, id = id, starter = 0, recipe = 0 })
  if not ok then return false, why end
  duel.accepted = true
  return true
end

-- Our player says no, or backs out: at any time before the Start.
function duels:decline(id, reason)
  local duel, why = ours(self, id, BEFORE)
  if not duel then return false, why end
  reason = reason or duel.phase == "asked" and duels.DECLINED or duels.WITHDRAWN
  if not whole(reason, duels.UPDATE_NEEDED) then return false, "No such reason." end
  call_off(self, reason)
  return true
end

-- Is it our turn in the draft, with no pick of ours on its way?
local function may_pick(duel)
  return duel.phase == "draft" and duels.ORDER[duel.draft.seq + 1] == duel.mine and duel.picked ~= duel.draft.seq
end

local function send_pick(self, chr)
  local duel = self.duel
  local ok, why = say(self, { kind = duels.PICK, id = duel.id, seq = duel.draft.seq, chr = chr })
  if ok then duel.picked = duel.draft.seq end
  return ok, why
end

-- May our player leave this pick out, and fight with one less? Not when that leaves their team with nobody.
function duels:may_pass()
  local duel = self.duel
  if not duel or not may_pick(duel) then return false end
  for i = duel.draft.seq + 2, #duels.ORDER do if duels.ORDER[i] == duel.mine then return true end end
  return duel.draft[duel.mine][1] ~= nil
end

-- Our player's pick: a character, or PASS.
function duels:pick(chr)
  local duel = self.duel
  if not duel or not may_pick(duel) then return false, "It is not your turn." end
  if chr == duels.PASS then
    if not self:may_pass() then return false, "Your team would have nobody." end
    return send_pick(self, chr)
  end
  if not whole(chr, LAST_CHARACTER) or not self.deps.party().pool[chr] then return false, "They are not in your party." end
  if duel.draft.taken[chr] then return false, "They are taken." end
  return send_pick(self, chr)
end

-- Our player has seen both teams and wants to fight.
function duels:ready(id)
  local duel, why = ours(self, id, PREVIEW)
  if not duel then return false, why end
  if duel.said_ready then return false, "You said yes." end
  local ok
  ok, why = say(self, { kind = duels.READY, id = id })
  if ok then duel.said_ready = true end
  return ok, why
end

-- Who judges the battle: which Start and Go count, and whose clock ends a turn. Of a duel that is its challenger, whoever
-- hosts the room or comes to. Nil while there is no duel to fight.
function duels:authority()
  local phase = self.duel and self.duel.phase
  return (phase == "armed" or phase == "loading" or phase == "fighting") and self.duel.challenger or nil
end

-- The opponent block of the Start, from what both players have seen: the challenger's game sends it, the other's looks
-- whether it is that one. Made once, soon after both said Ready.
local function agreed(self, duel)
  if duel.block then return duel.block end
  local sums = {}
  for i, chr in ipairs(duel.draft.a) do
    for _, record in ipairs(duel.teams.a.records) do if record.chr == chr then sums[i] = record end end
  end
  local lives = self.deps.auto_life and self.deps.auto_life(duel.other)
  duel.block = built(build_block, {
    mode = 0, bracket = duel.bracket, id = duel.id, chars = duel.draft.a, flags = lives and duels.AUTO_LIFE or 0, sums = sums,
    team = duel.teams.b,
  })
  return duel.block
end

local function make_block(self, duel) agreed(self, duel) end

-- Is this the block both agreed on? Its flag is the challenger's to choose, who may not have heard our announce or we not
-- theirs: then the duel goes by what the Start says, in both games.
local function is_agreed(self, duel, raw)
  local ours, at = agreed(self, duel), 8 + #duel.draft.a -- (behind mode, bracket, id, n and the characters)
  if not raw or not ours or #raw ~= #ours then return false end
  local flag = raw:unicode(at)
  if flag ~= 0 and flag ~= duels.AUTO_LIFE or raw:sub(1, at - 1) ~= ours:sub(1, at - 1) or raw:sub(at + 1) ~= ours:sub(at + 1) then
    return false
  end
  duel.block = raw
  return true
end

-- A Start came whose rules have the duel's bit. Its opponent block when we are to play it, else nil and the reason to drop out
-- with. raw: the block's bytes alone, nil when the rest of the Start is not the duel's. A Start without that bit is none of a
-- duel's: nil alone.
function duels:takes_start(from, rules, raw)
  if bit32.band(rules, duels.RULE) == 0 then return nil end
  local duel = self.duel
  if self.deps.duels_supported ~= true or not duel or duel.phase ~= "armed" or duel.challenger ~= from or from == self.room.me then
    return nil, duels.DROP_REFUSED
  end
  local busy = self.deps.busy() or self.deps.shared_save()
  if busy or not duels.is_duel(rules) or bit32.band(rules, RULE_PARITY) == 0 or not is_agreed(self, duel, raw) then
    close(self, { by = self.room.me })
    return nil, busy and duels.DROP_BUSY or duels.DROP_REFUSED
  end
  enter(self, "loading")
  return duels.decode_block(raw)
end

-- A Go of the battle channel; true when it is the duel's.
function duels:on_go(from)
  local duel = self.duel
  if not duel or duel.phase ~= "loading" or from ~= duel.challenger then return false end
  duel.heard = self.deps.clock()
  enter(self, "fighting")
  return true
end

-- One of the two is out of the battle, `loser`: the fight is lost, or there is none.
local function out(self, loser, reason)
  local duel = self.duel
  local winner = loser == duel.other and self.room.me or duel.other
  close(self, { reason = reason, by = loser, winner = duel.phase == "fighting" and winner or nil })
end

-- A Dropped of the duel's battle, in the relay's order and our own too. The Go is the line both games judge it by. Before it
-- any Dropped calls the duel off, a proposed timeout too, and only a report of silence says nothing yet. After it whoever
-- drops out loses, a proposal is void, and a report of silence means the one it is about: the first of two that cross decides.
function duels:on_dropped(from, reason)
  local duel = self.duel
  if not duel or from ~= duel.other and from ~= self.room.me then return end
  if duel.phase == "fighting" then
    if reason == duels.DROP_PROPOSED then return end
    if reason == duels.DROP_SILENT then from = from == duel.other and self.room.me or duel.other end
    out(self, from)
  elseif reason ~= duels.DROP_SILENT and (duel.phase == "loading" or duel.phase == "armed" and from == duel.other) then
    out(self, from)
  end
end

-- Something came from a player, on any channel: they are there.
function duels:heard(from)
  if self.duel and from == self.duel.other then self.duel.heard = self.deps.clock() end
end

-- The battle is over by itself; `winner` a player's id, nil for a draw. `how`: the game has said how it ended, also before a Go,
-- and what it said goes on to our player (result, by, left, drop).
function duels:finish(winner, how)
  local phase = self.duel and self.duel.phase
  if phase ~= "fighting" and not (how and phase == "loading") then return false end
  how = how or {}
  how.winner = winner
  close(self, how)
  return true
end

-- A member left the room.
function duels:on_left(id)
  self.noes[id] = nil
  if self.duel and id == self.duel.other then out(self, id, duels.LEFT) end
end

-- We are about to leave the room: the other player hears it from us.
function duels:leave()
  local duel = self.duel
  if not duel then return end
  if BEFORE[duel.phase] then return call_off(self, duels.LEFT) end
  self.deps.drop(duels.DROP_LEFT, 0)
  out(self, self.room.me, duels.LEFT)
end

-- The room is gone, or another one.
function duels:reset()
  self.callers, self.line, self.noes, self.owing = {}, {}, {}, false
  if self.duel then close(self, { reason = duels.LEFT }) end
end

-- ---- what comes ----------------------------------------------------------------------------------------------------------

-- hear[kind](self, duel, from, m), in the phases of WHEN; `from` is one of the two.
local hear, WHEN = {}, {
  [duels.ACCEPT] = { offered = true, asked = true }, [duels.PICK] = { draft = true }, [duels.READY] = { records = true, preview = true },
  [duels.DECLINE] = { offered = true, asked = true, draft = true, records = true, preview = true, armed = true, loading = true },
}

hear[duels.ACCEPT] = function(self, duel, from)
  if from ~= duel.accepter or from == self.room.me and not duel.accepted then return end
  duel.draft = duels.draft()
  enter(self, "draft")
end

-- (Never our own: a no of ours has ended the duel before it comes back.)
-- (A no is a no, whatever a later version gives as its reason.)
hear[duels.DECLINE] = function(self, _, from, m)
  close(self, { reason = m.reason <= duels.UPDATE_NEEDED and m.reason or duels.DECLINED, by = from })
end

hear[duels.PICK] = function(self, duel, from, m)
  local draft = duel.draft
  if not duels.take_pick(draft, from == duel.challenger and "a" or "b", m.seq, m.chr) then return end
  if draft.failed then close(self, { by = #draft.a == 0 and duel.challenger or duel.accepter })
  else enter(self, draft.done and "records" or "draft") end
end

-- (After a frame that stood still their Ready may come right behind their records, which wait to be unpacked.)
hear[duels.READY] = function(self, duel, from)
  if duel.ready[from] then return end
  if duel.phase == "records" and not (duel.arrived and duel.teams[duel.mine]) then return end
  duel.ready[from] = true
  if duel.ready[duel.other] and duel.ready[self.room.me] then enter(self, "armed")
  elseif duel.phase == "preview" then self.deps.on("preview", duel) end
end

-- Are these the characters picked, in the order of the picks? (The desktop mod takes no other, and the seats go by it.)
local function are(records, chars)
  for i, record in ipairs(records) do if record.chr ~= chars[i] then return false end end
  return #records == #chars
end

-- Can the game load them? Everybody wears a weapon that is there (the original's load crashes without one), and an armour or
-- none. A team that can't is still a team to decode_team(): the layout allows it.
local function playable(records)
  for _, record in ipairs(records) do
    local weapon, armour = record.ply_save:unicode(WORN, WORN + 1)
    if weapon >= SLOTS or record.weapon == EMPTY_PIECE or armour >= SLOTS and armour ~= NOTHING_WORN then return false end
  end
  return true
end

-- The other player's records: the first they sent, or the first long message, and it must be those of their picks. Unpacked in
-- one frame and read in the next, where the game also looks at every piece of gear (deps.playable).
local function take_records(self, duel)
  local m = duel.unpacked
  if not m then
    m = duels.decode(duel.arrived)
    if not m or m.kind ~= duels.RECORDS or m.id ~= duel.id then call_off(self, duels.BAD_RECORDS) end
    duel.unpacked = m
    return
  end
  local team = duels.decode_team(m.team)
  if not team or m.n ~= #team.records or not are(team.records, duel.draft[duel.theirs]) or not playable(team.records)
    or self.deps.playable and not self.deps.playable(m.team) then
    return call_off(self, duels.BAD_RECORDS)
  end
  duel.arrived, duel.unpacked, duel.teams[duel.theirs], duel.raws[duel.theirs] = nil, nil, team, m.team
  if duel.teams[duel.mine] then enter(self, "preview") end
end

open = function(self, id, challenger, accepter, bracket)
  local challenged = accepter == self.room.me
  local tag, heads = bytes.writer():u32(id):str(), {}
  for kind in pairs(hear) do heads[string.char(kind) .. tag] = kind end
  heads[string.char(duels.RECORDS) .. tag] = duels.RECORDS
  self.duel = {
    id = id, challenger = challenger, accepter = accepter, bracket = bracket,
    me = self.room.me, other = challenged and challenger or accepter,
    mine = challenged and "b" or "a", theirs = challenged and "a" or "b", heads = heads, teams = {}, raws = {}, ready = {},
    no = string.char(duels.DECLINE) .. tag,
  }
  pass_over(self)
  enter(self, challenged and "asked" or "offered")
end

-- One relay of channel 9, in the order they came and our own too. A flood ends in the first lines. (Nothing long is even glanced
-- at unless it is what we wait for: a look at a string costs by its length.)
function duels:on_wire(from, payload)
  if self.deaf[from] then return end
  if #payload == A_NO then
    local ends = self.ends[from]
    if ends and payload:sub(1, 5) ~= ends or from == self.room.me then
      self.passed = self.passed + 1
      return
    end
  end
  if self.deps.duels_supported ~= true then return end
  local duel = self.duel
  local two = duel and (from == duel.other or from == duel.me)
  if not two and self.strange >= STRANGERS then self.deaf[from] = true return end
  local count = (self.counts[from] or 0) + 1
  self.counts[from] = count
  if not two then self.strange = self.strange + 1 end
  if count == (two and HEARD or STRANGER) then self.deaf[from] = true end
  local kind
  if #payload > MOST_SHORT then kind = duels.RECORDS
  elseif two then kind = duel.heads[payload:sub(1, 5)] end
  if kind == duels.RECORDS then
    if two and duel.phase == "records" and from == duel.other and not duel.teams[duel.theirs] then
      duel.arrived = duel.arrived or payload
    end
    return
  end
  if not kind then
    kind = payload:unicode()
    if kind == duels.CHALLENGE then
      if from == self.room.me or not self.room.members or not self.room.members[from] then return end
      if self.callers[from] == nil then self.line[#self.line + 1] = from end
      self.callers[from] = payload
      self.ends[from] = nil
    elseif kind == duels.DECLINE and self.callers[from] and self.callers[from]:sub(2, 5) == payload:sub(2, 5) then
      self.callers[from] = false
      pass_over(self)
    end
    return
  end
  if not WHEN[kind][duel.phase] then return end
  local m = duels.decode(payload)
  if m then hear[kind](self, duel, from, m) end
end

-- Reads a player's challenge: it is asked, or gets a no.
local function call(self, from, payload)
  local m, room, deps = duels.decode(payload), self.room, self.deps
  local member = room.members and room.members[from]
  if not m or not member or m.to ~= room.me or m.id == 0 then return end -- (a duel has a number)
  -- An id has its maker in it, and is good for one duel: made again with other terms, it would take a yes meant for the first.
  if math.floor(m.id / 0x10000) ~= from % 0x10000 or m.id == self.past or self.duel and self.duel.id == m.id then return end
  local reason
  if barred(room, member) then reason = duels.UNSUPPORTED
  elseif m.flags % 2 == 0 then reason = duels.UPDATE_NEEDED
  elseif m.mode ~= 0 or m.flags ~= duels.RECORDS_V2 or not duels.BRACKETS[m.bracket] then reason = duels.UNSUPPORTED
  elseif self.duels_off then reason = duels.DECLINED -- queued before the switch, too: no card
  elseif deps.shared_save() then reason = duels.SHARED_SAVE
  elseif self.duel or deps.busy() then reason = duels.BUSY end
  if not reason then return open(self, m.id, from, room.me, m.bracket) end
  local no = self.noes[from] or { after = 0 }
  no.id, no.reason = m.id, reason
  self.noes[from], self.owing = no, true
end

local function answer(self, now)
  local tried, left = false, false
  for _, no in pairs(self.noes) do
    if no.id then
      if not tried and now >= no.after then
        tried = true
        if say(self, { kind = duels.DECLINE, id = no.id, reason = no.reason }) then no.id, no.after = nil, now + AGAIN_MS end
      end
      left = left or no.id ~= nil
    end
  end
  self.owing = left
end

-- ---- what time does ------------------------------------------------------------------------------------------------------

-- run[phase](self, duel, now, waited): `waited` milliseconds in this phase, or in this turn of the draft.
local run = {}

function run.offered(self, _, _, waited)
  if waited >= duels.OFFER_MS then call_off(self, duels.WITHDRAWN, duels.TIMEOUT) end
end

function run.asked(self, duel, _, waited)
  -- a yes on its way back to us is given its time
  if waited >= duels.CHALLENGE_MS + (duel.accepted and duels.STALL_MS or 0) then call_off(self, duels.TIMEOUT) end
end

function run.draft(self, duel, _, waited)
  if waited >= duels.PICK_MS + duels.STALL_MS then return call_off(self, duels.WITHDRAWN) end
  if not may_pick(duel) then return end
  local chr = duels.auto_pick(self.deps.party(), duel.draft.taken)
  if chr == duels.PASS or waited >= duels.PICK_MS then send_pick(self, chr) end
end

-- Our records go out as soon as they are packed, again until the link takes them.
local function send_records(self, duel)
  if not duel.packed or duel.teams[duel.mine] or not self.deps.relay(duels.CHANNEL, EVERYONE, 0, duel.packed) then return end
  duel.teams[duel.mine], duel.raws[duel.mine] = duel.checked, duel.raw
  if duel.teams[duel.theirs] then enter(self, "preview") end
end

function run.records(self, duel, _, waited)
  if duel.mine == "a" and waited >= duels.RECORDS_MS then return call_off(self, duels.BAD_RECORDS) end
  if waited >= duels.RECORDS_MS + duels.STALL_MS then return call_off(self, duels.WITHDRAWN) end
  send_records(self, duel)
end

function run.preview(self, _, _, waited)
  if waited >= duels.PREVIEW_MS then call_off(self, duels.WITHDRAWN) end
end

function run.armed(self, duel, _, waited)
  local deps = self.deps
  if waited >= (duel.mine == "a" and duels.START_MS or duels.NO_START_MS) then return call_off(self, duels.WITHDRAWN) end
  if duel.mine == "b" or not duel.block or waited < duels.COUNTDOWN_MS or deps.busy() then return end
  local seats, both = {}, bit32.band(deps.caps(duel.challenger) or 0, deps.caps(duel.accepter) or 0)
  if bit32.band(both, CAPS_PARITY) == 0 then return call_off(self, duels.WITHDRAWN) end
  for _, chr in ipairs(duel.draft.a) do seats[chr] = duel.challenger end
  for _, chr in ipairs(duel.draft.b) do seats[chr] = duel.accepter end
  local ok = deps.start({
    id = duel.id, label = duels.STAGE_LABEL, challenger = duel.challenger, accepter = duel.accepter, seats = seats, block = duel.block,
    rules = duels.RULE + RULE_PARITY + (bit32.band(both, CAPS_PARITY2) ~= 0 and RULE_PARITY2 or 0)
      + (deps.no_cues and deps.no_cues() and RULE_NO_CUES or 0),
  })
  if ok then enter(self, "loading") else call_off(self, duels.WITHDRAWN) end
end

-- The challenger's word that there is no fight is final. The other player's game can only propose it, once, and goes by the
-- relay's order like the challenger's (on_dropped): their Go may be on its way.
function run.loading(self, duel, _, waited)
  if waited < duels.LOAD_MS or duel.proposed then return end
  if duel.mine == "b" then duel.proposed = self.deps.drop(duels.DROP_PROPOSED, duels.DROP_NO_GO) return end
  self.deps.drop(duels.DROP_NO_LOAD, 0)
  out(self, self.room.me)
end

-- The report that they fell silent goes out once, and counts when it comes back (on_dropped).
function run.fighting(self, duel, now)
  if duel.reported or now - duel.heard < duels.silence_ms(self.room:settings().values.turn_timeout_s) then return end
  duel.reported = self.deps.drop(duels.DROP_SILENT, 0)
end

-- Our records, a piece of the work a frame: made, written, read back, packed.
local function make_records(self, duel)
  local chars = duel.draft[duel.mine]
  local step = not duel.team and "team" or not duel.raw and "raw" or not duel.checked and "checked" or "packed"
  if step == "team" then duel.team = self.deps.team(chars, duel.bracket)
  elseif step == "raw" then duel.raw = type(duel.team) == "string" and duel.team or built(build_team, duel.team)
  elseif step == "checked" then
    local team = duels.decode_team(duel.raw)
    duel.checked = team and are(team.records, chars) and playable(team.records) and team or nil
  else duel.packed = duels.encode({ kind = duels.RECORDS, id = duel.id, n = #chars, team = duel.raw }) end
  if not duel[step] then return call_off(self, duels.WITHDRAWN) end
  send_records(self, duel)
end

-- WORK[phase](duel): the next piece of dear work there is to do, a function of (self, duel), or nil. One a frame.
local WORK = {
  records = function(duel) return duel.arrived and take_records or not duel.packed and make_records or nil end,
  armed = function(duel) return not duel.block and make_block or nil end,
}

-- Once a frame, after the frame's messages.
function duels:tick()
  local counts, crowded, hushed, passed = self.counts, self.strange >= STRANGERS, self.hushed, self.passed
  self.passed = 0
  if crowded or next(counts) then self.counts, self.strange, self.deaf, self.hushed = {}, 0, {}, false end
  if not (self.duel or self.line[1] or self.owing) or self.deps.duels_supported ~= true then return end
  local now, duel = self.deps.clock(), self.duel
  if duel and BEFORE[duel.phase] and self.deps.shared_save() then
    -- the party is a host's now: it can't fight for its player
    call_off(self, duel.phase == "asked" and duels.SHARED_SAVE or duels.WITHDRAWN)
  elseif duel then run[duel.phase](self, duel, now, now - duel.since) end
  duel = self.duel
  local work = duel and WORK[duel.phase] and WORK[duel.phase](duel)
  if work then
    if (counts[duel.other] or 0) + passed / PASSED <= CALM and (hushed or not crowded) then return work(self, duel) end
    if crowded and not hushed then self.strange, self.hushed = STRANGERS, true end
  end
  local from = self.line[1]
  if from then
    table.remove(self.line, 1)
    local payload = self.callers[from]
    self.callers[from] = nil
    pass_over(self)
    if payload then call(self, from, payload) end
  end
  if self.owing then answer(self, now) end
end

return duels
