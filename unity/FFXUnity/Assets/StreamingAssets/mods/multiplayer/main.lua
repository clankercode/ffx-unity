-- FFXU's own Lua mod (lane B604, API 58): multiplayer over an ffx-multiplayer relay. This slice is the lobby.
-- This file joins the parts: the link (ffxu.net), the messages (lib/proto), the room (lib/room, lib/handover,
-- lib/ffxu_announce) and the window (lib/lobby). Nothing connects before the player presses Connect.
local proto = require("lib.proto")
local Room = require("lib.room")
local Handover = require("lib.handover")
local Announce = require("lib.ffxu_announce")
local Lobby = require("lib.lobby")

-- What a frame may do, so that a busy room or a flood stays far under the handler's 2 ms: take this many frames from the
-- link, read this many messages. Relays nothing here reads are counted from their first bytes and never decoded.
local TAKE, READ = 64, 8
-- The room list is one message however many rooms there are: it is read over several frames, and only so far.
local ROOMS, ROOMS_A_SLICE = 64, 8
local BOOT, HANDOVER = 2, 4

local app = { rooms = {}, more_rooms = 0 }
local link, session, queue, joining, leave_why, hung_up = nil, 0, {}, nil, nil, false
local room, handover, announce, lobby, mode

local function send(message)
  if not link then return false, "closed" end
  local body, why = proto.encode(message)
  if not body then return false, why end
  return link:send(body)
end

-- Settings are JSON in UTF-8 bytes.
local function from_json(bytes)
  local text = ffxu.bytes.from_utf8(bytes)
  return text and ffxu.json.decode(text)
end
local function to_json(value)
  local text, why = ffxu.json.encode(value)
  if not text then return nil, why end
  return ffxu.bytes.to_utf8(text)
end

local function say(text)
  app.notice = text
  lobby:changed()
end

local function ask(message, doing)
  local ok, why = send(message)
  if ok then
    joining = doing
    say(doing)
  else
    say("Not sent: " .. tostring(why))
  end
  return ok
end

-- ---- the room's events ----------------------------------------------------------------------------------------------

local on = {}

