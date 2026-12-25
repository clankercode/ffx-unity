-- The little window of a shared battle: whose turn it is and how long they have, who plays whom, whether the games still
-- show the same battle, and the way out. It draws what battle:view() says (lib/battle.lua) and knows no rules.
local hex = require("lib.lobby").hex
local hud = {}
hud.__index = hud

local WINDOW = "battle"
-- Drawn when something changed or a second of the turn's time went by, at most this often; after a busy frame less.
local DRAW_MS, BUSY_DRAW_MS = 200, 1000
-- With this few seconds left the time is shown in red.
local HURRY = 10

function hud.new(battle) return setmetatable({ battle = battle, open = false, dirty = true, drawn_ms = -DRAW_MS }, hud) end

function hud:changed() self.dirty = true end

function hud:close()
  if self.open then ffxu.ui.close(WINDOW) end
  self.open, self.dirty = false, true
end

-- Is it to be drawn, or taken away, now?
function hud:due(now, busy)
  if not self.battle:shows() then return self.open end
  if now - self.drawn_ms < (busy and BUSY_DRAW_MS or DRAW_MS) then return false end
  return self.dirty or not self.open or self.battle:seconds() ~= self.seconds
end

function hud:draw(now)
  local v = self.battle:view()
  self.dirty, self.drawn_ms = false, now
  if not v then return self:close() end
  self.open, self.seconds = true, v.seconds
  local items = { { "text", v.text, id = "turn", color = v.mine and "gold" or "white", bold = true, size = 16 } }
  -- (the line stays when there is no time to show, so that the button under it does not move)
  items[2] = { "row", "Time", v.seconds and v.seconds .. " s" or "-", id = "time",
    color = v.seconds and v.seconds <= HURRY and "bad" or "muted" }
  for _, p in ipairs(v.players) do
    items[#items + 1] = { "row", (p.up and "> " or "") .. p.name, p.plays, color = hex(p.color) }
  end
  items[#items + 1] = { "row", "Games", v.step, id = "step", color = v.split and "bad" or "good" }
  items[#items + 1] = { "button", v.host and "End the shared battle" or "Leave the shared battle",
    on_click = function() self.battle:leave() end }
  ffxu.ui.window(WINDOW, {
    title = v.fiends and "Fiend Master battle" or "Co-op battle",
    anchor = "top_left", x = 12, y = 60, width = 260, show = { "battle", "field" },
    avoid_hud = true, draggable = true, collapsible = true, remember = true, items = items,
  })
end

return hud
