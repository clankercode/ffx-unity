-- Grant AP & Spheres (FFXU's own Lua mod, API 35): organized collapsible sections and inline button rows in Esc › Mods
-- to grant AP (+100, +1,000, or +1 S.Lv) to the party or any individual character, and to grant x1 or x99 of every
-- sphere item in the game's kernel item table (30 of them: the activation, magic and skill, key and level, stat, and
-- travel spheres).
-- The mod carries IDs, never names. The name on each sphere's buttons, row and description is the game's own text in
-- the player's language, read at run time with ffxu.data.item_name: the lookup the toast of each grant uses. Before a
-- game is loaded (or when the game has no name for an item) a button shows a neutral fallback with the item's ID
-- ("item 0x2046") and the section's description says so; the rows are registered again, with the names, when a map
-- loads or a menu opens and the names differ. An English name loses its " Sphere" suffix on a button (Power, Mana,
-- ...); every other language shows the game's whole name. A row is split by the width of its label too, so no
-- language reads a cut one (English rows hold up to four spheres; a language with longer names gets shorter rows).
-- The sphere list below is the kernel item table's spheres (grant ID = 0x2000 + kernel item index, contiguous
-- 0x2046..0x2063). The mod does not scan the table in Lua: a measured scan is about 2.9 ms per record over 112
-- records, three times the mod's load budget. The list is pinned instead by the native test
-- cheats::grant_ap_sphere_list_matches_the_kernel, which reads this file for the IDs and fails on any wrong, stale or
-- missing one.
-- FFXU applies every grant on the game thread at the frame boundary through the game's own MsSaveAddAP /
-- MsSaveItemUse, and shows one toast and one log line per grant. Refused, with the reason, in battle, with a game
-- menu or the sphere grid open, during a room change, while saving, and while Settings › Mods › "Allow cheat mods"
-- is off (while cheats are off the host keeps this mod's sections collapsed and greyed and offers none of their rows:
-- each one is declared with cheats = true, mod API 26; ffxu.data.item_name is mod API 29). The party status
-- window (section 6) is mod API 35.

local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local AMOUNTS = {
  { id = "100",  amount = 100,    label = "+100 AP",   desc = "100 AP" },
  { id = "1000", amount = 1000,   label = "+1,000 AP", desc = "1,000 AP" },
  { id = "next", amount = "next", label = "+1 S.Lv",   desc = "AP for the next S.Lv" },
}

-- Every sphere item of the kernel item table, in table order (grant ID = 0x2000 + the kernel item table index).
-- IDs only: the names come from the game (sphere_names below). Pinned by cheats::grant_ap_sphere_list_matches_the_kernel.
local SPHERE_IDS = {
  0x2046, 0x2047, 0x2048, 0x2049, 0x204a, 0x204b, 0x204c, 0x204d, 0x204e, 0x204f,
  0x2050, 0x2051, 0x2052, 0x2053, 0x2054, 0x2055, 0x2056, 0x2057, 0x2058, 0x2059,
  0x205a, 0x205b, 0x205c, 0x205d, 0x205e, 0x205f, 0x2060, 0x2061, 0x2062, 0x2063,
}

-- the four basic activation spheres the "All 4 ×99" button grants at once
local BASIC_ALL4 = { 0x2046, 0x2047, 0x2048, 0x2049 }

-- grant one sphere item by its grant ID, or a list of IDs, at the amount (1 or 99); the host's cheat gate refuses,
-- with a toast, while "Allow cheat mods" is off
local function grant_item_id(items, amount)
  if ffxu.state.battle then
    -- FFXU cuts a toast to the pickup feed's one row, the reason ahead of the mod's name: this shows whole, with the
    -- name cut ("Grant AP &…: not in battle")
    ffxu.ui.toast("Grant AP & Spheres: not in battle")
    return
  end
  ffxu.cheats.grant_item(items, amount)
end

local function grant_ap(who, amount)
  if ffxu.state.battle then
    -- FFXU cuts a toast to the pickup feed's one row, the reason ahead of the mod's name: this shows whole, with the
    -- name cut ("Grant AP &…: not in battle (results pay AP)")
    ffxu.ui.toast("Grant AP & Spheres: not in battle (results pay AP)")
    return
  end
  -- ffxu.cheats refuses (false, reason) with cheat mods off; it shows the toast itself
  ffxu.cheats.grant_ap(who, amount)
