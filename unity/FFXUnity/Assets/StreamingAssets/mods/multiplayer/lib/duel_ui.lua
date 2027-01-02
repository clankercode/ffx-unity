-- The windows of a duel: whom to challenge (beside the room's own window), the card of a duel on its way (the challenge, the
-- draft, both teams), the little one while it is fought, and how it ended. They show what lib/duels.lua and lib/duel_fight.lua
-- hold and call those; no rule is decided here. The words are the desktop mod's, which is in the public domain.
local Duels = require("lib.duels")
local hex = require("lib.lobby").hex
local ui = {}
ui.__index = ui

local ROOM, CARD, FIGHT = "duels", "duel", "duel_fight"
-- Drawn when something changed, at most this often; and the room's list looks again this often who can be challenged.
local DRAW_MS, LOOK_MS = 200, 1000
-- How long a card stays that says why there is no duel, and the one with the result; a second press gives up within SURE_MS.
local CLOSED_MS, RESULT_MS, SURE_MS = 8000, 15000, 4000
-- The players' list scrolls by itself from this height on: so a room of sixteen fits the window whole, each with a reason too.
local PLAYERS_HIGH = 270
-- With this few seconds left the time is shown in red.
local HURRY = 5
local BRACKETS = { { id = "0", label = "Off" }, { id = "30", label = "S.Lv 30" }, { id = "50", label = "S.Lv 50" },
  { id = "70", label = "S.Lv 70" }, { id = "100", label = "S.Lv 100" } }
local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local STATS = { "Str", "Def", "Mag", "MDef", "Agi", "Luck", "Eva", "Acc" }
-- Where a record's ply_save has the synced figures: HP and MP now and at most (u32), then the eight stats.
local HP, MP, MOST_HP, MOST_MP, NOW = 0x1C, 0x20, 0x24, 0x28, 0x2F
-- What is left of the time in each phase.
local TIMES = { offered = Duels.CHALLENGE_MS, asked = Duels.CHALLENGE_MS, draft = Duels.PICK_MS, records = Duels.RECORDS_MS,
  preview = Duels.PREVIEW_MS, armed = Duels.COUNTDOWN_MS }

-- host: lib/extras.lua's table (duels, duel_fight, room). side: main.lua's: shown(), is the room's window open?
function ui.new(host, side)
  local bracket = tostring(ffxu.store.duel_bracket or 50)
  return setmetatable({ host = host, room = host.room, flow = host.duels, fight = host.duel_fight, shown = side.shown,
    bracket = Duels.BRACKETS[tonumber(bracket) or -1] and bracket or "50", dirty = true, drawn_ms = -DRAW_MS, look_ms = 0,
    up = {} }, ui)
end

function ui:name(id)
  local member = self.room.members and self.room.members[id]
  if member then self.names = self.names or {} self.names[id] = member.name end
  return self.names and self.names[id] or "The other player"
end
local function color_of(self, id)
  local member = self.room.members and self.room.members[id]
  return member and hex(member.color) or "white"
end

-- ---- what happened -------------------------------------------------------------------------------------------------------

