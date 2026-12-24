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
local Fiends = require("lib.fiend_master")
local bytes = ffxu.bytes
local battle = {}
battle.__index = battle

battle.COOP, battle.FIENDS = 1, 2 -- the room modes
local OTHERS, EVERYONE = 0, 0xFFFFFFFF
-- How long, in the battle's own time (lib/turns.lua): the host waits for the others to load; a guest tries to begin (FFXU
-- gives up by itself after that time and says why: it has FFXU_MS more for it), loads, and waits for the host's word;
-- anybody waits for the host to give a gone player's seats to somebody (in a room whose relay settles who hosts next that
-- takes longer).
local BARRIER_MS, APPLY_MS, LOAD_MS, GO_MS, SEAT_MS, SEAT_HANDOVER_MS = 12000, 12000, 30000, 30000, 10000, 30000
local FFXU_MS = 3000
-- When our player's time is over the others hear of the instinct this much later, in real time: the player may have chosen
-- in the same moment, and what the game went by is known only when it has told.
local HEAR_MS = 100
-- A player whose turn does not come for twice its limit, but this at least, has their seats taken by the host. Without a
-- limit they may think as long as they like: only a game that says nothing at all for this long (not even where its player
-- is) has stopped. After the host's own battle is over nobody has long to wait.
local SILENT_LEAST_MS, SILENT_MS, OVER_MS = 20000, 90000, 10000
-- How often the room is looked at (who may share battles, whose link is late), and a start tried again.
local LOOK_MS, AGAIN_MS = 250, 250
-- How long our game may refuse the instinct for a fiend of ours, which it is asked to take every AGAIN_MS.
local ACT_MS = 5000
-- What one member may send on the battle channel: a player's game says two or three things a turn. BURST at once (what
-- piled up while this game stood still), PER_S a second after that, and a Start counts for START of them. Who sends more is
-- not heard any more in this room.
local BURST, PER_S, START = 128, 4, 32
-- A message over the room's usual size costs by its length only to see whose it is. So many are looked at at once, and one
-- more every BIG_MS, whoever sends them: no host starts battles faster.
local BIG, BIG_MS = 4, 2000
-- A message whole, as the relay hands it on: 27 bytes, then the payload; and the least a Start has.
local HEAD, SMALLEST_START = 27, 300
-- At most this many messages wait to go out, or to be judged; and commands for their turn.
local MOST_OUT, MOST_IN, MOST_HELD = 128, 512, 48
-- A command goes to the game when its turn is this near; one further ahead waits here.
local NEAR = 2
-- What a frame takes here, measured as main.lua's costs are: in a room of battles, a look at it (and for each member), the
-- question what the game has done, a message that goes out, the deadlines, and what a Start costs for each of its bytes.
local IDLE, LOOKING, LOOKING_EACH, POLLING, SENDING, DEADLINES = 200, 900, 140, 120, 550, 600
local READING_BYTE, SENDING_BYTE = 0.2, 0.2
-- To judge a message, by its kind, and to take in an event of the game's: any other, and those that take more (a battle of
-- ours that begins, with eight players in a full room).
local JUDGING, JUDGE = 500, { seat = 3500, start = 2600, left = 1100, host = 1100, dropped = 1100, ["end"] = 1100, command = 700 }
local TAKING, TAKE = 1900, { starting = 10200 }
-- To hand the game a command whose turn is near; to ask it what a fiend of ours can do; and besides the deadlines, to give one
-- player's seats away (the host's, one a frame), and to have a fiend of ours act on instinct.
local PLAYING, ASKING, GIVING, ACTING = 700, 1100, 1500, 800
-- Either may look through the commands that wait for their turn, each.
local HELD_EACH = 24
-- To read a Start, or to hand it to the game, besides its bytes.
local APPLYING, READING = 1500, 4600
-- With a command for a character the game knows as ours: it takes no other player's word for one.
local OWN = { own = true }
-- Who sits in the party's slots, as the window names them.
local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour", "Valefor", "Ifrit", "Ixion",
  "Shiva", "Bahamut", "Anima", "Yojimbo", "Cindy", "Sandy", "Mindy" }
-- Why no battle is shared is said aloud once it has been so for this long: who has just come has not introduced themselves.
local TELL_MS = 5000
-- The most that is ever set aside for a frame's part here.
local MOST = 12000

-- o.room: a lib/room.lua room. o.sync: ffxu.battle_sync, or nil. o.send(message): true when the link took it. o.clock():
-- milliseconds that only go up. o.up(): is the relay heard, now? o.say(text, told): tells the player; `told`: FFXU has done
-- it already, over the game. o.log(text). o.renew(): what this game can share is another now, and the room is to hear it.
-- o.pulse(id): any value that is another whenever something new came of a member. o.changed(room): something the battle's
-- window shows is another now; `room`: whether the room shares battles at all. o.names(): who is in the battle, as
-- { [actor slot] = name }.
function battle.new(o)
  local self = setmetatable({ room = o.room, sync = o.sync, send = o.send, now_ms = o.clock, up = o.up, say = o.say, log = o.log,
    pulse = o.pulse or function() end, changed = o.changed or function() end, renew = o.renew or function() end,
    names = o.names or function() return {} end, counter = 0 }, battle)
  self.opened = function() end -- opened(open): the room shares battles from now on, or no more
  self.look = function(id, body) return self:lets_in(id, body) end
  self:reset()
  return self
