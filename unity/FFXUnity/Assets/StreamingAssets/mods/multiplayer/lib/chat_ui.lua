-- The chat window: what was said, a scope at a time, and the field to write in. It draws what lib/chat.lua's talk holds.
-- There is no call to scroll a window's body, so it shows as many of the newest lines as fit, and "Earlier" turns back.
-- Without chat it is not there, unless the player asks for it: then it says what is missing, and the way to it.
local Chat = require("lib.chat")
local Ink = require("lib.ink")
local Pose = require("lib.pose")
local ui = {}
ui.__index = ui

local WINDOW = "chat"
local PARTY, REGION, WORLD, DM = Chat.PARTY, Chat.REGION, Chat.WORLD, Chat.DM
local ORDER, NAMES = { PARTY, REGION, WORLD, DM }, { [PARTY] = "Party", [REGION] = "Region", [WORLD] = "World", [DM] = "DM" }
-- The lines get this many rows of text of about this many letters each, a handle's row counted; the most lines of a page.
local ROWS, LETTERS, PAGE = 14, 50, 14
-- A window's text item takes no more than this.
local ITEM = 200
-- So many characters of a line are tidied at once: with sending it, half of what a handler may always do (20,000 steps).
local TIDY = 24
local DRAW_MS, BUSY_DRAW_MS = 200, 1000
-- A mod is not told that its field lost the keys (Esc, a click elsewhere): after this long without a letter nobody types.
local IDLE_MS = 10000
-- The first of these that is free opens the field. Enter does not: it is the game's own Confirm, which no mod can bind or keep
-- from the game, so the same press would talk to whoever stands there, or open a save sphere.
local KEYS, KEY_NAMES = { "Slash", "L", "N", "B" }, { Slash = "/" }

-- A line stands over its speaker's head for this long, in the place of the name; a figure's tag takes no more letters.
local BUBBLE_MS, TAG = 6000, 24

local function wait(ms)
  local s = math.max(1, math.ceil(ms / 1000))
  return s < 120 and s .. " s" or math.ceil(s / 60) .. " min"
end
local STATES = { [0] = "offline", [1] = "online", [2] = "reconnecting" }
local NO_SCOPE = { [PARTY] = "Join a room to talk to your party.", [REGION] = "Region chat is off, or you are in no region now.",
  [WORLD] = "World chat is off in Settings, Mods." }
local REFUSED = {
  [0] = "The connection was lost: that line may not have arrived.",
  [1] = function(ms) return "Too fast: wait " .. wait(ms) .. "." end,
  [2] = "That line is too long.", [3] = "There is nothing in that line.", [4] = "They are not online.",
  [5] = function(ms) return "The relay's operator muted you: " .. wait(ms) .. " left." end,
  [7] = "You said that already.", [8] = "They take no direct messages from you.",
  [9] = "They left: that line may not have arrived.", [10] = "You cannot write to them.",
  [11] = "World chat is turned off on this relay.",
}
-- Why a line was not said, in words. reason: the relay's (its document, 6.7), 0 for a lost connection.
function ui.refusal(reason, retry_ms, scope)
  if reason == 6 then return NO_SCOPE[scope] or REFUSED[10] end
  local words = REFUSED[reason] or "The relay did not take that line."
  return type(words) == "function" and words(retry_ms) or words
end

-- talk: lib/chat.lua's. where: { room = the room, region() = the region we are in,
-- region_name(), name_of(region), figures() = lib/avatars.lua's figures by member, link() = the link's state or "off",
-- lobby_open() and open_lobby() = the multiplayer window }.
-- shown: the chat is not hidden (kept across restarts). asked: the player wants the window though there is no chat. up: one of
-- the two holds now, so there is a window, but for where it is `away`. told: that a relay has no chat was said in this run.
function ui.new(talk, where)
  local self = setmetatable({ talk = talk, where = where, scope = WORLD, shown = ffxu.store.chat_shown ~= false, writing = false,
    draft = "", jobs = {}, back = 0, unread = {}, bubbles = {}, regions = {},
    asked = false, up = false, told = false, away = false, dirty = true, drawn_ms = -DRAW_MS, touched = 0 }, ui)
  talk.refused = function(said, reason, retry_ms) self:refused(said, reason, retry_ms) end
  talk.over = function() self:over() end
  -- Whoever turns Chat on in Settings wants to see it: that is kept at once, for the chat may come only with a later connection.
  talk.turned = function(on)
    if on then self.shown, ffxu.store.chat_shown = true, true end
    self:show(on)
  end
  self:menu()
  return self
