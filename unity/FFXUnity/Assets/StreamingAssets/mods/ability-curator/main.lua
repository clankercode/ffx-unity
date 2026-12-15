-- Ability Curator (FFXU's own Lua mod, API 30).
-- Triangle › Abilities gets an "Unlearn" action for the ability under the cursor (button, Z key or pad Square,
-- pressed twice). Esc › Mods lists what was unlearned, per party member, each with "Learn again".
-- The rules live in FFXU (ffxu.abilities / ffxu.cheats.unlearn_ability): never in battle, never what a character
-- starts with, an Overdrive, Kimahri's starting Rages, or the last learned ability in its tab.
-- The game gives a learned bit back from the Sphere Grid after a load; the list kept here (ffxu.store, kept across
-- starts) is handed to FFXU on every load, and FFXU clears those bits again outside battle.
-- Zero per-frame work: reads only on load, map_loaded, battle_end, the Esc menu and after an edit.

local PARTY = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local MAX_ROWS = 28 -- ffxu.menu: 32 actions a mod; 1 status row, and room to spare

-- ---- the kept list (ffxu.store.keep[chr + 1] = { cmd, ... }) ------------------------------------------------------

local function keep_list()
  local keep = ffxu.store.keep
  if type(keep) ~= "table" then
    keep = {}
    ffxu.store.keep = keep
  end
  for i = 1, 7 do
    if type(keep[i]) ~= "table" then keep[i] = {} end
  end
  return keep
end

local function set_keep_from(result_keep)
  if type(result_keep) ~= "table" then return end
  local keep = {}
  for i = 1, 7 do
    keep[i] = {}
    local l = result_keep[i]
    if l then
      for _, cmd in ipairs(l) do keep[i][#keep[i] + 1] = cmd end
    end
  end
  ffxu.store.keep = keep
end

local function drop_kept(chr, cmd)
  local l = keep_list()[chr + 1]
  for i = #l, 1, -1 do
    if l[i] == cmd then table.remove(l, i) end
  end
end

local pushed_ok = false

local function push_keep()
  if ffxu.cheats.allowed() ~= true then
    pushed_ok = false
    return
  end
  local ok = ffxu.cheats.keep_unlearned(keep_list())
  pushed_ok = ok == true
end

-- ---- Esc › Mods ---------------------------------------------------------------------------------------------------

local refresh
local rows_shown = {}

local function after_edit(result)
  if result and result.ok and result.keep then set_keep_from(result.keep) end
  refresh()
end

local function after_learn(chr, cmd)
  return function(result)
    if result and not result.ok and result.error
        and string.find(result.error, "only an ability the curator unlearned", 1, true) then
      -- FFXU no longer keeps it unlearned: forget it here too
      drop_kept(chr, cmd)
    end
    after_edit(result)
  end
end

local function command_name(chr, cmd)
  local row = ffxu.abilities.command(chr, cmd)
  if row and row.name and row.name ~= "" then return row.name, row end
  return string.format("0x%04x", cmd), row
end

refresh = function()
  local keep = keep_list()
  for id in pairs(rows_shown) do ffxu.menu.remove(id) end
  rows_shown = {}

  local total = 0
  for i = 1, 7 do total = total + #keep[i] end
  local loaded = ffxu.abilities.selection() ~= nil
  local status
  if not loaded then
    status = "Unlearned: " .. total .. "  [no game loaded]"
  elseif not pushed_ok then
    status = "Unlearned: " .. total .. "  [cheat mods are off: the game may give them back]"
  else
    status = "Unlearned: " .. total
  end
  ffxu.menu.action("status", status, function() push_keep(); refresh() end, {
    section = "status",
    description = "Unlearn on Triangle › Abilities: pick an ability, then Unlearn (or Z / Square) twice. "
      .. "The Sphere Grid node stays activated. Select to refresh.",
  })

  local shown = 0
  for chr = 0, 6 do
    local list = keep[chr + 1]
    local who = PARTY[chr]
    ffxu.menu.section("chr-" .. chr, who .. ": unlearned (" .. #list .. ")", {
      collapsed = #list == 0,
      cheats = true,
      description = "Abilities the curator unlearned from " .. who .. ". Learn again sets the bit back when "
        .. who .. "'s Sphere Grid still teaches it.",
    })
    for _, cmd in ipairs(list) do
      if shown >= MAX_ROWS then break end
      local name, row = command_name(chr, cmd)
      local id = string.format("u-%d-%04x", chr, cmd)
      local tag = (row and row.learned) and "  [given back, waiting]" or ""
      ffxu.menu.row(id, name .. tag, {
        {
          id = "learn",
          label = "Learn again",
          fn = function() ffxu.cheats.learn_ability(chr, cmd, after_learn(chr, cmd)) end,
          description = "Learn " .. name .. " again (" .. who .. ").",
        },
      }, { section = "chr-" .. chr })
      rows_shown[id] = true
      shown = shown + 1
    end
  end
  if shown < total then
    ffxu.menu.action("more", (total - shown) .. " more not shown", function() refresh() end, {
      section = "status",
      description = "Esc › Mods shows " .. MAX_ROWS .. " rows; learn some again to see the rest.",
    })
    rows_shown["more"] = true
  end
end

-- ---- Triangle › Abilities -----------------------------------------------------------------------------------------

ffxu.abilities.page_action("Unlearn", function(sel)
  ffxu.cheats.unlearn_ability(sel.chr, sel.cmd, after_edit)
end, {
  cheats = true,
  description = "Unlearn the ability under the cursor (press twice). Esc › Mods › Ability Curator learns it again.",
})

ffxu.menu.section("status", "Ability Curator", { collapsed = false, cheats = false })

push_keep()
refresh()

ffxu.on("map_loaded", function() push_keep(); refresh() end)
ffxu.on("battle_end", function() refresh() end)
ffxu.on("menu_open", function(kind)
  if kind == "pc" then
    push_keep()
    refresh()
  end
end)
