-- Co-op battles: several games play the same battle. The host's game sends how it starts, then only commands travel, and
-- every game plays them at the same turns. This file is the rules: who starts, who is waited for, whose turn it is, and
-- what happens when somebody is late, silent or gone. The battle itself is FFXU's (`sync`: ffxu.battle_sync, mod API 61),
-- which also keeps a guest's own save and gives it back whatever happens here.
--
-- Everything is judged in the order the relay brings it, the same for all. The host alone decides, and does what it
-- decided only when its own message comes back: so all games change a seat, or begin, at the same place in that order.
--
-- Whoever drops out plays the battle to its end alone, with every character, and nobody is ever left waiting for good.
local Proto = require("lib.battle_proto")
local Seats = require("lib.seats")
local Turns = require("lib.turns")
local bytes = ffxu.bytes
local battle = {}
battle.__index = battle

battle.COOP = 1 -- the room mode
local OTHERS, EVERYONE = 0, 0xFFFFFFFF
-- How long, in the battle's own time (lib/turns.lua): the host waits for the others to load; a guest tries to begin, loads,
-- and waits for the host's word; anybody waits for the host to give a gone player's seats to somebody
-- (in a room whose relay settles who hosts next that takes longer).
local BARRIER_MS, APPLY_MS, LOAD_MS, GO_MS, SEAT_MS, SEAT_HANDOVER_MS = 12000, 12000, 30000, 30000, 10000, 30000
-- A player whose turn does not come for twice its limit, but this at least, has their seats taken by the host. Without a
-- limit they may think as long as they like: only a game that says nothing at all for this long (not even where its player
-- is) has stopped. After the host's own battle is over nobody has long to wait.
local SILENT_LEAST_MS, SILENT_MS, OVER_MS = 20000, 90000, 10000
-- How often the room is looked at (who may share battles, whose link is late), and a start tried again.
local LOOK_MS, AGAIN_MS = 250, 250
-- What one member may send on the battle channel: a player's game says two or three things a turn. BURST at once (what
-- piled up while this game stood still), PER_S a second after that, and a Start counts for START of them. Who sends more is
-- not heard any more in this room.
local BURST, PER_S, START = 128, 4, 32
-- A message whole, as the relay hands it on: 27 bytes, then the payload.
local HEAD = 27
-- At most this many messages wait to go out, or for a Start to be read; and commands for their turn.
local MOST_OUT, MOST_IN, MOST_HELD = 128, 512, 64
-- A command goes to the game when its turn is this near; one further ahead waits here.
local NEAR = 2
-- What a frame takes here, measured as main.lua's costs are: in a room of battles, a look at it (and for each member), an
-- event of the game's, a message that waited, one that goes out, and what a Start costs for each of its bytes.
local IDLE, LOOKING, LOOKING_EACH, EVENT, WAITED, SENDING, READING_BYTE, SENDING_BYTE = 260, 500, 60, 1300, 700, 700, 0.2, 0.3
-- An event looks through the commands that wait for their turn, each.
local HELD_EACH = 14
-- Who sits in the party's slots, as the window names them.
local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour", "Valefor", "Ifrit", "Ixion",
  "Shiva", "Bahamut", "Anima", "Yojimbo", "Cindy", "Sandy", "Mindy" }
-- Why no battle is shared is said aloud once it has been so for this long: who has just come has not introduced themselves.
local TELL_MS = 5000
-- What a battle has set aside for it in any case, and the most a Start may ask for.
local PLAYING, MOST = 3300, 12000

-- o.room: a lib/room.lua room. o.sync: ffxu.battle_sync, or nil. o.send(message): true when the link took it. o.clock():
-- milliseconds that only go up. o.up(): is the relay heard, now? o.say(text): tells the player. o.log(text).
-- o.pulse(id): any value that is another whenever something new came of a member. o.changed(room): something the battle's
-- window shows is another now; `room`: whether the room shares battles at all.
function battle.new(o)
  local self = setmetatable({ room = o.room, sync = o.sync, send = o.send, now_ms = o.clock, up = o.up, say = o.say, log = o.log,
    pulse = o.pulse or function() end, changed = o.changed or function() end, counter = 0 }, battle)
  self.look = function(id, body) return self:lets_in(id, body) end
  self:reset()
  return self
end

function battle:reset()
  self.open, self.now, self.next, self.armed, self.why = false, nil, nil, nil, nil
  self.out, self.buckets, self.aside, self.asides, self.late, self.choked = {}, {}, {}, 0, {}, false
  self.why_ms, self.barred = nil, false
  self.alive, self.pulses, self.last = {}, {}, nil -- when somebody was last heard of, and by what
  self.clock, self.ms, self.look_ms = Turns.clock(), 0, 0
end

-- Can this game share battles, and tell the others so? Asked anew before each connection, since it hangs on the player's
-- own switches. Answers why not, or nil.
function battle:check(announce)
  self.can, self.cannot = Proto.able(self.sync)
  Proto.advertise(announce, self.can)
  return self.cannot
end

-- ---- in and out of a room --------------------------------------------------------------------------------------------