-- Why there is no duel, for a card. how: lib/duels.lua's "closed".
local function why_closed(self, how)
  local them, me = self:name(how.other), how.by == self.room.me
  local reason = how.reason
  if reason == Duels.LEFT and how.by == nil then return "The room is gone, and the duel with it." end
  if reason == Duels.LEFT and me then
    return how.phase == "fighting" and "You left the duel: " .. them .. " wins it." or "You left the room, and the duel with it."
  end
  if how.phase == "loading" then
    return how.by and not me and how.drop ~= Duels.DROP_REFUSED and them .. "'s game could not start the duel."
      or "The duel could not start. Try challenging again from free roam."
  end
  if reason == nil and how.phase == "draft" then return "The draft left a team with nobody." end
  if me then
    if reason == Duels.DECLINED then return "You declined." end
    if reason == Duels.TIMEOUT then
      return how.phase == "offered" and them .. " did not answer." or "You didn't answer in time."
    end
    if reason == Duels.SHARED_SAVE then return "Your party is the host's, and a duel needs your own save." end
    if reason == Duels.BAD_RECORDS then return "The duel was called off: the team records did not arrive." end
    return self.pressed == how.id and (how.phase == "offered" and "You called the duel off." or "You backed out.")
      or how.phase == "armed" and "The duel could not start. Try challenging again from free roam."
      or "The duel was called off: the time ran out."
  end
  if reason == Duels.TIMEOUT then return them .. " did not answer." end
  if reason == Duels.BUSY then return them .. " is busy just now." end
  if reason == Duels.LEFT then return them .. " left." end
  if reason == Duels.UNSUPPORTED then return them .. "'s game does not support this duel." end
  if reason == Duels.WITHDRAWN then return them .. " called the duel off." end
  if reason == Duels.BAD_RECORDS then return "The duel was called off: the team records did not arrive." end
  if reason == Duels.SHARED_SAVE then return them .. " is playing the host's party, and a duel needs their own save." end
  if reason == Duels.UPDATE_NEEDED then return them .. "'s game needs the update to duel." end
  return them .. " declined."
end

-- How a fight ended: the line, and whether our player won (nil: nobody did).
local function outcome(self, duel, how)
  local winner = how.winner
  if how.result == "draw" or not winner then return "Draw", nil end
  local loser = winner == duel.challenger and duel.accepter or duel.challenger
  local won = winner == self.room.me or winner == duel.me
  if how.left and loser ~= duel.me then return self:name(loser) .. " left. You win the duel", true end
  if how.result == "a_forfeits" or how.result == "b_forfeits" then
    return won and self:name(loser) .. " forfeits. You win the duel"
      or "You forfeit. " .. self:name(winner) .. " wins the duel", won
  end
  return won and "You win the duel" or self:name(winner) .. " wins the duel", won
end

-- How the fight of this battle ended for who was out of the duel before the game had said how: our player left, or the link is gone.
-- The game's own word is in the battle then (the deciding blow may have come just before they went). Nil: not known yet, or it was
-- called off.
local function ended(self, b)
  if not b.result or b.result == "called_off" then return nil end
  local duel = b.duel
  local line, won = outcome(self, duel, { winner = b.winner, result = b.result })
  if won == false and self.went and (b.result == "a_forfeits" or b.result == "b_forfeits") then
    line = (self.went == "left" and "You left the duel: " or "The room is gone, and the duel is lost: ") .. self:name(duel.other) .. " wins it"
  end
  return { line = line, won = won, bracket = duel.bracket }
end

