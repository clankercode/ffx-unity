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

-- Why no reels stop like this, or nil. Three symbols for each kind of reels (Element, Attack, Status, Aurochs), all of them
-- or none: 0xFF is a spin that did not run. One did, or the game that takes the result crashes on it.
local function spins(symbols)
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

-- Whose result a body is: its kind, battle, chr and seq; or nil and why no player's game makes it. All of it is checked, and
-- it never raises, whatever a stranger sent. (The bytes are looked at as characters, since a call for every field takes four
-- times the work. A float whose exponent is all ones, its last byte 0x7F or 0xFF and the top bit of the one before, is
-- infinite or no number.)
local function check(body)
  if type(body) ~= "string" then return nil, "it is no message" end
  local size = #body
  if size ~= LIMIT_BYTES and size ~= REEL_BYTES then return nil, "it has " .. size .. " bytes" end
  if not pcall(bytes.reader, body) then return nil, "it is no byte string" end
  local kind, b0, b1, b2, b3, chr, s0, s1, s2, s3 = body:unicode(1, 10)
  if kind ~= (size == LIMIT_BYTES and LIMIT or REEL) then return nil, "it is of kind " .. kind end
  local seq = s0 + s1 * 0x100 + s2 * 0x10000 + s3 * 0x1000000 -- (one below 0 is over 2^31 here)
  if seq < 1 or seq > MOST_SEQ then return nil, "its seq is " .. seq end
  local x2, x3, y2, y3, _
  if kind == LIMIT then
    local most, c0, c1, c2, c3 = COUNTS[chr], nil, nil, nil, nil
    if not most then return nil, "character " .. chr .. " has no window" end
    c0, c1, c2, c3, _, _, x2, x3, _, _, y2, y3 = body:unicode(11, LIMIT_BYTES)
    if c0 > most or c1 + c2 + c3 > 0 then return nil, "its count is not 0 to " .. most end
  else
    if chr ~= WAKKA then return nil, "character " .. chr .. " has no reels" end
    local b = { body:unicode(11, 30) }
    local why = spins(b)
    if why then return nil, why end
    x2, x3, y2, y3 = b[15], b[16], b[19], b[20]
  end
  if x2 > 127 and x3 % 128 == 127 or y2 > 127 and y3 % 128 == 127 then return nil, "its times are no numbers" end
  return kind, b0 + b1 * 0x100 + b2 * 0x10000 + b3 * 0x1000000, chr, seq
end

-- What a body says of itself, { kind, battle, chr, seq }, or nil and why it is no Limit and no Reel.
function overdrive.inspect(body)
  local kind, battle, chr, seq = check(body)
  if not kind then return nil, battle end
  return { kind = kind, battle = battle, chr = chr, seq = seq }
end

-- A reader of a body of this kind that is past its head, and the head; or nil and why.
local function open(body, wanted, name)
  local head, why = overdrive.inspect(body)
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
function overdrive.decode_reel(body)
  local r, m = open(body, REEL, "reel")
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
function overdrive.encode_reel(m)
  if type(m) ~= "table" or m.chr ~= WAKKA then return nil, "chr is not 4" end
  if not list_ok(m.symbols, SYMBOLS, 0xFF) then return nil, "symbols are not " .. SYMBOLS .. " bytes" end
  local bad = spins(m.symbols)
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
-- So many of one character's results are kept before this game comes to their mini-games. FFXU itself keeps four.
local AHEAD = 8
-- One player's messages that are looked at between two ticks, less those of theirs that still wait; who sends more loses only
-- their own. A player's game sends one in some seconds. Of all players together one result a tick is checked whole and handed
-- on, the others wait in their order. After so many that no game makes a player is not heard any more in this battle.
local LOOKS, FLAWS = 4, 8
-- The most events taken, and messages sent, a tick; all the events FFXU keeps; and the most messages that wait for the link.
local EVENTS, SENDS, ALL_EVENTS, MOST_OUT = 16, 2, 32, 32
local EVERYBODY = { 0, 1, 2, 3, 4, 5, 6 }

