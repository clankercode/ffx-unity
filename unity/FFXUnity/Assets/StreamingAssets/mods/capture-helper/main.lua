-- Capture helper (FFXU's own Lua mod, API 13): in battle, while one of the first three party members has a Capture
-- weapon, shows a compact left-side panel listing each living arena fiend species in the fight with fewer than 10
-- captures ("<Name>  x/10"), kept clear of fiend bars, command menu, and minimap at 16:9 and 21:9. Fiends at 10
-- and enemies the arena doesn't list show nothing. Purely event-driven (battle_start, enemies_changed,
-- captures_changed, battle_end, room_enter): no per-update work while shown.

local last_key = nil

local function close_panel()
  if last_key ~= nil then
    ffxu.ui.close("capture")
    last_key = nil
  end
end

local function base_name(e)
  local name = e.name
  if not name or name == "" then return "?" end
  local letter = e.letter
  if letter and letter ~= "" then
    local suffix = " " .. letter
    if name:sub(-#suffix) == suffix then
      return name:sub(1, #name - #suffix)
    end
  end
  return name
end

local function refresh()
  local s = ffxu.state
  if not s.battle or not s.capture.ready then
    close_panel()
    return
  end
  local max = s.arena.max
  local seen = {}
  local items = {}
  local parts = {}
  for _, e in ipairs(s.enemies) do
    local n = e.captures
    if not e.dead and n ~= nil and n < max then
      local key = e.arena_id ~= nil and ("a" .. e.arena_id) or ("i" .. e.index)
      if not seen[key] then
        seen[key] = true
        local name = base_name(e)
        local val = n .. "/" .. max
        items[#items + 1] = {
          "row", name, val,
          id = key,
          color = n == 0 and "gold" or "text",
        }
        parts[#parts + 1] = key .. "=" .. name .. ":" .. val
      end
    end
  end
  if #items == 0 then
    close_panel()
    return
  end
  local key = table.concat(parts, "|")
  if key == last_key then return end
  last_key = key
  ffxu.ui.window("capture", {
    title = "Capture",
    anchor = "top_left",
    y = 56,
    width = 230,
    avoid_hud = true,
    show = "battle",
    items = items,
  })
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
ffxu.on("battle_end", close_panel)
ffxu.on("room_enter", refresh)
