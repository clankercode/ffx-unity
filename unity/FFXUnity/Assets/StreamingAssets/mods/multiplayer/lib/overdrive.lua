-- The Overdrives of a shared battle whose score is made while they play: Tidus's timing, Auron's buttons, Lulu's turns and
-- Wakka's reels. Only the player who commands the character plays; every other game waits for their result. FFXU holds the
-- mini-game and hands the result on (`sync`: ffxu.overdrive_sync, mod API 64); whose word counts is decided here.
--
-- First the two messages of the battle channel (channel 3) that carry a result, little-endian. Limit, 22 bytes: u8 11, u32
-- battle, u8 chr (0 Tidus, 2 Auron, 5 Lulu), i32 seq, i32 count, f32 x, f32 y. Reel, 302 bytes: u8 12, u32 battle, u8 4
-- (Wakka), i32 seq, 12 symbols, f32 time, f32 start, 68 u32 of the battle's random numbers. `seq` counts the character's
-- mini-games in this battle, from 1.
local bytes = ffxu.bytes
local overdrive = {}
overdrive.__index = overdrive

overdrive.CHANNEL = 3
overdrive.LIMIT, overdrive.REEL = 11, 12
overdrive.LIMIT_BYTES, overdrive.REEL_BYTES = 22, 302
-- No battle has more mini-games of one character.
overdrive.MOST_SEQ = 1024
local LIMIT, REEL, LIMIT_BYTES, REEL_BYTES, MOST_SEQ = 11, 12, 22, 302, overdrive.MOST_SEQ
-- The most hits of those who have a window: Lulu's are counted, the others hit or miss.
local WAKKA, COUNTS = 4, { [0] = 1, [2] = 1, [5] = 16 }
local SYMBOLS, WORDS, LAST_SYMBOL, NO_SYMBOL = 12, 68, 10, 0xFF
local MOST_F32 = 3.4028234663852886e38

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end

-- Why no reels stop like this, or nil. Three symbols for each kind of reels (Element, Attack, Status, Aurochs): 0xFF is a spin
-- that did not run.
--
-- The rule is the desktop mod's, byte for byte, since a result that one game plays and another drops splits the battle: each
-- symbol is one a reel has or 0xFF, and none of the first three is 0xFF (all twelve crashed the game that took them).
-- wide: every game in the battle is FFXU. Then it is what the game itself makes. Attack, Status and Aurochs Reels fill only
-- the spin of their own number and leave the first at 0xFF: the desktop's rule drops all of those, and FFXU's players would
-- lose three of Wakka's four Overdrives by it. A spin ran whole or not at all then, and one of them did.
local function spins(symbols, wide)
  if not wide then
    for i = 1, SYMBOLS do
      local s = symbols[i]
      if s > LAST_SYMBOL and s ~= NO_SYMBOL then return "a spin has symbols no reel has" end
      if i <= 3 and s == NO_SYMBOL then return "the first spin did not run" end
    end
    return nil
  end
  local ran = false
  for i = 1, SYMBOLS, 3 do
    local a, b, c = symbols[i], symbols[i + 1], symbols[i + 2]
    if a + b + c ~= 3 * NO_SYMBOL then
      if a > LAST_SYMBOL or b > LAST_SYMBOL or c > LAST_SYMBOL then return "a spin has symbols no reel has" end
      ran = true
    end
  end
  if not ran then return "no reel was spun" end
end

