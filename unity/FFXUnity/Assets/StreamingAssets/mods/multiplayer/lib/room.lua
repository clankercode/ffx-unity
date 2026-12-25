-- The room as this client knows it, from the relay's messages in the order they came. Plain Lua: nothing here calls
-- ffxu, so the tests drive it with plain tables. It decides nothing about the link and draws nothing.
--
-- Join order on the wire: RoomJoined, the sticky relays, the room's log, ReplayDone, a MemberLink for each member whose
-- link is not up, one HostPending or HostSettled in a handover room, then live messages. `replaying` is true up to
-- ReplayDone.
local room = {}
room.__index = room

room.MODES = { [1] = "Co-op", [2] = "Fiend Master", [3] = "Hunt", [4] = "Wander" }
room.WANDER = 4
room.LINKS = { [0] = "up", [1] = "quiet", [2] = "lost", [3] = "away" }
room.LEFT = { [0] = "left", [1] = "disconnected", [2] = "was removed", [3] = "timed out", [5] = "lost the connection" }
room.CLOSED = { [0] = "You left the room.", [2] = "The host removed you from the room.", [4] = "The room was closed." }

-- FFXU's own channel: one sticky announce a member (lib/ffxu_announce.lua).
room.ANNOUNCE = 0xF0
-- The channels this version drops unread: battles, duels, blitzball duels. A desktop player's challenge then times out.
room.DROPPED = { [3] = true, [9] = true, [10] = true }
-- The longest relay on that channel that is read, header and all: an announce takes some twenty bytes.
room.ANNOUNCE_MOST = 512
-- The channels it sends on, besides those main.lua opens (room:open).
room.SENT = { [room.ANNOUNCE] = true }

