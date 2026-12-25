-- The window in which a player chooses what their fiend does, since the game has no menu for a monster: whose turn it is and
-- how long it lasts, the fiend's moves, and the targets of the one that is picked. What can be chosen is what
-- ffxu.battle_sync said when the turn came; the choice goes to lib/battle.lua, which knows the turn's rules.
local Proto = require("lib.battle_proto")
local picker = {}
picker.__index = picker

local WINDOW = "fiend"
-- With this few seconds left the time is shown in red.
local HURRY = 10
local SCOPES = { one = "one target", group = "a group", side = "a whole side", self = "itself", none = "no target" }
-- What a frame takes at most to open it (sixteen moves), to draw it again (with 26 targets), to count a second and to take it
-- away, as measured: main.lua sets that aside.
picker.COSTS = { open = 3450, draw = 4500, tick = 450, close = 450 }

function picker.new(battle) return setmetatable({ battle = battle }, picker) end

-- Can it be picked: is it usable, and is there somebody for it?
local function ready(move) return move.usable and move.targets[1] ~= nil end
picker.ready = ready

local function card(i, move)
  local usable, chips = ready(move), {}
  if move.mp > 0 then chips[1] = move.mp .. " MP" end
  chips[#chips + 1] = SCOPES[move.scope] or move.scope
  return {
    badge = tostring(i), title = move.name ~= "" and move.name or "Move " .. i, chips = chips, muted = not usable,
    -- a muted card is drawn faint: light on dark stays readable there
    badge_color = not usable and "#1c2a30" or nil, badge_text_color = not usable and "white" or nil,
  }
end

-- What a choice is called: `slots` are those it would hit.
local function target(move, slots, names)
  if move.scope == "self" then return "Itself" end
  if move.scope == "none" or not slots[1] then return "Use it" end
  if move.scope == "side" then return slots[1] <= Proto.PARTY_LAST and "The whole party" or "All the fiends" end
  local out = {}
  for i, slot in ipairs(slots) do out[i] = names[slot] or "Fiend " .. slot - Proto.MONSTER_FIRST + 1 end
  return table.concat(out, ", ")
end

function picker:close()
  if self.wait then ffxu.ui.close(WINDOW) end
  self.wait, self.cards, self.names, self.move, self.seconds, self.hurry = nil, nil, nil, nil, nil, nil
end

-- The moves of the turn the window is for; none once that turn is over, while the window waits for a frame to take it away.
local function moves_of(self)
  local wait = self.wait
  return wait and wait == self.battle:picks() and wait.fiend.moves or {}
end

-- The player picks a move: its targets are shown at once. One that cannot be used says so.
function picker:pick(i)
  local move = moves_of(self)[i]
  if not move then return end
  self.move = i
  self:draw()
  -- (API 66: a click picks a card unless the mod says otherwise)
  if not ready(move) then ffxu.ui.set(WINDOW, "moves", 0) end
end

-- The player picks one of its targets, and that is the fiend's turn.
function picker:aim(i)
  local wait, move = self.wait, moves_of(self)[self.move or 0]
  if not move or not ready(move) or not move.targets[i] then return end
  self:close()
  self.battle:choose(wait, move.id, move.targets[i])
end

function picker:instinct()
  local wait = self.wait
  self:close()
  if wait then self.battle:choose(wait) end
end

-- Keys that go down while the pointer is over the window: a number picks a move and then its target, Backspace goes back.
function picker:key(name)
  local n = tonumber(name:match("^Digit(%d)$") or name:match("^Numpad(%d)$"))
  local move = moves_of(self)[self.move or 0]
  if name == "Backspace" and move then
    self.move = nil
    self:draw()
  elseif n and move and ready(move) then self:aim(n)
  elseif n then self:pick(n) end
end

function picker:draw()
  local wait = self.battle:picks()
  if wait ~= self.wait then self:close() end
  if not wait then return end
  local moves, seconds = wait.fiend.moves, self.battle:seconds()
  if not self.wait then
    self.wait, self.cards, self.names = wait, {}, self.battle:names_here()
    for i, move in ipairs(moves) do self.cards[i] = card(i, move) end
  end
  self.seconds, self.hurry = seconds, seconds ~= nil and seconds <= HURRY
  local move = self.move and moves[self.move]
  local usable = move and ready(move)
  local items = {
    { "text", self.names[wait.actor] or "Your fiend", id = "fiend", color = "gold", bold = true, size = 16 },
    { "row", "Time", seconds and seconds .. " s" or "-", id = "time", color = self.hurry and "bad" or "muted" },
    { "cards", self.cards, id = "moves", max_height = 300, selected = usable and self.move or 0,
      on_select = function(i) self:pick(i) end },
    { "button", "Act on instinct", id = "instinct", on_click = function() self:instinct() end },
    { "text", not move and "Pick a move." or not usable and move.name .. " cannot be used now."
      or move.name .. (move.targets[2] and ": on whom?" or ":"), id = "prompt", color = move and not usable and "low" or "muted" },
  }
  for i, slots in ipairs(usable and move.targets or {}) do
    items[#items + 1] = { "button", i .. ". " .. target(move, slots, self.names), on_click = function() self:aim(i) end }
  end
  ffxu.ui.window(WINDOW, {
    -- beside the battle's own window
    title = "Your fiend's turn", anchor = "top_left", x = 284, y = 60, width = 340, max_height = 620,
    show = { "battle", "field" },
    avoid_hud = true, draggable = true, remember = true, on_key = function(name) self:key(name) end, items = items,
  })
end

-- What there is to do now, by its name in COSTS; nil for nothing.
local function task(self)
  local wait = self.battle:picks()
  if wait ~= self.wait then return wait and "open" or "close" end
  if not wait then return nil end
  local seconds = self.battle:seconds()
  if seconds == self.seconds then return nil end
  return (seconds ~= nil and seconds <= HURRY) ~= self.hurry and "draw" or "tick"
end

-- What it takes; 0 for nothing to do.
function picker:due() return picker.COSTS[task(self) or ""] or 0 end

-- Does it, if it takes no more than `most`; answers what it took.
function picker:update(most)
  local what = task(self)
  local cost = picker.COSTS[what or ""] or 0
  if cost == 0 or cost > most then return 0 end
  if what == "tick" then
    self.seconds = self.battle:seconds()
    ffxu.ui.set(WINDOW, "time", self.seconds and self.seconds .. " s" or "-")
  else self:draw() end
  return cost
end

return picker
