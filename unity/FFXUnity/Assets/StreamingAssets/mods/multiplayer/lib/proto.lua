-- The relay's messages, as a client reads and writes them (its protocol document, sections 2 and 7). One table of fields
-- a type: proto.encode(message) gives a frame body, proto.decode(body) a message, a plain table with `type` (the name).
-- Both answer nil and why for what does not fit, and never raise: a peer's bytes cannot stop the mod.
--
-- The link itself (Hello, Welcome, Ping, Pong, Ack, Resume, Bye, ReportLink) is FFXU's: ffxu.net refuses those types and
-- never hands one over, so they are not here.
local bytes = ffxu.bytes
local proto = {}

-- Relay targets and flags.
proto.OTHERS, proto.EVERYONE = 0, 0xFFFFFFFF
proto.STICKY, proto.LOG, proto.ECHO = 1, 2, 4

-- Field kinds: u8 u16 u32; u64 (text: a Lua number holds 53 bits); flag (one byte, 0 or 1, a boolean here); str (u16
-- length, UTF-8; `max` bytes); bytes (u32 length, raw; `max` bytes); a list { "u8" or "u16" count, of fields }.
local MEMBER = {
  { "id", "u32" }, { "name", "str" }, { "color", "u32" }, { "ready", "u8" }, { "role", "u8" }, { "spectator", "flag" },
  { "ping_ms", "u16" },
}
local ROOM = {
  { "code", "str" }, { "name", "str" }, { "mode", "u8" }, { "players", "u8" }, { "max_players", "u8" }, { "locked", "flag" },
}
local LINK = { { "id", "u32" }, { "ping_ms", "u16" }, { "jitter_ms", "u16" }, { "state", "u8" } }
local SETTINGS = { "settings", "bytes", max = 4096 }
local SCOPE, CTX = { "scope", "u16" }, { "ctx", "bytes", max = 32 }

