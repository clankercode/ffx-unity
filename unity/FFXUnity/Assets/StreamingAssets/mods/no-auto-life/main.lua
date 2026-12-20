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
-- The option needs Settings > Mods > "Allow cheat mods" too (the clear is a cheat). Without it the
-- first refused ask says so once — one toast, naming the switch — and the mod stops asking for the
-- rest of that battle (a new battle asks once more), so a whole battle is never spammed.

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

local refused_this_battle = false

local function say_why()
  -- Short enough that one pickup-feed row shows it whole, switch named (the row's exact path
  -- is in the Settings row's description and this line's log neighbour).
  ffxu.ui.toast("No eternal Auto-Life needs cheat mods on.")
end

-- One call where the option is on and Yu Yevon is in the battle. The clear is queued on the game
-- thread at the next boundary and is a no-op once nothing holds the grant, so asking each update is
-- cheap and silent while the cheat gate is on. When the gate is off, allowed() says so before any ask:
-- the mod shows its one toast and latches, so the host's per-ask refusal (one log line and toast each)
-- never fires at all, and the player is told exactly what to switch on.
ffxu.on("update", function()
  if not ffxu.state.battle then refused_this_battle = false return end
  if refused_this_battle then return end
  if not cfg("no_eternal_autolife", false) then return end
  if not yu_yevons_up() then return end
  local allowed, why = ffxu.cheats.allowed()
  if allowed then
    local ok, refused = ffxu.cheats.clear_eternal_autolife()
    if not ok then
      refused_this_battle = true
      ffxu.log("clear refused: " .. tostring(refused) .. " (this battle only; turning Allow cheat mods on mid-battle applies from the next battle)")
      say_why()
    end
    return
  end
  refused_this_battle = true
  ffxu.log("not asking: " .. tostring(why) .. " (this battle only)")
  say_why()
end)

ffxu.on("battle_end", function()
  refused_this_battle = false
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
