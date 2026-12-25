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
-- mod says so once a battle — one toast, naming the switch, and one log line — and keeps looking, so
-- turning the switch on mid-battle applies at once (this is the only battle the option is for); a
-- whole battle is never spammed. If the game itself refuses an ask with the gate on, the host has
-- already said why in its own refusal toast, and the mod asks no more in that battle.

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

-- Two separate things a battle remembers: whether the "needs cheat mods" toast was shown (the gate
-- is still looked at every update after it, so a mid-battle switch-on is not a dead end), and whether
-- the game itself refused an ask (then no more asks until the battle ends).
local said_this_battle = false
local refused_this_battle = false

local function say_why()
  -- Short enough that one pickup-feed row shows it whole, switch named (the row's exact path
  -- is in the Settings row's description and this line's log neighbour).
  ffxu.ui.toast("No eternal Auto-Life needs cheat mods on.")
end

-- One call where the option is on and Yu Yevon is in the battle. The clear is queued on the game
-- thread at the next boundary and is a no-op once nothing holds the grant, so asking each update is
-- cheap and silent while the cheat gate is on. When the gate is off, allowed() says so before any ask:
-- the mod shows its one toast and asks nothing, so the host's per-ask refusal (one log line and toast
-- each) never fires at all, and the player is told exactly what to switch on.
ffxu.on("update", function()
  if not ffxu.state.battle then said_this_battle = false refused_this_battle = false return end
  if refused_this_battle then return end
  if not cfg("no_eternal_autolife", false) then return end
  if not yu_yevons_up() then return end
  local allowed, why = ffxu.cheats.allowed()
  if allowed then
    local ok, refused = ffxu.cheats.clear_eternal_autolife()
    if not ok then
      -- The host's refusal already said why (one toast naming the reason, one log line); the "needs
      -- cheat mods" toast would be wrong here, the gate is on.
      refused_this_battle = true
      ffxu.log("clear refused: " .. tostring(refused) .. " (no more asks this battle)")
    end
    return
  end
  if said_this_battle then return end
  said_this_battle = true
  if tostring(why):find("shared", 1, true) then
    -- The switch may well be on: no cheat runs in a battle that is shared with other players (API 61).
    ffxu.log("not asking: " .. why .. " (until this player plays it alone)")
    ffxu.ui.toast("No eternal Auto-Life: battle is shared.")
    return
  end
  ffxu.log("not asking: " .. tostring(why) .. " (until Allow cheat mods is on or the battle ends)")
  say_why()
end)

ffxu.on("battle_end", function()
  said_this_battle = false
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
