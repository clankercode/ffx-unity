-- The battle channel's messages (channel 3; the protocol notes' section 4) and who may share a battle. Plain reading and
-- writing: what a message means for a battle that runs is lib/battle.lua's.
--
-- Payloads, little-endian. Most are 13 bytes: u8 kind, u32 battle, u32 A, u32 B. A command is 86: u8 4, u32 battle, u32
-- turn, u8 actor, the 72 bytes the game's menu hands on, i32 gil. An Away is 6: u8 13, u32 battle, u8 on. A Start is FFXU's
-- own to read and write
-- (ffxu.battle_sync): it holds a whole save block, and of it only the head is looked at here.
local bytes = ffxu.bytes
local proto = {}

proto.CHANNEL = 3
-- The longest Start there can be: its fields, and a save block packed to 32 KiB at most.
proto.START_MOST = 34 * 1024
-- The longest of all the others.
proto.MOST = 86
-- The shortest.
proto.AWAY = 6
-- An Overdrive's result, Limit and Reel: kind and length. What is in them is lib/overdrive.lua's.
proto.SCORES = { [22] = 11, [302] = 12 }
-- A command's block, and the actor slots: party and aeons, then the monsters.
proto.BLOCK = 72
proto.PARTY_LAST, proto.MONSTER_FIRST, proto.MONSTER_LAST = 0x11, 0x14, 0x1B
-- Start flags and rules, those this version plays. A Start with any other is refused whole.
proto.TAKE_TURNS = 32
-- (and those of Rally, lib/rally.lua: members who come later, and their cry. Only where FFXU says that it can do them)
proto.RALLY, proto.RALLY_CALL = 64, 4
proto.FLAGS = 1 + 2 + 4 + 8 + 16 + proto.TAKE_TURNS
proto.PARITY1, proto.PARITY2, proto.NO_GAME_OVER, proto.HASH_NO_CUES = 1, 2, 0x40, 0x80
proto.RULES = proto.PARITY1 + proto.PARITY2 + proto.NO_GAME_OVER + proto.HASH_NO_CUES
-- (the rule that makes a battle a duel of two players, which is none of ours)
proto.DUEL = 0x20
-- How a battle ended.
proto.VICTORY, proto.ESCAPE, proto.DEFEAT, proto.ABORTED = 1, 2, 3, 4
-- Why a game is out of a battle that the others go on with.
proto.LEFT, proto.NO_FIELD, proto.LATE, proto.NO_END, proto.NO_LOAD, proto.NO_GO, proto.NO_SEAT, proto.REFUSED = 1, 2, 3, 4, 5, 6, 7, 9
proto.NO_DUEL = 10
proto.WHY = { [1] = "left the battle", [2] = "was not in the field", [3] = "came too late", [4] = "lost the battle's end",
  [5] = "could not load it", [6] = "never heard the host's go", [7] = "waited too long for the host", [9] = "cannot play it",
  -- (of duels, which other games have: whose Start this game did not take, and whose opponent said nothing any more)
  [10] = "did not take the duel", [11] = "heard nothing from the other player in the duel" }

