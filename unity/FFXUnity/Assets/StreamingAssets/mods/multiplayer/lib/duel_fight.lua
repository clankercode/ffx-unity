-- The battle of a duel, on both players' games: from the Start to the own save back. lib/duels.lua agrees on the duel, FFXU
-- fights it (ffxu.battle_sync's duel calls, mod API 73), and this file carries the words between them over the battle channel:
-- Start, Ready, Go, the commands, the hashes and Dropped.
--
-- FFXU alone judges how it ends, the same way in both games: it hears of every Dropped and of who left in the relay's order,
-- and says so with a `duel` event. That comes with the deciding blow, some four seconds before the battle is over, and from
-- then on nobody's leaving changes it. A duel has no End and no save to compare: each game gives its player's own back.
--
-- While a duel is fought, ffxu.battle_sync and the Overdrives are its own: lib/battle.lua and whoever has them for the visible
-- fiends stand aside (`on` is not nil), and find them armed as they were.
local Proto = require("lib.battle_proto")
local Duels = require("lib.duels")
local Seats = require("lib.seats")
local Turns = require("lib.turns")
local bytes = ffxu.bytes
local fight = {}
fight.__index = fight

fight.CHANNEL = Proto.CHANNEL
local OTHERS, EVERYONE = 0, 0xFFFFFFFF
-- A message whole, as the relay hands it on, has 27 bytes before its payload; then a kind u8 and the battle's number u32, and
-- in a Start its label u32. The longest of the short ones is a Reel; a duel's Start has a team more than any other.
local HEAD, SHORT, LONGEST = 27, 27 + 302, 27 + 37 * 1024
fight.SHORT, fight.LONGEST = SHORT, LONGEST
local BATTLE, LABEL = HEAD + 2, HEAD + 6
-- (the kinds of two that are as short as most are: 13 bytes)
local READY, GO, SMALL = 2, 3, HEAD + 13
-- What the other player may say in WINDOW_MS: a game says two or three things a turn. Who says more is not heard any more, and
-- the room is told that they are gone, which loses them the fight: once there is one, for before Go that word counts for nothing in
-- any game. (Twice that can come at once, where one window ends and the next begins: still less than lib/extras.lua's box holds
-- of one player.)
local SAID, WINDOW_MS = 120, 8000
-- A command goes to the game when its turn is this near, and none is kept for one further ahead than AHEAD; so many at most.
local NEAR, AHEAD, MOST_HELD = 2, Turns.COMMANDS_AHEAD, 64
-- When our player's time is over the other hears of the instinct this much later: the player may have chosen just then.
local HEAR_MS = 100
-- The challenger says no Go that may come back after the load's time is over.
local GO_BEFORE_MS = Duels.LOAD_MS - 5000
-- How often it is looked whether our player's own save is back, and how long who has won stays in the room, so that the other
-- game comes to the same blow before it hears that they left.
local LOOK_MS, STAY_MS = 250, 6000
-- The party is asked for this often while it is our turn in the draft (each time FFXU copies the save).
local PARTY_MS = 500
-- Steps, as lib/extras.lua counts them: what a frame of a fight takes, one with a Start to read, to look at a message of the
-- battle channel as it comes, and to judge one.
fight.TICK, fight.STARTING, fight.LOOK, fight.JUDGING = 5500, 9000, 150, 1500
-- An Overdrive of the other player's whose result does not come is their silence, as in the desktop mod: a miss here would be
-- this game's alone. (FFXU itself gives up after 60 s.)
local SCORE_MS = 55000
local EVENTS, SENDS = 3, 2
local OWN = { own = true }

-- host: lib/extras.lua's table (room, say(message), deps.up). side: main.lua's: sync (ffxu.battle_sync), overdrives
-- (ffxu.overdrive_sync), battle (lib/battle.lua's), lender (lib/extras.lua's), say(text) to the player.
function fight.new(host, side)
  return setmetatable({ host = host, room = host.room, sync = side.sync, battle = side.battle, lender = side.lender,
    tell_player = side.say, out = {}, events = {}, event_at = 1, look_ms = 0,
    overdrives = side.overdrives and require("lib.overdrive").new{ overdrive_sync = side.overdrives, log = ffxu.log,
      changed = function() host:duel_changed() end,
      -- (in one row with the commands: a result never goes out before the command it is of)
      send = function(message) host.duel_fight:post(message) return true end } or nil }, fight)
end

local function log(b, text) ffxu.log(string.format("duel %08x: %s", b.id, text)) end

-- ---- who has ffxu.battle_sync ------------------------------------------------------------------------------------------

-- FFXU gives a party and a team only to who holds the shared battle. Another part of this mod may hold it already, and let it go
-- meanwhile: so it is asked for each time.
function fight:hold()
  local ok, why = self.sync.acquire()
  self.held = ok == true
  return ok, why
end

function fight:let_go()
  if self.held and not self.battle.held and not self.lender.holds() then self.sync.release() end
  self.held = false
end

-- Can this game fight a duel now? Not while no game runs, another mod has the shared battle, or changed game files are in the way:
-- so it is asked again and again.
function fight:supported()
  if not self.overdrives or self.sync.duel_supported() ~= true then return false end
  local s = self.sync.status()
  return not s.conflict and (s.owner == nil or s.owner == ffxu.id)
end

-- The game's side of lib/duels.lua.
function fight:side()
  local sync, battle = self.sync, self.battle
  return {
    busy = function() return ffxu.state.scene.bits ~= 0 or ffxu.state.paused or self.on ~= nil or battle:shows() end,
    shared_save = function() return self.on == nil and sync.status().borrowed == true end,
    shared_battle = function() return battle:shows() end,
    no_cues = function() return self:no_cues() end,
    auto_life = function(id) return self:auto_life(id) end,
    playable = function(team) return sync.duel_playable(team) end,
    party = function() return self:party() end,
    team = function(chars, bracket)
      self:hold()
      local team, why = sync.duel_extract_team(chars, bracket)
      if not team then ffxu.log("no team for a duel: " .. tostring(why)) end
      return team
    end,
    start = function(start) return self:begin(start) end,
    drop = function(reason, of) return self:drop(reason, of) end,
    on = function(event, what) self:phase(event, what) end,
  }
end

function fight:party()
  local now = ffxu.clock.ms()
  if not self.party_now or now - self.party_ms >= PARTY_MS then
    self:hold()
    self.party_now, self.party_ms = self.sync.duel_party() or { pool = {}, front = {} }, now
  end
  return self.party_now
end

-- Does a character whom Auto-Life brings back fight on, in a duel with this player? When both FFXUs can play it so.
function fight:auto_life(id)
  local member, ok, can = self.room.members[id], pcall(self.sync.supported)
  return ok and can ~= nil and can.duel_auto_life == true and member ~= nil and member.ffxu ~= nil
    and member.ffxu.features.duel_auto_life == true
end

-- May the hash leave the sound cues out? When every other game in the room says that it can: FFXU's in its announce, the
-- others in their Pose.
function fight:no_cues()
  local room = self.room
  for id, m in pairs(room.members) do
    if id ~= room.me and not (m.ffxu and m.ffxu.features.hash_no_cues) then
      local pose = self.host.avatars.last[id]
      if not pose or bit32.band(pose.caps2, 0x40) == 0 then return false end
    end
  end
  return true
end

-- ---- what goes out -------------------------------------------------------------------------------------------------------

-- Everything goes out in its order, from tick(): what the link refuses now waits.
function fight:post(message) if message then self.out[#self.out + 1] = message end end

function fight:tell(target, m)
  local payload, why = Proto.encode(m)
  if not payload then return ffxu.log("a duel's message was not sent: " .. tostring(why)) end
  self:post(self.room:relay(fight.CHANNEL, target, 0, payload))
end

-- A Dropped of the duel's battle. A proposal and a report of silence decide nothing before the relay brings them back.
function fight:drop(reason, of)
  local b = self.on
  if not b then return false end
  if reason ~= Duels.DROP_PROPOSED and reason ~= Duels.DROP_SILENT then
    if b.told then return true end
    b.told = true
  end
  log(b, "we say Dropped " .. reason)
  self:tell(EVERYONE, { kind = "dropped", battle = b.id, reason = reason, detail = of })
  return true
end

-- ---- the Start -----------------------------------------------------------------------------------------------------------

-- From the preview on the battle channel is heard, of the two alone and in the order of all the rest: after a frame that stood
-- still the Start may come right behind their Ready.
function fight:phase(event, what)
  if (event == "preview" or event == "armed") and not self.open then
    self.open, self.mark, self.counted, self.count_ms, self.deaf, self.let_in = true, nil, 0, 0, false, false
    self.ids = { [what.other] = true, [what.me] = true }
    self.room:route(fight.CHANNEL, what.mine == "b" and LONGEST or SHORT, self.taker, self.ids)
  elseif event == "closed" then
    local b = self.on
    if not b then self:quiet() self:let_go()
    elseif b.duel.id == what.id and not b.decided then self:give_up() end
  end
  self.host:duel_changed(event, what)
end

-- More came of a player than can wait, and some of it is lost. Of the other player's that is no fault of ours: they are heard no
-- more, and tick() says so. True when it is seen to.
function fight:burst(from)
  if not self.on or from == self.room.me then return false end
  self.deaf = true
  return true
end

function fight:quiet()
  self.open, self.mark, self.start = false, nil, nil
  self.room:route(fight.CHANNEL, 0, nil)
end

-- Both games go the same way from here: the seats and Overdrives, then the save borrowed and the battle asked for.
local function enter(self, duel, id, rules, body)
  local owners, member = {}, self.room.members[duel.other]
  for slot = 0, Seats.COUNT - 1 do owners[slot] = 0 end
  for _, chr in ipairs(duel.draft.a) do owners[chr] = duel.challenger end
  for _, chr in ipairs(duel.draft.b) do owners[chr] = duel.accepter end
  local seats, why = Seats.new(owners, false, false, true)
  if not seats then return false, why end
  local b = { id = id, duel = duel, other = duel.other, name = member and member.name or "The other player", seats = seats,
    turn = 0, held = {}, kept = 0, given = {}, ledger = Turns.ledger(), clock = Turns.clock(), ms = 0, timer = Turns.timer(0),
    limit = 0, alike = member ~= nil and member.ffxu ~= nil }
  local od = self.overdrives
  if not od then return false, "this FFXU cannot share Overdrives" end
  self.battle:stand_aside()
  self.lender.stand_aside(true)
  local ok
  self:hold()
  ok, why = od:on_battle_start(id, duel.me, seats, false, nil, b.alike)
  if ok then
    ok, why = self.sync.start_duel(body,
      { challenger = duel.challenger, accepter = duel.accepter, block = duel.block, team_a = duel.raws.a })
  end
  if not ok then
    od:on_battle_end(true)
    self.battle:stand_back()
    self.lender.stand_aside(false)
    return false, why
  end
  self.on, self.mark, self.events, self.event_at = b, bytes.writer():u32(id):str(), {}, 1
  log(b, string.format("we fight %s for duel %08x, rules 0x%02x, bracket %d", b.name, duel.id, rules, duel.bracket))
  return true
end

-- The challenger's: the Start is made from the live save, played here, and goes to the room. A save that has changed since the
-- preview gives none.
function fight:begin(start)
  local duel = self.flow.duel
  self:hold()
  local id = self.battle:number()
  local body, why = self.sync.duel_prepare_start{ battle = id, rules = start.rules, challenger = start.challenger,
    accepter = start.accepter, block = start.block, team_a = duel.raws.a }
  local ok = body ~= nil
  if ok then ok, why = enter(self, duel, id, start.rules, body) end
  if not ok then
    ffxu.log("the duel does not start: " .. tostring(why))
    self.tell_player("The duel could not start: " .. tostring(why) .. ".")
    return false, why
  end
  self:post(self.room:relay(fight.CHANNEL, OTHERS, 0, body))
  return true
end

-- Do we wait for a long message of this player's: the duel's Start, or a Reel once it is there? (main.lua asks, before it looks at
-- one a second time.)
function fight:due(from, size)
  if not self.open or not self.ids[from] then return false end
  if size <= SHORT then return self.mark ~= nil end
  local duel = not self.mark and not self.on and self.flow.duel
  return duel and duel.mine == "b" and from == duel.challenger or false
end

-- That message as it comes, looked at once, for a look costs by the length: true when it is the duel's.
function fight:take_long(from, body)
  if #body <= SHORT then return self:take(from, body) ~= false end
  local b0, b1, b2, b3, l0, l1, l2, l3 = body:unicode(BATTLE, LABEL + 3)
  if l0 + l1 * 0x100 + l2 * 0x10000 + l3 * 0x1000000 ~= Duels.STAGE_LABEL then return false end
  self.mark = string.char(b0, b1, b2, b3)
  self.box:put(from, body, self)
  return true
end

-- The one word of the other player's that there is no fight without: the accepter's Ready, the challenger's Go. Once it is heard
-- through their flood too, and kept where too much of theirs waits already. Else who floods before Go would only hold the duel
-- up, or fight on alone when the Go was theirs.
local function awaited(self, body)
  if self.let_in or #body ~= SMALL then return false end
  local duel, b = self.flow.duel, self.on
  if not duel or b and b.go or body:unicode(HEAD + 1) ~= (duel.mine == "a" and READY or GO) then return false end
  self.let_in = true
  return true
end

-- A short message of one of the two as it comes (room:route): false when it is none of the duel's, else what it took besides.
function fight:take(from, body)
  if not self.mark or #body > SHORT or body:sub(BATTLE, BATTLE + 3) ~= self.mark then return false end
  local must = false
  if from ~= self.room.me then
    must = awaited(self, body)
    if not self.deaf then
      local now = ffxu.clock.ms()
      if now - self.count_ms >= WINDOW_MS then self.count_ms, self.counted = now, 0 end
      self.counted = self.counted + 1
      self.deaf = self.counted > SAID -- (tick() says so)
    end
    if self.deaf and not must then return fight.LOOK end
  end
  self.box:put(from, body, self, must)
  return fight.LOOK
end

-- The accepter's: the Start is read in one frame and played in the next. It has to be the duel that both agreed on: lib/duels.lua
-- compares the opponent block, and FFXU all the rest, the teams in the save and the seats too.
local function read_start(self)
  local start = self.start
  if start.fresh then start.fresh = false return end -- (what else came in its frame has had the work of that)
  if start.read == nil then
    local s, why = self.sync.read_start(start.body)
    start.read, start.why = s or false, why
    return
  end
  local s, duel = start.read, self.flow.duel
  self.start = nil
  local rules = s and s.rules or Duels.RULE
  local block, reason = self.flow:takes_start(start.from, rules, s and s.label == Duels.STAGE_LABEL and s.opponent or nil)
  local why = start.why or "it is not what was agreed"
  if block then
    local ok
    ok, why = enter(self, duel, start.id, rules, start.body)
    if ok then return end
    reason = Duels.DROP_REFUSED
    self.flow:on_dropped(self.room.me, reason)
  end
  reason = reason or Duels.DROP_REFUSED
  ffxu.log(string.format("the duel's Start %08x is not played here (%d): %s", start.id, reason, tostring(why)))
  self.room:route(fight.CHANNEL, SHORT, self.taker, self.ids) -- (it was closed with the duel, and this is still to be said)
  self:tell(EVERYONE, { kind = "dropped", battle = start.id, reason = reason, detail = 0 })
  self:quiet()
end

-- ---- what comes ----------------------------------------------------------------------------------------------------------

local function key(turn, actor) return turn * 32 + actor end

-- Gives the game a command of the other player's: it uses each at its turn.
local function play(self, b, m)
  local ok, why = self.sync.command(m.turn, m.actor, m.block, m.gil)
  if not ok then return log(b, "a command for turn " .. m.turn .. " was not taken: " .. tostring(why)) end
  local wait = b.wait
  if wait and wait.turn == m.turn and wait.actor == m.actor then
    b.wait = nil
    self.host:duel_changed()
  else
    local k = key(m.turn, m.actor)
    b.given[k] = (b.given[k] or 0) + 1
  end
end

local hear = {}

function hear.ready(_, b, from) if from == b.other then b.ready = true end end

-- The line both games judge by: what came before it calls the duel off, what comes after it loses the fight.
function hear.go(self, b, from)
  if b.go or not self.flow:on_go(from) then return end
  b.go = true
  local limit = (self.room:known() or self.room:settings()).values.turn_timeout_s * 1000
  b.limit, b.timer = limit, Turns.timer(limit)
  local ok, why = self.sync.go(b.id)
  log(b, ok and "Go" or "Go, but " .. tostring(why))
  self.host:duel_changed()
end

function hear.command(self, b, from, m)
  if from ~= b.other or not b.go or m.turn < b.turn or m.turn > b.turn + AHEAD or b.seats:whose(m.actor) ~= from then return end
  if b.loaded and m.turn <= b.turn + NEAR then return play(self, b, m) end
  if b.kept >= MOST_HELD then return end
  local of = b.held[m.turn] or {}
  b.held[m.turn], of[#of + 1], b.kept = of, m, b.kept + 1
end

function hear.score(self, b, from, m) if from == b.other and b.go then self.overdrives:on_wire(from, m.body) end end

function hear.hash(self, b, from, m)
  if from ~= b.other or not b.ledger:theirs(from, m.turn, m.hash) then return end
  self:split(b)
end

function hear.dropped(self, b, from, m)
  log(b, "Dropped " .. m.reason .. " of player " .. from)
  if not b.decided then b.by = { from = from, reason = m.reason } end
  self.sync.duel_dropped(from, m.reason)
end

-- A message of the duel's battle, or its Start, in the relay's order with all of the room (lib/extras.lua's box). True after a
-- Start: what is behind it is of the battle that it begins, so that waits (reading).
function fight:on_wire(from, payload)
  local b = self.on
  if not b then
    if #payload > SHORT - HEAD and self:waits(from) then
      self.start = { from = from, body = payload, id = bytes.reader(payload:sub(2, 5)):u32(), fresh = true }
    end
    return self.start ~= nil
  end
  self.flow:heard(from)
  local m = Proto.decode(payload)
  if m and hear[m.kind] and m.battle == b.id then hear[m.kind](self, b, from, m) end
end

-- Is the Start being read? Then nothing else is.
function fight:reading() return self.start ~= nil end

-- (as due(), once the Start is on its way through the box)
function fight:waits(from)
  local duel = self.flow.duel
  return self.mark ~= nil and self.start == nil and duel ~= nil and duel.phase == "armed" and from == duel.challenger
end

-- A member left the room: the other player has lost the fight, or there is none. FFXU says which, or that it was decided just
-- before that; so lib/duels.lua hears of it with that word.
function fight:on_left(id)
  local b = self.on
  if not b or id ~= b.other or b.decided then return self.flow:on_left(id) end
  b.left = true
  if self.sync.duel_left(id) == true then b.by = { from = id, left = true } end
end

-- ---- the game's events ---------------------------------------------------------------------------------------------------

-- The games are not the same any more. Nothing mends that: it is said once, and played on.
function fight:split(b)
  b.ledger.news = {}
  local at = b.ledger.split
  if not at or b.split then return end
  b.split = at.turn
  log(b, "DESYNC at turn " .. at.turn .. " with " .. b.name)
  self.tell_player("Out of step since turn " .. at.turn .. ": the two games no longer show the same duel.")
  self.host:duel_changed()
end

-- The time was up and the game went by the instinct: the other game is told, once.
local function tell_instinct(self, b)
  local forced = b.forced
  if not forced or forced.told then return end
  forced.told = true
  self.tell_player("Your time is up: your character acts on instinct.")
  self:tell(OTHERS, { kind = "command", battle = b.id, turn = forced.turn, actor = forced.actor, plain = true })
end

-- Commands that were kept for a turn that is near now.
local function sift(self, b)
  if not b.loaded then return end
  for turn, of in pairs(b.held) do
    if turn <= b.turn + NEAR then
      b.held[turn], b.kept = nil, b.kept - #of
      if turn >= b.turn then for _, m in ipairs(of) do play(self, b, m) end end
    end
  end
end

local event = {}

-- (FFXU knows now which battle the Overdrives are of)
function event.starting(self, b)
  b.taken = true
  self.overdrives:on_battle_start(b.id, b.duel.me, b.seats, false, nil, b.alike)
end

function event.loaded(self, b)
  b.loaded = true
  log(b, "loaded")
  self:tell(OTHERS, { kind = "ready", battle = b.id })
  sift(self, b)
end

function event.menu(self, b, e)
  b.turn = math.max(b.turn, e.turn)
  local who, k = b.seats:whose(e.actor), key(e.turn, e.actor)
  if who ~= b.duel.me and b.given[k] then
    b.given[k] = b.given[k] > 1 and b.given[k] - 1 or nil
    return
  end
  b.wait = { turn = e.turn, actor = e.actor, point = e.point, mine = who == b.duel.me, since = b.ms }
  if b.wait.mine then b.timer:open(e.turn, e.actor, b.ms, e.point) end
end

-- Our player has chosen.
event["local"] = function(self, b, e)
  if b.seats:whose(e.actor) ~= b.duel.me then return log(b, "a turn was played here that was not ours") end
  local forced = b.forced
  if forced and forced.turn == e.turn and forced.actor == e.actor and forced.point == e.point then
    b.forced = nil
    if forced.told then
      -- (the other game has the instinct already, and plays that)
      if e.block ~= Proto.instinct(e.actor) then log(b, "our choice came as the time ran out: the games part") end
      return
    end
  end
  tell_instinct(self, b) -- (the one of the menu point before this)
  b.timer:chosen(e.actor)
  b.wait = nil
  self:tell(OTHERS, { kind = "command", battle = b.id, turn = e.turn, actor = e.actor, block = e.block, gil = e.gil or 0 })
end

function event.turn(self, b, e)
  tell_instinct(self, b)
  b.turn, b.wait, b.forced = e.turn, nil, nil
  b.timer:next(e.turn)
  for k in pairs(b.given) do if k < e.turn * 32 then b.given[k] = nil end end
  self:tell(OTHERS, { kind = "hash", battle = b.id, turn = e.turn, hash = e.hash })
  if b.ledger:mine(e.turn, e.hash) then self:split(b) end
  sift(self, b)
end

function event.unfit(_, b, e)
  log(b, "the command for turn " .. tostring(e.turn) .. " could not be played: " .. tostring(e.why))
end

-- How the duel ends, said once: with the deciding blow, or when one of the two is out. The battle itself goes on to its end.
function event.duel(self, b, e)
  if b.decided then return end
  local duel, flow = b.duel, self.flow
  b.decided, b.decided_ms, b.result = true, ffxu.clock.ms(), e.result
  b.winner = e.winner == "a" and duel.challenger or e.winner == "b" and duel.accepter or nil
  tell_instinct(self, b)
  b.wait = nil
  b.timer:stop()
  log(b, "decided on turn " .. tostring(e.turn) .. ": " .. tostring(e.result))
  if e.tell then self:drop(b.loaded and Duels.DROP_LEFT or Duels.DROP_NO_LOAD, 0) end
  local by = b.by or {}
  if flow.duel == duel then
    flow:finish(b.winner, { result = e.result, by = by.from or e.tell and duel.me or nil, left = by.left, drop = by.reason })
  end
  if b.left then flow:on_left(b.other) end
end

-- (its save is no news to anybody: nothing is won or lost, and nothing compared)
function event.ended(self, b, e)
  b.ended = true
  local l = b.ledger
  log(b, string.format("over (%s) after %d turns, %d hashes compared, %d equal",
    tostring(e.result), b.turn, l.compared, l.equal))
  self.overdrives:on_battle_end(true)
end

function event.restored(_, b, e) log(b, "our own save is back (" .. tostring(e.exit) .. ")") end

function event.fault(self, b, e)
  b.ended = true
  log(b, "shared no more: " .. tostring(e.why))
  self.overdrives:on_battle_end(true)
  if b.decided then return end
  local s = self.sync.duel_state() or {}
  event.duel(self, b, { result = s.result or "called_off", winner = s.winner, turn = b.turn, tell = true })
end

-- ---- the ways out --------------------------------------------------------------------------------------------------------

-- Our player is out of the duel: lost after Go, called off before it. FFXU tells it as any end.
function fight:give_up()
  local b = self.on
  if not b or b.decided or b.given_up then return false, "The duel is over." end
  local ok, why = self.sync.duel_forfeit()
  b.given_up = ok == true
  if not ok then log(b, "not given up: " .. tostring(why)) end
  return ok, why
end

-- Before a LeaveRoom, and when the room is gone.
function fight:leave()
  self:give_up()
  for _ = 1, #self.out do self:send() end -- (the LeaveRoom may go out from now on)
end
function fight:room_gone()
  self.out = {}
  self:give_up()
  self:quiet()
end

-- The duel is decided here and not over yet: we stay in the room so long.
function fight:lingers()
  local b = self.on
  return b ~= nil and b.decided == true and not b.ended and ffxu.clock.ms() - b.decided_ms < STAY_MS
end

-- ---- a frame -------------------------------------------------------------------------------------------------------------

-- What a frame has to leave for tick().
function fight:needs() return self.start and fight.STARTING or self.on and fight.TICK or 0 end

-- The whole seconds left to whoever's turn it is, or nil: no limit, or nobody is waited for.
function fight:seconds()
  local b = self.on
  local wait = b and b.wait
  if not wait or b.limit == 0 then return nil end
  local left = wait.mine and b.timer:left(b.ms) or not wait.mine and b.limit - (b.ms - wait.since)
  return left and math.max(0, math.ceil(left / 1000)) or nil
end

-- Does the battle still run? Once it does not, is our player's own save back, and FFXU armed as it was? Then the others of this
-- mod go on. (Twice in a row, for between two of FFXU's steps it may look so. And a duel that ended without an event, since the
-- player has switched the network mods off, ends here too.)
local function look_home(self, b, now)
  if now < self.look_ms then return end
  self.look_ms = now + LOOK_MS
  local s = self.sync.status()
  if s.owner == ffxu.id and (s.borrowed or s.phase ~= "armed" and s.phase ~= "off") then b.calm = 0 return end
  b.calm = (b.calm or 0) + 1
  if b.calm < 2 then return end
  if not b.ended then return event.fault(self, b, { why = "FFXU shares no battle any more" }) end
  self:home(b)
end

-- All is as it was before the duel. What FFXU has told already of a battle after it is for lib/battle.lua.
function fight:home(b)
  log(b, "home again")
  local events, at = self.events, self.event_at
  self.on, self.events, self.event_at = nil, {}, 1
  self:quiet()
  self.battle:stand_back(events, at)
  self.lender.stand_aside(false)
  self:let_go()
  self.host:duel_changed("home", b)
end

-- Sends what waits, in its order. A Start is dear to send and has a frame of its own.
function fight:send()
  local out = self.out
  for _ = 1, SENDS do
    local message = out[1]
    if not message or not self.host.say(message) then return end
    table.remove(out, 1)
    if #message.payload > SHORT then return end
  end
end

-- Once a frame, after its messages were read, also while we leave the room and out of it.
function fight:tick()
  if self.start then return read_start(self) end
  local b, now = self.on, ffxu.clock.ms()
  if self.out[1] and not self.room.code then self.out = {} end
  if not b or self.out[1] and #self.out[1].payload > SHORT then return self:send() end
  local up, other = self.host.deps.up(), self.room.members and self.room.members[b.other]
  b.ms = b.clock:tick(now, not up, other and (other.link == 1 or other.link == 2) and { b.other } or {})
  -- (nobody is silent while a link is down: the relay itself says when it stays so)
  if not up or other and other.link >= 2 then self.flow:heard(b.other) end
  if self.deaf and b.go and not b.reported and not b.decided then
    b.reported = true
    log(b, b.name .. " sends too much on the battle channel")
    self:drop(Duels.DROP_SILENT, 0)
  end
  if not self.events[self.event_at] then self.events, self.event_at = self.sync.poll(8), 1 end
  for _ = 1, EVENTS do
    local e = self.events[self.event_at]
    if not e then break end
    if b.ended and e.kind == "starting" then return self:home(b) end
    self.event_at = self.event_at + 1
    if event[e.kind] and (e.battle == b.id or e.battle == 0 or e.kind == "restored") then
      event[e.kind](self, b, e)
      self.host:duel_changed()
    end
  end
  local od = self.overdrives
  if not b.ended then od:tick(od.A_FRAME) end
  if od.off and not b.ended and not b.given_up and not b.decided then
    -- (our game plays theirs from here on, and they would wait for ours)
    self.tell_player("You are out of the duel: its Overdrives are not shared any more.")
    self:give_up()
  end
  local up_now = not b.decided and od.waiting_for_overdrive
  b.score_ms = up_now and up_now.remote and (b.score_ms or b.ms) or nil
  if b.score_ms and b.ms - b.score_ms >= SCORE_MS and not b.reported then
    b.reported = true
    log(b, "no result came for an Overdrive of " .. b.name .. "'s")
    self:drop(Duels.DROP_SILENT, 0)
  end
  if b.go and not b.decided then
    local turn, actor = b.timer:due(b.ms)
    if turn then
      local point = b.wait and b.wait.point
      if self.sync.plain(turn, actor, point and { own = true, point = point } or OWN) then
        b.forced, b.wait = { turn = turn, actor = actor, point = point, at = now }, nil
      end
    elseif b.forced and now - b.forced.at >= HEAR_MS and not self.events[self.event_at] then tell_instinct(self, b) end
  elseif b.loaded and b.ready and not b.go_sent and b.duel.mine == "a" and not b.decided and not b.given_up
    and self.flow.duel == b.duel and now - b.duel.since < GO_BEFORE_MS then
    b.go_sent = true
    self:tell(EVERYONE, { kind = "go", battle = b.id })
  end
  self:send()
  if not self.events[self.event_at] then look_home(self, b, now) end
end

return fight
