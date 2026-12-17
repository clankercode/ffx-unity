-- Completionist (FFXU's own Lua mod, API 49): the save's completion checklist. Eleven groups from
-- ffxu.progress.read() — Al Bhed Primers, Celestial Weapons, Jecht Spheres, Aeons, Dark Aeons, Cloister Treasures,
-- Lightning Dodger, Chocobo Courses, Cactuar Village, Monster Arena, Airship Destinations — as a collapsible list
-- over the Esc menu ("Title (done/total)", one row a group, its members under it when opened: done ✓, to-do ·,
-- missable in gold). On the airship's destination screen (the NavMap) a small "Left in <region>" window lists the
-- undone members of the destination the cursor sits on, and follows it as the cursor moves.
-- Event-driven: the windows are asked for again only when a count, the cursor's region or the language changed.
-- The polls themselves are host work and allocate nothing while nothing changes (API 49's cache).
-- Names are the game's own where FFXU can read them: the primers' key-item names (ffxu.data.key_item_name), the
-- party's and the aeons' names (ffxu.save.party), region labels from place names (ffxu.places.name). What the game
-- does not expose a read for (the dark aeons' "Dark …" titles, the chocobo courses' names, the unnamed airship
-- password and search destinations, the group titles) is FFXU's own words.

local WINDOW = "completionist" -- the checklist over the Esc menu
local NAV = "completionist-nav" -- the "Left in <region>" window on the NavMap
local NAVMAP_ID = 382 -- the airship's destination screen (hiku21)
local AIRSHIP_WIDTH = 368 -- Airship Helper's window on the NavMap (top right, y 76)
local PRIMER_TOP = 120 -- Primer Helper's window on the NavMap (top right, under its HELP bar)
local NAV_WIDTH = 280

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
local ARENA = { "First capture", "Every fiend at ten" }
local AIRSHIP = { "Baaj", "Besaid Falls", "Password destination 1", "Password destination 2",
  "Password destination 3", "Omega Ruins", "Search 4", "Search 5", "Search 6" }

-- Region keys the API gives members, with the game's place index that names them (Primer Helper's guide's table;
-- zanarkand has no verified place index, so its members fall back to the key).
local PLACE_OF = {
  baaj = 19, besaid = 37, kilika = 63, luca = 112, miihen = 120, djose = 132, mushroom = 133,
  moonflow = 159, guadosalam = 168, thunder = 180, macalania = 208, bikanel = 216, bevelle = 252,
  calm = 265, gagazet = 274, omega = 317,
}
local SEPARATORS = { " - ", " – ", "・", ": ", "：" }

-- Which party row names which member (ffxu.save.party): the seven members Tidus..Rikku, the aeons Valefor..Mindy.
local PARTY_OF_CELESTIAL = { 1, 2, 6, 5, 4, 7, 3 } -- tidus, yuna, rikku, kimahri, auron, lulu, wakka
local PARTY_OF_AEON = { 1, 2, 3, 4, 5, 6, 7, 10 } -- valefor..yojimbo, the Sisters' Mindy
local PARTY_OF_DARK = { 1, 2, 3, 4, 5, 7, 6, 0 } -- valefor..bahamut, yojimbo, anima; 0: the Sisters' own title

local open = {} -- group index -> true: the player unfolded it
local shown = false -- the checklist window is open
local last_counts = nil -- the done counts the open window shows (a redraw happens only when they change)
local last_stamp = nil -- the language stamp the labels were built from
local labels = nil -- labels[g][n] -> the member's line
local nav_shown = false -- the NavMap window is up
local nav_region = nil -- the region the NavMap window lists now
local nav_row = nil -- the cursor row it was drawn for (the title names the row's destination, not just the region)
local done_total = 0 -- the last seen whole-checklist count (the Esc › Mods row says it)
local show, sync_action -- forward: the list's on_select and the window's on_close call them

local function stamp_name()
  local ok, name = pcall(function() return ffxu.places.name(37) end)
  if not ok then return "" end
  return name or ""
end

-- The region part of a place name ("Area - Room" -> "Area"); Primer Helper cuts the same way.
local function area_of(name)
  if type(name) ~= "string" or name == "" then return nil end
  local cut = nil
  for _, sep in ipairs(SEPARATORS) do
    local at = string.find(name, sep, 1, true)
    if at and at > 1 and (not cut or at < cut) then cut = at end
  end
  return cut and string.sub(name, 1, cut - 1) or name
end

-- A region's name: the game's place name where it has one, else the key with its first letters upper-cased.
local function region_name(key)
  local place = PLACE_OF[key]
  if place then
    local ok, name = pcall(function() return ffxu.places.name(place) end)
    if ok and type(name) == "string" and name ~= "" then
      local a = area_of(name)
      if a and a ~= "" then return a end
    end
  end
  return (string.gsub(key, "_", " "):gsub("^%l", string.upper))
end

-- The NavMap list's own row labels, per region in the game's order. The list text is baked into the game's 2D
-- art (no message table holds it), so these are transcribed from the cursor census pictures (round 3,
-- .scratch/testbox/navdump/census-row0..23, devsave 108, all 24 rows shot and read). Keyed (region, offset from
-- the block's first row) so a list that is shorter before unlocks still names its first row right; the title
-- must be the highlighted destination's own name as the game's list shows it, never the region place name
-- (which names five wrong places here: Bevelle/Sin, Salvage Ship/Baaj Temple, Sanubia Desert/Bikanel Island,
-- Cavern of the Stolen Fayth/Mt. Gagazet, Macalania/Lake Macalania).
local DEST_LABELS = {
  baaj = { "Baaj Temple" },
  besaid = { "Besaid Island", "Besaid Ruins 1", "Besaid Ruins 2", "Besaid Falls" },
  kilika = { "Kilika Port" },
  luca = { "Luca" },
  miihen = { "Mi'ihen Highroad", "Mi'ihen Ruins" },
  mushroom = { "Mushroom Rock", "Battle Site" },
  djose = { "Djose Highroad" },
  moonflow = { "Moonflow" },
  guadosalam = { "Guadosalam" },
  thunder = { "Thunder Plains" },
  macalania = { "Lake Macalania" },
  bikanel = { "Bikanel Island", "Sanubia Sands" },
  bevelle = { "Sin", "Highbridge" },
  calm = { "Calm Lands" },
  omega = { "Omega Ruins" },
  gagazet = { "Mt. Gagazet" },
  zanarkand = { "Zanarkand Ruins" },
}
local nav_label_base = nil -- the cursor row where the current region's block starts (for DEST_LABELS offsets)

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
    if row and type(row.name) == "string" and row.name ~= "" then return row.name end
    return (m.id:gsub("^%l", string.upper))
  elseif key == "jecht" then
    return "Sphere " .. n
  elseif key == "aeons" then
    local p = party_names()
    local row = p and p.aeons and p.aeons[PARTY_OF_AEON[n]]
    if row and type(row.name) == "string" and row.name ~= "" then return row.name end
    return (m.id:gsub("_", " "):gsub("^%l", string.upper))
  elseif key == "dark_aeons" then
    if n == 9 then return "Penance" end
    local p = party_names()
    local slot = PARTY_OF_DARK[n]
    local row = slot > 0 and p and p.aeons and p.aeons[slot]
    if row and type(row.name) == "string" and row.name ~= "" then return "Dark " .. row.name end
    return ("Dark " .. m.id:gsub("^dark_", ""):gsub("_", " "):gsub("^%l", string.upper))
  elseif key == "cloister" then
    return region_name(m.region)
  elseif key == "lightning" then
    return "200 bolts in a row"
  elseif key == "chocobo" then
    return CHOCOBO[n]
  elseif key == "cactuar" then
    return "The village"
  elseif key == "arena" then
    return ARENA[n]
  elseif key == "airship" then
    return AIRSHIP[n]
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
  for gi, g in ipairs(st.groups) do
    if open[gi] then
      for n = 1, g.total do
        local m = g.members[n]
        if m then
          local missable = not m.done and m.missable == true
          items[#items + 1] = {
            "text",
            member_line(gi, n, m),
            id = "m" .. gi .. "-" .. n,
            size = 13,
            color = m.done and "good" or (missable and "gold" or nil),
            muted = not m.done and not missable or nil,
          }
        end
      end
      if GROUPS[gi].id == "lightning" then
        items[#items + 1] = { "text", string.format("Best streak: %d (of %d)", g.best, g.dodged),
          id = "lightning-note", size = 12, color = "muted" }
      elseif GROUPS[gi].id == "arena" then
        items[#items + 1] = { "text", string.format("Seen %d, at ten %d", g.seen, g.maxed),
          id = "arena-note", size = 12, color = "muted" }
      end
    end
  end
  return items
end

-- The same ask again costs nothing; the redraw happens only when a count changed, a group was folded or the
-- language moved (the poll keeps to the count compare, no strings).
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
    on_close = function() shown = false last_counts = nil sync_action() end,
    items = window_items(st),
  })
  shown = true
  local counts = {}
  for gi, g in ipairs(st.groups) do counts[gi] = g.done end
  last_counts = counts
end

local function close()
  if shown then
    ffxu.ui.close(WINDOW)
    shown = false
    last_counts = nil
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

-- The NavMap window: the selected destination's undone members, following the cursor. The window sits bottom
-- right, clear of Airship Helper (top right, y 76) and Primer Helper (top right, y 120) in both looks. Bottom/right
-- anchors inset with NEGATIVE offsets: positive x/y translate away from the screen (the window once drew fully
-- off-screen with x = 12, y = 120).
function show_nav(st, nav)
  fresh_labels()
  -- The window title names the highlighted destination the way the game's list does (DEST_LABELS), not the
  -- region place name: the player reads the list row, and for five destinations those differ.
  local block_labels = DEST_LABELS[nav.region]
  local label = nil
  local region_changed = nav.region ~= nav_region
  if block_labels then
    if region_changed then nav_label_base = nav.row end -- a new block: its first row is offset 0
    label = block_labels[nav.row - (nav_label_base or nav.row) + 1]
  end
  if not label then label = region_name(nav.region) end -- unseen state: fall back to the region place name
  local rows = {}
  for gi, g in ipairs(st.groups) do
    for n = 1, g.total do
      local m = g.members[n]
      if m and not m.done and m.region == nav.region and m.known ~= false then
        rows[#rows + 1] = member_line(gi, n, m)
      end
    end
  end
  if #rows == 0 then rows[1] = "Nothing left in this region." end
  if region_changed then
    ffxu.log("nav " .. nav.region .. " rows " .. #rows .. ": " .. rows[1]) -- self-test/review evidence, once per region
  end
  ffxu.ui.window(NAV, {
    title = "Left in " .. label,
    show = "field",
    anchor = "bottom_right",
    area = "safe",
    x = -12,
    y = -120, -- inset left/up; above the game's own footer hints
    width = NAV_WIDTH,
    items = { { "list", rows, id = "left", size = 13 } },
  })
  nav_shown = true
  nav_region = nav.region
  nav_row = nav.row
end

local function close_nav()
  if nav_shown then
    ffxu.ui.close(NAV)
    nav_shown = false
    nav_region = nil
    nav_row = nil
  end
end

-- Every update while a window is open: one read() poll (host work, cached, no allocation while nothing changes),
-- and on the NavMap also the cursor. The checklist's redraw is the count compare; the NavMap's is the region.
ffxu.on("update", function()
  local on_nav = ffxu.state.map == NAVMAP_ID
  if not shown and not (on_nav and not ffxu.state.compilation_sphere) then return end
  local st = ffxu.progress.read()
  if st == nil then close() close_nav() return end
  if shown then
    local same = last_counts ~= nil
    for gi, g in ipairs(st.groups) do
      if last_counts == nil or last_counts[gi] ~= g.done then same = false end
    end
    if not same then show(st) end
    sync_action()
  end
  if on_nav and not ffxu.state.compilation_sphere then
    local nav = ffxu.progress.navmap()
    if nav == nil then close_nav() return end
    if not nav_shown or nav.region ~= nav_region or nav.row ~= nav_row then show_nav(st, nav) end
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
