-- Completionist (FFXU's own Lua mod, API 52: 49 the checklist, 50 the arena's area names, 52 its area counts):
-- the save's completion checklist. Eleven groups from
-- ffxu.progress.read() — Al Bhed Primers, Celestial Weapons, Jecht Spheres, Aeons, Dark Aeons, Cloister Treasures,
-- Lightning Dodger, Chocobo Courses, Cactuar Village, Monster Arena, Airship Destinations — as a collapsible list
-- over the Esc menu ("Title (done/total)", one row a group, its members under it when opened: done ✓, to-do ·,
-- missable in gold). On the airship's destination screen (the NavMap) a small "Left in <region>" window lists the
-- undone members of the destination the cursor sits on, and follows it as the cursor moves.
-- Event-driven: the checklist is asked for again only when the host hands out a new record (the save changed:
-- counts, note rows and best times alike) or a group is folded; the NavMap window follows the cursor. The polls
-- are host work and allocate nothing while nothing changes (API 49's cache), and none is made while no window is
-- on screen: the checklist is a window over the Esc menu, so it is polled only while the menu is up.
-- Names are the game's own where FFXU can read them: the primers' key-item names (ffxu.data.key_item_name), the
-- party's and the aeons' names (ffxu.save.party), the nine discoverable airship destinations (API 17's
-- ffxu.airship.destinations), region labels in the NavMap list's own words (DEST_NAME). A member sits under its own
-- row and under every other row its pieces lie in (the API's member.also). FFXU's own words: the group titles,
-- the dark aeons' "Dark ..." titles, the chocobo courses, and the NavMap list's row names (that list is drawn art,
-- so the card keeps a table of them, keyed by the API's destination id).
-- Penance is not counted anywhere: the save holds its unlock (the group's `penance_unlocked`), never a win.

local WINDOW = "completionist" -- the checklist over the Esc menu
local NAV = "completionist-nav" -- the "Left in <region>" window on the NavMap
local NAVMAP_ID = 382 -- the airship's destination screen (hiku21)
local AIRSHIP_WIDTH = 368 -- Airship Helper's window on the NavMap (top right, y 76)
local PRIMER_TOP = 120 -- Primer Helper's window on the NavMap (top right, under its HELP bar)
local NAV_WIDTH = 280
-- Lane B572: the card sits bottom right ABOVE FFXU's airship screen's Destination panel (Glass: its top edge 137
-- mod units up at 16:9, 183 at 4:3; Minimal: 124 / 165) and stops short of the look chip at the top right (its bottom
-- edge 60 units down). y = -200 clears the panel at every aspect; 440 tall keeps the card's top under the chip
-- (720 - 200 - 440 = 80 > 60). A region with more to-dos scrolls the card's body. The game's own list ("The game's")
-- gets the same place: clear of its footer hints too.
local NAV_Y = -200
local NAV_MAX_HEIGHT = 440

-- The groups in the API's order, with FFXU's own titles (docs/modding.md, API 49).
local GROUPS = {
  { id = "primers", title = "Al Bhed Primers" },
  { id = "celestials", title = "Celestial Weapons" },
  { id = "jecht", title = "Jecht Spheres" },
  { id = "aeons", title = "Aeons" },
  { id = "dark_aeons", title = "Dark Aeons" },
  { id = "cloister", title = "Cloister Treasures" },
  { id = "lightning", title = "Lightning Dodger" },
  { id = "chocobo", title = "Chocobo Courses" },
  { id = "cactuar", title = "Cactuar Village" },
  { id = "arena", title = "Monster Arena" },
  { id = "airship", title = "Airship Destinations" },
}

-- Fallback labels when a name read is not available this game (numerals, and the first letters upper-cased).
local ROMAN = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV",
  "XVI", "XVII", "XVIII", "XIX", "XX", "XXI", "XXII", "XXIII", "XXIV", "XXV", "XXVI" }
local CHOCOBO = { "Wobbly", "Dodger", "Hyper Dodger", "Catcher" }
local ARENA = { "First capture", "Every fiend at ten", "Every Arena Creation beaten" }

-- Lane B572: the arena's captures by region. Each Area Conquest area (2..14, the arena list's own grouping) belongs
-- to one region key of the API's (the NavMap row its fiends are caught from). The ids are the keeper grid's own, as
-- the game names them (devsave 108's live census, `arena areas: ...`): 2 Besaid, 3 Mi'ihen Highroad, 4 Djose Road
-- (caught on the Djose Highroad row), 5 Macalania, 6 Calm Lands, 7 Mushroom Rock Road, 8 Thunder Plains, 9 the
-- Cavern of the Stolen Fayth (reached from the Calm Lands row, as the API's own Cavern members are), 10 Bikanel,
-- 11 Mt. Gagazet, 12 Kilika (docs: `area_names[12]` is "Kilika"), 13 Inside Sin, 14 Omega. The mod logs the game's
-- own name of each area once (`arena areas: ...`) so every run checks the table against the game.
-- A card lists an area while some fiend of it is not at ten, by the same rule as Arena Helper's region counts
-- (ffxu.area_completion, API 52). The Calm Lands keeps the creations and the overall rows (the members above).
local AREA_REGION = {
  [2] = "besaid", [3] = "miihen", [4] = "djose", [5] = "macalania", [6] = "calm", [7] = "mushroom",
  [8] = "thunder", [9] = "calm", [10] = "bikanel", [11] = "gagazet", [12] = "kilika", [13] = "sin", [14] = "omega",
}
local AREA_FIRST, AREA_LAST = 2, 14

-- Lane B554: every member line says what is left, not only whose. The owner's "· Tribus" under Zanarkand Ruins
-- said nothing: it was Tidus's celestial weapon (Caladbolg, whose crest lies in the Dome) still to do. So each
-- group's label names the thing as well as the owner: "<Name>: <Weapon> (Celestial Weapon)" (the game's own
-- weapon name from the w_name kernel table where readable), "<Name> (Aeon)", "<Name> (Dark Aeon)", "<Place>
-- Cloister Treasure", "Sphere N (Jecht Sphere)" (the game numbers them), "Chocobo race: <course>", "Cactuar
-- Village" (open it), "Lightning Dodger: 200 bolts in a row", "Monster Arena: <step>", and the airship rows keep
-- the destination's own name. One kernel read serves all seven weapons: w_name record 0 is each character's
-- strongest weapon, string = character (0 Tidus, 1 Yuna, 2 Auron, 3 Kimahri, 4 Wakka, 5 Lulu, 6 Rikku; the
-- ffx-kernel schema's text_0..6, and native weapon_name's rule). CEL_OF_CHARACTER maps the celestials group's
-- order (tidus, yuna, rikku, kimahri, auron, lulu, wakka) onto it. The read is cached per language with the
-- labels, and refused reads fall back to the plain words, so a fixture without game text still says what is left.
local CEL_OF_CHARACTER = { 0, 1, 6, 3, 2, 5, 4 }
local weapons_for, weapons -- weapons_for: the language stamp; weapons[c] -> char c's celestial weapon name (or false)

-- Which party row names which member (ffxu.save.party): the seven members Tidus..Rikku, the aeons Valefor..Mindy.
local PARTY_OF_CELESTIAL = { 1, 2, 6, 5, 4, 7, 3 } -- tidus, yuna, rikku, kimahri, auron, lulu, wakka
local PARTY_OF_AEON = { 1, 2, 3, 4, 5, 6, 7, 10 } -- valefor..yojimbo, the Sisters' Mindy
local PARTY_OF_DARK = { 1, 2, 3, 4, 5, 7, 6, 0 } -- valefor..bahamut, yojimbo, anima; 0: the Sisters' own title

local open = {} -- group index -> true: the player unfolded it
local shown = false -- the checklist window is open
local last_st = nil -- the record the open checklist was drawn from (a redraw happens only when the host hands out a new one)
local last_stamp = nil -- the language stamp the labels were built from
local labels = nil -- labels[g][n] -> the member's line
local nav_shown = false -- the NavMap window is up
local nav_region = nil -- the region the NavMap window lists now
local nav_row = nil -- the cursor's row it was drawn for
local nav_dest = nil -- the destination id it was drawn for (the title names the row by its id)
local done_total = 0 -- the last seen whole-checklist count (the Esc › Mods row says it)
local show, sync_action -- forward: the list's on_select and the window's on_close call them

local function stamp_name()
  local ok, name = pcall(function() return ffxu.places.name(37) end)
  if not ok then return "" end
  return name or ""
end

-- One w_name read a language, through the same stamp the labels use; nil/false fields stay false.
-- B554 review: the kernel's text keeps the game's control codes ("{c:a}" is the Korean charset's aliased space inside
-- a weapon name), which a window would draw as letters. They are dropped here, as the host's own item and gear names
-- do (MessageView.Clean); doubled braces are the game's own "{" and "}" and stay. A name that is nothing but codes
-- counts as no name at all.
local function plain_name(name)
  local out = name:gsub("{{", "\1"):gsub("}}", "\2"):gsub("%b{}", ""):gsub("\1", "{"):gsub("\2", "}")
  return (out:gsub("^%s+", ""):gsub("%s+$", ""))
end

local function celestial_weapon(c)
  local stamp = stamp_name()
  if weapons_for ~= stamp then
    weapons_for, weapons = stamp, {}
    local ok, rec = pcall(function() return ffxu.data.kernel("w_name", 0) end)
    if ok and type(rec) == "table" then
      for ch = 0, 6 do
        local name = rec["text_" .. ch]
        if type(name) == "string" then
          name = plain_name(name)
          if name ~= "" then weapons[ch] = name end
        end
      end
    end
  end
  return weapons[c] or false
end

-- The NavMap list's row names by the API's destination id, in the game's order. The list text is drawn art (no
-- message table holds it), so the names are transcribed from the cursor census pictures (round 3,
-- .scratch/testbox/navdump/census-row0..23, devsave 108, all 24 rows shot and read), and the ids are the order the
-- NavMap event's script fills its list with (26, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11,
-- 25, 18, 13, 17, 14, 15; id 12 is never listed): a row's id is what names it. Keyed by id, never by the cursor's
-- offset inside a region's block: the lane's offset scheme named a row by its distance from the first row seen in
-- that region, so it titled a row right only when the cursor came down from the block's top (row 19 Highbridge,
-- entered from row 20, read as "Sin").
local DEST_NAME = {
  [1] = "Baaj Temple", [2] = "Besaid Island", [3] = "Kilika Port", [4] = "Luca", [5] = "Mi'ihen Highroad",
  [6] = "Djose Highroad", [7] = "Moonflow", [8] = "Guadosalam", [9] = "Thunder Plains", [10] = "Lake Macalania",
  [11] = "Bikanel Island", [13] = "Calm Lands", [14] = "Mt. Gagazet", [15] = "Zanarkand Ruins", [16] = "Sin",
  [17] = "Omega Ruins", [18] = "Highbridge", [19] = "Besaid Ruins 1", [20] = "Besaid Ruins 2",
  [21] = "Mushroom Rock", [22] = "Besaid Falls", [23] = "Mi'ihen Ruins", [24] = "Battle Site",
  [25] = "Sanubia Sands", [26] = "Penance",
}

