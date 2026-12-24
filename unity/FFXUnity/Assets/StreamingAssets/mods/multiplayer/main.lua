-- FFXU's own Lua mod (lanes B604 and B605, API 60): multiplayer over an ffx-multiplayer relay: the lobby and presence.
-- This file joins the parts: the link (ffxu.net), the messages (lib/proto), the room (lib/room, lib/handover,
-- lib/ffxu_announce), where the players are (lib/pose), their figures (lib/avatars), the names of their places (lib/place)
-- and the window (lib/lobby). Nothing connects before the player presses Connect.
local proto = require("lib.proto")
local Room = require("lib.room")
local Handover = require("lib.handover")
local Battle = require("lib.battle")
local BattleHud = require("lib.battle_hud")
local Fiends = require("lib.fiend_master")
local FiendUi = require("lib.fiend_ui")
local Announce = require("lib.ffxu_announce")
local Lobby = require("lib.lobby")
local Pose = require("lib.pose")
local Avatars = require("lib.avatars")
local Place = require("lib.place")

-- What a frame may do, so that a busy room or a flood stays under the work a handler is never stopped for (20,000 steps).
-- It keeps count of its work, by what each thing was measured to take. First it takes messages from the link, up to TAKE of
-- them and TAKE_WORK: what the relay lets one member send in a tenth of a second (30 messages, 105 KiB) and the poses of a
-- full room, since the link closes when its inbox is full. Then it reads one of those that wait, and more, up to READ,
-- while the count stays under WORK. A frame that draws the window does DRAWING less, and DRAWING_EACH less for each member
-- over eight (a room holds eight players and eight who watch). After a frame of over BUSY the window is drawn once a second
-- only. Every look at a string costs by its length, so a body over LIST_BODY is dropped unread, and in a room one over
-- ROOM_BODY: nothing this version reads is near it (a list of 900 long-named rooms; 4 KiB of settings). Relays nothing
-- here reads are counted from their first bytes and never decoded.
local TAKE, TAKE_WORK, READ, WORK, DRAWING, DRAWING_EACH, BUSY = 64, 15500, 8, 15500, 4000, 350, 8000
local LIST_BODY, ROOM_BODY = 128 * 1024, 8 * 1024
-- Last come the newest poses, as many as the count has room for up to MOST_WORK, whoever waits longest first, and one
-- place's name if it still fits. What finds no room in a few frames running gets it: the next frame takes less from the
-- link (`behind`).
-- PRESENCE is what a frame in a room takes in any case: our own pose and place sent, and all the small things.
local MOST_WORK, PRESENCE = 17650, 2300
-- To read a pose and move its figure, shown or hidden by it too; a place's name; to look for them, a member; to look at all
-- the figures when any member changed or we are somewhere else, and that a member.
local POSE, PLACE, SEEKING, LOOKING, LOOKING_EACH = 710, 420, 40, 1200, 80
-- With this many messages waiting to be read, or this long a queue with what a later one made idle, no more are taken.
local WAITING, LONGEST = 64, 256
-- The room list is one message however many rooms there are: it is read over several frames, and only so far.
local ROOMS, ROOMS_A_SLICE = 64, 8
local BOOT, HANDOVER = 2, 4
local NOT_IN_ROOM = 6 -- an Error's code
-- A lost link and a closed room this close together are one event: the relay went, and closed its rooms first.
local SAME_MOMENT = 1000

local app = { rooms = {}, more_rooms = 0 }
local link, session, joining, leave_why, leaving, leave_owed, hung_up = nil, 0, nil, nil, false, false, false
-- Messages taken and not read yet, queue[first..last] (false: one that a later message made idle), `live` of them to read;
-- places[player id][message type]: where one waits (enqueue). While a RoomJoined waits, nothing more is taken.
local queue, first, last, live, places, join_waits = {}, 1, 0, 0, {}, false
-- What it takes to read the message there was no room for, and to look at the figures and read a pose when there was none for
-- those; 0 for nothing. After `behind` of PATIENCE such frames in a row the next one takes that much less from the link.
local put_off, owed, behind = 0, 0, 0
local PATIENCE = 3
-- The last poll, and the next of it to take; the room list to read, and the one being read.
local polled, next_polled, list_body, list = {}, 1, nil, nil
local room, handover, announce, lobby, mode, sender, avatars, whereabouts
-- When the link was lost; the last room the relay closed, { name, at }.
local lost_at, closed
local battle, battle_hud, fiend_ui -- the shared battles, their window, and the one a fiend's player chooses in
local claimed = false -- do our poses claim what they may in the room as it is now? (claim)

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
  queue, first, last, live, places, join_waits = {}, 1, 0, 0, {}, false
  polled, next_polled, list_body, list, put_off, owed, behind = {}, 1, nil, nil, 0, 0, 0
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
  leave((Room.MODES[room.mode] or "That mode") .. " needs a later version: only "
    .. (Lobby.fiends and "Wander, Co-op and Fiend Master" or battle.can and "Wander and Co-op" or "Wander") .. " rooms for now.")
  return false