-- (a type's number, its name, its fields)
local TYPES = {
  -- client to server
  { 0x02, "ListRooms", {} },
  { 0x03, "CreateRoom", { { "name", "str", max = 128 }, { "password", "str", max = 128 }, { "mode", "u8" },
    { "max_players", "u8" }, SETTINGS } },
  { 0x04, "JoinRoom", { { "code", "str" }, { "password", "str", max = 128 }, { "spectator", "flag" } } },
  { 0x05, "LeaveRoom", {} },
  { 0x06, "Relay", { { "channel", "u8" }, { "target", "u32" }, { "flags", "u8" }, { "payload", "bytes", max = 1048549 } } },
  { 0x08, "SetState", { { "ready", "u8" }, { "role", "u8" } } },
  { 0x09, "UpdateRoom", { { "mode", "u8" }, SETTINGS } },
  { 0x0A, "TransferHost", { { "to", "u32" } } },
  { 0x0B, "Kick", { { "who", "u32" } } },
  { 0x17, "HostCtx", { SCOPE, CTX } },
  { 0x18, "HostAnswer", { SCOPE, { "epoch", "u32" }, { "offer", "u16" }, { "answer", "u8" }, { "why", "u8" }, CTX } },
  { 0x19, "HostAlive", { SCOPE, { "nonce", "u32" } } },
  -- server to client
  { 0x82, "RoomList", { { "rooms", ROOM, count = "u16" } } },
  { 0x83, "RoomJoined", { { "code", "str" }, { "name", "str" }, { "mode", "u8" }, { "max_players", "u8" }, { "host", "u32" },
    { "you", "u32" }, SETTINGS, { "members", MEMBER, count = "u8" } } },
  { 0x84, "MemberJoined", { { "member", MEMBER } } },
  { 0x85, "MemberLeft", { { "id", "u32" }, { "reason", "u8" } } },
  { 0x86, "MemberUpdated", { { "member", MEMBER } } },
  { 0x87, "HostChanged", { { "host", "u32" } } },
  { 0x88, "RoomUpdated", { { "mode", "u8" }, SETTINGS } },
  { 0x89, "Relayed", { { "from", "u32" }, { "channel", "u8" }, { "flags", "u8" }, { "seq", "u64" }, { "server_ms", "u64" },
    { "payload", "bytes" } } },
  { 0x8B, "Error", { { "code", "u16" }, { "message", "str" } } },
  { 0x8C, "RoomLeft", { { "reason", "u8" } } },
  { 0x8D, "ReplayDone", { { "seq", "u64" } } },
  { 0x93, "MemberLink", { { "id", "u32" }, { "state", "u8" }, { "grace_left_ms", "u32" } } },
  { 0x94, "LinkTable", { { "members", LINK, count = "u8" } } },
  { 0x9B, "HostPending", { SCOPE, { "epoch", "u32" }, { "reason", "u8" }, { "from", "u32" }, { "to", "u32" }, { "budget_ms", "u32" } } },
  { 0x9C, "HostOffer", { SCOPE, { "epoch", "u32" }, { "offer", "u16" }, { "answer_ms", "u32" }, CTX } },
  { 0x9D, "HostSettled", { SCOPE, { "epoch", "u32" }, { "outcome", "u8" }, { "host", "u32" }, { "why", "u8" }, CTX } },
  { 0x9E, "HostProbe", { SCOPE, { "nonce", "u32" } } },
}

local by_id, by_name = {}, {}
for _, t in ipairs(TYPES) do
  local entry = { id = t[1], name = t[2], fields = t[3] }
  by_id[t[1]], by_name[t[2]] = entry, entry
end

-- The type byte of a message's name, or nil.
function proto.id(name) return by_name[name] and by_name[name].id end

local BITS = { u8 = 0xFF, u16 = 0xFFFF, u32 = 0xFFFFFFFF }

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end

local write_fields

-- Writes one value; answers why not, or nil.
local function write(w, field, value)
  local kind = field[2]
  if BITS[kind] then
    if not whole(value, BITS[kind]) then return "is not a " .. kind end
    w[kind](w, value)
  elseif kind == "flag" then
    if type(value) ~= "boolean" then return "is not true or false" end
    w:u8(value and 1 or 0)
  elseif kind == "u64" then
    -- digits, at most 2^64 - 1 (as text of one length, digits sort as numbers do)
    if type(value) ~= "string" or not value:match("^%d+$") then return "is not a u64 in digits" end
    local digits = value:match("^0*(%d+)$")
    if #digits > 20 or (#digits == 20 and digits > "18446744073709551615") then return "is over 64 bits" end
    w:u64(digits)
  elseif kind == "str" then
    if type(value) ~= "string" then return "is not text" end
    local most = field.max or 1024
    if #value > most or #bytes.to_utf8(value) > most then return "is over " .. most .. " bytes" end
    w:str16(value)
  elseif kind == "bytes" then
    if type(value) ~= "string" then return "is not a byte string" end
    if field.max and #value > field.max then return "is over " .. field.max .. " bytes" end
    w:u32(#value)
    if not pcall(w.bytes, w, value) then return "is not a byte string (0-255 a character)" end
  else
    if type(value) ~= "table" then return "is not a table" end
    if not field.count then return write_fields(w, kind, value) end
    if #value > BITS[field.count] then return "has too many entries" end
    w[field.count](w, #value)
    for i = 1, #value do
      if type(value[i]) ~= "table" then return "entry " .. i .. " is not a table" end
      local why = write_fields(w, kind, value[i])
      if why then return "entry " .. i .. ": " .. why end
    end
  end
end

write_fields = function(w, fields, from)
  for i = 1, #fields do
    local field = fields[i]
    local why = write(w, field, from[field[1]])
    if why then return field[1] .. " " .. why end
  end
end

-- The frame body of a message { type = "JoinRoom", ... }, or nil and why. `scope` is 0 when it is not given (the only one
-- there is).
function proto.encode(message)
  local entry = by_name[message.type]
  if not entry then return nil, "no message type " .. tostring(message.type) end
  local w = bytes.writer()
  w:u8(entry.id)
  for i = 1, #entry.fields do
    local field = entry.fields[i]
    local value = message[field[1]]
    if value == nil and field == SCOPE then value = 0 end
    local why = write(w, field, value)
    if why then return nil, entry.name .. ": " .. field[1] .. " " .. why end
  end
  return w:str()
end

local read_fields

local function read(r, field)
  local kind = field[2]
  if BITS[kind] or kind == "u64" then return r[kind](r) end
  if kind == "flag" then
    local v = r:u8()
    if v > 1 then return nil, field[1] .. " is " .. v .. ", not 0 or 1" end
    return v == 1
  end
  if kind == "str" then return r:str16() end
  if kind == "bytes" then return r:bytes(r:u32()) end
  if not field.count then return read_fields(r, kind, {}) end
  local list, n = {}, r[field.count](r)
  for i = 1, n do
    local entry, why = read_fields(r, kind, {})
    if not entry then return nil, why end
    if not r:ok() then return nil, "it is cut short" end -- a count that lies does not run on
    list[i] = entry
  end
  return list
end

read_fields = function(r, fields, into)
  for i = 1, #fields do
    local value, why = read(r, fields[i])
    if value == nil then return nil, why end
    into[fields[i][1]] = value
  end
  return into
end

-- The message in a frame body, or nil and why. A type this mod does not use is nil, "unknown", its number: skip it. Bytes
-- missing or left over are an error, as the relay's document has it.
function proto.decode(body)
  if #body == 0 then return nil, "it is empty" end
  local r = bytes.reader(body)
  local id = r:u8()
  local entry = by_id[id]
  if not entry then return nil, "unknown", id end
  local message, why = read_fields(r, entry.fields, { type = entry.name })
  if not r:ok() then return nil, entry.name .. ": it is cut short or its text is not UTF-8" end
  if not message then return nil, entry.name .. ": " .. why end
  if r:left() > 0 then return nil, entry.name .. ": " .. r:left() .. " bytes too many" end
  return message
end

-- A RoomList body, read in slices: it is one message however long the list is. Gives { rooms, total } with nothing read yet
-- (`max` rooms of it at most will be), or nil and why; list:read(n) reads n rooms more and answers true when that was the
-- last, false when there are more, nil and why when the body does not read.
local list = {}
list.__index = list

function proto.rooms(body, max)
  local r = bytes.reader(body)
  if r:u8() ~= by_name.RoomList.id then return nil, "it is no room list" end
  local total = r:u16()
  if not r:ok() then return nil, "it is cut short" end
  return setmetatable({ reader = r, rooms = {}, total = total, most = math.min(total, max) }, list)
end

function list:read(n)
  local r, rooms = self.reader, self.rooms
  for i = #rooms + 1, math.min(#rooms + n, self.most) do
    local room, why = read_fields(r, ROOM, {})
    if not r:ok() then return nil, "it is cut short or its text is not UTF-8" end
    if not room then return nil, why end
    rooms[i] = room
  end
  return #rooms >= self.most
end

return proto
