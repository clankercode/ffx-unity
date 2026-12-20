-- No eternal Auto-Life (FFXU's own Lua mod, API 54): the Auto-Life option for the final battle.
--
-- The battle against Yu Yevon grants the party an eternal Auto-Life: a knocked-out member comes
-- straight back, every time, for as long as the battle script's grant stands. With "No eternal
-- Auto-Life" on in Settings > Mods (off by default: the base game), this mod clears that grant
-- (ffxu.cheats.clear_eternal_autolife, API 54) on every update while Yu Yevon is in the battle, so a
-- knocked-out member stays down. Auto-Life cast later, worn Auto-Life gear and auto-abilities are
-- untouched: only the script's eternal grant is removed, and Yu Yevon's own auto-revive and the
-- pagodas' Auto-Life on it belong to the battle script and stay.
--
-- The option needs Settings > Mods > "Allow cheat mods" too (the clear is a cheat); without it the
-- calls are refused and the battle plays as the base game.

local YU_YEVON = 0x1000 + 176 -- monster_id of Yu Yevon in ffxu.state.enemies

local function cfg(key, fallback)
  local v = ffxu.settings[key]
  if v == nil then return fallback end
  return v
end

local function yu_yevons_up()
  for _, e in ipairs(ffxu.state.enemies) do
    if e.monster_id == YU_YEVON and not e.dead then return true end
  end
  return false
end

-- One call where the option is on and Yu Yevon is in the battle. The clear is queued on the game
-- thread at the next boundary and is a no-op once nothing holds the grant, so asking each update is
-- cheap and silent (a refused ask — cheat mods off — is one log line and one toast per call, said by
-- the host; the row's description names the switch to turn on).
ffxu.on("update", function()
  if not cfg("no_eternal_autolife", false) then return end
  if not ffxu.state.battle then return end
  if not yu_yevons_up() then return end
  ffxu.cheats.clear_eternal_autolife()
end)

ffxu.ui.settings({
  {
    key = "no_eternal_autolife",
    label = "No eternal Auto-Life (Yu Yevon)",
    description = "Final battle only: clear the party's eternal Auto-Life so knocked-out members stay down. Auto-Life from spells or gear still works. Needs Settings > Mods > Allow cheat mods.",
    kind = "bool",
    default = false,
  },
})
