-- The confirmed host handover (the relay's protocol document, section 7), as far as a client goes that never takes the
-- role: it follows who hosts, answers every offer "decline, unable", and says it is alive when it hosts. Plain Lua, as
-- lib/room.lua: `send` takes a message.
--
-- Answers go out from answer(), called once a frame from the game's own loop, never where a message arrives: a game whose
-- loop stands still must look silent, or the relay could not tell that its host is stuck.
local handover = {}
handover.__index = handover

handover.DECLINE, handover.UNABLE = 0, 3
handover.REASONS = {
  [1] = "The host is handing the room over.", [2] = "The host left.", [3] = "The host does not answer.",
  [4] = "The host only watches.", [5] = "The host is away.", [6] = "The room has no host.", [7] = "The host is paused.",
}
-- HostSettled outcomes (0 kept and 2 fallback need nothing of their own here): a new host, and the state sent to a joiner.
local HANDED, STATE = 1, 3

-- room: a lib/room.lua room; its `host`, `handover` (a handover room) and `pending` fields are kept here.
function handover.new(room, send)
  return setmetatable({ room = room, send = send }, handover)
end

function handover:reset() self.offer, self.nonce = nil, nil end

local take = {}

function take.HostPending(self, m)
  local room = self.room
  room.handover = true
  if not room.pending or room.pending.epoch ~= m.epoch then self.offer = nil end
  room.pending = { epoch = m.epoch, reason = m.reason, from = m.from, to = m.to }
  -- left, no host: nobody hosts until it is settled; every other reason leaves the host in place
  if (m.reason == 2 or m.reason == 6) and room.host ~= 0 then room.host = 0 room.on("host", 0) end
  room.on("pending", handover.REASONS[m.reason] or "The host is changing.")
end

function take.HostOffer(self, m) self.offer = m end

function take.HostSettled(self, m)
  local room = self.room
  -- epoch 0 refuses a request of ours, and this version makes none
  if m.epoch == 0 then return end
  local pending = room.pending
  if m.outcome ~= STATE and not (pending and pending.epoch == m.epoch) then return end
  room.handover, room.pending, self.offer = true, nil, nil
  local changed = room.host ~= m.host
  room.host = m.host
  -- a new host says first which shared battle it is in: this version is never in one
  if m.outcome == HANDED and room:is_host() then self.send({ type = "HostCtx", ctx = "" }) end
  if changed then room.on("host", m.host) end
  room.on("settled")
end

function take.HostProbe(self, m) self.nonce = m.nonce end

-- One message of the relay's; true when it was the handover's. A scope other than 0 is another version's.
function handover:take(m)
  local f = take[m.type]
  if not f then return false end
  if m.scope == 0 and self.room:joined() then f(self, m) end
  return true
end

-- Once a frame, after the frame's messages: only the latest offer and the latest probe are answered.
function handover:answer()
  local offer, nonce, room = self.offer, self.nonce, self.room
  self.offer, self.nonce = nil, nil
  if not room:joined() then return end
  if offer and room.pending and room.pending.epoch == offer.epoch then
    self.send({ type = "HostAnswer", epoch = offer.epoch, offer = offer.offer, answer = handover.DECLINE, why = handover.UNABLE, ctx = "" })
  end
  if nonce and room:is_host() then self.send({ type = "HostAlive", nonce = nonce }) end
end

-- May this client take a host's decisions now (settings, removing a member)?
function handover:acts_as_host() return self.room:is_host() and self.room.pending == nil end

return handover