-- Whose result a body is: its kind, battle, chr and seq, and a Reel's symbols; or nil and why no player's game makes it. All
-- of it is checked, and it never raises, whatever a stranger sent. (The bytes are looked at as characters, since a call for
-- every field takes four times the work. A float whose exponent is all ones, its last byte 0x7F or 0xFF and the top bit of
-- the one before, is infinite or no number.) wide: as for spins().
local function check(body, wide)
  if type(body) ~= "string" then return nil, "it is no message" end
  local size = #body
  if size ~= LIMIT_BYTES and size ~= REEL_BYTES then return nil, "it has " .. size .. " bytes" end
  if not pcall(bytes.reader, body) then return nil, "it is no byte string" end
  local kind, b0, b1, b2, b3, chr, s0, s1, s2, s3 = body:unicode(1, 10)
  if kind ~= (size == LIMIT_BYTES and LIMIT or REEL) then return nil, "it is of kind " .. kind end
  local seq = s0 + s1 * 0x100 + s2 * 0x10000 + s3 * 0x1000000 -- (one below 0 is over 2^31 here)
  if seq < 1 or seq > MOST_SEQ then return nil, "its seq is " .. seq end
  local x2, x3, y2, y3, _, b
  if kind == LIMIT then
    local most, c0, c1, c2, c3 = COUNTS[chr], nil, nil, nil, nil
    if not most then return nil, "character " .. chr .. " has no window" end
    c0, c1, c2, c3, _, _, x2, x3, _, _, y2, y3 = body:unicode(11, LIMIT_BYTES)
    if c0 > most or c1 + c2 + c3 > 0 then return nil, "its count is not 0 to " .. most end
  else
    if chr ~= WAKKA then return nil, "character " .. chr .. " has no reels" end
    b = { body:unicode(11, 30) }
    local why = spins(b, wide)
    if why then return nil, why end
    x2, x3, y2, y3 = b[15], b[16], b[19], b[20]
  end
  if x2 > 127 and x3 % 128 == 127 or y2 > 127 and y3 % 128 == 127 then return nil, "its times are no numbers" end
  return kind, b0 + b1 * 0x100 + b2 * 0x10000 + b3 * 0x1000000, chr, seq, b
end

-- What a body says of itself, { kind, battle, chr, seq }, or nil and why it is no Limit and no Reel. wide, here and below: as
-- for spins(), nil for the rule all games have.
function overdrive.inspect(body, wide)
  local kind, battle, chr, seq = check(body, wide)
  if not kind then return nil, battle end
  return { kind = kind, battle = battle, chr = chr, seq = seq }
end

-- A reader of a body of this kind that is past its head, and the head; or nil and why.
local function open(body, wanted, name, wide)
  local head, why = overdrive.inspect(body, wide)
  if not head then return nil, why end
  if head.kind ~= wanted then return nil, "it is no " .. name end
  local r = bytes.reader(body)
  r:skip(10)
  head.kind = nil
  return r, head
end

-- { battle, chr, seq, count, x, y }, or nil and why.
function overdrive.decode_limit(body)
  local r, m = open(body, LIMIT, "limit")
  if not r then return nil, m end
  m.count, m.x, m.y = r:i32(), r:f32(), r:f32()
  return m
end

-- { battle, chr = 4, seq, symbols, time, start, brnd }, or nil and why.
function overdrive.decode_reel(body, wide)
  local r, m = open(body, REEL, "reel", wide)
  if not r then return nil, m end
  m.symbols, m.brnd = {}, {}
  for i = 1, SYMBOLS do m.symbols[i] = r:u8() end
  m.time, m.start = r:f32(), r:f32()
  for i = 1, WORDS do m.brnd[i] = r:u32() end
  return m
end

local function time_ok(v) return type(v) == "number" and v >= -MOST_F32 and v <= MOST_F32 end

-- A writer with the head of a message, or nil and why.
local function head(m, kind)
  if type(m) ~= "table" then return nil, "it is no table" end
  if not whole(m.battle, 0, 0xFFFFFFFF) then return nil, "battle is no u32" end
  if not whole(m.seq, 1, MOST_SEQ) then return nil, "seq is not 1 to " .. MOST_SEQ end
  return bytes.writer():u8(kind):u32(m.battle):u8(m.chr):i32(m.seq)
end

-- The body of what decode_limit gives, or nil and why no mini-game gives that.
function overdrive.encode_limit(m)
  local most = type(m) == "table" and COUNTS[m.chr]
  if not most then return nil, "chr is not 0, 2 or 5" end
  if not whole(m.count, 0, most) then return nil, "count is not 0 to " .. most end
  if not time_ok(m.x) or not time_ok(m.y) then return nil, "x and y are not two numbers" end
  local w, why = head(m, LIMIT)
  if not w then return nil, why end
  return w:i32(m.count):f32(m.x):f32(m.y):str()
end

local function list_ok(list, count, most)
  if type(list) ~= "table" or #list ~= count then return false end
  for i = 1, count do if not whole(list[i], 0, most) then return false end end
  return true
end

