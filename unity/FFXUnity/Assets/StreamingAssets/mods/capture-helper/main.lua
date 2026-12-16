-- Capture helper (FFXU's own Lua mod, API 41): in battle, while one of the first three party members has a Capture
-- weapon, registers a compact "C x/10" badge in the shared over-head badge row above each living arena fiend with
-- fewer than 10 captures, and floats CAPTURED 7/10 over a fiend that dies captured: the fiend kind's count after the
-- capture over the arena's maximum (ffxu.float_word: a soft ring closing in, or a net drawing shut, by the setting
-- below). The game counts a capture as the fiend dies, and FFXU reads the arena's counts before the battler list.
-- Measured live (developer save 7, two Piranhas): in the update the count rises, the dying fiend is still listed and
-- not yet dead, but already off the arena's list (no row); some updates later it leaves the list. So a badged fiend
-- that is dead, gone, or listed without its row is dying, and a capture is a dying fiend's while its row's count rose
-- since it was last seen alive and that rise has had no word yet; a dying fiend whose count has not risen yet waits
-- for it until the battle ends, where every tracked fiend still owing a word gets it from the arena's counts as they
-- stand: a capture and the end of its battle can reach the mod in one read (one long frame folds the game's last
-- updates), and FFXU takes a word from battle_end on, playing over the results to the end of its time (lane B478).
-- Two of a kind taken in one hit say 6/10 and then 7/10, in battler order. A fiend the
-- badge saw only once does not count (at a battle's first updates every enemy reads as row 0). Fiends at 10 and
-- enemies the arena doesn't list show nothing. Purely event-driven (battle_start, enemies_changed, captures_changed,
-- battle_end, room_enter): no per-update work.

-- ffxu.float_word takes 1 to 16 characters, and a longer word stops the mod.
local word_max_len = 16

-- The word for a capture: CAPTURED, then the count after it over the arena's maximum (CAPTURED 7/10: the seventh of
-- ten). Without two whole numbers to show, or past what ffxu.float_word takes, the word alone.
local function word_text(count, max)
  if type(count) ~= "number" or type(max) ~= "number" then return "CAPTURED" end
  local text = "CAPTURED " .. math.floor(count) .. "/" .. math.floor(max)
  if #text > word_max_len or not text:match("^CAPTURED %d+/%d+$") then return "CAPTURED" end
  return text
end

-- Each badged fiend, by battler index: the badge's text, its arena row and its count when it was last seen alive, and
-- whether an earlier refresh saw it too.
local shown = {}
-- This battle, by arena row: the count of the last CAPTURED word said (the captures up to it had their word); and the
-- fiends that died before their row's count rose.
local paid, waiting = {}, {}
-- The arena's maximum as last read in a battle: a word said as the battle ends has no battle to read it in.
local arena_max

local function clear_all()
  shown, paid, waiting = {}, {}, {}
  arena_max = nil
  ffxu.badges.clear()
end

local function word_spec()
  return { style = ffxu.settings.effect == "net" and "net" or "ring" }
end

local function by_index(a, b)
  return a.idx < b.idx
end

-- Says what the battle took: each dying fiend (at a battle's end, at_end: every tracked one) and each fiend that
-- died before its row's count rose, while its row's count is above both the fiend's count when it was last seen
-- alive and the last count a word said for the row. The word names the next count. So two of a kind at 5 taken in
-- one hit (5 to 7) say 6/10 and then 7/10; with one slot left the second owes nothing; and a kind captured twice in
-- a battle has its word each time. Answers the fiends that lost their badge.
local function settle(want, listed, caps, max, at_end)
  local dying, lost = {}, {}
  for idx, was in pairs(shown) do
    if not want[idx] then
      lost[#lost + 1] = idx
      local e = listed[idx]
      if was.seen and (at_end or e == nil or e.dead or e.arena_id == nil or e.captures == nil) then
        dying[#dying + 1] = { idx = idx, row = was.row, n = was.n }
      end
    end
  end
  table.sort(dying, by_index)
  table.sort(waiting, by_index)
  for _, w in ipairs(waiting) do dying[#dying + 1] = w end
  waiting = {}
  for _, w in ipairs(dying) do
    local now = w.row ~= nil and caps ~= nil and caps[w.row + 1] or nil
    local from = math.max(w.n, w.row ~= nil and paid[w.row] or 0)
    if now ~= nil and now > from then
      paid[w.row] = from + 1
      ffxu.float_word(w.idx, word_text(from + 1, max), word_spec())
    else
      waiting[#waiting + 1] = w
    end
  end
  return lost
end

local function refresh()
  local s = ffxu.state
  if not s.battle or not s.capture.ready then
    clear_all()
    return
  end
  local max, caps = s.arena.max, s.arena.captures
  arena_max = max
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

  local lost = settle(want, listed, caps, max, false)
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
-- The battle's last updates can come with its end: what was dying or waiting then is worded here, its row's count
-- already risen, before the mod forgets the battle (lane B478).
local function on_battle_end()
  local arena = ffxu.state.arena
  settle({}, {}, arena ~= nil and arena.captures or nil, arena_max, true)
  clear_all()
end

ffxu.on("battle_end", on_battle_end)
ffxu.on("room_enter", refresh)

-- The region window (region.lua): the arena fiends of the region the room lies in; its setting is the row below.
local region = require("region")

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
  {
    key = "window",
    label = "Region window",
    description = "In the field, a small window lists this region's arena fiends with captured/needed counts. Drag it where you like.",
    kind = "bool",
    default = false,
    on_change = function(_, value) region(value) end,
  },
})