end

-- the members' names as the save has them (renamed characters keep their names); the defaults before a save loads
local function read_member_names()
  local out = {}
  for i = 0, 6 do out[i] = NAMES[i] end
  local ok, members = pcall(ffxu.cheats.members)
  if ok and members then
    for _, m in ipairs(members) do
      if m.index >= 0 and m.index <= 6 and m.name and m.name ~= "" then
        out[m.index] = m.name
      end
    end
  end
  return out
end

-- the game's name of every sphere, keyed by ID, and how many of them the game did not give (no game loaded yet, or
-- no such item): those get a neutral fallback that says the item's ID
local function sphere_names()
  local names, missing = {}, 0
  for _, id in ipairs(SPHERE_IDS) do
    local name = ffxu.data.item_name(id)
    if type(name) == "string" and name ~= "" then
      names[id] = name
    else
      names[id] = string.format("item 0x%04x", id)
      missing = missing + 1
    end
  end
  return names, missing
end

-- a button's label: the game's name (an English one without its " Sphere" suffix). The host cuts a label at 32
-- characters; the native test checks that no language's name needs it
local function sphere_label(name)
  return (name:gsub("%s*Sphere$", ""))
end

-- one button pair (x1 / x99) for one sphere
local function sphere_buttons(id, name)
  local label = sphere_label(name)
  return {
    {
      id = "x1-" .. id,
      label = label .. " ×1",
      fn = function() grant_item_id(id, 1) end,
      description = "Add 1 " .. name .. " to the inventory.",
    },
    {
      id = "x99-" .. id,
      label = label .. " ×99",
      fn = function() grant_item_id(id, 99) end,
      description = "Add 99 " .. name .. " to the inventory (capped at 99 each).",
    },
  }
end

-- Sphere groups (lane B415). Each: section id/label, its spheres (kernel IDs, in table order), and the most
-- spheres one row holds (x2 buttons per sphere; the host takes at most 8 buttons a row). A row also keeps its
-- label within ROW_LABEL_MAX characters (sphere_rows below).
local GROUPS = {
  { id = "basic",  label = "Basic Spheres",         per_row = 4, items = { 0x2046, 0x2047, 0x2048, 0x2049 } },
  { id = "magic",  label = "Magic & Skill Spheres", per_row = 4, items = { 0x204d, 0x204e, 0x204f, 0x2050 } },
  { id = "key",    label = "Key & Level Spheres",   per_row = 3,
    items = { 0x204b, 0x204c, 0x2051, 0x2052, 0x2053, 0x2054 } },
  { id = "stat",   label = "Stat Spheres",          per_row = 4,
    items = { 0x2055, 0x2056, 0x2057, 0x2058, 0x2059, 0x205a, 0x205b, 0x205c, 0x205d, 0x205e, 0x204a } },
  { id = "travel", label = "Travel Spheres",        per_row = 4, items = { 0x205f, 0x2060, 0x2061, 0x2062, 0x2063 } },
}