-- The body of what decode_reel gives, or nil and why no reels give that.
function overdrive.encode_reel(m, wide)
  if type(m) ~= "table" or m.chr ~= WAKKA then return nil, "chr is not 4" end
  if not list_ok(m.symbols, SYMBOLS, 0xFF) then return nil, "symbols are not " .. SYMBOLS .. " bytes" end
  local bad = spins(m.symbols, wide)
  if bad then return nil, bad end
  if not time_ok(m.time) or not time_ok(m.start) then return nil, "time and start are not two numbers" end
  if not list_ok(m.brnd, WORDS, 0xFFFFFFFF) then return nil, "brnd is not " .. WORDS .. " u32" end
  local w, why = head(m, REEL)
  if not w then return nil, why end
  for i = 1, SYMBOLS do w:u8(m.symbols[i]) end
  w:f32(m.time):f32(m.start)
  for i = 1, WORDS do w:u32(m.brnd[i]) end
  return w:str()
end

-- ---- the Overdrives of the battle that is shared now -----------------------------------------------------------------

-- How long a held mini-game waits for its result, in seconds: then it is a miss.
local TIMEOUT = 60
local CHARACTERS_LAST = 6
-- Taking turns, whose result counts is known only when this game comes to the command: so each player's are kept apart, under
-- `seq` and a step of their own (self.apart).
local APART = 2048
-- So many of one character's results are kept before this game comes to their mini-games. FFXU itself keeps four.
local AHEAD = 8
-- One player's messages that are looked at between two ticks, less those of theirs that still wait; who sends more loses only
-- their own. A player's game sends one in some seconds. Of all players together one result a tick is checked whole and handed
-- on, the others wait in their order. After so many that no game makes a player is not heard any more in this battle.
local LOOKS, FLAWS = 4, 8
-- A host that stands by and is let go of asks again: at once, then after twice as many ticks each time, up to so many.
local MOST_WAIT = 256
-- The most events taken a tick, and in one with others' results to look at; the most messages sent a tick; all the events
-- FFXU keeps; and the most messages that wait for the link.
local EVENTS, FEWER, SENDS, ALL_EVENTS, MOST_OUT = 16, 8, 2, 32, 32
local EVERYBODY = { 0, 1, 2, 3, 4, 5, 6 }
-- For lib/battle.lua, which counts its work: so many events are asked for a frame, and what it takes to ask for them; and what a
-- tick takes: at least, for an event, for a result that is checked, and to tell FFXU who plays whom.
overdrive.A_FRAME = 2
local A_FRAME, POLLING, TICKING, TELLING, CHECKING, ARMING = 2, 180, 450, 450, 900, 700