end

function ui:menu()
  ffxu.menu.toggle("chat", "Show the chat window", function()
    self:show(not self.up)
    return self.up
  end, { description = "On the field, away in battles and scenes. Without chat it says what is missing.", checked = self.up })
end

-- Something changed that the window goes by: it is drawn again, or goes, and the box on the mod's page follows.
function ui:news()
  self.dirty = true
  local granted = self.talk.granted
  if granted and self.asked then self.asked, self.shown, ffxu.store.chat_shown = false, true, true end
  local up = self.asked
  if granted then up = self.shown end
  if not up then
    self.writing = false
    if self.drawn then
      self.drawn = false
      ffxu.ui.close(WINDOW)
    end
  end
  if up == self.up then return end
  self.up = up
  self:menu()
end

-- A new session. A relay without chat is told of once in a run, to who has Chat on and did not hide it.
function ui:welcomed()
  if not self.talk.on or not self.talk.asked or self.talk.able or not self.shown or self.told then return end
  self.told = true
  self:show(true)
end

-- Is the player in a battle or a scene? There the window is away: FFXU has its Skip cutscene button where it stands.
-- (The cutscene bit alone goes off with each subtitle and in a scene without the player's character; before a game is loaded
-- there is no place.) A menu, a battle's results page and a load change nothing: what comes after them says it.
local function elsewhere(before)
  local s = ffxu.state
  local bits = s.scene.bits
  if bit32.band(bits, Pose.BATTLE) ~= 0 then return true end
  if bit32.band(bits, Pose.MENU + Pose.LOADING) ~= 0 then return before end
  if bit32.band(bits, Pose.CUTSCENE) ~= 0 then return true end
  return bit32.band(bits, Pose.DIALOG + Pose.NO_PLAYER) ~= 0 and not s.control and s.place ~= nil
end

-- Once a frame, and before the field is opened. The line that was being written is there when the field is opened again.
function ui:follow()
  local away = elsewhere(self.away)
  if away == self.away then return end
  self.away, self.dirty = away, true
  if away then
    self.writing = false
    if self.drawn then
      self.drawn = false
      ffxu.ui.close(WINDOW)
    end
  end
end

-- The player wants the window, or wants it gone. Without chat that hides no chat: closing what it says then is not kept.
function ui:show(on)
  if self.talk.granted then self.shown, ffxu.store.chat_shown = on, on else self.asked = on end
  -- (without chat nobody looked while there was no window; with it main.lua follows in every frame, hidden or not)
  if on and not self.up and not self.talk.granted then self.away = elsewhere(false) end
  self:news()
end

-- Takes a key once there is a relay that chats: who does not chat keeps them all.
function ui:bind()
  if self.key then return end
  for _, key in ipairs(KEYS) do
    local ok, bound = ffxu.keys.bind("chat", key, "Write a chat line")
    if ok then self.key = KEY_NAMES[bound] or bound return end
  end
end

-- Something was said in a scope, or (no line) what the window says of the relay changed.
function ui:heard(scope, line)
  self.dirty = true
  if line then self:bubble(scope, line) end
  if self.talk.granted then self:bind() else self:hush() end
  if not line then
    if scope == self.scope then self.back = 0 end
    local new = self.unread[scope or 0]
    if scope and new then self.unread[scope] = #self.talk.lines[scope] > 0 and math.min(new, #self.talk.lines[scope]) or nil end
    for id, b in pairs(self.bubbles) do if self.talk.blocked[b.speaker] then self:unsay(id) end end
    self:news()
  elseif scope ~= self.scope then
    if line.handle and not line.history and not line.mine then self.unread[scope] = math.min(99, (self.unread[scope] or 0) + 1) end
  elseif self.back > 0 then self.back = math.min(self.back + 1, Chat.KEPT - 1) end -- the page that is read stays