-- deps.send(message): a relay message (lib/proto.lua's) goes out; false when it was not taken: then it is given again at
-- the next tick. All others are optional. deps.overdrive_sync: ffxu.overdrive_sync's stand-in, or false for none.
-- deps.log(text). deps.say(text): tells the player. deps.changed(): what the battle's window shows is another now.
--
-- To be read: waiting_for_overdrive, { chr, owner_id, remote } while a mini-game is up (remote: it is played in another
-- game); off: why FFXU let go of the Overdrives in this battle, or nil.
function overdrive.new(deps)
  local sync = deps.overdrive_sync
  if sync == nil then sync = ffxu.overdrive_sync end
  local function nothing() end
  local self = setmetatable({ sync = sync or nil, send = deps.send, log = deps.log or nothing, say = deps.say or nothing,
    changed = deps.changed or nothing, held = false, standing = false, out = {} }, overdrive)
  self:forget()
  return self
end

function overdrive:forget()
  self.battle, self.owners, self.rotation, self.turn, self.off, self.waiting_for_overdrive = nil, nil, nil, nil, nil, nil
  self.mark = nil -- the battle's number as a message has it
  self.players = {} -- the ids of those who have a say, as a list
  self.looks, self.spent = {}, false -- [player id]: how many of their messages are still looked at before the next tick
  self.row, self.judged = {}, false -- results that wait to be checked; was one, since the last tick?
  self.flaws = {} -- [player id]: how many of theirs no game makes
  -- by character: the last mini-game that opened here, and the last that is over
  self.opened, self.done = { [0] = 0, [2] = 0, [4] = 0, [5] = 0 }, { [0] = 0, [2] = 0, [4] = 0, [5] = 0 }
  self.results = { [0] = {}, [2] = {}, [4] = {}, [5] = {} } -- [chr][seq] = { body, taken }: another player's, not used yet
end

-- Whose a character is to play: a player's id. Taking turns that is whoever's turn it is, once on_turn() has said so; and a
-- mini-game that is up stays its player's when the next turn is told already.
function overdrive:player_of(chr)
  if self.take_turns and self.turn then
    local up = self.waiting_for_overdrive
    return up and up.chr == chr and up.owner_id or self.turn
  end
  local owner = self.owners[chr]
  return owner ~= 0 and owner or self.host
end

-- The characters played here. Not one whose next result another player gave while it was theirs (or may have: it still waits
-- to be checked): that one counts in every game, so it has to count here too, and FFXU uses it only for a character that is
-- played elsewhere.
function overdrive:local_actors()
  local out, given = {}, {}
  for _, m in ipairs(self.row) do if m.seq == self.done[m.chr] + 1 then given[m.chr] = true end end
  for chr = 0, CHARACTERS_LAST do
    local of = self.results[chr]
    if self:player_of(chr) == self.me and not given[chr] and not (of and of[self.done[chr] + 1]) then out[#out + 1] = chr end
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
    self.held, self.said = true, nil
    self.key = table.concat(actors, " ")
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
  self.held = false
end

-- Tells FFXU which characters are played here, when they are others than before.
function overdrive:arm()
  if not self.held or not self.battle then return end
  local actors = self:local_actors()
  if table.concat(actors, " ") ~= self.key then ask(self, actors, self.battle) end
end

-- FFXU holds the Overdrives no more: the rest of this battle's are played in each game for itself.
function overdrive:let_go(why)
  self.held, self.off, self.waiting_for_overdrive = false, why, nil
  self.players, self.looks, self.row = {}, {}, {}
  self:refused(why)
  if self.battle then self.say("Overdrives are not shared any more: " .. why .. ".") end
  self.changed()
  return false, why
end

-- How much of each player is looked at until the next tick.
local function allow(self)
  local looks = {}
  for _, id in ipairs(self.players) do if (self.flaws[id] or 0) < FLAWS then looks[id] = LOOKS end end
  for _, m in ipairs(self.row) do
    local n = looks[m.from]
    if n then looks[m.from] = n > 1 and n - 1 or nil end
  end
  self.looks, self.spent = looks, self.row[1] ~= nil
end

-- seats: the player's id of each actor slot from 0, or a lib/seats.lua table. Nobody's (0) are the host's.
local function seat(self, seats, host)
  host = host or 0
  local owners, before = seats.owners or seats, self.owners
  self.owners, self.rotation, self.host = {}, {}, host
  local players = { [host] = true }
  for chr = 0, CHARACTERS_LAST do
    local id = owners[chr] or 0
    self.owners[chr] = id
    if id ~= 0 then self.rotation[id], players[id] = true, true end
  end
  players[0], players[self.me] = nil, nil -- nobody, and ourselves: what this game told is no news to it
  self.players = {}
  for id in pairs(players) do self.players[#self.players + 1] = id end
  allow(self)
  -- taking turns: who is gone gave their place in the round away with their characters
  local function heir(id)
    if not id or self.rotation[id] then return id end
    for chr = 0, CHARACTERS_LAST do
      if before[chr] == id and self.owners[chr] ~= 0 then return self.owners[chr] end
    end
    return host
  end
  local up = self.waiting_for_overdrive
  self.turn = heir(self.turn)
  if up then
    if self.turn then up.owner_id = heir(up.owner_id) else up.owner_id = self:player_of(up.chr) end
    if up.owner_id == self.me then up.remote = false end
  end
end

-- FFXU shares the Overdrives of battles that begin while they are held, and of no other. A guest's game begins after
-- on_battle_start(); but the host's has begun before the mod can give the battle its number. So a host stands by, from when
-- its next battle would be shared: then all is played here until on_battle_start() says otherwise. It may be said again at
-- any time. Answers true, or false and why.
function overdrive:standby(on)
  self.standing = on
  if self.battle then return true end
  if on then return self.held or ask(self, EVERYBODY) end
  disarm(self)
  return true
end

-- A shared battle: its number, our player's id, the seats, whether the party's turns go round the players, and the host's
-- id. A guest says so before its game begins the battle (again at each try), a host as soon as it has begun. Answers true,
-- or false and why the Overdrives are not shared; the battle may go on all the same.
function overdrive:on_battle_start(battle, me, seats, take_turns, host)
  if self.battle ~= battle then
    self:drain(ALL_EVENTS)
    self:forget()
  end
  self.battle, self.me, self.take_turns, self.off = battle, me, take_turns == true, nil
  self.mark = bytes.writer():u32(battle):str()
  seat(self, seats, host)
  local ok, why = ask(self, self:local_actors(), battle)
  if not ok then self.players, self.looks = {}, {} end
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
  if not self.battle or not self.held or not self.take_turns or id == self.turn or not self.rotation[id] then return end
  self:drain() -- (a mini-game that has just begun is still the last turn's)
  self.turn = id
  self:arm()
end

-- The battle is over here, or shared no more. What our player did last still goes to the others.
function overdrive:on_battle_end()
  if not self.battle then return end
  self:drain(ALL_EVENTS)
  self:forget()
  disarm(self)
  if self.standing then ask(self, EVERYBODY) end
  self.changed()
end

-- We are out of the room.
function overdrive:reset()
  self.standing, self.out = false, {}
  disarm(self)
  self:forget()
end

-- ---- another player's result -----------------------------------------------------------------------------------------

-- May this player's word for a character count? Every game has to say the same here, or they go on with different results:
-- so it hangs only on the seats at this place of the relay's order. Taking turns anyone of the round may have been the one:
-- it can come before this game knows whose turn that was. The host decides for who is gone.
function overdrive:may(from, chr)
  return from == self.host or self.owners[chr] == from or self.take_turns and self.rotation[from] == true
end

local function give(self, result)
  local ok, taken = pcall(self.sync.apply_result, result.body)
  result.taken = ok and taken == true
end

-- Checks a result whole; when it is one it has its mini-game, and FFXU gets it. True, or false and why not.
local function judge(self, m)
  local of, ours = self.results[m.chr], self:player_of(m.chr) == self.me
  if of[m.seq] or m.seq <= self.done[m.chr] then return false, "that Overdrive has its result" end
  local kind, why = check(m.body)
  if not kind then
    self.looks[m.from], self.flaws[m.from] = nil, (self.flaws[m.from] or 0) + 1
    if ours then self:arm() end
    return false, why
  end
  of[m.seq] = m
  if ours then self:arm() end
  if self.held then give(self, m) end
  return true
end

-- A Limit or a Reel of the battle channel, `from` as the relay says it: to be given in the relay's order. True when it
-- counts (or, when many came at once, may count: it waits for the next tick), or false and why not. The first one for a
-- mini-game does, whoever sends another; it may come before that mini-game begins here. What costs little is asked first: a
-- member may send what it likes.
function overdrive:on_wire(from, body)
  local looks = self.looks[from]
  if not looks then return false, "they are not heard" end
  self.looks[from], self.spent = looks > 1 and looks - 1 or nil, true
  local size = type(body) == "string" and #body
  if size ~= LIMIT_BYTES and size ~= REEL_BYTES then return false, "it is no result" end
  if body:sub(2, 5) ~= self.mark then return false, "it is another battle's" end
  local chr, s0, s1, s2, s3 = body:unicode(6, 10)
  local of, seq = self.results[chr], s0 + s1 * 0x100 + (s2 + s3) * 0x10000 -- (over 0xFFFF is too far ahead in any case)
  if not of then return false, "that character has no mini-game" end
  if not self:may(from, chr) then return false, "that character is not theirs" end
  if of[seq] or seq <= self.done[chr] then return false, "that Overdrive has its result" end
  if seq > self.opened[chr] + AHEAD then return false, "that Overdrive is too far ahead" end
  local m = { from = from, body = body, chr = chr, seq = seq }
  if not self.judged and not self.row[1] then
    self.judged = true
    return judge(self, m)
  end
  self.row[#self.row + 1] = m
  if self:player_of(chr) == self.me then self:arm() end
  return true
end

-- ---- what FFXU tells -------------------------------------------------------------------------------------------------

local event = {}

function event.overdrive_open(self, e)
  local chr, seq = e.chr, e.seq
  self.opened[chr] = math.max(self.opened[chr], seq)
  self.waiting_for_overdrive = nil -- (player_of() asks it)
  self.waiting_for_overdrive = { chr = chr, owner_id = self:player_of(chr), remote = e.remote == true }
  -- it may have come when the game could not take it yet
  local result = self.results[chr][seq]
  if result and not result.taken and e.remote then give(self, result) end
  self.changed()
end

function event.overdrive_result(self, e)
  local chr, seq, of = e.chr, e.seq, self.results[e.chr]
  if seq <= self.done[chr] then return end -- said twice
  local theirs = of[seq]
  for n in pairs(of) do if n <= seq then of[n] = nil end end
  self.done[chr], self.opened[chr] = seq, math.max(self.opened[chr], seq)
  self.waiting_for_overdrive = nil
  if e.from == "timeout" then self.log("no result came for an Overdrive of character " .. chr .. ": a miss") end
  if e.send and theirs then
    self.log("an Overdrive of character " .. chr .. " had another player's result already: ours is not sent")
  elseif e.send then
    local kind, battle, whose, which = check(e.body)
    if not kind or battle ~= self.battle or whose ~= chr or which ~= seq then
      local why = e.why or not kind and battle or "it is another's"
      self.log("our result for an Overdrive of character " .. chr .. " cannot be sent: " .. tostring(why))
    elseif #self.out >= MOST_OUT then self.log("our result for an Overdrive is not sent: too much waits")
    else self.out[#self.out + 1] = e.body end
  end
  if theirs or of[seq + 1] or self.take_turns then self.stale = true end -- (it may be ours to play again)
  self.changed()
end

-- Takes what FFXU has to tell.
function overdrive:drain(most)
  if not self.held then return end
  local ok, events = pcall(self.sync.poll, most or EVENTS)
  if not ok or type(events) ~= "table" then return end
  for i = 1, #events do
    local e = events[i]
    if e.kind == "overdrive_off" then self:let_go(tostring(e.why))
    -- (one without a number is a battle's that is not shared)
    elseif event[e.kind] and self.battle and e.battle == self.battle and self.results[e.chr] then event[e.kind](self, e) end
  end
  if self.stale then
    self.stale = false
    self:arm()
  end
end

-- Once a frame, after its messages were read. most: how many events are taken at most (nil: 16), for a frame that is short of
-- time; the others are told in the next.
function overdrive:tick(most)
  self:drain(most)
  local m = not self.judged and self.row[1]
  if m then table.remove(self.row, 1) end
  if self.spent then allow(self) end
  if m then judge(self, m) end
  self.judged = false
  local out = self.out
  for _ = 1, SENDS do
    if not out[1] then return end
    local message = { type = "Relay", channel = overdrive.CHANNEL, target = 0, flags = 0, payload = out[1] }
    if self.send(message) == false then return end
    table.remove(out, 1)
  end
end

return overdrive
