-- The others in the room as figures in the field (API 60): one a member, made with the first pose that reads and moved by
-- the ones after it. FFXU plays the poses out smoothly and hides every figure in our own battles, scenes and loads; who is
-- drawn as whom, and who is somewhere else, is decided here.
--
-- Whom a member walks as: the model their own pose names when it is one of the seven, else the auto rule all clients share,
-- so that everybody sees the same: the place among those who play, in join order, round the seven.
local Pose = require("lib.pose")
local avatars = {}
avatars.__index = avatars

-- What the lobby offers; the place in the list is the model's key.
avatars.MODELS = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
-- With one of these a player is not to be seen in the field, whatever place the pose has.
local AWAY = Pose.BATTLE + Pose.LOADING + Pose.NO_PLAYER

-- room: a lib/room.lua room with the Pose's channel opened. make: ffxu.field.figure. moved(): somebody is in another room
-- of the game now.
function avatars.new(room, make, moved)
  local self = setmetatable({ room = room, make = make, moved = moved, auto = 0, figures = {}, last = {} }, avatars)
  self.hear = function(member, body) self:heard(member, body) end
  return self
end

-- Nobody is there: another room, or none, or a link that is gone. The next poses bring them back.
function avatars:reset()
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
  p.t, p.fresh = server_ms, true
  local before = self:room_of(member.id)
  self.last[member.id] = p
  if p.room ~= before then self.moved() end
end

-- Makes, changes and moves one member's figure as its newest pose says.
function avatars:show(member, p, model, here)
  local f = self.figures[member.id]
  if model == 0 then -- only watching
    if f then f.handle:remove() self.figures[member.id] = nil end
    return
  end
  local visible = p.room == here and bit32.band(p.state, AWAY) == 0
  if not f then
    if not p.fresh then return end -- refused before: the next pose asks again
    f = { model = model, name = member.name, color = member.color, visible = visible }
    f.handle = self.make(f)
    if not f.handle then p.fresh = false return end
    self.figures[member.id] = f
  elseif f.model ~= model or f.visible ~= visible or f.name ~= member.name or f.color ~= member.color then
    f.model, f.name, f.color, f.visible = model, member.name, member.color, visible
    f.handle:set(f)
  end
  if p.fresh then
    f.handle:pose(p)
    p.fresh = false
  end
end

-- Once a frame. here: the room we are in. most: how many new poses to read now (the others wait their turn).
function avatars:tick(here, most)
  local room, place = self.room, 0
  room:newest(Pose.CHANNEL, self.hear, most)
  self.auto = 0
  for _, id in ipairs(room.order) do
    local member, auto = room.members[id], 0
    if not member.spectator then
      auto = place % #avatars.MODELS + 1
      place = place + 1
    end
    if id == room.me then self.auto = auto end
    local p = self.last[id]
    if p then self:show(member, p, auto > 0 and avatars.MODELS[p.model] and p.model or auto, here) end
  end
end

return avatars
