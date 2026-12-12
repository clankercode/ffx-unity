-- Lightning dodges (FFXU's own Lua mod, API 9): in the Thunder Plains' two open plains, a small window under the
-- minimap with the game's own counters (ffxu.state.lightning reads the variables its event scripts count in, the
-- ones the Agency's record message reports).

local PLAINS = { kami00 = true, kami03 = true }   -- the rooms where the bolts fall (ka/kami0000, ka/kami0300)

-- redrawn only when what it shows changes: the `lightning` event fires only when a counter changes and `room_enter`
-- once a room; no handler runs on the updates in between (reading ffxu.state there would cost garbage each update)
local last = { here = false, known = false, strikes = -1, dodged = -1, best = -1, streak = -1 }

local function draw()
  local s = ffxu.state
  local l = s.lightning
  if l == nil then return end
  local here = PLAINS[s.room.key] == true
  if last.here == here and last.known == l.known and last.strikes == l.strikes and last.dodged == l.dodged
      and last.best == l.best and last.streak == l.streak then return end
  last.here, last.known, last.strikes, last.dodged, last.best, last.streak = here, l.known, l.strikes, l.dodged, l.best, l.streak
  if not here or not l.known then ffxu.ui.close("dodges") return end
  ffxu.ui.window("dodges", {
    title = "Lightning dodges",
    anchor = "under_minimap",
    show = "field",
    width = 190,
    items = {
      {"row", "Dodged", tostring(l.dodged), id = "dodged"},
      {"row", "In a row", tostring(l.streak), id = "streak"},
      {"row", "Best run", tostring(l.best), id = "best"},
      {"row", "Bolts so far", tostring(l.strikes), id = "strikes", color = "muted"},
    },
  })
end

-- the first update draws what is there when the mod (re)loads, then the handler goes
local function first()
  draw()
  ffxu.off('update', first)
end

ffxu.on('update', first)
ffxu.on('room_enter', draw)
ffxu.on('lightning', draw)
