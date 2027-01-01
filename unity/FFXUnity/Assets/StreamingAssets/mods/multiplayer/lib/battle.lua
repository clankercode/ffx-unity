-- Shared battles (Co-op, Fiend Master): several games play the same battle. The host's game sends how it starts, then only
-- commands travel, and every game plays them at the same turns. This file is the rules: who starts, who is waited for, whose
-- turn it is, and what happens when somebody is late, silent or gone. The battle itself is FFXU's (`sync`: ffxu.battle_sync, mod API 61),
-- which also keeps a guest's own save and gives it back whatever happens here.
--
-- Everything is judged in the order the relay brings it, the same for all (but for what somebody sends to one player only),
-- and by nothing else: not by when it came here, nor by how far our own game is. The host alone decides, and does what it
-- decided only when its own message comes back: so all games change a seat, or begin, at the same place in that order.
--
-- Whoever drops out plays the battle to its end alone, with every character, and nobody is ever left waiting for good.
--
-- The others may play the desktop mod or the web version. A battle that one of those takes part in goes by what those do where
-- FFXU's games among themselves do otherwise (b.alike), and by the rules that everybody's game knows (role).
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
-- gives up by itself after that time and says why: it has FFXU_MS more for it), loads, and waits for the host's word (from
-- the Start on: a host in a browser may have to fetch the battle first, which has taken nearly two minutes);
-- anybody waits for the host to give a gone player's seats to somebody (in a room whose relay settles who hosts next that
-- takes longer).
local BARRIER_MS, APPLY_MS, LOAD_MS, GO_MS, SEAT_MS, SEAT_HANDOVER_MS = 12000, 12000, 30000, 120000, 10000, 30000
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
-- While more comes than can be taken (battle.jammed, main.lua's) the room and the deadlines are looked at this often only.
local JAMMED_LOOK_MS, JAMMED_DEADLINES_MS = 1000, 400
-- What one member may send on the battle channel: a player's game says two or three things a turn. In each eight seconds of
-- the relay's clock, which is on every message, SAID are heard, and a Start counts for START of them. After one more nothing
-- of theirs is heard, until the host's next Start or Go, where all counts begin anew. So of what is sent to everybody every
-- game leaves out the same ones, however late its link is and however long it stood still. (Not of what is sent to one
-- player: only that player's game has it and counts it, and the relay does not say that the others have not. Who sends such
-- messages can be cut off sooner in one game than in the others. No FFXU sends a player anything alone.) What follows from
-- it is the host's to decide, like all else: it takes the seats of a player who sends more. A host who does has no guests any
-- more, and is heard again after DEAF_MS.
local SAID, START, DEAF_MS = 160, 32, 8000
-- (and a long message that is neither a Start nor a score counts for this many: no game sends one, and to find that out costs
-- two looks at it)
local ODD = 8
-- A message whole, as the relay hands it on: 27 bytes, then the payload; the least a Start has. The relay's clock is a u64 of
-- milliseconds from the 16th byte on: its second to fourth are looked at.
local HEAD, CLOCK, SMALLEST_START = 27, 17, 300
-- (the one score that is as long: lib/overdrive.lua's Reel)
local REEL, REEL_BYTES = 12, 302
-- At most this many messages wait to go out, or to be judged; commands of one player for one turn (every Switch in it is one
-- more); and for the battle behind the one we are in, of the host and of another player.
local MOST_OUT, MOST_IN, MOST_A_TURN, MOST_ROW_HOST, MOST_ROW = 128, 1024, 16, 8, 2
-- How long our game may refuse the instinct for a fiend of ours (or, the host's, of nobody's), which it is asked to take
-- every AGAIN_MS.
local ACT_MS = 5000
-- A command goes to the game when its turn is this near; one further ahead waits here.
local NEAR = 2
-- A guest's battle is over, and the host's word of how it ended does not come: after this long the guest says so.
local NO_END_MS = 15000
-- The room's settings are read again when they changed, at most this often, and not while more comes than can be taken: a
-- host may change them hundreds of times a second. (When a battle begins the newest are read, whatever comes.)
local SETTINGS_MS = 1000
-- What a frame takes here, measured as main.lua's costs are: in a room of battles, a look at it (and for each member), the
-- question what the game has done, a message that goes out, the deadlines, and what a Start costs for each of its bytes.
local IDLE, LOOKING, LOOKING_EACH, POLLING, SENDING, DEADLINES = 550, 1100, 120, 120, 550, 600
local READING_BYTE, SENDING_BYTE = 0.2, 0.2
-- To judge a message, by its kind, and to take in an event of the game's: any other, and those that take more.
local JUDGING, JUDGE = 500, { seat = 4100, start = 4200, go = 1000, left = 1100, flood = 1300, host = 1100, dropped = 1100,
  ["end"] = 1100, command = 750, score = 1500 }
-- (a score that there is no room for: it is asked whether it can count still, and dropped unread when not, as nearly all of a
-- flood are. Dearer than that, several players who flood bring more than a slow game reads; much cheaper, a frame does too much)
local DROPPING = 700
-- (a battle of ours that begins: with eight players in a full room)
local TAKING, TAKE = 1900, { starting = 9600 }
-- Where Overdrives are shared too (lib/overdrive.lua), besides: seats that move, a menu point, a Start that goes to the game; and
-- by itself, once a battle of ours has begun (send_start).
local SCORED = { seat = 1900, menu = 1700, apply = 1500, start = 1600 }
-- To hand the game a command whose turn is near; to ask it what a fiend of ours can do; and besides the deadlines, to give one
-- player's seats away (the host's, one a frame), and to have a fiend of ours act on instinct.
local PLAYING, ASKING, GIVING, ACTING = 700, 1100, 1500, 800
-- A turn or a menu point looks through the commands that wait for the turns that are near, each.
local HELD_EACH = 24
-- To read a Start, or to hand it to the game, besides its bytes.
local APPLYING, READING = 1500, 4600
-- With a command for a character the game knows as ours: it takes no other player's word for one.
local OWN = { own = true }
-- Who sits in the party's slots, as the window names them.
local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour", "Valefor", "Ifrit", "Ixion",
  "Shiva", "Bahamut", "Anima", "Yojimbo", "Cindy", "Sandy", "Mindy" }
-- Why no battle is shared is said aloud once it has been so for this long: who has just come has not introduced themselves.
-- And so long a host waits for their first word: an announce, which only FFXU sends and before its first Pose, or a Pose.
local TELL_MS = 5000
-- The most that is ever set aside for a frame's part here.
local MOST = 12000
-- What is asked for besides when there is something to do: main.lua's last message may go past its limit, which is a little
-- more than a frame in a room has.
local OVER = 600
-- And when there is nothing: needs() itself, some 370 steps when main.lua asks it, for which IDLE, tick()'s own, has no room.
-- (OVER has it. Without this a flood that lib/battle.lua never sees, of roles, brought a frame to 18,005 steps.)
local ASKED = 250

-- o.room: a lib/room.lua room. o.sync: ffxu.battle_sync, or nil. o.overdrives: ffxu.overdrive_sync, or nil.
-- o.send(message): true when the link took it. o.clock(): milliseconds that only go up. o.up(): is the relay heard, now?
-- o.say(text, told): tells the player; `told`: FFXU has done it already, over the game. o.log(text). o.renew(): what this game can
-- share is another now, and the room is to hear it. o.pulse(id): any value that is another whenever something new came of a
-- member. o.changed(room): something the battle's window shows is another now; `room`: whether the room shares battles at all.
-- o.names(): who is in the battle, as { [actor slot] = name }. o.refused(why): the game was asked for a battle
-- (ffxu.battle_sync.begin) and does not begin it. o.hold(): from now on we hold ffxu.battle_sync, whoever of the mod had it
-- before.
function battle.new(o)
  local self = setmetatable({ idle = IDLE, room = o.room, sync = o.sync, overdrive_sync = o.overdrives or nil, send = o.send,
    now_ms = o.clock, up = o.up, say = o.say, log = o.log,
    pulse = o.pulse or function() end, changed = o.changed or function() end, renew = o.renew or function() end,
    refused = o.refused or function() end, hold = o.hold or function() end, names = o.names or function() return {} end, counter = 0, host_waits = 0, asides = 0, modes = {} }, battle)
  -- (modes: those of the rooms whose battles this game can share)
  -- (host_waits: how many words on who hosts are not read yet, whatever the room's mode; asides: how many Starts were ever set
  -- aside, so that no two have the same number)
  self.look = function(id, body) return self:lets_in(id, body) end
  self:reset()
  return self
end

