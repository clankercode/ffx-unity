-- Primer Helper's guide (lane B399): where each of the 26 Al Bhed primers is picked up, grouped by region.
--
-- The places are the game's own place indices (the numbers its save screens and map name rooms by); their names are
-- read from the game at run time in the player's language (ffxu.places.name, mod API 27), so this file carries no
-- game text. Which room sets which primer was read from the game's event scripts (the pickup that learns primer n
-- is the one that calls the "important item" setter for that primer); the notes are FFXU's own words.
--
-- `also`: a second pickup the game places while the primer is still missing (the ship rooms cannot be revisited, so
-- the game puts the primer in the Bikanel desert too). `missable`: the spot can't be reached again once the story
-- leaves its region.

local guide = {}

-- regions in the order the story reaches them; `place` names the region (the part of its name before " - ")
guide.regions = {
  { key = "salvage", place = 19 },
  { key = "besaid", place = 37 },
  { key = "liki", place = 55 },
  { key = "kilika", place = 63 },
  { key = "winno", place = 86 },
  { key = "luca", place = 112 },
  { key = "highroad", place = 120 },
  { key = "mushroom", place = 133 },
  { key = "djose", place = 132 },
  { key = "moonflow", place = 159 },
  { key = "guado", place = 168 },
  { key = "thunder", place = 180 },
  { key = "macalania", place = 208 },
  { key = "sanubia", place = 216 },
  { key = "home", place = 218 },
  { key = "bevelle", place = 252 },
  { key = "calm", place = 265 },
  { key = "fayth", place = 274 },
  { key = "remiem", place = 276 },
  { key = "omega", place = 317 },
}

-- n, numeral, region, place (where it lies), also (second pickup while missing), missable (true: the spot is lost once
-- the story leaves its region; the window names the region with the game's own place name)
guide.entries = {
  { n = 1, numeral = "I", region = "salvage", place = 19, also = 214 },
  { n = 2, numeral = "II", region = "besaid", place = 37 },
  { n = 3, numeral = "III", region = "liki", place = 55, also = 214 },
  { n = 4, numeral = "IV", region = "kilika", place = 63 },
  { n = 5, numeral = "V", region = "winno", place = 86, also = 215 },
  { n = 6, numeral = "VI", region = "luca", place = 108 },
  { n = 7, numeral = "VII", region = "luca", place = 104 },
  { n = 8, numeral = "VIII", region = "highroad", place = 120 },
  { n = 9, numeral = "IX", region = "highroad", place = 123 },
  { n = 10, numeral = "X", region = "mushroom", place = 133 },
  { n = 11, numeral = "XI", region = "djose", place = 132 },
  { n = 12, numeral = "XII", region = "moonflow", place = 159 },
  { n = 13, numeral = "XIII", region = "guado", place = 168 },
  { n = 14, numeral = "XIV", region = "thunder", place = 180, also = 215 },
  { n = 15, numeral = "XV", region = "macalania", place = 192 },
  { n = 16, numeral = "XVI", region = "macalania", place = 202 },
  { n = 17, numeral = "XVII", region = "sanubia", place = 216 },
  { n = 18, numeral = "XVIII", region = "sanubia", place = 216 },
  { n = 19, numeral = "XIX", region = "home", place = 218, missable = true },
  { n = 20, numeral = "XX", region = "home", place = 225, missable = true },
  { n = 21, numeral = "XXI", region = "home", place = 222, missable = true },
  { n = 22, numeral = "XXII", region = "bevelle", place = 252, missable = true },
  { n = 23, numeral = "XXIII", region = "calm", place = 265 },
  { n = 24, numeral = "XXIV", region = "remiem", place = 276 },
  { n = 25, numeral = "XXV", region = "fayth", place = 274 },
  { n = 26, numeral = "XXVI", region = "omega", place = 317 },
}

local SEPARATORS = { " - ", " – ", "・", ": ", "：" }

--- The region part of a place name ("Area - Room" -> "Area"): the text before its first separator.
function guide.area(name)
  if type(name) ~= "string" or name == "" then return name end
  local cut = nil
  for _, sep in ipairs(SEPARATORS) do
    local at = string.find(name, sep, 1, true)
    if at and at > 1 and (not cut or at < cut) then cut = at end
  end
  return cut and string.sub(name, 1, cut - 1) or name
end

--- `known` is the primers mask (bit n-1 set: primer n known). True when primer n is known.
function guide.is_known(known, n)
  return math.floor(known / 2 ^ (n - 1)) % 2 == 1
end

--- How many of the 26 are known in `known` (the last answer is kept: a redraw asks for the same letters again).
local counted_for, counted = nil, 0
function guide.count(known)
  if known == counted_for then return counted end
  local c = 0
  for n = 1, 26 do
    if guide.is_known(known, n) then c = c + 1 end
  end
  counted_for, counted = known, c
  return c
end

--- The regions holding missing primers, in story order: { { key, place, missing = { entry, ... } }, ... }.
function guide.missing_by_region(known)
  local by = {}
  for _, e in ipairs(guide.entries) do
    if not guide.is_known(known, e.n) then
      by[e.region] = by[e.region] or {}
      local list = by[e.region]
      list[#list + 1] = e
    end
  end
  local out = {}
  for _, r in ipairs(guide.regions) do
    if by[r.key] then out[#out + 1] = { key = r.key, place = r.place, missing = by[r.key] } end
  end
  return out
end

return guide
