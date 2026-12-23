-- FFXU's own Lua mod (lanes B604 and B605, API 60): multiplayer over an ffx-multiplayer relay: the lobby and presence.
-- This file joins the parts: the link (ffxu.net), the messages (lib/proto), the room (lib/room, lib/handover,
-- lib/ffxu_announce), where the players are (lib/pose) and the window (lib/lobby). Nothing connects before the player
-- presses Connect.
local proto = require("lib.proto")
local Room = require("lib.room")
local Handover = require("lib.handover")
local Announce = require("lib.ffxu_announce")
local Lobby = require("lib.lobby")
local Pose = require("lib.pose")

-- What a frame may do, so that a busy room or a flood stays under the work a handler is never stopped for: take this many
-- messages and bytes from the link, read this many messages and bytes of them. Every look at a string costs by its length,
-- so a body over TAKE_BYTES is dropped unread: nothing this version reads is near it (a list of 700 long-named rooms).
-- Relays nothing here reads are counted from their first bytes and never decoded.
local TAKE, TAKE_BYTES, READ, READ_BYTES = 64, 96 * 1024, 8, 24 * 1024
-- The room list is one message however many rooms there are: it is read over several frames, and only so far.
local ROOMS, ROOMS_A_SLICE = 64, 8
local BOOT, HANDOVER = 2, 4

local app = { rooms = {}, more_rooms = 0 }
local link, session, joining, leave_why, leaving, leave_owed, hung_up = nil, 0, nil, nil, false, false, false
-- Messages taken and not read yet, queue[first..last] (false: one that a later message made idle); the place of the
-- RoomUpdated among them; the body that did not fit into the last frame's bytes; the room list to read, and being read.
local queue, first, last, updated, held, list_body, list = {}, 1, 0, nil, nil, nil, nil
local room, handover, announce, lobby, mode, sender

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

local function forget_messages()
  queue, first, last, updated, held, list_body, list = {}, 1, 0, nil, nil, nil, nil
end

-- Leaves the room; `why` is what the window says then. A send the link refuses (its rate, a full queue) stays owed and
-- goes out from the frame handler.
local function pay_leave()
  if leave_owed and (not room:joined() or send({ type = "LeaveRoom" })) then leave_owed = false end
end
local function leave(why)
  if leaving then return end -- asked already: the relay's RoomLeft is on its way
  leave_why, leaving, leave_owed = why, true, true
  pay_leave()
end

