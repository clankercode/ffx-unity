-- The name of the place each member is in, for the window alone: a Place (channel 2, kind 10) is u8 10, u16 room, u16
-- length, then so many bytes of UTF-8. Nothing is ever decided by one: anybody may write anything into it.
--
-- It goes out on joining and on each change of room, and the relay does not keep it. So of who was there before us we know
-- the room (from the pose, which the relay does keep) and the name only when that room is ours too.
local place = { CHANNEL = 2, KIND = 10, NAME_MOST = 96 }
-- The longest message read, its 27 bytes of header and all: what a later version adds behind the name does no harm.
place.MOST = 256
-- A place the link refused is tried again after this long.
local AGAIN_MS = 250
place.__index = place

-- The first NAME_MOST bytes of a name at most, never half a letter: a byte of 10xxxxxx goes on with the letter before it.
local function cut(bytes)
  if #bytes <= place.NAME_MOST then return bytes end
  local n = place.NAME_MOST
  while n > 0 and bit32.band(bytes:unicode(n + 1), 0xC0) == 0x80 do n = n - 1 end
  return bytes:sub(1, n)
end

-- A name as the window has room for on one line: LINE letters at most, never half of a UTF-16 pair.
local LINE = 60
local function line(name)
  if #name <= LINE then return name end
  local n = LINE - 1
  if bit32.band(name:unicode(n), 0xFC00) == 0xD800 then n = n - 1 end
  return name:sub(1, n) .. "\u{2026}"
end

