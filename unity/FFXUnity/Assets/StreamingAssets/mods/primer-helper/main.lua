-- Primer Helper (FFXU's own Lua mod, API 27): scans every save FFXU can see (both books' slots, whatever their number,
-- the autosaves and the quick saves) for the 26 Al Bhed primers, shows the primers known now, the missing ones (Primer
-- I..XXVI) and which save holds each, and with cheat mods allowed learns them the way picking a primer up does. The
-- window shows on the compilation sphere's own screen (the game's list stops at slot 199) and can be toggled from
-- Esc › Mods. The scan reads each save once and writes nothing.
-- Lane B396: the saves are ranked by FFXU (ffxu.primers.holding), so drawing costs the same for 20 saves or 5,000.
-- Lane B399: a guide under the readout says where each missing primer is, one section per region (guide.lua; place
-- names from the game in the player's language, ffxu.places.name), and the window also shows on the airship's
-- destination screen (the NavMap), folded to its title until the player opens it (remembered for the session).
-- Lane B440: with all 26 primers known the NavMap shows no window; below 26 it is back as before.

local guide = require("guide")

local WINDOW_ID = "primer-helper"
local LINE = 8            -- primers a line
local MOST_ROWS = 8       -- saves listed; more go into one "... more saves" row
local NAVMAP_ID = 382     -- the airship's destination screen (hiku21)
local MAIN_REGIONS = 8    -- guide region rows in the full window; more go into one line (Esc › Mods lists them all)
local NAV_REGIONS = 10    -- region rows on the NavMap
local NAV_WIDTH = 300
local AIRSHIP_WIDTH = 368 -- airship-helper's window on the NavMap

local pinned = false
local scanning = false
local result = nil        -- ffxu.primers.last()
local selected = 1
local window_open = false
local last_known, last_scanning, last_cheats, last_pinned, last_on_sphere = -1, false, false, false, nil
local last_result = false
local held, held_for, held_mask = nil, nil, -1   -- ffxu.primers.holding() for this result and these missing primers
local open_region = nil   -- the guide's open section (a region key); one at a time keeps the window short
local nav_open = false    -- the NavMap window unfolded by the player (this session)
local last_open, last_nav, last_names = nil, nil, nil
local draw

local function learn(target)
  -- ffxu.cheats.learn_primers enforces cheats = true and Allow cheat mods, and logs and toasts refusals itself
  ffxu.cheats.learn_primers(target, function() draw(false) end)
end

local function start_scan()
  local ok, why = ffxu.primers.scan()
  if not ok then
    ffxu.ui.toast("Primer Helper: " .. tostring(why))
    return
  end
  scanning = true
  draw(true)
end

-- ---- The guide (lane B399) ------------------------------------------------------------------------------------

local function read_place(index)
  local name = ffxu.places.name(index)
  if not name or name == "" then return "Place " .. index end
  return name
end

-- the names are read once a language: `names_stamp()` (the first region's name, read each draw) tells when the
-- language changed, and then the cache starts again; a redraw then costs no host call a name
local name_cache, area_cache, name_stamp = {}, {}, nil
local function names_stamp()
  local first = guide.regions[1].place
  local s = read_place(first)
  if s ~= name_stamp then
    name_stamp, name_cache, area_cache = s, {}, {}
    name_cache[first] = s
  end
  return s
end

local function place(index)
  local name = name_cache[index]
  if not name then
    name = read_place(index)
    name_cache[index] = name
  end
  return name
end

-- review B399: a region's name (the part of its place name before " - "), cut once a language; every redraw labels
-- all 20 Esc › Mods rows, and cutting each name again was most of a redraw's work
local function area(index)
  local a = area_cache[index]
  if not a then
    a = guide.area(place(index))
    area_cache[index] = a
  end
  return a
end

-- the regions holding missing primers for these letters (one grouping a change of letters, shared by the window
-- and Esc › Mods)
local grouped_for, grouped = nil, nil
local function missing_by_region(known)
  if known ~= grouped_for then grouped_for, grouped = known, guide.missing_by_region(known) end
  return grouped
end

local function region_label(r, open)
  local n = #r.missing
  local missable = false
  for _, e in ipairs(r.missing) do if e.missable then missable = true end end
  -- lane B460: "▾ "/"▸ " at the start of a row or menu label is drawn as a chevron in a fixed box (the words never move)
  return string.format("%s %s (%d missing)%s", open and "▾" or "▸", area(r.place), n,
    missable and " · missable" or "")
end

local function guide_has(list, item)
  for _, v in ipairs(list) do if v == item then return true end end
  return false
end

-- the guide's items, appended to `items`: "Known: N/26", the regions holding missing primers (a list; a click opens
-- or closes one), then the open region's primers with their spots
local function guide_items(items, known, most_regions)
  local count = guide.count(known)
  items[#items + 1] = { "text", string.format("Known: %d/26", count), id = "guide-known", color = count == 26 and "good" or nil }
  if count == 26 then return end
  local regions = missing_by_region(known)
  -- the first `most_regions` regions in story order, and the open one wherever it is (opened from Esc › Mods)
  local shown, open = {}, nil
  for i, r in ipairs(regions) do
    if r.key == open_region then open = r end
    if i <= most_regions then shown[i] = r end
  end
  if not open then
    open_region = nil
  elseif #regions > most_regions and not guide_has(shown, open) then
    shown[most_regions] = open        -- opened from Esc › Mods: it takes the last row
  end
  local open_index = 0
  for i, r in ipairs(shown) do
    if r == open then open_index = i end
  end
  -- the open region's primers sit right under its row: the rows up to the open one are one list, the rest a
  -- second list after the primers (one list when none is open or the open one is last)
  local function region_list(first, last, id, selected)
    local rows = {}
    for i = first, last do rows[#rows + 1] = region_label(shown[i], shown[i] == open) end
    items[#items + 1] = {
      "list",
      rows,
      id = id,
      selected = selected,
      on_select = function(i)
        local r = shown[first + i - 1]
        if not r then return end
        open_region = open_region ~= r.key and r.key or nil
        draw(true)
      end,
    }
  end
  local split = open_index > 0 and open_index or #shown
  region_list(1, split, "guide-regions", open_index)
  if open then
    for _, e in ipairs(open.missing) do
      items[#items + 1] = { "text", e.numeral .. " · " .. place(e.place), id = "guide-" .. e.n, size = 14 }
      if e.missable then
        -- review B399: the region in the game's own words (no game names typed into the mod)
        items[#items + 1] = { "text", "missable: gone once the story leaves " .. area(open.place),
          id = "guide-m" .. e.n, color = "gold", size = 12 }
      elseif e.also then
        items[#items + 1] = { "text", "also at " .. place(e.also) .. " while you lack it", id = "guide-a" .. e.n,
          color = "muted", size = 12 }
      end
    end
  end
  if split < #shown then region_list(split + 1, #shown, "guide-rest", 0) end
  if #regions > #shown then
    items[#items + 1] = { "text", string.format("%d more regions: Esc › Mods › Primer Guide", #regions - #shown),
      id = "guide-more", color = "muted", size = 12 }
  end
end

-- Esc › Mods › Primer Guide: a row a region with missing primers (opens it in the window), and the NavMap fold
local menu_regions = {}
local menu_known, menu_open, menu_names = nil, nil, nil
local function sync_menu(known)
  local names = names_stamp()
  if known == menu_known and open_region == menu_open and names == menu_names then return end
  menu_known, menu_open, menu_names = known, open_region, names
  local want = {}
  for _, r in ipairs(missing_by_region(known)) do
    local key = r.key
    want[key] = true
    -- only a row whose label changed is sent again (a redraw costs no host call a region)
    local label = region_label(r, open_region == key)
    if menu_regions[key] ~= label then
      ffxu.menu.action("guide-" .. key, label, function()
        open_region = open_region ~= key and key or nil
        if open_region and ffxu.state.map ~= NAVMAP_ID then pinned = true end
        if open_region and ffxu.state.map == NAVMAP_ID then nav_open = true end
        draw(true)
      end, { section = "primer-guide", description = "Open or close this region in the Primer Helper window." })
      menu_regions[key] = label
    end
  end
  for key in pairs(menu_regions) do
    if not want[key] then
      ffxu.menu.remove("guide-" .. key)
      menu_regions[key] = nil
    end
  end
end

local function close_window()
  if window_open then
    ffxu.ui.close(WINDOW_ID)
    window_open = false
  end
end

draw = function(force)
  local s = ffxu.state
  local on_sphere = s.compilation_sphere == true
  local on_nav = s.map == NAVMAP_ID and not on_sphere
  if on_nav then
    local known = ffxu.primers.known()
    if not known then close_window() return end
    if guide.count(known) == 26 then
      -- B440: every primer known — the airship's destination screen needs no primer window. One learnt
      -- while the screen is up closes it here; a save below 26 brings it back as before. Outside the
      -- NavMap nothing changes (the pinned window and the sphere still show "All 26 primers known.").
      sync_menu(known)
      close_window()
      last_known, last_on_sphere = known, "nav"
      return
    end
    local names = names_stamp()   -- the language changed: the names did too
    if not force and window_open and last_on_sphere == "nav" and known == last_known and open_region == last_open
      and nav_open == last_nav and names == last_names then
      return
    end
    if last_on_sphere ~= "nav" then
      -- opened anew here: the NavMap window is its own (narrow, folded until the player opens it)
      close_window()
    end
    last_known, last_on_sphere, last_open, last_nav, last_names = known, "nav", open_region, nav_open, names
    sync_menu(known)
    local items = {}
    guide_items(items, known, NAV_REGIONS)
    window_open = true
    ffxu.ui.window(WINDOW_ID, {
      title = string.format("Al Bhed Primers %d/26", guide.count(known)),
      -- beside the Airship Helper's window (top right, 368 wide), clear of the game's list on the left
      anchor = "top_right",
      area = "safe",
      x = -(AIRSHIP_WIDTH + 12),
      y = 120,              -- under the game's HELP bar
      width = NAV_WIDTH,
      show = { "field" },
      collapsible = true,
      collapsed = not nav_open,
      on_fold = function(folded) nav_open = not folded end,
      items = items,
    })
    return
  end
  if last_on_sphere == "nav" then
    close_window()
    last_on_sphere = nil
  end
  local known_now = ffxu.primers.known()
  if known_now then sync_menu(known_now) end
  if not pinned and not on_sphere then
    close_window()
    return
  end
  local list = ffxu.primers.list()
  local known = known_now
  if not list or not known then
    close_window()
    return
  end
  local cheats_ok = ffxu.cheats.allowed() == true
  local names = names_stamp()
  if not force and window_open and known == last_known and scanning == last_scanning and cheats_ok == last_cheats
    and pinned == last_pinned and on_sphere == last_on_sphere and result == last_result and open_region == last_open
    and names == last_names then
    return
  end
  last_known, last_scanning, last_cheats, last_pinned, last_on_sphere = known, scanning, cheats_ok, pinned, on_sphere
  last_result, last_open, last_names = result, open_region, names
  window_open = true

  local missing, missing_count = {}, 0
  for i = 1, 26 do
    if not list[i].known then
      missing_count = missing_count + 1
      missing[missing_count] = i
    end
  end

  local items = {}
  local function line(text, id, color, size)
    local item = { "text", text, id = id }
    if color then item.color = color end
    if size then item.size = size end
    items[#items + 1] = item
  end
  local function numerals(nums, from, to)
    local parts = {}
    for i = from, to do parts[#parts + 1] = list[nums[i]].numeral end
    return table.concat(parts, ", ")
  end

  if missing_count == 0 then
    line("All 26 primers known.", "status", "good")
  else
    local at = 1
    while at <= missing_count do
      local to = math.min(at + LINE - 1, missing_count)
      line((at == 1 and "Missing: " or "") .. numerals(missing, at, to), "missing" .. at)
      at = to + 1
    end
  end

  -- one row a save that holds a missing primer, the save holding the most first (FFXU ranks them: one pass over the
  -- saves on its side, so the scan's size does not count against this mod's time)
  local missing_mask = 0
  for i = 1, missing_count do missing_mask = missing_mask + 2 ^ (missing[i] - 1) end
  local gain = 0
  local shown = {}
  if result and not result.error then
    for i = 1, missing_count do
      if #result.holders[missing[i]] > 0 then gain = gain + 1 end
    end
    if gain > 0 then
      if held_for ~= result or held_mask ~= missing_mask then
        held, held_for, held_mask = ffxu.primers.holding(missing_mask, MOST_ROWS), result, missing_mask
      end
      if held then shown = held.rows end
    end
  end

  local rows = {}
  for i = 1, #shown do
    rows[i] = string.format("%s (%d)", shown[i].name, shown[i].count)
  end
  if held and gain > 0 and held.total > #shown then
    rows[#rows + 1] = string.format("... %d more saves", held.total - #shown)
  end
  if selected < 1 or selected > #rows then selected = 1 end

  local function hint_lines()
    local row = shown[selected]
    if not row then return { "Every save that holds a primer you are missing is listed here, most first." } end
    local nums = {}
    for n = 1, 26 do
      if math.floor(row.mask / 2 ^ (n - 1)) % 2 == 1 then nums[#nums + 1] = n end
    end
    local lines, at = {}, 1
    local prefix = row.name .. " holds Primer "
    while at <= #nums do
      local to = math.min(at + LINE - 1, #nums)
      local text = numerals(nums, at, to)
      lines[#lines + 1] = prefix == "" and text or prefix .. text
      prefix = ""
      at = to + 1
    end
    return lines
  end

  items[#items + 1] = { "space", 4 }
  if scanning then
    line("Scanning every save…", "scanstate", "muted")
  elseif not result then
    line("Your saves were not scanned yet.", "scanstate", "muted")
  elseif result.error then
    line("The scan failed: " .. string.sub(tostring(result.error), 1, 90), "scanstate", "gold")
  elseif missing_count == 0 then
    -- every primer is known: nothing to look for
  elseif gain == 0 then
    line("No scanned save holds a primer you are missing.", "scanstate", "muted")
  else
    items[#items + 1] = {
      "list",
      rows,
      id = "saves",
      selected = selected,
      on_select = function(i)
        if i ~= selected then
          selected = i
          draw(true)
        end
      end,
    }
    items[#items + 1] = { "space", 4 }
    for i, l in ipairs(hint_lines()) do line(l, "held" .. i, nil, 13) end
  end

  if not scanning then
    items[#items + 1] = { "space", 4 }
    items[#items + 1] = {
      "button",
      result and "Scan all my saves again" or "Scan all my saves",
      id = "scan",
      on_click = start_scan,
    }
  end
  if result and not result.error and gain > 0 then
    items[#items + 1] = {
      "button",
      string.format("Learn all primers from my saves (%d)", gain),
      id = "learn-saves",
      color = "gold",
      on_click = function()
        learn("scanned")
      end,
    }
  end
  if missing_count > 0 then
    items[#items + 1] = {
      "button",
      string.format("Learn all 26 (%d left)", missing_count),
      id = "learn-all",
      color = "accent",
      on_click = function()
        learn("all")
      end,
    }
  end
  items[#items + 1] = { "space", 6 }
  guide_items(items, known, MAIN_REGIONS)
  items[#items + 1] = { "space", 4 }
  if pinned and not on_sphere then
    items[#items + 1] = {
      "button",
      "Close window",
      id = "close-win",
      on_click = function()
        pinned = false
        draw(true)
      end,
    }
  end
  if not cheats_ok then
    line("Allow cheat mods in Settings › Mods to learn.", "cheatnote", "muted", 12)
  end

  ffxu.ui.window(WINDOW_ID, {
    title = string.format("Al Bhed Primers (%d/26)", 26 - missing_count),
    anchor = "top_right",
    area = "safe",
    x = 0,
    y = 76,
    width = 376,
    show = { "field", "sphere" },
    items = items,
  })
end

-- ---- Esc › Mods menu -----------------------------------------------------------------------

ffxu.menu.section("primer-helper", "Primer Helper", {
  collapsed = false,
  description = "The Al Bhed primers known and missing, and which of your saves holds each.",
})
ffxu.menu.section("primer-guide", "Primer Guide", {
  collapsed = true,
  description = "Where each missing primer is, by region. Pick a region to open it in the Primer Helper window.",
})
ffxu.menu.section("primer-learn", "Learn Primers (Cheat)", {
  collapsed = false,
  description = "Learn Al Bhed primers the way picking them up does (requires Allow cheat mods).",
})

ffxu.menu.action("toggle-window", "Show / Hide Primer Helper window", function()
  pinned = not pinned
  draw(true)
end, {
  section = "primer-helper",
  description = "Show or hide the primer window outside the compilation sphere's own screen.",
})

ffxu.menu.action("toggle-nav", "Open / fold the window on the airship screen", function()
  nav_open = not nav_open
  draw(true)
end, {
  section = "primer-guide",
  description = "On the airship's destination screen the window starts folded to its title; this opens or folds it.",
})

ffxu.menu.action("scan-saves", "Scan all my saves for primers", function()
  start_scan()
end, {
  section = "primer-helper",
  description = "Read the primers in every save; nothing is written.",
})

ffxu.menu.action("learn-saves", "Learn all primers from my saves", function()
  learn("scanned")
end, {
  section = "primer-learn",
  description = "Learn every primer any of your saves holds (scan first).",
})

ffxu.menu.action("learn-all", "Learn all 26 primers", function()
  learn("all")
end, {
  section = "primer-learn",
  description = "Learn Primer I to XXVI.",
})

-- ---- Events: the window is redrawn only when something changed --------------------------------------------

ffxu.on("primers_scanned", function()
  scanning = false
  result = ffxu.primers.last()
  selected = 1
  if result then
    -- one line in Esc › Mods › Logs a scan (B396)
    ffxu.log(string.format("scanned %d saves in %d ms", result.scanned, result.milliseconds))
  end
  draw(true)
end)

ffxu.on("primers_changed", function()
  draw(false)
end)

ffxu.on("menu_close", function()
  draw(false)
end)

ffxu.on("map_loaded", function()
  draw(false)
end)

draw(true)
