-- The others in the room as figures in the field (API 60): one a member, made with the first pose that reads and moved by
-- the ones after it. FFXU plays the poses out smoothly and hides every figure in our own battles, scenes and loads; who is
-- drawn as whom, and who is somewhere else, is decided here.
--
-- Whom a member walks as: the model their own pose names when it is one we have, else the auto rule all clients share,
-- so that everybody sees the same: the place among those who play, in join order, round the seven. So when somebody leaves,
-- each player after them moves up one, once; to keep the old one here would show another figure than all others see.
local Pose = require("lib.pose")
local Ink = require("lib.ink")
local avatars = {}
avatars.__index = avatars

-- The seven the auto rule goes round; the place in the list is the model's key.
avatars.MODELS = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
-- What the lobby offers beside Auto, in its order, and the names by key: the seven, and people of the story by the keys the
-- desktop mod has for them, so it draws them too. A version that does not know a key takes the auto rule for it.
avatars.KEYS, avatars.NAMES = { 1, 2, 3, 4, 5, 6, 7, 8, 0x20EE, 0x20FA }, { [8] = "Seymour", [0x20EE] = "Jecht", [0x20FA] = "Braska" }
for key, name in ipairs(avatars.MODELS) do avatars.NAMES[key] = name end
-- A name's colour until its owner's is worked out, which takes too long for a whole room in one frame.
local PLAIN = 0xD8D8D8FF
-- With one of these a player is not to be seen in the field, whatever place the pose has.
local AWAY = Pose.BATTLE + Pose.LOADING + Pose.NO_PLAYER
-- Whom a scene moves faster than this (units a second) it puts there, and they do not run.
local LEAP = 300

-- room: a lib/room.lua room with the Pose's channel opened. make: ffxu.field.figure. moved(): somebody is in another room
-- of the game now.
function avatars.new(room, make, moved)
  local self = setmetatable({ room = room, make = make, moved = moved, auto = 0, autos = {}, figures = {}, last = {},
    -- by member: who is drawn as somebody else (no figure), whose place is a secret (no name, no arrow), and whose figure a
    -- scene of theirs moves; special: any of the three
    hidden = {}, secret = {}, leads = {}, special = {} }, avatars)
  self.hear = function(member, body) self:heard(member, body) end
  return self
end

-- Nobody is there: another room, or none, or a link that is gone. The next poses bring them back.
function avatars:reset()
  self.leads = {}
  self:apart(self.hidden, self.secret)
  if not next(self.last) then return end
  for _, f in pairs(self.figures) do f.handle:remove() end
  self.figures, self.last = {}, {}
end

-- A member is gone from the room.
function avatars:drop(id)
  if self.figures[id] then self.figures[id].handle:remove() end
  self.figures[id], self.last[id], self.leads[id], self.special[id] = nil, nil, nil, nil
end

-- Marks a member as special or as one like all others, whose figure is then set anew: no model is number 0.
local function mark(self, id)
  local special = self.hidden[id] or self.secret[id] or self.leads[id] ~= nil or nil
  local f = self.figures[id]
  if f and self.special[id] and not special then f.model, f.drawn = 0, nil end
  self.special[id] = special
end

-- Others are drawn as somebody else, or a secret, from now on: sets by member. Everybody is looked at again.
function avatars:apart(hidden, secret)
  self.hidden, self.secret, self.seen = hidden, secret, nil
  for _, of in ipairs{ hidden, secret, self.special } do for id in pairs(of) do mark(self, id) end end
end

-- A scene moves a member's figure, not their poses: row is where it has them now (lib/scene_mirror.lua). Nil: their poses do.
function avatars:lead(id, row)
  local was, member, p, f = self.leads[id], self.room.members and self.room.members[id], self.last[id], self.figures[id]
  self.leads[id] = row
  mark(self, id)
  if not (member and p and f) then return end
  if (was and was.hidden) ~= (row and row.hidden) or (was == nil) ~= (row == nil) then self:show(member, p) end
  if not row then return end
  local speed, ms = 0, was and row.t - was.t or 0
  if ms > 0 then speed = math.sqrt((row.x - was.x) ^ 2 + (row.z - was.z) ^ 2) * 1000 / ms end
  if speed > LEAP then speed = 0 end
  f.handle:pose({ t = row.t, room = self.here, x = row.x, y = row.y, z = row.z, facing = row.yaw, speed = speed, gait = -1 })
end

-- The key our own pose carries. choice: the player's (one of KEYS; anything else is Auto).
function avatars:ours(choice) return avatars.NAMES[choice] and choice or self.auto end

-- Draws our own character as the others see us, over whatever another mod or a setting makes of it: key, or nil for what it
-- was before. FFXU keeps that, and gives it back by itself should this mod stop.
function avatars:wear(key)
  if key == self.worn then return end
  self.worn = key
  local ok, why = ffxu.field.override_leader_model(key and avatars.NAMES[key])
  if not ok then ffxu.log(why) end