end

-- No chat now: what was being written and what stands over the heads goes (and the window, by news()).
function ui:hush()
  for id in pairs(self.bubbles) do self:unsay(id) end
  self.jobs, self.looking, self.writing = {}, false, false
end

-- ---- over the heads --------------------------------------------------------------------------------------------------

-- In quotation marks, both inside the letters a tag takes: it stands where the name does, and must not pass for one.
local function tag_of(text)
  if #text <= TAG - 2 then return '"' .. text .. '"' end
  local cut = TAG - 3
  local unit = text:unicode(cut)
  if unit >= 0xD800 and unit < 0xDC00 then cut = cut - 1 end
  return '"' .. text:sub(1, cut) .. '\u{2026}"'
end

-- The name is back over a head.
function ui:unsay(id)
  local f = self.bubbles[id].figure
  self.bubbles[id] = nil
  f.handle:set({ name = f.name })
end

-- A line somebody said now, in the party or the region. Only who is to be seen gets one; our own leader has no tag.
function ui:bubble(scope, line)
  if scope ~= PARTY and scope ~= REGION or line.history or line.mine or not line.handle then return end
  local f = self.where.figures()[line.from]
  if not f or not f.visible then return end
  self.bubbles[line.from] = { figure = f, speaker = line.name, text = tag_of(line.text), ends = ffxu.clock.ms() + BUBBLE_MS }
end

-- Once a frame, after the figures were moved. The figure's own record keeps the name, which lib/avatars.lua sets again with
-- anything else that changes: then the line is put back over it.
function ui:float(now)
  for id, b in pairs(self.bubbles) do
    local f = b.figure
    if self.where.figures()[id] ~= f then self.bubbles[id] = nil
    elseif now >= b.ends or not f.visible then self:unsay(id)
    elseif b.model ~= f.model or b.name ~= f.name or b.color ~= f.color then
      b.model, b.name, b.color = f.model, f.name, f.color
      f.handle:set({ name = b.text })
    end
  end
end

-- Why nothing can be said in a scope now, or nil. partner: whom a DM would go to.
function ui:closed(scope, partner)
  if scope == PARTY and not self.where.room:joined() then return NO_SCOPE[PARTY] end
  if scope == REGION and bit32.band(self.talk.listen, Chat.HEAR_REGION) == 0 then return "Region chat is off in Settings, Mods." end
  if scope == REGION and self.where.region() == 0 then return "You are in no region now: nobody would hear you here." end
  if scope == WORLD and bit32.band(self.talk.listen, Chat.HEAR_WORLD) == 0 then return NO_SCOPE[WORLD] end
  if scope == DM and not partner then return "Pick somebody with Who first, or write /dm, a name and the line." end
end

function ui:pick(scope)
  self.scope, self.back, self.unread[scope], self.looking = scope, 0, nil, false
  self:draw(ffxu.clock.ms())
end

-- Is the player writing a line? For the others, who see it over our figure.
function ui:typing(now) return self.writing and now - self.touched < IDLE_MS end

-- Opens the field and gives it the keys. The key that does it is not typed: so when that is the slash a command begins with,
-- it is put into an empty field (by_key), or "/block Yuna" would go out as "block Yuna", for everybody to read. A button
-- types nothing, and takes a slash that stands alone away.
function ui:write(by_key)
  if not self.talk.granted then return end
  self:follow()
  if self.away then return end
  if not self.shown then self:show(true) end
  self.touched, self.writing = ffxu.clock.ms(), true
  self:draw(self.touched)
  if self.draft == "" or self.draft == "/" then self:put(by_key and self.key == "/" and "/" or "") end
  ffxu.ui.focus(WINDOW, "line")
