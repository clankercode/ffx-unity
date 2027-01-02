-- The multiplayer window: the link, the player's name and colour, the room list, create and join, and the room's members.
-- It draws what main.lua's `app` holds and calls app's functions; it knows nothing of messages.
local Room = require("lib.room")
local Avatars = require("lib.avatars")
local Pose = require("lib.pose")
local WANTS = require("lib.fiend_master").WANTS
local lobby = {}
lobby.__index = lobby

local WINDOW = "lobby"
-- The key that opens and closes the window, and those tried after it. The full stop is beside the chat's slash, but FFXU steps
-- the battle's cameras with it and gives it to a mod only when the player has moved those. So most players have the 6: free in
-- FFXU and in the bundled mods, and here only the last choice of lib/follow.lua.
local ACTION, KEYS = "lobby", { "Period", "Digit6", "NumpadDivide" }
local KEY_NAMES = { Period = ".", Digit6 = "6", NumpadDivide = "numpad /" }
-- Can this game share battles, and seat players on fiends (main.lua says so with each connection)? Then there are Co-op and
-- Fiend Master rooms too, those that players of the desktop mod and the web version made as well. FFXU's own have a tag in their
-- name: the room list says nothing of who is in one, and an FFXU from before only joins those.
lobby.coop, lobby.fiends = false, false
lobby.TAG = " [FFXU]"
-- How high the list of rooms is while each kind is picked to be made, where the kinds have a row: at 1280x720 the window is to
-- fit whole, with a notice and all. Under the two of shared battles a line of text and the row of the turns take 54.
local LIST_HIGH = { [Room.WANDER] = 156, [Room.COOP] = 102, [Room.FIENDS] = 102 }
-- How many avatars each of their rows has: all sixteen names stay on three lines, whichever is picked and bold.
local AVATAR_ROWS = { 5, 6, 5 }
-- The relay's limit for a room's name.
local NAME_MOST = 32
-- The relay's palette (its document, 7.4), RRGGBBAA, with a name for the button, and a lighter shade for the name where the
-- colour itself is hard to read on a button.
lobby.PALETTE = {
  { "Blue", 0x4FC3F7FF }, { "Orange", 0xFFB74DFF }, { "Purple", 0xBA68C8FF, 0xCE93D8FF }, { "Green", 0x81C784FF },
  { "Pink", 0xF06292FF }, { "Yellow", 0xFFF176FF }, { "Teal", 0x4DB6ACFF }, { "Red", 0xE57373FF },
}
lobby.ERRORS = {
  [3] = "No room has that code.", [4] = "Wrong password.", [5] = "The room is full.",
  [9] = "Too fast for the relay: wait a moment.",
}
-- The Link row says that the connection is lost and tried again; these say what comes of it and what the player can do.
local LOST = "Disconnect to stop trying."
local LOST_ROOM = "You are out of %s. " .. LOST
local STATES = {
  off = { "Not connected", "muted" }, connecting = { "Connecting...", "gold" }, up = { "Connected", "good" },
  quiet = { "The relay is quiet", "gold" }, resuming = { "Connection lost, trying again...", "low" },
  closed = { "Closing...", "muted" },
}
-- What the notice's line says while there is no notice.
local PICK, SHARE = "Pick a room, or make one.", "Others can join you with the code."
local NO_PING = 0xFFFF
-- The window is drawn again when something changed, and at most this often: pings arrive all the time.
local DRAW_MS, BUSY_DRAW_MS = 200, 1000
-- Without a link it also looks again this often whether the player has allowed the network.
local LOOK_MS = 1000
-- The player counts as typing this long after a letter: a mod is not told which field has the keys (a gap in API 58).
local TYPING_MS = 3000

-- "#rrggbb" of an RRGGBBAA number.
local function hex(color)
  local r, g, b = math.floor(color / 0x1000000) % 256, math.floor(color / 0x10000) % 256, math.floor(color / 0x100) % 256
  return string.format("#%02x%02x%02x", r, g, b)
end
lobby.hex = hex