-- Something of the duel is another now. "home": the duel is over and all is back, `what` the battle that was.
function ui:changed(event, what)
  self.dirty = true
  if event == "asked" then
    self.closed, self.result = nil, nil
    ffxu.ui.toast(self:name(what.other) .. " challenges you to a duel.")
  elseif event == "offered" then self.closed, self.result, self.notice = nil, nil, nil
  elseif event == "draft" or event == "records" then self.notice = nil
  elseif event == "closed" then
    local b = self.fight.on
    if b and b.duel.id == what.id and what.result and what.result ~= "called_off" then
      local line, won = outcome(self, b.duel, what)
      self.over = { line = line, won = won, bracket = b.duel.bracket }
    else
      -- (nobody's doing: the room is gone, and with it our number there)
      self.went = what.reason == Duels.LEFT and (what.by == nil and "link" or what.by == self.room.me and "left") or nil
      self.closed = { text = why_closed(self, what), ms = ffxu.clock.ms() }
    end
    self.pressed, self.notice, self.sure_ms = nil, nil, nil
  elseif event == "home" then
    self.result, self.over = self.over or ended(self, what), nil
    self.went = nil
    if self.result then
      self.closed, self.result.ms = nil, ffxu.clock.ms()
      ffxu.log("the duel's result: " .. self.result.line)
    end
  end
end

-- ---- buttons -------------------------------------------------------------------------------------------------------------

-- Does it, and says why not when it is refused.
local function press(self, f)
  return function()
    local ok, why = f()
    self.notice = ok == false and tostring(why) or nil
    self.dirty = true
  end
end

local function out(self, label, id)
  return { "button", label, id = "out", role = "danger", on_click = press(self, function()
    self.pressed = id
    return self.flow:decline(id)
  end) }
end

local function line(...) return { "line", align = "right", items = { ... } } end

-- ---- whom to challenge ---------------------------------------------------------------------------------------------------

-- Beside the room's window, for as long as that is open in a room.
function ui:draw_room()
  local flow, room = self.flow, self.room
  local items = {
    { "text", "Party vs party, three against three: a normal battle on the Calm Lands duel ground. Nothing is won or lost, "
      .. "and your save comes back as it was.", role = "note" },
    { "choice", "Fair grounds", id = "bracket", options = BRACKETS, value = self.bracket,
      help = "Each character fights at most at this sphere level, for this duel only.",
      on_change = function(id)
        self.bracket, ffxu.store.duel_bracket = id, tonumber(id)
        self.dirty = true
      end },
    { "text", self.bracket == "0" and "Off: each character fights as built."
      or "Synced to S.Lv " .. self.bracket .. ": saves are never changed.", id = "synced", role = "muted" },
  }
  local players = {}
  for _, id in ipairs(room.order) do
    if id ~= room.me and not room.members[id].spectator then
      local bar = flow:bar(id)
      players[#players + 1] = { "line", items = {
        { "text", room.members[id].name, color = color_of(self, id), bold = true, wrap = false },
        { "button", "Challenge", id = "challenge_" .. id, role = "primary", help = bar,
          disabled = bar ~= nil or flow.duel ~= nil or self.fight.on ~= nil,
          on_click = press(self, function()
            local ok, why = flow:challenge(id, { bracket = tonumber(self.bracket) })
            return ok and true or false, why
          end) },
      } }
      if bar then players[#players + 1] = { "text", bar, role = "muted" } end
    end
  end
  if not players[1] then players[1] = { "text", "Nobody else plays in this room yet.", role = "muted" } end
  items[#items + 1] = { "section", id = "players", max_height = PLAYERS_HIGH, items = players }
  if self.notice and not flow.duel then items[#items + 1] = { "text", self.notice, id = "notice", role = "warn" } end
  items[#items + 1] = { "checkbox", "Accept duel challenges", id = "accepts", value = not flow.duels_off,
    help = "Unchecked: nobody can challenge you. You can still challenge others.",
    on_change = function(on)
      flow.duels_off = not on
      ffxu.store.duels_off = flow.duels_off or nil
      -- the Pose still has the old caps until its keep-alive: say so on the next frame
      if self.host.duels_switched then self.host:duels_switched() end
    end }
  ffxu.ui.window(ROOM, { title = "Duels", anchor = "top_left", x = 476, y = 40, width = 340, max_height = 620,
    show = { "field", "pc_menu" }, draggable = true, collapsible = true, remember = true, items = items })
end

-- ---- the card of a duel on its way ---------------------------------------------------------------------------------------

local function rules(self, duel)
  local whose = duel.mine == "a" and "your items" or self:name(duel.challenger) .. "'s items"
  return (duel.bracket == 0 and "Fair grounds off" or "Synced to S.Lv " .. duel.bracket)
    .. " · Aeons and Switch off · Both teams use " .. whose .. ", and nothing is used up."
end

local function time_row(self, left)
  self.seconds = left
  return { "row", "Time", left and left .. " s" or "-", id = "time", color = left and left <= HURRY and "bad" or "muted" }
end

-- The save's own name of a character (the player may have given another), or the game's when it has letters we cannot read.
local function fighter(record)
  local out = {}
  for i = 1, #record.name do
    local c = record.name:byte(i)
    if c == 0 then break end
    local letter = c >= 0x50 and c <= 0x69 and c - 0x50 + 65 or c >= 0x70 and c <= 0x89 and c - 0x70 + 97
      or c >= 0x30 and c <= 0x39 and c or c == 0x3A and 32
    if not letter then return NAMES[record.chr] end
    out[#out + 1] = string.char(letter)
  end
  return out[1] and table.concat(out) or NAMES[record.chr]
end

local function u32(s, at)
  local a, b, c, d = s:unicode(at + 1, at + 4)
  return a + b * 0x100 + c * 0x10000 + d * 0x1000000
end

-- A team as a table: its fighters side by side, and what they have below them.
local function team_section(title, color, team)
  local columns, rows = { { label = "Stat", width = 44 } }, { { "HP" }, { "MP" } }
  for k, name in ipairs(STATS) do rows[k + 2] = { name } end
  for i, record in ipairs(team.records) do
    local ply = record.ply_save
    columns[i + 1] = { label = fighter(record), align = "right" }
    rows[1][i + 1] = u32(ply, HP) .. "/" .. u32(ply, MOST_HP)
    rows[2][i + 1] = u32(ply, MP) .. "/" .. u32(ply, MOST_MP)
    for k = 1, #STATS do rows[k + 2][i + 1] = tostring(ply:unicode(NOW + k)) end
  end
  return { "section", grow = 1, items = { { "text", title, color = color, bold = true, wrap = false }, { "table", columns, rows } } }
end

local card = {}

function card.offered(self, duel)
  return "Challenge " .. self:name(duel.other) .. " to a duel", {
    { "text", "Waiting for " .. self:name(duel.other) .. "." },
    { "text", rules(self, duel), role = "muted" },
  }, { out(self, "Call off", duel.id) }
end

function card.asked(self, duel)
  local them = self:name(duel.other)
  return "Duel challenge", {
    { "text", them .. " challenges you to a duel.", bold = true, size = 16 },
    { "text", "Party vs party. " .. rules(self, duel), role = "muted" },
  }, {
    { "button", "Accept", id = "accept", role = "primary", disabled = duel.accepted == true,
      on_click = press(self, function() return self.flow:accept(duel.id) end) },
    out(self, "Decline", duel.id),
  }
end

function card.draft(self, duel)
  local draft, a, b = duel.draft, self:name(duel.challenger), self:name(duel.accepter)
  local mine = Duels.ORDER[draft.seq + 1] == duel.mine and duel.phase == "draft"
  local sides = { a = { { "text", a, color = color_of(self, duel.challenger), bold = true, wrap = false } },
    b = { { "text", b, color = color_of(self, duel.accepter), bold = true, wrap = false } } }
  for i, side in ipairs(Duels.ORDER) do
    local picked = draft.log and draft.log[i]
    local text = picked == Duels.PASS and "no one" or picked and NAMES[picked] or i == draft.seq + 1 and "choosing..." or "-"
    local list = sides[side]
    list[#list + 1] = { "row", tostring(i), text, color = i == draft.seq + 1 and "gold" or picked and "text" or "muted" }
  end
  local items = {
    { "columns", items = { { "section", items = sides.a, grow = 1 }, { "section", items = sides.b, grow = 1 } } },
  }
  if draft.done then
    items[#items + 1] = { "text", "Waiting for both teams' records.", role = "muted" }
    return "Draft · done", items, { out(self, "Back out", duel.id) }
  end
  items[#items + 1] = { "text", mine and "Your pick" or self:name(duel.other) .. " is picking", id = "turn",
    color = mine and "gold" or "muted", bold = true, size = 16 }
  local pool, free = self.fight:party().pool, mine and duel.picked ~= draft.seq
  for from = 0, 4, 4 do
    local row = {}
    for chr = from, math.min(from + 3, 6) do
      row[#row + 1] = { "button", NAMES[chr], id = "pick_" .. chr,
        disabled = not free or draft.taken[chr] == true or not pool[chr],
        help = draft.taken[chr] and "Picked already" or not pool[chr] and "Not in your party" or nil,
        on_click = press(self, function() return self.flow:pick(chr) end) }
    end
    if from == 4 then
      row[#row + 1] = { "button", "Pass", id = "pass", disabled = not (free and self.flow:may_pass()),
        help = "Your team fights with one less.", on_click = press(self, function() return self.flow:pick(Duels.PASS) end) }
    end
    items[#items + 1] = { "line", items = row }
  end
  items[#items + 1] = { "text", "A character either side picks is gone for both. "
    .. "When the time is up, your front line is picked for you.", role = "muted" }
  return "Draft · pick " .. draft.seq + 1 .. " of " .. #Duels.ORDER, items, { out(self, "Back out", duel.id) }
end
card.records = card.draft

function card.preview(self, duel)
  local a, b = self:name(duel.challenger), self:name(duel.accepter)
  local them = self:name(duel.other)
  local items = { { "columns", items = {
    team_section("Your team", color_of(self, duel.me), duel.teams[duel.mine]),
    team_section(them .. "'s team", color_of(self, duel.other), duel.teams[duel.theirs]) } } }
  items[#items + 1] = { "text", rules(self, duel), role = "muted" }
  local ready = duel.ready[duel.me] or duel.said_ready
  items[#items + 1] = { "text", duel.phase == "armed" and "Both said yes. The duel is starting..."
    or ready and "Ready. Waiting for " .. them .. "." or duel.ready[duel.other] and them .. " is ready."
    or "The duel starts once you both say yes.", id = "state", color = duel.phase == "armed" and "gold" or nil }
  return (duel.phase == "armed" and "Duel: " or "Before the duel: ") .. a .. " vs " .. b, items, {
    { "button", ready and "Ready" or "Fight", id = "fight", role = "primary", disabled = ready == true or duel.phase == "armed",
      on_click = press(self, function() return self.flow:ready(duel.id) end) },
    out(self, "Back out", duel.id),
  }
end
card.armed = card.preview

local WIDE = { draft = 460, records = 460, preview = 640, armed = 640 }

function ui:draw_card(now)
  local duel = self.flow.duel
  local make = duel and card[duel.phase]
  local title, items, buttons
  if make then
    title, items, buttons = make(self, duel)
    if self.notice then items[#items + 1] = { "text", self.notice, id = "notice", role = "warn" } end
    items[#items + 1] = time_row(self, self:left(now))
    items[#items + 1] = { "line", align = "right", items = buttons }
  elseif self.result then
    local r = self.result
    title, items = "Duel", {
      { "text", r.line, id = "result", bold = true, size = 20, align = "center",
        color = r.won and "good" or r.won == false and "bad" or "text" },
      { "text", (r.bracket == 0 and "" or "Synced to S.Lv " .. r.bracket .. " · ") .. "nothing won, nothing lost",
        role = "muted", align = "center" },
      line({ "button", "Close", id = "close", on_click = function() self.result, self.dirty = nil, true end }),
    }
  else
    title, items = "Duel", {
      { "text", self.closed.text, id = "closed" },
      line({ "button", "Close", id = "close", on_click = function() self.closed, self.dirty = nil, true end }),
    }
  end
  ffxu.ui.window(CARD, { title = title, anchor = "center", x = 0, y = 0, width = duel and WIDE[duel.phase] or 400, max_height = 700,
    show = { "field", "pc_menu" }, layer = "over", draggable = true, items = items })
end

-- The whole seconds left in this phase, or nil.
function ui:left(now)
  local duel = self.flow.duel
  local time = duel and TIMES[duel.phase]
  return time and math.max(0, math.ceil((time - (now - duel.since)) / 1000)) or nil
end

-- ---- while it is fought --------------------------------------------------------------------------------------------------

function ui:draw_fight(now)
  local fight = self.fight
  local b = fight.on
  local duel, wait, up = b.duel, b.wait, fight.overdrives.waiting_for_overdrive
  local text, color = "The battle goes on", "white"
  if b.decided then
    local over = self.over or ended(self, b)
    text, color = over and over.line or "The duel was called off", "gold"
  elseif not b.taken then text = "On the way to the duel ground..."
  elseif not b.loaded then text = "Loading the battle..."
  elseif not b.go then text = "Waiting for " .. b.name .. "..."
  elseif up then text = up.remote and b.name .. " plays an Overdrive" or "Your Overdrive"
  elseif wait then
    text = (wait.mine and "Your turn: " or b.name .. "'s turn: ") .. (NAMES[wait.actor] or "?")
    if wait.mine then color = "gold" end
  end
  self.seconds = fight:seconds()
  local items = { { "text", text, id = "turn", color = color, bold = true, size = 16 }, time_row(self, self.seconds) }
  for _, side in ipairs{ "a", "b" } do
    local id, names = side == "a" and duel.challenger or duel.accepter, {}
    for i, chr in ipairs(duel.draft[side]) do names[i] = NAMES[chr] end
    items[#items + 1] = { "row", id == duel.me and "You" or b.name, table.concat(names, ", "), color = color_of(self, id) }
  end
  items[#items + 1] = { "row", "Games", b.split and "out of step since turn " .. b.split
    or (b.ledger.compared > 0 and "in step, " or "") .. "turn " .. b.turn, id = "step", color = b.split and "bad" or "good" }
  if not b.decided then
    local sure = self.sure_ms and now - self.sure_ms < SURE_MS
    items[#items + 1] = { "button", sure and "Press again to give up" or "Forfeit", id = "forfeit", role = "danger",
      disabled = b.given_up == true, on_click = function()
        if self.sure_ms and ffxu.clock.ms() - self.sure_ms < SURE_MS then
          self.sure_ms = nil
          fight:give_up()
        else self.sure_ms = ffxu.clock.ms() end
        self.dirty = true
      end }
  end
  ffxu.ui.window(FIGHT, { title = "Duel", anchor = "top_left", x = 12, y = 60, width = 280, show = { "battle", "field" },
    avoid_hud = true, draggable = true, collapsible = true, remember = true, items = items })
end

-- ---- a frame -------------------------------------------------------------------------------------------------------------

local function show(self, id, on, draw, now)
  if on then draw(self, now) elseif self.up[id] then ffxu.ui.close(id) end
  self.up[id] = on
end

-- One of the windows a frame, each a piece of work of its own.
local WINDOWS = { ROOM, CARD, FIGHT }
function ui:tick(now)
  local flow = self.flow
  if self.closed and now - self.closed.ms >= CLOSED_MS then self.closed, self.dirty = nil, true end
  if self.result and now - self.result.ms >= RESULT_MS then self.result, self.dirty = nil, true end
  if self.sure_ms and now - self.sure_ms >= SURE_MS then self.sure_ms, self.dirty = nil, true end
  local open = self.shown() and self.room:joined() and not self.room.replaying and flow.deps.duels_supported == true
  if open ~= self.up[ROOM] and (open or self.up[ROOM]) or open and now - self.look_ms >= LOOK_MS then
    self.look_ms, self.dirty = now, true
  end
  if self.dirty and not self.at and now - self.drawn_ms >= DRAW_MS then self.dirty, self.at, self.drawn_ms = false, 1, now end
  if self.at then
    local id = WINDOWS[self.at]
    self.at = self.at < #WINDOWS and self.at + 1 or nil
    if id == ROOM then show(self, id, open, ui.draw_room, now)
    elseif id == CARD then
      local duel = flow.duel
      show(self, id, duel ~= nil and card[duel.phase] ~= nil or self.fight.on == nil and (self.result or self.closed) ~= nil,
        ui.draw_card, now)
    else show(self, id, self.fight.on ~= nil, ui.draw_fight, now) end
    return
  end
  -- (only the seconds are others: that row alone is told)
  local fighting = self.fight.on ~= nil
  local left
  if fighting then left = self.fight:seconds() else left = self:left(now) end
  if left ~= self.seconds and self.up[fighting and FIGHT or CARD] then
    if left == HURRY or not left or not self.seconds then self.dirty = true
    else
      self.seconds = left
      ffxu.ui.set(fighting and FIGHT or CARD, "time", left .. " s")
    end
  end
end

return ui
