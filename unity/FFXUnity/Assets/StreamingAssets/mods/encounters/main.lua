-- Encounter counter (FFXU's own Lua mod, API 11): battles, wins, escapes and gil since the counter was reset, in a
-- window built from Lua; HP labels over the enemies Sensor or Scan has shown. ffxu.store keeps the totals across a
-- live reload (and across restarts: keep_store in mod.toml).

local store = ffxu.store
store.battles = store.battles or 0
store.won = store.won or 0
store.fled = store.fled or 0
store.lost = store.lost or 0
store.gil = store.gil or 0
if store.shown == nil then store.shown = true end

local TITLE = "Encounters"
local gil_at_start = nil
local pending_gil = false
local gil_ramped_at = nil
local last = store.last or "-"

local function gil_text(n)
  local s = tostring(math.floor(n))
  local out = s:reverse():gsub("(%d%d%d)", "%1,"):reverse()
  return (out:gsub("^,", ""))
end

-- the window is rebuilt only when what it shows changes (not each update: that would spend the frame budget)
local drawn

local function draw()
  local s = ffxu.state
  local key = tostring(store.shown) .. store.battles .. "/" .. store.won .. "/" .. store.fled .. "/" .. store.lost
    .. "/" .. store.gil .. "/" .. last .. "/" .. s.map_name .. "/" .. s.look .. "/" .. TITLE
  if key == drawn then return end
  drawn = key
  if not store.shown then ffxu.ui.close("counter") return end
  ffxu.ui.window("counter", {
    title = TITLE,
    anchor = "top_left", y = 56, width = 230,
    avoid_hud = true,
    show = "field",
    items = {
      {"row", "Battles", tostring(store.battles), id = "battles"},
      {"row", "Won / fled / lost", store.won .. " / " .. store.fled .. " / " .. store.lost, id = "results"},
      {"row", "Gil from battles", gil_text(store.gil), id = "gil", color = "gold"},
      {"row", "Last", last, id = "last"},
      {"bar", store.battles > 0 and store.won / store.battles or 0, label = "Won", id = "rate"},
      {"text", (s.map_name ~= "" and s.map_name or "?") .. "  ·  " .. s.look, size = 12, color = "muted", id = "where"},
      {"button", "Reset", on_click = function()
        store.battles, store.won, store.fled, store.lost, store.gil, store.last = 0, 0, 0, 0, 0, nil
        gil_at_start, pending_gil, gil_ramped_at = nil, false, nil
        last = "-"
        ffxu.log("counter reset")
        draw()
      end},
    },
  })
end

-- HP and Overdrive labels over on-screen enemies (HP when Sensor or Scan has shown it; Overdrive when the game's
-- enemy gauge flag is active: boss and rival aeons). Hidden whenever the enemy is dead, off-screen or hidden by
-- the battle camera (b.x is nil).
local labelled, labelKeys = {}, {}
local function labels()
  if ffxu.settings.labels == false then return end
  local seen = {}
  for _, b in ipairs(ffxu.state.enemies) do
    local show_hp = b.revealed
    local show_od = b.limit_bar == true and (b.limit_max or 0) > 0
    if (show_hp or show_od) and not b.dead and b.x then
      local id = "hp" .. b.index
      seen[id] = true
      labelled[id] = true
      local od_val = show_od and (b.limit or 0) or -1
      local od_max = show_od and (b.limit_max or 0) or -1
      local key = b.name .. ":" .. (show_hp and (b.hp .. "/" .. b.max_hp) or "-") .. ":" .. od_val .. "/" .. od_max
      if labelKeys[id] ~= key then
        labelKeys[id] = key
        local items = {}
        if show_hp then
          items[#items + 1] = {"bar", b.max_hp > 0 and b.hp / b.max_hp or 0, label = b.name, value = b.hp .. " / " .. b.max_hp,
            color = b.hp * 4 < b.max_hp and "low" or "hp", height = 4}
        end
        if show_od then
          local full = od_val >= od_max
          items[#items + 1] = {"bar", od_val / od_max, id = "od", label = show_hp and "Overdrive" or (b.name .. " · Overdrive"),
            value = full and "MAX" or "", color = full and "gold" or "#e0a64a", height = 4}
        end
        ffxu.ui.window(id, { follow = b.index, area = "full", y = -8, show = "battle", items = items })
      end
    end
  end
  for id in pairs(labelled) do
    if not seen[id] then ffxu.ui.close(id) labelled[id] = nil labelKeys[id] = nil end
  end
end

ffxu.on("battle_start", function()
  gil_at_start = ffxu.state.gil
  pending_gil = false
  gil_ramped_at = nil
end)

ffxu.on("battle_end", function(seconds, result)
  store.battles = store.battles + 1
  if result == "won" then store.won = store.won + 1
  elseif result == "fled" then store.fled = store.fled + 1
  else store.lost = store.lost + 1 end
  if result == "won" and gil_at_start then
    pending_gil = true
    gil_ramped_at = nil
  else
    gil_at_start, pending_gil, gil_ramped_at = nil, false, nil
  end
  last = string.format("%s in %.0f s", result, seconds)
  store.last = last
  for id in pairs(labelled) do ffxu.ui.close(id) end
  labelled, labelKeys = {}, {}
end)

-- the battle's gil counts up across several updates on the results screen, after battle_end: accumulate every rise
-- until the ramp settles (1 s of game time without another rise) or the player leaves/opens a menu/picks up gil
ffxu.on("update", function()
  if pending_gil and gil_at_start and not ffxu.state.battle then
    local got = ffxu.state.gil - gil_at_start
    if got > 0 then
      store.gil = store.gil + got
      gil_at_start = ffxu.state.gil
      gil_ramped_at = ffxu.state.game_time
    elseif gil_ramped_at and ffxu.state.game_time - gil_ramped_at > 1.0 then
      gil_at_start, pending_gil, gil_ramped_at = nil, false, nil
    end
  end
  if ffxu.state.battle then labels() else draw() end
end)

ffxu.on("look_changed", draw)
ffxu.on("room_enter", function()
  gil_at_start, pending_gil, gil_ramped_at = nil, false, nil
  draw()
end)
ffxu.on("item_got", function(_, _, kind)
  if kind == "gil" then gil_at_start, pending_gil, gil_ramped_at = nil, false, nil end
end)

ffxu.keys.bind("toggle", "H", "Show or hide the counter")
ffxu.on("key", function(name)
  if name ~= "toggle" then return end
  store.shown = not store.shown
  draw()
end)

draw()
ffxu.log("encounter counter: " .. store.battles .. " battles so far")