-- Only Wander rooms, while this version has no shared battle (PLAN 4.5): neither a code nor the list can be trusted to say
-- what a room is, so the room itself is asked, on joining and whenever its host changes it.
local function stays()
  if Announce.plays(room.mode, Room.WANDER) then return true end
  leave((Room.MODES[room.mode] or "That mode") .. " needs a later version: only Wander rooms for now.")
  return false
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
  joining, leave_why, leaving, leave_owed = nil, nil, false, false
  handover:reset()
  announce:reset()
  sender:reset()
  lobby.typed_ms = nil -- the fields are gone with the room list
  app.notice = nil
  ffxu.log("joined room " .. room.code .. " (" .. (Room.MODES[room.mode] or "?") .. "), " .. #room:list() .. " in it")
  stays()
end

function on.ready()
  if not Announce.plays(room.mode, Room.WANDER) then return end -- on the way out
  announce:say()
  announce:expect()
end

-- A Wander room may turn into a shared-battle one while we are in it. Once this version can play those, that starts the
-- wait for the others' announce. Only a change of mode starts it, not a player who joins later: else one desktop player
-- could empty a room of FFXU's.
function on.settings()
  local changed = room.mode ~= mode
  mode = room.mode
  if changed and stays() and not room.replaying then announce:expect() end
end

function on.left(why)
  handover:reset()
  announce:reset()
  why, leave_why, leaving, leave_owed = leave_why or why, nil, false, false
  ffxu.log("out of the room: " .. why)
  app.notice = why
  app.refresh()
end

function on.error(code, text)
  ffxu.log("the relay refused (" .. code .. "): " .. text)
  joining = nil
  -- the relay may have dropped our LeaveRoom unread (9, its rate): then it goes out again; else the player may press again
  if leaving then
    if code == 9 then leave_owed = true return end
    leaving = false
  end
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
announce = Announce.new(room, send, ffxu.clock.ms, leave)
room:open(Pose.CHANNEL, Pose.KIND, Pose.MOST)
sender = Pose.sender(room, send)

-- ---- what the window's buttons do -----------------------------------------------------------------------------------

app.room = room

-- The link's state for the window: "off", or ffxu.net's own.
function app.state() return link and (link:state()) or "off" end
function app.busy() return joining ~= nil end
-- Can the relay answer now? And did it, before the connection was lost?
function app.up()
  local state = app.state()
  return state == "up" or state == "quiet"
end
function app.lost() return link ~= nil and session > 0 and not hung_up and not app.up() end

function app.connect(name, color)
  if link then return end
  local why
  link, why = ffxu.net.connect{ name = name, color = color, features = BOOT + HANDOVER }
  if not link then
    link = nil -- it answers false
    return say("Not connected: " .. why .. ".")
  end
  session, joining, hung_up = 0, nil, false
  forget_messages()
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

function app.leave() if room:joined() then leave() end end

lobby = Lobby.new(app)

-- ---- the link -------------------------------------------------------------------------------------------------------

ffxu.on("net_state", function(state, why)
  if not link then return end
  local _, info = link:state()
  if state == "closed" then
    link, joining = nil, nil
    forget_messages()
    app.rooms, app.more_rooms = {}, 0
    lobby:rooms_changed({})
    why = hung_up and "Disconnected." or "The link closed: " .. why .. "."
    ffxu.log(why)
    room:lost(why)
    app.notice = why
  elseif state == "up" and info.session ~= session then
    -- a new session, not a resumed one: ids and room of the last mean nothing now
    local asked = joining
    session, joining = info.session, nil
    forget_messages()
    app.handle = info.handle
    app.rooms, app.more_rooms = {}, 0
    lobby:rooms_changed({})
    ffxu.log("connected as " .. info.handle)
    if room:joined() then room:lost("The connection was lost, and the room with it.")
    else
      app.notice = asked and "The connection was lost: try again." or nil
      app.refresh()
    end
  end
  lobby:changed()
end)

-- The room list, a slice a frame. A newer list ends the reading of an older one. (No ffxu.task: each one costs 2 MiB.)
local function read_rooms()
  local why, done
  if list_body then
    list, why = proto.rooms(list_body, ROOMS)
    list_body = nil
    if list then list.cards = {} end
  end
  if list then
    done, why = list:read(ROOMS_A_SLICE)
    if done ~= nil then for i = #list.cards + 1, #list.rooms do list.cards[i] = Lobby.room_card(list.rooms[i]) end end
  end
  if done == false then return end
  if done then
    app.rooms, app.more_rooms = list.rooms, list.total - #list.rooms
    ffxu.log("room list: " .. list.total)
    lobby:rooms_changed(list.cards)
  elseif why then ffxu.log("a room list that does not read: " .. why) end
  list = nil
end

local LIST, UPDATED = proto.id("RoomList"), proto.id("RoomUpdated")

-- Takes messages from the link, one at a time: the bytes looked at in a frame never pass TAKE_BYTES.
local function take_messages()
  local taken = 0
  for _ = 1, TAKE do
    local body = held or link:poll(1)[1]
    held = nil
    if not body then return end
    if #body > TAKE_BYTES then room.ignored = room.ignored + 1
    else
      taken = taken + #body
      if taken > TAKE_BYTES then held = body return end
      local drop, kind = room:skim(body)
      if kind == LIST then list_body = body
      elseif not drop then
        last = last + 1
        queue[last] = body
        if kind == UPDATED then
          -- each says all of the room's mode and settings: only the newest is read
          if updated and updated >= first then queue[updated] = false end
          updated = last
        end
      end
    end
  end
end

local function read(body)
  local message, why = proto.decode(body)
  if not message then
    if why ~= "unknown" then ffxu.log("a message that does not read: " .. why) end
    return
  end
  if not handover:take(message) then room:take(message) end
end

local function read_messages()
  local n, bytes = 0, 0
  while first <= last and n < READ and bytes < READ_BYTES do
    local body = queue[first]
    queue[first] = nil
    first = first + 1
    if body then
      n, bytes = n + 1, bytes + #body
      read(body)
    end
  end
end

-- Where we are, to the others: in a room we mean to stay in, over a link that works. (A resuming link would only queue
-- poses that are old when they arrive.)
local function presence(now)
  if not room:joined() or room.replaying or leaving or not app.up() then return end
  sender:tick(now, ffxu.state, lobby:typing(now), 0)
end

ffxu.on("frame", function()
  local now = ffxu.clock.ms()
  if link then
    -- a new list costs by its length to open: that frame takes nothing else from the link
    if list_body then read_rooms()
    else
      if last - first + 1 < READ then take_messages() end
      if list then read_rooms() end
    end
    read_messages()
    handover:answer()
    announce:tick()
    pay_leave()
    presence(now)
  end
  lobby:frame(now)
end)
