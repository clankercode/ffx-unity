-- Ronso Rage hint (FFXU's own Lua mod, API 19): in battle, while Kimahri has joined the party, registers the small
-- original Ronso icon in the shared over-head badge row above each living enemy whose Lancet command (`ronso_rage`)
-- Kimahri has not learnt yet. Purely event-driven (battle_start, enemies_changed, rage_learnt, battle_end,
-- room_enter): no per-update work and 0 B of GC a frame while icons are shown.

local shown = {}

local function clear_all()
  if next(shown) ~= nil then
    ffxu.badges.clear()
    shown = {}
  end
end

local function refresh()
  local s = ffxu.state
  local k = s.kimahri
  if not s.battle or k == nil or not k.joined then
    clear_all()
    return
  end

  local learnt = {}
  for _, cmd in ipairs(k.rages) do
    learnt[cmd] = true
  end

  local want = {}
  for _, e in ipairs(s.enemies) do
    if not e.dead and e.ronso_rage ~= nil and not learnt[e.ronso_rage] then
      local idx = e.index
      want[idx] = true
      if not shown[idx] then
        shown[idx] = true
        ffxu.badges.set(idx, "ronso", {
          icon = "icon.png",
          height = 24,
          priority = 200,
          bare = true,
          show = "battle",
        })
      end
    end
  end

  for idx in pairs(shown) do
    if not want[idx] then
      ffxu.badges.remove(idx, "ronso")
      shown[idx] = nil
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
ffxu.on("battle_end", clear_all)
ffxu.on("room_enter", refresh)
