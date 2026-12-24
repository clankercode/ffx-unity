-- The regions of the world for region chat: which one a place of the game is in, its name, and the one we count as in.
-- The numbers are the relay's own (its document, 6.10), the same for every client: 0 is none, 1 to 26 are given out.
local Pose = require("lib.pose")
local regions = {}

-- Written by a script from the relay's chat-vectors.json, never by hand: another table would put us in another region than
-- everybody else. RUNS: a region, and how many places in a row from place 0 on are in it. NAMES: for each region from 1 on
-- where the game's own macro dictionary has its name, a section and a line. No text of the game is in here.
-- (generated)
local RUNS = {
  0, 1, 1, 8, 2, 10, 3, 6, 4, 24, 5, 9, 6, 25, 7, 10, 8, 24, 9, 11, 10, 10, 11, 10, 12, 16, 13, 15, 14, 9, 15, 26,
  16, 4, 17, 9, 18, 17, 19, 21, 20, 11, 21, 2, 22, 9, 23, 4, 24, 11, 18, 4, 25, 11, 26, 2, 10, 1, 20, 1, 2, 1, 3, 1,
  24, 1, 19, 1, 22, 1, 23, 1, 0, 1, 8, 3, 15, 1, 1, 2, 8, 1, 19, 1, 15, 1, 1, 4, 21, 1, 18, 2, 1, 1, 13, 1, 8, 1, 1, 1,
  10, 1,
}
local NAMES = {
  13, 1, 13, 4, 11, 19, 13, 8, 13, 14, 13, 15, 13, 21, 13, 24, 13, 28, 13, 33, 13, 22, 13, 36, 13, 37, 13, 40, 13, 41,
  13, 46, 13, 49, 11, 227, 13, 51, 13, 57, 11, 276, 13, 59, 13, 2, 13, 60, 11, 306, 11, 317,
}
-- (end)

-- One character a place, whose number is the region. (A table filled place by place took a third of what loading the mod may.)
local by_place, first_place, count = {}, {}, 0
for i = 1, #RUNS, 2 do
  local region, places = RUNS[i], RUNS[i + 1]
  first_place[region] = first_place[region] or count
  by_place[#by_place + 1] = string.char(region):rep(places)
  count = count + places
end
by_place = table.concat(by_place)

-- The region of a place (the game's place index), 0 for none.
function regions.of(place) return place and place >= 0 and by_place:unicode(place + 1) or 0 end

-- A name is read once in each language. No call says which language the player has, but the name of the region's first
-- place comes in it (and FFXU keeps that one itself), so it stands for the language here.
local known = {}

-- The region's name in the player's language, or nil and why. A name's first reading takes 2048 steps.
function regions.name(region)
  local section, line = NAMES[2 * region - 1], NAMES[2 * region]
  if not section then return nil, "no region " .. region end
  local language = ffxu.places.name(first_place[region]) or ""
  local names = known[region]
  if names and names[language] then return names[language] end
  local text, why = ffxu.data.message("macro:macrodic", section .. "." .. line)
  if not text then return nil, why end
  -- {03} is a new line; the other control codes draw nothing that a name needs
  text = text:gsub("{0?3}", " "):gsub("{[^}]*}", ""):gsub("%s+", " "):gsub("^ ", ""):gsub(" $", "")
  if text == "" then return nil, "the region has no name here" end
  if not names then names = {} known[region] = names end
  names[language] = text
  return text
end

-- ---- where we are -----------------------------------------------------------------------------------------------------

-- Another region, or none, counts once we have stood in it for this long (the relay's document, 6.10) outside battles and
-- loads: the game may set the place before the room loads, passes through others while it does (26, 25, 26 was seen), and
-- who runs in and out over a border is not sent at each step.
regions.HOLD_MS = 3000
local AWAY = Pose.BATTLE + Pose.LOADING

local tracker = {}
tracker.__index = tracker

function regions.tracker() return setmetatable({ region = 0 }, tracker) end

-- Once a frame; answers true when `region` is another one now, 0 for a place of no region or no place at all. s: ffxu.state.
-- `next` is the one that may count soon, held for `held` ms up to the frame at `at`. A battle or a load stops that clock and
-- no more: begun again each time, a region with a door or a fight every few seconds would never count.
function tracker:tick(now, s)
  if bit32.band(s.scene.bits, AWAY) ~= 0 then
    self.at = nil
    return false
  end
  local region = regions.of(s.place)
  if region == self.region then
    self.next = nil
    return false
  end
  if region ~= self.next then self.next, self.held, self.at = region, 0, nil end
  self.held, self.at = self.held + now - (self.at or now), now
  if self.held < regions.HOLD_MS then return false end
  self.region, self.next = region, nil
  return true
end

return regions
