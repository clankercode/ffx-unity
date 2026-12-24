-- Hunt: one player of the room is a fiend for all others. They walk their own character, the others (the prey) see a fiend
-- with their name, and when they touch one of them the battle begins, in which they command the fiends. The visible fiends
-- (lib/fiends.lua) walk in every Hunt too, and what this needs of the game goes through there: the zone, the figures, the
-- battle and who can do it all.
--
-- Every client works out the same hunter from the room. The host alone says when somebody is caught, by the poses; the
-- hunter tells the host which formation they carry (a Carry, channel 4).
local Fiends = require("lib.fiends")
local hunt = {}
hunt.__index = hunt

-- lib/room.lua's number of the mode, and a member's role (SetState) who wants the fiends.
hunt.MODE, hunt.WANTS = Fiends.HUNT, 1
-- The hunter catches nobody before they have stood this far from everybody who is there: who arrives together, or comes
-- back from a battle side by side, is no catch.
hunt.ARM = 120

local ARM2, CONTACT2, REVEAL2 = 120 * 120, Fiends.CONTACT ^ 2, Fiends.REVEAL ^ 2
-- As the fiends: a touch across this much height is none.
local STOREY = 24
-- How often the distances are looked at; how often at most a Carry goes out, and the room is asked to pin the hunter (ms).
local CHECK_MS, CARRY_MS, PIN_MS = 50, 250, 2000
local BATTLE, LOADING, NO_PLAYER = 1, 16, 32
local HIDDEN = BATTLE + LOADING + NO_PLAYER
local BY_ZONE, OUT = Fiends.BY_ZONE, Fiends.OUT
local abs = math.abs

-- What each part of a frame takes in steps, measured in EditMode (a test holds every tick to them): any tick; to work out
-- the hunter, and that a member; to look at the distances, and that a member; the hunter's figure; a message; a battle.
local TICK, RESOLVE, RESOLVE_EACH, CHECK, CHECK_EACH, GHOST, SAY, FIGHT = 500, 150, 60, 350, 130, 420, 420, 900

-- opts.room, opts.send(message), opts.pose(id), opts.log(text): as Fiends.new has them. opts.fiends: what that gave.
-- opts.pin(id): writes the hunter into the room's settings (`fiend_master`), when we host.
function hunt.new(opts)
  local self = setmetatable({ room = opts.room, send = opts.send, pose = opts.pose, fiends = opts.fiends, pin = opts.pin,
    log = opts.log or ffxu.log, stopped = false, work = 0, owed = 0 }, hunt)
  self:forget()
  return self
end

-- Nothing of a room of players is known. `picked`: the formation we carry; `carried`: the one the hunter told us of.
function hunt:forget()
  self.hunter, self.armed, self.known, self.picked, self.carried = nil, false, {}, BY_ZONE, BY_ZONE
  self.version, self.host, self.rules, self.here = nil, nil, nil, nil
  self.said, self.said_host, self.carry_ms, self.pin_ms, self.check_ms, self.broken = nil, nil, 0, 0, 0, nil
end

-- The fiend the hunter is shown as goes.
local function hide(self)
  local g = self.ghost
  if g then
    self.ghost = nil
    Fiends.take_away(g.figure)
    Fiends.take_away(g.label)
  end
  self.fiends.reserved = 0
end

-- No hunt (any more).
local function off(self)
  hide(self)
  self.hunter, self.armed, self.known, self.version, self.carried = nil, false, {}, nil, BY_ZONE
  self.fiends.hunter = nil
end

function hunt:stop()
  off(self)
  self.stopped = true
end
function hunt:start() self.stopped = false end

-- The room's events, as lib/room.lua names them.
function hunt:event(name)
  if name == "left" or name == "joined" then
    off(self)
    self:forget()
  end
end

-- ---- for the rest of the mod --------------------------------------------------------------------------------------------

-- Is a member drawn here as a fiend, and so not as themselves?
function hunt:hides(id) return id == self.hunter and id ~= self.room.me end

-- Is where a member is kept from us (no name tag, no arrow, no place, no way to follow them)? The hunter from the prey, and
-- the prey from the hunter unless the room's rule shows them.
function hunt:secret(id)
  local me = self.room.me
  if not self.hunter or id == me then return false end
  if self.hunter == me then return not self.fiends.rules.minimap_prey end
  return id == self.hunter
end

-- Is it one of the random battles of the place?
local function has(self, formation)
  local zone = self.fiends.zone
  for _, f in ipairs(zone and zone.formations or {}) do if f.formation == formation then return true end end
  return false
end

-- We, the hunter, carry a formation of the place from now on (BY_ZONE: whichever the zone gives). True, or false and why.
function hunt:carry(formation)
  if not self.hunter or self.hunter ~= self.room.me then return false, "we are not the hunter" end
  if formation ~= BY_ZONE and not has(self, formation) then return false, "it is none of the fiends here" end
  self.picked = formation
  return true
end

