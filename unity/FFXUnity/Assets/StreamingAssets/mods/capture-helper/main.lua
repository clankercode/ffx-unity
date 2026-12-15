-- Capture helper (FFXU's own Lua mod, API 32): in battle, while one of the first three party members has a Capture
-- weapon, registers a compact "C x/10" badge in the shared over-head badge row above each living arena fiend with
-- fewer than 10 captures, and floats CAPTURED over a fiend that dies captured (ffxu.float_word: a soft ring closing
-- in, or a net drawing shut, by the setting below). The game counts a capture as the fiend dies, and FFXU reads the
-- arena's counts before the battler list: a fiend the badge tracked that is now dead, or gone from the list, while its
-- arena row's count rose, died captured. Fiends at 10 and enemies the arena doesn't list show nothing. Purely
-- event-driven (battle_start, enemies_changed, captures_changed, battle_end, room_enter): no per-update work.

-- Each badged fiend, by battler index: the badge's text, its arena row and its count when it was last seen alive.
local shown = {}

local function clear_all()
  shown = {}
  ffxu.badges.clear()
end

local function word_spec()
  return { style = ffxu.settings.effect == "net" and "net" or "ring" }
end

local function refresh()
  local s = ffxu.state
  if not s.battle or not s.capture.ready then
    clear_all()
    return
  end
  local max, caps = s.arena.max, s.arena.captures
  local tracked, listed, want = {}, {}, {}
  for _, e in ipairs(s.enemies) do
    local idx = e.index
    listed[idx] = e
    local n = e.captures
    if not e.dead and n ~= nil and n < max then
      want[idx] = true
      local text = "C " .. n .. "/" .. max
      tracked[idx] = { text = text, row = e.arena_id, n = n }
      local was = shown[idx]
      if was == nil or was.text ~= text then
        ffxu.badges.set(idx, "capture", {
          text = text,
          priority = 100,
          color = n == 0 and "gold" or "teal",
          show = "battle",
        })
      end
    end
  end

  -- Fiends the badge tracked that are no longer badged. The dead and the gone died: a capture is theirs when their
  -- row's count rose. (One still listed and alive only lost its badge because its row filled: not its capture.)
  local dead, gone, rest = {}, {}, {}
  for idx in pairs(shown) do
    if not want[idx] then
      local e = listed[idx]
      if e ~= nil and e.dead then dead[#dead + 1] = idx
      elseif e == nil then gone[#gone + 1] = idx
      else rest[#rest + 1] = idx end
    end
  end
  -- How many words each row still owes: two of a kind with one slot left are one capture, one word.
  local owed = {}
  local function say(order)
    for _, idx in ipairs(order) do
      local was = shown[idx]
      local now = caps ~= nil and was.row ~= nil and caps[was.row + 1] or 0
      owed[was.row] = owed[was.row] or (now - was.n)
      if owed[was.row] > 0 then
        owed[was.row] = owed[was.row] - 1
        ffxu.float_word(idx, "CAPTURED", word_spec())
      end
    end
  end
  say(dead)
  say(gone)
  for _, order in ipairs({ dead, gone, rest }) do
    for _, idx in ipairs(order) do ffxu.badges.remove(idx, "capture") end
  end
  shown = tracked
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

ffxu.ui.settings({
  {
    key = "effect",
    label = "Captured effect",
    description = "What plays over a fiend that dies captured: a soft ring closing in, or a net drawing shut.",
    kind = "choice",
    choices = { "ring", "net" },
    labels = { "Soft ring", "Net" },
    default = "ring",
  },
})
