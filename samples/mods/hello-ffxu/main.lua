-- Hello FFXU: a small panel showing where the party is, how it's doing and how fast the game runs.
-- Redrawn on each game update, but only when something it shows has changed.

local title = ffxu.settings.title or "Hello FFXU"
local show_mp = ffxu.settings.show_mp == true
local shown = nil

local function lines()
  local s = ffxu.state
  local out = {}
  local where = s.map_name ~= "" and s.map_name or "(no map)"
  out[#out + 1] = string.format("%s  (map %d)", where, s.map)
  for _, m in ipairs(s.party) do
    local line = string.format("%-8s HP %d/%d", m.name, m.hp, m.max_hp)
    if show_mp then line = line .. string.format("  MP %d/%d", m.mp, m.max_mp) end
    out[#out + 1] = line
  end
  local speed = string.format("Speed x%g", s.speed)
  if s.paused then speed = speed .. "  (paused)" end
  if s.battle then speed = speed .. "  - in battle" end
  out[#out + 1] = speed
  out[#out + 1] = "update " .. s.update
  return out
end

local function draw()
  local now = lines()
  local key = table.concat(now, "\n")
  if key == shown then return end
  shown = key
  ffxu.ui.panel(title, now)
end

ffxu.on("update", draw)
ffxu.on("map_loaded", function(map, name) ffxu.log("map " .. map .. ": " .. name) end)
draw()