function lobby.new(app)
  local store = ffxu.store
  local self = setmetatable({
    app = app, open = false, dirty = true, drawn_ms = -DRAW_MS, cards = {}, set = {},
    -- what is typed; the passwords live here only, never in the store or a log
    form = { name = type(store.name) == "string" and store.name or "Player",
      code = "", password = "", room_name = "", room_password = "", max = 8, mode = Room.WANDER, take_turns = false },
    color = lobby.PALETTE[store.color] and store.color or 1,
    avatar = Avatars.NAMES[store.avatar] and store.avatar or 0, -- 0: Auto
  }, lobby)
  self:bind()
  self:menu()
  return self
end

-- Takes the key as the mod loads: the window is where everything begins. With none free the menu's row still works.
function lobby:bind()
  for _, key in ipairs(KEYS) do
    local ok, bound = ffxu.keys.bind(ACTION, key, "Show or hide the multiplayer window")
    if ok then self.key = KEY_NAMES[bound] or bound return end
  end
end

-- The key went down (FFXU says so only while nobody types and no menu of its own is open). In a battle and in the game's menus
-- the window is not drawn: there the key does nothing, rather than change what nobody sees. Over the Esc menu the window
-- stays up, and the Mods-page row is the control: the key would close it and untick that row. ffxu.state.menu is that menu.
function lobby:press(name)
  if name ~= ACTION or ffxu.state.menu or bit32.band(ffxu.state.scene.bits, Pose.BATTLE + Pose.MENU) ~= 0 then return end
  self:toggle()
  self:menu()
end

-- The row on the mod's page, with whether the window is open.
function lobby:menu()
  ffxu.menu.toggle("window", "Show the multiplayer window", function() return self:toggle() end,
    { description = "Connect to the relay, list, create and join rooms." .. (self.key and " Key: [" .. self.key .. "]" or ""),
      checked = self.open })
end

function lobby:toggle()
  self.open = not self.open
  if self.open then self:changed() else ffxu.ui.close(WINDOW) end
  if self.app.toggled then self.app.toggled() end
  return self.open
end

function lobby:changed() self.dirty = true end

-- Is a room of the list one this version can play in?
local function plays(room)
  return room.mode == Room.WANDER or lobby.coop and room.mode == Room.COOP or lobby.fiends and room.mode == Room.FIENDS
end
lobby.plays = plays

