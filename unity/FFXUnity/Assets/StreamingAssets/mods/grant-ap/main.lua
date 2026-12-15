-- Grant AP & Spheres (FFXU's own Lua mod, API 16): organized collapsible sections and inline button rows in Esc › Mods
-- to grant AP (+100, +1,000, or +1 S.Lv) to the party or any individual character, and to grant x1 or x99 of every
-- sphere item in the game's kernel item table (Power, Mana, Speed, Ability, Fortune, Attribute, Special, Skill, Wht/Blk
-- Magic, Master, Lv. 1-4 Key, the ten stat-boost spheres, and the travel spheres Clear, Return, Friend, Teleport, Warp).
-- The sphere list below is the kernel item table's spheres (grant ID = 0x2000 + kernel item index, contiguous
-- 0x2046..0x2063). Its names are the kernel's English ones, written out here for the button labels only: the mod does
-- not read the game's text at run time, so in another language the buttons still say Power, Mana, ... while the toast
-- and log line of each grant name the sphere in the game's own text. The mod does not scan the table in Lua: a
-- measured scan is about 2.9 ms per
-- record over 112 records — three times the mod's load budget — so the list is pinned instead by the native test
-- cheats::grant_ap_sphere_list_matches_the_kernel, which reads the kernel item table and fails on any wrong or stale
-- ID. FFXU applies every grant on the game thread at the frame boundary through the game's own MsSaveAddAP /
-- MsSaveItemUse, and shows one toast and one log line per grant. Refused, with the reason, in battle, with a game
-- menu or the sphere grid open, during a room change, while saving, and while Settings › Mods › "Allow cheat mods"
-- is off (while cheats are off the host also draws this mod's sections collapsed and greyed: each one is declared
-- with cheats = true).

local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local AMOUNTS = {
  { id = "100",  amount = 100,    label = "+100 AP",   desc = "100 AP" },
  { id = "1000", amount = 1000,   label = "+1,000 AP", desc = "1,000 AP" },
  { id = "next", amount = "next", label = "+1 S.Lv",   desc = "AP for the next S.Lv" },
}