-- The payload for a room's number and name.
function place.encode(room, name)
  local w, bytes = ffxu.bytes.writer(), cut(ffxu.bytes.to_utf8(name))
  w:u8(place.KIND)
  w:u16(room)
  w:u16(#bytes)
  w:bytes(bytes)
  return w:str()
end

-- What a letter that is none is shown as: a control character, and what ends a line or a paragraph, as a space; the marks
-- nobody sees, which turn the text around or join it, as nothing. Every letter is looked up in here: the classes of a
-- pattern go by a letter's low byte, so "%c" takes the Japanese comma, U+3001, for a control character.
local SHOWN = {
  ["\u{2028}"] = " ", ["\u{2029}"] = " ", ["\u{0}"] = " ", ["\u{1}"] = " ", ["\u{2}"] = " ", ["\u{3}"] = " ",
  ["\u{4}"] = " ", ["\u{5}"] = " ", ["\u{6}"] = " ", ["\u{7}"] = " ", ["\u{8}"] = " ", ["\u{9}"] = " ",
  ["\u{A}"] = " ", ["\u{B}"] = " ", ["\u{C}"] = " ", ["\u{D}"] = " ", ["\u{E}"] = " ", ["\u{F}"] = " ",
  ["\u{10}"] = " ", ["\u{11}"] = " ", ["\u{12}"] = " ", ["\u{13}"] = " ", ["\u{14}"] = " ", ["\u{15}"] = " ",
  ["\u{16}"] = " ", ["\u{17}"] = " ", ["\u{18}"] = " ", ["\u{19}"] = " ", ["\u{1A}"] = " ", ["\u{1B}"] = " ",
  ["\u{1C}"] = " ", ["\u{1D}"] = " ", ["\u{1E}"] = " ", ["\u{1F}"] = " ", ["\u{7F}"] = " ", ["\u{80}"] = " ",
  ["\u{81}"] = " ", ["\u{82}"] = " ", ["\u{83}"] = " ", ["\u{84}"] = " ", ["\u{85}"] = " ", ["\u{86}"] = " ",
  ["\u{87}"] = " ", ["\u{88}"] = " ", ["\u{89}"] = " ", ["\u{8A}"] = " ", ["\u{8B}"] = " ", ["\u{8C}"] = " ",
  ["\u{8D}"] = " ", ["\u{8E}"] = " ", ["\u{8F}"] = " ", ["\u{90}"] = " ", ["\u{91}"] = " ", ["\u{92}"] = " ",
  ["\u{93}"] = " ", ["\u{94}"] = " ", ["\u{95}"] = " ", ["\u{96}"] = " ", ["\u{97}"] = " ", ["\u{98}"] = " ",
  ["\u{99}"] = " ", ["\u{9A}"] = " ", ["\u{9B}"] = " ", ["\u{9C}"] = " ", ["\u{9D}"] = " ", ["\u{9E}"] = " ",
  ["\u{9F}"] = " ", ["\u{200B}"] = "", ["\u{200C}"] = "", ["\u{200D}"] = "", ["\u{200E}"] = "", ["\u{200F}"] = "",
  ["\u{202A}"] = "", ["\u{202B}"] = "", ["\u{202C}"] = "", ["\u{202D}"] = "", ["\u{202E}"] = "", ["\u{2060}"] = "",
  ["\u{2061}"] = "", ["\u{2062}"] = "", ["\u{2063}"] = "", ["\u{2064}"] = "", ["\u{2066}"] = "", ["\u{2067}"] = "",
  ["\u{2068}"] = "", ["\u{2069}"] = "", ["\u{FEFF}"] = "",
}

-- { room, name } of a payload, the name on one line; nil for one that is cut short, too long or not UTF-8.
function place.decode(payload)
  local r = ffxu.bytes.reader(payload)
  local kind, room, size = r:u8(), r:u16(), r:u16()
  if not r:ok() or kind ~= place.KIND or size > place.NAME_MOST then return nil end
  local bytes = r:bytes(size)
  local name = r:ok() and ffxu.bytes.from_utf8(bytes)
  if not name then return nil end
  return { room = room, name = (name:gsub(".", SHOWN)) }
end

-- room: a lib/room.lua room with the channel opened. send(message): true when the link took it. changed(): somebody's
-- place is another one now.
function place.new(room, send, changed)
  local self = setmetatable({ room = room, send = send, changed = changed, of = {} }, place)
  self.hear = function(member, body) self:heard(member, body) end
  return self
end

-- Another room of players, or none: nobody's place is known, and they do not know ours. here: the game's room we are in.
function place:reset(here) self.of, self.here, self.said, self.next_ms = {}, here, nil, nil end

function place:drop(id) self.of[id] = nil end

-- The game's room has loaded. Its number alone turns earlier, while the name is still the last room's.
function place:enter(here) self.here = here end

-- The newest message of a member on the channel: a whole Relayed.
function place:heard(member, body)
  if member.id == self.room.me then return end
  local r = ffxu.bytes.reader(body)
  r:skip(23) -- type u8, from u32, channel u8, flags u8, seq u64, server_ms u64
  local p = place.decode(r:bytes(r:u32()))
  if not p then return end
  p.name = line(p.name)
  self.of[member.id] = p
  self.changed()
end

-- Once a frame: reads `most` of what came, and says our place when the others have not heard it. A name that is put right
-- after the room has loaded is said again; a room without a name is not said.
function place:tick(now, at, most)
  if most > 0 then self.room:newest(place.CHANNEL, self.hear, most) end
  local name = at.name
  if name == "" or at.id ~= self.here or self.said == name and self.said_room == at.id then return end
  if self.next_ms and now < self.next_ms then return end
  self.next_ms = now + AGAIN_MS
  local message = self.room:relay(place.CHANNEL, 0, 0, place.encode(at.id, name))
  if message and self.send(message) then self.said, self.said_room, self.next_ms = name, at.id, nil end
end

-- For the window: the name of a member's place (or that it has none yet), and whether they are where we are and can be
-- seen. at: the game's room we are in. posed: the room their last pose names, if one came; it is never older than their
-- place by much, and the place may be another room's by then.
function place:where(member, at, posed)
  if member.id == self.room.me then return at.name, false end
  local p = self.of[member.id]
  local room = posed or p and p.room
  if not room then return "Unknown", false end
  local ours = room == at.id
  local here = ours and not member.gone
  if p and p.room == room and p.name ~= "" then return p.name, here end
  return ours and at.name or "Elsewhere", here
end

return place
