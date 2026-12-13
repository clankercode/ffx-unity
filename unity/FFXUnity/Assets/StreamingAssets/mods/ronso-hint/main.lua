-- Ronso Rage hint (FFXU's own Lua mod, API 10): in battle, while Kimahri has joined the party, floats a small
-- original Ronso icon over each living enemy whose Lancet command (`ronso_rage`) Kimahri has not learnt yet.
-- Purely event-driven (battle_start, enemies_changed, rage_learnt, battle_end, room_enter): no per-update work
-- and 0 B of GC a frame while icons are shown.

local shown = {}

local function close_all()
  for id in pairs(shown) do
    ffxu.ui.close(id)
    shown[id] = nil
  end
end

local function refresh()
  local s = ffxu.state
  local k = s.kimahri
  if not s.battle or k == nil or not k.joined then
    close_all()
    return
  end

  local learnt = {}
  for _, cmd in ipairs(k.rages) do
    learnt[cmd] = true
  end

  local want = {}
  for _, e in ipairs(s.enemies) do
    if not e.dead and e.ronso_rage ~= nil and not learnt[e.ronso_rage] then
      local id = "ronso" .. e.index
      want[id] = true
      if not shown[id] then
        shown[id] = true
        ffxu.ui.window(id, {
          follow = e.index,
          area = "full",
          bare = true,
          y = -8,
          show = "battle",
          items = {
            { "image", "icon.png", height = 36 },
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

-- First update syncs what is already running when the mod loads or reloads, then unregisters itself.
local function first()
  refresh()
  ffxu.off("update", first)
end

ffxu.on("update", first)
ffxu.on("battle_start", refresh)
ffxu.on("enemies_changed", refresh)
ffxu.on("rage_learnt", refresh)
ffxu.on("battle_end", close_all)
ffxu.on("room_enter", close_all)