-- Every sphere item of the kernel item table, pinned by cheats::grant_ap_sphere_list_matches_the_kernel
-- (grant ID = 0x2000 + the kernel item table index; names in kernel table order).
local KNOWN_SPHERES = {
  { id = 0x2046, name = "Power Sphere" },
  { id = 0x2047, name = "Mana Sphere" },
  { id = 0x2048, name = "Speed Sphere" },
  { id = 0x2049, name = "Ability Sphere" },
  { id = 0x204a, name = "Fortune Sphere" },
  { id = 0x204b, name = "Attribute Sphere" },
  { id = 0x204c, name = "Special Sphere" },
  { id = 0x204d, name = "Skill Sphere" },
  { id = 0x204e, name = "Wht Magic Sphere" },
  { id = 0x204f, name = "Blk Magic Sphere" },
  { id = 0x2050, name = "Master Sphere" },
  { id = 0x2051, name = "Lv. 1 Key Sphere" },
  { id = 0x2052, name = "Lv. 2 Key Sphere" },
  { id = 0x2053, name = "Lv. 3 Key Sphere" },
  { id = 0x2054, name = "Lv. 4 Key Sphere" },
  { id = 0x2055, name = "HP Sphere" },
  { id = 0x2056, name = "MP Sphere" },
  { id = 0x2057, name = "Strength Sphere" },
  { id = 0x2058, name = "Defense Sphere" },
  { id = 0x2059, name = "Magic Sphere" },
  { id = 0x205a, name = "Magic Def Sphere" },
  { id = 0x205b, name = "Agility Sphere" },
  { id = 0x205c, name = "Evasion Sphere" },
  { id = 0x205d, name = "Accuracy Sphere" },
  { id = 0x205e, name = "Luck Sphere" },
  { id = 0x205f, name = "Clear Sphere" },
  { id = 0x2060, name = "Return Sphere" },
  { id = 0x2061, name = "Friend Sphere" },
  { id = 0x2062, name = "Teleport Sphere" },
  { id = 0x2063, name = "Warp Sphere" },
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

-- a button's label: the kernel's own name with its " Sphere" suffix dropped, shortened if it ever exceeds the
-- host's 32-character limit
local function sphere_label(name)
  local label = name:gsub("%s*Sphere$", "")
  if #label > 30 then label = label:sub(1, 30) end
  return label
end

-- one button pair (x1 / x99) for one sphere
local function sphere_buttons(s)
  local label = sphere_label(s.name)
  return {
    {
      id = "x1-" .. s.id,
      label = label .. " ×1",
      fn = function() grant_item_id(s.id, 1) end,
      description = "Add 1 " .. s.name .. " to the inventory.",
    },
    {
      id = "x99-" .. s.id,
      label = label .. " ×99",
      fn = function() grant_item_id(s.id, 99) end,
      description = "Add 99 " .. s.name .. " to the inventory (capped at 99 each).",
    },
  }
end

-- Sphere groups (lane B415). Each: section id/label, its spheres (kernel IDs, in table order), and how many
-- spheres one row holds (x2 buttons per sphere; the host takes at most 8 buttons a row).
local GROUPS = {
  { id = "basic", label = "Basic Spheres", per_row = 4,
    items = { KNOWN_SPHERES[1], KNOWN_SPHERES[2], KNOWN_SPHERES[3], KNOWN_SPHERES[4] } },
  { id = "magic", label = "Magic & Skill Spheres", per_row = 4,
    items = { KNOWN_SPHERES[8], KNOWN_SPHERES[9], KNOWN_SPHERES[10], KNOWN_SPHERES[11] } },
  { id = "key", label = "Key & Level Spheres", per_row = 3,
    items = { KNOWN_SPHERES[6], KNOWN_SPHERES[7], KNOWN_SPHERES[12], KNOWN_SPHERES[13], KNOWN_SPHERES[14], KNOWN_SPHERES[15] } },
  { id = "stat", label = "Stat Spheres", per_row = 4,
    items = { KNOWN_SPHERES[16], KNOWN_SPHERES[17], KNOWN_SPHERES[18], KNOWN_SPHERES[19], KNOWN_SPHERES[20],
      KNOWN_SPHERES[21], KNOWN_SPHERES[22], KNOWN_SPHERES[23], KNOWN_SPHERES[24], KNOWN_SPHERES[25], KNOWN_SPHERES[5] } },
  { id = "travel", label = "Travel Spheres", per_row = 4,
    items = { KNOWN_SPHERES[26], KNOWN_SPHERES[27], KNOWN_SPHERES[28], KNOWN_SPHERES[29], KNOWN_SPHERES[30] } },
}

local function register_sphere_groups()
  for _, g in ipairs(GROUPS) do
    ffxu.menu.section("sph-" .. g.id, g.label, {
      collapsed = true,
      cheats = true,
      description = "Grant x1 or x99 of each " .. g.label:lower():gsub("spheres$", "sphere") .. " to the inventory.",
    })
    local row_no = 0
    for start = 1, #g.items, g.per_row do
      row_no = row_no + 1
      local buttons, names = {}, {}
      for k = 0, g.per_row - 1 do
        local s = g.items[start + k]
        if s ~= nil then
          names[#names + 1] = sphere_label(s.name)
          local pair = sphere_buttons(s)
          buttons[#buttons + 1] = pair[1]
          buttons[#buttons + 1] = pair[2]
        end
      end
      ffxu.menu.row("sph-" .. g.id .. "-row" .. row_no, table.concat(names, " · "), buttons, {
        section = "sph-" .. g.id,
        description = "Grant x1 or x99 of each sphere on this row.",
      })
    end
    -- keep the classic "All 4 ×99": one button that adds 99 of Power, Mana, Speed and Ability Spheres at once
    if g.id == "basic" then
      ffxu.menu.row("sph-basic-all4", "All 4 ×99", {
        {
          id = "all4",
          label = "All 4 ×99",
          fn = function() grant_item_id(BASIC_ALL4, 99) end,
          description = "Add 99 Power, Mana, Speed and Ability Spheres to the inventory.",
        },
      }, {
        section = "sph-basic",
        description = "Add 99 of all four basic activation spheres at once.",
      })
    end
  end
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

-- 4. The sphere groups (registration only: the list above is already data; nothing here reads the kernel, and no
-- per-frame work follows — the menu rows are static)
register_sphere_groups()

-- 5. Refresh member labels when a save loads (renamed characters; no per-frame work).
ffxu.on("map_loaded", function()
  register_member_rows(read_member_names())
end)