end

function battle:reset()
  self.open, self.now, self.next, self.armed, self.rules, self.why = false, nil, nil, nil, 0, nil
  self.out, self.buckets, self.aside, self.asides, self.late, self.choked = {}, {}, {}, 0, {}, false
  self.inbox, self.events, self.event_at, self.big, self.big_ms = {}, {}, 1, BIG, 0
  self.deaf = {} -- the members who are not heard any more, by id
  self.why_ms = nil
  self.alive, self.pulses, self.last = {}, {}, nil -- when somebody was last heard of, and by what
  self.clock, self.ms, self.look_ms = Turns.clock(), 0, 0
end

-- Can this game share battles, and tell the others so? Asked anew before each connection, since it hangs on the player's
-- own switches. Answers why not, or nil.
function battle:check(announce)
  self.announce, self.can, self.cannot = announce, Proto.able(self.sync)
  Proto.advertise(announce, self.can)
  return self.cannot
end

-- ---- in and out of a room --------------------------------------------------------------------------------------------

-- Does the room's mode share battles, as far as this game can play them?
function battle:shares()
  local mode, can = self.room.mode, self.can
  return can ~= nil and (mode == battle.COOP or mode == battle.FIENDS and can.fiend_seats == true)
end

-- We are in a room, or its mode is another now.
function battle:enter()
  local open = self:shares()
  if open == self.open then return end
  if open then
    self:reset()
    self.open = true
    self.opened(true)
    self.room:listen(Proto.CHANNEL, { look = self.look, deaf = self.deaf, long = HEAD + SMALLEST_START,
      sizes = { [HEAD + 13] = true, [HEAD + Proto.MOST] = true } })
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
  self.opened(false)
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
  if not self:shares() then return nil end
  if room.replaying then return nil end
  if room.pending then return nil, "The host is changing." end
  if room.host == 0 then return nil, "The room has no host: battles are not shared." end
  local cues = self.can.hash_no_cues
  for _, id in ipairs(room.order) do
    if id ~= room.me then
      local m = room.members[id]
      local bar = Proto.bars(self.can, m, room.mode == battle.FIENDS)
      if bar then return nil, "Battles are not shared: " .. bar .. ".", true end
      cues = cues and m.ffxu.features.hash_no_cues
    end
  end
  self.no_cues = cues == true -- every game here can leave the cues out of its hash
  local mine = room.members[room.me]
  if not mine or mine.spectator then return nil end
  if #self:players() < 2 then return nil, "Battles are shared once somebody else is here." end
  return room.host == room.me and "host" or "guest"
end

-- FFXU ends the sharing by itself when what it hangs on is gone: the player's switch, the link, the game. An event tells of
-- it only while a battle is shared and we still hold it.
function battle:still_armed()
  if not self.armed or self.events[self.event_at] then return end
  local status = self.sync.status()
  if status.role == self.armed then return end
  self.armed, self.held = nil, status.owner == ffxu.id
  if self.now then self:quit(self.now, Proto.LEFT, "FFXU shares no battles any more") end
end

