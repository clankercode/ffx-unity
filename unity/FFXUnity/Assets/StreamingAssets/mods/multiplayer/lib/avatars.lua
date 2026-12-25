-- The others in the room as figures in the field (API 60): one a member, made with the first pose that reads and moved by
-- the ones after it. FFXU plays the poses out smoothly and hides every figure in our own battles, scenes and loads; who is
-- drawn as whom, and who is somewhere else, is decided here.
--
-- Whom a member walks as: the model their own pose names when it is one of the seven, else the auto rule all clients share,
-- so that everybody sees the same: the place among those who play, in join order, round the seven. So when somebody leaves,
-- each player after them moves up one, once; to keep the old one here would show another figure than all others see.
local Pose = require("lib.pose")
local Ink = require("lib.ink")
local avatars = {}
avatars.__index = avatars

-- What the lobby offers; the place in the list is the model's key.
avatars.MODELS = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
-- A name's colour until its owner's is worked out, which takes too long for a whole room in one frame.
local PLAIN = 0xD8D8D8FF
-- With one of these a player is not to be seen in the field, whatever place the pose has.
local AWAY = Pose.BATTLE + Pose.LOADING + Pose.NO_PLAYER

-- room: a lib/room.lua room with the Pose's channel opened. make: ffxu.field.figure. moved(): somebody is in another room
-- of the game now.
function avatars.new(room, make, moved)
  local self = setmetatable({ room = room, make = make, moved = moved, auto = 0, autos = {}, figures = {}, last = {} }, avatars)
  self.hear = function(member, body) self:heard(member, body) end
  return self
end

-- Nobody is there: another room, or none, or a link that is gone. The next poses bring them back.
function avatars:reset()
  self.seen = nil
  if not next(self.last) then return end
  for _, f in pairs(self.figures) do f.handle:remove() end
  self.figures, self.last = {}, {}
end

-- A member is gone from the room.
function avatars:drop(id)
  if self.figures[id] then self.figures[id].handle:remove() end
  self.figures[id], self.last[id] = nil, nil
end

-- The key our own pose carries. choice: the player's (1 to 7; anything else is Auto).
function avatars:ours(choice) return avatars.MODELS[choice] and choice or self.auto end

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

-- Makes, changes and, when p is `new`, moves one member's figure as their newest pose says.
function avatars:show(member, p, new)
  local id, auto = member.id, self.autos[member.id]
  local f = self.figures[id]
  if auto == 0 then -- only watching
    if f then f.handle:remove() self.figures[id] = nil end
    return
  end
  local model = avatars.MODELS[p.model] and p.model or auto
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