-- A region's name: the NavMap list's own label for the row its members are reached from (DEST_NAME, by
-- destination id), so the checklist and the card say what the player reads on that screen. The lane's table of
-- place indices named a region from the game's place table instead: its Baaj index was the salvage ship and its
-- Gagazet index the Cavern of the Stolen Fayth, and where the index was right the words were still the place's,
-- not the list's ("Gagazet - Mountain Gate", "Kilika - Tavern"). Bevelle has no plain row there (its row is the
-- Highbridge). Anything else: the key, capitalised.
local REGION_ROW = {
  baaj = 1, besaid = 2, kilika = 3, luca = 4, miihen = 5, djose = 6, moonflow = 7, guadosalam = 8,
  thunder = 9, macalania = 10, bikanel = 11, calm = 13, gagazet = 14, zanarkand = 15, sin = 16,
  omega = 17, mushroom = 21,
}
local REGION_WORD = { bevelle = "Bevelle" }

local function region_name(key)
  local name = REGION_ROW[key] and DEST_NAME[REGION_ROW[key]] or REGION_WORD[key]
  if name then return name end
  return (string.gsub(key, "_", " "):gsub("^%l", string.upper))
end

-- The nine discoverable destinations' names, from the game's own text (API 17; the host caches the list until the
-- save's mask or the language changes, so the join is rebuilt only when the list itself changes).
local dest_list, dest_names = nil, nil
local function destination_name(bit)
  local ok, list = pcall(function() return ffxu.airship.destinations() end)
  if not ok or type(list) ~= "table" then return nil end
  if list ~= dest_list then
    dest_list, dest_names = list, {}
    for _, d in ipairs(list) do
      if type(d.bit) == "number" and type(d.name) == "string" and d.name ~= "" then dest_names[d.bit] = d.name end
    end
  end
  return dest_names[bit]
end

-- The party's names, once a language: nil when the save has none (or the mod runs without them).
local party_for, party = nil, nil
local function party_names()
  local stamp = stamp_name()
  if party_for ~= stamp then
    party_for, party = stamp, nil
    local ok, p = pcall(function() return ffxu.save.party() end)
    if ok and type(p) == "table" then party = p end
  end
  return party
end

-- A member's label, per group (gi, n are 1-based like the API's).
local function label_for(gi, n, m)
  local key = GROUPS[gi].id
  if key == "primers" then
    local ok, name = pcall(function() return ffxu.data.key_item_name(0xa003 + n) end)
    if ok and type(name) == "string" and name ~= "" then return name end
    return "Primer " .. ROMAN[n]
  elseif key == "celestials" then
    local p = party_names()
    local row = p and p.members and p.members[PARTY_OF_CELESTIAL[n]]
    local who = (row and type(row.name) == "string" and row.name ~= "") and row.name
      or (m.id:gsub("^%l", string.upper))
    local weapon = celestial_weapon(CEL_OF_CHARACTER[n])
    if weapon then return who .. ": " .. weapon .. " (Celestial Weapon)" end
    return who .. ": Celestial Weapon"
  elseif key == "jecht" then
    return "Sphere " .. n .. " (Jecht Sphere)"
  elseif key == "aeons" then
    local p = party_names()
    local row = p and p.aeons and p.aeons[PARTY_OF_AEON[n]]
    local who = (row and type(row.name) == "string" and row.name ~= "") and row.name
      or (m.id:gsub("_", " "):gsub("^%l", string.upper))
    return who .. " (Aeon)"
  elseif key == "dark_aeons" then -- the eight Dark Aeons; Penance is the group's note row, not a member
    local p = party_names()
    local slot = PARTY_OF_DARK[n]
    local row = slot > 0 and p and p.aeons and p.aeons[slot]
    local who = (row and type(row.name) == "string" and row.name ~= "") and row.name
      or (m.id:gsub("^dark_", ""):gsub("_", " "):gsub("^%l", string.upper))
    return "Dark " .. who .. " (Dark Aeon)"
  elseif key == "cloister" then
    return region_name(m.region) .. " Cloister Treasure"
  elseif key == "lightning" then
    return "Lightning Dodger: 200 bolts in a row"
  elseif key == "chocobo" then
    return "Chocobo race: " .. CHOCOBO[n]
  elseif key == "cactuar" then
    return "Cactuar Village"
  elseif key == "arena" then
    return "Monster Arena: " .. ARENA[n]
  elseif key == "airship" then
    return destination_name(m.bit) or region_name(m.region)
  end
  return m.id
