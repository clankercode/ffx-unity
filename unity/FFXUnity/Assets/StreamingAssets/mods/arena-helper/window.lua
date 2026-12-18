-- The Arena window (FFXU's Arena helper, API 52): in the field, a resizable draggable window over the
-- monster arena, one tab per view.
--
--   Regions   the thirteen Area Conquest areas (2..14): each card is the area's name with its
--             done/total count (the completion rule, ffxu.area_completion: fiends at the arena's
--             max over the fiends it has — a region is done only when every fiend has 10/10) and,
--             while some of its fiends were never met, "N unknown" under it (counted apart: an
--             unknown fiend is not done, and never changes the count). The region the room lies in
--             sorts first and is marked,
--             and until the player picks a card in this visit it is also picked and unfolded, so
--             the room's fiends are there with no click (lane B535; the pick follows the room).
--             An area whose every fiend is still unknown carries a "0" flag; an area whose every
--             fiend is at the max is dimmed. Picking a card lists that area's fiends with captures/arena-max
--             (full at the max dimmed); picking it again folds the list away (the pick stays marked).
--   Species   the Species Conquest fights (the arena list's area-101 rows): the game names these by
--             their fiends' monster names, each card with its win flag (a created fiend's capture byte
--             is a 0/1 unlock; won fights dim, un-won ones carry a "0" flag). The species categories
--             themselves are pictures in the game — no text name for them exists in its data — so the
--             fights are the rows shown. Fight cards are leaves: a pick marks, nothing unfolds.
--   Creations the arena's own three groups (areas 100..102): the fights won over the fights of the
--             group (the same count: a created fiend's 0/1 flag counts by the same rule and is
--             never unknown), under structural English titles that mirror the game's picture
--             labels (the keeper screens do not name these). Picking one lists the group's fights
--             with their win flags.
--
-- Names come from the game's own keeper screens (ffxu.state.arena.area_names, API 50) and the arena
-- list's fiend names (ffxu.state.arena.names) in the player's language; the three areas whose grid
-- cells open no keeper screen (11, 13, 14) are named by the game's own room census (lane B537), the
-- three creations groups keep structural FFXU labels, and
-- nothing is copied from the game into this mod. A fiend whose name has not been read yet ("" in
-- ffxu.state.arena.names) falls back to "row N": N is its 1-based row in the arena list, the index into
-- that table (docs/modding.md, ffxu.state.arena.names). API 41's region list makes its own fallback, the
-- fiend's number ("m123"): the two lists do not word an unread name the same way.
--
-- The window is event-driven (arena_region_changed, captures_changed) plus one draw as the mod loads
-- or the setting turns on: no update or frame handler, no per-update work. Its [x] turns the
-- "Arena window" setting off (close_setting): Settings > Mods turns it on again. Resizable: the lower
-- right grip drags the size, and the place and size come back where they were left (remember, API 50);
-- the minimum (200x260) keeps every tab at three full card rows (200 tall fit only
-- two of the runtime-rendered rows; the editor measured finer — the live runs set the rule). A card that
-- carries an "N unknown" line is taller (lane B537): while any does, the minimum is 200x320, so the three
-- rows still fit. The cards list has no height of its own: the runtime gives it the room the window leaves
-- under the tabs at every size and it scrolls inside that (lane B537), three whole rows kept even with a
-- region's fiends unfolded under it.

local ID = "arena"
local TITLE = "Monster Arena"

local shown = ffxu.settings.window == true

-- This load's view: the open tab, the picked card (an area id, a creations group id or a fight row;
-- 0 = none picked) and whether the picked card's fiend list is unfolded.
local tab = "regions"
local sel = 0
local open = false
-- Lane B535: until the player picks a card in this visit, the Regions tab opens with the current
-- room's region picked and unfolded (its fiends and capture counts zero clicks away — the room's
-- fiend list was the old capture-helper Region window's job), and the pick follows the room when
-- it changes. Any card pick ends the following for this visit; closing and reopening the window
-- (its setting off and on again) starts following anew.
local follow = true
-- What the window shows now (the diff key): nil while it is closed.
local drawn

local AREAS = { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 } -- the Area Conquest regions
local CREATIONS = { 100, 101, 102 }                          -- the arena's own groups
local SPECIES_AREA = 101 -- the Species Conquest fights' area in the arena list
-- The creations groups' titles: structural English mirrors of the game's picture labels (the keeper
-- screens do not name these; the game renders them as pictures).
local CREATION_TITLES = { "Original Fiends", "Species Conquest", "Area Conquest" }

