-- The parts of the mod that stand beside the core, each with a frame handler (and so a budget) of its own: visible fiends and
-- Hunt (lib/fiends.lua, lib/hunt.lua), blitzball duels (lib/blitz.lua), duels (lib/duels.lua, their battle lib/duel_fight.lua,
-- their windows lib/duel_ui.lua), and the scene mirror with Possess (lib/scene_mirror.lua, lib/possess.lua). This file joins
-- them to the room and to FFXU's calls. main.lua makes it, tells it the room's events and asks it before a LeaveRoom.
--
-- A handler loads its library in its first call, long before a room can be joined: loading the mod is one call with one
-- budget too. What the core tells is only noted here and done in the handler, which comes after the core's in the same frame.
local Pose = require("lib.pose")
local extras = {}
extras.__index = extras
extras.PRICES = {} -- (for the tests, which hold each to what it really takes; ROUTED is main.lua's)

-- Steps. What Hunt may take beside the fiends; what the two kinds of duels may, their reading included; the scenes.
local HUNT, DUELS, BLITZ, SCENES = 6000, 16500, 17000, 17000
-- What a duels' tick is given of that, and while their battle is on; to hand over a message (every 8 bytes of it are one more),
-- and to say who left.
local DUELS_TICK, FIGHT_TICK, HANDING, PARTING = 6000, 1500, 230, 400
-- To pass on a member's pose; to move somebody a little on, that when they have somewhere else to go, and to pass over
-- somebody who stands; to look who is drawn as somebody else, and that a member.
local HEARING, GLIDING, TURNING, PASSING, SIFTING, SIFTING_EACH = 95, 325, 175, 85, 250, 85
for name, steps in pairs{ HANDING = HANDING, PARTING = PARTING, HEARING = HEARING, GLIDING = GLIDING, TURNING = TURNING,
  PASSING = PASSING, SIFTING = SIFTING, SIFTING_EACH = SIFTING_EACH, ROUTED = 350 } do extras.PRICES[name] = steps end
-- Can battles be begun here? Looked at this often (ms). Who was refused the battle does not say so for BARRED_MS.
local LOOK_MS, BARRED_MS = 1000, 30000
-- How long somebody takes from one pose to the next at least and at most (ms), and what is a jump (units).
local QUICKEST, SLOWEST, JUMP = 16, 250, 60
local MOST_FRAME, TURN = 1000000, 2 * math.pi
local TAKEN = 2
local band, bor = bit32.band, bit32.bor

-- Our keys, each with those tried in this order: free in FFXU, and no other part of the mod asks for them (chat: / L N B;
-- marks: , 9 ; 0; follow: F10 8 7 6; the window: . 6 numpad /).
local KEYS = {
  walk_as = { "Multiplayer: walk as somebody near you, or as yourself again", { "Y", "Equals" } },
  carry = { "Multiplayer: the fiends you bring as the hunter", { "Quote", "Delete" } },
}

-- ---- who may begin a battle ----------------------------------------------------------------------------------------------

-- The battle in a room that shares none (Wander): lent while fiends walk, and no longer, since auto-battle mods step aside for
-- as long as it is armed. Armed as "guest" a battle that is begun is this player's alone. Lending again asks whether it still is
-- ours.
-- can(): was it not refused just now? refused(): why the game did not begin a battle after all, once, or nil.
-- hand_over(): another part of this mod holds it from now on, and gives it back itself.
-- stand_aside(on): a duel has it now (lib/duel_fight.lua), or no more. It gives it back too, unless holds() says that it is
-- still lent.
function extras.lender(sync)
  local held, barred_ms, aside = false, 0, false
  return {
    lend = function()
      if not (sync and sync.acquire) then return false, "this FFXU has no shared battles" end
      if aside then return held, "a duel is on" end
      if held then
        local now = sync.status()
        if now.owner == ffxu.id and now.role then return true end
      end
      local ok, why = sync.acquire()
      held = false
      if ok then
        ok, why = sync.arm("guest")
        held = ok == true
        if not ok then sync.release() end
      end
      if not ok then barred_ms = ffxu.clock.ms() + BARRED_MS return false, why end
      return true
    end,
    give_back = function()
      if held and not aside then sync.release() end
      held = false
    end,
    can = function() return ffxu.clock.ms() >= barred_ms end,
    refused = function()
      for _, e in ipairs(held and not aside and sync.poll(4) or {}) do if e.kind == "refused" then return e.why end end
    end,
    hand_over = function() held = false end,
    stand_aside = function(on) aside = on end,
    holds = function() return held end,
  }
end

-- ---- messages that are read in their order -------------------------------------------------------------------------------

-- What waits on the channel of the duels: every message counts, in the relay's order, and with who comes and goes. So each is
-- kept with its place among the core's messages and handed over once the core has read that far, A_FRAME a frame at most.
-- It never grows. Of the two of a match OURS may wait, of anybody else THEIRS, no long ones, and of so many SENDERS (a room
-- holds sixteen). What is over that is lost; when it was one of the two's the games may part, so then the match ends.
local A_FRAME, OURS, THEIRS, SENDERS = 64, 256, 8, 16
local box = {}
box.__index = box

-- two(id): is it a player of our match? short: the longest message anybody else has to say.
function box.new(host, short, two)
  local self = setmetatable({ room = host.room, came = host.deps.came, done = host.deps.read, short = short, two = two,
    lost = 0 }, box)
  self:clear()
  return self
end

function box:clear()
  self.from, self.body, self.at, self.whose, self.first, self.last = {}, {}, {}, {}, 1, 0
  self.waits, self.senders, self.left, self.burst, self.live = {}, 0, {}, false, math.huge
end

-- (room:route's take: nothing but this is done with it while messages are taken)
-- whose: the part it is for, when that is not the one read() is given: { on_wire, JUDGING: what one takes it }.
-- must: it is kept even when too many of its sender wait. (One a duel: lib/duel_fight.lua.)
function box:put(from, body, whose, must)
  if not self.room.code then return end
  local n, two = self.waits[from] or 0, self.two(from)
  if two and n >= OURS and not must or not two and (n >= THEIRS or #body > self.short or n == 0 and self.senders >= SENDERS) then
    self.lost, self.burst = self.lost + 1, self.burst or two and from
    return
  end
  if n == 0 then self.senders = self.senders + 1 end
  local i = self.last + 1
  self.last, self.waits[from] = i, n + 1
  self.from[i], self.body[i], self.at[i] = from, body, self.came()
  if whose then self.whose[i] = whose end
end

-- The core reads a member's MemberLeft now: what they sent before it goes first. And the ReplayDone: what came before it is
-- old, and none of it counts.
function box:leaves(id) self.left[#self.left + 1] = { id = id, at = self.done() } end
function box:ready() self.live = self.done() end

-- Hands over what can be, for `work` steps at most. part: the library's object. (leaver: who hears of those who left, for it.)
function box:read(part, work)
  local done = self.done()
  for _ = 1, A_FRAME do
    local i, left = self.first, self.left[1]
    local at = i <= self.last and self.at[i] or math.huge
    if left and at >= left.at then
      if work < PARTING then return end
      work = work - PARTING
      table.remove(self.left, 1)
      local who = self.leaver or part
      who:on_left(left.id)
    elseif at <= done then
      local from, body, to = self.from[i], self.body[i], self.whose[i] or part
      local price = HANDING + (to.JUDGING or 0) + #body / 8
      if work < price then return end
      work = work - price
      self.from[i], self.body[i], self.at[i], self.whose[i], self.first = nil, nil, nil, nil, i + 1
      local n = self.waits[from] - 1
      if n == 0 then self.waits[from], self.senders = nil, self.senders - 1 else self.waits[from] = n end
      -- (what is for another part may ask that nothing more is read now)
      if at >= self.live and to:on_wire(from, body:sub(28)) and to ~= part then return end -- (past the 27 bytes a Relayed has before its payload)
    else return end
  end
end

-- ---- people of the room that we move ---------------------------------------------------------------------------------------

-- API 69 puts a borrowed person where a pose says and leaves them there. Poses come fifteen times a second: so each goes from
-- where they are to the newest pose in the time that lay between the last two, a little for each update of the game. A motion's
-- frame and rounds are said until the game has surely taken them (TAKEN updates), and then no more: it goes on by itself.
-- go() only says where to: what the game is told all comes from tick(), which counts it.
local people = {}
people.__index = people

function people.new() return setmetatable({ by = {}, list = {}, turn = 0, pose = {} }, people) end

local function put(self, g)
  local to, pose, update = g.to, self.pose, ffxu.state.update
  g.put, g.first = update, g.first or update
  pose.x, pose.y, pose.z, pose.yaw = g.x, g.y, g.z, g.yaw
  pose.motion, pose.gait, pose.hidden, pose.clip_start, pose.clip_end = to.motion, to.gait, to.hidden, to.clip_start, to.clip_end
  pose.frame, pose.loops = nil, nil
  if update - g.first < TAKEN then
    pose.loops = to.loops
    if to.frame then pose.frame = math.min(to.frame + update - g.came, to.clip_end and to.clip_end - 1 or MOST_FRAME) end
  end
  return ffxu.field.pose_actor(g.slot, pose) == true
end

-- A new pose: { x, y, z, yaw, t, and what pose_actor takes besides }. False when they are not ours any more.
function people:go(slot, to)
  local g = self.by[slot]
  if not g then
    g = { slot = slot, i = #self.list + 1 }
    self.by[slot], self.list[g.i] = g, g
  end
  g.next, g.came, g.still = to, ffxu.state.update, false
  return not g.lost
end

-- They have somewhere else to go: from where they are now, or straight there when that is a jump, or nowhere yet.
local function turn_to(g, to, now)
  local before = g.to
  to.yaw = (to.yaw + math.pi) % TURN - math.pi -- (on the way to a facing of 4 pi it would be over what may be said)
  g.to, g.next, g.first, g.took = to, nil, nil, 0
  if not before then return end
  local dx, dy, dz = to.x - g.x, to.y - g.y, to.z - g.z
  if dx * dx + dy * dy + dz * dz > JUMP * JUMP then return end
  g.dx, g.dy, g.dz, g.turn = dx, dy, dz, (to.yaw - g.yaw + math.pi) % TURN - math.pi
  g.since, g.took = now, math.min(math.max(to.t - before.t, QUICKEST), SLOWEST)
end

function people:drop(slot)
  local g, list = self.by[slot], self.list
  if not g then return end
  local other = list[#list]
  list[g.i], other.i = other, g.i
  list[#list], self.by[slot] = nil, nil
end

-- Moves them on, as many as there is work for, in turns; once for an update of the game, which looks no more often.
function people:tick(work)
  local list, now, update = self.list, ffxu.clock.ms(), ffxu.state.update
  for _ = 1, #list do
    local g = list[self.turn % #list + 1]
    if g.still or g.lost or g.put == update and not g.next then work = work - PASSING
    else work = work - GLIDING - (g.next and TURNING or 0) end
    if work < 0 then return end
    self.turn = self.turn % #list + 1
    if not g.still and not g.lost and (g.next or g.put ~= update) then
      if g.next then turn_to(g, g.next, now) end
      local left, to = g.took > 0 and 1 - (now - g.since) / g.took or 0, g.to
      if left > 0 then g.x, g.y, g.z, g.yaw = to.x - g.dx * left, to.y - g.dy * left, to.z - g.dz * left, to.yaw - g.turn * left
      else g.x, g.y, g.z, g.yaw, g.still = to.x, to.y, to.z, to.yaw, g.first ~= nil and update - g.first >= TAKEN - 1 end
      g.lost = not put(self, g)
    end
  end
end

-- ---- the parts -----------------------------------------------------------------------------------------------------------

-- Each: make (its handler's first call), reset (another room, or none), leave (before the LeaveRoom), back (we stay after all),
-- tick (a frame in a room we stay in), idle (any other frame) and holds: is there something to say or give back before we go?
-- And lingers: has our leaving to wait, while all goes on as before?
local fiends, blitz, duels, scenes, cards = {}, {}, {}, {}, {}

-- Takes one of KEYS, once; when others have them all it is tried again in the next room.
local function bind(self, name)
  if self.bound[name] then return end
  for _, key in ipairs(KEYS[name][2]) do
    local ok, bound = ffxu.keys.bind(name, key, KEYS[name][1])
    if ok then self.bound[name] = bound or key return end
  end
end

-- Who is drawn as somebody else, and whose place is a secret, are others now.
function extras:sift()
  local hidden, secret, hunt = {}, {}, self.hunt
  for _, id in ipairs(hunt.hunter and self.room.order or {}) do
    hidden[id], secret[id] = hunt:hides(id) or nil, hunt:secret(id) or nil
  end
  for _, npc in pairs(self.possess and self.possess.npcs or {}) do if npc.id then hidden[npc.id] = true end end
  self.unsifted = false
  self.avatars:apart(hidden, secret)
end

function fiends.make(self)
  local Fiends, Hunt = require("lib.fiends"), require("lib.hunt")
  local deps, sync, mine = self.deps, ffxu.battle_sync, self.deps.quiet:share("fiends")
  local battle = deps.battle or extras.lender(sync)
  -- No random battles only while a touch can begin one: so the battle is lent first, and given back last.
  local function set(on)
    if on then
      local ok, why = mine.set(true)
      battle.give_back()
      return ok, why
    end
    local ok, why = battle.lend()
    if ok then ok, why = mine.set(false) end
    if not ok then
      mine.set(true)
      battle.give_back()
    end
    return ok, why
  end
  local function begin(label, strike)
    local ok, why = battle.lend()
    if not ok then return false, why end
    return sync.begin(label, strike)
  end
  local function pose(id) return self.avatars.last[id] end
  self.battle = battle
  self.fiends = Fiends.new{ room = self.room, send = self.say, pose = pose,
    own = function() return (select(2, self:claims())) end,
    api = { encounters = mine and setmetatable({ set = set }, { __index = mine }),
      battle_sync = sync and { begin = sync.begin and begin },
      field = ffxu.field, world = ffxu.world, map_markers = ffxu.map_markers } }
  self.hunt = Hunt.new{ room = self.room, send = self.say, pose = pose, fiends = self.fiends,
    pin = function(id) self.pinning = id end }
  self.fiends_work = Fiends.WORK
  self.room:route(Fiends.CHANNEL, Fiends.MOST, function(from, body) self.fiends:offer(from, body) end)
  fiends.look(self, ffxu.clock.ms())
end

-- Can this game do its part where fiends walk? All that it takes must be there, and nothing in the way of a battle: changed
-- game files or Supercharge (`conflict`; an auto-battle mod is none, it steps aside), another mod that has the battle, or that
-- it was refused.
function fiends.look(self, now)
  self.look_ms = now + LOOK_MS
  local field, able, battle = ffxu.field, self.fiends:caps2(), self.battle
  if able ~= 0 then
    local status = ffxu.battle_sync.status()
    if status.conflict or status.owner and status.owner ~= ffxu.id or battle.can and not battle.can()
      or ffxu.encounters.enabled() == nil then able = 0 end -- (nil: no game to ask)
  end
  self.sees = field.figure and field.floor_nearest and field.floor_step and able or 0
end

function fiends.reset(self)
  self.news, self.parted, self.arrived, self.pinning = false, {}, false, nil
  for _, part in ipairs{ self.hunt, self.fiends } do
    part:event("joined")
    part:start()
  end
  self:sift()
end

function fiends.leave(self)
  self.hunt:stop()
  self.fiends:stop()
end

function fiends.back(self)
  self.hunt:start()
  self.fiends:start()
end

function fiends.holds(self)
  local f = self.fiends
  return f.on or f.quiet or f.owes ~= nil or f.shown > 0 or self.hunt.ghost ~= nil
end

-- (a game that did not take its random battles back is asked again)
function fiends.idle(self) if self.fiends.quiet then self.fiends:tick(ffxu.clock.ms(), ffxu.state, 0) end end

-- The hunter goes into the room's settings, all else in them stays. (A frame of its own: they may be 4 KiB.)
local function pin(self)
  local room, id = self.room, self.pinning
  self.pinning = nil
  if not room:is_host() then return end
  local text = room.write_settings(room:settings(), { fiend_master = id }, room.encode)
  if text then self.say({ type = "UpdateRoom", mode = room.mode, settings = text }) end
end

function fiends.tick(self)
  local now, state, hunt, them, room = ffxu.clock.ms(), ffxu.state, self.hunt, self.fiends, self.room
  if self.pinning then return pin(self) end
  if self.news then
    for id in pairs(self.parted) do them:event("member_left", id) end
    them:event(self.arrived and "member_joined" or "member")
    self.news, self.parted, self.arrived = false, {}, false
  end
  if now >= self.look_ms then fiends.look(self, now) end
  hunt:tick(now, state, HUNT)
  them:tick(now, state, self.fiends_work)
  local why = them.touched and not them.fighting and self.battle.refused and self.battle.refused()
  if why then them:not_begun(why) end
  local prey = them.rules and them.rules.minimap_prey
  if hunt.hunter ~= self.hunter or hunt.hunter and (self.prey ~= prey or self.sifted ~= room.version) then
    self.hunter, self.prey, self.sifted, self.unsifted = hunt.hunter, prey, room.version, true
  end
  if self.unsifted then self:sift() end
  if hunt.hunter == room.me and hunt.hunter then bind(self, "carry") end
end

-- Blitzball duels wait for FFXU: without the game's side (deps.blitz) nothing is loaded, their channel stays among those the
-- room drops, and nothing is claimed. So nobody is offered one, and who asks all the same sees their challenge time out, as
-- before there was any of this. So it is with duels for as long as this game can fight none (no game runs, say).
local function member_caps(self, id, which)
  if id == self.room.me then
    local caps, caps2 = self:claims()
    return which == "caps" and caps or caps2
  end
  local p = self.avatars.last[id]
  return p and p[which]
end

function duels.make(self)
  local game, side, fight = self.deps.duels, self.deps.fights, nil
  if not game then
    if not (side and side.sync and side.sync.duel_supported) then return end
    fight = require("lib.duel_fight").new(self, side)
    game = fight:side()
  end
  local Duels, room = require("lib.duels"), self.room
  self.duels = Duels.new(setmetatable({ room = room, clock = ffxu.clock.ms, duels_supported = false,
    relay = function(...) return self.say(room:relay(...)) end, caps = function(id) return member_caps(self, id, "caps") end,
    state = function(id) local p = self.avatars.last[id] return p and p.state end,
  }, { __index = game }))
  self.duel_box = box.new(self, 27 + Duels.SHORT, function(id)
    local duel = self.duels.duel or fight and fight.on and fight.on.duel
    return duel ~= nil and (id == duel.other or id == duel.me)
  end)
  self.duel_channel, self.duel_long = Duels.CHANNEL, 27 + Duels.LONGEST
  self.duel_take = function(from, body) self.duel_box:put(from, body) end
  if fight then
    self.duel_fight, self.duel_box.leaver = fight, fight
    fight.flow, fight.box, fight.taker = self.duels, self.duel_box, function(from, body) return fight:take(from, body) end
    self.duels.duels_off = ffxu.store.duels_off == true
  end
  duels.look(self, ffxu.clock.ms())
  duels.claim(self)
end

-- What our Pose claims of duels. One is fought by both parity rules (0x02, 0x04), which our game knows: the other player's asks
-- whether we do.
function duels.claim(self)
  local own = self.duels:caps()
  self.duel_caps = own ~= 0 and self.duel_fight and bor(own, 6) or own
end

-- The player took duels or stopped taking them. The Pose's caps are this frame's claim, and the sender's keep-alive
-- would hold the old byte for up to a second: the next tick says the new one.
function extras:duels_switched()
  if self.duels then duels.claim(self) end
  Pose.soon()
end

-- Can this game fight a duel now? Only then is the channel heard, and our Pose says so.
function duels.look(self, now)
  if now < (self.duel_look_ms or 0) then return end
  self.duel_look_ms = now + LOOK_MS
  local fight, part = self.duel_fight, self.duels
  local able = not fight or part.duel ~= nil or fight.on ~= nil or fight:supported()
  if able == part.deps.duels_supported then return end
  part.deps.duels_supported = able
  self.room:route(self.duel_channel, able and self.duel_long or 0, able and self.duel_take or nil)
end

function blitz.make(self)
  local game = self.deps.blitz
  if not game then return end
  local Blitz, room = require("lib.blitz"), self.room
  self.blitz = Blitz.new(setmetatable({ room = room, clock_ms = ffxu.clock.ms, blitz_supported = true,
    send = function(...) return self.say(room:relay(...)) end, caps2 = function(id) return member_caps(self, id, "caps2") end,
  }, { __index = game }))
  self.blitz_channel, self.blitz_least = Blitz.CHANNEL, Blitz.TICK_STEPS
  self.blitz_short, self.blitz_long = 27 + Blitz.SHORT, 27 + Blitz.LONGEST
  self.blitz_box = box.new(self, self.blitz_short, function(id)
    local match = self.blitz.match
    return match ~= nil and (id == match.other or id == match.me)
  end)
  self.blitz_take = function(from, body) self.blitz_box:put(from, body) end
  self.blitz_most = self.blitz_short
  room:route(Blitz.CHANNEL, self.blitz_most, self.blitz_take)
end

-- The match cannot go on: something that one of the two said is lost.
local function burst(b, part)
  b:clear()
  part:leave()
  ffxu.log("too much came of a duel at once: it is called off")
end

function duels.tick(self)
  local part, b, fight = self.duels, self.duel_box, self.duel_fight
  if not part then return end
  duels.look(self, ffxu.clock.ms())
  duels.claim(self)
  if b.burst then
    if fight and fight:burst(b.burst) then b.burst = false else burst(b, part) end
  end
  local needs = fight and fight:needs() or 0
  if not self.room.replaying and not (fight and fight:reading()) then
    b:read(part, DUELS - (fight and fight.on and FIGHT_TICK or DUELS_TICK) - needs)
  end
  -- (whatever comes of the other player says that they are there: their poses do all the time)
  local duel = part.duel
  local p = duel and self.avatars.last[duel.other]
  if p and p ~= self.duel_pose then part:heard(duel.other) end
  self.duel_pose = p
  part:tick()
  if fight then fight:tick() end
end

-- (a battle we are out of goes on to its end, whatever room we are in)
function duels.idle(self) if self.duel_fight then self.duel_fight:tick() end end
function duels.lingers(self) return self.duel_fight ~= nil and self.duel_fight:lingers() end

-- Something of the duel is another now, for its windows; event and what: lib/duels.lua's, and "home" when all is over.
function extras:duel_changed(event, what) if self.duel_ui then self.duel_ui:changed(event, what) end end

-- The windows of the duels have a handler, and so a budget, of their own.
function cards.make(self)
  if self.duel_fight then self.duel_ui = require("lib.duel_ui").new(self, self.deps.fights) end
end
function cards.tick(self) if self.duel_ui then self.duel_ui:tick(ffxu.clock.ms()) end end
cards.idle = cards.tick
function cards.reset() end
function cards.leave() end
function cards.holds() return false end

-- A Start is longer than anything else a room says, up to 32 KiB, and to see on which channel something so long is costs by its
-- length. So the channel takes long ones only while the one of our match is still to come.
function blitz.tick(self)
  local part, b = self.blitz, self.blitz_box
  if not part then return end
  if b.burst then burst(b, part) end
  if not self.room.replaying then b:read(part, BLITZ - math.max(part:due(), self.blitz_least)) end
  part:tick(true)
  local match = part.match
  local comes = match and (match.phase == "preview" or match.phase == "armed") and not match.arrived
    and not (match.start and match.me ~= match.challenger) -- (the challenger's own has to come back)
  local most = comes and self.blitz_long or self.blitz_short
  if most ~= self.blitz_most then
    self.blitz_most = most
    self.room:route(self.blitz_channel, most, self.blitz_take)
  end
end

function duels.reset(self)
  if self.duels then self.duels:reset() end
  if self.duel_fight then self.duel_fight:room_gone() end
end
function blitz.reset(self) if self.blitz then self.blitz:reset() end end
function duels.leave(self)
  if self.duels then self.duels:leave() end
  if self.duel_fight then self.duel_fight:leave() end
end
function blitz.leave(self) if self.blitz then self.blitz:leave() end end
function duels.holds(self) return self.duels ~= nil and self.duels.duel ~= nil or duels.lingers(self) end
function blitz.holds(self) return self.blitz ~= nil and self.blitz.match ~= nil end

-- Makes a row of a scene one that API 69 takes. Another client may send any numbers, and a refusal looks as if they were not
-- ours any more: a frame is cut to what is allowed, a part of a motion without a length left out. (In the row itself, which
-- nobody reads after this: a table more for each costs what lib/scene_mirror.lua does not count.)
local function fit(row)
  local first, last = row.clip_start, row.clip_end
  if not row.clip or first >= last or last > MOST_FRAME or row.loops < 0 then
    row.clip_start, row.clip_end, row.loops = nil, nil, nil
  end
  local frame = row.frame
  if frame < 0 then row.frame = 0 elseif frame > MOST_FRAME then row.frame = MOST_FRAME end
  return row
end

function scenes.make(self)
  local Mirror, Possess = require("lib.scene_mirror"), require("lib.possess")
  local room, field, them = self.room, ffxu.field, people.new()
  self.people = them
  local function release(slot)
    them:drop(slot)
    field.release_actor(slot)
  end
  self.mirror = Mirror.new(room, {
    actors = field.actors, clock_ms = ffxu.clock.ms, send = self.say, release = release,
    borrow = function(slot, key) return not self.possess:has(slot) and field.borrow_actor(slot, key) == true end,
    pose = function(slot, row) return them:go(slot, fit(row)) end,
    lead = function(id, row) self.avatars:lead(id, row) end,
  })
  self.possess = Possess.new(room, {
    actors = field.actors, clock_ms = ffxu.clock.ms, release_npc = release,
    borrow_npc = function(slot, key) return field.borrow_actor(slot, key) == true end,
    pose_npc = function(slot, p)
      local gait = p.gait >= 0 and p.gait or math.min(p.speed / 1.5, 200)
      -- (our own person goes where we are now, the others' where their poses lead)
      if p.t then return them:go(slot, { x = p.x, y = p.y, z = p.z, yaw = p.facing, gait = gait, t = p.t }) end
      return field.pose_actor(slot, { x = p.x, y = p.y, z = p.z, yaw = p.facing, gait = gait }) == true
    end,
    set_leader_hidden = function(on) return field.set_leader_hidden(on) == true end,
    taken = function(slot) return self.mirror:has(slot) end,
    changed = function()
      self.unsifted = true
      local why = self.walks and not self.possess.walk and self.possess.why
      self.walks = self.possess.walk ~= nil
      if why then ffxu.ui.toast("Multiplayer: you are yourself again. " .. why) end
    end,
  })
  self.heard = {}
  room:open(Mirror.CHANNEL, Mirror.KIND, Mirror.MOST)
end

function scenes.reset(self)
  -- (the end of a scene is for the room that saw it, and that one is gone)
  self.mirror.told, self.gone, self.heard, self.pressed = nil, {}, {}, false
  self.mirror:reset()
  self.possess:reset()
end

function scenes.leave(self)
  self.heard = {}
  self.mirror:reset()
  self.possess:reset()
end

function scenes.holds(self)
  local m, p = self.mirror, self.possess
  return m.told or m.owed ~= nil or m.lead ~= nil or next(m.borrowed) ~= nil or p.walk ~= nil or next(p.npcs) ~= nil
end

-- (a game that did not show our character again is asked again)
function scenes.idle(self) if self.possess.hidden and not self.possess.walk then self.possess:tick(ffxu.state, 0) end end

function scenes.tick(self)
  local mirror, possess, state, last, heard = self.mirror, self.possess, ffxu.state, self.avatars.last, self.heard
  if self.pressed then self.pressed = false return end -- (a press looked at the whole room already)
  local work = SCENES
  if next(self.gone) then
    for id in pairs(self.gone) do
      heard[id] = nil
      mirror:drop(id)
      possess:drop(id)
    end
    self.gone = {}
  end
  for id, p in pairs(last) do
    if heard[id] ~= p then
      heard[id], work = p, work - HEARING
      possess:heard(id, p)
    end
  end
  work = work - possess:tick(state, possess.WORK) - mirror:tick(state, mirror.WORK)
  if self.unsifted and self.hunt then
    work = work - SIFTING - SIFTING_EACH * self.room:count()
    self:sift()
  end
  self.people:tick(work)
  if self.live then bind(self, "walk_as") end
end

-- ---- what main.lua calls ---------------------------------------------------------------------------------------------------

-- deps:
--   room, send(message), avatars (lib/avatars.lua), quiet (lib/quiet.lua: the one owner of ffxu.encounters.set).
--   stays(): are we in this room to stay? False from the moment we want to leave, and in one this version does not play.
--   up(): does the link work now? While it does not, nothing is sent: it would be old when it arrives.
--   came(), read(): how many messages the core has queued so far, and how many of those it has read; both only go up while a
--     room lasts.
-- And what may be missing:
--   claims(): caps and caps2 of the rest of the mod, for our Pose.
--   battle: { lend(), give_back(), can(), refused() }, whoever holds ffxu.battle_sync in a mod that shares battles. lend():
--     true once a battle_sync.begin may be called (acquired, and armed with whatever role the room gives us: "guest" where
--     everybody fights alone), else false and why. It is asked before every begin and every two seconds while fiends walk, so
--     it costs little when all is as it was. give_back(): no fiends walk any more. The other two may be missing. can():
--     false while it is known that lend() would be refused; then we do not tell the others that we can. refused(): why the
--     game did not begin the battle after all, or nil, asked each frame until it begins; whoever polls the battle's events
--     itself calls extras:refused(why) instead. Without `battle` it is extras.lender(ffxu.battle_sync).
--   fights: what lib/duel_fight.lua and lib/duel_ui.lua need for duels: sync (ffxu.battle_sync), overdrives, battle
--     (lib/battle.lua's), lender (extras.lender's), say(text) to the player, shown(): is the room's window open?
--   duels, blitz: the game's side of the two, as duels.new and blitz.new list it (all but room, the clock, what is sent, the
--     capabilities and `supported`). That of blitz no FFXU has yet; `duels` is for tests, in place of `fights`.
function extras.new(deps)
  local self = setmetatable({ deps = deps, room = deps.room, avatars = deps.avatars, bound = {}, sees = 0,
    -- what the core told since a handler looked: that the room is another, that somebody came, and who left
    news = false, arrived = false, parted = {}, gone = {} }, extras)
  self.say = function(message)
    if not message or not deps.up() then return false end
    return deps.send(message)
  end
  self.parts = { { of = fiends }, { of = blitz }, { of = duels }, { of = scenes }, { of = cards } }
  return self
end

local function run(self, part)
  local of = part.of
  if not part.made then
    part.made = true
    return of.make(self)
  end
  if part.stale then
    part.stale, part.parted = false, false
    of.reset(self)
  end
  if not self.room:joined() or not self.deps.stays() then
    if self.room:joined() and not part.parted and of.lingers and of.lingers(self) then return of.tick(self) end
    if self.room:joined() and not part.parted then
      part.parted = true
      of.leave(self)
    end
    if of.idle then of.idle(self) end
    return
  end
  if part.parted then
    part.parted = false
    if of.back then of.back(self) end
  end
  of.tick(self)
end

-- Registers the handlers, behind the core's.
function extras:start()
  for _, part in ipairs(self.parts) do ffxu.on("frame", function() run(self, part) end) end
  ffxu.on("battle_end", function(_, result) if self.fiends then self.fiends:battle_end(result) end end)
  ffxu.on("key", function(name) self:press(name) end)
end

-- What is noted of the room's events, by their names. (A flood of them is read eight a frame, in the core's own budget.)
local note = {}

function note.joined(self)
  for _, part in ipairs(self.parts) do part.stale = part.made end
  self.live = false
  if self.duel_box then self.duel_box:clear() end
  if self.blitz_box then self.blitz_box:clear() end
end
note.left = note.joined

function note.ready(self)
  self.live = true
  if self.duel_box then self.duel_box:ready() end
  if self.blitz_box then self.blitz_box:ready() end
end

-- (after these the fiends look at the room again)
function note.member(self) self.news = true end
note.settings, note.host, note.pending, note.settled = note.member, note.member, note.member, note.member
function note.member_joined(self) self.news, self.arrived = true, true end
function note.member_left(self, member)
  local id = member.id
  self.news, self.gone[id], self.parted[id] = true, true, true
  if self.duel_box then self.duel_box:leaves(id) end
  if self.blitz_box then self.blitz_box:leaves(id) end
end

-- An event of the room's (lib/room.lua), once the core has done its part of it.
function extras:event(name, a)
  local f = note[name]
  if f then f(self, a) end
end

-- May the LeaveRoom go out? Not before the room has heard from us that our scene, our fiends and our duels are over, and all
-- we borrowed is back. Each part does that in its own handler, once deps.stays() says no: a frame later all are done.
function extras:leaves()
  for _, part in ipairs(self.parts) do
    if part.made and not part.stale and not part.parted and part.of.holds(self) then return false end
  end
  return true
end

-- What our Pose says of us: caps, caps2, and the slot and key of the person we walk as (Pose.NOBODY and 0 for nobody). The one
-- place where a capability is claimed: each part's own word, 0 while the game cannot do it.
function extras:claims()
  local caps, caps2 = 0, 0
  if self.deps.claims then caps, caps2 = self.deps.claims() end
  if self.duel_caps then caps = bor(caps, self.duel_caps) end
  if self.blitz then caps2 = bor(caps2, self.blitz:caps2()) end
  if self.possess then return caps, bor(caps2, self.sees), self.possess:fields() end
  return caps, bor(caps2, self.sees), Pose.NOBODY, 0
end

-- Is the battle channel heard for a duel of ours? Then a long message of it may be the duel's, its Start or a Reel: due(). And
-- that, as it comes: true when it was (main.lua counts a second look at it).
function extras:duelling() return self.duel_fight ~= nil and self.duel_fight.open == true end
function extras:due(from, size) return self.duel_fight:due(from, size) end
function extras:take_long(from, body) return self.duel_fight:take_long(from, body) end

-- Could this game run the fiends of a room that asks for them? (lib/handover.lua: may we host it?)
function extras:fiends_able() return self.sees ~= 0 end

-- Do fiends walk about here in place of the random battles? (lib/follow.lua)
function extras:fiends_walk() return self.fiends ~= nil and self.fiends.on == true end

-- FFXU says now that the battle it was asked for does not begin.
function extras:refused(why) if self.fiends then self.fiends:not_begun(why) end end

-- One of the mod's keys went down.
function extras:press(name)
  if not KEYS[name] or not self.live or not self.room:joined() or not self.deps.stays() or not self.deps.up() then return end
  if name == "walk_as" then
    local possess = self.possess
    self.pressed = true
    if possess.walk then return possess:step_out() end
    local ok, why = possess:step_in(ffxu.state)
    if not ok then ffxu.ui.toast("Multiplayer: " .. why) end
  elseif self.hunt.hunter == self.room.me then
    local zone, carried = self.fiends.zone, self.hunt:cycle(1)
    local model = zone and self.fiends.models[zone.map * 0x10000 + carried]
    local monster = model and ffxu.data.monster(band(model, 0xFFF))
    ffxu.ui.toast("Multiplayer: you bring " .. (monster and monster.name or "whatever lives here") .. ".")
  end
end

return extras