end

-- What our poses claim: fiend seats, in a room of shared battles in which everybody plays FFXU. A desktop host may turn any
-- room into a Fiend Master one once everybody in it claims them, and with a desktop player nobody here could play that.
local function claim()
  local own = Announce.FIENDS and room.mode ~= Room.WANDER and Announce.plays(room.mode, Room.WANDER)
  if own then
    for id, member in pairs(room.members) do
      if id ~= room.me and not member.ffxu then own = false break end
    end
  end
  Pose.CLAIMS, claimed = own and Pose.FIEND_MASTER or 0, true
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
  battle:left()
  battle_hud:close() -- (open still when no RoomLeft came before this)
  fiend_ui:close()
  announce:reset()
  sender:reset()
  avatars:reset()
  whereabouts:reset(ffxu.state.room.id)
  lobby.typed_ms = nil -- the fields are gone with the room list
  app.notice, closed, claimed = nil, nil, false
  ffxu.log("joined room " .. room.code .. " (" .. (Room.MODES[room.mode] or "?") .. "), " .. #room:list() .. " in it")
  stays()
end

function on.ready()
  if not Announce.plays(room.mode, Room.WANDER) then return end -- on the way out
  battle:enter() -- (nothing of a battle is in what was replayed)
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
  if changed then
    battle:enter()
    claimed = false
  end
  return changed -- the window shows nothing else of them
end

function on.left(why, name)
  closed = name and { name = name, at = ffxu.clock.ms() }
  handover:reset()
  announce:reset()
  avatars:reset()
  whereabouts:reset()
  battle:left()
  battle_hud:close()
  fiend_ui:close()
  why, leave_why, leaving, leave_owed = leave_why or why, nil, false, false
  ffxu.log("out of the room: " .. why)
  app.notice = why
  app.refresh()
end

function on.error(code, text)
  ffxu.log("the relay refused (" .. code .. "): " .. text)
  -- a LeaveRoom or an announce that crossed the room's end: the window has said how it ended, and a join asked for since
  -- is still on its way (no join is refused with this)
  if code == NOT_IN_ROOM and not room:joined() then return end
  joining = nil
  -- the relay may have dropped our LeaveRoom unread (9, its rate): then it goes out again; else the player may press again
  if leaving then
    if code == 9 then leave_owed = true return end
    leaving = false
  end
  -- or our announce, which nobody pressed a button for
  if code == 9 and announce:dropped() then return end
  app.notice = Lobby.ERRORS[code] or ("The relay says: " .. text)
end

function on.member_joined(member)
  claimed = false
  ffxu.log(member.name .. " joined")
end
function on.member_left(member, why)
  avatars:drop(member.id)
  whereabouts:drop(member.id)
  battle:gone(member.id)
  claimed = false
  ffxu.log(member.name .. " " .. why)
end
function on.pending(why) app.notice = why end
function on.settled() app.notice = nil end

function on.announce(member, payload)
  if announce:heard(member, payload) then ffxu.log(member.name .. " plays FFXU") end
  claimed = false
end
function on.host(id) battle:host(id) end
function on.battle(member, payload)
  battle:heard(member, payload)
  return false -- it says itself what the window shows of it
end

room = Room.new{ decode = from_json, encode = to_json, on = function(event, a, b)
  if not on[event] or on[event](a, b) ~= false then lobby:changed() end
end }
handover = Handover.new(room, send)
announce = Announce.new(room, send, ffxu.clock.ms, leave)
battle = Battle.new{ room = room, sync = ffxu.battle_sync, send = send, clock = ffxu.clock.ms, log = ffxu.log,
  up = function() return app.state() == "up" end, pulse = function(id) return avatars.last[id] end,
  changed = function(shares)
    battle_hud:changed()
    if shares then lobby:changed() end
  end,
  renew = function()
    claimed = false
    announce:say()
  end,
  names = function()
    local out = {}
    for _, b in ipairs(ffxu.state.battlers) do out[b.index] = b.name end
    return out
  end,
  say = function(text, told)
    say(text)
    ffxu.log(text)
    if not told then ffxu.ui.toast(text) end -- in a battle the window is not to be seen
  end }
battle_hud = BattleHud.new(battle)
fiend_ui = FiendUi.new(battle)
room:open(Pose.CHANNEL, Pose.KIND, Pose.MOST)
sender = Pose.sender(room, send)
avatars = Avatars.new(room, ffxu.field.figure, function() lobby:changed() end)
room:open(Place.CHANNEL, Place.KIND, Place.MOST)
whereabouts = Place.new(room, send, function() lobby:changed() end)
ffxu.on("room_enter", function(id)
  whereabouts:enter(id)
  lobby:changed()
end)

-- ---- what the window's buttons do -----------------------------------------------------------------------------------

app.room = room
-- The name of a member's place, and whether they are where we are.
function app.where(member) return whereabouts:where(member, ffxu.state.room, avatars:room_of(member.id)) end

-- The link's state for the window: "off", or ffxu.net's own.
function app.state() return link and (link:state()) or "off" end
function app.busy() return joining ~= nil end
-- Can the relay answer now? And did it, before the connection was lost?
function app.up()
  local state = app.state()
  return state == "up" or state == "quiet"
end
function app.lost() return link ~= nil and session > 0 and not hung_up and not app.up() end

-- The room that went with the relay, by name.
function app.lost_room()
  return closed and lost_at and math.abs(closed.at - lost_at) <= SAME_MOMENT and closed.name or nil
end

function app.connect(name, color)
  if link then return end
  local why
  link, why = ffxu.net.connect{ name = name, color = color, features = BOOT + HANDOVER }
  if not link then
    link = nil -- it answers false
    return say("Not connected: " .. why .. ".")
  end
  session, joining, hung_up, lost_at, closed = 0, nil, false, nil, nil
  forget_messages()
  battle:check(Announce) -- the player may have changed what this game can share
  Lobby.coop, Lobby.fiends = battle.can ~= nil, Announce.FIENDS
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

local function playable(code)
  for _, r in ipairs(app.rooms) do if r.code == code then return Lobby.plays(r) end end
  return true -- not in the list read: the room itself will say
end

function app.join(code, password)
  code = code:gsub("%s", ""):upper()
  if not code:match("^%u%u%u%u$") then return say("A room code is four letters.") end
  if not playable(code) then
    return say(battle.can and "That room is for other games, or needs a later version."
      or "That room needs a later version: only Wander rooms for now.")
  end
  return ask({ type = "JoinRoom", code = code, password = password, spectator = false }, "Joining " .. code .. "...")
end

-- (JSON's empty table would be a list: a Wander room's settings are what the desktop mod's are, nothing said)
function app.create(name, password, max_players, mode, take_turns)
  local shared = mode ~= Room.WANDER
  return ask({ type = "CreateRoom", name = shared and Lobby.tagged(name) or name, password = password, mode = mode,
    max_players = max_players, settings = assert(Room.write_settings(nil, shared and { take_turns = take_turns } or {}, to_json)) },
    "Making the room...")
end

-- Are battles shared in this room, and why not?
function app.shares() return battle.armed ~= nil or battle:shows(), battle.why end

-- Who plays the fiends of the next battle, by name.
function app.masters()
  local names = {}
  for i, id in ipairs(Fiends.masters(room, battle:players())) do names[i] = room.members[id].name end
  return names[1] and table.concat(names, ", ") or "nobody: they act on their own"
end

-- Our player wants the fiends, or the party. The window shows it once the relay has told everybody.
function app.want_fiends(wants)
  if not room:joined() then return end
  local ok, why = send({ type = "SetState", ready = room.members[room.me].ready, role = wants and Fiends.WANTS or 0 })
  if not ok then say("Not sent: " .. tostring(why)) end
end

function app.leave() if room:joined() then leave() end end

lobby = Lobby.new(app)

-- ---- the link -------------------------------------------------------------------------------------------------------

ffxu.on("net_state", function(state, why)
  if not link then return end
  local _, info = link:state()
  if app.up() then lost_at = nil else lost_at = lost_at or ffxu.clock.ms() end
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

-- The room list, a slice a frame, when there is one. A newer list ends the reading of an older one. (No ffxu.task: each one costs 2 MiB.)
local function read_rooms()
  local why, done
  if list_body then
    list, why = proto.rooms(list_body, ROOMS)
    list_body = nil
    if list then list.cards, list.keys = {}, {} end
  end
  if list then
    done, why = list:read(ROOMS_A_SLICE)
    if done ~= nil then
      for i = #list.cards + 1, #list.rooms do
        list.cards[i], list.keys[i] = Lobby.room_card(list.rooms[i]), Lobby.order_key(list.rooms[i], i)
      end
    end
  end
  if done == false then return end
  if done then
    local cards
    app.more_rooms = list.total - #list.rooms
    app.rooms, cards = Lobby.in_order(list.keys, list.rooms, list.cards)
    ffxu.log("room list: " .. list.total)
    lobby:rooms_changed(cards)
  elseif why then ffxu.log("a room list that does not read: " .. why) end
  list = nil
end

local LIST, JOINED, OUT, TABLE = proto.id("RoomList"), proto.id("RoomJoined"), proto.id("RoomLeft"), proto.id("LinkTable")
local CAME, GONE, UPDATED, LINK = proto.id("MemberJoined"), proto.id("MemberLeft"), proto.id("MemberUpdated"), proto.id("MemberLink")
local RELAYED, SETTINGS = proto.id("Relayed"), proto.id("RoomUpdated")

-- Each says all there is to say, so a newer one takes the place of the older one that waits.
-- (The relay sends a table every 2 s, and the link takes them while the game stands still.)
local REPLACES = { [UPDATED] = true, [LINK] = true, [SETTINGS] = true, [TABLE] = true }

-- Queues a body, and lets go of what it makes idle: what REPLACES says, and with a MemberLeft all that waits of its
-- member. So however much one member sends, at most five messages of it wait: left, joined, announce, update, link.
local function enqueue(body, kind, id)
  if kind == SETTINGS or kind == TABLE then id = 0 end -- no player's id
  if kind == JOINED or kind == OUT then places = {} -- what waits is another room's: nothing takes its place
  elseif not id then kind = nil -- cut short: it will not read
  elseif REPLACES[kind] then
    local of = places[id]
    if not of then of = {} places[id] = of end
    local at = of[kind]
    if at and at >= first then queue[at] = body return end
    of[kind] = last + 1
  elseif kind == GONE then
    for _, at in pairs(places[id] or {}) do
      if at >= first and queue[at] then queue[at], live = false, live - 1 end
    end
    places[id] = { [GONE] = last + 1 }
  elseif kind == CAME or kind == RELAYED then
    local of = places[id]
    if not of then of = {} places[id] = of end
    of[kind] = last + 1
    if kind == CAME then of[UPDATED], of[LINK] = nil, nil end -- what comes after it is read after it
  end
  last, live = last + 1, live + 1
  queue[last] = body
end

-- Steps, measured in EditMode: to take a message that is dropped, one kept on an opened channel and one that is queued, to
-- read one, and a list's slice (the last one, which sorts the list too).
local DROPPING, KEEPING, REPLACING, QUEUEING, SKIPPING, READING_ANY, LISTING = 125, 170, 100, 245, 45, 1500, 7000
-- A look costs by the length, so while settings of over LONG come one after another, a glance at their type is enough.
local LONG = 1024
-- To draw the battle's window, in a frame that does not draw the other one: of eight players, and of eight of whom seven play
-- the fiends, each named with theirs; what the other one takes more in a room of shared battles, and to read the room's
-- settings for it when they are new.
local DRAWING_BATTLE, DRAWING_FIENDS, DRAWING_SHARED, NEW_SETTINGS = 2750, 4100, 1300, 2250
-- A room of shared battles brings more messages than TAKE a frame when the game runs slowly (a minimized window's 10 frames a
-- second, everybody walking about and one who floods); what they cost is counted all the same. battle.opened sets TAKE.
local TAKE_ELSE, TAKE_BATTLE = TAKE, 128
-- (and KEEPING: with so many of them in a frame its small error adds up)
local KEEP_ELSE, KEEP_BATTLE = KEEPING, 180
-- In a room of shared battles: a body over ROOM_BODY, one that is looked at besides, and a battle message that is queued.
local BIG, ASIDE, FIGHTING = 60, 700, 375
-- To read that one takes so much less than READING says of what is relayed: an announce may be five times as long.
local CHEAPER = 1450
-- (a MemberLeft lets go of what waits of its member)
local LETTING_GO = 420
-- (a RoomJoined: 1,350 and 560 a member, for the sixteen a room holds)
local READING = { [JOINED] = 10500, [RELAYED] = 2500, [TABLE] = 8000, [SETTINGS] = 900 }

-- Takes messages from the link up to the work `most_work`; `work` so far, answers the work then. What is left of a poll waits for the next frame.
local function take_messages(work, most_work)
  local n, most, settings = 0, room:joined() and ROOM_BODY or LIST_BODY, nil
  while n < TAKE and work < most_work and not join_waits do
    local body = polled[next_polled]
    if not body then
      polled, next_polled = link:poll(TAKE - n), 1
      body = polled[1]
      if not body then break end
    end
    next_polled = next_polled + 1
    n = n + 1
    local size = #body
    local glance = settings and size > LONG
    if glance and size <= most and body:unicode() == SETTINGS then
      queue[settings] = body -- newer than the ones that wait
      work = work + REPLACING + size / 16
    elseif size > most then
      -- a battle's Start may hold a large save block: lib/battle.lua keeps it, and a short message waits in its place
      local start, looked
      if battle.open then
        start, looked = battle:set_aside(body)
        work = work + BIG + (looked and ASIDE + size / 16 or 0)
      end
      if start then enqueue(start, RELAYED) else room.ignored = room.ignored + 1 end
      work = work + DROPPING
    else
      if glance then settings, work = nil, work + size / 16 end
      local drop, kind, id = room:skim(body)
      if drop then work = work + (id and KEEPING or DROPPING) + size / 16
      else
        work = work + (kind == GONE and LETTING_GO or id and QUEUEING or FIGHTING) + size / 16
        if kind == LIST then list_body = body
        else
          enqueue(body, kind, id)
          join_waits = kind == JOINED
          if kind == SETTINGS and size > LONG then settings = places[0][SETTINGS] end
        end
      end
    end
  end
  return work
end

local function read(body)
  local message, why = proto.decode(body)
  if not message then
    if why ~= "unknown" then ffxu.log("a message that does not read: " .. why) end
    return
  end
  if not handover:take(message) then room:take(message) end
end

-- Reads what waits; answers the work then, as take_messages(). The first is read past `most_work` too, up to `all_work`: else
-- it waits for a frame that takes less.
local function read_messages(work, most_work, all_work)
  local n = 0
  while first <= last and n < READ do
    local body = queue[first]
    if body then
      local kind = body:unicode()
      local cost = (READING[kind] or READING_ANY) + #body / 8
      work = work + cost
      if battle.open and kind == RELAYED and body:unicode(6) ~= Room.ANNOUNCE then
        work, cost = work - CHEAPER, cost - CHEAPER
      end
      if work > most_work then
        if n > 0 or kind == JOINED then return work - cost end -- (nothing is taken while a join waits: it gets its room)
        if work > all_work then put_off = cost return work - cost end
      end
      n, live, put_off = n + 1, live - 1, 0
      if kind == JOINED then join_waits = false end
    else
      if work > most_work then return work end -- (a queue that grows by it stops the taking, and then there is time)
      work = work + SKIPPING
    end
    queue[first] = nil
    first = first + 1
    if body then read(body) end
  end
  if first > last and next(places) then places = {} end
  return work
end

-- What the battle's window takes now. It goes by who has fiends in the battle, whatever the room's mode: a Start says that.
local function battle_costs()
  local seats = battle.now and battle.now.seats
  return seats and seats.commanded and DRAWING_FIENDS or DRAWING_BATTLE
end

local busy = false

-- Where the others are, and to them where we are: in a room we mean to stay in, over a link that works. (A resuming link
-- would only queue poses that are old when they arrive, and brings none: the figures would stand about.)
-- `work` so far, answers the work then; no pose or place is read that would bring it over `most_work`.
local function presence(now, work, most_work)
  owed = 0
  if not room:joined() or room.replaying then return work end
  -- (`leaving` alone does not tell: any refusal of the relay's ends it, and the room may still be one of shared battles)
  if leaving or not app.up() or not Announce.plays(room.mode, Room.WANDER) then avatars:reset() return work end
  local at = ffxu.state.room
  local seeking = SEEKING * room:count()
  local looking = avatars:stale(at.id) and LOOKING + LOOKING_EACH * room:count() or 0
  local pose = room:waits(Pose.CHANNEL) and seeking + POSE or 0
  if work + looking > most_work then owed = looking + pose
  else
    if looking > 0 then avatars:look(at.id) end
    work = work + looking
    if work + pose > most_work then owed = pose
    elseif pose > 0 then
      work = work + seeking
      work = work + POSE * avatars:read(math.floor((most_work - work) / POSE))
    end
  end
  local n = room:waits(Place.CHANNEL) and work + seeking + PLACE <= most_work and 1 or 0
  work = work + (seeking + PLACE) * n
  whereabouts:tick(now, at, n)
  if not claimed then claim() end
  sender:tick(now, ffxu.state, lobby:typing(now), avatars:ours(lobby.avatar))
  return work
end

-- What the window and our own part of a frame take in the room as it is now.
local function costs()
  return DRAWING + DRAWING_EACH * math.max(0, room:count() - 8), room:joined() and PRESENCE or 0
end

-- In a room of shared battles the window takes more. What goes for such a room is set as it opens and closes, so that no
-- other room pays for the question.
local costs_elsewhere = costs
local function costs_shared()
  local window, fixed, more = costs_elsewhere()
  return window + DRAWING_SHARED + (room.settings_read and 0 or NEW_SETTINGS), fixed, more
end
function battle.opened(open)
  if open then TAKE, KEEPING, costs = TAKE_BATTLE, KEEP_BATTLE, costs_shared
  else TAKE, KEEPING, costs = TAKE_ELSE, KEEP_ELSE, costs_elsewhere end
end

ffxu.on("frame", function()
  local now, work, window = ffxu.clock.ms(), 0, 0
  local draws = lobby:due(now, busy)
  if link then
    local fixed
    window, fixed = costs()
    local spare = draws and window or 0
    behind = put_off + owed > 0 and behind + 1 or 0
    local fight, shown, picks, drawing = 0, false, 0, 0
    if battle.open then -- (a room without shared battles pays for none of it)
      fight, picks = battle:needs(now), fiend_ui:due()
      -- (a turn's time runs while its player waits for this window: the others have the next frame)
      if picks > 0 and draws then draws, spare = false, spare - window end
      shown = picks == 0 and not draws and battle_hud:due(now, busy)
      if shown then drawing = battle_costs() end
      spare = spare + fight + picks + drawing
    end
    local less = behind >= PATIENCE and math.min(put_off + owed, TAKE_WORK) or 0
    if less > 0 then behind = 0 end
    if list_body or list then
      work = LISTING + (list_body and #list_body / 16 or 0)
      read_rooms()
    end
    if live < WAITING and last - first < LONGEST then work = take_messages(work, TAKE_WORK - spare - less) end
    work = read_messages(work, WORK - spare - less, MOST_WORK - spare - fixed)
    handover:answer()
    announce:tick()
    if battle.open then work = battle:tick(now, work, MOST_WORK - fixed - spare + fight) end
    if picks > 0 then work = work + fiend_ui:update(picks) end
    -- (a Start that was read just now may have brought fiends: then the next frame draws it, and sets that much aside)
    if shown and battle_costs() <= drawing then
      battle_hud:draw(now)
      work = work + drawing
    end
    pay_leave()
    busy = work > BUSY
    -- a join that was read just now brings its members' cards and our own first pose
    local counted = window
    window, fixed = costs()
    work = presence(now, work + fixed, MOST_WORK - (draws and window or 0))
    -- cards nothing was set aside for wait for the next frame, which does, unless they fit
    if window > counted and work + window > MOST_WORK then draws = false end
  else busy = false end
  -- (what came just now is drawn at once when that fits, and else as soon as a frame has set the work aside for it)
  if draws or not busy and work + window <= MOST_WORK and lobby:due(now) then lobby:draw(now) end
end)
