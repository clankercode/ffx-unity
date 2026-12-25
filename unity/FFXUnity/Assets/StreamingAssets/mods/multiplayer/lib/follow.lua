-- Walking with the host (API 63): a guest without random battles of their own, and an offer to go to the host's room.
--
-- Random battles: FFXU keeps the game's own switch and only answers its rolls while this mod asks for it, so nothing here
-- can leave the player without battles for good. Story battles are never touched.
--
-- The jump: accept_jump() is the only place that asks for one, and only the player's own key or button may call it. No
-- message, frame or timer ever does: another player must not be able to move this one.
local Room = require("lib.room")
local follow = {}
follow.__index = follow

local HUNT = 3 -- a room's mode (Room.MODES)
local NO_HOST = 6 -- why a handover is pending (lib/handover.lua's REASONS): nobody took the room over
-- A refused call is tried again after this long, twice as long each time up to the second (ms).
local AGAIN_MS, AGAIN_MOST_MS = 500, 8000
local NO_SWITCH, NO_JUMPS = "this FFXU cannot turn random battles off", "this FFXU cannot jump"
-- The host must have been elsewhere, and we free to go, for this long before the offer comes; after a jump the next offer
-- and the next press wait as long (ms).
follow.DWELL_MS, follow.JUMP_MS = 2000, 2000
-- The game's rooms go up to this one. Of these nobody is offered any: titles, the game over, the reset, leftovers, scenes
-- without a way out. FFXU refuses them too, and more that no host can be in.
local LAST_ROOM, REFUSED = 401, {}
for _, map in ipairs{ 0, 1, 2, 23, 230, 240, 292, 321, 348, 349, 352, 365, 393, 394, 395, 396, 397, 398, 399 } do
  REFUSED[map] = true
end
-- The game sets its place a moment before or after a room is entered: only one that stood this long is the room's (ms).
local SETTLED_MS = 1000
-- F10 opens FFXU's Settings, and FFXU gives it to a mod only when the player has moved those: then the next free one.
local ACTION, KEYS = "follow", { "F10", "Digit8", "Digit7", "Digit6" }
local KEY_NAMES = { Digit8 = "8", Digit7 = "7", Digit6 = "6" }

-- room: a lib/room.lua room. deps, each ffxu's own when not given: encounters, field, state, places, clock, ui, keys. And
-- two that ffxu has not: fiends_active(): do the fiends of a room that asks for them really walk (without it the room's
-- word counts). changed(): there is something else to show.
function follow.new(room, deps)
  deps = deps or {}
  return setmetatable({
    room = room, encounters = deps.encounters or ffxu.encounters, field = deps.field or ffxu.field,
    state = deps.state or ffxu.state, names = deps.places or ffxu.places, clock = deps.clock or ffxu.clock,
    ui = deps.ui or ffxu.ui, keys = deps.keys or ffxu.keys,
    fiends_active = deps.fiends_active, changed = deps.changed or function() end,
    off = false, -- did the game take our "no random battles"? nil: it refused to take it back, so nobody knows
    want = false,
    -- host_map: the game's room the host is in, by their last pose. goal: where we could follow to, `since` when.
    -- offer: { room, place_name (nil: not known), host_name, since_ms } while there is one.
    places = {}, -- by member: { map, name }, the last place they named
    seen = {}, -- by the game's room: the index of its place, for the rooms we were in
  }, follow)
end

-- ---- random battles --------------------------------------------------------------------------------------------------

-- Why there are to be no random battles now: "fiends" (they walk about instead, for everybody), "guest", or nil.
local function reason(self)
  local room = self.room
  if not room:joined() or room.replaying or room:count() < 2 then return nil end
  -- then each game's battles are its own, and nobody runs the fiends, until somebody hosts
  if room.pending and room.pending.reason == NO_HOST then return nil end
  local values = room:settings().values
  if (room.mode == HUNT or values.overworld_fiends) and (not self.fiends_active or self.fiends_active()) then
    return "fiends"
  end
  if room.mode ~= Room.WANDER and values.guest_encounters_off and not room:is_host() then return "guest" end
end

-- Asks the game once for what is wanted, and again only after a refusal.
local function settle(self, why, now)
  local want = why ~= nil
  if self.want ~= want then self.want, self.wait, self.again, self.refusal = want, nil, nil, nil end
  if self.reason ~= why then
    self.reason = why
    self.changed()
  end
  if self.off == want or self.again and now < self.again then return end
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

-- ---- where to follow to ----------------------------------------------------------------------------------------------

-- Who hunts in a Hunt: a player with role 1, else the one the room pins, else the first player who does not host. A pin on
-- the host counts for nothing: a pinned hunter may have got the room since.
local function hunter(room, values)
  local first, pinned
  for _, id in ipairs(room.order) do
    local member = room.members[id]
    if not member.spectator then
      if member.role == 1 then return id end
      if id == values.fiend_master and id ~= room.host then pinned = id end
      if not first and id ~= room.host then first = id end
    end
  end
  return pinned or first
end

-- Do we hunt? Looked up again only when the settings, the members or the host are others.
local function hunts(self, settings)
  local room = self.room
  if room.mode ~= HUNT then return false end
  if self.hunt_of ~= settings or self.hunt_version ~= room.version or self.hunt_host ~= room.host then
    self.hunt_of, self.hunt_version, self.hunt_host = settings, room.version, room.host
    self.hunting = hunter(room, settings.values) == room.me
  end
  return self.hunting
end

-- The room of the game we could go to now, or nil. While it is being settled who hosts there is nobody to follow, though
-- most handovers leave the host in place until then.
local function goal(self)
  local room, map, state = self.room, self.host_map, self.state
  if type(map) ~= "number" or not (map >= 0 and map <= LAST_ROOM) or map % 1 ~= 0 or REFUSED[map] then return nil end
  if map == state.map or not state.scene.free then return nil end
  if not room:joined() or room.replaying or room.pending or room:is_host() or not room.members[room.host] then return nil end
  local settings = room:settings()
  local values = settings.values
  if not values.follow_host or not values.minimap_prey and hunts(self, settings) then return nil end
  return map
end

local function withdraw(self)
  self.goal, self.since = nil, nil
  if not self.offer then return end
  self.offer = nil
  self.changed()
end

-- A room's name: as the host says, else the game's own if we were ever there (the game names places by an index of its
-- own, which is no room number). Nil when neither is known.
local function name_of(self, map)
  local said = self.places[self.room.host]
  if said and said.map == map then return said.name end
  local name = self.seen[map] and self.names and self.names.name(self.seen[map])
  return name ~= "" and name or nil
end

-- Remembers which place the room is that we walk in.
local function look(self, now)
  local map, place = self.state.map, self.state.place
  if map ~= self.at_map or place ~= self.at_place then self.at_map, self.at_place, self.at_ms = map, place, now
  elseif place and now - self.at_ms >= SETTLED_MS and self.state.scene.free then self.seen[map] = place end
end

local function consider(self, now)
  look(self, now)
  local dismissed, map, moved = self.dismissed, goal(self), self.moved
  self.moved = false
  -- (a host nobody knows the room of has not gone on)
  if dismissed and (dismissed.here ~= self.state.map or self.host_map and dismissed.map ~= self.host_map) then
    self.dismissed, dismissed = nil, nil
  end
  if map ~= self.goal or moved then -- moved: also when they were back before this frame
    withdraw(self)
    self.goal, self.since, self.jump_refusal = map, now, nil
  end
  if not map or self.offer or now - self.since < follow.DWELL_MS then return end
  if self.jumped and now - self.jumped < follow.JUMP_MS then return end
  local host = self.room.host
  if dismissed and dismissed.host == host and dismissed.map == map then return end
  local name = self.room.members[host].name
  self.offer = { room = map, place_name = name_of(self, map), host_name = name, since_ms = self.since }
  self.changed()
end

-- ---- what main.lua calls ---------------------------------------------------------------------------------------------

-- Another room of players, or none: the player's own battles are back before anything else is decided.
function follow:reset()
  settle(self, nil, self.clock.ms())
  withdraw(self)
  self.places, self.host_map, self.dismissed, self.jumped, self.jump_refusal = {}, nil, nil, nil, nil
end

-- The room's settings or its mode are other ones. It counts at once.
function follow:on_room_updated()
  settle(self, reason(self), self.clock.ms())
  if goal(self) ~= self.goal then withdraw(self) end
end

-- Another member hosts, or nobody does: where the last one was says nothing of them.
function follow:on_host_changed()
  settle(self, reason(self), self.clock.ms())
  self.host_map = nil
  withdraw(self)
end

-- A member is gone from the room.
function follow:drop(id)
  self.places[id] = nil
  settle(self, reason(self), self.clock.ms())
  if goal(self) ~= self.goal then withdraw(self) end
end

-- The game's room in the last pose of a member (nil: not known). It may be called every frame, and with any member. What
-- it says counts with the next tick(), and for a press at once.
function follow:on_host_pose(id, map)
  if map == self.host_map then return end
  if id == self.room.host then self.host_map, self.moved = map, true end -- tick() sees to the rest: many may come in a frame
end

-- The place a member named, on one line (lib/place.lua reads it so). It is for show: nothing is decided by it.
function follow:on_place(id, map, name)
  if not name or name == "" or not self.room.members or not self.room.members[id] then return end
  local said = self.places[id]
  if said and said.map == map and said.name == name then return end
  self.places[id] = { map = map, name = name }
  local offer = self.offer
  if offer and id == self.room.host and offer.room == map and offer.place_name ~= name then
    offer.place_name = name
    self.changed()
  end
end

-- Once a frame, in a room or not.
function follow:tick()
  local now = self.clock.ms()
  settle(self, reason(self), now)
  consider(self, now)
end

-- "Not now": no offer of this room again until the host goes on or we are somewhere else.
function follow:dismiss()
  local offer = self.offer
  if not offer then return end
  self.dismissed = { host = self.room.host, map = offer.room, here = self.state.map }
  self.offer = nil
  self.changed()
end

-- The player's own press, and nothing else: goes where the offer says. True, or false and why not. All is looked at again,
-- since the offer may be a frame old. What the game refuses is said once and left to the player.
function follow:accept_jump()
  local offer, state, now = self.offer, self.state, self.clock.ms()
  if self.jumped and now - self.jumped < follow.JUMP_MS then return false, "on the way already" end
  if not offer then return false, "there is nowhere to follow to" end
  if goal(self) ~= offer.room then
    withdraw(self)
    return false, state.scene.free and "there is nowhere to follow to" or "not now"
  end
  local ok, refusal = false, NO_JUMPS
  if self.field and self.field.warp then ok, refusal = self.field.warp(offer.room, 0) end
  if not ok then
    self.jump_refusal = tostring(refusal)
    -- one row, whose end FFXU cuts: the reason comes first, without the host's name (theirs may fill the row)
    self.ui.toast("Multiplayer: " .. self.jump_refusal .. ".")
    self.changed()
    return false, self.jump_refusal
  end
  self.jumped, self.jump_refusal = now, nil
  withdraw(self)
  return true
end

-- Takes the key, once there is somebody to follow; answers its name, or nil when all are taken (the button still works).
function follow:bind()
  self.key = nil
  for _, choice in ipairs(KEYS) do
    local ok, bound = self.keys.bind(ACTION, choice, "Multiplayer: go to the host's room")
    if ok then
      self.key = KEY_NAMES[bound] or bound or choice
      break
    end
  end
  return self.key
end

-- One of the mod's keys went down (ffxu's "key" event).
function follow:press(name)
  if name == ACTION then return self:accept_jump() end
end

-- For a window: nil without an offer, else { text, items }: the question with the key, and the same with two buttons.
-- It draws nothing and changes nothing.
function follow:banner()
  local offer = self.offer
  if not offer then return nil end
  local text = "Follow " .. offer.host_name .. " to " .. (offer.place_name or "another room") .. "?"
  if self.key then text = text .. " [" .. self.key .. "]" end
  return { text = text, items = {
    { "text", text, id = "follow" },
    { "button", "Go there", on_click = function() self:accept_jump() end },
    { "button", "Not now", on_click = function() self:dismiss() end },
  } }
end

-- For the window: { suppressing: no random battles because of us, reason: "guest", "fiends" or nil, refusal: why the game
-- did not do what we last asked, or nil, offer: see above, jump_refusal: why the last press took us nowhere, or nil }.
function follow:status()
  return {
    suppressing = self.off == true, reason = self.reason, refusal = self.refusal, offer = self.offer,
    jump_refusal = self.jump_refusal,
  }
end

return follow