end
function ui:stop()
  self.writing = false
  self:draw(ffxu.clock.ms())
end

function ui:put(text)
  self.draft = text
  ffxu.ui.set(WINDOW, "line", text)
end

-- Enter in the field. A line that cannot be sent stays in it. What is not tidied in one step waits in `jobs`, and so does
-- every line after it: the frame handler goes on with it, and the field is free for the next one.
function ui:submit(text)
  self.draft, self.touched = text, ffxu.clock.ms()
  local job = { text = text, tidy = Chat.tidy(text), scope = self.scope, partner = self.talk.partner }
  if self.jobs[1] or not job.tidy:step(TIDY) then
    self.jobs[#self.jobs + 1] = job
    return self:put("")
  end
  local why = self:finish(job)
  if why == nil then self:put("") elseif why then self.talk:note(job.scope, why) end
  self:draw(self.touched)
end

-- Goes on with the oldest line that waits: a step of tidying it, or what is to be done with it.
function ui:work()
  local job = self.jobs[1]
  if not job.tidy.done then return job.tidy:step(TIDY) end
  table.remove(self.jobs, 1)
  local why = self:finish(job)
  self.dirty = true
  if why == nil then return end
  -- back into the field, unless the next line is being written there: then it is quoted
  if self.draft == "" and self.writing and self.scope == job.scope then self:put(job.text)
  else why = (why or "Not said.") .. " (" .. job.text .. ")" end
  if why then self.talk:note(job.scope, why) end
end

-- The session is over: a line that waits was for that one, and so was the id a DM goes to.
function ui:over()
  local jobs = self.jobs
  self.jobs, self.looking = {}, false
  for _, job in ipairs(jobs) do self:refused({ scope = job.scope, text = job.text, to = job.partner and job.partner.id }, 0, 0) end
end

-- The link is away for now. The answer to a search is not sent again, so one that waits for it is over.
function ui:cut()
  if self.looking and not self.talk.found then self.looking, self.dirty = false, true end
end

-- Says a tidied line, or does what it asks for. Nil when that is done, false when it is to stay in the field, else why not.
function ui:finish(job)
  local line, why = job.tidy.line, job.tidy.why
  if why == "empty" or line and line:match("^/+$") then
    if self.draft == "" or self.draft == job.text then self.writing = false end
    return nil
  end
  if line and line:sub(1, 1) == "/" then
    why = self:command(line)
    job.scope = self.scope -- where the player looks now
    if why then self.looking = false end
    return why
  end
  self.looking, self.back = false, 0
  if why then return ui.refusal(2) end
  why = self:closed(job.scope, job.partner)
  if why then return job.scope ~= REGION and why end -- (the line over the Region tab's says it already, for as long as it is so)
  if not self.talk:say(job.scope, line, job.partner) then return "The link takes nothing now: try again." end
end

-- Words of ours where the player looks.
function ui:say_so(words)
  self.looking = false
  self.talk:note(self.scope, words)
end

-- ---- the players ----------------------------------------------------------------------------------------------------

function ui:look(prefix)
  self.looking, self.picked, self.hint = true, nil, nil
  if not self.talk:who(prefix) then return "That cannot be looked for now." end
end

local commands = {}
function commands.who(self, rest) return self:look(rest) end
function commands.dm(self, rest)
  if rest == "" then return "Write /dm, a name and the line." end
  local one, text = self.talk:find(rest)
  if not one then
    local why = self:look(rest:match("^%S+"))
    if why then return why end
    self.hint = "Nobody of that name was met yet: pick one."
    return false -- the line stays until one is picked
  end
  self.talk:write_to(one.id, one.handle)
  -- not pick(), which draws: a line that took frames to tidy ends in a step of work() that has no room for that
  self.scope, self.back, self.unread[DM], self.looking, self.dirty = DM, 0, nil, false, true
  if text ~= "" and not self.talk:say(DM, text, self.talk.partner) then return "The link takes nothing now: try again." end
end
function commands.block(self, rest)
  if rest == "" then return "Write /block and a name." end
  local name = self.talk:heard_of(rest)
  if not name then return "Nobody named " .. rest .. " was met yet: nobody is blocked. Who lists the players." end
  self:say_so(self.talk:block(name, true) or "Blocked " .. name .. ".")
end
function commands.unblock(self, rest)
  if rest == "" then return "Write /unblock and a name." end
  self:say_so(self.talk:block(rest, false) or "No longer blocked: " .. rest .. ".")
end

-- A line that starts with a slash is never said. Nil when it was done, false when it is to stay in the field, else why not.
function ui:command(line)
  local word, rest = line:match("^/+(%S*)%s*(.*)$") -- (the key's slash and one typed)
  local run = commands[word:lower()]
  if not run then return "There are /who, /dm, /block and /unblock. To say this, take the / away." end
  return run(self, rest)
end

local function plural(n) return n == 1 and "1 player" or n .. " players" end

function ui:card(row)
  local flags = row.flags
  return { badge_color = Ink.hex(row.color), title = row.handle, sub = self.regions[row.region] or "",
    mark = row.id == self.talk.me and "you" or self.talk:is_blocked(row.handle) and "blocked"
      or flags >= Chat.RECONNECTING and "reconnecting" or bit32.band(flags, Chat.DM_OPEN) == 0 and "no DMs" or "" }
end

-- Is there some of a list left to make cards of?
function ui:carding() return self.talk.found ~= nil and (self.carded ~= self.talk.found or #self.cards < #self.talk.found.entries) end

-- Makes the cards of up to `most` more rows. A region's name is dear to read the first time: one a frame.
function ui:make_cards(most)
  local found = self.talk.found
  if self.carded ~= found then self.carded, self.cards, self.picked = found, {}, nil end
  local cards, asked = self.cards, false
  for i = #cards + 1, math.min(#found.entries, #cards + most) do
    local region = found.entries[i].region
    if region > 0 and not self.regions[region] then
      if asked then return end
      asked, self.regions[region] = true, self.where.name_of(region) or "?"
    end
    cards[i] = self:card(found.entries[i])
  end
  if #cards == #found.entries then self.dirty = true end
end

-- The list Who gave.
function ui:who_items(items)
  local found = self.talk.found
  if not found or self:carding() then
    items[#items + 1] = { "text", "Looking...", size = 13, color = "muted" }
    return
  end
  local n = #found.entries
  local head = self.hint or n < found.total and n .. " of " .. plural(found.total) .. ": /who and the first letters finds the others." or plural(n) .. "."
  items[#items + 1] = { "text", head, id = "found", size = 12, color = "muted" }
  if n > 0 then
    items[#items + 1] = { "cards", self.cards, id = "players", max_height = 260, selected = self.picked or 0,
      on_select = function(i)
        if self.talk.found == found then self.picked = i end -- else a newer list came, and is about to be drawn
        self:draw(ffxu.clock.ms())
      end }
  end
  if n == 0 then return end
  -- There from the start, grey until somebody is picked: the window stands on its lower edge, so buttons that came with the
  -- pick would move the list up and lie where the row was, under the pointer.
  local row = self.picked and found.entries[self.picked]
  if row and row.id == self.talk.me then row = nil end
  items[#items + 1] = { "tabs", { { id = "dm", label = "Write to them", disabled = not row },
    { id = "block", label = row and self.talk:is_blocked(row.handle) and "Unblock" or "Block", disabled = not row } }, id = "player",
    on_click = function(id) if row then self:player(id, row) end end }
end

function ui:player(id, row)
  if id == "block" then
    local why = self.talk:block(row.handle, not self.talk:is_blocked(row.handle))
    if why then self:say_so(why) end
    if self.cards[self.picked] then self.cards[self.picked] = self:card(row) end
    return self:draw(ffxu.clock.ms())
  end
  if self.talk:is_blocked(row.handle) then
    self:say_so("You blocked " .. row.handle .. ".")
    return self:draw(ffxu.clock.ms())
  end
  self.talk:write_to(row.id, row.handle)
  local text = self.draft:match("^/+[dD][mM]%s+%S+%s*(.*)$") -- what was to be said to a name nobody had yet
  self:pick(DM)
  if text then self:put(text) end
  self:write()
end

-- The relay did not take a line. It goes back into the field, or, when the player writes the next one already, is quoted.
function ui:refused(said, reason, retry_ms)
  local words = ui.refusal(reason, retry_ms, said.scope)
  local partner = self.talk.partner
  if self.draft == "" and self.writing and self.scope == said.scope and (said.scope ~= DM or partner and partner.id == said.to) then
    self:put(said.text)
  else words = words .. " (" .. said.text .. ")" end
  self.talk:note(said.scope, words)
end

-- ---- drawing --------------------------------------------------------------------------------------------------------

-- Bytes rather than letters: wide characters take more of them, so that the guess errs on the side of too few lines.
local function rows(text) return math.max(1, math.ceil(#ffxu.bytes.to_utf8(text) / LETTERS)) end

-- The first and last line of the page that ends `back` lines before the newest.
function ui:page()
  local lines = self.talk.lines[self.scope]
  local last = math.max(math.min(#lines, 1), #lines - self.back)
  local first, room = last, ROWS
  for i = last, math.max(1, last - PAGE + 1), -1 do
    room = room - rows(lines[i].text) - 1
    if room < 0 and i < last then break end
    first = i
  end
  return lines, first, last
end

local function text_items(items, text, color)
  while text ~= "" do
    local cut = ITEM
    local unit = text:unicode(cut)
    if #text > cut and unit >= 0xD800 and unit < 0xDC00 then cut = cut - 1 end -- never through an emoji
    items[#items + 1] = { "text", text:sub(1, cut), size = 14, color = color }
    text = text:sub(cut + 1)
  end
end

local function name_of(line)
  if not line.to or line.to == 0 then return line.handle end
  return line.mine and "To " .. (line.to_handle or "a player") or line.handle .. " (to you)"
end

function ui:line_items(items)
  local lines, first, last = self:page()
  self.first = first
  if last == 0 then
    items[#items + 1] = { "text", "Nothing said here yet.", size = 13, color = "muted" }
    return
  end
  local before
  for i = first, last do
    local line = lines[i]
    if not line.handle then
      items[#items + 1] = { "text", line.text:sub(1, ITEM), size = 12, color = "muted" }
      before = nil
    else
      local name = name_of(line)
      if name ~= before then items[#items + 1] = { "text", name, size = 12, bold = true, color = line.color } end
      before = name
      text_items(items, line.text)
    end
  end
end

function ui:head()
  if self.scope == REGION then return self:closed(REGION) or self.where.region_name() end
  if self.scope == DM then
    local p = self.talk.partner
    if not p then return "Nobody to write to yet." end
    return "With " .. p.handle .. (self.talk.contacts[p.id] and ": " .. STATES[self.talk.contacts[p.id]] or "")
  end
end

-- Those we exchanged DMs with, to pick whom the next line goes to.
function ui:partner_items(items)
  local tabs = {}
  for i, p in ipairs(self.talk.partners) do
    local state = self.talk.contacts[p.id]
    tabs[i] = { id = tostring(i), label = p.handle .. (state and state ~= 1 and " (" .. STATES[state] .. ")" or ""), active = p == self.talk.partner }
  end
  items[#items + 1] = { "tabs", tabs, id = "partner", on_click = function(id)
    self.talk.partner = self.talk.partners[tonumber(id)] or self.talk.partner
    self:draw(ffxu.clock.ms())
  end }
end

-- Why there is no chat now and what to do about it, in words; and is the next step one in the multiplayer window?
function ui:missing()
  local talk, link = self.talk, self.where.link()
  local off = link == "off" or link == "closed"
  -- This relay was asked and has none: also with Chat off now, another Connect to it would bring nothing.
  if talk.asked and not talk.able and not off and link ~= "connecting" then
    return "This relay has no chat.", "All else works. To chat, connect to a relay that has it.", false
  end
  if not talk.on then
    local turn = "Turn Chat on in Settings \u{203A} Mods \u{203A} Multiplayer"
    if talk.able then return "Chat is off.", turn .. ": it goes on at once.", false end
    return "Chat is off.", turn .. (off and ", then press Connect." or ", then Disconnect and Connect again."), true
  end
  if off then return "Not connected to a relay.", "Press Connect in the multiplayer window: chat starts with the connection.", true end
  if not talk.asked then
    return "Chat starts with your next connection.", "This one began without it: press Disconnect in the multiplayer window, then Connect.", true
  end
  return "Connecting...", "Chat starts when the relay answers.", false
end

function ui:window(show, items)
  self.drawn = true
  ffxu.ui.window(WINDOW, {
    title = "Chat", anchor = "bottom_left", x = 24, y = -24, width = 420, show = show, draggable = true, remember = true,
    closable = true, on_close = function() self:show(false) end, items = items,
  })
end

function ui:draw(now)
  self.talk:sweep(self.scope)
  self.dirty, self.drawn_ms = false, now
  if not self.up or self.away then return end
  if not self.talk.granted then
    local what, how, lobby = self:missing()
    local items = { { "text", what, id = "missing", size = 14, bold = true, color = "gold" }, { "text", how, id = "how", size = 13 } }
    if lobby and not self.where.lobby_open() then
      items[3] = { "button", "Show the multiplayer window", on_click = function() self.where.open_lobby() end }
    end
    return self:window({ "field", "pc_menu" }, items) -- over the Esc menu too, where the player asked for it
  end
  local tabs = {}
  for i, scope in ipairs(ORDER) do
    local new = self.unread[scope]
    tabs[i] = { id = tostring(scope), label = new and NAMES[scope] .. " (" .. new .. ")" or NAMES[scope], active = scope == self.scope and not self.looking,
      color = new and "gold" or nil }
  end
  local items = { { "tabs", tabs, id = "scope", on_click = function(id) self:pick(tonumber(id)) end } }
  if self.looking then self:who_items(items)
  else
    local head = self:head()
    if head then items[2] = { "text", head, id = "head", size = 12, color = "muted" } end
    if self.scope == DM and #self.talk.partners > 1 then self:partner_items(items) end
    self:line_items(items)
  end
  if self.writing then
    items[#items + 1] = { "text_input", id = "line", value = self.draft, placeholder = "Say something", max = 256, focus = true,
      on_change = function(text) self.draft, self.touched = text, ffxu.clock.ms() end,
      on_submit = function(text) self:submit(text) end }
  end
  local todo = { { id = "write", label = self.key and "Write (" .. self.key .. ")" or "Write", active = self.writing and not self.looking } }
  todo[2] = { id = "who", label = "Who", active = self.looking }
  if not self.looking and self.first > 1 then todo[#todo + 1] = { id = "earlier", label = "Earlier" } end
  if not self.looking and self.back > 0 then todo[#todo + 1] = { id = "latest", label = "Latest" } end
  items[#items + 1] = { "tabs", todo, id = "todo", on_click = function(id) self:act(id) end }
  self:window("field", items)
end

function ui:act(id)
  if id == "who" then
    if self.looking then self.looking = false
    else
      local why = self:look("")
      if why then self:say_so(why) end
    end
    return self:draw(ffxu.clock.ms())
  end
  if id == "write" then
    if self.writing and not self.looking and self:typing(ffxu.clock.ms()) then return self:stop() end
    return self:write()
  end
  if id == "earlier" then
    local lines = self.talk.lines[self.scope]
    -- (the page on the screen may be another scope's, or lines that went: then this one's newest)
    self.back = math.max(0, math.min(#lines - self.first + 1, #lines - 1))
  else self.back = 0 end
  self:draw(ffxu.clock.ms())
end

-- Is the window to be drawn now? When something changed; less often in a busy frame.
function ui:due(now, busy)
  return self.dirty and self.up and not self.away and now - self.drawn_ms >= (busy and BUSY_DRAW_MS or DRAW_MS)
end

return ui