function on.joined()
  mode = room.mode
  joining, leave_why = nil, nil
  handover:reset()
  announce:reset()
  app.notice = nil
  ffxu.log("joined room " .. room.code .. " (" .. (Room.MODES[room.mode] or "?") .. "), " .. #room:list() .. " in it")
end

function on.ready()
  announce:say()
  announce:expect()
end

-- A Wander room may turn into a shared-battle one while we are in it: the same wait, from that moment. Only a change of
-- mode starts it, not a player who joins later: else one desktop player could empty a room of FFXU's.
function on.settings()
  if room.mode ~= mode and not room.replaying then announce:expect() end
  mode = room.mode
end

function on.left(why)
  handover:reset()
  announce:reset()
  why, leave_why = leave_why or why, nil
  ffxu.log("out of the room: " .. why)
  app.notice = why
  app.refresh()
end

function on.error(code, text)
  ffxu.log("the relay refused (" .. code .. "): " .. text)
  joining = nil
  app.notice = Lobby.ERRORS[code] or ("The relay says: " .. text)
end

function on.member_joined(member)
  ffxu.log(member.name .. " joined")
end
function on.member_left(member, why) ffxu.log(member.name .. " " .. why) end
function on.pending(why) app.notice = why end
function on.settled() app.notice = nil end

function on.announce(member, payload)
  if announce:heard(member, payload) then ffxu.log(member.name .. " plays FFXU") end
end

room = Room.new{ decode = from_json, encode = to_json, on = function(event, a, b)
  if on[event] then on[event](a, b) end
  lobby:changed()
end }
handover = Handover.new(room, send)
announce = Announce.new(room, send, ffxu.clock.ms, function(why)
  leave_why = why
  send({ type = "LeaveRoom" })
end)

-- ---- what the window's buttons do -----------------------------------------------------------------------------------

app.room = room

-- The link's state for the window: "off", or ffxu.net's own.
function app.state() return link and (link:state()) or "off" end
function app.busy() return joining ~= nil end

function app.connect(name, color)
  if link then return end
  local why
  link, why = ffxu.net.connect{ name = name, color = color, features = BOOT + HANDOVER }
  if not link then
    link = nil -- it answers false
    return say("Not connected: " .. why .. ".")
  end
  session, queue, joining, hung_up = 0, {}, nil, false
  app.handle = ""
  say(nil)
end

function app.disconnect()
  if not link then return end
  hung_up = true
  link:close()
end

function app.refresh()
  if link and not room:joined() then send({ type = "ListRooms" }) end
end

local function wander(code)
  for _, r in ipairs(app.rooms) do if r.code == code then return r.mode == Room.WANDER end end
  return true -- not in the list read: the room itself will say
end

function app.join(code, password)
  code = code:gsub("%s", ""):upper()
  if not code:match("^%u%u%u%u$") then return say("A room code is four letters.") end
  if not wander(code) then return say("That room needs a later version: only Wander rooms for now.") end
  return ask({ type = "JoinRoom", code = code, password = password, spectator = false }, "Joining " .. code .. "...")
end

function app.create(name, password, max_players)
  return ask({ type = "CreateRoom", name = name, password = password, mode = Room.WANDER, max_players = max_players,
    settings = assert(Room.write_settings(nil, {}, to_json)) }, "Making the room...")
end

function app.leave() if room:joined() then send({ type = "LeaveRoom" }) end end

lobby = Lobby.new(app)

-- ---- the link -------------------------------------------------------------------------------------------------------

ffxu.on("net_state", function(state, why)
  if not link then return end
  local _, info = link:state()
  if state == "closed" then
    link, queue, joining = nil, {}, nil
    app.rooms, app.more_rooms = {}, 0
    why = hung_up and "Disconnected." or "The link closed: " .. why .. "."
    ffxu.log(why)
    room:lost(why)
    app.notice = why
  elseif state == "up" and info.session ~= session then
    -- a new session, not a resumed one: ids and room of the last mean nothing now
    session, queue, joining = info.session, {}, nil
    app.handle = info.handle
    ffxu.log("connected as " .. info.handle)
    if room:joined() then room:lost("The connection was lost, and the room with it.") else app.refresh() end
  end
  lobby:changed()
end)

-- The room list, a slice a frame. A newer list ends the reading of an older one.
local reading = 0
local function read_rooms(body)
  reading = reading + 1
  local mine = reading
  local started, why = ffxu.task(function()
    local rooms, total = proto.rooms(body, ROOMS, function(n)
      if n % ROOMS_A_SLICE == 0 then ffxu.yield() end
    end)
    if mine ~= reading or not link then return end
    if not rooms then ffxu.log("a room list that does not read: " .. total) return end
    app.rooms, app.more_rooms = rooms, total - #rooms
    ffxu.log("room list: " .. total)
    lobby:rooms_changed()
  end)
  if not started then ffxu.log("the room list waits: " .. why) end
end

local LIST = proto.id("RoomList")

local function read(body)
  if body:byte(1) == LIST then return read_rooms(body) end
  local message, why = proto.decode(body)
  if not message then
    if why ~= "unknown" then ffxu.log("a message that does not read: " .. why) end
    return
  end
  if not handover:take(message) then room:take(message) end
end

ffxu.on("frame", function()
  if link then
    if #queue < READ then
      for _, body in ipairs(link:poll(TAKE)) do if not room:skim(body) then queue[#queue + 1] = body end end
    end
    local n = math.min(#queue, READ)
    for i = 1, n do
      -- a message that ends the link or the room empties the queue
      local body = queue[i]
      if body then read(body) end
    end
    if n == #queue then queue = {} else
      local rest = {}
      for i = n + 1, #queue do rest[i - n] = queue[i] end
      queue = rest
    end
    handover:answer()
    announce:tick()
  end
  lobby:frame(ffxu.clock.ms())
end)
