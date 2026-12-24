-- Blitzball duels: a match between two players, one to a team, agreed on channel 10 of the relay. This file has the messages,
-- the way from an invite to the match, and the lockstep of the two games. It draws nothing and plays nothing.
--
-- Nothing joins it to the mod yet: until the game can hold its script machine on a tick, main.lua drops the channel and claims
-- no capability.
local bytes = ffxu.bytes
local blitz = {}
blitz.__index = blitz

blitz.CHANNEL, blitz.VERSION = 10, 1
-- A Pose's caps2: this game plays blitzball duels; and its player takes no invites now (which counts only beside the first).
blitz.CAPS2_BLITZ, blitz.CAPS2_BLITZ_OFF = 0x01, 0x02

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end

-- ---- channel 10, the messages ------------------------------------------------------------------------------------------

-- Little-endian, to everyone in the room (the sender too), never kept. Every one is its kind u8 and its match's id u32, then:
-- 1 Invite: to u32, version u8, mode u8, flags u8, six team levels u8 (the challenger's own team, then the league's five).
-- 2 Accept: version u8, the league team played u8. 3 Decline: reason u8. 4 Start: event u8, team_b_source u8, opp_team u8, the
-- seed (282 bytes), the save block's size u32, length u32 and the block in raw deflate. 5 Ready, 6 Go and 11 Confirm: nothing
-- more. 7 Decide: tick u32, n u8 (1 to 4), n of { site u8, var u16, value i16 }. 8 Aim: tick u32, n u8 (1 to 30), n of
-- { x i8, y i8 }. 9 Hash: tick u32, h u32. 10 End: score_a u8, score_b u8, reason u8.
--
-- A Confirm is a player's "Play" on the preview, once a match, and says nothing of a Decide: that one counts when the relay
-- brings it back. Aim is reserved: it reads, and nobody acts on it.
blitz.INVITE, blitz.ACCEPT, blitz.DECLINE, blitz.START, blitz.READY, blitz.GO = 1, 2, 3, 4, 5, 6
blitz.DECIDE, blitz.AIM, blitz.HASH, blitz.END, blitz.CONFIRM = 7, 8, 9, 10, 11

-- Why a Decline, which ends a match before its Go.
blitz.DECLINED, blitz.TIMEOUT, blitz.BUSY, blitz.LEFT, blitz.UNSUPPORTED, blitz.WITHDRAWN, blitz.UPDATE_NEEDED = 0, 1, 2, 3, 4, 5, 6
-- Why an End: full time; its sender gave up; the sender's opponent left or fell silent; called off, with no result.
blitz.FULL_TIME, blitz.FORFEIT, blitz.GONE, blitz.CALLED_OFF = 0, 1, 2, 3

-- What a choice of a Decide is about. 7 (call the menu) and 8 (pause) are reserved.
blitz.BREAKTHROUGH, blitz.ACTION, blitz.PASS_TO, blitz.TECH_SHOT, blitz.TECH_PASS, blitz.TECH_DRIBBLE = 1, 2, 3, 4, 5, 6
local LAST_SITE, MOST_CHOICES, MOST_SHOTS = 8, 4, 30

-- The game's save block; where it keeps the blitzball Movement (i32, 0 for Auto, the only one a match is played with); the
-- seed: 68 words of the random table, two more, and a u16.
blitz.SAVE_SIZE, blitz.SEED_SIZE = 0x68C0, 282
local MOVEMENT, AUTO = 0x254, "\0\0\0\0"

local SIZES = {
  [blitz.INVITE] = 18, [blitz.ACCEPT] = 7, [blitz.DECLINE] = 6, [blitz.READY] = 5, [blitz.GO] = 5, [blitz.HASH] = 13,
  [blitz.END] = 8, [blitz.CONFIRM] = 5,
}
-- The two with a list: the bytes before it, the bytes of an entry, the most entries.
local LISTS = { [blitz.DECIDE] = { 10, 5, MOST_CHOICES }, [blitz.AIM] = { 10, 2, MOST_SHOTS } }
-- The longest message but a Start; what comes before a Start's packed block; the most that block may have packed.
local SHORT, START_HEAD, MOST_PACKED = 70, 298, 0x8000

local function u32(a, b, c, d) return a + b * 0x100 + c * 0x10000 + d * 0x1000000 end
local function signed(v, half) return v < half and v or v - 2 * half end

-- A Start's fields, with its block still packed, or nil and why. (Apart from unpack(), so that a frame does one of the two.)
local function read_start(payload)
  local size = #payload
  if size <= START_HEAD then return nil, "a Start that is cut short" end
  if size > START_HEAD + MOST_PACKED then return nil, "it is too long" end
  local r = bytes.reader(payload)
  local m = { kind = r:u8(), id = r:u32(), event = r:u8(), team_b_source = r:u8(), opp_team = r:u8(), seed = r:bytes(blitz.SEED_SIZE) }
  if m.kind ~= blitz.START then return nil, "no message but a Start is that long" end
  if r:u32() ~= blitz.SAVE_SIZE then return nil, "a save block of another size" end
  if r:u32() ~= size - START_HEAD then return nil, "the length is not the stream's" end
  m.packed = r:bytes()
  return m
end