function battle:reset()
  self.open, self.now, self.next, self.armed, self.rules, self.why = false, nil, nil, nil, 0, nil
  self.ahead = false -- a change to a mode of shared battles has come and is not read yet
  self.said, self.deaf = {}, {} -- what each member has said of late; who is not heard any more, and since when
  self.out, self.aside, self.late, self.choked = {}, {}, {}, false
  self.inbox, self.in_first, self.in_last, self.events, self.event_at = {}, 1, 0, {}, 1
  self.starts = 0 -- how many Starts were let in and are not judged yet
  self.ear = nil -- how lib/room.lua listens for us
  -- fighting: the host's last word was Go, as the relay has it; coming: the number of its newest Start while nobody has judged
  -- that; long: may a message now be a Start that counts? (listen)
  self.fighting, self.coming, self.long = false, nil, false
  self.read_ms, self.settled = -SETTINGS_MS, false
  self.why_ms = nil
  self.alive, self.pulses, self.last = {}, {}, nil -- when somebody was last heard of, and by what
  self.went = {} -- who left the room: did they play FFXU?
  self.met = {} -- since when each member is in the room, as far as we know
  self.clock, self.ms, self.look_ms, self.deadlines_ms = Turns.clock(), 0, 0, 0
end

-- Can this game share battles, and tell the others so? Asked anew before each connection, since it hangs on the player's
-- own switches. Answers why not, or nil.
function battle:check(announce)
  local can, why = Proto.able(self.sync)
  self.announce, self.can, self.cannot = announce, can, why
  self.modes = { [battle.COOP] = can ~= nil or nil, [battle.FIENDS] = can and can.fiend_seats == true or nil }
  -- (an Overdrive's score is made while it plays: with this only who commands the character plays it. Loaded when it is needed)
  if can and can.overdrives == true and self.overdrive_sync then
    self.od = self.od or require("lib.overdrive").new{ overdrive_sync = self.overdrive_sync, log = self.log,
      changed = function() self.changed() end,
      send = function(message) -- (in one row with the commands: a score never goes out before the command it is of)
        self:post(message, #message.payload)
        return true
      end }
  elseif self.od then
    self.od:reset()
    self.od = nil
  end
  -- Rally (lib/rally.lua): members who walk into the battle later, and their cry. No FFXU says that it can do either (mod API 61
  -- refuses such a Start whole), so nothing of it is ever used so far, and nobody is told that we could.
  self.rally = can and can.rally == true and self.sync.bring_in and require("lib.rally") or nil
  self.cries = self.rally ~= nil and can.rally_call == true and self.sync.party ~= nil and self.sync.cheer ~= nil
  self.sizes = { [HEAD + Proto.AWAY] = true, [HEAD + 13] = true, [HEAD + Proto.MOST] = true,
    [HEAD + Proto.MOST + 1] = self.cries or nil }
  if self.od then for size in pairs(Proto.SCORES) do self.sizes[HEAD + size] = true end end
  Proto.advertise(announce, self.can, self.od ~= nil)
  return self.cannot
end

-- ---- in and out of a room --------------------------------------------------------------------------------------------

-- Do rooms of this mode (nil: ours) share battles, as far as this game can play them?
function battle:shares(mode) return self.modes[mode or self.room.mode] == true end

-- From here on the battle channel is heard.
local function hear_battles(self)
  self:reset()
  self.ear = { look = self.look }
  self.room:listen(Proto.CHANNEL, self.ear)
  self:listen()
end

-- The room's mode will be another one: the word of it waits to be read, and the first Start of a room of battles may come
-- right behind it. So the channel is heard from now on; enter() then says whether it stays so. True when that is new. (Out of a
-- room nobody is heard, whatever still comes.)
function battle:expect(mode)
  self.ahead = self:shares(mode) and self.room:joined()
  if not self.ahead or self.ear then return false end
  hear_battles(self)
  self.ahead = true
  return true
end

-- We are in a room, or its settings were read; changed: its mode is another now.
function battle:enter(changed)
  self.ahead = false
  if self:shares() then
    if not self.ear then hear_battles(self) end
    self.open = true
  elseif self.open then
    if changed then self.look_ms = 0 end -- the look closes it, once a battle that runs is over and all is said
  elseif self.ear then self:close() end -- (the change was taken back before it was read)
end

function battle:close()
  self.room:listen(Proto.CHANNEL, nil)
  if self.od then self.od:reset() end
  if self.held and not self.aside_for_duel then -- (the duel's battle runs on in it, and lib/duel_fight.lua gives it back)
    if self.armed then self.sync.arm(nil) end
    self.sync.release()
  end
  self.held = false
  self:reset()
end

-- A duel of our player's has FFXU's shared battle and Overdrives for itself (lib/duel_fight.lua), until its save is back: then
-- FFXU is armed as it was. What the room says meanwhile is heard as ever.
function battle:stand_aside()
  self.aside_for_duel = true
  if self.od then self.od:standby(false) end
end
-- (events: what FFXU has told since then, from the one at `at` on)
function battle:stand_back(events, at)
  self.aside_for_duel, self.look_ms = false, 0
  if self.held and events and events[at] then self.events, self.event_at = events, at end
end

-- The number of the next battle that our game starts, a shared one or a duel's: no two have the same.
function battle:number()
  self.counter = self.counter % 0xFFFF + 1
  return self.room.me % 0x10000 * 0x10000 + self.counter
end

-- The room is gone, and all that was to be said in it.
function battle:left()
  if not self.ear then return end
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

-- What our Pose claims of shared battles, wherever we are: caps, caps2.
function battle:claims() return Proto.claims(self.can, self:shares()) end

-- "host", "guest", or nil and why no battle is shared in this room now. A host's battle has the rules that everybody's game
-- knows, who watches too (rules_now): what the others say is their announce, and of those who sent none their Pose. The
-- desktop mod chooses them the same way.
function battle:role()
  local room = self.room
  if not self:shares() then return nil end
  if room.replaying then return nil end
  if room.pending then return nil, "The host is changing." end
  if room.host == 0 then return nil, "The room has no host: battles are not shared." end
  local can, fiends, hosting = self.can, room.mode == battle.FIENDS, room.host == room.me
  local cues, rules = can.hash_no_cues, Proto.PARITY1 + Proto.PARITY2
  for _, id in ipairs(room.order) do
    if id ~= room.me then
      local m = room.members[id]
      local said, bar = m.ffxu, nil
      -- (who fits is asked once for what they announced and what we can do: a full room is looked at four times a second)
      if not said then
        if not m.caps and hosting and self.ms - (self.met[id] or self.ms) < TELL_MS then
          return nil, "Battles are not shared yet: " .. m.name .. " has just come."
        end
        bar = Proto.bars_other(can, m, self.od ~= nil)
        if hosting then rules = bit32.band(rules, Proto.rules_of(m.caps or 0)) end
        cues = cues and bit32.band(m.caps2 or 0, Proto.LEAVES_CUES) ~= 0
      else
        if said.fits ~= can or fiends and not said.fits_fiends then bar = Proto.bars(can, m, fiends, self.od ~= nil) end
        cues = cues and said.features.hash_no_cues
      end
      if bar then return nil, "Battles are not shared: " .. bar .. ".", true end
    end
  end
  self.rules_now = rules + (cues and Proto.HASH_NO_CUES or 0)
  local mine = room.members[room.me]
  if not mine or mine.spectator then return nil end
  if #self:players() < 2 then return nil, "Battles are shared once somebody else is here." end
  return hosting and "host" or "guest"
end

-- FFXU ends the sharing by itself when what it hangs on is gone: the player's switch, the link, the game. An event tells of
-- it only while a battle is shared and we still hold it.
function battle:still_armed()
  if not self.armed or self.events[self.event_at] or self.aside_for_duel then return end
  local status = self.sync.status()
  if status.role == self.armed then return end
  self.armed, self.held = nil, status.owner == ffxu.id
  if self.now then self:quit(self.now, Proto.LEFT, "FFXU shares no battles any more") end
end

-- Looks at the room: may battles be shared, and are we ready for them? What runs is never touched by it.
function battle:look_around()
  self:still_armed()
  local last = self.last
  if last and not last.done and self.ms - last.ms > NO_END_MS then self:lost_the_end(last) end
  local since = self.deaf[self.room.host]
  if since and self.now_ms() - since >= DEAF_MS then
    self.deaf[self.room.host] = nil
    self:listen()
  end
  self.late = {}
  for id, m in pairs(self.room.members) do
    self.met[id] = self.met[id] or self.ms
    if id ~= self.room.me and not m.spectator then
      if m.link == 1 or m.link == 2 then self.late[#self.late + 1] = id end
      local pulse = self.pulse(id)
      if pulse ~= self.pulses[id] then self.pulses[id], self.alive[id] = pulse, self.ms end
    end
  end
  if self.now or self.next or self.events[self.event_at] or self.aside_for_duel then return end
  if self.can and not self.can.data_hash then -- (connected at the title, say: the game had not read its data)
    local can = Proto.able(self.sync)
    if can and can.data_hash then
      self:check(self.announce)
      return self.renew()
    end
  end
  if not self:shares() then -- (what is still to go out goes first)
    if not self.out[1] and not self.ahead then self:close() end
    return
  end
  local role, why, barred = self:role()
  local rules = role == "host" and self.rules_now or 0
  if role ~= self.armed or rules ~= self.rules then
    local ok, no = true, nil
    if role and not self.held then
      ok, no = self.sync.acquire()
      self.held = ok == true
      if ok then self.hold() end
    end
    if ok and self.held then ok, no = self.sync.arm(role, rules) end
    if ok then
      if role ~= self.armed then self.changed(true) end
      self.armed, self.rules = role, rules
      if role == "host" then self.log(string.format("this game's battles are shared by rules 0x%02x", rules)) end
    else
      why, barred = "Battles are not shared: " .. tostring(no) .. ".", true
      if self.held then self.sync.release() end
      self.held, self.armed, self.rules = false, nil, 0
    end
  end
  -- (a host's battle has begun before we hear of it, and FFXU holds only the Overdrives of those that begin while it is asked to)
  if self.od then self.od:standby(self.armed == "host") end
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
  local b = self.now
  if payload and b and b.calls and m.kind == "command" then -- (a cry that waits goes with our next command)
    local caller = b.calls:carry(m.actor)
    if caller then
      payload = self.rally.add_caller(payload, caller)
      b.calls:apply(caller)
    end
  end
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

-- Whose word can mean anything now? The host's, always; while there is no battle only a Start. In a battle that has begun
-- that of who holds a seat, too. (Nobody but the host is ever given one: who holds none when a message comes holds none when
-- it is judged.) While a battle is on its way that of everybody who plays: we may not know yet who takes part. While another
-- host is on the way, anybody's. But of nobody who was too loud.
-- And a message too long for anything but a Start (main.lua's ROOM_BODY) is not even looked at, since a look costs by the
-- length, while no Start can count: the host is not heard, or it has said Go in the battle that we are in and not End yet. All
-- games in the battle have both words at the same place of the relay's order: so they leave out the same ones, and nobody's
-- count (lets_in) is another one here than there.
local NONE = {}
function battle:listen()
  local room, b, last = self.room, self.now, self.last
  if not self.ear or not room.members then return end
  self.long = self.host_waits > 0
    or not self.deaf[room.host] and not (self.fighting and (b or self.next or self.coming))
  self.ear.sizes = (b or self.next or self.starts > 0 or last and not last.done) and self.sizes or NONE
  if self.host_waits > 0 then self.ear.ids = nil return end
  local ids = {}
  if self.starts > 0 or self.next or b and not b.go then
    for id, m in pairs(room.members) do if not m.spectator then ids[id] = true end end
  elseif b then for id in pairs(b.holds) do ids[id] = true end
  elseif last then ids[last.host] = true end
  ids[room.host] = true
  for id in pairs(self.deaf) do ids[id] = nil end
  self.ear.ids = ids
end

-- n = 1: a word on who hosts has come and is not read yet, and a Start of another host may come right behind it. -1: it is
-- read. Only the first that waits and the last that is read change who is heard: true when it was asked anew. (Two members can
-- have the relay say hundreds a second.)
function battle:expect_host(n)
  local waited = self.host_waits > 0
  self.host_waits = math.max(0, self.host_waits + n)
  if n > 0 then self.fighting = false end -- (what the last one said holds no more)
  if waited == (self.host_waits > 0) then return false end
  self:listen()
  return true
end

-- Everybody is heard again, and what they said so far is forgotten (but for the host's count): nothing of it outlives a
-- battle.
function battle:count_anew(said)
  self.said, self.deaf = said and { [self.room.host] = said } or {}, {}
  self:listen()
end

-- Looks at a message of the battle channel as it comes (lib/room.lua's listen(), which has looked at its length and at who
-- may say something): true when it may wait to be read; then also whether it was asked anew who is heard. For a long one
-- (set_aside) the bytes of the relay's clock come along, since a look at it costs by its length, and for how many it counts.
function battle:lets_in(id, body, start, a, b, c, counts)
  if id == self.room.me then -- (our own word comes back: we act on it only then, and count anew where the others do)
    local go = id == self.room.host and #body == HEAD + 13 and body:unicode(HEAD + 1) == 3
    if go then
      self.fighting = true
      self:count_anew()
    end
    return true, go
  end
  if self.deaf[id] then return false end -- (while another host is on the way everybody's is shown to us)
  local said = self.said[id]
  if not a then a, b, c = body:unicode(CLOCK, CLOCK + 2) end
  local window = a - a % 32 + b * 0x100 + c * 0x10000
  if not said or said.window ~= window then
    said = { window = window, n = 0 }
    self.said[id] = said
  end
  said.n = said.n + (start and START or counts or 1)
  if said.n > SAID then
    self.deaf[id] = self.now_ms()
    self:listen()
    if self.now or self.next or self.starts > 0 then self:put(id, { kind = "flood" }) end
    return false, true
  end
  if start then self.starts = self.starts + 1 end
  local host = id == self.room.host
  local word = host and #body == HEAD + 13 and body:unicode(HEAD + 1)
  if start or word == 3 then
    if host then
      self.fighting = not start
      if start then self.coming = self.asides + 1 end
      self:count_anew(said)
    else self:listen() end
    return true, true
  elseif word == 7 then self.fighting, self.long = false, true end -- (its next Start may come right behind it)
  return true
end

-- Is a member heard now? (Who was too loud is not, also while another host is on the way.)
function battle:hears(id) return not self.deaf[id] and (not self.ear.ids or self.ear.ids[id] == true) end

-- A long message on the battle channel, from somebody who is heard: a Start, whatever its size, or something to be dropped. It
-- is looked at once here, since a look costs by its length. The Start stays aside, and what waits in its place in the queue is
-- this short one of our own, which no peer's can be taken for. Nil when it is dropped; then also whether it was asked anew who
-- is heard. (Whose it is, is asked of every one: were only so many looked at, who sends many would keep the host's from being
-- heard.)
battle.LONGEST, battle.CHANNEL = HEAD + Proto.START_MOST, Proto.CHANNEL
function battle:set_aside(body, from)
  -- (dear for what it is, so it asks in the order of what comes most: a flood brings forty of these a frame)
  local h = { body:unicode(1, HEAD + 10) }
  local kind = h[HEAD + 1]
  if kind ~= 1 or #body < HEAD + SMALLEST_START then
    -- (the score of Wakka's reels is as long as the least of Starts, and counts like any short message)
    local reel = kind == REEL and #body == HEAD + REEL_BYTES
    local good, longer = self:lets_in(from, body, false, h[CLOCK], h[CLOCK + 1], h[CLOCK + 2], reel and 1 or ODD)
    if good and reel and self.ear.sizes[#body] then return body end
    return nil, longer
  end
  local function u32(at) return h[at] + h[at + 1] * 0x100 + h[at + 2] * 0x10000 + h[at + 3] * 0x1000000 end
  local good, longer = self:lets_in(from, body, true, h[CLOCK], h[CLOCK + 1], h[CLOCK + 2])
  if not good then return nil, longer end
  self.asides = self.asides + 1
  self.aside[self.asides] = body
  return bytes.writer():u8(0x89):u32(from):u8(Proto.CHANNEL):u8(0):u64("0"):u64("0"):u32(14)
    :u8(1):u32(u32(HEAD + 2)):u32(u32(HEAD + 6)):u8(h[HEAD + 10]):u32(self.asides):str()
end

-- Somebody sends more than any game does. The host takes a player's seats for it, and after that nothing of theirs matters
-- any more; the others wait for the host's word. Without a host to be believed there is no shared battle. All of it is over
-- with the battle: in the next one everybody is heard as before.
function battle:flooded(id)
  local b, who = self.now, self.room.members[id]
  self.log((who and who.name or id) .. " sends too much on the battle channel: the rest is left out")
  if not b then return end
  if b.host == self.room.me then self:departed(b, id, "sends too much")
  elseif b.host == id then
    self.say("The host's game sends too much.") -- (FFXU's own word on it is cut to a line: the reason is not on it)
    self:quit(b, Proto.LEFT, "the host's game sends too much")
  end
end

-- The battle a message is for.
function battle:of(id)
  if self.now and self.now.id == id then return self.now end
  if self.next and self.next.id == id then return self.next end
end

local hear = {}

-- All that the room brings for a battle stands in one row, and tick() judges it in that order.
function battle:put(from, m)
  if self.in_last - self.in_first + 1 >= MOST_IN then self.choked = true return end
  self.in_last = self.in_last + 1
  self.inbox[self.in_last] = { from, m }
end

-- What is to be judged next, or nil: first what came for this battle while the last one still ran. While its Start is not
-- read nothing is. take: it is taken from its row.
function battle:first(take)
  local b = self.now
  if b then
    if not b.seats then return nil end
    local waiting = b.row[b.row_at]
    if waiting then
      if take then b.row_at = b.row_at + 1 end
      return waiting
    end
  end
  local at = self.in_first
  local said = self.inbox[at]
  if said and take then self.inbox[at], self.in_first = nil, at + 1 end
  return said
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
    m.n, m.whole, self.aside[n] = n, self.aside[n], nil
    if not m.whole then m = nil end
  elseif self.cries and #payload == 13 and payload:unicode() == 14 then
    m = { kind = "call", battle = bytes.reader(payload:sub(2, 5)):u32(), body = payload }
  else
    local caller
    if self.cries and #payload == Proto.MOST + 1 then payload, caller = self.rally.take_caller(payload, true) end
    m = Proto.decode(payload)
    if m then m.caller = caller end
  end
  if not m then return end
  self.alive[member.id] = self.ms
  -- What a desktop game says besides means nothing to a battle of ours: a player stepped away or is back (only a battle whose Start
  -- says so goes by it, and we play none), the host's second hash of the save, by another rule than End's, and a cry without Rally.
  if m.kind == "away" or m.kind == "after" or m.kind == "call" and not self.cries then return end
  self:put(member.id, m)
end

-- A member is gone from the room.
function battle:gone(id, ffxu)
  self.said[id], self.went[id], self.met[id] = nil, ffxu == true, nil
  if self.open then self:put(id, { kind = "left" }) end
end

-- Another host, or none (0): nobody else can take a battle over in this version, so it ends as a shared one.
function battle:host(id)
  self.look_ms = 0
  self:listen()
  if self.open then self:put(id, { kind = "host" }) end
end

-- The first of the row.
function battle:judge(from, m)
  if m.kind == "start" then return self:invited(from, m) end
  local now, next = self.now, self.next
  if m.kind == "host" then
    if now and now.host ~= from or next and next.host ~= from then self:orphaned("the host is gone") end
  elseif m.kind == "left" then
    if now and now.calls then now.calls:on_left(from) end
    if now then self:departed(now, from) end -- (of the next battle's players read_start() asks who is still here)
  elseif m.kind == "flood" then self:flooded(from)
  else
    local b = self:of(m.battle)
    if not b then self:afterwards(from, m)
    elseif not b.seats then self:behind(b, from, m) -- (only the next battle's: tick() reads a Start before it goes on)
    else hear[m.kind](self, b, from, m) end
  end
end

-- Something for the battle behind the one we are in. Kept is what a guest has to know when it comes to that one: who
-- dropped out, and whose seats the host took. Ready is for the host to count, and no command or hash comes before Go. With
-- Go it has begun without us.
function battle:behind(b, from, m)
  local kind, host = m.kind, from == b.host
  if host and kind == "go" then return self:refuse(b, Proto.LATE) end
  if host and kind == "end" then self.next = nil return self:listen() end
  if kind ~= "dropped" and not (host and kind == "seat") then return end
  local n = (b.row_of[from] or 0) + 1
  if n > (host and MOST_ROW_HOST or MOST_ROW) then
    if host then self:refuse(b, Proto.LATE) end
    return
  end
  b.row_of[from], b.row[#b.row + 1] = n, { from, m }
end

-- What to judge a message will cost, and to take an event in.
function battle:judging(said)
  local kind = said[2].kind
  local cost = JUDGE[kind] or JUDGING
  if kind == "seat" then cost = cost + (self.od and SCORED.seat or 0)
  elseif kind == "score" and self.od and self.od:full(said[1]) then cost = DROPPING end
  return cost
end
function battle:taking(e)
  local cost, b = (TAKE[e.kind] or TAKING) + (self.od and SCORED[e.kind] or 0), self.now
  if b and (e.kind == "turn" or e.kind == "menu" or e.kind == "loaded") then
    local from = e.turn or b.turn
    for turn = from, from + NEAR do if b.held[turn] then cost = cost + #b.held[turn] * HELD_EACH end end
  end
  return cost
end

-- ---- a battle begins -------------------------------------------------------------------------------------------------

local function new_battle(self, id, host)
  -- held[turn]: the commands that wait for it, in their order; counts[turn][player]: how many came; sifted: the turns before
  -- it are over; heard: the turn the host's game was at when it last spoke
  -- mode: the room's; moving: whose seats we, the host, have given away; stood[turn and actor]: only the host's word counts
  -- there from now on, since it stood in for whose turn it was, or since there was a command and not all games are FFXU's
  -- (alike); shut[actor]: such a menu point of this turn is behind us, and no menu of ours opens at another
  -- row[row_at...]: what waits for it behind the last one, row_of[player]: how many of theirs; told: which splits were said
  return { id = id, host = host, mode = self.room.mode, turn = 0, since = self.ms, gone = {}, names = {}, given = {},
    held = {}, counts = {}, sifted = 0, near = {}, row = {}, row_at = 1, row_of = {}, watching = {}, holds = {}, heard = 0, told = {},
    moving = {}, stood = {}, shut = {}, ledger = Turns.ledger() }
end

-- Do all of these play FFXU? Every game has to say the same of a battle, so it is asked once, of those whom the Start names:
-- one of them may have left the room since.
function battle:alike(players)
  for id in pairs(players) do
    local m = self.room.members[id]
    if id ~= self.room.me and not (m and m.ffxu or not m and self.went[id]) then return false end
  end
  return true
end

-- The seats are known: who takes part, and the turn's limit.
local function seat(self, b, seats)
  b.seats = seats
  local players, own = { [b.host] = true }, seats.owners
  for slot = 0, Proto.MONSTER_LAST do players[own[slot]] = true end
  players[0] = nil
  b.players, b.holds[b.host], b.alike = players, true, self:alike(players)
  for id in pairs(b.players) do
    local m = self.room.members[id]
    b.names[id], b.holds[id] = m and m.name or "Somebody", true
  end
  local limit = self.room:known().values.turn_timeout_s * 1000 -- (tick() has read the newest)
  b.timer, b.limit = Turns.timer(limit), limit
  b.silent = limit > 0 and math.max(2 * limit, SILENT_LEAST_MS) or SILENT_MS
end

-- Who chooses for whom, for the game.
function battle:seat_game(b, up)
  b.up = up == true
  b.here = b.seats:here(self.room.me, b.up)
  for actor in pairs(b.shut) do if b.here[actor] == "local" then b.here[actor] = "remote" end end
  self.sync.set_seats(b.here)
end

-- Whose Overdrives are whose, for FFXU: before a guest's game begins the battle, and once a host's has. True, or false and why
-- they are not shared here: then the battle is not either, since the others would wait for scores that never come, or we.
function battle:score(b)
  if not self.od then return true end
  return self.od:on_battle_start(b.id, self.room.me, b.seats, b.seats.take_turns, b.host, b.alike)
end

-- A battle is over here, or shared no more, however that came: FFXU is to let go of its Overdrives, which it does not by itself.
-- (A host that stands by asks for those of its next one.)
function battle:scored() if self.od then self.od:on_battle_end(true) end end

-- Our own game, the host's, has begun a battle and holds it: the others are told all they need to play the same one.
function battle:begins()
  local room, seats, body, id = self.room, nil, nil, nil
  local role, why = self:role()
  if role ~= "host" then why = why or "we are not the host"
  -- (the game began it by the rules of the last look, which who has come since may not know)
  elseif bit32.band(self.rules, bit32.bnot(self.rules_now)) ~= 0 then why = "somebody has just come whose game has other rules" end
  local players = self:players()
  if not why then
    local owners, take_turns = nil, room:known().values.take_turns
    owners, why = Seats.plan(players, room.me, room.mode == battle.FIENDS and Fiends.masters(room, players) or nil)
    if owners then
      -- (counted anew, as the others do when they have our Start: listen() below goes by it)
      self.said, self.deaf, self.fighting = {}, {}, false
      id = self:number()
      seats = assert(Seats.new(owners, take_turns, true))
      body, why = self.sync.start_message{ battle = id, seats = owners, flags = take_turns and Proto.TAKE_TURNS or 0 }
    end
  end
  if not body then
    self:listen()
    self.sync.abort(why)
    return self.say("This battle is yours alone: " .. tostring(why) .. ".", true)
  end
  local b = new_battle(self, id, room.me)
  seat(self, b, seats)
  local others = {}
  for _, p in ipairs(players) do if p ~= room.me then others[#others + 1] = p end end
  b.barrier, b.applied, b.taken = Turns.barrier(others), true, true
  self.now = b
  self:listen()
  self:seat_game(b)
  b.unsent = { body, #others }
  self.changed()
end

-- The Start of our battle goes out, once FFXU has said that its Overdrives are shared: in a step of its own, since a slow game in
-- a full room has no frame for both. Nothing else is said of the battle before.
function battle:send_start(b)
  local body, others = b.unsent[1], b.unsent[2]
  b.unsent = nil
  local ok, no = self:score(b)
  if not ok then
    local why = "its Overdrives cannot be shared: " .. tostring(no)
    self.now = nil
    self:scored()
    self:listen()
    self.sync.abort(why)
    self.say("This battle is yours alone: " .. why .. ".", true)
    return self.changed()
  end
  self:context(b.id)
  self:post(self.room:relay(Proto.CHANNEL, OTHERS, 0, body), #body)
  self.log(string.format("battle %08x: shared with %d", b.id, others))
end

-- One of the Starts that were let in is dealt with.
function battle:start_done()
  self.starts = math.max(0, self.starts - 1)
  self:listen()
end

-- The host's battle, for us to play too.
function battle:invited(from, m)
  if m.n == self.coming then self.coming = nil end
  self:start_done()
  if from ~= self.room.host or from == self.room.me then return end
  if self:of(m.battle) or self.last and self.last.id == m.battle then return end -- said twice
  self:look_around()
  if not self.open then return end
  if self.next then self:refuse(self.next, Proto.LATE) end -- the host is a battle further
  local b = new_battle(self, m.battle, from)
  if not self.now and (self.armed ~= "guest" or self.aside_for_duel) then return self:refuse(b, Proto.REFUSED) end
  b.whole, self.settled = m.whole, false
  if self.now then self.next = b else self.now = b end
  self:listen()
  self.changed()
end

-- Says that we do not play a battle that never began here. It is forgotten.
function battle:refuse(b, reason)
  self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = reason, detail = 0 })
  if self.next == b then self.next = nil
  elseif self.now == b then
    self.now = nil
    self:scored()
    self:follow()
  end
  self:listen()
end

-- Reads the Start that waits. Everything about it is a stranger's word: FFXU has checked its form, and here it is asked
-- whether this version can play it.
function battle:read_start(b)
  local r = bytes.reader(b.whole)
  r:skip(HEAD)
  local body = r:bytes(r:left())
  b.whole, b.body, self.settled = nil, body, false
  local s, why = self.sync.read_start(body)
  -- (a duel of two others, whatever game they play: ours goes to lib/duel_fight.lua. An FFXU that reads none says so in `why`)
  if s and bit32.band(s.rules or 0, Proto.DUEL) ~= 0 then return self:refuse(b, Proto.NO_DUEL) end
  local seats, plan
  if s then
    local flags, rules = s.flags or 0, s.rules or 0
    if s.battle ~= b.id then why = "it is another battle's"
    elseif s.playable == false then why = s.why or "this game does not play by its rules"
    elseif bit32.band(flags, bit32.bnot(Proto.FLAGS + (self.rally and Proto.RALLY or 0))) ~= 0
      or not Proto.known_rules(rules, self.cries and Proto.RALLY_CALL) then
      why = "it has rules this version does not play"
    else seats, why = Seats.new(s.seats, bit32.band(flags, Proto.TAKE_TURNS) ~= 0, self.can.fiend_seats == true) end
    if seats and bit32.band(flags, Proto.RALLY) ~= 0 then -- (FFXU's reader lets plans through that no host makes)
      plan = { front = s.front, late = s.late }
      local ok, bad = self.rally.encode_plan(plan)
      if self.room.mode ~= battle.COOP then ok, bad = nil, "only Co-op has members who come later" end
      if not ok then seats, why = nil, bad end
    end
  end
  if not seats then
    self.log(string.format("battle %08x is not played here: %s", b.id, tostring(why)))
    self:refuse(b, Proto.REFUSED)
    return self.say("No shared battle: " .. tostring(why) .. ".")
  end
  seat(self, b, seats)
  if plan then
    b.arrivals, b.menus = self.rally.arrivals.new{ bring_in = self.sync.bring_in, log = self.log }, 0
    b.arrivals:begin(plan, seats)
    if bit32.band(s.rules, Proto.RALLY_CALL) ~= 0 then
      b.calls, b.callers = self.rally.calls.new{ arrivals = b.arrivals, party = self.sync.party, cheer = self.sync.cheer,
        log = self.log, send = function(message) self:post(message) return true end }, {}
      b.calls:begin(b.id, true, plan, seats)
    end
  end
  -- (a player who is not here went while the Start was on its way)
  for id in pairs(b.players) do
    if not self.room.members[id] then self:departed(b, id) end
  end
end

-- The Start goes to the game, which begins it when it stands in the field with nothing open: then a `starting` tells, or a
-- `fault` why not. What it refuses at once is asked again for a while: the last battle may not be over there.
function battle:apply(b)
  b.again = self.ms + AGAIN_MS
  local shared, no = self:score(b)
  if not shared then
    self:refuse(b, Proto.REFUSED)
    return self.say("No shared battle: its Overdrives cannot be shared: " .. tostring(no) .. ".")
  end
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

-- Is a command for the menu point the battle stands at (`b.wait`, or the host's to answer: `b.free`)?
local function stands_at(point, m) return point and point.turn == m.turn and point.actor == m.actor end

-- Does this command still count at its menu point? Not a player's own once the host stood in for them there: the first of the
-- two is played in every game, and what a slow player still sends is for nothing. (Of the host's all do. One that came when the
-- player's was here already waits: it is for the actor's next menu point in that turn, or for none.)
local function counts_still(b, m) return m.from == b.host or not b.stood[key(m.turn, m.actor)] end

-- The menu point the battle stood at has its command. An actor may come to another in the same turn (switched out and in
-- again, or the game gave the command back). Among FFXU's games that is a player's again; a desktop game takes nothing but
-- the host's word there, so with one of those none does.
function battle:decided(b, turn, actor)
  local k = key(turn, actor)
  if not b.alike then b.stood[k] = true end
  if turn == b.turn and b.stood[k] and b.here[actor] == "local" then
    b.shut[actor] = true
    self:seat_game(b)
  end
end

-- Another player's command that may be played, for a turn that may still be ahead. The game takes them early and uses each
-- at its turn; but taking turns, whose turn it will be is known only there: so they are kept here, with the places in the
-- round their sender had when they came. (hear.command has counted them: they are a few for each player and turn.)
function battle:give(b, m, places)
  if places then
    if (stands_at(b.wait, m) or stands_at(b.free, m)) and places[b.seats:place()] and counts_still(b, m) then
      return self:play(b, m)
    end
    m.places = places
  elseif b.loaded and m.turn <= b.turn + NEAR then
    b.near[#b.near + 1] = m -- (in their order: two for one turn are used in it)
    return
  end
  local of = b.held[m.turn]
  if of then of[#of + 1] = m
  else
    of = { m }
    b.held[m.turn] = of
  end
end

-- Our player hears why no menu came, or why it closed: the host stood in for them.
local function say_played(self) self.say("Time ran out: the host played your turn.") end

-- Gives the game a command: another player's, or with `own` the instinct for ours. True when it was taken.
function battle:play(b, m, own)
  local ok, why
  if own then
    -- (for the menu that is open now: when our player chose in this very moment it has its command, and theirs counts)
    local options = { own = true, point = b.wait and b.wait.point }
    if m.block then ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil, options)
    else ok, why = self.sync.plain(m.turn, m.actor, options) end
  else
    local up = b.up
    if up and b.seats:round(m.actor) then self:seat_game(b) end
    if self.od and m.from then self.od:on_command(m.actor, m.from) end
    if m.caller and b.calls and stands_at(b.wait, m) then b.calls:apply(m.caller) end
    -- (a character is ours whose last player chose before the seat came to us, or for whom the host stands in: then it is for the
    -- menu that is open now, and when our player chose in this very moment theirs counts here)
    local ours = b.here[m.actor] == "local"
    local options = ours and OWN or nil
    if stands_at(b.wait, m) and b.wait.who == self.room.me then options = { own = ours, point = b.wait.point } end
    ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil, options)
    if not ok and up and not b.up then self:seat_game(b, true) end
  end
  if not ok then
    self.log("a command for turn " .. m.turn .. " was not taken: " .. tostring(why))
    return false
  end
  if m.from == b.host and m.from ~= self.room.me then
    local k, round, who = key(m.turn, m.actor), b.seats:round(m.actor), b.seats:whose(m.actor)
    if who == self.room.me and (round and not b.stood[k] or stands_at(b.wait, m)) then say_played(self) end -- (else event.menu does)
    if round and who ~= b.host then b.stood[k] = true end
  end
  if stands_at(b.wait, m) then
    b.wait = nil
    b.timer:stop()
    self:decided(b, m.turn, m.actor)
    self.changed()
  elseif stands_at(b.free, m) then
    b.free = nil
    self.changed()
  else
    local k = key(m.turn, m.actor)
    b.given[k] = (b.given[k] or 0) + 1
    if b.calls and not m.places then b.callers[k] = b.callers[k] or m.caller end -- (it counts when the battle comes to that turn)
  end
  return true
end

-- Another turn: one that is over needs no command any more, and one that is near has its own given to the game, from tick()
-- and one by one.
function battle:sift(b)
  local held = b.held
  for turn = b.sifted, b.turn - 1 do held[turn], b.counts[turn] = nil, nil end
  b.sifted = math.max(b.sifted, b.turn)
  if not b.loaded then return end
  for turn = b.turn, b.turn + NEAR do
    if held[turn] then
      local stay -- (taking turns, the party's: they wait for the menu point)
      for _, m in ipairs(held[turn]) do
        if not m.places then b.near[#b.near + 1] = m
        elseif stay then stay[#stay + 1] = m else stay = { m } end
      end
      held[turn] = stay
    end
  end
end

-- The first command kept for this menu point, taking turns.
local function kept(b, turn, actor)
  local place, of = b.seats:place(), b.held[turn]
  for i, m in ipairs(of or {}) do
    if m.actor == actor and m.places and m.places[place] and counts_still(b, m) then return table.remove(of, i) end
  end
end

-- The menu point the battle stands at is `who`'s to answer. point: which of the actor's in this turn.
function battle:turn_of(b, turn, actor, who, point)
  b.wait = { turn = turn, actor = actor, who = who, point = point, since = self.ms }
  if who == self.room.me then
    if b.seats:asks(actor) and not b.up then self:seat_game(b, true) end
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

-- The battle stands at a menu point (its turn, actor and point) that is the host's to answer: of a fiend whose player is gone,
-- or one where only its word counts (b.stood).
function battle:free_at(b, at)
  b.free = { turn = at.turn, actor = at.actor, point = at.point, who = b.host, since = self.ms }
  self.changed()
end

-- It is answered with the instinct, and that is the host's word to give, once for all games. The others wait for it as for any
-- player's (who sees a fiend's player go a moment later than the rest would else have it act by itself, at a turn that is still
-- somebody's elsewhere). A host's game that does not take it is asked again.
function battle:let_be(b)
  local free = b.free
  free.acts = free.acts or self.ms
  if self.sync.plain(free.turn, free.actor, { point = free.point }) then
    b.free = nil
    self:tell_instinct(b) -- (the one of the menu point before this)
    return self:tell(OTHERS, { kind = "command", battle = b.id, turn = free.turn, actor = free.actor, plain = true })
  end
  if self.ms - free.acts >= ACT_MS then return self:quit(b, Proto.LEFT, "your game does not take the instinct") end
  free.again = self.ms + AGAIN_MS
end

-- Is it for us to do so, now?
function battle:lets_be(b) return b.free ~= nil and b.host == self.room.me and self.ms >= (b.free.again or 0) end

-- ---- the game's events -----------------------------------------------------------------------------------------------

local RESULTS = { victory = Proto.VICTORY, escape = Proto.ESCAPE, defeat = Proto.DEFEAT, aborted = Proto.ABORTED }
local event = {}

function event.starting(self, b, e)
  if self.armed ~= "host" then
    if b and b.applied and e.battle == b.id then
      b.taken, b.taken_ms = true, self.ms
      self:score(b) -- (a battle of our own may have come between: now FFXU knows which one is meant)
      self.changed()
    end
    return
  end
  if self.now then self:quit(self.now, Proto.LEFT, "another battle began") end -- (the others hear the End before the next Start)
  self.settled = false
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
  -- (every menu of the party's counts, the one after a Switch too)
  if b.arrivals and e.actor <= Proto.PARTY_LAST then
    b.menus = b.menus + 1
    b.arrivals:on_turn(b.menus)
  end
  if b.seats:round(e.actor) then
    if self.od then self.od:on_turn(who) end
    local m = kept(b, e.turn, e.actor)
    if m and m.caller and b.calls then b.calls:apply(m.caller) end
    if m and self:play(b, m) then return self:decided(b, e.turn, e.actor) end
  else
    -- the game has a command for it already, from who had the seat before: it uses that one
    local k = key(e.turn, e.actor)
    if b.given[k] then
      b.given[k] = b.given[k] > 1 and b.given[k] - 1 or nil
      if who == self.room.me and b.host ~= who and e.point == 1 and b.stood[k] then say_played(self) end
      if b.calls and b.callers[k] then
        b.calls:apply(b.callers[k])
        b.callers[k] = nil
      end
      return self:decided(b, e.turn, e.actor)
    end
    if who == 0 then
      -- (one that nobody ever commanded has gone on by itself)
      if not b.seats:wild(e.actor) then self:free_at(b, e) end
      return
    end
  end
  if e.point > 1 and b.stood[key(e.turn, e.actor)] then return self:free_at(b, e) end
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
  -- the next turn may be another's: no menu may open here before that is known
  if b.up then self:seat_game(b) end
  self:decided(b, e.turn, e.actor)
  self.changed()
end

function event.turn(self, b, e)
  self:tell_instinct(b)
  b.turn, b.wait, b.free, b.forced = e.turn, nil, nil, nil
  b.timer:next(e.turn)
  for k in pairs(b.given) do if k < e.turn * 32 then b.given[k] = nil end end
  for k in pairs(b.stood) do if k < e.turn * 32 then b.stood[k] = nil end end
  self:sift(b)
  if b.up or next(b.shut) then
    b.shut = {}
    self:seat_game(b)
  end
  if b.several then b.rows = nil end
  -- (the host's comes back to it: from there on it, too, counts how far ahead a command may be)
  self:tell(b.host == self.room.me and EVERYONE or OTHERS, { kind = "hash", battle = b.id, turn = e.turn, hash = e.hash })
  if b.ledger:mine(e.turn, e.hash) then self:split(b) end
  self.changed()
end

-- A command was none the actor could have been given then. FFXU has let the game choose, here and in every other game.
function event.unfit(self, _, e)
  self.log("the command for turn " .. tostring(e.turn) .. " could not be played: " .. tostring(e.why))
end

-- (save_hash: of the save as the battle left it, before anything is won: what an End carries. 0 is none: a Game Over leaves no
-- save to compare, while a battle that the story wants lost does)
function event.ended(self, b, e)
  self:tell_instinct(b)
  local result, hash = RESULTS[e.result] or e.result, e.save_hash or 0
  if type(result) ~= "number" or result < 1 or result > 4 then result = Proto.ABORTED end
  local l = b.ledger
  self.log(string.format("battle %08x: over (%d) after %d turns, %d hashes compared, %d equal, save %08x", b.id, result, b.turn,
    l.compared, l.equal, hash))
  if b.host == self.room.me then
    self:tell(OTHERS, { kind = "end", battle = b.id, result = result, hash = hash })
    self:context(nil)
  elseif result == Proto.ABORTED then
    -- (a save was loaded here, or the title: the others play on, and how theirs ends is nothing to compare with)
    self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = Proto.LEFT, detail = 0 })
    hash = 0
  elseif b.over and b.over_hash ~= 0 and hash ~= 0 and b.over_hash ~= hash and not next(b.told) then
    self:ended_apart(b.id)
  end
  -- done: nobody has to hear of it any more, and nothing is to be heard
  self.last = { id = b.id, host = b.host, hash = hash, turn = b.turn, ms = self.ms,
    done = b.host == self.room.me or result == Proto.ABORTED or b.over ~= nil }
  self.now = nil
  self:scored() -- (FFXU has told all of them: tick())
  self:follow()
  self:listen()
  self.changed()
end

-- What FFXU has to tell besides once it can do Rally: a character was switched in, an aeon took the party's place or went. Both
-- have to come before the menu that follows. (And it has to ask, in the step the party falls in, whether somebody is still on the
-- way: arrivals:should_veto_wipe and rescue. An event comes too late for that, so there is nothing here for it.)
function event.switched(_, b, e) if b.arrivals then b.arrivals:on_switched_in(e.actor) end end
function event.aeon(_, b, e) if b.arrivals then b.arrivals:on_aeon(e.out == true) end end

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
  if kind == "refused" then return self.refused(e.why) end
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
  self:listen()
  if b.applied then self.sync.go(b.id) end
  self.changed()
end

-- What a player may command, and how far ahead and how often, goes by what the relay brought before it, never by how far our
-- own game is: so of those sent to everybody all games take the same ones. Nobody's game is far ahead of the host's; and
-- before Go there is no battle. (The host may play for a player who does not answer. A desktop host does so for one turn; ours
-- takes their seats.)
function hear.command(self, b, from, m)
  if from == self.room.me or not b.go or m.turn < b.turn or m.turn > b.heard + Turns.COMMANDS_AHEAD then return end
  local seats = b.seats
  if seats:wild(m.actor) or not seats:may(from, m.actor, b.host) then return end
  m.from = from
  local counts = b.counts[m.turn]
  if not counts then
    counts = {}
    b.counts[m.turn] = counts
  end
  counts[from] = (counts[from] or 0) + 1
  if counts[from] > MOST_A_TURN then return end
  if not seats:round(m.actor) and not counts_still(b, m) then
    return self.log("a command of " .. (b.names[from] or from) .. "'s for turn " .. m.turn .. " came too late: not used")
  end
  if not b.alike and not seats:round(m.actor) then b.stood[key(m.turn, m.actor)] = true end -- (the first one's: as decided())
  if from == b.host and seats:stands_in(from, m.actor) then
    b.stood[key(m.turn, m.actor)] = true
    -- (nobody can tell which of the two the others had first: ours is played here, and the hashes show whether it was theirs)
    if seats.owners[m.actor] == self.room.me and b.unsure == m.turn and not stands_at(b.wait, m) then
      self.log("the host played turn " .. m.turn .. " for us after our own command: this game keeps its own")
    end
  end
  if m.caller and b.calls then b.calls:carried(m.caller) end
  self:give(b, m, seats:round(m.actor) and seats:places(from, b.host) or nil)
end

-- How an Overdrive went that another player played. (Whether it counts goes by who commands the character: lib/overdrive.lua.)
function hear.score(self, b, from, m)
  if self.od and b.go then self.od:on_wire(from, m.body) end
end

-- A member who is still on the way cries out.
function hear.call(_, b, from, m) if b.calls and b.go then b.calls:on_wire(from, m.body) end end

function hear.hash(self, b, from, m)
  -- the host is past the turn we last chose for, so our choice came before anything it says from here on
  if from == b.host then
    if b.unsure and m.turn > b.unsure then b.unsure = nil end
    b.heard = math.max(b.heard, m.turn)
    if m.turn > b.turn + Turns.COMMANDS_AHEAD and b.host ~= self.room.me then
      self.say("Your game is too far behind the others.")
      return self:quit(b, Proto.LEFT, "your game is too far behind the others")
    end
  end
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
  b.gone[m.from], b.holds[m.from], b.rows = nil, nil, nil
  if n > freed then b.holds[m.to] = true end
  if self.od then self.od:on_seats_changed(b.seats, b.host) end
  if b.arrivals then b.arrivals:on_seat(m.from, m.to) end
  if m.from ~= me then b.ledger:forget(m.from) end
  self:listen()
  if n == 0 then return end
  local heir = freed == n and "nobody" or b.names[m.to]
  self.log(string.format("battle %08x: %s plays for %s", b.id, heir, b.names[m.from] or m.from))
  if m.from == me then self.say("You were too late: " .. (fiends and "" or "the host plays for you, and ") .. "you watch.")
  elseif freed > 0 then self.say((b.names[m.from] or "Somebody") .. "'s fiends act on their own now.") end
  if not b.applied then return end
  if wait then
    local who = b.seats:whose(wait.actor)
    if who ~= wait.who then
      if wait.who == me then b.timer:stop() end
      -- (the game takes no word of ours for a fiend it still has as another's)
      if wait.actor > Proto.PARTY_LAST then self:seat_game(b) end
      if who == 0 then
        b.wait = nil
        self:free_at(b, wait)
      else self:turn_of(b, wait.turn, wait.actor, who, wait.point) end
    end
  end
  self:seat_game(b, b.up and b.wait ~= nil and b.wait.who == me)
  self.changed()
end

-- What still comes for a battle that is over here: the host's last word on how it left the save. Or the others play on in
-- it: then ours was another one, and they are not to wait for us.
function battle:afterwards(from, m)
  local last = self.last
  if not last or last.done or m.battle ~= last.id or from ~= last.host then return end
  if m.kind == "hash" and m.turn > last.turn then self:lost_the_end(last)
  elseif m.kind == "end" then
    last.done = true
    self:listen()
    if m.hash ~= 0 and last.hash ~= 0 and m.hash ~= last.hash then self:ended_apart(last.id) end
  end
end

-- Our battle ended without the others': the host is told, once, and plays for us at once.
function battle:lost_the_end(last)
  if last.lost then return end
  last.lost = true
  self:tell(EVERYONE, { kind = "dropped", battle = last.id, reason = Proto.NO_END, detail = 0 })
end

-- ---- somebody is out -------------------------------------------------------------------------------------------------

-- A player is out of this battle: gone from the room, or dropped out. The host gives their seats away; without the host
-- there is no shared battle.
function battle:departed(b, id, why)
  if id == b.host and id ~= self.room.me then return self:orphaned("the host " .. (why or "left")) end
  if b.barrier then b.barrier:drop(id) end
  if b.gone[id] or not b.seats or not b.seats:holds(id) or id == self.room.me then return end
  b.gone[id] = self.ms
  -- (who plays the fiends then is said once it is settled)
  self.say(b.names[id] .. " " .. (why or "left") .. (b.seats:fiends(id) and "." or ": the host plays for them."))
  self.changed()
end

-- The games are not the same any more. Nothing can mend that, so it is said, once for each player and turn, and played on.
function battle:split(b)
  local told, l = b.told, b.ledger
  for _, id in ipairs(l.news) do
    if not told[id] then
      local turn = l.splits[id]
      told[id] = true
      self.log(string.format("battle %08x: DESYNC at turn %d with %s", b.id, turn, b.names[id] or id))
      if not told["turn " .. turn] then
        told["turn " .. turn] = true
        self.say("Out of step since turn " .. turn .. ": the games no longer show the same battle. The host's result counts.")
      end
    end
  end
  l.news = {}
end

function battle:ended_apart(id)
  self.log(string.format("battle %08x: DESYNC in the save after it", id))
  self.say("The games ended this battle differently: the host's result counts.")
end

-- The shared battle is over for this game; FFXU plays it to its end with every seat ours, and a guest gets its save back.
-- (It tells the player so by itself, and why.)
function battle:alone(why)
  local b = self.now
  if b and b.host == self.room.me and not b.unsent then self:context(nil) end
  if self.next and self.room:joined() then self:refuse(self.next, Proto.LATE) end
  self.now, self.next = nil, nil
  self:scored()
  self:listen()
  if b and b.applied then
    self.sync.abort(why)
    if b.arrivals then b.arrivals:go_alone() end
  end
  self.say((b and b.taken and "You play on alone: " or "No shared battle: ") .. why .. ".", b ~= nil and b.applied == true)
  self.changed()
end

-- The host is gone, and FFXU's games all play on alone. But other games go on with the next host, and would wait for our
-- characters: so they are told that we are out.
function battle:orphaned(why)
  local b = self.now
  if b and not (b.seats and b.alike) and not b.unsent and self.room:joined() then
    self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = Proto.LEFT, detail = 0 })
  end
  self:alone(why)
end

-- We leave it, and say so. The host leaves for all.
function battle:quit(b, reason, why)
  if self.room:joined() and not b.unsent then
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
  local wait, split, up = b.wait, b.ledger.split, self.od and self.od.waiting_for_overdrive
  if not b.taken then v.text = "Joining the battle..."
  elseif not b.loaded then v.text = "Loading the battle..."
  elseif not b.go then
    local first = b.barrier and b.barrier.missing[1]
    v.text = "Waiting for " .. (first and b.names[first] or "the others") .. "..."
  elseif up then v.text = up.remote and (b.names[up.owner_id] or "Somebody") .. " plays an Overdrive" or "Your Overdrive"
  elseif wait then
    if wait.actor > Proto.PARTY_LAST and not wait.name then wait.name = self.names()[wait.actor] or "a fiend" end
    v.mine = wait.who == me
    v.text = (v.mine and "Your turn: " or b.names[wait.who] .. "'s turn: ") .. (NAMES[wait.actor] or wait.name)
  elseif b.free and b.host ~= me then v.text = "Waiting for " .. b.names[b.host] .. "..."
  else v.text = "The battle goes on" end
  for _, p in ipairs(v.players) do p.up = wait ~= nil and wait.who == p.id end
  if split then v.step, v.split = "out of step since turn " .. split.turn, true
  elseif b.ledger.compared > 0 then v.step = "in step, " .. v.step end
  return v
end

-- ---- deadlines -------------------------------------------------------------------------------------------------------

-- A player is out of it: their characters are ours, and their fiends nobody's (lib/seats.lua's move).
local function give_seats(self, b, id)
  b.moving[id] = true
  self:tell(EVERYONE, { kind = "seat", battle = b.id, from = id, to = self.room.me })
end

-- How long the player whose turn it is keeps the others waiting (b.wait; or b.free, for which the host has to speak).
function battle:waited(b, wait)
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
  if wait and wait.who ~= self.room.me and not b.moving[wait.who] and self:waited(b, wait) > b.silent then return wait.who, true end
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
    if ms - b.since > GO_MS then too_late(self, b, Proto.NO_GO) end
  else
    local wait, seat = b.wait or b.free, self.room.handover and SEAT_HANDOVER_MS or SEAT_MS
    local stuck = wait and wait.who ~= self.room.me
      and (self:waited(b, wait) > b.silent + seat or b.over and ms - math.max(wait.since, b.over_ms) > OVER_MS)
    for _, since in pairs(b.gone) do stuck = stuck or ms - since > seat end
    if stuck then self:quit(b, Proto.NO_SEAT, "nobody plays the turn that is due") end
  end
end

-- ---- a frame ---------------------------------------------------------------------------------------------------------

-- What to read a Start, or to hand it to the game, will cost.
function battle:start_price(b)
  if b.seats then return APPLYING + (self.od and SCORED.apply or 0) + #b.body * READING_BYTE / 2 end
  return READING + #b.whole * READING_BYTE
end

-- When a battle begins, the newest settings count; else they are read now and then. What it will cost when they are to be
-- read now, or nil.
function battle:unread(now)
  local e, b = self.events[self.event_at], self.now
  local begins = b and not b.seats or e and e.kind == "starting" and self.armed == "host"
  self.settling = begins and not self.settled
  return (self.settling or not self.jammed and now - self.read_ms >= SETTINGS_MS) and self.room:unread() or nil
end

function battle:looks_at_deadlines(now) return not self.jammed or now >= self.deadlines_ms end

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
  if self.held and not self.events[self.event_at] and not self.aside_for_duel then
    self.events, self.event_at = self.sync.poll(8), 1
  end
  local b, first, said, done = self.now, self.out[1], self:first(), self.events[self.event_at]
  local unread = self:unread(now)
  local n = IDLE + (unread or 0)
  if now >= self.look_ms then n = n + LOOKING + LOOKING_EACH * self.room:count() end
  if b then
    if self:looks_at_deadlines(now) then n = n + self:deadlines_price(b) end
    if not b.seats and not unread or b.seats and not b.applied and self.ms >= (b.again or 0) then
      n = n + self:start_price(b)
    end
    if b.near[1] or self:lets_be(b) then n = n + PLAYING end
    if b.unsent and self.od then n = n + SCORED.start end
    if b.wait and b.wait.asks then n = n + ASKING end
  end
  if said then n = n + self:judging(said) end
  if self.held then n = n + POLLING end
  if self.od then
    self.od_looked = self.od:look()
    n = n + self.od_looked + self.od:price()
  end
  if done and not (unread and self.settling) then n = n + self:taking(done) end
  if first then n = n + first.cost end
  self.idle = IDLE
  if done or said or b and b.near[1] then n = n + OVER else n, self.idle = n + ASKED, IDLE + ASKED end
  return math.min(n, MOST)
end

-- Once a frame, after its messages were read: `work` is what the frame has done, `most` what it may; answers the work then.
function battle:tick(now, work, most)
  if not self.open then return work end
  local room = self.room
  work = work + self.idle
  self.ms = self.clock:tick(now, room.pending ~= nil or not self.up(), self.late)
  -- What our own game told keeps the room that was set aside for it: it plays on meanwhile, and our menu has to be shut before
  -- the next one's turn. And a battle that begins never fits beside the look, for which needs() cannot ask (MOST): so the look
  -- waits for it, or in a slow game a small flood keeps our Start back for good.
  local e = self.events[self.event_at]
  local rest = most - (e and self:taking(e) + POLLING or 0)
  if now >= self.look_ms and work + LOOKING + LOOKING_EACH * room:count() <= rest then
    self.look_ms = now + (self.jammed and JAMMED_LOOK_MS or LOOK_MS)
    work = work + LOOKING + LOOKING_EACH * room:count()
    self:look_around()
    if not self.open then return work end
  end
  if self.choked then
    self.choked, self.out = false, {}
    self.inbox, self.in_first, self.in_last, self.starts, self.coming = {}, 1, 0, 0, nil
    self:listen()
    local why = "too much waits to be sent or read"
    if self.now then self:quit(self.now, Proto.LEFT, why) elseif self.next then self:alone(why) end
  end
  -- (what finds no room in this frame does in the next: needs() asks for it)
  while true do
    local said = self:first()
    local cost = said and self:judging(said)
    if not said or work + cost > rest then break end
    -- (what a player chose before their seat moved goes to the game before it does)
    if said[2].kind == "seat" and self.now and self.now.near[1] then break end
    work = work + cost
    -- (after a link's long silence many scores of one player come at once: one there is no room for now stays in the row, with
    -- all behind it, while it can count still)
    if said[2].kind == "score" and self.od and self.od:full(said[1]) then
      if self.od:may_count(said[1], said[2].body) then break end
      self:first(true)
    else
      self:first(true)
      self:judge(said[1], said[2])
    end
  end
  local unread = self:unread(now)
  if unread and work + unread <= most then
    work = work + unread
    room:settings()
    self.read_ms, self.settled, unread = now, self.settling, nil
    self.changed(true)
  end
  local b, waits = self.now, not self.settled and room:unread() ~= nil -- (a battle that begins, for the settings)
  if b and (not b.seats and not waits or b.seats and not b.applied and self.ms >= (b.again or 0)) then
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
    local cost = self:taking(e)
    if work + cost > most or waits and e.kind == "starting" and self.armed == "host" then break end
    if e.kind == "menu" and self.now and self.now.near[1] then break end -- (is there a command for it?)
    if e.kind == "ended" and self.od and not self.od:told_all() then break end -- (our last score is for the others)
    work, self.event_at = work + cost, self.event_at + 1
    self:event(e)
  end
  local od = self.od
  if od then work = work + (self.od_looked or 0) end
  b = self.now
  if b and b.unsent and work + (od and SCORED.start or 0) <= most then
    work = work + (od and SCORED.start or 0)
    self:send_start(b)
  end
  if od then
    local cost = od:price()
    if cost > 0 and work + cost <= most then
      work = work + cost
      od:tick(od.A_FRAME)
    end
    b = self.now
    -- (FFXU let go of them: our game plays the others' from here on, and they would wait for ours)
    if b and od.off and od.battle == b.id then self:quit(b, Proto.LEFT, "its Overdrives are not shared any more: " .. od.off) end
  end
  b = self.now
  if self.next and self.ms - self.next.since > APPLY_MS then self:refuse(self.next, Proto.LATE) end -- nobody waits longer
  if b and not b.near[1] then
    if self:lets_be(b) then
      if work + PLAYING <= most then
        work = work + PLAYING
        self:let_be(b)
      end
    elseif b.wait and b.wait.asks and work + ASKING <= most then
      work, b.wait.asks = work + ASKING, false
      self:offer(b)
    end
  end
  b = self.now
  local price = b and b.seats and not b.unsent and not self:first() and self:looks_at_deadlines(now) and self:deadlines_price(b)
  if price and work + price <= most then
    work, self.deadlines_ms = work + price, now + JAMMED_DEADLINES_MS
    local turn, actor = b.timer:due(self.ms)
    local point = b.wait and b.wait.point -- (which play() is done with)
    if turn and actor > Proto.PARTY_LAST then
      self.say("Your time is up: your fiend acts on instinct.")
      self:act(b)
    elseif turn and self:play(b, { turn = turn, actor = actor }, true) then
      b.unsure, b.forced = turn, { turn = turn, actor = actor, point = point, at = now }
      if b.up then self:seat_game(b) end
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
