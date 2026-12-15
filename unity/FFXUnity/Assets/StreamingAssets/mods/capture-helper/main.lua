-- Capture helper (FFXU's own Lua mod, API 19): in battle, while one of the first three party members has a Capture
-- weapon, registers a compact "C x/10" badge in the shared over-head badge row above each living arena fiend with
-- fewer than 10 captures. Fiends at 10 and enemies the arena doesn't list show nothing. Purely event-driven
-- (battle_start, enemies_changed, captures_changed, battle_end, room_enter): no per-update work while shown.

local shown = {}

local function clear_all()
  if next(shown) ~= nil then
    ffxu.badges.clear()
    shown = {}
  end
end

local function refresh()
  local s = ffxu.state
  if not s.battle or not s.capture.ready then
    clear_all()
    return
  end
  local max = s.arena.max
  local want = {}
  for _, e in ipairs(s.enemies) do
    local n = e.captures
    if not e.dead and n ~= nil and n < max then
      local idx = e.index
      local text = "C " .. n .. "/" .. max
      want[idx] = true
      if shown[idx] ~= text then
        shown[idx] = text
        ffxu.badges.set(idx, "capture", {
          text = text,
          priority = 100,
          color = n == 0 and "gold" or "teal",
          show = "battle",
        })
      end
    end
  end
  for idx in pairs(shown) do
    if not want[idx] then
      ffxu.badges.remove(idx, "capture")
      shown[idx] = nil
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
ffxu.on("battle_end", clear_all)
ffxu.on("room_enter", refresh)