-- kind = { name, what A is, what B is, the least and the most A may be }. A field nobody needs is 0.
local SMALL = {
  [2] = { "ready" }, [3] = { "go" }, [5] = { "hash", "turn", "hash", 1 }, [7] = { "end", "result", "hash", 1, 4 },
  [9] = { "dropped", "reason", "detail", 1 }, [10] = { "seat", "from", "to", 1 },
  -- (what a desktop game says besides: a member on the way cries out (chr: who they play), and the host's hash of the whole save
  -- after the results, its rule's version in the lowest byte of `rule`, a digest of its parts in the others)
  [14] = { "call", "chr", nil, 0, proto.PARTY_LAST }, [15] = { "after", "rule", "hash" },
}
local START, COMMAND, AWAY = 1, 4, 13
local by_name = {}
for id, t in pairs(SMALL) do by_name[t[1]] = id end

local function actor_ok(a) return a <= proto.PARTY_LAST or a >= proto.MONSTER_FIRST and a <= proto.MONSTER_LAST end

-- The block that leaves the choice to the game: nothing but the actor.
local function instinct(actor) return string.char(actor) .. ("\0"):rep(proto.BLOCK - 1) end

proto.instinct = instinct

-- The message in a payload, or nil and why. It never raises. A kind of a later version is nil, "unknown".
function proto.decode(payload)
  local size = #payload
  if size == 13 then
    local r = bytes.reader(payload)
    local t = SMALL[r:u8()]
    if not t then return nil, "unknown" end
    local m, a, b = { kind = t[1], battle = r:u32() }, r:u32(), r:u32()
    if t[4] and (a < t[4] or t[5] and a > t[5]) then return nil, t[1] .. ": " .. t[2] .. " is " .. a end
    if t[2] then m[t[2]] = a end
    if t[3] then m[t[3]] = b elseif t[2] and b ~= 0 then return nil, t[1] .. ": something follows" end
    if m.kind == "call" then m.body = payload end -- (lib/rally.lua reads it as it came)
    return m
  elseif size == proto.AWAY then
    local r = bytes.reader(payload)
    if r:u8() ~= AWAY then return nil, "unknown" end
    local m, on = { kind = "away", battle = r:u32() }, r:u8()
    if on > 1 then return nil, "away: on is " .. on end
    m.on = on == 1
    return m
  elseif size == proto.MOST then
    local r = bytes.reader(payload)
    if r:u8() ~= COMMAND then return nil, "unknown" end
    local m = { kind = "command", battle = r:u32(), turn = r:u32(), actor = r:u8(), block = r:bytes(proto.BLOCK), gil = r:i32() }
    if m.turn == 0 then return nil, "command: turn 0" end
    if not actor_ok(m.actor) then return nil, "command: no actor " .. m.actor end
    local first, _, _, groups = m.block:unicode(1, 4)
    if first ~= m.actor then return nil, "command: another actor's" end
    if groups > 3 then return nil, "command: " .. groups .. " groups" end
    m.plain = m.gil == 0 and m.block == instinct(m.actor)
    return m
  elseif proto.SCORES[size] then
    local r = bytes.reader(payload)
    if r:u8() == proto.SCORES[size] then return { kind = "score", battle = r:u32(), body = payload } end
    if size ~= 302 then return nil, "unknown" end -- (a Start may have as many bytes)
  end
  if size >= 300 and size <= proto.START_MOST then
    local r = bytes.reader(payload)
    if r:u8() ~= START then return nil, "unknown" end
    return { kind = "start", battle = r:u32(), label = r:u32(), flags = r:u8(), body = payload }
  end
  return nil, "unknown"
end

local function u32(v) return type(v) == "number" and v >= 0 and v <= 0xFFFFFFFF and v % 1 == 0 end

-- The payload of a message { kind = "ready", battle = 7 }, or nil and why. A Start is not written here.
function proto.encode(m)
  if not u32(m.battle) then return nil, "battle is not a u32" end
  if m.kind == "command" then
    if not u32(m.turn) or m.turn == 0 then return nil, "turn is not one" end
    if not u32(m.actor) or not actor_ok(m.actor) then return nil, "actor is not one" end
    local block, gil = m.plain and instinct(m.actor) or m.block, m.plain and 0 or m.gil
    if type(block) ~= "string" or #block ~= proto.BLOCK or block:unicode() ~= m.actor then return nil, "block is not the actor's" end
    if type(gil) ~= "number" or gil % 1 ~= 0 or math.abs(gil) > 0x7FFFFFFF then return nil, "gil is not an i32" end
    local w = bytes.writer():u8(COMMAND):u32(m.battle):u32(m.turn):u8(m.actor)
    if not pcall(w.bytes, w, block) then return nil, "block is not bytes" end
    return w:i32(gil):str()
  end
  if m.kind == "away" then
    if type(m.on) ~= "boolean" then return nil, "on is not true or false" end
    return bytes.writer():u8(AWAY):u32(m.battle):u8(m.on and 1 or 0):str()
  end
  local id = by_name[m.kind]
  if not id then return nil, "no battle message " .. tostring(m.kind) end
  local t = SMALL[id]
  local a, b = t[2] and m[t[2]] or 0, 0
  if t[3] then b = m[t[3]] end
  if not u32(a) or not u32(b) then return nil, m.kind .. ": a field is not a u32" end
  if t[5] and a > t[5] then return nil, m.kind .. ": " .. t[2] .. " is " .. a end
  return bytes.writer():u8(id):u32(m.battle):u32(a):u32(b):str()
end

-- ---- who may share a battle ------------------------------------------------------------------------------------------

-- What this game can do in a shared battle (ffxu.battle_sync.supported()), or nil and why not; nil alone when this FFXU
-- has no shared battles at all (mod API 61). Both parity rules are needed: without them two games drift apart.
function proto.able(sync)
  if type(sync) ~= "table" or not sync.supported then return nil end
  local ok, can, why = pcall(sync.supported)
  if not ok then return nil, tostring(can) end
  if not can then return nil, why or "shared battles are off" end
  for _, rule in ipairs{ "parity1", "parity2" } do
    if not can[rule] then return nil, "this FFXU cannot keep two games' battles equal yet (" .. rule .. ")" end
  end
  return can
end

-- The digest of the data this game's battles are played with, as four bytes: "" before the game has read it.
local function digest(can) return can.data_hash and bytes.writer():u32(can.data_hash):str() or "" end

-- The same, worked out once for each answer of FFXU's: a full room asks for it fifteen times a look.
local asked, answer
local function our_digest(can)
  if can ~= asked then asked, answer = can, digest(can) end
  return answer
end

proto.SHARES, proto.SHARED_BEFORE = "coop2", "coop"

-- What a game says of itself in its Pose's two capability bytes, as far as shared battles go by it. Every game says it, and to
-- every other: among FFXU's own the announce counts, which says more.
proto.KNOWS_PARITY1, proto.KNOWS_PARITY2 = 0x02, 0x04 -- caps
proto.PLAYS_FIENDS, proto.LEAVES_CUES = 0x10, 0x40 -- caps2

-- What our own Pose claims of it: caps, caps2. shared: we are in a room of shared battles. (Fiend Master only there: a desktop
-- host may turn a room into a Hunt too once everybody claims that and visible fiends, and no Hunt is played here yet.)
function proto.claims(can, shared)
  if not can then return 0, 0 end
  return proto.KNOWS_PARITY1 + proto.KNOWS_PARITY2,
    (can.hash_no_cues and proto.LEAVES_CUES or 0) + (shared and can.fiend_seats == true and proto.PLAYS_FIENDS or 0)
end

-- The parity rules that a game with this capability byte can play: the second goes on what the first restores. The desktop
-- mod's own rule (its Session.ParityRulesFor): a host asks it of everybody else in the room, who watches too, and its Start has
-- the rules that all of them know. A member whose Pose has not come knows none.
function proto.rules_of(caps)
  if bit32.band(caps, proto.KNOWS_PARITY1) == 0 then return 0 end
  return bit32.band(caps, proto.KNOWS_PARITY2) == 0 and proto.PARITY1 or proto.PARITY1 + proto.PARITY2
end

-- Can the rules of a Start be played? The second parity rule stands on the first. Without either the games may drift apart,
-- and a host chooses them only when somebody's game knows no better.
function proto.known_rules(rules, more)
  return bit32.band(rules, bit32.bnot(proto.RULES + (more or 0))) == 0
    and (bit32.band(rules, proto.PARITY2) == 0 or bit32.band(rules, proto.PARITY1) ~= 0)
end

-- What goes out on channel 0xF0 from now on (lib/ffxu_announce.lua). `can` is proto.able's; nil: nothing can be shared.
-- The names of what this version does not play (rally, duels...) are never said, whatever FFXU can do. overdrives: they are
-- shared.
-- "coop2" is by which rules a shared battle is played: those of the desktop mod (whose turn the second menu point in one turn is,
-- whose a leaver's fiends are, that the host may play for a player). FFXU had others before, under the name "coop". The two would
-- drift apart, and an old one asks only for that name: so it is not said any more, and neither takes the other.
function proto.advertise(announce, can, overdrives)
  announce.FEATURES, announce.DATA_HASH, announce.FIENDS = {}, "", false
  if not can then return end
  local features = { proto.SHARES, "parity1", "parity2" }
  if can.hash_no_cues then features[#features + 1] = "hash_no_cues" end
  if can.fiend_seats then features[#features + 1] = "fiend_seats" end
  if overdrives then features[#features + 1] = "overdrives" end
  if can.duel_auto_life then features[#features + 1] = "duel_auto_life" end -- (lib/duels.lua, duels.AUTO_LIFE)
  announce.FEATURES, announce.FIENDS = features, can.fiend_seats == true
  announce.DATA_HASH = digest(can)
end

-- Why a member who announced FFXU keeps the whole room from sharing battles, or nil. Everybody counts, who watches too. fiends:
-- players command fiends in this room, which every game has to be able to play. overdrives: our game shares them. All do or none
-- does: one that plays another's Overdrive by itself has another battle from there on.
function proto.bars(can, member, fiends, overdrives)
  local said = member.ffxu
  local f = said.features
  if not f[proto.SHARES] and f[proto.SHARED_BEFORE] then
    return member.name .. "'s FFXU is older and plays shared battles by other rules: both need the same version"
  end
  if not (f[proto.SHARES] and f.parity1 and f.parity2) then return member.name .. "'s FFXU cannot share battles" end
  if fiends and not f.fiend_seats then return member.name .. "'s FFXU has no fiend seats" end
  if (f.overdrives == true) ~= (overdrives == true) then
    return (overdrives and member.name .. "'s FFXU" or "your FFXU") .. " cannot share Overdrives"
  end
  local ours = our_digest(can)
  if ours == "" then return "your game has not read its battle data yet" end
  if said.data_hash == "" then return member.name .. "'s game has not read its battle data yet" end
  if said.data_hash ~= ours then return member.name .. "'s game data is not the same as yours" end
  said.fits, said.fits_fiends = can, fiends == true or nil
end

-- The same of a member who plays another game (the desktop mod, the web version). Those all share their Overdrives, and none
-- says by what data it plays, so nobody can compare that.
function proto.bars_other(can, member, overdrives)
  if not overdrives then return "your FFXU cannot share Overdrives, as " .. member.name .. "'s game does" end
  if our_digest(can) == "" then return "your game has not read its battle data yet" end
end

return proto