-- deps.send(message): a relay message (lib/proto.lua's) goes out; false when it was not taken: then it is given again at
-- the next tick. All others are optional. deps.overdrive_sync: ffxu.overdrive_sync's stand-in, or false for none.
-- deps.log(text). deps.say(text): tells the player. deps.changed(): what the battle's window shows is another now.
--
-- To be read: waiting_for_overdrive, { chr, owner_id, remote } while a mini-game is up (remote: it is played in another
-- game); off: why the Overdrives of this battle are not shared, or nil.
function overdrive.new(deps)
  local sync = deps.overdrive_sync
  if sync == nil then sync = ffxu.overdrive_sync end
  local function nothing() end
  local self = setmetatable({ sync = sync or nil, send = deps.send, log = deps.log or nothing, say = deps.say or nothing,
    changed = deps.changed or nothing, held = false, standing = false, out = {}, events = {} }, overdrive)
  self:forget()
  return self
end

function overdrive:forget()
  self.battle, self.owners, self.rotation, self.turn, self.off, self.waiting_for_overdrive = nil, nil, nil, nil, nil, nil
  self.mark = nil -- the battle's number as a message has it
  self.players = {} -- the ids of those who have a say, as a list
  -- [player id]: how many of their messages are still looked at before the next tick; 0: one more is lost, and that is said
  self.looks, self.spent, self.told = {}, false, {} -- told: [player id], whether it was said in this battle
  self.row, self.judged = {}, false -- results that wait to be checked; was one, since the last tick?
  self.flaws = {} -- [player id]: how many of theirs no game makes
  -- by character: the last mini-game that opened here, and the last that is over
  self.opened, self.done = { [0] = 0, [2] = 0, [4] = 0, [5] = 0 }, { [0] = 0, [2] = 0, [4] = 0, [5] = 0 }
  -- [chr][seq, and taking turns its player's step] = { body, taken }: another player's, not used yet
  self.results = { [0] = {}, [2] = {}, [4] = {}, [5] = {} }
  -- taking turns: [player id], their step; [chr], who gave the command it plays now; [who is gone], who has their place
  self.apart, self.steps, self.by, self.heirs = {}, 0, {}, {}
  -- Reels take only a result with their own spin, and which reels come is not known before they do. So several are kept for
  -- them, each (`next` of the one before) with a spin none before it has. [as in results][1 to 4]: was one with that spin here?
  self.spun = {}
  self.stale = false -- are other characters played here now, perhaps? tick() asks, once for all that came
  -- standing by: how many ticks the next wait has, and how many are left of this one, or until a hold is an old one
  self.wait, self.left = 1, 0
end

-- Taking turns: who has a player's place in the round now.
local function heir(self, id)
  while id and not self.rotation[id] do id = self.heirs[id] end
  return id
end

-- Whose a character is to play: a player's id. Taking turns that is who gave the command it plays, or whoever's turn it is,
-- once on_turn() has said so; and a mini-game that is up stays its player's when the next turn is told already.
function overdrive:player_of(chr)
  if self.take_turns and self.turn then
    local up, id = self.waiting_for_overdrive, self.by[chr] or self.turn
    return up and up.chr == chr and up.owner_id or self.rotation[id] and id or heir(self, id)
  end
  return self.owners[chr]
end

-- Where the result that counts for a mini-game is kept. Taking turns that is the one of who gave the command, even when they
-- are gone since; and when they left none, of who has their place.
function overdrive:place(chr, seq)
  if not self.take_turns then return seq end
  local at = seq + (self.apart[self.by[chr] or self.turn] or 0)
  if self.results[chr][at] then return at end
  return seq + (self.apart[self:player_of(chr)] or 0)
end

-- May a result of this player's change who plays the character here? Taking turns only when the command was theirs.
local function matters(self, chr, from) return not self.take_turns or from == (self.by[chr] or self.turn) end

-- The characters played here. Not one whose next result another player gave while it was theirs (or may have: it still waits
-- to be checked): that one counts in every game, so it has to count here too, and FFXU uses it only for a character that is
-- played elsewhere.
function overdrive:local_actors()
  local out, given, me, row, done = {}, {}, self.me, self.row, self.done
  for i = 1, #row do
    local m = row[i]
    if m.seq == done[m.chr] + 1 and matters(self, m.chr, m.from) then given[m.chr] = true end
  end
  for chr = 0, CHARACTERS_LAST do
    if self:player_of(chr) == me and not given[chr] then
      local of = self.results[chr]
      if not of or not next(of) or not of[self:place(chr, done[chr] + 1)] then out[#out + 1] = chr end
    end
  end
  return out
end

-- Said once for each reason, and the battle goes on: then every game plays all of its Overdrives itself.
function overdrive:refused(why)
  if why ~= self.said then self.log("Overdrives are not shared: " .. why) end
  self.said = why
  return false, why
end

local function ask(self, actors, battle)
  if not self.sync then return self:refused("this FFXU cannot share them") end
  local ok, armed, why = pcall(self.sync.arm, { actors = actors, battle = battle, timeout = TIMEOUT })
  if ok and armed then
    self.held, self.said, self.key, self.ours = true, nil, table.concat(actors, " "), {}
    for i = 1, #actors do self.ours[actors[i]] = true end
    local up = self.waiting_for_overdrive
    if up and up.remote and self.ours[up.chr] then -- it was another's until now
      up.remote = false
      self.changed()
    end
    return true
  end
  why = tostring(why or armed)
  if self.held then -- with the seats of before, a mini-game would wait for somebody who does not play it
    pcall(self.sync.disarm)
    return self:let_go(why)
  end
  return self:refused(why)
end

local function disarm(self)
  if self.held then pcall(self.sync.disarm) end
  self.held, self.events = false, {}
end

-- Tells FFXU which characters are played here, when they are others than before.
function overdrive:arm()
  self.stale = false
  if not self.held or not self.battle then return end
  local actors = self:local_actors()
  if table.concat(actors, " ") ~= self.key then ask(self, actors, self.battle) end
end

local function later(self) self.left, self.wait = self.wait, math.min(2 * self.wait, MOST_WAIT) end

-- FFXU holds the Overdrives no more: the rest of this battle's are played in each game for itself. Between battles, a host
-- that stands by asks for them again.
function overdrive:let_go(why)
  self.held, self.waiting_for_overdrive, self.events = false, nil, {}
  self.players, self.looks, self.row = {}, {}, {}
  self:refused(why)
  if self.battle then
    self.off = why
    self.say("Overdrives are not shared in this battle: " .. why .. ".")
  else later(self) end
  self.changed()
  return false, why
end

-- Holds the Overdrives for a battle to come, whichever it is; or tries again later.
local function hold(self)
  local ok, why = ask(self, EVERYBODY)
  if ok then self.left = MOST_WAIT else later(self) end
  return ok, why
end

-- A tick of a wait: then FFXU is asked again, or the hold is an old one, and the next wait may be a short one.
local function stand(self)
  self.left = self.left - 1
  if self.left > 0 then return end
  if self.held then self.wait = 1 else hold(self) end
end

-- How much of each player is looked at until the next tick.
local function allow(self)
  local looks, players, row = {}, self.players, self.row
  for i = 1, #players do if (self.flaws[players[i]] or 0) < FLAWS then looks[players[i]] = LOOKS end end
  for i = 1, #row do
    local from = row[i].from
    if looks[from] then looks[from] = looks[from] - 1 end
  end
  self.looks, self.spent = looks, row[1] ~= nil
end

-- seats: the player's id of each actor slot from 0, or a lib/seats.lua table. Nobody's (0) are the host's.
local function seat(self, seats, host)
  host = host or 0
  local owners, before = seats.owners or seats, self.owners
  self.owners, self.rotation, self.host = {}, {}, host
  -- Only the word of who commands the character counts. All games have to say the same here, or they go on with different
  -- results: so it hangs only on the seats at this place of the relay's order (the host has those of who is gone from then on).
  -- Taking turns it may come before this game knows whose turn that was: then it is kept, and asked for when that is known.
  local players = {}
  for chr = 0, CHARACTERS_LAST do
    local id = owners[chr] or 0
    if id == 0 then id = host end
    self.owners[chr] = id
    self.rotation[id], players[id] = true, true
    if self.take_turns and not self.apart[id] then
      self.steps = self.steps + APART
      self.apart[id] = self.steps
    end
  end
  players[0], players[self.me] = nil, nil -- nobody, and ourselves: what this game told is no news to it
  self.players = {}
  for id in pairs(players) do self.players[#self.players + 1] = id end
  allow(self)
  -- taking turns: who is gone gave their place in the round away with their characters
  if self.take_turns and before then
    for chr = 0, CHARACTERS_LAST do
      if not self.rotation[before[chr]] then self.heirs[before[chr]] = self.owners[chr] end
    end
  end
  local up = self.waiting_for_overdrive
  if up then
    if self.take_turns and self.turn then up.owner_id = heir(self, up.owner_id)
    else
      self.waiting_for_overdrive = nil -- (player_of() asks it)
      up.owner_id = self:player_of(up.chr)
      self.waiting_for_overdrive = up
    end
  end
end

-- FFXU shares the Overdrives of battles that begin while they are held, and of no other. A guest's game begins after
-- on_battle_start(); but the host's has begun before the mod can give the battle its number. So a host stands by, from when
-- its next battle would be shared: then all is played here until on_battle_start() says otherwise. It may be said again at
-- any time. Answers true, or false and why not now: then tick() goes on asking.
function overdrive:standby(on)
  local before = self.standing
  self.standing = on
  if self.battle or on and self.held then return true end
  if on and before then return false, self.said end
  if on then return hold(self) end
  disarm(self)
  return true
end

-- A shared battle: its number, our player's id, the seats, whether the party's turns go round the players, the host's id, and
-- whether every game in it is FFXU (spins()' `wide`). A guest says so before its game begins the battle (again at each try), a host as soon as it has begun. Answers true,
-- or false and why the Overdrives are not shared; the battle may go on all the same.
function overdrive:on_battle_start(battle, me, seats, take_turns, host, wide)
  local held, new = true, false -- were they held before this? Only since a moment ago?
  if self.battle ~= battle then
    self:drain(ALL_EVENTS)
    held, new = self.held, self.left > 0
    self:forget()
  elseif self.off and host == me then return false, self.off end -- (it runs already: too late for this one)
  self.battle, self.me, self.take_turns, self.off, self.wide = battle, me, take_turns == true, nil, wide == true
  self.mark = bytes.writer():u32(battle):str()
  seat(self, seats, host)
  local ok, why = ask(self, self:local_actors(), battle)
  if ok and host == me and (new or not held) then
    -- A host's battle runs already. Were they not held as it began, FFXU has just given its number to the next one. (Not
    -- asked of an old hold: the mod may hear of the battle a moment before FFXU says that its Overdrives are shared.)
    local read, now = pcall(self.sync.status)
    if not held or not read or type(now) ~= "table" or now.battle ~= battle then
      pcall(self.sync.disarm)
      ok, why = self:let_go("FFXU did not hold them when the battle began")
    end
  end
  if not ok then self.off, self.players, self.looks, self.row = why, {}, {}, {} end
  return ok, why
end

-- Seats have moved, or another player hosts. To be said where the relay's order has it, before what comes after it is read.
-- A mini-game that waits for a player whose character is ours now is decided by FFXU at once: a miss, for all.
function overdrive:on_seats_changed(seats, host)
  if not self.battle then return end
  self:drain() -- (FFXU may have let go of them, and armed again now they would be another battle's)
  if not self.held then return end
  seat(self, seats, host)
  self:arm()
  if self.waiting_for_overdrive then self.changed() end
end

-- Taking turns: whose turn it is now, for each menu point of the party's. Not needed otherwise.
function overdrive:on_turn(id)
  if not self.battle or not self.held or not self.take_turns or not self.rotation[id] then return end
  if id == self.turn and not next(self.by) then return end
  self:drain() -- (a mini-game that has just begun is still the last turn's)
  self.turn, self.by = id, {}
  self:arm()
end

-- Taking turns: the command that a character plays now is this player's. Mostly theirs is the turn; but one that came before
-- its player went is still played, and with it their result.
function overdrive:on_command(chr, id)
  if not self.battle or not self.held or not self.take_turns or not self.results[chr] or id == self.turn then return end
  self:drain()
  self.by[chr] = id
  self:arm()
end

-- The battle is over here, or shared no more. What our player did last still goes to the others, unless `gone`: nobody waits for
-- it any more, or all was told before (told_all).
function overdrive:on_battle_end(gone)
  if not self.battle then return end
  if not gone then self:drain(ALL_EVENTS) end
  self:forget()
  disarm(self)
  if self.standing then hold(self) end
  self.changed()
end

-- We are out of the room.
function overdrive:reset()
  self.standing, self.out = false, {}
  disarm(self)
  self:forget()
end

-- ---- another player's result -----------------------------------------------------------------------------------------

local function give(self, m)
  local ok, taken = pcall(self.sync.apply_result, m.body)
  m.taken = ok and taken == true
  return m.taken
end

-- Has a result for these reels nothing new? Was one here with each of its spins, then whichever reels they are, it is not the
-- first or does not fit. (The first symbol of a spin says whether it ran.)
local function seen(spun, body)
  local a, _, _, b, _, _, c, _, _, d = body:unicode(11, 20)
  return (a == NO_SYMBOL or spun[1]) and (b == NO_SYMBOL or spun[2]) and (c == NO_SYMBOL or spun[3])
    and (d == NO_SYMBOL or spun[4])
end

-- Checks a result whole; when it is one it has its mini-game, and FFXU gets it. But one that FFXU refuses while that very
-- mini-game waits is no result of it, and takes nobody's place. True, or false and why not.
local function judge(self, m)
  local chr, seq, body, at = m.chr, m.seq, m.body, m.at
  local of, spun = self.results[chr], chr == WAKKA and self.spun[at]
  local last = of[at]
  local ours = self.ours[chr]
  if ours and matters(self, chr, m.from) or not ours and self:player_of(chr) == self.me then self.stale = true end
  if seq <= self.done[chr] or last and not spun or spun and seen(spun, body) then
    return false, "that Overdrive has its result"
  end
  local kind, why, _, _, symbols = check(body, self.wide)
  if not kind then
    local flaws = (self.flaws[m.from] or 0) + 1
    self.flaws[m.from], self.spent = flaws, true
    if flaws >= FLAWS then self.looks[m.from] = nil end
    return false, why
  end
  if symbols then
    spun = spun or {}
    self.spun[at] = spun
    for i = 1, 4 do if symbols[3 * i - 2] ~= NO_SYMBOL then spun[i] = true end end -- (as seen() asks)
  end
  local up = self.waiting_for_overdrive
  if up and up.remote and up.chr == chr and self.opened[chr] == seq and (not self.take_turns or at == self:place(chr, seq)
      or m.from == up.owner_id) then
    if not give(self, m) then return false, "it is not for the mini-game that is up" end
    of[at] = m
  elseif last then -- (FFXU gets it only if none before it fits)
    while last.next do last = last.next end
    last.next = m
  else
    of[at] = m
    if self.stale then self:arm() end -- (FFXU takes none for a character that is played here)
    -- (FFXU keeps the first of all; taking turns that may be one that does not count, so it waits for its mini-game)
    if self.held and not self.take_turns then give(self, m) end
  end
  return true
end

local TOO_MANY = " sent more than " .. LOOKS .. " Overdrive results at once: some are lost"

-- A Limit or a Reel of the battle channel, `from` as the relay says it: to be given in the relay's order. True when it
-- counts (or, when many came at once, may count: it waits for the next tick), or false and why not. The first one for a
-- mini-game does, whoever sends another; it may come before that mini-game begins here. What costs little is asked first: a
-- member may send what it likes. only_ask: nothing is taken, and true is that it may count still, whether there is room for it
-- now or not. (One function for both: another call for each message is more than a flood leaves room for.)
function overdrive:on_wire(from, body, only_ask)
  local looks = self.looks[from]
  if not looks then return false, "they are not heard" end
  if looks > 0 then self.looks[from], self.spent = looks - 1, true
  elseif not only_ask then -- it is lost, and that is said once a player and battle
    if not self.told[from] then self.log("player " .. from .. TOO_MANY) end
    self.looks[from], self.told[from] = nil, true
    return false, "they sent too many at once"
  end
  local size = type(body) == "string" and #body
  if size ~= LIMIT_BYTES and size ~= REEL_BYTES then return false, "it is no result" end
  if body:sub(2, 5) ~= self.mark then return false, "it is another battle's" end
  local chr, s0, s1, s2, s3 = body:unicode(6, 10)
  local of, seq = self.results[chr], s0 + s1 * 0x100 + (s2 + s3) * 0x10000 -- (over 0xFFFF is too far ahead in any case)
  if not of then return false, "that character has no mini-game" end
  local at = seq
  if self.take_turns then
    if not self.rotation[from] then return false, "that character is not theirs" end
    at = at + self.apart[from]
  elseif self.owners[chr] ~= from then return false, "that character is not theirs" end
  local first, spun = of[at], chr == WAKKA and self.spun[at]
  if seq <= self.done[chr] or first and (not spun or first.body == body) or spun and seen(spun, body) then
    return false, "that Overdrive has its result"
  end
  if seq > self.opened[chr] + AHEAD then return false, "that Overdrive is too far ahead" end
  if only_ask then return true end
  local m = { from = from, body = body, chr = chr, seq = seq, at = at }
  if not self.judged and not self.row[1] then
    self.judged = true
    return judge(self, m)
  end
  self.row[#self.row + 1] = m
  if self.ours[chr] and matters(self, chr, from) then self.stale = true end
  return true
end

-- Is as much of this player's looked at as may be before the next tick, so that on_wire() would lose one more?
function overdrive:full(from) return self.looks[from] == 0 end

-- May this one of theirs count still, so that it is worth keeping until there is room? To be asked only while full(). (Who
-- sends what cannot is not waited for: of what can there are only so many, since AHEAD bounds them and each counts once.)
function overdrive:may_count(from, body) return (self:on_wire(from, body, true)) end

-- ---- what FFXU tells -------------------------------------------------------------------------------------------------

local event = {}

-- Can two Reels be for the same reels? (Our own shows which they were.)
local function alike(a, b)
  if type(b) ~= "string" or #b ~= REEL_BYTES then return true end
  for i = 11, 20, 3 do if a:byte(i) ~= NO_SYMBOL and b:byte(i) ~= NO_SYMBOL then return true end end
  return false
end

function event.overdrive_open(self, e)
  local chr, seq = e.chr, e.seq
  self.opened[chr] = math.max(self.opened[chr], seq)
  self.waiting_for_overdrive = nil -- (player_of() asks it)
  self.waiting_for_overdrive = { chr = chr, owner_id = self:player_of(chr), remote = e.remote == true }
  -- It may have come when the game could not take it yet. Early reels are given again in any case: FFXU drops those for
  -- other reels without a word. When it takes none, it has the first already or none fits.
  local of, at = self.results[chr], self:place(chr, seq)
  local m = of[at]
  if m and e.remote and (chr == WAKKA or not m.taken) then
    while m and not give(self, m) do m = m.next end
    of[at], self.stale = m, true
  end
  self.changed()
end

function event.overdrive_result(self, e)
  local chr, seq, of = e.chr, e.seq, self.results[e.chr]
  if seq <= self.done[chr] then return end -- said twice
  local theirs = of[self:place(chr, seq)]
  while chr == WAKKA and e.send and theirs and not alike(theirs.body, e.body) do theirs = theirs.next end
  for n in pairs(of) do if n % APART <= seq then of[n] = nil end end
  if chr == WAKKA then for n in pairs(self.spun) do if n % APART <= seq then self.spun[n] = nil end end end
  self.done[chr], self.opened[chr] = seq, math.max(self.opened[chr], seq)
  self.waiting_for_overdrive = nil
  if e.from == "timeout" then self.log("no result came for an Overdrive of character " .. chr .. ": a miss") end
  if e.send and theirs then
    self.log("an Overdrive of character " .. chr .. " had another player's result already: ours is not sent")
  elseif e.send then
    local kind, battle, whose, which = check(e.body, self.wide)
    if not kind or battle ~= self.battle or whose ~= chr or which ~= seq then
      local why = e.why or not kind and battle or "it is another's"
      self.log("our result for an Overdrive of character " .. chr .. " cannot be sent: " .. tostring(why))
    elseif #self.out >= MOST_OUT then self.log("our result for an Overdrive is not sent: too much waits")
    else self.out[#self.out + 1] = e.body end
  end
  if theirs or not self.ours[chr] or self.by[chr] then self.stale = true end -- (it may be ours to play again)
  self.changed()
end

-- Asks FFXU what there is to tell, up to so many things, and keeps them for drain(). Answers how many wait then.
function overdrive:ask_events(most)
  local waiting = self.events
  if not self.held or #waiting >= most then return #waiting end
  local ok, events = pcall(self.sync.poll, most - #waiting)
  if ok and type(events) == "table" then for i = 1, #events do waiting[#waiting + 1] = events[i] end end
  return #waiting
end

-- Has FFXU told everything so far?
function overdrive:told_all() return self:ask_events(A_FRAME) == 0 end

-- Asks what there is to tell, once a frame; answers what that took.
function overdrive:look()
  if not self.held then return 0 end
  self:ask_events(A_FRAME)
  return POLLING
end

-- What tick(A_FRAME) will take now, in steps; 0: there is nothing to do, and none is needed. (Most frames have nothing: what is
-- set aside for no use is missing where a slow game reads what a flood brings.)
function overdrive:price()
  local n, waits = #self.events, self.standing and not self.battle and self.left > 0
  if n == 0 and not self.row[1] and not self.stale and not self.spent and not self.out[1] and not waits then return 0 end
  local arms = n > 0 or self.row[1] or self.stale or waits and self.left == 1
  return TICKING + n * TELLING + (self.row[1] and CHECKING or 0) + (arms and ARMING or 0)
end

-- Takes what FFXU has to tell.
function overdrive:drain(most)
  if not self.held then return end
  self:ask_events(most or self.spent and FEWER or EVENTS)
  local events = self.events
  self.events = {}
  for i = 1, #events do
    local e = events[i]
    if e.kind == "overdrive_off" then self:let_go(tostring(e.why))
    -- (one without a number is a battle's that is not shared)
    elseif event[e.kind] and self.battle and e.battle == self.battle and self.results[e.chr] then event[e.kind](self, e) end
  end
end

-- Once a frame, after its messages were read. most: how many events are taken at most (nil: 16, or 8 in a frame with results
-- of others), for a frame that is short of time; the others are told in the next.
function overdrive:tick(most)
  self:drain(most)
  if not self.judged and self.row[1] then judge(self, table.remove(self.row, 1)) end
  self.judged = false
  if self.stale then self:arm() end
  if self.spent then allow(self) end
  if self.left > 0 and self.standing and not self.battle then stand(self) end
  local out = self.out
  for _ = 1, SENDS do
    if not out[1] then return end
    local message = { type = "Relay", channel = overdrive.CHANNEL, target = 0, flags = 0, payload = out[1] }
    if self.send(message) == false then return end
    table.remove(out, 1)
  end
end

return overdrive
