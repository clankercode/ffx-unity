-- The confirmed host handover (the relay's protocol document, section 7), a client's side of it: it follows who hosts,
-- answers an offer of the role by what this game holds, says it is alive when it hosts, and may hand the role on. Plain
-- Lua, as lib/room.lua: `send` takes a message and answers false when the link refuses it.
--
-- Answers go out from answer(), called once a frame from the game's own loop, never where a message arrives: a game whose
-- loop stands still must look silent, or the relay could not tell that its host is stuck.
--
-- The room's events tell the rest of the mod: "pending" (why), "host" (id, 0 for nobody) and "settled" (the relay's
-- message, with the `reason` and `from` of the handover it ends; its epoch is 0 when it refuses a request of ours).
local handover = {}
handover.__index = handover

handover.DECLINE, handover.ACCEPT, handover.NOT_YET = 0, 1, 2
-- Why a game does not take the role (0: it does).
handover.OK, handover.NOT_IN_BATTLE, handover.NOT_READY, handover.UNABLE = 0, 1, 2, 3
handover.SEATS_TAKEN, handover.FIEND_MASTER, handover.SPECTATOR, handover.UNKNOWN_CTX = 4, 5, 6, 7
handover.REASONS = {
  [1] = "The host is handing the room over.", [2] = "The host left.", [3] = "The host does not answer.",
  [4] = "The host only watches.", [5] = "The host is away.", [6] = "The room has no host.", [7] = "The host is paused.",
}
-- Why a player did not take over, those of the relay (from 10) too.
handover.WHY = {
  [1] = "not in this battle", [2] = "not ready", [3] = "their game cannot host this room",
  [4] = "others play their characters", [5] = "they play the fiends", [6] = "they only watch",
  [7] = "their version does not know this battle", [10] = "the host is changing already", [11] = "nobody can",
  [12] = "the host is back", [13] = "no answer", [14] = "you are not the host", [15] = "they cannot host",
  [16] = "away or not connected", [17] = "they left", [18] = "it took too long",
}
-- What judging an offer takes at most, in steps, and for each byte of room settings that nobody has read yet.
handover.COST, handover.COST_EACH = 2500, 1
-- A game whose loop has not run for this long takes no host's decision before the loop runs again.
handover.STALE_MS = 5000

local TRANSFER, LEFT, NO_HOST = 1, 2, 6 -- HostPending reasons
local HANDED, STATE = 1, 3 -- HostSettled outcomes: a new host; how things stand, for a joiner. (0 kept, 2 nobody took it)
local TOO_FAST = 9 -- an Error's code: the relay dropped a message of ours unread
local FIENDS, HUNT, WANDER = 2, 3, 4 -- room modes
local PHASES = { loading = true, holding = true, running = true, ending = true }

-- The context of a shared battle: 1 and its id, little-endian; empty without one.
function handover.context(battle)
  if not battle then return "" end
  local id = battle.id
  return string.char(1, id % 0x100, math.floor(id / 0x100) % 0x100, math.floor(id / 0x10000) % 0x100, math.floor(id / 0x1000000))
end

