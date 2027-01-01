-- FFXU's own Lua mod (API 73): multiplayer over an ffx-multiplayer relay: the lobby, presence, pings and waypoints, and chat.
-- This file joins the parts: the link (ffxu.net), the messages (lib/proto), the room (lib/room, lib/handover,
-- lib/ffxu_announce), where the players are (lib/pose), their figures (lib/avatars), the names of their places (lib/place),
-- the marks on the map (lib/marks), the shared battles (lib/battle and what it asks for), what stands beside those (lib/extras:
-- visible fiends, duels, scenes) and the window (lib/lobby). Nothing connects before the player presses Connect.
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
local Marks = require("lib.marks")
local Place = require("lib.place")
local Chat = require("lib.chat")
local Regions = require("lib.regions")
local ChatUi = require("lib.chat_ui")
local Follow = require("lib.follow")
local Quiet = require("lib.quiet")
local Extras = require("lib.extras")

-- What a frame may do, so that a busy room or a flood stays under the work a handler is never stopped for (20,000 steps).
-- It keeps count of its work, by what each thing was measured to take. First it takes messages from the link, up to TAKE of
-- them and TAKE_WORK: what the relay lets one member send in a tenth of a second (30 messages, 105 KiB) and the poses of a
-- full room, since the link closes when its inbox is full. Then it reads one of those that wait, and more, up to READ,
-- while the count stays under WORK. A frame that draws the window does DRAWING less, and DRAWING_EACH less for each member
-- over eight (a room holds eight players and eight who watch). After a frame of over BUSY the window is drawn once a second
-- only. Every look at a string costs by its length, so a body over LIST_BODY is dropped unread, and in a room one over
-- ROOM_BODY: nothing this version reads is near it (a list of 900 long-named rooms; 4 KiB of settings). Relays nothing
-- here reads are counted from their first bytes and never decoded.
-- (TAKE_WORK is a little under WORK, since the last message taken goes over it.)
local TAKE, TAKE_WORK, READ, WORK, DRAWING, DRAWING_EACH, BUSY = 128, 15130, 8, 15350, 4200, 350, 8000
local LIST_BODY, ROOM_BODY = 128 * 1024, 8 * 1024
-- Last come the newest poses, as many as the count has room for up to MOST_WORK, whoever waits longest first, and one
-- place's name if it still fits. What finds no room in a few frames running gets it: the next frame takes less from the
-- link (`behind`).
-- PRESENCE is what a frame in a room takes in any case: our own pose and place sent, and all the small things.
local MOST_WORK, PRESENCE = 17350, 2300
-- In a room of shared battles it is a little more: what a battle asks for has to fit after all that is taken. What does not is
-- asked for again in the next frame, which then takes that much less, and so on.
local MOST_FIGHTING = 17500
-- To read a pose and move its figure, shown or hidden by it too; a place's name; to look for them, a member; to look at all
-- the figures when any member changed or we are somewhere else, and that a member.
local POSE, PLACE, SEEKING, LOOKING, LOOKING_EACH = 710, 420, 40, 1200, 80
-- To follow the host for a frame; and with settings nobody has read yet, that besides reading them (room:unread): the dearest
-- text there is, other members and the host elsewhere took 5,492 steps in all (MultiplayerFollowTests).
local FOLLOW, FOLLOW_UNREAD, FOLLOW_MS = 900, 700, 3000
-- To show its offer, or take it away.
local OFFERING = 1100
-- To work out the colour a player's name is drawn in.
local TINTING = 600
-- What the chat takes besides reading, with a relay that chats: where we are, and telling the relay so. Reading leaves room for
-- all of it, taking for half: the rest fits into what PRESENCE sets aside, of which a frame that only takes uses some 1,500.
local CHATTING = 800
-- What drawing the chat's window takes, in a frame that does not draw the other one.
local DRAWING_CHAT = 6000
-- A list of players is read and shown so many rows a frame, which takes this.
local CHAT_ROWS, CHAT_LISTING = 8, 4500
-- A step of a long line the player wrote: some more of it tidied, or the line sent.
local WRITING = 4500
-- To take what a blocked name said out of one scope, which may hold 200 lines.
local SWEEPING = 6800
-- After loading, the names blocked are counted so many a frame, which takes this.
local BLOCKS_A_FRAME, COUNTING = 64, 3000
-- With this many messages waiting to be read besides chat lines, or this long a queue, no more are taken. A room may say more
-- than a slow frame rate can read, and lines that kept the rest from being taken would fill the link until it closes: so with
-- LINES of them waiting (a join brings 130 at most) the next are let go as they come, and the window says so.
local WAITING, LONGEST, LINES = 64, 512, 256
-- The room list is one message however many rooms there are: it is read over several frames, and only so far.
local ROOMS, ROOMS_A_SLICE = 64, 8
local CHAT, BOOT, HANDOVER = 1, 2, 4
local NOT_IN_ROOM = 6 -- an Error's code
-- A lost link and a closed room this close together are one event: the relay went, and closed its rooms first.
local SAME_MOMENT = 1000

