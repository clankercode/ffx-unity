-- Capture helper (FFXU's own Lua mod, API 32): in battle, while one of the first three party members has a Capture
-- weapon, registers a compact "C x/10" badge in the shared over-head badge row above each living arena fiend with
-- fewer than 10 captures, and floats CAPTURED over a fiend that dies captured (ffxu.float_word: a soft ring closing
-- in, or a net drawing shut, by the setting below). The game counts a capture as the fiend dies, and FFXU reads the
-- arena's counts before the battler list. Measured live (developer save 7, two Piranhas): in the update the count
-- rises, the dying fiend is still listed and not yet dead, but already off the arena's list (no row); some updates
-- later it leaves the list. So a badged fiend that is dead, gone, or listed without its row is dying, and a capture
-- is a dying fiend's while its row's count rose since it was last seen alive and no word was said for that rise; a
-- dying fiend whose count has not risen yet waits for it until the battle ends. A fiend the badge saw only once does
-- not count (at a battle's first updates every enemy reads as row 0). Fiends at 10 and enemies the arena doesn't list
-- show nothing. Purely event-driven (battle_start, enemies_changed, captures_changed, battle_end, room_enter): no
-- per-update work.

-- Each badged fiend, by battler index: the badge's text, its arena row and its count when it was last seen alive, and
-- whether an earlier refresh saw it too.
local shown = {}
-- This battle, by arena row: the CAPTURED words said; and the fiends that died before their row's count rose.
local said, waiting = {}, {}

local function clear_all()
  shown, said, waiting = {}, {}, {}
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
      local was = shown[idx]
      tracked[idx] = { text = text, row = e.arena_id, n = n, seen = was ~= nil }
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

  -- The fiends seen before that are no longer badged are dying: dead, gone from the list, or still listed as alive
  -- but off the arena's list. (One still listed and alive with its row only lost its badge because its row filled:
  -- not dying. The fresh deaths come first: a capture that shows with a death is theirs, not an older death's.)
  local dying, lost = {}, {}
  for idx, was in pairs(shown) do
    if not want[idx] then
      lost[#lost + 1] = idx
      local e = listed[idx]
      if was.seen and (e == nil or e.dead or e.arena_id == nil or e.captures == nil) then
        dying[#dying + 1] = { idx = idx, row = was.row, n = was.n }
      end
    end
  end
  for _, w in ipairs(waiting) do dying[#dying + 1] = w end
  waiting = {}
  -- A row owes a word for each capture not yet said: fewer words were said than its count rose since the fiend was
  -- last seen alive. Two of a kind with one slot left are one capture, one word.
  for _, w in ipairs(dying) do
    local now = caps ~= nil and w.row ~= nil and caps[w.row + 1] or nil
    if now ~= nil and (said[w.row] or 0) < now - w.n then
      said[w.row] = (said[w.row] or 0) + 1
      ffxu.float_word(w.idx, "CAPTURED", word_spec())
    else
      waiting[#waiting + 1] = w
    end
  end
  for _, idx in ipairs(lost) do ffxu.badges.remove(idx, "capture") end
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
