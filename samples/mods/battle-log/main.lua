-- Battle log: a toast at the start and the end of each battle, and a line in the player log.
-- battle_end passes the battle's length in game seconds (at x2 a 60 s battle takes 30 s of real time).

local battles = 0

local function party_hp()
  local total, most = 0, 0
  for _, m in ipairs(ffxu.state.party) do
    total = total + m.hp
    most = most + m.max_hp
  end
  return total, most
end

ffxu.on("battle_start", function()
  battles = battles + 1
  local hp, max_hp = party_hp()
  ffxu.ui.toast(string.format("Battle %d starts (party HP %d/%d)", battles, hp, max_hp))
  ffxu.log("battle_start " .. battles .. " on map " .. ffxu.state.map)
end)

ffxu.on("battle_end", function(seconds)
  local hp, max_hp = party_hp()
  ffxu.ui.toast(string.format("Battle %d over in %.1f s (party HP %d/%d)", battles, seconds, hp, max_hp))
  ffxu.log(string.format("battle_end %d after %.1f s", battles, seconds))
end)