local app = { rooms = {}, more_rooms = 0 }
local link, session, joining, leave_why, leaving, leave_owed, hung_up = nil, 0, nil, nil, false, false, false
-- Messages taken and not read yet, queue[first..last] (false: one that a later message made idle; a number: chat lines of that
-- scope were let go here), `live` of them to read that are no chat lines, and `lines` that are. gaps, while lines are let go:
-- the scopes that lost some. places[player id][message type]: where one waits (enqueue). While a RoomJoined waits, nothing more
-- is taken.
local queue, first, last, live, lines, gaps, places, join_waits = {}, 1, 0, 0, 0, nil, {}, false
-- What each of them is, as it was seen when it came (nobody looks at it again for that). The newest of the room's settings,
-- nil when they were read, their mode, and their place in the queue, where `true` stands for them.
local kinds, newest, newest_mode, settings_at = {}, nil, nil, 0
-- What it takes to read the message there was no room for, and to look at the figures and read a pose when there was none for
-- those; 0 for nothing. After `behind` of PATIENCE such frames in a row the next one takes that much less from the link.
local put_off, owed, behind = 0, 0, 0
local PATIENCE = 5
-- Did the last frame leave something in the link? Then reading it goes first, since a link whose inbox is full closes: what
-- found no room waits PATIENCE_BEHIND frames, and the marks ask for none at all. They get what is left of a frame, in turns
-- with the poses (`marks_turn`), and may show late.
local PATIENCE_BEHIND = 10
local backlog, marks_turn = false, false
-- When it last did so for JAMS frames in a row, and in how many it does. While that is so, and JAMMED_FOR_MS after it, the
-- windows wait longer for their next drawing: what one takes is what the link needs.
local jam_ms, jams = nil, 0
local JAMS, JAMMED_DRAW_MS, JAMMED_FOR_MS = 4, 4000, 500
-- The last poll, and the next of it to take; the room list to read, and the one being read.
local polled, next_polled, list_body, list = {}, 1, nil, nil
local marks -- the others' arrows on the map, and everybody's pings and waypoints
local room, handover, announce, lobby, mode, sender, avatars, whereabouts, follow
local extras -- visible fiends, Hunt, both kinds of duels, others' scenes, Possess: each in a frame handler of its own
local lender -- who holds ffxu.battle_sync for a fiend that touched somebody, in a room that shares no battles
local offer_shown, followed_ms = false, 0 -- (followed_ms: when lib/follow.lua last had its frame in a room)
local offer_changed = false -- the offer to follow the host is another one than its window shows
local talk, region, chat_ui -- the chat, the region we count as in, the chat's window
-- When the link was lost; the last room the relay closed, { name, at }.
local lost_at, closed
local battle, battle_hud, fiend_ui -- the shared battles, their window, and the one a fiend's player chooses in
local claims, claimed = 0, false -- what our poses claim of the shared battles, and is that so for the room as it is now? (claim)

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
  queue, first, last, live, lines, gaps, places, join_waits = {}, 1, 0, 0, 0, nil, {}, false
  kinds, newest, newest_mode, settings_at, battle.host_waits = {}, nil, nil, 0, 0
  polled, next_polled, list_body, list, put_off, owed, behind, backlog, jam_ms, jams = {}, 1, nil, nil, 0, 0, 0, false, nil, 0
end