-- Looks at the room: may battles be shared, and are we ready for them? What runs is never touched by it.
function battle:look_around()
  self:still_armed()
  self.late = {}
  for id, m in pairs(self.room.members) do
    if id ~= self.room.me and not m.spectator then
      if m.link == 1 or m.link == 2 then self.late[#self.late + 1] = id end
      local pulse = self.pulse(id)
      if pulse ~= self.pulses[id] then self.pulses[id], self.alive[id] = pulse, self.ms end
    end
  end
  if self.now or self.next or self.events[self.event_at] then return end
  if self.can and not self.can.data_hash then -- (connected at the title, say: the game had not read its data)
    local can = Proto.able(self.sync)
    if can and can.data_hash then
      self:check(self.announce)
      return self.renew()
    end
  end
  if not self:shares() then -- (what is still to go out goes first)
    if not self.out[1] then self:close() end
    return
  end
  local role, why, barred = self:role()
  local rules = role == "host" and Proto.PARITY1 + Proto.PARITY2 + (self.no_cues and Proto.HASH_NO_CUES or 0) or 0
  if role ~= self.armed or rules ~= self.rules then
    local ok, no = true, nil
    if role and not self.held then
      ok, no = self.sync.acquire()
      self.held = ok == true
    end
    if ok and self.held then ok, no = self.sync.arm(role, rules) end
    if ok then
      if role ~= self.armed then self.changed(true) end
      self.armed, self.rules = role, rules
    else
      why, barred = "Battles are not shared: " .. tostring(no) .. ".", true
      if self.held then self.sync.release() end
      self.held, self.armed, self.rules = false, nil, 0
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

-- Looks at a message of the battle channel as it comes (lib/room.lua's listen(), which has looked at its length and at who
-- is heard at all): true when it may wait to be read.
function battle:lets_in(id, body)
  local price = #body >= HEAD + SMALLEST_START and START or 1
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
-- it is none; then also whether its length was paid for.
function battle:set_aside(body)
  if #body > HEAD + Proto.START_MOST then return nil end
  local now = self.now_ms()
  local more = math.floor((now - self.big_ms) / BIG_MS)
  if more > 0 then self.big, self.big_ms = math.min(BIG, self.big + more), now end
  if self.big < 1 then return nil end
  self.big = self.big - 1
  local h = { body:unicode(1, HEAD + 10) }
  if h[1] ~= 0x89 or h[6] ~= Proto.CHANNEL or h[HEAD + 1] ~= 1 then return nil, true end
  local function u32(at) return h[at] + h[at + 1] * 0x100 + h[at + 2] * 0x10000 + h[at + 3] * 0x1000000 end
  local from = u32(2)
  if self.deaf[from] or not self:lets_in(from, body) then return nil, true end
  self.asides = self.asides + 1
  self.aside[self.asides] = body
  return bytes.writer():u8(0x89):u32(from):u8(Proto.CHANNEL):u8(0):u64("0"):u64("0"):u32(14)
    :u8(1):u32(u32(HEAD + 2)):u32(u32(HEAD + 6)):u8(h[HEAD + 10]):u32(self.asides):str(), true
end

-- Somebody sends more than any game does. They are out of the battle for us, after what they said before; the host, who sees
-- the same, takes their seats.
function battle:flooded(id)
  if self.deaf[id] then return end
  self.deaf[id] = true
  self:put(id, { kind = "left", flood = true })
end

-- The battle a message is for.
function battle:of(id)
  if self.now and self.now.id == id then return self.now end
  if self.next and self.next.id == id then return self.next end
end

local hear = {}

-- All that the room brings for a battle stands in one row, and tick() judges it in that order.
function battle:put(from, m)
  if #self.inbox >= MOST_IN then self.choked = true return end
  self.inbox[#self.inbox + 1] = { from, m }
end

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
  self.alive[member.id] = self.ms
  self:put(member.id, m)
end

-- A member is gone from the room.
function battle:gone(id)
  self.buckets[id] = nil
  if self.open then self:put(id, { kind = "left" }) end
end

-- Another host, or none (0): nobody else can take a battle over in this version, so it ends as a shared one.
function battle:host(id)
  self.look_ms = 0
  if self.open then self:put(id, { kind = "host" }) end
end

-- The first of the row.
function battle:judge(from, m)
  if m.kind == "start" then return self:invited(from, m) end
  local now, next = self.now, self.next
  if m.kind == "host" then
    if now and now.host ~= from or next and next.host ~= from then self:alone("the host is gone") end
  elseif m.kind == "left" then
    if m.flood then
      local who = self.room.members[from]
      self.log((who and who.name or from) .. " sends too much on the battle channel and is not heard there any more")
    end
    if next then next.row[#next.row + 1] = { from, m } end
    if now then self:departed(now, from) end
  else
    local b = self:of(m.battle)
    if not b then self:afterwards(from, m)
    elseif not b.seats then b.row[#b.row + 1] = { from, m } -- (only the next battle's: tick() reads a Start before it goes on)
    else hear[m.kind](self, b, from, m) end
  end
end

-- What to judge a message or to take an event in will cost.
function battle:price(costs, other, kind)
  return (costs[kind] or other) + (self.now and #self.now.held or 0) * HELD_EACH
end

-- ---- a battle begins -------------------------------------------------------------------------------------------------

local function new_battle(self, id, host)
  return { id = id, host = host, mode = self.room.mode, turn = 0, since = self.ms, gone = {}, names = {}, given = {}, held = {},
    near = {}, row = {}, watching = {}, moving = {}, ledger = Turns.ledger() }
end

-- The seats are known: who takes part, and the turn's limit.
local function seat(self, b, seats)
  b.seats = seats
  b.players = { [b.host] = true }
  for slot = 0, Seats.COUNT - 1 do
    local id = seats.owners[slot]
    if id ~= 0 then b.players[id], b.fiends = true, slot > Proto.PARTY_LAST end -- (the monsters come last)
  end
  for id in pairs(b.players) do
    local m = self.room.members[id]
    b.names[id] = m and m.name or "Somebody"
  end
  local limit = self.room:settings().values.turn_timeout_s * 1000
  b.timer, b.limit = Turns.timer(limit), limit
  b.silent = limit > 0 and math.max(2 * limit, SILENT_LEAST_MS) or SILENT_MS
end

-- The actors somebody has chosen for already, { [slot] = the last turn of it }, or nil. When a monster becomes nobody's its
-- last player's choices stand: a game that is ahead has played them already.
local function chosen(b)
  local out = {}
  local function add(actor, turn) out[actor] = math.max(out[actor] or 0, turn) end
  for k in pairs(b.given) do add(k % 32, math.floor(k / 32)) end
  for _, m in ipairs(b.near) do add(m.actor, m.turn) end
  for _, m in ipairs(b.held) do add(m.actor, m.turn) end
  return next(out) and out or nil
end

-- Lets go of those whose last choice is over. True when there were any: they are the game's own now.
local function outlived(b)
  local any = false
  for slot, last in pairs(b.chosen or {}) do
    if last < b.turn then b.chosen[slot], any = nil, true end
  end
  if any and not next(b.chosen) then b.chosen = nil end
  return any
end

-- Who chooses for whom, for the game.
function battle:seat_game(b, up)
  b.up = up == true
  b.here = b.seats:here(self.room.me, b.up, b.chosen)
  self.sync.set_seats(b.here)
end

-- Our own game, the host's, has begun a battle and holds it: the others are told all they need to play the same one.
function battle:begins()
  local room, seats, body, id = self.room, nil, nil, nil
  local role, why = self:role()
  if role ~= "host" then why = why or "we are not the host" end
  local players = self:players()
  if not why then
    local owners, take_turns = nil, room:settings().values.take_turns
    owners, why = Seats.plan(players, room.me, room.mode == battle.FIENDS and Fiends.masters(room, players) or nil)
    if owners then
      self.counter = self.counter % 0xFFFF + 1
      id = room.me % 0x10000 * 0x10000 + self.counter
      seats = assert(Seats.new(owners, take_turns, true))
      body, why = self.sync.start_message{ battle = id, seats = owners, flags = take_turns and Proto.TAKE_TURNS or 0 }
    end
  end
  if not body then
    self.sync.abort(why)
    return self.say("This battle is yours alone: " .. tostring(why) .. ".", true)
  end
  local b = new_battle(self, id, room.me)
  seat(self, b, seats)
  local others = {}
  for _, p in ipairs(players) do if p ~= room.me then others[#others + 1] = p end end
  b.barrier, b.applied, b.taken = Turns.barrier(others), true, true
  self.now = b
  self:seat_game(b)
  self:context(id)
  self:post(room:relay(Proto.CHANNEL, OTHERS, 0, body), #body)
  self.log(string.format("battle %08x: shared with %d", id, #others))
  self.changed()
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
    elseif s.playable == false then why = s.why or "this game does not play by its rules"
    elseif bit32.band(flags, bit32.bnot(Proto.FLAGS)) ~= 0 then why = "it has rules this version does not play"
    elseif bit32.band(rules, bit32.bnot(Proto.RULES)) ~= 0 then why = "it has rules this version does not play"
    elseif bit32.band(rules, Proto.PARITY1 + Proto.PARITY2) ~= Proto.PARITY1 + Proto.PARITY2 then
      why = "it lacks the rules that keep the games equal"
    else seats, why = Seats.new(s.seats, bit32.band(flags, Proto.TAKE_TURNS) ~= 0, self.can.fiend_seats == true) end
  end
  if not seats then
    self.log(string.format("battle %08x is not played here: %s", b.id, tostring(why)))
    self:refuse(b, Proto.REFUSED)
    return self.say("No shared battle: " .. tostring(why) .. ".")
  end
  seat(self, b, seats)
  -- what came for it while the last battle still ran
  for i, waiting in ipairs(b.row) do table.insert(self.inbox, i, waiting) end
  b.row = nil
  -- (a player who is not here, or not heard any more, went while the Start was on its way)
  for id in pairs(b.players) do
    if not self.room.members[id] or self.deaf[id] then self:departed(b, id) end
  end
end

-- The Start goes to the game, which begins it when it stands in the field with nothing open: then a `starting` tells, or a
-- `fault` why not. What it refuses at once is asked again for a while: the last battle may not be over there.
function battle:apply(b)
  b.again = self.ms + AGAIN_MS
  self:seat_game(b) -- the game asks for them first
  local ok, why = self.sync.apply_start(b.body)
  b.busy = not ok and tostring(why) or nil
  if not ok then return end
  b.applied, b.body = true, nil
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
  elseif b.loaded and m.turn <= b.turn + NEAR then
    b.near[#b.near + 1] = m -- (in their order: two for one turn are used in it)
    return
  end
  if #b.held >= MOST_HELD then return self:flooded(m.from) end
  b.held[#b.held + 1] = m
end

-- Is a command for the menu point the battle stands at (`b.wait`, or nobody's `b.free`)?
local function stands_at(point, m) return point and point.turn == m.turn and point.actor == m.actor end

-- Gives the game a command: another player's, or with `own` the instinct for ours. True when it was taken.
function battle:play(b, m, own)
  local ok, why
  if own then
    -- (for the menu that is open now: when our player chose in this very moment it has its command, and theirs counts)
    local options = { own = true, point = b.wait and b.wait.point }
    if m.block then ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil, options)
    else ok, why = self.sync.plain(m.turn, m.actor, options) end
  else
    if b.up and b.seats:round(m.actor) then self:seat_game(b) end
    -- (a character is ours whose last player chose before the seat came to us)
    ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil, b.here[m.actor] == "local" and OWN or nil)
  end
  if not ok then
    self.log("a command for turn " .. m.turn .. " was not taken: " .. tostring(why))
    return false
  end
  if stands_at(b.wait, m) then
    b.wait = nil
    b.timer:stop()
    self.changed()
  elseif stands_at(b.free, m) then b.free = nil
  else
    local k = key(m.turn, m.actor)
    b.given[k] = (b.given[k] or 0) + 1
  end
  return true
end

-- Goes through what was kept: a turn that is over needs no command any more, and one that is near has its own given to the
-- game, from tick() and one by one.
function battle:sift(b)
  if not b.held[1] then return end
  local held, turn, near = {}, b.turn, b.loaded and b.turn + NEAR or -1
  for _, m in ipairs(b.held) do
    if not m.places and m.turn <= near and m.turn >= turn then b.near[#b.near + 1] = m
    elseif m.turn >= turn then held[#held + 1] = m end
  end
  b.held = held
end

-- The first command kept for this menu point, taking turns.
local function kept(b, turn, actor)
  local place = b.seats:place()
  for i, m in ipairs(b.held) do
    if m.turn == turn and m.actor == actor and m.places and m.places[place] then return table.remove(b.held, i) end
  end
end

-- The menu point the battle stands at is `who`'s to answer. point: which of the actor's in this turn.
function battle:turn_of(b, turn, actor, who, point)
  b.wait = { turn = turn, actor = actor, who = who, point = point, since = self.ms }
  if who == self.room.me then
    if b.seats:round(actor) and not b.up then self:seat_game(b, true) end
    b.timer:open(turn, actor, self.ms, point)
    b.wait.asks = actor > Proto.PARTY_LAST -- (from tick(): what was said for it before it was ours comes first)
  end
  self.changed()
end

-- A fiend of ours is at its menu point: what it can do now is for our player to choose from (lib/fiend_ui.lua), and with
-- nothing to choose it acts at once.
function battle:offer(b)
  local wait = b.wait
  local fiend = self.sync.fiend(wait.actor)
  for _, move in ipairs(fiend and fiend.moves or {}) do
    if move.usable and move.targets[1] then wait.fiend = fiend return end
  end
  self:act(b)
end

-- The menu point our player chooses for in our own window now, or nil: { turn, actor, fiend: what ffxu.battle_sync said }.
function battle:picks()
  local wait = self.now and self.now.wait
  return wait and wait.fiend and wait or nil
end

-- Our player's choice for the menu point that picks() gave: a move and one of its choices of targets, or no move for the
-- instinct. A click that comes when it is over does nothing. All games play the same bytes: ours takes them first, and only
-- what it took is told.
function battle:choose(wait, id, targets)
  local b = self.now
  if self:picks() ~= wait then return end
  if id then
    local turn, actor = wait.turn, wait.actor
    local block, why = self.sync.fiend_command(actor, id, targets)
    if block and self:play(b, { turn = turn, actor = actor, block = block, gil = 0 }, true) then
      self:tell_instinct(b) -- (the one of the menu point before this)
      b.unsure = turn
      return self:tell(OTHERS, { kind = "command", battle = b.id, turn = turn, actor = actor, block = block, gil = 0 })
    end
    if not block then self.log("the fiend cannot do that: " .. tostring(why)) end
  end
  self:act(b)
end

-- Our fiend acts on instinct at the menu point the battle stands at. The choice is made in our own window, so nothing can
-- have been chosen in the same moment, and the others hear of it at once. A game that does not take it is asked again, and
-- one that never does is out of the battle: the others cannot wait for it.
function battle:act(b)
  local wait = b.wait
  local turn, actor = wait.turn, wait.actor
  wait.fiend, wait.acts = nil, wait.acts or self.ms
  if self:play(b, { turn = turn, actor = actor }, true) then
    self:tell_instinct(b)
    b.unsure = turn
    return self:tell(OTHERS, { kind = "command", battle = b.id, turn = turn, actor = actor, plain = true })
  end
  if self.ms - wait.acts >= ACT_MS then return self:quit(b, Proto.LEFT, "your game does not take the fiend's turn") end
  wait.again = self.ms + AGAIN_MS
end

-- A menu point that is nobody's: with the seat "host" the game waits there for a word, which each game gives itself, all the
-- same one. (With "ai" it has gone on by itself, and does so after all when it does not take that word.)
function battle:let_be(b)
  local free = b.free
  b.free = nil
  if b.here[free.actor] == "host" and not self.sync.plain(free.turn, free.actor, { point = free.point }) then
    b.here[free.actor] = "ai"
    self.sync.set_seats(b.here)
  end
end

-- ---- the game's events -----------------------------------------------------------------------------------------------

local RESULTS = { victory = Proto.VICTORY, escape = Proto.ESCAPE, defeat = Proto.DEFEAT, aborted = Proto.ABORTED }
local event = {}

function event.starting(self, b, e)
  if self.armed ~= "host" then
    if b and b.applied and e.battle == b.id then
      b.taken, b.taken_ms = true, self.ms
      self.changed()
    end
    return
  end
  if self.now then self:alone("another battle began") end
  self:begins()
end

function event.loaded(self, b)
  b.loaded, b.loaded_ms, b.rows = true, self.ms, nil -- (who fights is known now)
  if b.host ~= self.room.me then self:tell(OTHERS, { kind = "ready", battle = b.id }) end
  self:sift(b)
  self.changed()
end

function event.menu(self, b, e)
  local who = b.seats:point(e.turn, e.actor)
  b.turn = math.max(b.turn, e.turn)
  if b.seats:round(e.actor) then
    local m = kept(b, e.turn, e.actor)
    if m and self:play(b, m) then return end
  else
    -- the game has a command for it already, from who had the seat before: it uses that one
    local k = key(e.turn, e.actor)
    if b.given[k] then
      b.given[k] = b.given[k] > 1 and b.given[k] - 1 or nil
      return
    end
    if who == 0 then
      b.free = { turn = e.turn, actor = e.actor, point = e.point }
      return
    end
  end
  self:turn_of(b, e.turn, e.actor, who, e.point)
end

-- Our player's time was up and the game went by the instinct: the others are told, once.
function battle:tell_instinct(b)
  local forced = b.forced
  if not forced or forced.told then return end
  forced.told = true
  self.say("Your time is up: your character acts on instinct.")
  self:tell(OTHERS, { kind = "command", battle = b.id, turn = forced.turn, actor = forced.actor, plain = true })
end

-- Our player has chosen.
event["local"] = function(self, b, e)
  if b.seats:whose(e.actor) ~= self.room.me then
    return self:quit(b, Proto.LEFT, "a turn was played here that was not yours")
  end
  local forced = b.forced
  if forced and forced.turn == e.turn and forced.actor == e.actor and forced.point == e.point then
    b.forced = nil
    -- the player was quicker than the instinct. The others are told so, unless they have the instinct already
    if forced.told then
      if e.block == Proto.instinct(e.actor) then return end
      return self:quit(b, Proto.LEFT, "you chose just as your time ran out")
    end
  end
  self:tell_instinct(b) -- (the one of the menu point before this)
  b.timer:chosen(e.actor)
  b.wait, b.unsure = nil, e.turn
  self:tell(OTHERS, { kind = "command", battle = b.id, turn = e.turn, actor = e.actor, block = e.block, gil = e.gil or 0 })
  -- the next turn is another's: no menu may open here before that is known
  if b.seats.take_turns then self:seat_game(b) end
  self.changed()
end

function event.turn(self, b, e)
  self:tell_instinct(b)
  b.turn, b.wait, b.free, b.forced = e.turn, nil, nil, nil
  b.timer:next(e.turn)
  for k in pairs(b.given) do if k < e.turn * 32 then b.given[k] = nil end end
  self:sift(b)
  if outlived(b) or b.up then self:seat_game(b) end
  if b.several then b.rows = nil end
  self:tell(OTHERS, { kind = "hash", battle = b.id, turn = e.turn, hash = e.hash })
  if b.ledger:mine(e.turn, e.hash) then self:split(b) end
  self.changed()
end

-- A command was none the actor could have been given then. FFXU has let the game choose, here and in every other game.
function event.unfit(self, _, e)
  self.log("the command for turn " .. tostring(e.turn) .. " could not be played: " .. tostring(e.why))
end

function event.ended(self, b, e)
  self:tell_instinct(b)
  local result, hash = RESULTS[e.result] or e.result, e.hash or 0
  if type(result) ~= "number" or result < 1 or result > 4 then result = Proto.ABORTED end
  local l = b.ledger
  self.log(string.format("battle %08x: over (%d) after %d turns, %d hashes compared, %d equal", b.id, result, b.turn,
    l.compared, l.equal))
  if b.host == self.room.me then
    self:tell(OTHERS, { kind = "end", battle = b.id, result = result, hash = result == Proto.DEFEAT and 0 or hash })
    self:context(nil)
  elseif result == Proto.ABORTED then
    -- (a save was loaded here, or the title: the others play on, and how theirs ends is nothing to compare with)
    self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = Proto.LEFT, detail = 0 })
    hash = 0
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
  self:quit(b, b.loaded and Proto.LEFT or b.taken and Proto.NO_LOAD or Proto.LATE, tostring(e.why))
end

function battle:event(e)
  local kind = e.kind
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
  if not b.seats:may(from, m.actor, b.host) or b.seats.owners[m.actor] == 0 then return end -- (nobody's: the game's own)
  m.from = from
  self:give(b, m, b.seats:round(m.actor) and b.seats:places(from) or nil)
end

function hear.hash(self, b, from, m)
  -- the host is past the turn we last chose for, so our choice came before anything it says from here on
  if from == b.host and b.unsure and m.turn > b.unsure then b.unsure = nil end
  if from == self.room.me or not b.players[from] or b.watching[from] then return end
  if b.ledger:theirs(from, m.turn, m.hash) then self:split(b) end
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
    if from == self.room.me then return self:alone(b.busy or "too late: it " .. (Proto.WHY[m.detail] or "?")) end
  elseif from == self.room.me then return end
  self:departed(b, from, Proto.WHY[m.reason == 8 and m.detail or m.reason])
end

function hear.seat(self, b, from, m)
  if from ~= b.host or not b.players[m.to] then return end
  local me, wait = self.room.me, b.wait
  -- a command of ours that is under way: nobody can tell us whether the others heard it before this
  if m.from == me and m.to ~= me and b.seats:holds(me) and b.unsure then
    return self:quit(b, Proto.LEFT, "the host took your characters over")
  end
  -- (who only watches compares with the others; what their own game shows is no trouble of the battle's)
  b.watching[m.from], b.watching[m.to] = true, nil
  local fiends = b.seats:fiends(m.from)
  local n, freed = b.seats:move(m.from, m.to)
  b.gone[m.from], b.rows = nil, nil
  if n == 0 then return end
  if freed > 0 then b.chosen = chosen(b) end
  local heir = freed == n and "nobody" or b.names[m.to]
  self.log(string.format("battle %08x: %s plays for %s", b.id, heir, b.names[m.from] or m.from))
  if m.from == me then self.say("You were too late: " .. (fiends and "" or "the host plays for you, and ") .. "you watch.")
  elseif freed > 0 then self.say("The fiends act on their own now.")
  elseif fiends then self.say(b.names[m.to] .. " plays " .. b.names[m.from] .. "'s fiends now.") end
  if not b.applied then return end
  if wait then
    local who = b.seats:whose(wait.actor)
    if who ~= wait.who then
      if wait.who == me then b.timer:stop() end
      -- (the game takes no word of ours for a fiend it still has as another's)
      if wait.actor > Proto.PARTY_LAST then self:seat_game(b) end
      if who == 0 then b.wait, b.free = nil, wait else self:turn_of(b, wait.turn, wait.actor, who, wait.point) end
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
  -- (who plays the fiends then is said once it is settled)
  self.say(b.names[id] .. " " .. (why or "left") .. (b.seats:fiends(id) and "." or ": the host plays for them."))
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
-- (It tells the player so by itself, and why.)
function battle:alone(why)
  local b = self.now
  if b and b.host == self.room.me then self:context(nil) end
  if self.next and self.room:joined() then self:refuse(self.next, Proto.LATE) end
  self.now, self.next = nil, nil
  if b and b.applied then self.sync.abort(why) end
  self.say((b and b.taken and "You play on alone: " or "No shared battle: ") .. why .. ".", b ~= nil and b.applied == true)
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

-- The names of who is in the battle, as { [actor slot] = name }: the battle's own, or the characters'.
function battle:names_here() return setmetatable(self.names(), { __index = NAMES }) end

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

-- Who plays the fiends: one player all of them, several each the ones named.
local function fiends_of(self, b, plays)
  local own, names, count, here = b.seats.owners, {}, 0, self.names()
  for slot = Proto.MONSTER_FIRST, Proto.MONSTER_LAST do
    local id = own[slot]
    if id ~= 0 then
      if not names[id] then names[id], count = "", count + 1 end
      local name = here[slot]
      if name then names[id] = names[id] .. (names[id] ~= "" and ", " or "") .. name end
    end
  end
  b.several = count > 1 -- (a fiend may come into the battle later)
  for id, text in pairs(names) do
    if count == 1 then text = "the fiends" elseif text == "" then text = "no fiend so far" end
    plays[id] = plays[id] and plays[id] .. ", " .. text or text
  end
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
  fiends_of(self, b, plays)
  for _, id in ipairs(self.room.order) do
    if b.players[id] then
      out[#out + 1] = { id = id, name = b.names[id], color = self.room.members[id].color, plays = plays[id] or "watching" }
    end
  end
  return out
end

-- { text, mine: it is our own turn, seconds, players = { { name, color, plays, up: their turn } }, step, split, host: we are,
-- fiends: players may command them }
function battle:view()
  local b, me = self.now, self.room.me
  if not b then return nil end
  local v = { fiends = b.mode == battle.FIENDS, host = b.host == me, mine = false, seconds = self:seconds(), players = {},
    step = "turn " .. b.turn }
  if b.seats then
    b.rows = b.rows or rows(self, b)
    v.players = b.rows
  end
  local wait, split = b.wait, b.ledger.split
  if not b.taken then v.text = "Joining the battle..."
  elseif not b.loaded then v.text = "Loading the battle..."
  elseif not b.go then
    local first = b.barrier and b.barrier.missing[1]
    v.text = "Waiting for " .. (first and b.names[first] or "the others") .. "..."
  elseif wait then
    if wait.actor > Proto.PARTY_LAST and not wait.name then wait.name = self.names()[wait.actor] or "a fiend" end
    v.mine = wait.who == me
    v.text = (v.mine and "Your turn: " or b.names[wait.who] .. "'s turn: ") .. (NAMES[wait.actor] or wait.name)
  else v.text = "The battle goes on" end
  for _, p in ipairs(v.players) do p.up = wait ~= nil and wait.who == p.id end
  if split then v.step, v.split = "out of step since turn " .. split.turn, true
  elseif b.ledger.compared > 0 then v.step = "in step, " .. v.step end
  return v
end

-- ---- deadlines -------------------------------------------------------------------------------------------------------

-- A player is out of it: their seats go to us, or their fiends to another who plays fiends.
local function give_seats(self, b, id)
  b.moving[id] = true
  local out = {}
  for who in pairs(b.players) do
    local m = self.room.members[who]
    out[who] = b.moving[who] or b.gone[who] ~= nil or not m or m.gone
  end
  self:tell(EVERYONE, { kind = "seat", battle = b.id, from = id, to = b.seats:heir(id, self.room.me, out) })
end

-- How long the player whose turn it is keeps the others waiting.
function battle:waited(b)
  local wait = b.wait
  return self.ms - (b.limit > 0 and wait.since or math.max(wait.since, self.alive[wait.who] or 0))
end

-- Do we, the host, still wait for somebody to load the battle?
function battle:waits_to_go(b)
  return not b.loaded or #b.barrier.missing > 0 and self.ms - b.loaded_ms < BARRIER_MS
end

-- Whose seats the host gives away next, or nil: who is gone, who did not load in time, who is silent (then also true).
function battle:next_out(b)
  if b.host ~= self.room.me or self.room.pending then return nil end
  for id in pairs(b.gone) do if not b.moving[id] then return id end end
  if not b.go_sent then
    if self:waits_to_go(b) then return nil end
    for _, id in ipairs(b.barrier.missing) do if not b.moving[id] and b.seats:holds(id) then return id end end
    return nil
  end
  local wait = b.wait
  if wait and wait.who ~= self.room.me and not b.moving[wait.who] and self:waited(b) > b.silent then return wait.who, true end
end

-- The host's: one player's seats a frame, however many are out at once, since that is what deadlines_price() sets aside; and
-- after the last of those who did not load, Go. Only while the room's host is settled.
function battle:host_deadlines(b)
  local id, silent = self:next_out(b)
  if id then
    if silent then
      self.say(b.names[id] .. " does not answer" .. (b.seats:fiends(id) and "." or ": the host plays for them."))
    end
    return give_seats(self, b, id)
  end
  if b.go_sent or self:waits_to_go(b) then return end
  b.go_sent = true
  self:tell(EVERYONE, { kind = "go", battle = b.id })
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
  if not b.taken then
    if ms - (b.go_ms or b.since) > APPLY_MS + (b.applied and FFXU_MS or 0) then too_late(self, b, Proto.LATE) end
  elseif not b.loaded then
    if ms - b.taken_ms > LOAD_MS then too_late(self, b, Proto.NO_LOAD) end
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

-- What to read a Start, or to hand it to the game, will cost.
function battle:start_price(b)
  if b.seats then return APPLYING + #b.body * READING_BYTE / 2 end
  return READING + #(b.whole or b.body) * READING_BYTE
end

-- What the deadlines will cost.
function battle:deadlines_price(b)
  local wait = b.wait
  return DEADLINES + (b.seats and self:next_out(b) and GIVING or 0)
    + (wait and wait.who == self.room.me and wait.actor > Proto.PARTY_LAST and ACTING or 0)
end

-- What a frame has to leave for tick(). It asks the game first what happened, so that nothing is set
-- aside for an event that did not come.
function battle:needs(now)
  if not self.open then return 0 end
  if self.held and not self.events[self.event_at] then
    self.events, self.event_at = self.sync.poll(8), 1
  end
  local b, first, said, done = self.now, self.out[1], self.inbox[1], self.events[self.event_at]
  local n = IDLE
  if now >= self.look_ms then n = n + LOOKING + LOOKING_EACH * self.room:count() end
  if b then
    n = n + self:deadlines_price(b)
    if not b.seats or not b.applied and self.ms >= (b.again or 0) then n = n + self:start_price(b) end
    if b.near[1] or b.free then n = n + PLAYING end
    if b.wait and b.wait.asks then n = n + ASKING end
  end
  if said then n = n + self:price(JUDGE, JUDGING, said[2].kind) end
  if self.held then n = n + POLLING end
  if done then n = n + self:price(TAKE, TAKING, done.kind) end
  if first then n = n + first.cost end
  return math.min(n, MOST)
end

-- Once a frame, after its messages were read: `work` is what the frame has done, `most` what it may; answers the work then.
function battle:tick(now, work, most)
  if not self.open then return work end
  local room = self.room
  work = work + IDLE
  self.ms = self.clock:tick(now, room.pending ~= nil or not self.up(), self.late)
  -- What our own game told keeps the room that was set aside for it: taking turns, the seats have to change between our
  -- player's choice and the next turn. And a battle that begins never fits beside the look, for which needs() cannot ask
  -- (MOST): so the look waits for it, or in a slow game a small flood keeps our Start back for good.
  local told = self.events[self.event_at]
  local kept = told and self:price(TAKE, TAKING, told.kind) + POLLING or 0
  if now >= self.look_ms and work + LOOKING + LOOKING_EACH * room:count() + kept <= most then
    self.look_ms = now + LOOK_MS
    work = work + LOOKING + LOOKING_EACH * room:count()
    self:look_around()
    if not self.open then return work end
  end
  if self.choked then
    self.choked, self.out = false, {}
    self.inbox = {}
    local why = "too much waits to be sent or read"
    if self.now then self:quit(self.now, Proto.LEFT, why) elseif self.next then self:alone(why) end
  end
  -- (what finds no room in this frame does in the next: needs() asks for it)
  while self.inbox[1] and not (self.now and not self.now.seats) do
    local cost = self:price(JUDGE, JUDGING, self.inbox[1][2].kind)
    if work + cost + kept > most then break end
    work = work + cost
    local said = table.remove(self.inbox, 1)
    self:judge(said[1], said[2])
  end
  local b = self.now
  if b and (not b.seats or not b.applied and self.ms >= (b.again or 0)) then
    local cost = self:start_price(b)
    if work + cost <= most then
      work = work + cost
      if b.seats then self:apply(b) else self:read_start(b) end
    end
  end
  while b and b == self.now and b.near[1] do
    if work + PLAYING > most then break end
    work = work + PLAYING
    local m = table.remove(b.near, 1)
    if m.turn >= b.turn then self:play(b, m) end
  end
  if self.held then work = work + POLLING end
  while self.events[self.event_at] do
    local e = self.events[self.event_at]
    local cost = self:price(TAKE, TAKING, e.kind)
    if work + cost > most then break end
    work, self.event_at = work + cost, self.event_at + 1
    self:event(e)
  end
  b = self.now
  if b and not b.near[1] then
    if b.free and work + PLAYING <= most then
      work = work + PLAYING
      self:let_be(b)
    elseif b.wait and b.wait.asks and work + ASKING <= most then
      work, b.wait.asks = work + ASKING, false
      self:offer(b)
    end
  end
  b = self.now
  local price = b and b.seats and not self.inbox[1] and self:deadlines_price(b)
  if price and work + price <= most then
    work = work + price
    local turn, actor = b.timer:due(self.ms)
    local point = b.wait and b.wait.point -- (which play() is done with)
    if turn and actor > Proto.PARTY_LAST then
      self.say("Your time is up: your fiend acts on instinct.")
      self:act(b)
    elseif turn and self:play(b, { turn = turn, actor = actor }, true) then
      b.unsure, b.forced = turn, { turn = turn, actor = actor, point = point, at = now }
      if b.seats.take_turns then self:seat_game(b) end
    elseif b.wait and b.wait.again and self.ms >= b.wait.again then self:act(b)
    elseif b.forced and now - b.forced.at >= HEAR_MS and not self.events[self.event_at] then self:tell_instinct(b) end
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
