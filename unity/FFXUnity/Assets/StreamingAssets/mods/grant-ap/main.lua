-- Grant AP (FFXU's own Lua mod, API 12): actions in Esc › Mods that give a party member, or the whole party, 100 AP,
-- 1,000 AP, or the AP their next sphere level needs. FFXU pays it on the game thread at the frame boundary, by the
-- battle results' own rule (each level's AP in turn, nothing past S.Lv 99), and shows one toast and one log line per
-- grant. Refused, with the reason, in battle, with a game menu or the sphere grid open, during a room change, and
-- while Settings › Mods › "Allow cheat mods" is off.

local NAMES = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local AMOUNTS = {
  { key = "100", amount = 100, label = "100 AP" },
  { key = "1000", amount = 1000, label = "1,000 AP" },
  { key = "next", amount = "next", label = "AP for the next S.Lv" },
}

-- a refusal the mod can see before asking. FFXU checks it again on the game thread, with the rest: a game menu or the
-- sphere grid open, a room change, no save. (ffxu.state.menu is no use here: the Esc menu that runs these is a menu.)
local function why_not()
  if ffxu.state.battle then return "not in battle (the results pay AP there)" end
  return nil
end

local function grant(who, amount)
  local reason = why_not()
  if reason then
    ffxu.ui.toast("Grant AP: " .. reason)
    return
  end
  -- ffxu.cheats refuses (false, reason) with cheat mods off; it shows the toast itself
  ffxu.cheats.grant_ap(who, amount)
end

-- the members' names as the save has them (renamed characters keep their names); the defaults before a save loads
local function member_name(index)
  local ok, members = pcall(ffxu.cheats.members)
  if ok and members then
    for _, m in ipairs(members) do
      if m.index == index and m.name ~= "" then return m.name end
    end
  end
  return NAMES[index]
end

for _, a in ipairs(AMOUNTS) do
  ffxu.menu.action("all-" .. a.key, "Party: " .. a.label, function() grant("all", a.amount) end,
    "Every party member who has joined gets " .. a.label .. ".")
end
for index = 0, 6 do
  for _, a in ipairs(AMOUNTS) do
    ffxu.menu.action(index .. "-" .. a.key, NAMES[index] .. ": " .. a.label, function() grant(index, a.amount) end,
      member_name(index) .. " gets " .. a.label .. ".")
  end
end