-- Leaves the room; `why` is what the window says then. A send the link refuses (its rate, a full queue) stays owed and
-- goes out from the frame handler, and so does one that has to wait until the others have heard what ends with us.
local function pay_leave()
  if leave_owed and (not room:joined() or extras:leaves() and send({ type = "LeaveRoom" })) then leave_owed = false end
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
  claims, claimed = own and Pose.FIEND_MASTER or 0, true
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
  marks:reset()
  whereabouts:reset(ffxu.state.room.id)
  follow:reset()
  talk:joined(room.code)
  talk.waiting = room:list()
  lobby.typed_ms = nil -- the fields are gone with the room list
  app.notice, closed, claimed = nil, nil, false
  ffxu.log("joined room " .. room.code .. " (" .. (Room.MODES[room.mode] or "?") .. "), " .. #room:list() .. " in it")
  if stays() then marks:bind() end
end

function on.ready()
  if not Announce.plays(room.mode, Room.WANDER) then return end -- on the way out
  battle:enter() -- (nothing of a battle is in what was replayed)
  announce:say()
  announce:expect()
  if not follow.key then follow:bind() end
end

-- A Wander room may turn into a shared-battle one while we are in it. Once this version can play those, that starts the
-- wait for the others' announce. Only a change of mode starts it, not a player who joins later: else one desktop player
-- could empty a room of FFXU's.
function on.settings()
  local changed = room.mode ~= mode
  mode = room.mode
  if changed and stays() and not room.replaying then announce:expect() end
  if changed then claimed = false end
  battle:enter(changed)
  return changed -- the window shows nothing else of them
end

function on.left(why, name)
  closed = name and { name = name, at = ffxu.clock.ms() }
  handover:reset()
  announce:reset()
  avatars:reset()
  avatars:wear(nil)
  marks:reset()
  whereabouts:reset()
  follow:reset()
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
  local chat_why = talk:error(text)
  if chat_why then return chat_ui:say_so(chat_why) end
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
  talk:met(member.id, Chat.clean(member.name))
  claimed = false
  ffxu.log(member.name .. " joined")
end
function on.member_left(member, why)
  avatars:drop(member.id)
  marks:drop(member.id)
  whereabouts:drop(member.id)
  follow:drop(member.id)
  battle:gone(member.id, member.ffxu ~= nil)
  claimed = false
  ffxu.log(member.name .. " " .. why)
end
function on.pending(why) app.notice = why end
function on.settled()
  local news, elected = handover:news()
  app.notice = news
  if news then ffxu.log(news) end
  if elected then ffxu.ui.toast(news) end -- the window may well be closed
end

function on.announce(member, payload)
  local known = member.ffxu
  if announce:heard(member, payload) and not known then ffxu.log(member.name .. " plays FFXU") end
  claimed = false
end
function on.host(id)
  follow:on_host_changed()
  battle:host(id)
end
function on.battle(member, payload)
  battle:heard(member, payload)
  return false -- it says itself what the window shows of it
end

room = Room.new{ decode = from_json, encode = to_json, unpack = function(body)
  local message = proto.decode(body)
  return message and message.settings
end, on = function(event, a, b)
  if not on[event] or on[event](a, b) ~= false then lobby:changed() end
  extras:event(event, a)
end }
-- The host's role: offered to us, we take it in a room we mean to stay in. Nobody can take over a shared battle that runs
-- (lib/battle.lua's `host` ends it), so a guest in one says that it holds none: then the role stays where it is, or the room
-- is without a host until the battle is over here, and is offered again.
handover = Handover.new(room, send, {
  able = function() return not leaving and Announce.plays(room.mode, Room.WANDER) end,
  link_up = function() return app.up() end, clock = ffxu.clock.ms,
  battle_capable = function() return battle:shares() end, fiend_capable = function() return extras:fiends_able() end,
  in_battle = function()
    local b = battle.now
    return b and b.host == room.me and { id = b.id, start_applied = true, phase = b.loaded and "running" or "loading" } or nil
  end,
})
announce = Announce.new(room, send, ffxu.clock.ms, leave)
battle = Battle.new{ room = room, sync = ffxu.battle_sync, send = function(message)
    local ok, why = send(message)
    if ok and message.type == "HostCtx" then handover.told = message.ctx end -- (said right before a Start: once is enough)
    return ok, why
  end, clock = ffxu.clock.ms, log = ffxu.log,
  overdrives = ffxu.overdrive_sync,
  up = function() return app.state() == "up" end, pulse = function(id) return avatars.last[id] end,
  changed = function(shares)
    battle_hud:changed()
    if shares then lobby:changed() end
  end,
  renew = function()
    claimed = false
    announce:say()
  end,
  refused = function(why) extras:refused(why) end, hold = function() lender.hand_over() end,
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
sender = Pose.sender(room, send, function() return extras:claims() end)
avatars = Avatars.new(room, ffxu.field.figure, function() lobby:changed() end)
marks = Marks.new(room, avatars, send, function() return link and link:now() end)
room:open(Place.CHANNEL, Place.KIND, Place.MOST)
whereabouts = Place.new(room, send, function() lobby:changed() end)
local quiet = Quiet.new(ffxu.encounters) -- (every part of the mod that wants no random battles asks through this one)
-- Who may begin the battle of a fiend that touched somebody: in a room of shared battles lib/battle.lua holds it, armed with
-- the role it has there, and tells of a refusal; in any other room it is lent for as long as fiends walk (lib/extras.lua).
lender = Extras.lender(ffxu.battle_sync)
extras = Extras.new{ room = room, send = send, avatars = avatars, quiet = quiet, up = function() return app.up() end,
  stays = function() return not leaving and Announce.plays(room.mode, Room.WANDER) end,
  came = function() return last end, read = function() return first - 1 end,
  claims = function() return 0, claims end,
  battle = {
    lend = function()
      if not battle.open then return lender.lend() end
      return battle.armed ~= nil, battle.why or "battles are not shared yet"
    end,
    give_back = function() lender.give_back() end,
    can = function() return battle.open or lender.can() end,
    refused = function() return not battle.open and lender.refused() or nil end,
  },
  fights = { sync = ffxu.battle_sync, overdrives = ffxu.overdrive_sync, battle = battle, lender = lender,
    shown = function() return lobby.open end,
    say = function(text)
      say(text)
      ffxu.log(text)
      ffxu.ui.toast(text)
    end } }
-- (while no fiends walk about, a room that asks for them takes nobody's random battles away)
follow = Follow.new(room, { encounters = quiet:share("follow"), fiends_active = function() return extras:fiends_walk() end,
  changed = function() offer_changed = true end })
talk = Chat.new(function(message)
  local body = Chat.encode(message)
  return body and link:send(body)
end, function(scope, line) if chat_ui then chat_ui:heard(scope, line) end end)
Chat.settings(talk, function() return room:list() end)
region = Regions.tracker()
chat_ui = ChatUi.new(talk, { room = room, figures = function() return avatars.figures end, region = function() return region.region end,
  name_of = function(id) return (Regions.name(id)) end,
  region_name = function() return Regions.name(region.region) or "This region" end })
ffxu.on("key", function(name)
  if name == "chat" then chat_ui:write(true) else follow:press(name) end
end)
ffxu.on("room_enter", function(id)
  whereabouts:enter(id)
  lobby:changed()
end)

-- ---- what the window's buttons do -----------------------------------------------------------------------------------

app.room = room
-- The name of a member's place, and whether they are where we are.
function app.where(member)
  if avatars.secret[member.id] then return "Hidden", false end
  return whereabouts:where(member, ffxu.state.room, avatars:room_of(member.id))
end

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
  link, why = ffxu.net.connect{ name = name, color = color, features = BOOT + HANDOVER + (talk.on and CHAT or 0) }
  talk.asked = talk.on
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

-- Our ping and waypoint keys, only over a link that works: a ping that waits for its return comes when nobody looks any more.
ffxu.on("key", function(name)
  if not room:joined() or room.replaying or leaving or app.state() ~= "up" or not Announce.plays(room.mode, Room.WANDER) then return end
  marks:press(name, ffxu.clock.ms(), ffxu.state)
end)

-- ---- the link -------------------------------------------------------------------------------------------------------

ffxu.on("net_state", function(state, why)
  if not link then return end
  local _, info = link:state()
  if app.up() then lost_at = nil else lost_at = lost_at or ffxu.clock.ms() end
  if state == "resuming" then chat_ui:cut() end
  if state == "closed" then
    link, joining = nil, nil
    forget_messages()
    app.rooms, app.more_rooms = {}, 0
    lobby:rooms_changed({})
    why = hung_up and "Disconnected." or "The link closed: " .. why .. "."
    ffxu.log(why)
    room:lost(why)
    talk:closed()
    app.notice = why
  elseif state == "up" and info.session ~= session then
    -- a new session, not a resumed one: ids and room of the last mean nothing now
    local asked = joining
    session, joining = info.session, nil
    forget_messages()
    app.handle = info.handle
    talk:welcome(info)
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
local RELAYED, SETTINGS, SAID = proto.id("Relayed"), proto.id("RoomUpdated"), Chat.id("Said")

-- Each says all there is to say, so a newer one takes the place of the older one that waits, as settings do; of a member, one
-- of each type. (The relay sends a table every 2 s, and the link takes them while the game stands still.)
-- (true: a member's, by the player's id; 0: the room's own)
local PLACED = { [UPDATED] = true, [LINK] = true, [TABLE] = 0, [GONE] = true, [CAME] = true, [RELAYED] = true }
-- A word on who hosts, which lib/battle.lua counts.
local NEW_HOST = { [proto.id("HostChanged")] = true, [proto.id("HostPending")] = true, [proto.id("HostSettled")] = true }
-- What the queue calls a message for lib/battle.lua: a Relayed that nobody has to look at to know it.
local FIGHT = "battle"

local function append(body, kind)
  last, live = last + 1, live + 1
  queue[last], kinds[last] = body, kind
end

-- Queues a body, and lets go of what it makes idle: the older one of its place, and with a MemberLeft all that waits of its
-- member. So however much one member sends, at most five messages of it wait: left, joined, announce, update, link.
-- Who leaves and joins again and again gets the same places again, so the queue does not grow by it either.
-- Answers how many it let go of, and whether the message has the place of another of its kind.
local function enqueue(body, kind, id)
  local idle = 0
  local whose = PLACED[kind]
  if whose == true then whose = id end -- (none: it is cut short, and will not read)
  if whose then
    local of = places[whose]
    if not of then of = {} places[whose] = of end
    local at = of[kind]
    local again = at and at >= first
    if kind == GONE then
      for _, i in pairs(of) do
        if i >= first and queue[i] then queue[i], live, idle = false, live - 1, idle + 1 end
      end
      if not again then places[whose] = { [GONE] = last + 1 } end -- (so the other places are always after this one)
    elseif again then
      if queue[at] then live = live - 1 end
    elseif kind == CAME then places[whose] = { [GONE] = of[GONE], [CAME] = last + 1 } -- what comes after it is read after it
    else of[kind] = last + 1 end
    if again then queue[at], live = body, live + 1 return idle, true end
  elseif kind == JOINED or kind == OUT then -- what waits is another room's: nothing takes its place
    places = {}
    if newest then queue[settings_at], newest = newest, nil end
  end
  append(body, kind)
  return idle
end

-- Steps, measured in EditMode: to take a message that is dropped, one kept on an opened channel and one that is queued, to
-- read one, and a list's slice (the last one, which sorts the list too).
local DROPPING, KEEPING, QUEUEING, SKIPPING, READING_ANY, LISTING = 202, 121, 290, 64, 1500, 7000
-- (one kept on a channel whose messages are split by their kind: lib/marks.lua's)
local SPLITTING = 164
-- Settings that take the place of those that wait, the same ones again, and what a long body costs besides each look at it: that
-- is a step for every 16 bytes, so there is one look, and a second at one on an opened channel. In a room no relay longer than
-- room.limits says for its channel is read: of those the first bytes are enough. (These are what the calls really take: 40 too
-- few for each of the 50 messages a flood brings a frame, and the mod was stopped.)
local PAYLOAD = Room.PAYLOAD
local REPLACING, SAME, LONG, LOOKING_LONG, GLANCING = 100, 45, Room.LONG, 58, 118
-- To ask the link for messages at all; and by how much the last one taken may go over.
local POLLING, LAST_TAKEN = 210, 460
-- To say in a scope that lines were let go; a chat line that is queued, and one that is let go.
local SAYING_SO, LINE, NO_LINE = 250, 200, 248
-- An announce that is queued. (KEPT, as room:skim says it here: one too many.)
local ANNOUNCED = 316
-- In a room of shared battles: a Start that is set aside, a battle message that is queued, one that is weighed and left out,
-- and one of somebody who has no say now (LOOKS: what room:skim answers).
local ASIDE, FIGHTING, WEIGHING, UNHEARD = 1150, 415, 338, 220
-- (and long ones, besides the looks at them: one that is weighed, and one of somebody who has no say)
local WEIGHING_LONG, UNHEARD_LONG = 370, 165
-- (and one of a duel's battle that is put away for lib/duel_fight.lua)
local DUELLING_LONG = 480
-- (and to ask anew who is heard: at a Start, a Go, when somebody is too loud, when another host or a Co-op room is on the way)
local ASKING = 450
-- (a word on who hosts; and to tell lib/battle.lua of a change to a mode of shared battles, when it has nobody to ask for anew)
local HOSTING, EXPECTING = 320, 60
local LOOKS = { [Room.KEPT] = 190, [Room.HEARD] = UNHEARD, [Room.WEIGHED] = WEIGHING, [Room.ROUTED] = 350 }
local NONE = {}
-- To draw the battle's window, in a frame that does not draw another one: of eight players, and of eight of whom seven play
-- the fiends, each named with theirs; and what the lobby's takes more in a room of shared battles.
local DRAWING_BATTLE, DRAWING_FIENDS, DRAWING_SHARED = 2900, 4250, 1300
-- (a MemberLeft lets go of what waits of its member, in the queue, each LETTING_EACH, and, when there is any, on the opened
-- channels; one in the place of another that waits takes less; and a
-- MemberJoined starts anew what is kept of them)
local LETTING_GO, LETTING_AGAIN, LETTING_EACH, EMPTYING, EMPTYING_EACH, COMING = 304, 212, 45, 60, 27, 241
-- (another record or link state of a member)
local UPDATING = 211
local ABOUT_ONE = { [GONE] = true, [CAME] = true, [UPDATED] = true, [LINK] = true }
-- (a RoomJoined: 1,950 and 675 a member, of whom each takes 15 bytes at least; no more than for the sixteen a room holds)
local JOINING, JOINING_BYTE = 1950, 45
local READING = { [JOINED] = 12750, [RELAYED] = 2500, [TABLE] = 400, [SETTINGS] = 550, [SAID] = 2200, [FIGHT] = 1050 }
-- (a table of pings: that, and for each byte of it)
local TABLE_BYTE = 52
-- (settings with another mode: may we stay?)
local TURNING = 950
-- Of these lib/follow.lua looks at the room's settings at once, whether anybody read them yet or not.
local ASKS = { [GONE] = true }
for kind in pairs(NEW_HOST) do ASKS[kind] = true end
-- What a byte of a body adds, a Said's more: its text is looked through for what must not be shown (four times at worst).
local READING_BYTE, READING_SAID = 1 / 8, 2.5

-- Queues a chat line, or lets it go when too many wait: then once some did, all are until only half as many wait, so that a
-- scope has one gap and not a hundred. One of our own never is: the field waits for it. Answers the work.
local function enqueue_line(body)
  if gaps and lines < LINES / 2 then gaps = nil end
  local cost = LINE
  if (gaps or lines >= LINES) and not talk:ours(body) then
    local scope = body:unicode(2) or 0
    gaps = gaps or {}
    if gaps[scope] then return NO_LINE end
    gaps[scope], body, cost = true, scope, NO_LINE
  else
    if gaps then cost = NO_LINE end
    lines = lines + 1
  end
  last = last + 1
  queue[last], kinds[last] = body, SAID
  return cost
end

-- Is a battle heard on the battle channel, the room's or a duel of ours? Asked once a poll, for a flood of long ones is counted to
-- the step, and again when lib/battle.lua is told of another mode: the first Start may come right behind that.
local fought = false

-- The room's settings say all there is to say, and a host may send 4 KiB of them hundreds of times a second: only the newest
-- wait, in the place of those that did, and nobody reads the others. Answers what it cost. (take_messages does the same by
-- itself with long ones, when some wait.) A host may change the mode with each of them: only a change to a mode of shared
-- battles that lib/battle.lua does not know of yet is said to it. One that is taken back it forgets when the settings are read.
local function newest_settings(body, mode)
  local cost = REPLACING
  if not newest then
    append(true, SETTINGS)
    settings_at, cost = last, QUEUEING
  end
  newest, newest_mode = body, mode
  if battle.modes[mode] and not battle.ahead and not battle.modes[room.mode] then
    cost = cost + (battle:expect(mode) and ASKING or EXPECTING)
    fought = fought or battle.ear
    return cost
  end
  return cost
end

-- Takes a message of another kind, by its first six bytes. Answers what it cost.
local function take_one(body, kind, a, b, c, d, channel)
  if kind == SAID then return enqueue_line(body) end
  if ABOUT_ONE[kind] then -- (of these room:skim would only say whose they are)
    local id = d and a + b * 0x100 + c * 0x10000 + d * 0x1000000
    if kind == GONE then
      local more = id and room:lets_go(id, #body)
      local idle, again = enqueue(body, kind, id)
      return (again and LETTING_AGAIN or LETTING_GO) + LETTING_EACH * idle + (more and EMPTYING + EMPTYING_EACH * more or 0)
    end
    enqueue(body, kind, id)
    return kind == CAME and COMING or UPDATING
  end
  local drop, _, id, more = room:skim(body, kind, a, b, c, d, channel)
  if drop then return (LOOKS[id] or DROPPING) + (more and ASKING or 0) end
  if kind == RELAYED then
    if id then enqueue(body, kind, id) return ANNOUNCED end
    append(body, FIGHT)
    return FIGHTING + (more and ASKING or 0)
  elseif kind == LIST then
    list_body = body
    return QUEUEING
  end
  enqueue(body, kind, id)
  if NEW_HOST[kind] then return battle:expect_host(1) and HOSTING + ASKING or HOSTING end
  join_waits = kind == JOINED
  return QUEUEING
end

-- Takes a long message on the battle channel from a player who is heard: a Start is set aside, and a short message waits in
-- its place. Answers what it cost besides the look at it.
local function take_start(body, from)
  local start, longer = battle:set_aside(body, from)
  if start then
    append(start, FIGHT)
    return ASIDE
  end
  room.dropped = room.dropped + 1
  return longer and WEIGHING_LONG + ASKING or WEIGHING_LONG
end

-- Takes messages from the link up to the work `most_work`; `work` so far, answers the work then. What is left of a poll waits
-- for the next frame. (The link closes when more comes than is taken here for long. Of a room's poses and its host's settings
-- the most can come, so for those two the loop does no step more than it must.)
local function take_messages(work, most_work)
  backlog = true
  if join_waits then return work end
  work = work + POLLING
  local left, most, limits, opened, stop = TAKE, LIST_BODY, nil, room.opened, nil
  if room:joined() then most, limits = math.max(ROOM_BODY, room.longest), room.limits end
  -- (the modes that are news to lib/battle.lua, for the long settings: nothing is read in here, so one look is enough)
  local news = not battle.modes[room.mode] and not battle.ahead and battle.modes or NONE
  local duelling = extras:duelling()
  fought = duelling or battle.ear
  while left > 0 and not stop do
    if not polled[next_polled] then
      polled, next_polled = link:poll(left), 1
      if not polled[1] then backlog = false break end
    end
    local to = math.min(#polled, next_polled + left - 1)
    left = left - (to - next_polled + 1)
    for at = next_polled, to do
      if work >= most_work then stop = at break end
      local body = polled[at]
      local size = #body
      if size < LONG then
        local kind, a, b, c, d, channel = body:unicode(1, 6)
        local open = kind == RELAYED and opened[channel]
        if open then
          -- (room:keep, written out: a full room's poses are most of what comes, and the call is a tenth of what one takes)
          if open.first or size > open.most or body:unicode(PAYLOAD) ~= open.kind then
            room:keep(open, body, a, b, c, d)
            work = work + SPLITTING
          else
            local id = a + b * 0x100 + c * 0x10000 + d * 0x1000000
            open.from[id], open.any, room.kept[id] = body, true, true
            work = work + KEEPING
          end
        elseif kind == SETTINGS then work = work + newest_settings(body, a)
        else
          work = work + take_one(body, kind, a, b, c, d, channel)
          if join_waits then stop = at + 1 break end
        end
      elseif body == newest then work = work + SAME
      elseif size <= most or battle.long and size <= Battle.LONGEST then -- (a battle's Start may hold a large save block)
        -- (without room for a look at it, it waits for a frame that has it: there is one soon)
        local look = size / 16
        if work + look > most_work then stop = at break end
        work = work + look
        local kind, a, b, c, d, channel = body:unicode(1, 6)
        if kind == SETTINGS and size <= most then
          if newest then
            newest, newest_mode = body, a
            work = work + REPLACING
            if news[a] then work, news, fought = work + (battle:expect(a) and ASKING or EXPECTING), NONE, fought or battle.ear end
          else work = work + LOOKING_LONG + newest_settings(body, a) end
        elseif channel == Battle.CHANNEL and kind == RELAYED and fought then
          local from = a + b * 0x100 + c * 0x10000 + d * 0x1000000
          if duelling and extras:due(from, size) then
            -- (of a duel of ours, with a second look too. Another battle's is for lib/battle.lua, with a third)
            if work + 2 * look > most_work then stop = at break end
            work = work + look + UNHEARD_LONG
            if extras:take_long(from, body) then work = work + DUELLING_LONG
            elseif battle.ear and battle:hears(from) then work = work + look + take_start(body, from)
            else room.dropped = room.dropped + 1 end
          elseif battle.ear and battle:hears(from) then -- (a second look, which has to fit as well)
            if work + look > most_work then stop = at break end
            work = work + look + take_start(body, from)
          else
            room.dropped = room.dropped + 1
            work = work + UNHEARD_LONG
          end
        elseif size > most or kind == RELAYED and limits and size > (limits[channel] or Room.ANNOUNCE_MOST) then
          room.ignored = room.ignored + 1
          work = work + GLANCING
        elseif kind == RELAYED and opened[channel] then
          room:keep(opened[channel], body, a, b, c, d)
          work = work + look + LOOKING_LONG + SPLITTING -- (that is what the call takes)
        else
          work = work + LOOKING_LONG + take_one(body, kind, a, b, c, d, channel)
          if join_waits then stop = at + 1 break end
        end
      else
        room.ignored = room.ignored + 1
        work = work + DROPPING
      end
    end
    next_polled = stop or to + 1
  end
  return work
end

-- Of long settings only the mode is read, and all else when somebody wants it: a host may send them hundreds of times a second.
local function read(body, kind)
  if kind ~= FIGHT and Chat.is(kind) then
    local why = talk:take(body)
    if why then ffxu.log("a chat message that does not read: " .. why) end
    return
  end
  if kind == SETTINGS and #body >= LONG then return room:take({ type = "RoomUpdated", mode = body:unicode(2), body = body }) end
  local message, why = proto.decode(body)
  if not message then
    if why ~= "unknown" then ffxu.log("a message that does not read: " .. why) end
    return
  end
  if not handover:take(message) then room:take(message) end
end

-- What following the host takes this frame.
local function following()
  local unread = room:unread()
  return FOLLOW + (unread and unread + FOLLOW_UNREAD or 0)
end

-- Reads what waits; answers the work then, as take_messages(). The first is read past `most_work` too, up to `all_work`: else
-- it waits for a frame that takes less.
local function read_messages(work, most_work, all_work)
  local n = 0
  while first <= last and n < READ do
    local body, kind = queue[first], kinds[first]
    local settings = body == true
    if settings then body = newest end
    if not body or type(body) == "number" then
      if work > most_work then return work end -- (a queue that grows by it stops the taking, and then there is time)
      work = work + (body and SAYING_SO or SKIPPING)
      if body then talk:missed(body) end
      body = nil
    else
      local size = #body
      local cost = (READING[kind] or READING_ANY) + size * (kind == SAID and READING_SAID or kind == TABLE and TABLE_BYTE
        or settings and size >= LONG and 1 / 16 or READING_BYTE)
      if kind == JOINED then cost = math.min(cost, JOINING + JOINING_BYTE * size) end
      if settings and newest_mode ~= room.mode then cost = cost + TURNING end
      if ASKS[kind] and room:unread() then cost = cost + following() end
      work = work + cost
      if work > most_work then
        if n > 0 or kind == JOINED then return work - cost end -- (nothing is taken while a join waits: it gets its room)
        if work > all_work then put_off = cost return work - cost end
      end
      n, put_off = n + 1, 0
      if kind == SAID then lines = lines - 1 else live = live - 1 end
      if kind == JOINED then join_waits = false end
    end
    queue[first], kinds[first] = nil, nil
    first = first + 1
    if body then
      if settings then newest = nil end
      read(body, kind)
      if NEW_HOST[kind] then battle:expect_host(-1) end -- (READING_ANY has room for it, asking anew too)
    end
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

-- The offer to go where the host is, in a small window of its own, or none.
local function show_offer()
  offer_changed = false
  local banner = follow:banner()
  if banner then
    ffxu.ui.window("follow", { title = "Follow the host", anchor = "top", x = 0, y = 90, width = 360, show = "field", items = banner.items })
  elseif offer_shown then ffxu.ui.close("follow") end
  offer_shown = banner ~= nil
end

-- It found no room in this frame. While the link brings more than can be taken it asks for some once in FOLLOW_MS only: each
-- frame that sets it aside takes that much less.
local function put_off_following(now, cost, work)
  if not backlog or now - followed_ms >= FOLLOW_MS then owed = owed + cost end
  return work
end

-- Where the host is, and what comes of it: no random battles for a guest, and the offer to go there. Answers the work then.
local function follow_host(now, work, most_work)
  if not room:joined() then
    follow:tick()
    if offer_changed then show_offer() end
    return work
  end
  -- (a frame that is full already does not even look)
  if work + FOLLOW > most_work then return put_off_following(now, FOLLOW, work) end
  local host, cost = room.host, following()
  local said = whereabouts.of[host]
  local secret = avatars.secret[host]
  if said and not secret then follow:on_place(host, said.room, said.name) end
  follow:on_host_pose(host, not secret and avatars:room_of(host) or nil)
  if work + cost > most_work then return put_off_following(now, cost, work) end
  follow:tick()
  followed_ms = now
  work = work + cost
  if offer_changed and work + OFFERING <= most_work then
    show_offer()
    work = work + OFFERING
  end
  return work
end

-- Where the others are, and to them where we are: in a room we mean to stay in, over a link that works. (A resuming link
-- would only queue poses that are old when they arrive, and brings none: the figures would stand about.)
-- `work` so far, answers the work then; no pose or place is read that would bring it over `most_work`.
local function presence(now, work, most_work)
  owed = 0
  if not room:joined() or room.replaying then return work end
  -- (`leaving` alone does not tell: any refusal of the relay's ends it, and the room may still be one of shared battles)
  local stay = not leaving and Announce.plays(room.mode, Room.WANDER)
  if not stay or not app.up() then
    avatars:reset()
    if not stay then avatars:wear(nil) end -- (a link that is tried again leaves us in the room, and as we look in it)
    marks:hide()
    return work
  end
  if avatars.untinted and work + TINTING <= most_work then
    work = work + TINTING
    avatars:tint()
  end
  local at = ffxu.state.room
  -- the poses leave the marks their part; in a frame that is full already the marks do not even look
  local marking = work < most_work and marks:cost(now) or 0
  if backlog then -- (only when all of it fits into what is left)
    marks_turn = not marks_turn and marking > 0 and work + marking <= most_work and marks:waits(now)
    if not marks_turn then marking = 0 end
  end
  most_work = most_work - marking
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
  if backlog then
    if marks_turn then owed = 0 end -- (the poses would ask for room in place of the marks: their turn comes)
    if work + marks.TICK <= most_work + marking then work = marks:tick(now, at.id, ffxu.state.scene.bits, work, most_work + marking) end
  elseif marking > 0 then
    work = marks:tick(now, at.id, ffxu.state.scene.bits, work, most_work + marking)
    owed = owed + marks.owed
  elseif marks:waits(now) then owed = owed + marks:cost(now) end
  whereabouts:tick(now, at, n)
  if not claimed then claim() end
  local key = avatars:ours(lobby.avatar)
  if key ~= avatars.worn then
    if lobby.avatar == Avatars.RING then avatars:wear(nil) -- (nobody sees a figure of us: we look as we do alone)
    elseif key and key ~= 0 then avatars:wear(key) end
  end
  -- (0 would take our figure from the others: Auto waits until it is known whom it gives us)
  if key then sender:tick(now, ffxu.state, lobby:typing(now) or chat_ui.writing and chat_ui:typing(now), key) end
  return work
end

-- What the window and our own part of a frame take in the room as it is now, and how much of that part is the chat's.
local function costs()
  local chatting = talk.able and CHATTING or 0
  return DRAWING + DRAWING_EACH * math.max(0, room:count() - 8) + (battle.open and DRAWING_SHARED or 0),
    (room:joined() and PRESENCE or 0) + chatting, chatting
end

ffxu.on("frame", function()
  local now, work, window = ffxu.clock.ms(), 0, 0
  local most_work = battle.open and MOST_FIGHTING or MOST_WORK
  local jammed = jam_ms and now - jam_ms < JAMMED_FOR_MS or false
  local draws = lobby:due(now, busy) and (not jammed or now - lobby.drawn_ms >= JAMMED_DRAW_MS)
  battle.jammed = jammed
  if talk.granted then chat_ui:follow() end
  local chats = talk.granted and not draws and chat_ui:due(now, busy) and (not jammed or now - chat_ui.drawn_ms >= JAMMED_DRAW_MS / 2)
  if link then
    local fixed, chatting
    window, fixed, chatting = costs()
    local spare = draws and window or chats and DRAWING_CHAT or 0
    behind = put_off + owed > 0 and behind + 1 or 0
    local fight, shown, picks, drawing = 0, false, 0, 0
    if battle.open then -- (a room without shared battles pays for none of it)
      fight, picks = battle:needs(now), fiend_ui:due()
      -- (a turn's time runs while its player waits for this window: the others have the next frame)
      if picks > 0 then draws, chats, spare = false, false, 0 end
      shown = picks == 0 and not draws and not chats and battle_hud:due(now, busy)
        and (not jammed or now - battle_hud.drawn_ms >= JAMMED_DRAW_MS / 2)
      if shown then drawing = battle_costs() end
      spare = spare + fight + picks + drawing
    end
    local at = first
    local less = behind >= (backlog and PATIENCE_BEHIND or PATIENCE) and math.min(put_off + owed, TAKE_WORK) or 0
    if less > 0 then behind = 0 end
    -- (what the last frame read is answered now, so that its cost comes off what this one takes)
    work = handover:answer(now)
    local unswept = next(talk.unswept)
    if talk.uncounted then
      work = work + COUNTING
      talk:count_blocks(BLOCKS_A_FRAME)
    elseif unswept then
      work = work + SWEEPING
      talk:sweep(talk.unswept[chat_ui.scope] and chat_ui.scope or unswept)
    elseif talk.granted and chat_ui.jobs[1] then
      work = work + WRITING
      chat_ui:work()
      chats = chats and not next(talk.unswept) -- the line blocked somebody: the next frame sweeps, then it is drawn
    elseif list_body or list then
      work = work + LISTING + (list_body and #list_body / 16 or 0)
      read_rooms()
    elseif talk.listing then
      work = work + CHAT_LISTING
      local why = talk:read_rows(CHAT_ROWS)
      if why then ffxu.log("a chat message that does not read: " .. why) end
    elseif talk.found and chat_ui:carding() then
      work = work + CHAT_LISTING
      chat_ui:make_cards(CHAT_ROWS)
    end
    -- A message that waited for this frame is read before more is taken, and what the figures asked for has to fit beside all
    -- that is taken: else neither would ever come, while the link brings more than a frame can take.
    local all = most_work - spare - fixed
    local taking = TAKE_WORK - spare - chatting / 2
    if less > 0 then
      if put_off > 0 then work = read_messages(work, work + put_off, all) end
      if owed > 0 then taking = math.min(taking, all - LAST_TAKEN) - owed end
      less = math.min(owed, less)
    end
    if live < WAITING and last - first < LONGEST then work = take_messages(work, taking) else backlog = true end
    jams = backlog and jams + 1 or 0
    if jams >= JAMS then jam_ms = now end
    work = read_messages(work, WORK - spare - less - chatting, all)
    announce:tick()
    if battle.open then work = battle:tick(now, work, most_work - fixed - spare + fight) end
    if picks > 0 then work = work + fiend_ui:update(picks) end
    -- (a Start that was read just now may have brought fiends: then the next frame draws it, and sets that much aside)
    if shown and battle_costs() <= drawing then
      battle_hud:draw(now)
      work = work + drawing
    end
    pay_leave()
    busy = work + chatting > BUSY -- (so with chat a frame that joins a room never draws the window too)
    -- a join that was read just now brings its members' cards and our own first pose
    local counted = window
    if first ~= at then window, fixed = costs() end
    work = presence(now, work + fixed, most_work - (draws and window or chats and DRAWING_CHAT or 0))
    work = follow_host(now, work, most_work - (draws and window or chats and DRAWING_CHAT or 0))
    -- cards nothing was set aside for wait for the next frame, which does, unless they fit
    if window > counted and work + window > most_work then draws = false end
    if talk.able then
      if app.up() then
        region:tick(now, ffxu.state)
        if talk.granted and #talk.waiting > 0 then talk:meet(1) end
        talk:subscribe(region.region, ffxu.state.room.id)
      end
      if next(chat_ui.bubbles) then chat_ui:float(now) end
    end
  else
    busy = false
    follow:tick()
    if talk.uncounted then talk:count_blocks(BLOCKS_A_FRAME) end
  end
  -- (what came just now is drawn at once when that fits, and else as soon as a frame has set the work aside for it)
  if draws or not chats and not busy and not jammed and work + window <= most_work and lobby:due(now) then lobby:draw(now)
  elseif chats then chat_ui:draw(now) end
end)

-- Behind the core's own, which reads the messages they go by.
extras:start()