-- The name of a room of shared battles: the tag at its end, whatever of the name has room before it.
function lobby.tagged(name)
  name = name:sub(1, NAME_MOST - #lobby.TAG)
  local last = name:unicode(#name) -- half of a letter beyond the 16 bits would be none at all
  if last and last >= 0xD800 and last <= 0xDBFF then name = name:sub(1, -2) end
  return name .. lobby.TAG
end

-- One room's card: main.lua makes them a slice at a time, as it reads the list, and each once.
function lobby.room_card(r)
  local later = not plays(r)
  local chips = { r.players .. "/" .. r.max_players }
  if r.locked then chips[#chips + 1] = "password" end
  return {
    badge = r.code, title = r.name ~= "" and r.name or "(no name)", mark = Room.MODES[r.mode] or "Unknown mode",
    chips = chips, muted = later,
    -- a muted card is drawn faint: light on dark stays readable there, the usual dark on gold does not
    badge_color = later and "#1c2a30" or nil, badge_text_color = later and "white" or nil,
  }
end

-- The relay lists its rooms in any order; here those that can be joined come first, each kind by name and then code, so
-- that a refresh moves nothing. A room's key says where it goes and ends in its place in the list read (two digits: 64 at
-- most). The keys are plain text: the sort then runs none of the mod's own code.
function lobby.order_key(r, place)
  return string.format("%d%s %s%02d", plays(r) and 1 or 2, r.name, r.code, place)
end

-- `rooms` and their `cards` in the order of `keys`.
function lobby.in_order(keys, rooms, cards)
  table.sort(keys)
  local sorted, sorted_cards = {}, {}
  for i, key in ipairs(keys) do
    local place = tonumber(key:sub(-2))
    sorted[i], sorted_cards[i] = rooms[place], cards[place]
  end
  return sorted, sorted_cards
end

-- app.rooms is another list; its cards.
function lobby:rooms_changed(cards)
  self.cards, self.selected = cards, nil
  self:changed()
end

-- A section's heading, off what is above it.
local function heading(items, text)
  items[#items + 1] = { "space", 8 }
  items[#items + 1] = { "text", text, color = "title", bold = true }
end

-- The hint is given only while the field is empty: with one, text that the mod itself puts there is drawn as dim as the
-- hint (a fault in mp-text-input's fields; when it is mended the hint can stay).
local function field(self, id, key, placeholder, max, password)
  return { "text_input", id = id, value = self.form[key], max = max, password = password,
    placeholder = self.form[key] == "" and placeholder or nil,
    on_change = function(text)
      if (text == "") ~= (self.form[key] == "") then self:changed() end
      self.form[key], self.typed_ms = text, ffxu.clock.ms()
    end }
end

-- Is the player typing in one of the window's fields?
function lobby:typing(now) return self.typed_ms ~= nil and now - self.typed_ms < TYPING_MS end

-- Text the mod puts into a field itself: the window's own `value` would leave the player's typing alone.
function lobby:put(id, key, text) self.form[key], self.set[id] = text, text end

-- Whom the others see us as, and we ourselves while in a room: three rows, Auto first.
function lobby:avatar_items(items)
  local rows = self.avatars
  if not rows or rows.of ~= self.avatar then -- (made once for each pick, not with each drawing)
    local function pick(id)
      self.avatar = tonumber(id) or id
      ffxu.store.avatar = self.avatar
      self:changed()
    end
    rows = { of = self.avatar }
    local i = 0
    for n, most in ipairs(AVATAR_ROWS) do
      local row = {}
      for place = 1, most do
        local key = Avatars.KEYS[i] or 0
        row[place], i = { id = tostring(key), label = Avatars.NAMES[key] or "Auto", active = key == self.avatar }, i + 1
      end
      rows[n] = { "tabs", row, id = n == 1 and "avatar" or "avatar_" .. n, on_click = pick }
    end
    self.avatars = rows
  end
  heading(items, "Avatar")
  for n = 1, #AVATAR_ROWS do items[#items + 1] = rows[n] end
end

function lobby:link_items(items, state)
  local s = STATES[state]
  items[#items + 1] = { "row", "Link", s[1], color = s[2] }
  if state ~= "off" then
    if self.app.handle ~= "" then items[#items + 1] = { "row", "You", self.app.handle } end
    items[#items + 1] = { "button", "Disconnect", on_click = function() self.app.disconnect() end }
    return
  end
  local allowed, why = ffxu.net.allowed()
  -- a mod is not told the relay's address (a gap in API 56): only whose choice it is, for who is about to connect
  items[#items + 1] = allowed and { "row", "Server", "the relay set in FFXU", color = "muted" }
    or { "text", "Off: " .. why, color = "low" }
  heading(items, "Your name and colour")
  items[#items + 1] = field(self, "name", "name", "Name", 24)
  local function pick(id)
    self.color = tonumber(id)
    ffxu.store.color = self.color
    self:changed()
  end
  -- two rows of four: all eight do not fit into one
  local rows = { {}, {} }
  for i, c in ipairs(lobby.PALETTE) do
    local row = rows[i <= 4 and 1 or 2]
    row[#row + 1] = { id = tostring(i), label = c[1], active = i == self.color, color = hex(c[3] or c[2]) }
  end
  items[#items + 1] = { "tabs", rows[1], id = "color", on_click = pick }
  items[#items + 1] = { "tabs", rows[2], id = "color_2", on_click = pick }
  self:avatar_items(items)
  items[#items + 1] = { "button", "Connect", on_click = function()
    ffxu.store.name = self.form.name
    self.app.connect(self.form.name, lobby.PALETTE[self.color][2])
  end }
end

function lobby:select(i)
  local r = self.app.rooms[i]
  if not r then return end
  if not plays(r) then self.set.rooms = self.selected or 0 -- (API 66: a click picks a card unless the mod says otherwise)
  else -- the line under the list says why the others are grey
    self.selected = i
    self:put("code", "code", r.code)
    self.app.notice = r.locked and "This room has a password." or nil
  end
  self:changed()
end

function lobby:list_items(items)
  local form, app = self.form, self.app
  heading(items, "Rooms")
  if #self.cards == 0 then items[#items + 1] = { "text", "No open rooms.", color = "muted" }
  else
    items[#items + 1] = { "cards", self.cards, id = "rooms", max_height = lobby.coop and LIST_HIGH[form.mode] or 220, selected = self.selected or 0,
      on_select = function(i) self:select(i) end }
  end
  for _, r in ipairs(app.rooms) do
    if not plays(r) then
      items[#items + 1] = { "text", "Grey rooms need a later version of this mod.", color = "muted" }
      break
    end
  end
  if app.more_rooms > 0 then
    items[#items + 1] = { "text", "and " .. app.more_rooms .. " more: join them by code", color = "muted" }
  end
  items[#items + 1] = { "button", "Refresh", on_click = function() app.refresh() end }

  heading(items, "Join by code")
  items[#items + 1] = field(self, "code", "code", "Four letters", 8)
  items[#items + 1] = field(self, "password", "password", "Password, if it has one", 32, true)
  items[#items + 1] = { "button", "Join", on_click = function()
    if not app.busy() and app.join(form.code, form.password) then self:put("password", "password", "") end
  end }

  heading(items, lobby.coop and "Create a room" or "Create a Wander room")
  if lobby.coop then self:mode_items(items) end
  items[#items + 1] = field(self, "room_name", "room_name", "Room name", 32)
  items[#items + 1] = field(self, "room_password", "room_password", "Password, or none", 32, true)
  local sizes = {}
  for n = 2, 8 do sizes[n - 1] = { id = tostring(n), label = tostring(n), active = n == form.max } end
  items[#items + 1] = { "text", "Players at most", color = "muted" }
  items[#items + 1] = { "tabs", sizes, id = "max", on_click = function(id) form.max = tonumber(id) self:changed() end }
  items[#items + 1] = { "button", "Create", on_click = function()
    local name = form.room_name ~= "" and form.room_name or form.name .. "'s room"
    local mode = lobby.coop and form.mode or Room.WANDER
    if not app.busy() and app.create(name, form.room_password, form.max, mode, form.take_turns) then
      self:put("room_password", "room_password", "")
    end
  end }
end

-- What kind of room to make, for a game that can share battles.
function lobby:mode_items(items)
  local form = self.form
  -- (options: { id, label, value }; the value stays here, since a tab has no such field)
  local function choice(id, key, options)
    local tabs, values = {}, {}
    for i, o in ipairs(options) do tabs[i], values[o[1]] = { id = o[1], label = o[2], active = o[3] == form[key] }, o[3] end
    items[#items + 1] = { "tabs", tabs, id = id, on_click = function(picked)
      form[key] = values[picked]
      self:changed()
    end }
  end
  local modes = { { "wander", "Wander", Room.WANDER }, { "coop", "Co-op", Room.COOP } }
  if lobby.fiends then modes[3] = { "fiends", "Fiend Master", Room.FIENDS }
  elseif form.mode == Room.FIENDS then form.mode = Room.WANDER end -- (picked on an earlier connection)
  choice("mode", "mode", modes)
  if form.mode == Room.WANDER then return end
  items[#items + 1] = { "text", form.mode == Room.COOP and "You fight the host's battles together."
    or "Some of you play the party, the others the fiends.", color = "muted" }
  choice("turns", "take_turns", { { "own", "Own characters", false }, { "turns", "Take turns", true } })
end

local function member_card(app, m, place)
  local room = app.room
  local chips, me = {}, m.id == room.me
  local at, here = app.where(m)
  if here then chips[#chips + 1] = { text = "here", color = "good" } end -- first and in a colour of its own: it changes
  if me or m.ffxu then chips[#chips + 1] = { text = "FFXU", color = "accent" } end
  if me then chips[#chips + 1] = "you" end
  if m.spectator then chips[#chips + 1] = "watching"
  elseif room.mode == Room.FIENDS and m.role == WANTS then chips[#chips + 1] = { text = "fiends", color = "bad" } end
  if m.link ~= 0 then chips[#chips + 1] = { text = Room.LINKS[m.link] or "?", color = "low" } end
  if m.ping_ms ~= NO_PING then chips[#chips + 1] = m.ping_ms .. " ms" end
  return {
    badge = tostring(place), badge_color = hex(m.color), badge_text_color = "black", title = m.name, sub = at,
    mark = m.id == room.host and "host" or "", mark_color = "gold", chips = chips,
    highlight = me, muted = m.gone,
  }
end

function lobby:room_items(items)
  local room = self.app.room
  local cards = {}
  for i, m in ipairs(room:list()) do cards[i] = member_card(self.app, m, i) end
  heading(items, room.name ~= "" and room.name or "(no name)")
  items[#items + 1] = { "row", "Code", room.code, color = "gold" }
  items[#items + 1] = { "row", "Mode", Room.MODES[room.mode] or "Unknown mode" }
  if room.mode == Room.COOP or room.mode == Room.FIENDS then
    local known = room:known() -- (they are read where their price is set aside: lib/battle.lua)
    local values = known and known.values
    local limit = values and values.turn_timeout_s
    items[#items + 1] = { "row", "Turns", values and (values.take_turns and "taken in turn" or "own characters")
      .. (limit > 0 and ", " .. limit .. " s each" or ", no limit") or "-" }
    local shared, why = self.app.shares()
    items[#items + 1] = { "text", shared and "Battles are shared." or why or "Looking who can share battles...", id = "shares",
      color = shared and "good" or "gold" }
  end
  if room.mode == Room.FIENDS then
    -- (by what the relay says: a press that it did not take can be made again)
    local wants = room.members[room.me].role == WANTS
    items[#items + 1] = { "row", "Fiends", self.app.masters(), id = "masters" }
    items[#items + 1] = { "button", wants and "Play the party instead" or "Play the fiends",
      on_click = function() self.app.want_fiends(not wants) end }
  end
  items[#items + 1] = { "row", "Players", room:players() .. " of " .. room.max_players }
  -- (a Fiend Master room has two rows more, and why no battle is shared may take two lines: the window still fits whole)
  items[#items + 1] = { "cards", cards, id = "members", max_height = room.mode == Room.FIENDS and 288 or 320 }
  self:avatar_items(items)
  items[#items + 1] = { "button", "Leave the room", on_click = function() self.app.leave() end }
end

function lobby:draw(now)
  self.dirty, self.drawn_ms = false, now
  local app, items = self.app, {}
  local state = app.state()
  self:link_items(items, state)
  local notice = app.notice or ""
  if app.lost() then
    local name = app.lost_room()
    notice = not app.room:joined() and name and LOST_ROOM:format(name ~= "" and name or "the room") or LOST
  end
  -- Above the room or the list, where it is in sight however long they are. With no notice the line gives a hint, so that
  -- no button moves when one comes (an empty line, or one of spaces, has no height).
  local joined, up = app.room:joined(), app.up()
  local hint = joined and SHARE or up and PICK or ""
  items[#items + 1] = { "text", notice ~= "" and notice or hint, id = "notice", color = notice ~= "" and "gold" or "muted" }
  if joined then self:room_items(items)
  elseif up then self:list_items(items) end -- nothing in it works without the relay
  ffxu.ui.window(WINDOW, {
    -- from the top down: with its middle pinned the window would jump whenever its height changes
    -- (at 1280x720 the screen is 900 high: a full Fiend Master room takes 836 of the 860 under the window's top)
    title = "Multiplayer", anchor = "top_left", x = 24, y = 40, width = 440, max_height = 840,
    show = { "field", "pc_menu" }, -- over the Esc menu too: that is where it is switched on
    draggable = true, closable = true, remember = true,
    on_close = function()
      self.open = false
      self:menu()
      if app.toggled then app.toggled() end
    end,
    items = items,
  })
  for id, text in pairs(self.set) do ffxu.ui.set(WINDOW, id, text) end
  self.set = {}
end

-- Is the window to be drawn now? When something changed; less often in a busy frame.
function lobby:due(now, busy)
  if not self.open then return false end
  local since = now - self.drawn_ms
  if self.dirty then return since >= (busy and BUSY_DRAW_MS or DRAW_MS) end
  return since >= LOOK_MS and self.app.state() == "off"
end

return lobby