end

-- The labels once a language (fresh_labels is called at each redraw).
local function fresh_labels()
  local stamp = stamp_name()
  if stamp ~= last_stamp then last_stamp, labels = stamp, nil end
  labels = labels or {}
end

local function member_label(gi, n, m)
  local list = labels[gi]
  if list == nil then list = {} labels[gi] = list end
  local got = list[n]
  if got == nil then got = label_for(gi, n, m) list[n] = got end
  return got
end

-- A member row: the mark, the name, and the extras the group carries.
local function member_line(gi, n, m)
  local mark = m.done and "✓ " or "· "
  local text = mark .. member_label(gi, n, m)
  if GROUPS[gi].id == "celestials" and not m.done then
    if m.full then text = text .. " (powered)" elseif m.half then text = text .. " (half-powered)" end
  elseif GROUPS[gi].id == "chocobo" and not m.done and m.min ~= nil then
    text = string.format("%s — best %d:%02d.%d", text, m.min, m.sec, m.tenths)
  end
  return text
end

local function window_items(st)
  local items = {}
  local rows = {}
  for gi, g in ipairs(st.groups) do
    rows[gi] = string.format("%s %s (%d/%d)", open[gi] and "▾" or "▸", GROUPS[gi].title, g.done, g.total)
  end
  items[#items + 1] = {
    "list",
    rows,
    id = "groups",
    size = 15,
    on_select = function(i)
      if not st.groups[i] then return end
      open[i] = not open[i] or nil
      ffxu.log("checklist group " .. i .. (open[i] and " unfolded" or " folded")) -- self-test/review evidence
      show(st)
    end,
  }
  -- A window holds 48 items and every group open at once has 83 members, so a member is a line of its own only while
  -- the open groups fit (with a note each); past that each group is one table, a row a member.
  local lines = #items
  for gi, g in ipairs(st.groups) do
    if open[gi] then lines = lines + g.total + 1 end
  end
  local as_table = lines > 48
  for gi, g in ipairs(st.groups) do
    if open[gi] then
      local member_rows = {}
      for n = 1, g.total do
        local m = g.members[n]
        if m then
          local missable = not m.done and m.missable == true
          local line = member_line(gi, n, m)
          local color = m.done and "good" or (missable and "gold" or nil)
          local muted = not m.done and not missable or nil
          if as_table then
            member_rows[#member_rows + 1] = { line, color = color, muted = muted }
          else
            items[#items + 1] = { "text", line, id = "m" .. gi .. "-" .. n, size = 13, color = color, muted = muted }
          end
        end
      end
      if as_table and #member_rows > 0 then
        items[#items + 1] = { "table", { GROUPS[gi].title }, member_rows, id = "m" .. gi, size = 13 }
      end
      -- The groups whose state is more than their members say it in one note row.
      if GROUPS[gi].id == "lightning" then
        items[#items + 1] = { "text", string.format("Best streak %d; %d dodges in total", g.best, g.dodged),
          id = "lightning-note", size = 12, color = "muted" }
      elseif GROUPS[gi].id == "arena" then
        items[#items + 1] = { "text", string.format("Captured %d of 104, at ten %d; Creations beaten %d of 35",
          g.seen or 0, g.maxed or 0, g.creations or 0), id = "arena-note", size = 12, color = "muted" }
      elseif GROUPS[gi].id == "dark_aeons" then
        items[#items + 1] = { "text", g.penance_unlocked and "Penance is unlocked (the fight is not counted)"
          or "Penance is locked until all eight are beaten", id = "penance-note", size = 12, color = "muted" }
      end
    end
  end
  return items
end

-- The same ask again costs nothing; the redraw happens only when the host hands out a new record (the save
-- changed) or a group was folded. The poll compares the table itself: no fields, no strings. A count compare
-- missed what the note rows and the best times say (a dodge or a capture moves no count).
function show(st)
  fresh_labels()
  local total_done, total_all = 0, 0
  for _, g in ipairs(st.groups) do total_done, total_all = total_done + g.done, total_all + g.total end
  done_total = total_done
  ffxu.ui.window(WINDOW, {
    title = string.format("Completionist %d/%d", total_done, total_all),
    show = "pc_menu",
    closable = true,
    -- Docked inside the Esc menu shell's top right, clear of its × close button (drawn bounds in UI panel
    -- units, measured at 1280x720 where the panel is ~1.3125x the screen: the × spans x 1311..1346, y 195..230
    -- and the default position put the window at x 1283..1583, y 16..347 — across the ×). x = -320 keeps the
    -- window's right edge 47 px left of the ×; y = 240 keeps its top 26 px below the × band; either alone
    -- prevents an overlap, so both sizes stay clear.
    anchor = "top_right",
    area = "safe",
    x = -320,
    y = 240,
    width = 300,
    -- Round 3 (lead): with the primers group unfolded the window once ran past the 720p screen bottom with the
    -- last rows unreachable. max_height tells the host to cap the window at the visible panel's bottom edge and
    -- scroll the body inside the cap (wheel + pad right stick); the host re-caps whenever a fold changes the size.
    max_height = 900,
    on_close = function() shown = false last_st = nil sync_action() end,
    items = window_items(st),
  })
  shown = true
  last_st = st
end

local function close()
  if shown then
    ffxu.ui.close(WINDOW)
    shown = false
    last_st = nil
  end
end

-- The Esc › Mods row's label carries the whole-checklist count.
local action_label = nil
function sync_action()
  local label = shown and "Close the checklist" or ("Checklist (" .. done_total .. " done)")
  if label ~= action_label then
    ffxu.menu.action("checklist", label, function()
      if shown then close() else
        local st = ffxu.progress.read()
        if st then show(st) end
      end
      sync_action()
    end, { description = "The save's completion checklist: primers, celestials, spheres, aeons, dark aeons, cloisters, dodges, races and destinations, with each to-do by name." })
    action_label = label
  end
end

-- The NavMap window: the selected destination's undone members, following the cursor (FFXU's own cursor under the
-- Glass and Minimal airship screens, lane B572). The window sits bottom right, clear of Airship Helper (top right,
-- y 76), Primer Helper (top right, y 120) and FFXU's Destination panel and look chip (NAV_Y). Bottom/right
-- anchors inset with NEGATIVE offsets: positive x/y translate away from the screen (the window once drew fully
-- off-screen with x = 12, y = 120).
-- Does the member also lie in this region (the API's `also`: a primer's desert copy, a weapon's crest or sigil)?
local function in_also(m, key)
  local also = m.also
  if not also then return false end
  for _, other in ipairs(also) do if other == key then return true end end
  return false
end

-- Lane B572: the region's Area Conquest areas not yet done (some fiend under ten), one line each, appended to
-- `rows`: "Monster Arena: <area> captures, 6/10 fiends at ten". The area's name is the game's own (the keeper
-- screens and the room census, ffxu.state.arena.area_names), else "Area N" as Arena Helper says it. Nothing is
-- added while the arena list is unread (the count would be a guess). The census line is logged once per load.
local areas_logged = false
local function arena_rows(region, rows)
  local arena = ffxu.state.arena
  if arena == nil or not arena.known then return end
  local names = arena.area_names
  if not areas_logged then
    areas_logged = true
    local parts = {}
    for area = AREA_FIRST, AREA_LAST do
      local done, total = ffxu.area_completion(area)
      parts[#parts + 1] = string.format("%d=%s:%s %d/%d", area, AREA_REGION[area], names and names[area] or "",
        done, total)
    end
    ffxu.log("arena areas: " .. table.concat(parts, "; ")) -- census evidence: the table against the game's names
  end
  for area = AREA_FIRST, AREA_LAST do
    if AREA_REGION[area] == region then
      local done, total = ffxu.area_completion(area)
      if total > 0 and done < total then
        local name = names and names[area]
        if name == nil or name == "" then name = "Area " .. area end
        rows[#rows + 1] = string.format("· Monster Arena: %s captures, %d/%d fiends at ten", name, done, total)
      end
    end
  end
end

function show_nav(st, nav)
  fresh_labels()
  -- The window title names the highlighted row the way the game's list does (DEST_NAME, by the API's destination
  -- id), never the region place name: the player reads the list row, and for most rows those differ. An id this
  -- table does not name falls back to the region's place name.
  local label = DEST_NAME[nav.destination] or region_name(nav.region)
  if label == "" then label = "the highlighted destination" end
  local rows = {}
  for gi, g in ipairs(st.groups) do
    for n = 1, g.total do
      local m = g.members[n]
      -- the member's own row, and every other row its pieces lie in
      if m and not m.done and m.known ~= false and (m.region == nav.region or in_also(m, nav.region)) then
        rows[#rows + 1] = member_line(gi, n, m)
      end
    end
  end
  arena_rows(nav.region, rows)
  if #rows == 0 then rows[1] = "Nothing left in this region." end
  -- Self-test/review evidence, once per cursor move: the row, its destination id, map and region key, the row
  -- count and the first row (the self-test checks the title and this line against its own table).
  ffxu.log(string.format("nav row %d dest %d map %d %s rows %d: %s", nav.row, nav.destination, nav.map,
    nav.region, #rows, rows[1]))
  -- B554 review (the lead's still): every card line is a text item, not a row of one list. A list row is a button
  -- whose words never wrap, so a line longer than the card was cut at the card's edge ("· Monster Arena: Every Arena
  -- Creatic…" under Calm Lands). A text item wraps inside the window, so no line is cut at any window size and in
  -- any language; max_height caps a card that would run off the top and scrolls its body instead.
  local items = {}
  -- size 15: the size a list row was drawn at (the host draws list rows at 15 whatever the item says), so the
  -- lines keep their size and only wrap.
  for i, row in ipairs(rows) do items[i] = { "text", row, id = "left-" .. i, size = 15 } end
  ffxu.ui.window(NAV, {
    title = "Left in " .. label,
    show = "field",
    anchor = "bottom_right",
    area = "safe",
    x = -12,
    y = NAV_Y, -- inset left/up (see NAV_Y)
    width = NAV_WIDTH,
    max_height = NAV_MAX_HEIGHT,
    items = items,
  })
  nav_shown = true
  nav_region = nav.region
  nav_row = nav.row
  nav_dest = nav.destination
end

local function close_nav()
  if nav_shown then
    ffxu.ui.close(NAV)
    nav_shown = false
    nav_region = nil
    nav_row = nil
    nav_dest = nil
  end
end

-- Every update while a window is on screen: one read() poll (host work, cached, no allocation while nothing
-- changes), and on the NavMap also the cursor. The checklist is asked for again when the host hands out a new
-- record; the NavMap window when the cursor moves. ffxu.state.menu is up with FFXU's Esc menu: while it is down
-- the host hides the checklist (a "pc_menu" window) although the mod's own flag still says open, and that flag
-- alone read the save every frame of ordinary play for a window nobody saw.
ffxu.on("update", function()
  local on_nav = ffxu.state.map == NAVMAP_ID and not ffxu.state.compilation_sphere
  local on_menu = shown and ffxu.state.menu == true
  if not on_menu and not on_nav then return end
  local st = ffxu.progress.read()
  if st == nil then close() close_nav() return end
  if on_menu then
    if st ~= last_st then show(st) end
    sync_action()
  end
  if on_nav then
    local nav = ffxu.progress.navmap()
    if nav == nil then close_nav() return end
    if not nav_shown or nav.region ~= nav_region or nav.row ~= nav_row or nav.destination ~= nav_dest then
      show_nav(st, nav)
    end
  elseif nav_shown then
    close_nav()
  end
end)

-- The first draws: one checklist count for the Esc › Mods row (no window until the player opens it), and the
-- NavMap window when the screen is already up at load.
ffxu.on("map_loaded", function()
  local st = ffxu.progress.read()
  if st == nil then return end
  local total = 0
  for _, g in ipairs(st.groups) do total = total + g.done end
  done_total = total
  sync_action()
  if ffxu.state.map == NAVMAP_ID then
    local nav = ffxu.progress.navmap()
    if nav then show_nav(st, nav) end
  else
    close_nav()
  end
end)

sync_action()