local function hide()
  if drawn then ffxu.ui.close(ID) drawn = nil end
end

-- An area's label: the game's own name (keeper screens, or the room census) where it has one, else
-- FFXU's structural name.
local function area_label(s, area)
  local names = s.arena.area_names
  local n = names and names[area]
  if n ~= nil and n ~= "" then return n end
  return "Area " .. area
end

-- A creations group's structural title, or nil when the id is not one of the three groups.
local function creation_title(group)
  for i, area in ipairs(CREATIONS) do
    if area == group then return CREATION_TITLES[i] end
  end
  return nil
end

-- The fiends of one region (rows whose area matches), with captures/arena-max.
local function area_fiend_rows(s, area)
  local arena, rows = s.arena, {}
  for r = 1, #arena.areas do
    if arena.areas[r] == area then
      local n = arena.captures[r] or 0
      local full = arena.max > 0 and n >= arena.max
      local name = arena.names[r]
      if name == nil or name == "" then name = "row " .. r end
      rows[#rows + 1] = { "row", name, n .. "/" .. arena.max, id = "fiend" .. r, color = full and "muted" or nil }
    end
  end
  return rows
end

-- The fights of one of the arena's own groups (areas 100..102): the created fiends, each with its win
-- flag (the capture byte of a created fiend is a 0/1 unlock, not a capture count).
local function created_fight_rows(s, area)
  local arena, rows = s.arena, {}
  for r = 1, #arena.areas do
    if arena.areas[r] == area then
      local name = arena.names[r]
      if name == nil or name == "" then name = "row " .. r end
      local won = (arena.captures[r] or 0) >= 1
      rows[#rows + 1] = { "row", name, won and "won" or "—", id = "fiend" .. r, color = won and "muted" or nil }
    end
  end
  return rows
end

-- One group card: the count as its badge, dimmed once everything is done. `unknown` (fiends never
-- met) is given for completion-counted rows only: it shows as "N unknown" under the badge and makes
-- the "0" flag mean that every fiend is still unknown; rows counted by win flags (no unknown) flag "0"
-- while none is won.
local function group_row(done, total, title, unknown)
  local row = { badge = done .. "/" .. total, title = title }
  if unknown and unknown > 0 then row.sub = unknown .. " unknown" end
  local nothing = unknown ~= nil and unknown >= total or unknown == nil and done == 0
  if total > 0 and nothing then row.mark, row.mark_color = "0", "gold" end
  if total > 0 and done >= total then row.muted = true end
  return row
end

-- The Regions tab: the thirteen areas, the room's region first and marked. Returns the cards and the
-- area ids in display order (the picked card indexes into it).
local function region_cards(s)
  local rows, order = {}, {}
  for _, area in ipairs(AREAS) do
    local done, total, unknown = ffxu.area_completion(area)
    rows[#rows + 1] = group_row(done, total, area_label(s, area), unknown)
    order[#order + 1] = area
  end
  local r = s.arena_region
  if r ~= nil and r.known then
    for i = 2, #order do
      if order[i] == r.area then
        rows[1], rows[i] = rows[i], rows[1]
        order[1], order[i] = order[i], order[1]
        break
      end
    end
    if order[1] == r.area then rows[1].highlight = true end
  end
  return rows, order
end

-- The Species tab: the Species Conquest fights themselves (the arena list's area-101 rows), each
-- titled by its fiend's monster name with its win flag as the badge. The species categories the
-- game's own menu shows as pictures have no text names anywhere in its data, so the fights — the
-- conquests the game itself names — are the rows shown.
local function species_cards(s)
  local arena, rows, order = s.arena, {}, {}
  for r = 1, #arena.areas do
    if arena.areas[r] == SPECIES_AREA then
      local name = arena.names[r]
      if name == nil or name == "" then name = "row " .. r end
      local won = (arena.captures[r] or 0) >= 1
      rows[#rows + 1] = group_row(won and 1 or 0, 1, name)
      order[#order + 1] = r
    end
  end
  return rows, order
end

-- The Creations tab: the arena's own three groups under their structural titles, won/total by the
-- same rule as Regions (a created fiend's flag is 0/1, so nothing here is unknown).
local function creation_cards(s)
  local rows, order = {}, {}
  for i, area in ipairs(CREATIONS) do
    local done, total = ffxu.area_completion(area)
    rows[#rows + 1] = group_row(done, total, CREATION_TITLES[i])
    order[#order + 1] = area
  end
  return rows, order
end

local function draw()
  local s = ffxu.state
  if not shown or not s.arena.known then hide() return end

  -- Lane B535: while following, the Regions tab's pick is the room's region, unfolded; a known
  -- room with no region (a town) picks nothing. Other tabs keep their own picks untouched.
  -- A room whose region is still unread picks nothing either (review): after a room change the
  -- previous room's region must not stay claimed as "here" while the new room's read is in flight.
  if follow and tab == "regions" then
    local r = s.arena_region
    if r ~= nil and r.known and r.area > 0 then sel, open = r.area, true
    else sel, open = 0, false end
  end

  local cards, order
  if tab == "species" then
    cards, order = species_cards(s)
  elseif tab == "creations" then
    cards, order = creation_cards(s)
  else
    cards, order = region_cards(s)
  end

  -- the picked card's index in the shown order (0 = none, or the pick belongs to another tab's list)
  local picked = 0
  for i, id in ipairs(order) do if id == sel then picked = i break end end

  -- The cards list has no cap and no height (lane B537; it stood at a cap of 90, or three rows, whatever the
  -- window's size, the panel empty under it): the runtime gives it the room the window leaves under the tabs,
  -- at every size, and the fiends a pick unfolds under it (lane B535) may take most of the first screen but
  -- never the room of three cards. A card with an "N unknown" line is about half as tall again: while any
  -- card carries one the window's minimum is taller, so three whole rows fit at that size too.
  local taller = false
  for _, c in ipairs(cards) do if c.sub then taller = true break end end
  local unfolded = picked > 0 and open and tab ~= "species"

  local items = {
    { "tabs", {
      { id = "regions", label = "Regions", active = tab == "regions" },
      { id = "species", label = "Species", active = tab == "species" },
      { id = "creations", label = "Creations", active = tab == "creations" },
    }, id = "tabs", on_click = function(tid) tab = tid sel = 0 draw() end },
    { "cards", cards, id = "list", selected = picked,
      on_select = function(idx)
        local id = order[idx]
        if id == nil then return end
        -- A Species fight pick is a leaf of that tab, not a Regions pick: it does not end the
        -- room following (review). Any other card pick does (lane B535).
        if tab == "regions" or tab == "creations" then follow = false end
        if tab == "species" then sel = id draw() return end -- fight cards are leaves
        if id == sel then open = not open else sel = id open = true end
        draw()
      end },
  }

  -- the picked group's fiends, under a heading naming the group (unfolded by the pick); fight cards
  -- on the Species tab are leaves and never open a list
  if unfolded then
    local group = order[picked]
    local list = (creation_title(group) ~= nil) and created_fight_rows(s, group) or area_fiend_rows(s, group)
    local title = creation_title(group) or area_label(s, group)
    items[#items + 1] = { "text", title .. " — " .. #list .. " fiends", size = 13, color = "muted" }
    for _, row in ipairs(list) do items[#items + 1] = row end
  end

  -- the diff key: the tab, the pick, the fold, and everything the items show; identical shows nothing new
  local key = tab .. ";" .. sel .. ";" .. (open and "1" or "0") .. ";" .. #items
  for i, it in ipairs(items) do
    if it[1] == "row" then
      key = key .. ";" .. it[2] .. "=" .. it[3] .. (it.color and "~" or "")
    elseif it[1] == "cards" then
      for _, c in ipairs(it[2]) do
        key = key .. ";" .. c.title .. ":" .. (c.badge or "") .. (c.sub or "") .. (c.highlight and "!" or "")
              .. (c.muted and "~" or "") .. (c.mark or "")
      end
    elseif it[1] == "text" then
      key = key .. ";" .. it[2]
    end
  end
  if key == drawn then return end
  drawn = key

  ffxu.ui.window(ID, {
    title = TITLE, anchor = "top_right", y = 56, width = 260, height = 420,
    show = "field", avoid_hud = true,
    draggable = true, remember = true, closable = true, collapsible = true,
    -- the minimum keeps three card rows: 260 for plain cards, 320 while any carries an "N unknown" line
    resizable = true, min_width = 200, min_height = taller and 320 or 260, max_width = 520,
    close_setting = "window", -- the [x] turns "Arena window" (main.lua's setting) off
    on_close = function() drawn = nil end,
    items = items,
  })
end

-- The setting ("Arena window", in main.lua) turning on or off. Turning it on starts a new visit:
-- the Regions tab follows the room again (lane B535), so a pick from an earlier visit does not stick.
local function set(value)
  shown = value == true
  if shown then follow = true end
  draw()
end

ffxu.on("arena_region_changed", draw)
ffxu.on("captures_changed", draw)

draw()

return set
