-- Grant AP & Spheres (FFXU's own Lua mod, API 16): organized collapsible sections and inline button rows in Esc › Mods
-- to grant AP (+100, +1,000, or +1 S.Lv) to the party or any individual character, and to grant 99 Power, Mana, Speed,
-- or Ability Spheres (or all four at once). FFXU applies every grant on the game thread at the frame boundary through
-- the game's own MsSaveAddAP / MsSaveItemUse, and shows one toast and one log line per grant. Refused, with the reason,
-- in battle, with a game menu or the sphere grid open, during a room change, while saving, and while Settings › Mods ›
-- "Allow cheat mods" is off.

local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local AMOUNTS = {
  { id = "100",  amount = 100,    label = "+100 AP",   desc = "100 AP" },
  { id = "1000", amount = 1000,   label = "+1,000 AP", desc = "1,000 AP" },
  { id = "next", amount = "next", label = "+1 S.Lv",   desc = "AP for the next S.Lv" },
}
local SPHERES = {
  { id = "power",   item = "power_sphere",   label = "Power ×99",   name = "Power Spheres" },
  { id = "mana",    item = "mana_sphere",    label = "Mana ×99",    name = "Mana Spheres" },
  { id = "speed",   item = "speed_sphere",   label = "Speed ×99",   name = "Speed Spheres" },
  { id = "ability", item = "ability_sphere", label = "Ability ×99", name = "Ability Spheres" },
}
local ALL_SPHERES = { "power_sphere", "mana_sphere", "speed_sphere", "ability_sphere" }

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

local function grant_spheres(items)
  if ffxu.state.battle then
    ffxu.ui.toast("Grant AP & Spheres: not in battle")
    return
  end
  ffxu.cheats.grant_item(items, 99)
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

-- 1. Collapsible sections
ffxu.menu.section("party-ap", "Party AP", {
  collapsed = false,
  description = "Grant AP or a sphere level to every party member who has joined.",
})
ffxu.menu.section("spheres", "Spheres (+99)", {
  collapsed = false,
  description = "Add 99 activation spheres to the inventory (capped at 99 each).",
})
ffxu.menu.section("members", "Party Members", {
  collapsed = true,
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

-- 3. Spheres (+99) button row
local sphere_buttons = {}
for i, s in ipairs(SPHERES) do
  sphere_buttons[i] = {
    id = s.id,
    label = s.label,
    fn = function() grant_spheres(s.item) end,
    description = "Add 99 " .. s.name .. " to inventory.",
  }
end
sphere_buttons[#sphere_buttons + 1] = {
  id = "all",
  label = "All 4 ×99",
  fn = function() grant_spheres(ALL_SPHERES) end,
  description = "Add 99 Power, Mana, Speed and Ability Spheres to inventory.",
}
ffxu.menu.row("spheres-basic", "Add 99", sphere_buttons, {
  section = "spheres",
  description = "Add 99 basic activation spheres to inventory.",
})

-- 4. Individual party member rows (collapsed by default)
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

-- Refresh labels when a save loads (keeps renamed characters' names current; no per-frame work).
ffxu.on("map_loaded", function()
  register_member_rows(read_member_names())
end)
