-- Walking with the host (API 63): a guest without random battles of their own.
--
-- FFXU keeps the game's own switch and only answers its rolls while this mod asks for it, so nothing here can leave the
-- player without battles for good. Story battles are never touched.
local Room = require("lib.room")
local follow = {}
follow.__index = follow

local HUNT = 3 -- a room's mode (Room.MODES)
-- A refused call is tried again after this long, twice as long each time up to the second (ms).
local AGAIN_MS, AGAIN_MOST_MS = 500, 8000
local NO_SWITCH = "this FFXU cannot turn random battles off"

-- room: a lib/room.lua room. deps, each ffxu's own when not given: encounters, clock. And two that ffxu has not:
-- fiends_active(): do the fiends of a room that asks for them really walk (without it the room's word counts).
-- changed(): there is something else to show.
function follow.new(room, deps)
  deps = deps or {}
  return setmetatable({
    room = room, encounters = deps.encounters or ffxu.encounters, clock = deps.clock or ffxu.clock,
    fiends_active = deps.fiends_active, changed = deps.changed or function() end,
    off = false, -- did the game take our "no random battles"? nil: it refused to take it back, so nobody knows
    want = false,
  }, follow)
end

-- ---- random battles --------------------------------------------------------------------------------------------------

-- Why there are to be no random battles now: "fiends" (they walk about instead, for everybody), "guest", or nil.
local function reason(self)
  local room = self.room
  if not room:joined() or room.replaying or room:count() < 2 then return nil end
  local values = room:settings().values
  if (room.mode == HUNT or values.overworld_fiends) and (not self.fiends_active or self.fiends_active()) then return "fiends" end
  if room.mode ~= Room.WANDER and values.guest_encounters_off and not room:is_host() then return "guest" end
end

-- Asks the game once for what is wanted, and again only after a refusal.
local function settle(self, why)
  local want = why ~= nil
  if self.want ~= want then self.want, self.wait, self.again, self.refusal = want, nil, nil, nil end
  if self.reason ~= why then
    self.reason = why
    self.changed()
  end
  if self.off == want then return end
  local now = self.clock.ms()
  if self.again and now < self.again then return end
  local ok, refusal = false, NO_SWITCH
  if self.encounters then ok, refusal = self.encounters.set(not want) end
  if ok then self.off, self.wait, self.again, self.refusal = want, nil, nil, nil
  else
    if not want then self.off = nil end
    self.wait = math.min((self.wait or AGAIN_MS / 2) * 2, AGAIN_MOST_MS)
    self.again, self.refusal = now + self.wait, refusal
  end
  self.changed()
end

-- ---- what main.lua calls ---------------------------------------------------------------------------------------------

-- Another room of players, or none: the player's own battles are back before anything else is decided.
function follow:reset() settle(self, nil) end

-- The room's settings or its mode are other ones; another member hosts; a member is gone. Each counts at once.
function follow:on_room_updated() settle(self, reason(self)) end
follow.on_host_changed = follow.on_room_updated
function follow:drop() settle(self, reason(self)) end

-- Once a frame, in a room or not.
function follow:tick() settle(self, reason(self)) end

-- For the window: { suppressing: no random battles because of us, reason: "guest", "fiends" or nil, refusal: why the game
-- did not do what we last asked, or nil }.
function follow:status() return { suppressing = self.off == true, reason = self.reason, refusal = self.refusal } end

return follow