end

-- The room of the game a member's last pose names, or nil.
function avatars:room_of(id) return self.last[id] and self.last[id].room end

-- The newest message of a member on the Pose's channel: a whole Relayed. One that does not read changes nothing.
function avatars:heard(member, body)
  if member.id == self.room.me then return end
  local r = ffxu.bytes.reader(body)
  r:skip(15) -- type u8, from u32, channel u8, flags u8, seq u64
  local server_ms = tonumber(r:u64())
  local p = Pose.decode(r:bytes(r:u32()))
  if not p then return end
  -- the relay's clock: a sender's own tick may as well count poses (the desktop mod's does)
  p.t = server_ms
  local before = self:room_of(member.id)
  self.last[member.id] = p
  self:show(member, p, true)
  if p.room ~= before then self.moved() end
end

function avatars:color(picked)
  local color = Ink.ready(picked)
  if not color then self.untinted = true end
  return color or PLAIN
end

-- Works out one of the colours that were not ready (`untinted`), for all who picked it.
function avatars:tint()
  local color
  self.untinted = nil
  for _, f in pairs(self.figures) do
    if not Ink.ready(f.picked) then
      if color then self.untinted = true return end
      color = Ink.of(f.picked)
    end
    if f.color == PLAIN and Ink.ready(f.picked) then
      f.color = Ink.ready(f.picked)
      f.handle:set({ color = f.color })
    end
  end
end

-- The same for one who is `special`: walks as a person of the room, is a secret, or plays a scene we watch. figures[id].visible:
-- are they to be seen here, on the map and with what they say? Whether the figure itself is drawn (`drawn`) is another matter.
local function show_special(self, member, p, new, auto)
  local id = member.id
  local f, lead, name = self.figures[id], self.leads[id], member.name
  local visible = p.room == self.here and bit32.band(p.state, AWAY) == 0 and not member.gone
  local drawn = visible and not self.hidden[id]
  if lead then drawn = not lead.hidden end
  if self.secret[id] then visible, name = false, "" end
  if not f and not new then return end
  local model, color = avatars.NAMES[p.model] and p.model or auto, self:color(member.color)
  local spec = { model = model, name = name, color = color, visible = drawn }
  if not f then
    f = { handle = self.make(spec) }
    if not f.handle then return end
    self.figures[id] = f
  elseif f.model ~= model or f.visible ~= visible or f.drawn ~= drawn or f.name ~= name or f.picked ~= member.color then
    f.handle:set(spec)
  end
  f.model, f.name, f.picked, f.color, f.visible, f.drawn = model, name, member.color, color, visible, drawn
  if new and not lead then f.handle:pose(p) end
end

-- Makes, changes and, when p is `new`, moves one member's figure as their newest pose says.
function avatars:show(member, p, new)
  local id, auto = member.id, self.autos[member.id]
  local f = self.figures[id]
  if auto == 0 then -- only watching
    if f then f.handle:remove() self.figures[id] = nil end
    return
  end
  if self.special[id] then return show_special(self, member, p, new, auto) end
  local model = avatars.NAMES[p.model] and p.model or auto
  -- (whose link is lost or away would stand where the last pose left them, as if they were there)
  local visible = p.room == self.here and bit32.band(p.state, AWAY) == 0 and not member.gone
  if not f then
    if not new then return end -- with the next pose
    f = { model = model, name = member.name, picked = member.color, color = self:color(member.color), visible = visible }
    f.handle = self.make(f)
    if not f.handle then return end -- refused: the next pose asks again
    self.figures[id] = f
  elseif f.model ~= model or f.visible ~= visible or f.name ~= member.name or f.picked ~= member.color then
    f.model, f.name, f.picked, f.color, f.visible = model, member.name, member.color, self:color(member.color), visible
    f.handle:set(f)
  end
  if new then f.handle:pose(p) end
end

-- Is there a reason to look at everybody? We are somewhere else, or the members or their records changed.
function avatars:stale(here) return self.here ~= here or self.seen ~= self.room.version end

-- Looks at everybody: whom each walks as, and who is to be seen from `here`, the room we are in.
function avatars:look(here)
  local room, place, last = self.room, 0, self.last
  self.here, self.seen, self.auto = here, room.version, 0
  for _, id in ipairs(room.order) do
    local member, auto = room.members[id], 0
    if not member.spectator then
      auto = place % #avatars.MODELS + 1
      place = place + 1
    end
    self.autos[id] = auto
    if id == room.me then self.auto = auto end
    if last[id] then self:show(member, last[id]) end
  end
end

-- Reads up to `most` new poses (the others wait their turn); answers how many it read. Only after a look at who is there.
function avatars:read(most) return self.room:newest(Pose.CHANNEL, self.hear, most) end

return avatars