-- We are in a room, or its mode is another now.
function battle:enter()
  local open = self.can ~= nil and self.room.mode == battle.COOP
  if open == self.open then return end
  if open then
    self:reset()
    self.open = true
    self.room:listen(Proto.CHANNEL, self.look)
  else self.look_ms = 0 end -- the look closes it, once a battle that runs is over and all is said
end

function battle:close()
  self.room:listen(Proto.CHANNEL, nil)
  if self.held then
    if self.armed then self.sync.arm(nil) end
    self.sync.release()
  end
  self.held = false
  self:reset()
end

-- The room is gone, and all that was to be said in it.
function battle:left()
  if not self.open then return end
  if self.now or self.next then self:alone("you are out of the room") end
  self:close()
end

-- Those who play now: no spectators, and nobody whose link is lost or who is away.
function battle:players()
  local out = {}
  for _, id in ipairs(self.room.order) do
    local m = self.room.members[id]
    if not m.spectator and (not m.gone or id == self.room.me) then out[#out + 1] = id end
  end
  return out
end

-- "host", "guest", or nil and why no battle is shared in this room now.
function battle:role()
  local room = self.room
  if room.mode ~= battle.COOP then return nil end
  if room.replaying then return nil end
  if room.pending then return nil, "The host is changing." end
  if room.host == 0 then return nil, "The room has no host: battles are not shared." end
  for _, id in ipairs(room.order) do
    if id ~= room.me then
      local bar = Proto.bars(self.can, room.members[id])
      if bar then return nil, "Battles are not shared: " .. bar .. ".", true end
    end
  end
  local mine = room.members[room.me]
  if not mine or mine.spectator then return nil end
  if #self:players() < 2 then return nil, "Battles are shared once somebody else is here." end
  return room.host == room.me and "host" or "guest"
end

-- Looks at the room: may battles be shared, and are we ready for them? What runs is never touched by it.
function battle:look_around()
  self.late = {}
  for id, m in pairs(self.room.members) do
    if id ~= self.room.me and not m.spectator then
      if m.link == 1 or m.link == 2 then self.late[#self.late + 1] = id end
      local pulse = self.pulse(id)
      if pulse ~= self.pulses[id] then self.pulses[id], self.alive[id] = pulse, self.ms end
    end
  end
  if self.now or self.next then return end
  if self.room.mode ~= battle.COOP then -- (what is still to go out goes first)
    if not self.out[1] then self:close() end
    return
  end
  local role, why, barred = self:role()
  if role ~= self.armed then
    local ok, no = true, nil
    if role and not self.held then
      ok, no = self.sync.acquire()
      self.held = ok == true
    end
    if ok and self.held then ok, no = self.sync.arm(role) end
    if ok then
      self.armed = role
      self.changed(true)
    else
      why = "Battles are not shared: " .. tostring(no) .. "."
      if self.held then self.sync.release() end
      self.held, self.armed = false, nil
    end
  end
  if why ~= self.why then
    self.why, self.why_ms = why, barred and self.ms or nil
    self.changed(true)
  elseif self.why_ms and self.ms - self.why_ms >= TELL_MS then
    self.why_ms = nil
    self.say(why)
  end
end

-- ---- what goes out ---------------------------------------------------------------------------------------------------

-- Everything goes out in its order, from tick(): what the link refuses now waits.
function battle:post(message, size)
  local out = self.out
  if #out >= MOST_OUT then self.choked = true return end -- nothing may be left out: tick() ends the sharing
  out[#out + 1] = { message = message, cost = SENDING + (size or 0) * SENDING_BYTE }
end

function battle:tell(target, m)
  local payload, why = Proto.encode(m)
  local message = payload and self.room:relay(Proto.CHANNEL, target, 0, payload)
  if message then return self:post(message) end
  self.log("a battle message was not sent: " .. tostring(why or "no room"))
  self.choked = true
end

-- The relay is told which shared battle its host is in, before the others are, and that it is over: it goes by that when
-- the host leaves.
function battle:context(id)
  self:post{ type = "HostCtx", ctx = id and bytes.writer():u8(1):u32(id):str() or "" }
end

-- ---- what comes in ---------------------------------------------------------------------------------------------------

-- Looks at a message of the battle channel as it comes (lib/room.lua's listen()): true when it may wait to be read. What
-- cannot be a battle message is dropped by its length alone.
function battle:lets_in(id, body)
  if self.buckets[id] and self.buckets[id].over then return false end
  local size = #body - HEAD
  local price = (size == 13 or size == Proto.MOST) and 1 or size >= 300 and START
  if not price then return false end
  local b, now = self.buckets[id], self.now_ms()
  if not b then
    b = { left = BURST, at = now }
    self.buckets[id] = b
  end
  b.left, b.at = math.min(BURST, b.left + (now - b.at) * PER_S / 1000) - price, now
  if b.left >= 0 then return true end
  self:flooded(id)
  return false
end

-- A whole message over the room's usual size: a Start with a large save block, or something to be dropped. The Start stays
-- aside, and what waits in its place in the queue is this short one of our own, which no peer's can be taken for. Nil when
-- it is none.
function battle:set_aside(body)
  if not self.open or #body > HEAD + Proto.START_MOST then return nil end
  local h = { body:unicode(1, HEAD + 10) }
  if h[1] ~= 0x89 or h[6] ~= Proto.CHANNEL or h[HEAD + 1] ~= 1 then return nil end
  local function u32(at) return h[at] + h[at + 1] * 0x100 + h[at + 2] * 0x10000 + h[at + 3] * 0x1000000 end
  local from = u32(2)
  if not self:lets_in(from, body) then return nil end
  self.asides = self.asides + 1
  self.aside[self.asides] = body
  return bytes.writer():u8(0x89):u32(from):u8(Proto.CHANNEL):u8(0):u64("0"):u64("0"):u32(14)
    :u8(1):u32(u32(HEAD + 2)):u32(u32(HEAD + 6)):u8(h[HEAD + 10]):u32(self.asides):str()
end

-- Somebody sends more than any game does. They are out of the battle for us; the host, who sees the same, takes their seats.
function battle:flooded(id)
  local m = self.room.members and self.room.members[id]
  if self.buckets[id] then self.buckets[id].over = true end
  self.log((m and m.name or id) .. " sends too much on the battle channel and is not heard there any more")
  for _, b in ipairs{ self.now or false, self.next or false } do if b then self:departed(b, id) end end
end

-- The battle a message is for.
function battle:of(id)
  if self.now and self.now.id == id then return self.now end
  if self.next and self.next.id == id then return self.next end
end

local hear = {}

-- A message of a member (our own too, when it was for everyone), in the room's order.
function battle:heard(member, payload)
  if not self.open then return end
  local m
  if #payload == 14 then
    local r = bytes.reader(payload)
    r:skip(1)
    m = { kind = "start", battle = r:u32(), label = r:u32() }
    r:skip(1)
    local n = r:u32()
    m.whole, self.aside[n] = self.aside[n], nil
    if not m.whole then return end
  else
    m = Proto.decode(payload)
    if not m then return end
  end
  if m.kind == "start" then return self:invited(member.id, m) end
  local b = self:of(m.battle)
  if not b then return self:afterwards(member.id, m) end
  self.alive[member.id] = self.ms
  if not b.seats or b.inbox[1] then return self:waits(b, member.id, m) end
  hear[m.kind](self, b, member.id, m)
end

-- What comes for a battle whose Start is not read yet waits for that, and then for what came before it.
function battle:waits(b, from, m)
  if #b.inbox >= MOST_IN then return self:quit(b, Proto.REFUSED, "too much came at once") end
  b.inbox[#b.inbox + 1] = { from, m }
end

-- A member is gone from the room.
function battle:gone(id)
  self.buckets[id] = nil
  for _, b in ipairs{ self.now or false, self.next or false } do
    if b and b.seats and not b.inbox[1] then self:departed(b, id)
    elseif b then self:waits(b, id, { kind = "dropped", reason = Proto.LEFT }) end
  end
end

-- Another host, or none (0): nobody else can take a battle over in this version, so it ends as a shared one.
function battle:host(id)
  for _, b in ipairs{ self.now or false, self.next or false } do
    if b and b.host ~= id then self:alone("the host is gone") break end
  end
  self.look_ms = 0
end

-- ---- a battle begins -------------------------------------------------------------------------------------------------

local function new_battle(self, id, host)
  return { id = id, host = host, turn = 0, since = self.ms, gone = {}, names = {}, given = {}, held = {}, inbox = {},
    ledger = Turns.ledger() }
end

-- The seats are known: who takes part, and the turn's limit.
local function seat(self, b, seats)
  b.seats = seats
  b.players = { [b.host] = true }
  for slot = 0, Seats.COUNT - 1 do if seats.owners[slot] ~= 0 then b.players[seats.owners[slot]] = true end end
  for id in pairs(b.players) do
    local m = self.room.members[id]
    b.names[id] = m and m.name or "Somebody"
  end
  local limit = self.room:settings().values.turn_timeout_s * 1000
  b.timer, b.limit = Turns.timer(limit), limit
  b.silent = limit > 0 and math.max(2 * limit, SILENT_LEAST_MS) or SILENT_MS
end

-- Who chooses for whom, for the game.
function battle:seat_game(b, up)
  b.up = up == true
  self.sync.set_seats(b.seats:here(self.room.me, b.up))
end

-- Our own game, the host's, has begun a battle and holds it: the others are told all they need to play the same one.
function battle:begins()
  local room, seats, body, id = self.room, nil, nil, nil
  local role, why = self:role()
  if role ~= "host" then why = why or "we are not the host" end
  local players = self:players()
  if not why then
    local owners, take_turns = nil, room:settings().values.take_turns
    owners, why = Seats.plan(players, room.me)
    if owners then
      self.counter = self.counter % 0xFFFF + 1
      id = room.me % 0x10000 * 0x10000 + self.counter
      local rules = Proto.PARITY1 + Proto.PARITY2 + (self:all_say("hash_no_cues") and Proto.HASH_NO_CUES or 0)
      seats = assert(Seats.new(owners, take_turns))
      local flags = take_turns and Proto.TAKE_TURNS or 0
      body, why = self.sync.start_message{ battle = id, seats = owners, flags = flags, rules = rules }
    end
  end
  if not body then
    self.sync.abort(why)
    return self.say("This battle is yours alone: " .. tostring(why))
  end
  local b = new_battle(self, id, room.me)
  seat(self, b, seats)
  local others = {}
  for _, p in ipairs(players) do if p ~= room.me then others[#others + 1] = p end end
  b.barrier, b.applied = Turns.barrier(others), true
  self.now = b
  self:seat_game(b)
  self:context(id)
  self:post(room:relay(Proto.CHANNEL, OTHERS, 0, body), #body)
  self.log(string.format("battle %08x: shared with %d", id, #others))
  self.changed()
end

-- Does every other game say it has a feature, and ours?
function battle:all_say(feature)
  if not self.can[feature] then return false end
  for id, m in pairs(self.room.members) do
    if id ~= self.room.me and not (m.ffxu and m.ffxu.features[feature]) then return false end
  end
  return true
end

-- The host's battle, for us to play too.
function battle:invited(from, m)
  if from ~= self.room.host or from == self.room.me then return end
  if self:of(m.battle) or self.last and self.last.id == m.battle then return end -- said twice
  self:look_around()
  if not self.open then return end
  if self.next then self:refuse(self.next, Proto.LATE) end -- the host is a battle further
  local b = new_battle(self, m.battle, from)
  if not self.now and self.armed ~= "guest" then return self:refuse(b, Proto.REFUSED) end
  b.body, b.whole = m.body, m.whole
  if self.now then self.next = b else self.now = b end
  self.changed()
end

-- Says that we do not play a battle that never began here. It is forgotten.
function battle:refuse(b, reason)
  self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = reason, detail = 0 })
  if self.next == b then self.next = nil elseif self.now == b then self.now = nil self:follow() end
end

-- Reads the Start that waits. Everything about it is a stranger's word: FFXU has checked its form, and here it is asked
-- whether this version can play it.
function battle:read_start(b)
  local body = b.body
  if b.whole then
    local r = bytes.reader(b.whole)
    r:skip(HEAD)
    body = r:bytes(r:left())
  end
  b.whole, b.body = nil, body
  local s, why = self.sync.read_start(body)
  local seats
  if s then
    local flags, rules = s.flags or 0, s.rules or 0
    if s.battle ~= b.id then why = "it is another battle's"
    elseif bit32.band(flags, bit32.bnot(Proto.FLAGS)) ~= 0 then why = "it has rules this version does not play"
    elseif bit32.band(rules, bit32.bnot(Proto.RULES)) ~= 0 then why = "it has rules this version does not play"
    elseif bit32.band(rules, Proto.PARITY1 + Proto.PARITY2) ~= Proto.PARITY1 + Proto.PARITY2 then
      why = "it lacks the rules that keep the games equal"
    else seats, why = Seats.new(s.seats, bit32.band(flags, Proto.TAKE_TURNS) ~= 0) end
  end
  if not seats then
    self.log(string.format("battle %08x is not played here: %s", b.id, tostring(why)))
    self:refuse(b, Proto.REFUSED)
    return self.say("No shared battle: " .. tostring(why) .. ".")
  end
  seat(self, b, seats)
  -- (a player who is not here, or not heard any more, went while the Start was on its way)
  for id in pairs(b.players) do
    if not self.room.members[id] or self.buckets[id] and self.buckets[id].over then self:departed(b, id) end
  end
end

-- The Start goes to the game: it takes it when it stands in the field with nothing open, so it is asked again for a while.
function battle:apply(b)
  b.again = self.ms + AGAIN_MS
  self:seat_game(b) -- the game asks for them first
  local ok, why = self.sync.apply_start(b.body)
  b.busy = not ok and tostring(why) or nil
  if not ok then return end
  b.applied, b.body, b.applied_ms = true, nil, self.ms
  if b.go then self.sync.go(b.id) end
  self.changed()
end

-- ---- turns -----------------------------------------------------------------------------------------------------------

local function key(turn, actor) return turn * 32 + actor end

-- Another player's command that may be played, for a turn that may still be ahead. The game takes them early and uses each
-- at its turn; but taking turns, whose turn it will be is known only there: so they are kept here, with the places in the
-- round their sender had when they came.
function battle:give(b, m, places)
  local wait = b.wait
  if places then
    if wait and wait.turn == m.turn and wait.actor == m.actor and places[b.seats:place()] then return self:play(b, m) end
    m.places = places
  elseif b.loaded and m.turn <= b.turn + NEAR then return self:play(b, m) end
  if #b.held >= MOST_HELD then return self:flooded(m.from) end
  b.held[#b.held + 1] = m
end

-- Gives the game a command: another player's, or with `own` the instinct for ours. True when it was taken.
function battle:play(b, m, own)
  local ok, why
  if own then ok, why = self.sync.plain(m.turn, m.actor)
  else
    -- (the game takes no other player's word for a character it knows as ours, and taking turns that may be all of them)
    if b.up then self:seat_game(b) end
    ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil)
  end
  if not ok then
    self.log("a command for turn " .. m.turn .. " was not taken: " .. tostring(why))
    return false
  end
  local wait = b.wait
  if wait and wait.turn == m.turn and wait.actor == m.actor then
    b.wait = nil
    b.timer:stop()
    self.changed()
  else
    local k = key(m.turn, m.actor)
    b.given[k] = (b.given[k] or 0) + 1
  end
  return true
end

-- Gives the game what was kept until its turn is near.
function battle:give_near(b)
  if b.seats.take_turns or not b.held[1] then return end
  local held = b.held
  b.held = {}
  for _, m in ipairs(held) do self:give(b, m) end
end

-- The first command kept for this menu point, taking turns.
local function kept(b, turn, actor)
  local place = b.seats:place()
  for i, m in ipairs(b.held) do
    if m.turn == turn and m.actor == actor and m.places[place] then return table.remove(b.held, i) end
  end
end

-- The menu point the battle stands at is `who`'s to answer.
function battle:turn_of(b, turn, actor, who)
  b.wait = { turn = turn, actor = actor, who = who, since = self.ms }
  if who == self.room.me then
    if b.seats.take_turns and not b.up then self:seat_game(b, true) end
    b.timer:open(turn, actor, self.ms)
  end
  self.changed()
end

-- ---- the game's events -----------------------------------------------------------------------------------------------

local RESULTS = { victory = Proto.VICTORY, escape = Proto.ESCAPE, defeat = Proto.DEFEAT, aborted = Proto.ABORTED }
local event = {}

function event.starting(self)
  if self.armed ~= "host" then return end
  if self.now then self:alone("another battle began") end
  self:begins()
end

function event.loaded(self, b)
  b.loaded, b.loaded_ms = true, self.ms
  if b.host ~= self.room.me then self:tell(OTHERS, { kind = "ready", battle = b.id }) end
  self:give_near(b)
  self.changed()
end

function event.menu(self, b, e)
  local who = b.seats:point(e.turn, e.actor)
  if who == 0 then return end
  b.turn = math.max(b.turn, e.turn)
  if b.seats.take_turns then
    local m = kept(b, e.turn, e.actor)
    if m and self:play(b, m) then return end
  else
    -- the game has a command for it already, from who had the seat before: it uses that one
    local k = key(e.turn, e.actor)
    if b.given[k] then
      b.given[k] = b.given[k] > 1 and b.given[k] - 1 or nil
      return
    end
  end
  self:turn_of(b, e.turn, e.actor, who)
end

-- Our player has chosen.
event["local"] = function(self, b, e)
  if b.seats:whose(e.actor) ~= self.room.me then
    return self:quit(b, Proto.LEFT, "a turn was played here that was not yours")
  end
  if b.forced == key(e.turn, e.actor) then
    -- the instinct we sent out when the time was up; or the player was quicker after all, and the others have the instinct
    b.forced = nil
    if e.block == Proto.instinct(e.actor) then return end
    return self:quit(b, Proto.LEFT, "you chose just as your time ran out")
  end
  b.timer:chosen(e.actor)
  b.wait, b.uncounted = nil, true
  self:tell(OTHERS, { kind = "command", battle = b.id, turn = e.turn, actor = e.actor, block = e.block, gil = e.gil or 0 })
  -- the next turn is another's: no menu may open here before that is known
  if b.seats.take_turns then self:seat_game(b) end
  self.changed()
end

function event.turn(self, b, e)
  b.turn, b.wait, b.uncounted, b.forced = e.turn, nil, false, nil
  b.timer:next(e.turn)
  if b.up then self:seat_game(b) end
  for k in pairs(b.given) do if k < e.turn * 32 then b.given[k] = nil end end
  for i = #b.held, 1, -1 do if b.held[i].turn < e.turn then table.remove(b.held, i) end end
  self:give_near(b)
  self:tell(OTHERS, { kind = "hash", battle = b.id, turn = e.turn, hash = e.hash })
  if b.ledger:mine(e.turn, e.hash) then self:split(b) end
  self.changed()
end

function event.ended(self, b, e)
  local result, hash = RESULTS[e.result] or e.result, e.hash or 0
  if type(result) ~= "number" or result < 1 or result > 4 then result = Proto.ABORTED end
  local l = b.ledger
  self.log(string.format("battle %08x: over (%d) after %d turns, %d hashes compared, %d equal", b.id, result, b.turn,
    l.compared, l.equal))
  if b.host == self.room.me then
    self:tell(OTHERS, { kind = "end", battle = b.id, result = result, hash = result == Proto.DEFEAT and 0 or hash })
    self:context(nil)
  elseif b.over and b.over_hash ~= 0 and hash ~= 0 and b.over_hash ~= hash then self:split(b, true) end
  self.last = { id = b.id, host = b.host, hash = hash, result = result }
  self.now = nil
  self:follow()
  self.changed()
end

-- A guest's own save is back, with what it won.
function event.restored(self, _, e)
  local gil = type(e.spoils) == "table" and tonumber(e.spoils.gil) or 0
  self.say(gil > 0 and "Your own save is back, with " .. gil .. " gil won." or "Your own save is back.")
end

function event.fault(self, b, e)
  if not b or not b.applied then return end
  self:quit(b, b.loaded and Proto.LEFT or Proto.NO_LOAD, tostring(e.why))
end

-- What a game event is called: the contract names them and leaves the field open.
local function event_kind(e) return e.kind or e.type or e[1] end

function battle:event(e)
  local kind = event_kind(e)
  local f, b = event[kind], self.now
  if not f then return end
  -- what is still told of a battle that is no more ours (a fault follows every abort)
  if b and b.applied and (e.battle or 0) ~= 0 and e.battle ~= b.id and kind ~= "restored" then return end
  if kind == "starting" or kind == "restored" or kind == "fault" or b and b.applied then f(self, b, e) end
end

-- ---- the others' messages --------------------------------------------------------------------------------------------

function hear.ready(self, b, from)
  if b.barrier then b.barrier:drop(from) end
  self.changed()
end

function hear.go(self, b, from)
  if from ~= b.host or b.go then return end
  b.go, b.go_ms = true, self.ms
  if b.applied then self.sync.go(b.id) end
  self.changed()
end

function hear.command(self, b, from, m)
  if from == self.room.me or m.turn < b.turn or m.turn > b.turn + Turns.AHEAD then return end
  if not b.seats:may(from, m.actor, b.host) then return end
  m.from = from
  self:give(b, m, b.seats.take_turns and b.seats:places(from) or nil)
end

function hear.hash(self, b, from, m)
  if from ~= self.room.me and b.players[from] and b.ledger:theirs(from, m.turn, m.hash) then self:split(b) end
end

hear["end"] = function(self, b, from, m)
  if from ~= b.host then return end
  if m.result == Proto.ABORTED then
    return self:alone(b.names[b.host] .. " ended the shared battle")
  end
  b.over, b.over_hash, b.over_ms = m.result, m.hash, self.ms
end

function hear.dropped(self, b, from, m)
  if m.reason == 8 then
    -- somebody's time to begin is over, unless the host's word came before this did
    if b.go then return end
    if from == self.room.me then return self:alone("too late: it " .. (Proto.WHY[m.detail] or "?")) end
  elseif from == self.room.me then return end
  self:departed(b, from, Proto.WHY[m.reason == 8 and m.detail or m.reason])
end

function hear.seat(self, b, from, m)
  if from ~= b.host or not b.players[m.to] then return end
  local me, wait = self.room.me, b.wait
  -- a command of ours that is under way: nobody can tell us whether the others heard it before this
  if m.from == me and m.to ~= me and b.seats:holds(me) and b.uncounted then
    return self:quit(b, Proto.LEFT, "the host took your characters over")
  end
  local n = b.seats:move(m.from, m.to)
  b.gone[m.from], b.rows = nil, nil
  if n == 0 then return end
  self.log(string.format("battle %08x: %s plays for %s", b.id, b.names[m.to], b.names[m.from] or m.from))
  if m.from == me then self.say("You were too late: the host plays for you, and you watch.") end
  if not b.applied then return end
  if wait then
    local who = b.seats:whose(wait.actor)
    if who ~= wait.who then
      if wait.who == me then b.timer:stop() end
      self:turn_of(b, wait.turn, wait.actor, who)
    end
  end
  self:seat_game(b, b.up and b.wait ~= nil and b.wait.who == me)
  self.changed()
end

-- What still comes for a battle that is over here: the host's last word on how it left the save.
function battle:afterwards(from, m)
  local last = self.last
  if not last or m.battle ~= last.id or from ~= last.host or m.kind ~= "end" then return end
  if m.hash ~= 0 and last.hash ~= 0 and m.hash ~= last.hash then self:split(last, true) end
  self.last = nil
end

-- ---- somebody is out -------------------------------------------------------------------------------------------------

-- A player is out of this battle: gone from the room, or dropped out. The host gives their seats away; without the host
-- there is no shared battle.
function battle:departed(b, id, why)
  if id == b.host and id ~= self.room.me then
    return self:alone("the host " .. (why or "left"))
  end
  if b.barrier then b.barrier:drop(id) end
  if b.gone[id] or not b.seats or not b.seats:holds(id) or id == self.room.me then return end
  b.gone[id] = self.ms
  self.say(b.names[id] .. " " .. (why or "left") .. ": the host plays for them.")
  self.changed()
end

-- The games are not the same any more. Nothing can mend that, so it is said, once, and played on.
function battle:split(b, after)
  if b.told then return end
  b.told = true
  local s = b.ledger and b.ledger.split
  local where = after and "in the save after it" or "at turn " .. s.turn .. " with " .. (b.names[s.id] or s.id)
  self.log(string.format("battle %08x: DESYNC %s", b.id, where))
  self.say(after and "The games ended this battle differently: the host's result counts."
    or "Out of step since turn " .. s.turn .. ": the games no longer show the same battle. The host's result counts.")
end

-- The shared battle is over for this game; FFXU plays it to its end with every seat ours, and a guest gets its save back.
-- (What the player has to know comes first: a toast shows some forty letters.)
function battle:alone(why)
  local b = self.now
  if b and b.host == self.room.me then self:context(nil) end
  if self.next and self.room:joined() then self:refuse(self.next, Proto.LATE) end
  self.now, self.next = nil, nil
  if b and b.applied then self.sync.abort(why) end
  self.say((b and b.applied and "You play on alone: " or "No shared battle: ") .. why .. ".")
  self.changed()
end

-- We leave it, and say so. The host leaves for all.
function battle:quit(b, reason, why)
  if self.room:joined() then
    if b.host == self.room.me then self:tell(OTHERS, { kind = "end", battle = b.id, result = Proto.ABORTED, hash = 0 })
    else self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = reason, detail = 0 }) end
  end
  if self.next == b then self.next = nil else self:alone(why) end
end

-- The window's button.
function battle:leave()
  local b = self.now
  if not b then return end
  self:quit(b, Proto.LEFT, b.host == self.room.me and "you ended the shared battle" or "you left the shared battle")
end

-- The battle that waited behind the last one.
function battle:follow() self.now, self.next = self.next, nil end

-- ---- what the window shows (lib/battle_hud.lua) ----------------------------------------------------------------------

-- Is there a shared battle, or one on its way?
function battle:shows() return self.now ~= nil end

-- The whole seconds left to whoever's turn it is, or nil when there is no limit or nobody is waited for.
function battle:seconds()
  local b = self.now
  local wait = b and b.wait
  if not wait or b.limit == 0 then return nil end
  local left
  if wait.who == self.room.me then left = b.timer:left(self.ms) else left = b.limit - (self.ms - wait.since) end
  return left and math.max(0, math.ceil(left / 1000))
end

-- Who takes part, and whom they play: made once, and again when a seat has moved.
local function rows(self, b)
  local plays, out = {}, {}
  if b.seats.take_turns then
    for i, id in ipairs(b.seats.rotation) do plays[id] = plays[id] and plays[id] .. ", " .. i or "turn " .. i end
  else
    for slot = 0, 6 do
      local id = b.seats.owners[slot]
      plays[id] = plays[id] and plays[id] .. ", " .. NAMES[slot] or NAMES[slot]
    end
  end
  for _, id in ipairs(self.room.order) do
    if b.players[id] then
      out[#out + 1] = { id = id, name = b.names[id], color = self.room.members[id].color, plays = plays[id] or "watching" }
    end
  end
  return out
end

-- { text, mine: it is our own turn, seconds, players = { { name, color, plays, up: their turn } }, step, split, host: we are }
function battle:view()
  local b, me = self.now, self.room.me
  if not b then return nil end
  local v = { host = b.host == me, mine = false, seconds = self:seconds(), players = {}, step = "turn " .. b.turn }
  if b.seats then
    b.rows = b.rows or rows(self, b)
    v.players = b.rows
  end
  local wait, split = b.wait, b.ledger.split
  if not b.applied then v.text = "Joining the battle..."
  elseif not b.loaded then v.text = "Loading the battle..."
  elseif not b.go then
    local first = b.barrier and b.barrier.missing[1]
    v.text = "Waiting for " .. (first and b.names[first] or "the others") .. "..."
  elseif wait then
    v.mine = wait.who == me
    v.text = (v.mine and "Your turn: " or b.names[wait.who] .. "'s turn: ") .. NAMES[wait.actor]
  else v.text = "The battle goes on" end
  for _, p in ipairs(v.players) do p.up = wait ~= nil and wait.who == p.id end
  if split then v.step, v.split = "out of step since turn " .. split.turn, true
  elseif b.ledger.compared > 0 then v.step = "in step, " .. v.step end
  return v
end

-- ---- deadlines -------------------------------------------------------------------------------------------------------

local function seats_to_us(self, b, id)
  b.moving = b.moving or {}
  if b.moving[id] then return end
  b.moving[id] = true
  self:tell(EVERYONE, { kind = "seat", battle = b.id, from = id, to = self.room.me })
end

-- How long the player whose turn it is keeps the others waiting.
function battle:waited(b)
  local wait = b.wait
  return self.ms - (b.limit > 0 and wait.since or math.max(wait.since, self.alive[wait.who] or 0))
end

-- The host's: who is gone, who is late, who is silent. Only while the room's host is settled.
function battle:host_deadlines(b)
  for id in pairs(b.gone) do seats_to_us(self, b, id) end
  if not b.go_sent then
    if not b.loaded then return end
    local missing = b.barrier.missing
    if #missing > 0 and self.ms - b.loaded_ms < BARRIER_MS then return end
    for _, id in ipairs(missing) do if b.seats:holds(id) then seats_to_us(self, b, id) end end
    b.go_sent = true
    return self:tell(EVERYONE, { kind = "go", battle = b.id })
  end
  local wait = b.wait
  if wait and wait.who ~= self.room.me and self:waited(b) > b.silent then
    if not (b.moving and b.moving[wait.who]) then self.say(b.names[wait.who] .. " does not answer: the host plays for them.") end
    seats_to_us(self, b, wait.who)
  end
end

-- Before the host's word we ask to be let go of, and are when that comes back; after it we just say so.
local function too_late(self, b, reason)
  if b.go then return self:quit(b, reason, "too late: it " .. Proto.WHY[reason]) end
  if b.proposed then return end
  b.proposed = true
  self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = 8, detail = reason })
end

function battle:guest_deadlines(b)
  local ms = self.ms
  if not b.applied then
    if ms - (b.go_ms or b.since) > APPLY_MS then too_late(self, b, Proto.LATE) end
  elseif not b.loaded then
    if ms - b.applied_ms > LOAD_MS then too_late(self, b, Proto.NO_LOAD) end
  elseif not b.go then
    if ms - b.loaded_ms > GO_MS then too_late(self, b, Proto.NO_GO) end
  else
    local wait, seat = b.wait, self.room.handover and SEAT_HANDOVER_MS or SEAT_MS
    local stuck = wait and wait.who ~= self.room.me
      and (self:waited(b) > b.silent + seat or b.over and ms - math.max(wait.since, b.over_ms) > OVER_MS)
    for _, since in pairs(b.gone) do stuck = stuck or ms - since > seat end
    if stuck then self:quit(b, Proto.NO_SEAT, "nobody plays the turn that is due") end
  end
end

-- ---- a frame ---------------------------------------------------------------------------------------------------------

-- What a frame has to leave for tick().
function battle:needs(now)
  if not self.open then return 0 end
  local b, first = self.now, self.out[1]
  local n = IDLE
  if now >= self.look_ms then n = n + LOOKING + LOOKING_EACH * self.room:count() end
  if b then
    n = n + PLAYING
    if not b.seats or not b.applied and self.ms >= (b.again or 0) then n = n + #(b.whole or b.body) * READING_BYTE end
  end
  if first then n = n + first.cost end
  return math.min(n, MOST)
end

-- Once a frame, after its messages were read: `work` is what the frame has done, `most` what it may; answers the work then.
function battle:tick(now, work, most)
  if not self.open then return work end
  local room = self.room
  work = work + IDLE
  self.ms = self.clock:tick(now, room.pending ~= nil or not self.up(), self.late)
  if now >= self.look_ms and work + LOOKING + LOOKING_EACH * room:count() <= most then
    self.look_ms = now + LOOK_MS
    work = work + LOOKING + LOOKING_EACH * room:count()
    self:look_around()
    if not self.open then return work end
  end
  if self.choked then
    self.choked, self.out = false, {}
    if self.now or self.next then self:alone("nothing reaches the others any more") end
  end
  local b = self.now
  if b and not b.seats then
    local cost = #(b.whole or b.body) * READING_BYTE
    if work + cost > most then return work end -- (needs() has the next frame leave the room for it)
    work = work + cost
    self:read_start(b)
    b = self.now
  elseif b and b.inbox[1] then
    while b.inbox[1] and self.now == b and work + WAITED <= most do
      local waiting = table.remove(b.inbox, 1)
      work = work + WAITED
      hear[waiting[2].kind](self, b, waiting[1], waiting[2])
    end
  elseif b and not b.applied and self.ms >= (b.again or 0) and work + #b.body * READING_BYTE <= most then
    work = work + #b.body * READING_BYTE
    self:apply(b)
  end
  if self.held then
    local each = EVENT + (self.now and #self.now.held or 0) * HELD_EACH
    local n = math.floor((most - work) / each)
    if n > 0 then
      local events = self.sync.poll(math.min(n, 8))
      if not events then -- the player's switch, say: FFXU has let go of the battle already
        self.held, self.armed = false, nil
        if self.now then self:quit(self.now, Proto.LEFT, "FFXU shares no battles any more") end
      end
      for _, e in ipairs(events or {}) do
        work = work + each
        self:event(e)
      end
    end
  end
  b = self.now
  if b and b.seats and not b.inbox[1] then
    local turn, actor = b.timer:due(self.ms)
    if turn and self:play(b, { turn = turn, actor = actor }, true) then
      b.uncounted, b.forced = true, key(turn, actor)
      self.say("Your time is up: your character acts on instinct.")
      self:tell(OTHERS, { kind = "command", battle = b.id, turn = turn, actor = actor, plain = true })
      if b.seats.take_turns then self:seat_game(b) end
    end
    if not room.pending and self.up() then
      if b.host == room.me then self:host_deadlines(b) else self:guest_deadlines(b) end
    end
  end
  local out = self.out
  while out[1] and work + out[1].cost <= most do
    work = work + out[1].cost
    if not self.send(out[1].message) then break end
    table.remove(out, 1)
  end
  return work
end

return battle