-- The block in a stream: exactly one, which ends where the message does and holds the whole block and no more.
local function unpack_save(packed)
  local save, why = bytes.inflate(packed, blitz.SAVE_SIZE)
  if not save then return nil, "the save block: " .. why end
  if #save ~= blitz.SAVE_SIZE then return nil, "a save block that is cut short" end
  return save
end

local function is_auto(save) return save:sub(MOVEMENT + 1, MOVEMENT + 4) == AUTO end

-- The message in a payload, or nil and why. Each has one length and no tail, and nothing here raises. Reasons, versions and
-- teams nobody knows are read as they are: what to answer to them is not the wire's business.
-- (A short one is looked at as characters, all at once: a reader's call for every field takes three times the work.)
function blitz.decode(payload)
  local size = #payload
  if size > SHORT then
    local m, why = read_start(payload)
    if not m then return nil, why end
    m.save, why = unpack_save(m.packed)
    if not m.save then return nil, why end
    if not is_auto(m.save) then return nil, "Movement is not Auto" end
    m.packed = nil
    return m
  end
  local kind, i0, i1, i2, i3, a, b, c, d, e, f, g, h, i, j, k, l, n = payload:unicode(1, SIZES[blitz.INVITE])
  local list = LISTS[kind]
  if list then
    if size < list[1] then return nil, "it is cut short" end
    if e == 0 or e > list[3] then return nil, "kind " .. kind .. " with " .. e .. " entries" end
    if size ~= list[1] + e * list[2] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  elseif not SIZES[kind] then return nil, kind == blitz.START and "a Start that is cut short" or "no such kind of message"
  elseif size ~= SIZES[kind] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  local m = { kind = kind, id = u32(i0, i1, i2, i3) }
  if kind == blitz.INVITE then
    m.to, m.version, m.mode, m.flags, m.levels = u32(a, b, c, d), e, f, g, { h, i, j, k, l, n }
  elseif kind == blitz.ACCEPT then m.version, m.opp_team = a, b
  elseif kind == blitz.DECLINE then m.reason = a
  elseif kind == blitz.HASH then m.tick, m.h = u32(a, b, c, d), u32(e, f, g, h)
  elseif kind == blitz.END then m.score_a, m.score_b, m.reason = a, b, c
  elseif kind == blitz.DECIDE then
    m.tick, m.choices = u32(a, b, c, d), {}
    for at = 1, e do
      local site, v0, v1, x0, x1 = payload:unicode(at * 5 + 6, at * 5 + 10)
      if site == 0 or site > LAST_SITE then return nil, "no such site" end
      m.choices[at] = { site = site, var = v0 + v1 * 0x100, value = signed(x0 + x1 * 0x100, 0x8000) }
    end
  elseif kind == blitz.AIM then
    m.tick, m.shots = u32(a, b, c, d), {}
    for at = 1, e do
      local x, y = payload:unicode(at * 2 + 9, at * 2 + 10)
      m.shots[at] = { x = signed(x, 0x80), y = signed(y, 0x80) }
    end
  end
  return m
end

local function build(w, m)
  local kind = m.kind
  w:u8(kind):u32(m.id)
  if kind == blitz.INVITE then
    w:u32(m.to):u8(m.version):u8(m.mode):u8(m.flags)
    for at = 1, 6 do w:u8(m.levels[at]) end
  elseif kind == blitz.ACCEPT then w:u8(m.version):u8(m.opp_team)
  elseif kind == blitz.DECLINE then w:u8(m.reason)
  elseif kind == blitz.START then
    local packed = bytes.deflate(m.save)
    w:u8(m.event):u8(m.team_b_source):u8(m.opp_team):bytes(m.seed):u32(#m.save):u32(#packed):bytes(packed)
  elseif kind == blitz.DECIDE then
    w:u32(m.tick):u8(#m.choices)
    for _, choice in ipairs(m.choices) do w:u8(choice.site):u16(choice.var):i16(choice.value) end
  elseif kind == blitz.AIM then
    w:u32(m.tick):u8(#m.shots)
    for _, shot in ipairs(m.shots) do w:i8(shot.x):i8(shot.y) end
  elseif kind == blitz.HASH then w:u32(m.tick):u32(m.h)
  elseif kind == blitz.END then w:u8(m.score_a):u8(m.score_b):u8(m.reason) end
end

-- The bytes of a message, or nil and why. (The writer raises on a value its field does not hold.)
local function built(m)
  local w = bytes.writer()
  local ok, why = pcall(build, w, m)
  if not ok then return nil, "it does not fit: " .. tostring(why) end
  return w:str()
end

-- Why a Start must not go out, or nil.
local function start_fault(m)
  if type(m.save) ~= "string" or #m.save ~= blitz.SAVE_SIZE then return "a save block of another size" end
  if type(m.seed) ~= "string" or #m.seed ~= blitz.SEED_SIZE then return "a seed of another size" end
  if not is_auto(m.save) then return "Movement is not Auto" end
end

-- The payload of a message, a table as decode() gives one, or nil and why: nothing goes out that a reader would refuse. A
-- short one is read back; a Start's block is looked at instead, for unpacking it again would be a frame's work.
function blitz.encode(m)
  if m.kind == blitz.START then
    local fault = start_fault(m)
    if fault then return nil, fault end
    return built(m)
  end
  local raw, why = built(m)
  if not raw then return nil, why end
  local ok
  ok, why = blitz.decode(raw)
  if not ok then return nil, why end
  return raw
end

return blitz
