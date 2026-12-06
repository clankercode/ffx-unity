-- Widgets: every element API 2's windows have, in one window on the left; in battle an HP bar over each party
-- member's head (windows that follow a battler). Clicks and the list's picks go to the log.

local picked = 1
local clicks = 0
local choices = { "Remastered look", "Classic look", "Either" }

local function draw()
  local s = ffxu.state
  local hp, most = 0, 0
  for _, m in ipairs(s.party) do hp, most = hp + m.hp, most + m.max_hp end
  ffxu.ui.window("all", {
    title = ffxu.settings.title or "Widgets",
    anchor = "left", y = 40, width = 250,
    show = { "field", "battle" },
    items = {
      { "image", "icon.png", height = 32 },
      { "text", "Every element of API 2", size = 13, color = "muted" },
      { "row", "Place", s.map_name ~= "" and s.map_name or "?" },
      { "row", "Story", tostring(s.story) },
      { "row", "Gil", tostring(s.gil), color = "gold" },
      { "bar", most > 0 and hp / most or 0, label = "Party HP", value = hp .. " / " .. most },
      { "space", 4 },
      { "list", choices, selected = picked, on_select = function(i)
        picked = i
        ffxu.log("picked " .. choices[i])
      end },
      { "button", "Clicked " .. clicks .. " times", on_click = function()
        clicks = clicks + 1
        ffxu.log("clicked " .. clicks)
        draw()
      end },
    },
  })
end

local open = {}
local function labels()
  local seen = {}
  for _, b in ipairs(ffxu.state.battlers) do
    if not b.enemy and b.x then
      local id = "hp" .. b.index
      seen[id] = true
      open[id] = true
      ffxu.ui.window(id, {
        follow = b.index, area = "full", y = -10, show = "battle", width = 120,
        items = { { "bar", b.max_hp > 0 and b.hp / b.max_hp or 0, label = b.name, value = tostring(b.hp),
          color = b.acting and "gold" or "hp" } },
      })
    end
  end
  for id in pairs(open) do
    if not seen[id] then ffxu.ui.close(id) open[id] = nil end
  end
end

ffxu.on("update", function()
  draw()
  labels()
end)
ffxu.on("turn", function(i, name) ffxu.log("turn: " .. name) end)
ffxu.on("damage", function(i, amount, kind) ffxu.log("damage " .. amount .. " (" .. kind .. ") to " .. i) end)
ffxu.on("battle_end", function(seconds, result) ffxu.log(string.format("battle %s after %.1f s", result, seconds)) end)
draw()
