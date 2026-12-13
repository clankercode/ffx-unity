-- Capture helper (FFXU's own Lua mod, API 13): in battle, while one of the first three party members has a Capture
-- weapon, floats "Captured x/10" over each living enemy that is a monster arena fiend with fewer than 10 captures.
-- Fiends at 10 and enemies the arena doesn't list show nothing. Purely event-driven (battle_start, enemies_changed,
-- captures_changed, battle_end, room_enter): no per-update work while labels are shown.

local shown = {} -- window id -> the text it shows

local function close_all()
  for id in pairs(shown) do
    ffxu.ui.close(id)
    shown[id] = nil
  end
end

local function refresh()
  local s = ffxu.state
  if not s.battle or not s.capture.ready then
    close_all()
    return
  end
  local max = s.arena.max
  local want = {}
  for _, e in ipairs(s.enemies) do
    local n = e.captures
    if not e.dead and n ~= nil and n < max then
      local id = "cap" .. e.index
      local text = "Captured " .. n .. "/" .. max
      want[id] = true
      if shown[id] ~= text then
        shown[id] = text
        ffxu.ui.window(id, {
          follow = e.index,
          area = "full",
          y = -8,
          show = "battle",
          items = {
            { "text", text, size = 14, color = n == 0 and "gold" or "text", align = "center" },
          },
        })
      end
    end
  end
  for id in pairs(shown) do
    if not want[id] then
      ffxu.ui.close(id)
      shown[id] = nil
    end
  end
end

-- The first update syncs what is already running when the mod loads or reloads, then unregisters itself.
local function first()
  refresh()
  ffxu.off("update", first)
end

ffxu.on("update", first)
ffxu.on("battle_start", refresh)
ffxu.on("enemies_changed", refresh)
ffxu.on("captures_changed", refresh)
ffxu.on("battle_end", close_all)
ffxu.on("room_enter", refresh)