-- Room settings: snake_case JSON owned by the game mods. What this version reads, with the default of each (a null, as the
-- desktop mod writes rally_call for "on", is a missing key). A key not here (full_party_scope: its form is not in the
-- relay's document) is kept as it came.
room.DEFAULTS = {
  guest_encounters_off = true, follow_host = true, overworld_fiends = false, hidden_fiends = false, chasing_fiends = true,
  flee_and_overkill_pacing = true, max_fiends = 4, take_turns = false, rally = true, rally_call = true, pursuers = false,
  full_party = false, full_party_no_scale = false, turn_timeout_s = 45, minimap_fiends = true,
  minimap_prey = false, fiend_master = 0,
}
local RANGES = { max_fiends = { 1, 12 }, turn_timeout_s = { 5, 600, zero = true } }

-- Settings from their JSON. `decode` gives a table, or nil for text that is not JSON: then every value is its default.
-- The table read is kept whole, so a key a newer client wrote goes out again as it came.
function room.read_settings(text, decode)
  local raw = decode(text)
  if type(raw) ~= "table" or #raw > 0 then raw = {} end
  local values = {}
  for key, default in pairs(room.DEFAULTS) do
    local v = raw[key]
    if type(v) ~= type(default) then v = default end
    local range = RANGES[key]
    if range and not (v >= range[1] and v <= range[2]) and not (range.zero and v == 0) then v = default end
    values[key] = v
  end
  return { raw = raw, values = values }
end

-- The JSON of `settings` with `changes` made: everything else stays, the unknown keys included. Nil and why when the
-- encoder refuses it (a key nobody here knows whose list holds a null: ffxu.json cannot write that one back).
function room.write_settings(settings, changes, encode)
  local out = {}
  for key, v in pairs(settings and settings.raw or {}) do out[key] = v end
  for key, v in pairs(changes or {}) do out[key] = v end
  return encode(out)
end

-- opts.decode(text), opts.encode(table): JSON. opts.on(event, ...): what changed, once each (all optional).
-- Events: "joined", "ready" (the replay is over), "left" (why, and the name of a room that was closed), "member_joined"
-- (member), "member_left" (member, why), "member" (member), "settings", "host" (id), "error" (code, text), "announce"
-- (member, payload), "pings".
function room.new(opts)
  local self = setmetatable({}, room)
  self.decode, self.encode = opts.decode, opts.encode
  self.on = opts.on or function() end
  self.dropped, self.ignored = 0, 0 -- relays on the dropped channels, and on ones nothing here reads yet
  self.announced = {} -- the members whose announce of this stay has been let through, by id
  self.opened = {} -- the channels of room:open, by number
  self.longest = room.ANNOUNCE_MOST -- no relay longer than this is read, on any channel
  self.waiting = {} -- waiting[player id][channel]: the newest body on an opened channel, not read yet
  self.ending = {} -- the players whose MemberLeft has come and was not read yet, by id
  self.version = 0 -- another number whenever a member comes, goes, has another record, or is cut off or back (member.gone)
  return self
end

-- Opens a channel whose messages each replace the last one of their sender (where they are, the name of their place): to
-- send on, and to read with room:newest. Only bodies of this kind (the payload's first byte) and of `most` bytes at most
-- are kept, one a member, and never decoded here: a flood costs a frame no more than one message of each.
function room:open(channel, kind, most)
  self.opened[channel] = { channel = channel, kind = kind, most = most, any = false, at = 0 }
  self.longest = math.max(self.longest, most)
end

-- What comes on an opened channel is to wait on two others instead (opened too, with numbers no message can name): on
-- `aside` when the payload's second byte is `first`, else on `rest`. So neither kind takes the other's place, and it costs
-- no second look at the message.
function room:split(channel, first, aside, rest)
  local open = self.opened[channel]
  open.first, open.aside, open.rest = first, self.opened[aside], self.opened[rest]
end

-- May a message on an opened channel wait to be read?
function room:waits(channel) return self.opened[channel].any end

-- Calls read(member, body) for each member whose newest message on an opened channel was not read yet; for `most` of them
-- (nil: all), and the next call then goes on with the member after them. Answers how many it read. What came after a
-- MemberLeft that waits itself is not read: it is of the member's next stay, and add() has it looked at then.
function room:newest(channel, read, most)
  local open = self.opened[channel]
  if not open.any then return 0 end
  local waiting, order, ending, n = self.waiting, self.order or {}, self.ending, 0
  for i = 0, #order - 1 do
    local at = (open.at + i) % #order + 1
    local id = order[at]
    local of = waiting[id]
    local body = of and of[channel]
    if body and not ending[id] then
      of[channel] = nil
      read(self.members[id], body)
      n = n + 1
      if n == most then open.at = at return n end
    end
  end
  open.any = false
  return n
end

function room:clear()
  self.code, self.name, self.mode, self.max_players = nil, nil, nil, nil
  self.host, self.me, self.members, self.order = nil, nil, nil, nil
  self.settings_text, self.settings_read = nil, nil
  self.replaying, self.handover, self.pending = nil, nil, nil
end

-- The room's settings, read when somebody asks: a host may send 4 KiB of them hundreds of times a second, and only the
-- last count. Nil outside a room.
function room:settings()
  if not self.settings_read and self.settings_text then
    self.settings_read = room.read_settings(self.settings_text, self.decode)
  end
  return self.settings_read
end

-- In a room?
function room:joined() return self.code ~= nil end
function room:is_host() return self.code ~= nil and self.host == self.me end

-- The members in join order.
function room:list()
  local out = {}
  for i, id in ipairs(self.order or {}) do out[i] = self.members[id] end
  return out
end

function room:count() return self.order and #self.order or 0 end

function room:players()
  local n = 0
  for _, m in pairs(self.members or {}) do if not m.spectator then n = n + 1 end end
  return n
end

local function add(self, m)
  local old = self.members[m.id]
  self.version = self.version + 1
  if not old then
    self.order[#self.order + 1] = m.id
    -- what came before the sender's own arrival was read is looked at (again)
    if self.waiting[m.id] then for channel in pairs(self.waiting[m.id]) do self.opened[channel].any = true end end
  end
  -- a member's record outlives an update, with what other messages said of it
  local member = old or { link = 0, grace_left_ms = 0, gone = false }
  member.id, member.name, member.color, member.ready, member.role = m.id, m.name, m.color, m.ready, m.role
  member.spectator, member.ping_ms = m.spectator, m.ping_ms
  self.members[m.id] = member
  return member, old == nil
end

local take = {}

function take.RoomJoined(self, m)
  self:clear()
  self.code, self.name, self.mode, self.max_players, self.host, self.me = m.code, m.name, m.mode, m.max_players, m.host, m.you
  self.settings_text = m.settings
  self.members, self.order, self.replaying, self.handover = {}, {}, true, false
  for _, member in ipairs(m.members) do add(self, member) end
  self.on("joined")
end

function take.ReplayDone(self)
  if not self.replaying then return end
  self.replaying = false
  self.on("ready")
end

function take.MemberJoined(self, m)
  local member, new = add(self, m.member)
  self.on(new and "member_joined" or "member", member)
end

function take.MemberUpdated(self, m)
  if self.members[m.member.id] then self.on("member", (add(self, m.member))) end
end

function take.MemberLeft(self, m)
  self.ending[m.id] = nil
  local member = self.members[m.id]
  if not member then return end
  self.members[m.id], self.version = nil, self.version + 1
  for i, id in ipairs(self.order) do if id == m.id then table.remove(self.order, i) break end end
  self.on("member_left", member, room.LEFT[m.reason] or "left")
end

function take.MemberLink(self, m)
  local member = self.members[m.id]
  if not member then return end
  member.link, member.grace_left_ms = m.state, m.grace_left_ms
  -- lost or away: still in the room, but nothing of them comes (a quiet link is only late)
  local gone = m.state >= 2
  if gone ~= member.gone then member.gone, self.version = gone, self.version + 1 end
  self.on("member", member)
end

-- Pings only: a table is not counted by the relay, so its link states may be older than the last MemberLink.
function take.LinkTable(self, m)
  for _, row in ipairs(m.members) do
    local member = self.members[row.id]
    if member then member.ping_ms = row.ping_ms end
  end
  self.on("pings")
end

-- A room without handover: the relay names the next host itself.
function take.HostChanged(self, m)
  self.host = m.host
  self.on("host", m.host)
end

function take.RoomUpdated(self, m)
  self.mode, self.settings_text, self.settings_read = m.mode, m.settings, nil
  self.on("settings")
end

function take.Relayed(self, m)
  if room.DROPPED[m.channel] then self.dropped = self.dropped + 1 return end
  local member = self.members[m.from]
  if m.channel == room.ANNOUNCE and member then self.on("announce", member, m.payload) return end
  self.ignored = self.ignored + 1
end

local JOINED, LEFT_ROOM, MEMBER_LEFT, RELAYED = 0x83, 0x8C, 0x85, 0x89
local ANNOUNCE, DROPPED = room.ANNOUNCE, room.DROPPED
-- Where the payload of a Relayed begins: after its type u8, from u32, channel u8, flags u8, seq u64, server_ms u64 and length u32.
-- (and its second byte)
local PAYLOAD, SECOND = 28, 29
-- A MemberLeft's length: type u8, id u32, reason u8.
local LEAVING = 6

-- Looks at the first bytes of a body as it comes, in the order they come. True and its type for one that nothing here
-- reads, which is counted and never decoded: a room of eight sends some hundred poses a second, and a member may send
-- what it likes. A body on an opened channel waits for room:newest instead, in place of its sender's last (a third true
-- says so). Of FFXU's own channel one short relay a member and stay gets through, whatever is in it. Else false, its type,
-- and the u32 after it: the player's id in every message about one member.
function room:skim(body)
  -- type u8, then a player's id u32 (Relayed, MemberLeft), then the channel u8 (Relayed); unicode() gives a 255 as it is
  local kind, a, b, c, d, channel = body:unicode(1, 6)
  if kind == RELAYED and channel ~= ANNOUNCE then
    local open = self.opened[channel]
    if open and #body <= open.most then
      local payload, second = body:unicode(PAYLOAD, SECOND)
      if payload == open.kind then
        local id = a + b * 0x100 + c * 0x10000 + d * 0x1000000
        local of = self.waiting[id]
        if not of then of = {} self.waiting[id] = of end
        if open.first then open = second == open.first and open.aside or open.rest end
        of[open.channel], open.any = body, true
        return true, kind, true
      end
    end
    if DROPPED[channel] then self.dropped = self.dropped + 1
    else self.ignored = self.ignored + 1 end
    return true, kind
  end
  local id = d and a + b * 0x100 + c * 0x10000 + d * 0x1000000
  if kind == RELAYED then
    if #body > room.ANNOUNCE_MOST or self.announced[id] then
      self.ignored = self.ignored + 1
      return true, kind
    end
    self.announced[id] = true
  elseif kind == MEMBER_LEFT and id then
    -- (one of another length will not read, so it ends no stay: nothing may wait for it)
    self.announced[id], self.waiting[id], self.ending[id] = nil, nil, #body == LEAVING or nil
  elseif kind == JOINED or kind == LEFT_ROOM then
    self.announced, self.waiting, self.ending = {}, {}, {}
  end
  return false, kind, id
end

function take.RoomLeft(self, m)
  local closed = m.reason == 4 and self.name or nil
  self:clear()
  self.on("left", room.CLOSED[m.reason] or "You are out of the room.", closed)
end

-- One message of the relay's. True when it was the room's (used, or lawfully ignored); false for another module's.
function room:take(m)
  if m.type == "Error" then self.on("error", m.code, m.message) return true end
  local f = take[m.type]
  if not f then return false end
  if self.code or m.type == "RoomJoined" then f(self, m) end
  return true
end

-- The session is gone, and the room with it (the relay's ids mean nothing in the next one).
function room:lost(why)
  if not self.code then return end
  self:clear()
  self.on("left", why)
end

-- A relay message to send, or nil and why: this version sends on its own channel and the opened ones alone.
function room:relay(channel, target, flags, payload)
  if not self.code then return nil, "not in a room" end
  if not room.SENT[channel] and not self.opened[channel] then return nil, "this version sends nothing on channel " .. channel end
  return { type = "Relay", channel = channel, target = target, flags = flags, payload = payload }
end

return room