-- The next formation of the place, or with -1 the one before; answers what we carry then.
function hunt:cycle(by)
  local zone = self.fiends.zone
  local list = zone and zone.formations or {}
  local at = 0 -- the zone's choice
  for i, f in ipairs(list) do if f.formation == self.picked then at = i break end end
  at = (at + by) % (#list + 1)
  self:carry(at == 0 and BY_ZONE or list[at].formation)
  return self.picked
end

-- ---- each frame ---------------------------------------------------------------------------------------------------------

local function fits(self, price)
  if self.work + price > self.most then
    self.owed = self.owed + price
    return false
  end
  self.work = self.work + price
  return true
end

-- Who hunts: the first who wants to, else whom the room has pinned, else the first who does not host; of those who play. A pin
-- on the host counts for nothing (lib/follow.lua goes by the same rule): the pinned one may have got the room since.
local function resolve(self)
  local room, pinned = self.room, self.fiends.rules.fiend_master
  local wants, first, pin, n = nil, nil, nil, 0
  for _, id in ipairs(room.order) do
    local m = room.members[id]
    if not m.spectator then
      n = n + 1
      if m.role == hunt.WANTS then wants = wants or id end
      if id == pinned and id ~= room.host then pin = id end
      if id ~= room.host then first = first or id end
    end
  end
  self.pinned = pin ~= nil
  return n > 1 and (wants or pin or first) or nil
end

-- The formation of a battle with the hunter: what they carry when it is one of the place, else the zone's dice.
local function formation(self)
  local picked = self.carried
  if self.hunter == self.room.me then picked = self.picked end
  return has(self, picked) and picked or self.fiends.field:pick()
end

-- Who strikes first: a hunter who comes from behind, or a prey who ran into the hunter's back.
local function strike(h, p)
  local dx, dz = p.x - h.x, p.z - h.z
  local d = math.max(math.sqrt(dx * dx + dz * dz), 0.01)
  local looks = (dx * math.cos(h.facing) + dz * math.sin(h.facing)) / d -- 1: straight at the prey
  local flees = (dx * math.cos(p.facing) + dz * math.sin(p.facing)) / d -- 1: the prey looks straight away
  return looks > 0.5 and flees > 0.5 and "fiends" or looks < -0.5 and flees < -0.5 and "party" or nil
end

-- Where a member stands in our room of the game, or nil.
local function where(self, id)
  local room, state = self.room, self.state
  if id == room.me then
    local me = state.leader
    return me.x and { id = id, x = me.x, y = me.y, z = me.z, facing = me.yaw or 0, out = state.scene.bits ~= 0 } or nil
  end
  local m = room.members[id]
  local p = m and not m.gone and self.pose(id)
  return p and p.room == self.here and { id = id, x = p.x, y = p.y, z = p.z, facing = p.facing, out = bit32.band(p.state, OUT) ~= 0 } or nil
end

-- Looks at the distances: does the hunt arm, and is somebody caught?
local function check(self)
  local room, h = self.room, where(self, self.hunter)
  if not h then
    self.armed, self.known = false, {}
    return
  end
  local known, all, n, near, caught = {}, true, 0, CONTACT2, nil
  for _, id in ipairs(room.order) do
    local p = id ~= self.hunter and not room.members[id].spectator and where(self, id)
    if p then
      local d2 = (p.x - h.x) ^ 2 + (p.z - h.z) ^ 2
      n, known[id] = n + 1, true
      if d2 < ARM2 then
        all = false
        -- (somebody came through a door right beside the hunter)
        if not self.known[id] then self.armed = false end
      end
      if d2 <= near and not p.out and abs(p.y - h.y) <= STOREY then near, caught = d2, p end
    end
  end
  self.known = known
  if n > 0 and all then self.armed = true end
  local fiends = self.fiends
  if not (self.armed and caught) or h.out or not room:is_host() or room.pending or not fiends.field or not fiends.zone or fiends:busy() then return end
  if fiends.field.still then return end -- the game or the player has no random battles here
  self.work = self.work + FIGHT
  local one = formation(self)
  if one and fiends:fight(fiends.zone.map * 0x10000 + one, strike(h, caught), nil, caught.id) then self.armed = false end
end

-- The model of the fiend the hunter is: of what they carry, as far as we know, else of the place's likeliest formation.
local function model(self)
  local zone, best = self.fiends.zone, nil
  if not zone then return nil end
  for _, f in ipairs(zone.formations) do
    if f.formation == self.carried then best = f break end
    if not best or f.weight > best.weight then best = f end
  end
  return best and self.fiends.models[zone.map * 0x10000 + best.formation]
end

-- Draws the hunter for the prey: a fiend with their name, on no map, and in a room of hidden fiends only from near.
local function ghost(self)
  local fiends, me = self.fiends, self.state.leader
  local m = self.room.members[self.hunter]
  local p = m and not m.gone and self.pose(self.hunter)
  if not p or p.room ~= self.here or bit32.band(p.state, HIDDEN) ~= 0 then return hide(self) end
  local seen = not fiends.rules.hidden_fiends or me.x ~= nil and (p.x - me.x) ^ 2 + (p.z - me.z) ^ 2 <= REVEAL2
  local g = self.ghost
  if not g then
    if not seen then return end
    -- one of the fiends makes room for it
    if fiends.reserved == 0 then fiends.reserved, fiends.fresh = 1, true end
    if fiends.shown >= Fiends.DRAWN then return end
    g = {}
    self.ghost = g
  end
  local kind, color = model(self), math.floor(m.color / 0x100)
  if g.figure and (g.kind ~= kind or g.name ~= m.name or g.color ~= color) then
    g.figure:remove()
    g.figure = nil
  end
  if seen and not g.figure then
    g.figure = fiends:figure(kind, m.name, color)
    g.kind, g.name, g.color, g.seen, g.pose = kind, m.name, color, true, nil
    if g.figure and g.label then g.label:remove() g.label = nil end
  end
  if g.figure then
    if g.seen ~= seen then
      g.seen = seen
      g.figure:set{ visible = seen }
    end
    if g.pose ~= p then
      g.pose = p
      g.figure:pose(p)
    end
  elseif fiends.api.world then
    -- (no model for it: at least the name stands there, or nobody would see who comes)
    if seen then
      -- (the icon too: a name of blanks alone is no text, and a label without either is an error)
      local spec = { room = p.room, x = p.x, y = p.y - 18, z = p.z, text = m.name, icon = "ping", color = color }
      if g.label then g.label:set(spec) else g.label = fiends.api.world.label(spec) or nil end
    elseif g.label then g.label:remove() g.label = nil end
  end
end

-- Tells the host what we carry: whenever it is something else, or somebody else hosts. Never to 0, which is everybody.
local function tell(self)
  local room, now = self.room, self.now
  local host = room.host
  if host == 0 or host == room.me or room.pending or now < self.carry_ms or self.said == self.picked and self.said_host == host then return end
  if not fits(self, SAY) then return end
  self.carry_ms = now + CARRY_MS
  local message = room:relay(Fiends.CHANNEL, host, 0, Fiends.encode{ kind = Fiends.CARRY, formation = self.picked })
  if message and self.send(message) then self.said, self.said_host = self.picked, host end
end

local function frame(self)
  local room, fiends, state, now = self.room, self.fiends, self.state, self.now
  if room.mode ~= hunt.MODE or not fiends.on or not fiends.rules then
    if self.hunter or self.ghost then off(self) end
    return
  end
  local here, bits = state.room.id, state.scene.bits
  if here ~= self.here then
    hide(self)
    self.here, self.armed, self.known, self.picked = here, false, {}, BY_ZONE
  end
  -- (while it is being settled who hosts, the hunter stays who it was)
  if room.host ~= 0 and (self.version ~= room.version or self.host ~= room.host or self.rules ~= fiends.rules) then
    if not fits(self, RESOLVE + RESOLVE_EACH * room:count()) then return end
    local other = self.host ~= nil and self.host ~= room.host
    self.version, self.host, self.rules = room.version, room.host, fiends.rules
    local hunter = resolve(self)
    if hunter ~= self.hunter or other then
      hide(self)
      self.armed, self.known = false, {}
      if hunter ~= self.hunter then self.carried, self.picked, self.said = BY_ZONE, BY_ZONE, nil end
    end
    self.hunter, fiends.hunter = hunter, hunter
  end
  local hunter = self.hunter
  if not hunter then return end
  if room:is_host() and hunter ~= room.me and not room.pending and not self.pinned and self.pin and now >= self.pin_ms and fits(self, SAY) then
    self.pin_ms = now + PIN_MS
    self.pin(hunter)
  end
  if hunter == room.me then tell(self)
  elseif room:is_host() then
    local payload = fiends:take(hunter, Fiends.CARRY)
    if payload then
      self.work = self.work + SAY
      local m = Fiends.decode(payload)
      if m and m.kind == Fiends.CARRY then self.carried = m.formation end
    end
  end
  if bit32.band(bits, HIDDEN) ~= 0 then
    hide(self)
    if bit32.band(bits, BATTLE + LOADING) ~= 0 then self.armed = false end
    return
  end
  if now >= self.check_ms and fits(self, CHECK + CHECK_EACH * room:count()) then
    self.check_ms = now + CHECK_MS
    check(self)
  end
  if hunter ~= room.me and fits(self, GHOST) then ghost(self) end
end

-- Once a frame, before the fiends' tick. now: ffxu.clock.ms(). state: ffxu.state. most: the steps it may take. Answers what it
-- took by its own count; `owed` is what found no room. A fault in here ends the hunt until the next room, not the mod.
function hunt:tick(now, state, most)
  self.now, self.state, self.most, self.work, self.owed = now, state, most or math.huge, TICK, 0
  if self.stopped or self.broken or not self.room:joined() or self.room.replaying then return self.work end
  local ok, why = pcall(frame, self)
  if not ok then
    self.broken = tostring(why)
    self.log("the hunt stopped: " .. self.broken)
    pcall(off, self)
  end
  return self.work
end

return hunt