-- "A, B, C and D"
local function list_names(names, ids)
  local out = {}
  for i, id in ipairs(ids) do out[i] = names[id] end
  return table.concat(out, ", ", 1, #out - 1) .. " and " .. out[#out]
end

-- A row's label joins its spheres' labels with " · ", and the host cuts a label at ROW_LABEL_MAX characters
-- (ModHost.ActionLabelLength; the EditMode tests and the native pin hold the two equal). So a row holds at most
-- g.per_row spheres, and only as many as fit that width once the game has named them: English keeps four to a
-- row, a language with longer names (French) gets shorter ones. A name too long for a row of its own stays whole
-- here and is the one label the host cuts.
local ROW_LABEL_MAX = 64   -- ModHost.ActionLabelLength
local ROW_LABEL_SEP = " · "

-- one group's spheres, in table order, split into rows: at most per_row spheres, and a label no longer than
-- ROW_LABEL_MAX characters (#s counts as the host does: one unit per UTF-16 code unit)
local function sphere_rows(g, labels)
  local rows, row, width = {}, {}, 0
  for _, id in ipairs(g.items) do
    local added = #labels[id]
    if row[1] ~= nil then added = added + #ROW_LABEL_SEP end
    if #row >= g.per_row or width + added > ROW_LABEL_MAX then
      rows[#rows + 1] = row
      row, width, added = {}, 0, #labels[id]
    end
    row[#row + 1] = id
    width = width + added
  end
  if row[1] ~= nil then rows[#rows + 1] = row end
  return rows
end

-- how many rows each group had the last time its rows were registered: a later registration with fewer (the
-- game's language changed to one with shorter names) removes the rest, or they would stay with stale labels
local row_counts = {}

local function register_sphere_groups(names, missing)
  local unnamed = missing > 0 and " The game's names are not available yet, so some buttons show item IDs." or ""
  for _, g in ipairs(GROUPS) do
    ffxu.menu.section("sph-" .. g.id, g.label, {
      collapsed = true,
      cheats = true,
      description = "Grant x1 or x99 of each " .. g.label:lower():gsub("spheres$", "sphere") .. " to the inventory."
        .. unnamed,
    })
    local labels = {}
    for _, id in ipairs(g.items) do labels[id] = sphere_label(names[id]) end
    local rows = sphere_rows(g, labels)
    for row_no, row in ipairs(rows) do
      local buttons, on_row = {}, {}
      for k, id in ipairs(row) do
        on_row[k] = labels[id]
        local pair = sphere_buttons(id, names[id])
        buttons[#buttons + 1] = pair[1]
        buttons[#buttons + 1] = pair[2]
      end
      ffxu.menu.row("sph-" .. g.id .. "-row" .. row_no, table.concat(on_row, ROW_LABEL_SEP), buttons, {
        section = "sph-" .. g.id,
        description = "Grant x1 or x99 of each sphere on this row.",
      })
    end
    for row_no = #rows + 1, row_counts[g.id] or #rows do ffxu.menu.remove("sph-" .. g.id .. "-row" .. row_no) end
    row_counts[g.id] = #rows
    -- keep the classic "All 4 ×99": one button that adds 99 of each of BASIC_ALL4 at once
    if g.id == "basic" then
      ffxu.menu.row("sph-basic-all4", "All 4 ×99", {
        {
          id = "all4",
          label = "All 4 ×99",
          fn = function() grant_item_id(BASIC_ALL4, 99) end,
          description = "Add 99 " .. list_names(names, BASIC_ALL4) .. " to the inventory.",
        },
      }, {
        section = "sph-basic",
        description = "Add 99 of all four basic activation spheres at once.",
      })
    end
  end
end

-- registers the sphere rows again when the game's names differ from the ones shown (a game that loaded after the
-- mod did, or the player switching the game's language). One lookup per sphere; nothing happens while the names
-- are the same, and nothing here runs per frame.
local shown = nil
local function refresh_sphere_groups()
  local names, missing = sphere_names()
  if shown ~= nil then
    local same = missing == shown.missing
    for _, id in ipairs(SPHERE_IDS) do if names[id] ~= shown.names[id] then same = false end end
    if same then return false end
  end
  shown = { names = names, missing = missing }
  register_sphere_groups(names, missing)
  return true
end

-- 1. Collapsible sections
ffxu.menu.section("party-ap", "Party AP", {
  collapsed = false,
  cheats = true,
  description = "Grant AP or a sphere level to every party member who has joined.",
})
ffxu.menu.section("members", "Party Members", {
  collapsed = true,
  cheats = true,
  description = "Expand to grant AP or a sphere level to an individual party member.",
})

-- 2. Party AP button row
local party_buttons = {}
for i, a in ipairs(AMOUNTS) do
  party_buttons[i] = {
    id = a.id,
    label = a.label,
    fn = function() grant_ap("all", a.amount) end,
    description = "Every party member who has joined gets " .. a.desc .. ".",
  }
end
ffxu.menu.row("party-ap-row", "Party", party_buttons, {
  section = "party-ap",
  description = "Grant AP to every joined party member.",
})

-- 3. Individual party member rows (collapsed by default)
local shown_names = {}
local function register_member_rows(names)
  for index = 0, 6 do
    local name = names[index]
    if shown_names[index] ~= name then
      shown_names[index] = name
      local buttons = {}
      for i, a in ipairs(AMOUNTS) do
        buttons[i] = {
          id = a.id,
          label = a.label,
          fn = function() grant_ap(index, a.amount) end,
          description = name .. " gets " .. a.desc .. ".",
        }
      end
      ffxu.menu.row("member-" .. index, name, buttons, {
        section = "members",
        description = "Grant AP to " .. name .. ".",
      })
    end
  end
end

register_member_rows(read_member_names())

-- 4. The sphere groups, with the game's names
refresh_sphere_groups()

-- 5. Refresh when a map loads or a menu opens: member labels (renamed characters), and the sphere rows when the
-- game's names differ from the ones shown.
ffxu.on("map_loaded", function()
  register_member_rows(read_member_names())
  refresh_sphere_groups()
end)
ffxu.on("menu_opened", function()
  refresh_sphere_groups()
end)

-- 6. Party status window (mod API 35): a draggable window with a table of each party member's sphere levels (the ones to
-- spend now, and all ever gained) and the AP toward the next sphere level with its bar. The numbers are the game's own
-- party data, read each time through ffxu.party.progress (the mod keeps none of them), and the table is set again whenever
-- the party changes (ffxu.on("party_changed"): AP granted here, or won in a battle). A checkbox row on this mod's page
-- shows and hides the window; its [x] closes it, and where the player dragged it is where it reopens.
local WINDOW = "party"
local window_open = false

-- the table's columns: the name, then numbers to the right
local COLUMNS = {
  "Member",
  { label = "S.Lv", align = "right" },
  { label = "S.Lv total", align = "right" },
  { label = "AP to next S.Lv", align = "right" },
}

-- 1000 as "1,000"
local function commas(n)
  local s = string.format("%d", n)
  local sign = ""
  if s:sub(1, 1) == "-" then sign, s = "-", s:sub(2) end
  return sign .. s:reverse():gsub("(%d%d%d)(%d)", "%1,%2"):reverse()
end

-- one row a party member, from the game's party data: the sphere levels to spend (gold when there is one), all the
-- sphere levels ever gained, and the AP toward the next sphere level with its bar ("MAX" at the last one). A member who
-- has not joined yet is muted.
local function party_rows()
  local progress = ffxu.party.progress()
  if not progress then return { { "No game is loaded yet", "", "", "" } } end
  local rows = {}
  for _, m in ipairs(progress) do
    local ap = "MAX"
    if m.ap_next > 0 and m.slv < 99 then
      ap = { text = commas(m.ap) .. " / " .. commas(m.ap_next), bar = m.ap / m.ap_next }
    end
    rows[#rows + 1] = {
      m.name,
      m.slv > 0 and { text = string.format("%d", m.slv), color = "gold" } or m.slv,
      m.slv_total,
      ap,
      muted = not m.joined,
    }
  end
  return rows
end

local register_toggle

local function show_window()
  ffxu.ui.window(WINDOW, {
    title = "Party Status",
    anchor = "top_right",
    show = { "field", "battle", "pc_menu" },
    draggable = true,
    closable = true,
    remember = true,
    width = 330,
    on_close = function()
      window_open = false
      register_toggle()
    end,
    items = {
      { "table", COLUMNS, party_rows(), id = "party", size = 13 },
    },
  })
  window_open = true
end

local function set_window(on)
  if on == window_open then return end
  if on then
    show_window()
  else
    ffxu.ui.close(WINDOW)
    window_open = false
  end
  register_toggle()
end

register_toggle = function()
  ffxu.menu.toggle("status-window", "Show party status window", function()
    set_window(not window_open)
    return window_open
  end, {
    description = "A window with each member's sphere levels and AP toward the next one. Drag it where you want it.",
    checked = window_open,
  })
end
register_toggle()

ffxu.on("party_changed", function()
  if window_open then ffxu.ui.set(WINDOW, "party", party_rows()) end
end)