-- Is the role ours to take? From the facts of 7.7, by their names there (`mode` is the room's number, `battle` nil without
-- one), and the context offered. Answers what to say, why, the context to say it with, and the row of 7.7's table that
-- decided it: the first that holds does.
function handover.judge(f, ctx)
  local battle = f.battle
  local own = handover.context(battle)
  if not f.in_room or f.safe_mode then return handover.DECLINE, handover.UNABLE, own, 1 end
  if ctx ~= "" and not (#ctx == 5 and ctx:unicode() == 1) then return handover.DECLINE, handover.UNKNOWN_CTX, own, 2 end
  if not f.link_up or f.replaying then return handover.NOT_YET, handover.NOT_READY, own, 3 end
  if f.other_players > 0 then
    if f.spectator then return handover.DECLINE, handover.SPECTATOR, own, 4 end
    if f.pinned_master and (f.mode == FIENDS or f.mode == HUNT) then return handover.DECLINE, handover.FIEND_MASTER, own, 5 end
  end
  if f.mode ~= WANDER and not f.battle_hooks or f.fiends_on and not f.fiend_hook then
    return handover.DECLINE, handover.UNABLE, own, 6
  end
  if ctx == "" then return handover.ACCEPT, handover.OK, ctx, 7 end
  if ctx == own then
    if battle.seats_replaced then return handover.DECLINE, handover.SEATS_TAKEN, own, 8 end
    if not battle.start_applied then return handover.NOT_YET, handover.NOT_READY, own, 10 end
    if PHASES[battle.phase] then return handover.ACCEPT, handover.OK, ctx, 9 end
  end
  return handover.DECLINE, handover.NOT_IN_BATTLE, own, 11
end

-- room: a lib/room.lua room; its `host`, `handover` (a handover room) and `pending` fields are kept here.
-- game: what only the game knows, kept as handover.game, where another part of the mod may put its own in later. All are
-- functions, each may be missing:
--   able()            may this game take the role at all; without it, no: every offer is then declined as "unable"
--   link_up()         our own link works (yes)
--   battle_capable()  it can act as the host of shared battles: the others' turns, the barrier, seats (no)
--   fiend_capable()   it can run the overworld's fiends (no)
--   in_battle()       the shared battle it holds, through its ending, or nil: { id = the id from its Start, start_applied,
--                     phase = "loading", "holding", "running" or "ending", seats_replaced } (nil)
--   clock()           milliseconds that only go up (without it a loop that stands still goes unseen)
function handover.new(room, send, game)
  local self = setmetatable({ room = room, send = send, game = game or {} }, handover)
  self:reset()
  self.ran = self:ask("clock")
  return self
end

function handover:ask(what, default)
  local f = self.game[what]
  if f then return f() end
  return default
end

-- Out of the room, or in another.
function handover:reset()
  self.offer, self.newest, self.nonce = nil, 0, nil
  self.latch = nil -- { to, name, epoch }: we asked the relay to hand our role on, and it is not settled yet
  self.told = "" -- the context the relay has of us while we host; nil: it must hear it anew
  self.text, self.elected = nil, false
end

function handover:facts()
  local room = self.room
  local me, settings = room.members[room.me], room:settings().values
  local watches = me ~= nil and me.spectator
  return {
    in_room = true, safe_mode = not self:ask("able", false), link_up = self:ask("link_up", true), replaying = room.replaying,
    spectator = watches, other_players = room:players() - (me and not watches and 1 or 0), mode = room.mode,
    pinned_master = settings.fiend_master == room.me, battle_hooks = self:ask("battle_capable", false),
    fiend_hook = self:ask("fiend_capable", false), fiends_on = settings.overworld_fiends or room.mode == HUNT,
    battle = self:ask("in_battle"),
  }
end

-- Tells the relay which shared battle we hold, when we host and it has not heard. True when it knows, as before a Start may
-- be relayed: whoever starts a battle lets in_battle() name it, calls this, and only then sends the Start.
function handover:say_ctx()
  if not self.room:is_host() then return false end
  if not self.room.handover then return true end -- an old room's relay does not ask
  local ctx = handover.context(self:ask("in_battle"))
  if ctx ~= self.told and self.send({ type = "HostCtx", ctx = ctx }) then self.told = ctx end
  return ctx == self.told
end

local take = {}

function take.HostPending(self, m)
  local room, latch = self.room, self.latch
  room.handover = true
  if not room.pending or room.pending.epoch ~= m.epoch then self.offer, self.newest = nil, 0 end
  room.pending = { epoch = m.epoch, reason = m.reason, from = m.from, to = m.to }
  if latch and m.reason == TRANSFER and m.from == room.me and m.to == latch.to then latch.epoch = m.epoch end
  -- left, no host: nobody hosts until it is settled; every other reason leaves the host in place
  if (m.reason == LEFT or m.reason == NO_HOST) and room.host ~= 0 then room.host = 0 room.on("host", 0) end
  room.on("pending", handover.REASONS[m.reason] or "The host is changing.")
end

-- Only one of the open handover counts, and newer than the last: offers are numbered from 1 in each.
function take.HostOffer(self, m)
  local pending = self.room.pending
  if pending and pending.epoch == m.epoch and m.offer > self.newest then self.offer, self.newest = m, m.offer end
end

local function not_taken(latch, why) return latch.name .. " did not take over: " .. (handover.WHY[why] or "no reason given") .. "." end

function take.HostSettled(self, m)
  local room, latch = self.room, self.latch
  if m.epoch == 0 then -- our own request, refused; nothing else changed
    if not latch then return end
    self.latch, self.text, self.elected = nil, not_taken(latch, m.why), false
    room.on("settled", m)
    return
  end
  local pending = room.pending
  if m.outcome ~= STATE and not (pending and pending.epoch == m.epoch) then return end
  room.handover, room.pending, self.offer = true, nil, nil
  if pending then m.reason, m.from = pending.reason, pending.from end
  self.text, self.elected = nil, false
  if latch and latch.epoch == m.epoch then
    self.latch = nil
    if m.host == room.me then self.text = not_taken(latch, m.why) end
  end
  local changed = room.host ~= m.host
  room.host = m.host
  if m.outcome == HANDED then
    local member = room.members[m.host]
    self.elected, self.told = room:is_host(), nil
    self.text = self.elected and "You host the room now." or (member and member.name or "Another player") .. " hosts the room now."
    self:say_ctx() -- before anything else a new host does
  end
  if changed then room.on("host", m.host) end
  room.on("settled", m)
end

function take.HostProbe(self, m) self.nonce = m.nonce end

-- One message of the relay's; true when it was the handover's. A scope other than 0 is another version's.
function handover:take(m)
  local f = take[m.type]
  if not f then
    if m.type == "Error" and m.code == TOO_FAST then
      -- it may have been our context, which is then told again, or our request to hand the role on, which can be made
      -- again (one that did arrive opens a handover)
      self.told = nil
      if self.latch and not self.latch.epoch then self.latch = nil end
    end
    return false
  end
  if m.scope == 0 and self.room:joined() then f(self, m) end
  return true
end

-- Once a frame, from the game's loop: the latest offer and the latest probe are answered, and the relay hears of a battle
-- of ours that began or ended. What the link refuses goes out from a later frame, as things are then. Answers the steps
-- that judging an offer took, 0 without one. (`now`: the clock's time, for who has it already.)
function handover:answer(now)
  local room, offer, work = self.room, self.offer, 0
  self.ran = now or self:ask("clock")
  if not room:joined() then self.offer, self.nonce = nil, nil return 0 end
  if offer then
    work = handover.COST + (room.settings_read and 0 or handover.COST_EACH * #room.settings_text)
    local answer, why, ctx = handover.judge(self:facts(), offer.ctx)
    if self.send({ type = "HostAnswer", epoch = offer.epoch, offer = offer.offer, answer = answer, why = why, ctx = ctx }) then
      self.offer = nil
    end
  end
  if not room:is_host() then self.nonce = nil return work end
  self:say_ctx()
  if self.nonce and self.send({ type = "HostAlive", nonce = self.nonce }) then self.nonce = nil end
  return work
end

-- May this client take a host's decisions now (settings, removing a member, a battle)? What comes in is judged by room.host.
function handover:acts_as_host()
  if not self.room:is_host() or self.room.pending or self.latch then return false end
  return not self.ran or self:ask("clock") - self.ran < handover.STALE_MS
end

-- Asks the relay to hand our role to a member; true, or false and why not. From then on we do not act as the host, until it
-- is settled: the relay asks their game first, and may keep us.
function handover:transfer(to)
  if not self:acts_as_host() then return false, "you are not the host, or the host is changing" end
  local member = to ~= self.room.me and self.room.members[to]
  if not member then return false, "not another member of the room" end
  if not self:say_ctx() then return false, "the link is busy" end
  local ok, why = self.send({ type = "TransferHost", to = to })
  if not ok then return false, why end
  -- (an old room's relay just does it)
  if self.room.handover then self.latch = { to = to, name = member.name } end
  return true
end

-- What there is to tell the player about the last settling, or nil; and whether it made us the host.
function handover:news() return self.text, self.elected end

return handover
