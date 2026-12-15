-- Save Editor (FFXU's own Lua mod, API 26, slice 1):
-- Edits the running game's save block (g_SaveData, written by the next in-game save); never edits .dat files on disk.
-- Sections are organized so later slices (attributes, gear, items/key items/primers, blitzball) add sections cleanly.
-- Edit sections declare `cheats = true` so Esc › Mods keeps them collapsed and greyed while "Allow cheat mods" is off.
-- Zero per-frame work: reads ffxu.save.party() / ronso() / omega() only on load, map_loaded, edit callback, or Refresh.

local DEFAULT_PARTY = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }
local RONSO_FIRST = 0x3068
local RONSO_LAST = 0x3073

local DEFAULT_OMEGA_MINIGAME = {
  { id = "omeg00_south",     room = "omeg00", label = "South Alcove (2 chests)",     save_offset = 0x03be, bit_mask = 0x08, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_west",      room = "omeg00", label = "West Alcove (3 chests)",      save_offset = 0x03be, bit_mask = 0x10, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_northwest", room = "omeg00", label = "Northwest Alcove (3 chests)", save_offset = 0x03be, bit_mask = 0x20, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_north",     room = "omeg00", label = "North Alcove (4 chests)",     save_offset = 0x03be, bit_mask = 0x40, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
}

local DEFAULT_OMEGA_FIXED = {
  { id = "omeg00_center", room = "omeg00", label = "Center Platform",            save_offset = 0x03be, bit_mask = 0x80, gives = "Teleport Sphere x1" },
  { id = "omeg01_lower",  room = "omeg01", label = "Inner Ruins Lower Path",     save_offset = 0x03bf, bit_mask = 0x01, gives = "Friend Sphere x1" },
  { id = "omeg01_upper",  room = "omeg01", label = "Inner Ruins Upper Platform", save_offset = 0x03bf, bit_mask = 0x02, gives = "Magic Sphere x1" },
}

-- 1. Sections (edit sections set cheats = true so they collapse and grey out while Allow cheat mods is off)
ffxu.menu.section("status", "Save Block", {
  collapsed = false,
  cheats = false,
  description = "Edits apply to the running game's save block (saved on your next in-game save; chests update on room reload).",
})
ffxu.menu.section("party", "Party Members", {
  collapsed = false,
  cheats = true,
  description = "Toggle who can join (ply_save +0x2c) and front/reserve slots (IN_PARTY/OUT_PARTY). Refused for fixed or last front-line members.",
})
ffxu.menu.section("ronso-rages", "Kimahri: Ronso Rages", {
  collapsed = false,
  cheats = true,
  description = "All 12 Ronso Rages in g_SaveSharedCommands (save+0x3d6d..0x3d6e). Starting Rages stay unlocked; changes appear in Triangle › Overdrive and the next battle.",
})
ffxu.menu.section("omega-minigame", "Omega Ruins: 12-Chest Minigame", {
  collapsed = false,
  cheats = true,
  description = "4 chest clusters (12 chests) in omeg00 (save+0x03be bits 0x08..0x40). Takes effect when you next save/load or re-enter omeg00.",
})
ffxu.menu.section("omega-chests", "Omega Ruins: Fixed Chests", {
  collapsed = false,
  cheats = true,
  description = "Ordinary Omega Ruins chests (omeg00 & omeg01). Takes effect when you next save/load or re-enter the room.",
})
ffxu.menu.section("omega-progress", "Omega Ruins: Progress (Read-Only)", {
  collapsed = true,
  cheats = false,
  description = "Read-only Omega Ruins progress flags (bosses, intro, airship unlock, Primer XXVI, in-room minigame counter).",
})

local refresh

local function after_edit()
  refresh()
end

local function format_member_label(m)
  local tag
  if not m.can_join then
    tag = "Out"
  elseif m.location == "front" and m.slot ~= nil then
    tag = "Front " .. tostring(m.slot + 1)
  elseif m.location == "reserve" then
    tag = "Reserve"
  else
    tag = "Available"
  end
  if m.fixed then
    tag = tag .. " · Fixed"
  end
  return m.name .. "  [" .. tag .. "]"
end

local function register_party_rows(party)
  local by_idx = {}
  if party and party.members then
    for _, m in ipairs(party.members) do
      by_idx[m.index] = m
    end
  end
  for idx = 0, 6 do
    local m = by_idx[idx]
    local name = (m and m.name and m.name ~= "") and m.name or DEFAULT_PARTY[idx]
    local label = m and format_member_label(m) or (name .. "  [No game]")
    local buttons
    if m and not m.can_join then
      buttons = {
        {
          id = "join",
          label = "Join Party",
          fn = function() ffxu.cheats.save_set_party_join(idx, true, after_edit) end,
          description = "Make " .. name .. " available in the party (sets ply_save +0x2c join bit).",
        },
      }
    else
      buttons = {
        {
          id = "f1",
          label = "Front 1",
          fn = function() ffxu.cheats.save_set_party_slot(idx, "front1", after_edit) end,
          description = "Put " .. name .. " in front-line slot 1.",
        },
        {
          id = "f2",
          label = "Front 2",
          fn = function() ffxu.cheats.save_set_party_slot(idx, "front2", after_edit) end,
          description = "Put " .. name .. " in front-line slot 2.",
        },
        {
          id = "f3",
          label = "Front 3",
          fn = function() ffxu.cheats.save_set_party_slot(idx, "front3", after_edit) end,
          description = "Put " .. name .. " in front-line slot 3.",
        },
        {
          id = "reserve",
          label = "Reserve",
          fn = function() ffxu.cheats.save_set_party_slot(idx, "reserve", after_edit) end,
          description = "Move " .. name .. " to reserve (front line must keep at least one).",
        },
        {
          id = "leave",
          label = "Remove",
          fn = function() ffxu.cheats.save_set_party_join(idx, false, after_edit) end,
          description = "Turn can_join off for " .. name .. " (refused if fixed or last in front line).",
        },
      }
    end
    local desc = name .. ": edits save block party flags & slots (visible in Triangle menu and next save)."
    if m and m.fixed then
      desc = name .. " is fixed by the current story state and cannot be swapped or removed."
    end
    ffxu.menu.row("party-" .. tostring(idx), label, buttons, {
      section = "party",
      description = desc,
    })
  end
end

local function register_ronso_rows(ronso)
  local by_cmd = {}
  if ronso and ronso.rages then
    for _, r in ipairs(ronso.rages) do
      by_cmd[r.cmd] = r
    end
  end
  for cmd = RONSO_FIRST, RONSO_LAST do
    local r = by_cmd[cmd]
    local name = (r and r.name and r.name ~= "") and r.name or string.format("0x%04x", cmd)
    local starting = (r and r.starting) or (cmd == RONSO_FIRST or cmd == RONSO_FIRST + 1)
    local tag
    if r == nil then
      tag = "No game"
    elseif starting and r.unlocked then
      tag = "Starting"
    elseif r.unlocked then
      tag = "Unlocked"
    else
      tag = "Locked"
    end
    local off = (r and r.save_offset) or (cmd < 0x3070 and 0x3d6d or 0x3d6e)
    local mask = (r and r.bit_mask) or math.floor(2 ^ ((cmd - 0x3060) % 8))
    local bit_info = string.format("0x%04x · save+0x%04x bit 0x%02x", cmd, off, mask)
    local buttons
    if starting then
      buttons = {
        {
          id = "unlock",
          label = "Unlock",
          fn = function() ffxu.cheats.save_set_ronso_rage(cmd, true, after_edit) end,
          description = "Ensure starting Ronso Rage " .. name .. " is unlocked (" .. bit_info .. ").",
        },
      }
    else
      buttons = {
        {
          id = "unlock",
          label = "Unlock",
          fn = function() ffxu.cheats.save_set_ronso_rage(cmd, true, after_edit) end,
          description = "Unlock " .. name .. " in g_SaveSharedCommands (" .. bit_info .. ").",
        },
        {
          id = "lock",
          label = "Lock",
          fn = function() ffxu.cheats.save_set_ronso_rage(cmd, false, after_edit) end,
          description = "Lock " .. name .. " in g_SaveSharedCommands (" .. bit_info .. ").",
        },
      }
    end
    local desc = starting
      and (name .. " (" .. bit_info .. "): starting Ronso Rage; stays unlocked so Kimahri's Overdrive menu never empties.")
      or (name .. " (" .. bit_info .. "): learned via Lancet; takes effect in Triangle › Overdrive and the next battle.")
    ffxu.menu.row(string.format("ronso-%04x", cmd), name .. "  [" .. tag .. "]", buttons, {
      section = "ronso-rages",
      description = desc,
    })
  end
end

local function register_omega_rows(omega)
  local chests_by_id = {}
  if omega and omega.chests then
    for _, c in ipairs(omega.chests) do
      chests_by_id[c.id] = c
    end
  end

  local opened_clusters = 0
  for _, def in ipairs(DEFAULT_OMEGA_MINIGAME) do
    local c = chests_by_id[def.id]
    if c and c.opened then opened_clusters = opened_clusters + 1 end
  end
  local reset_label = omega
    and string.format("All 4 Clusters (%d/4 opened)", opened_clusters)
    or "All 4 Clusters [No game]"
  ffxu.menu.row("omega-minigame-reset", reset_label, {
    {
      id = "reset-all",
      label = "Reset All 4",
      fn = function() ffxu.cheats.save_reset_omega_minigame(after_edit) end,
      description = "Clear save+0x03be bits 0x08..0x40 (all 12 minigame chests). Takes effect on next room load / save.",
    },
  }, {
    section = "omega-minigame",
    description = "12 progressive prizes (Lv. 4 Key Sphere .. Warp Sphere x99); in-room counter v31 resets to 0 on room load.",
  })

  for _, def in ipairs(DEFAULT_OMEGA_MINIGAME) do
    local c = chests_by_id[def.id]
    local state = (c == nil) and "No game" or (c.opened and "Opened" or "Closed")
    local label = def.label .. " [" .. state .. "]"
    local bit_info = string.format("save+0x%04x bit 0x%02x", def.save_offset, def.bit_mask)
    ffxu.menu.row("chest-" .. def.id, label, {
      {
        id = "open",
        label = "Set Opened",
        fn = function() ffxu.cheats.save_set_chest(def.id, true, after_edit) end,
        description = "Set " .. bit_info .. " (cluster opened on next room load / save).",
      },
      {
        id = "close",
        label = "Reset Closed",
        fn = function() ffxu.cheats.save_set_chest(def.id, false, after_edit) end,
        description = "Clear " .. bit_info .. " (cluster closed on next room load / save).",
      },
    }, {
      section = "omega-minigame",
      description = def.room .. " · " .. bit_info .. " · " .. def.gives,
    })
  end

  for _, def in ipairs(DEFAULT_OMEGA_FIXED) do
    local c = chests_by_id[def.id]
    local state = (c == nil) and "No game" or (c.opened and "Opened" or "Closed")
    local label = def.room .. " " .. def.label .. " [" .. state .. "]"
    local bit_info = string.format("save+0x%04x bit 0x%02x", def.save_offset, def.bit_mask)
    ffxu.menu.row("chest-" .. def.id, label, {
      {
        id = "open",
        label = "Set Opened",
        fn = function() ffxu.cheats.save_set_chest(def.id, true, after_edit) end,
        description = "Set " .. bit_info .. " (" .. def.gives .. " marked opened on next room load / save).",
      },
      {
        id = "close",
        label = "Set Closed",
        fn = function() ffxu.cheats.save_set_chest(def.id, false, after_edit) end,
        description = "Clear " .. bit_info .. " (" .. def.gives .. " marked closed on next room load / save).",
      },
    }, {
      section = "omega-chests",
      description = def.room .. " · " .. bit_info .. " · Gives: " .. def.gives,
    })
  end

  -- Compact read-only Omega Ruins progress flags (2 rows so total stays <= 32 MaxActions)
  local flags_by_id = {}
  if omega and omega.flags then
    for _, f in ipairs(omega.flags) do
      flags_by_id[f.id] = f
    end
  end
  local function yn(id)
    local f = flags_by_id[id]
    if f == nil then return "—" end
    return f.set and "Yes" or "No"
  end

  local boss_label = omega
    and string.format("Intro: %s · Ultima: %s · Omega: %s", yn("omeg00_intro"), yn("omeg00_ultima_weapon"), yn("omeg01_omega_weapon"))
    or "Story & Bosses: No game"
  ffxu.menu.action("omega-progress-bosses", boss_label, function() refresh() end, {
    section = "omega-progress",
    description = "Read-only save+0x03be bits 0x01/0x02/0x04 (intro cutscene, Ultima Weapon, Omega Weapon). Confirm refreshes.",
  })

  local counter_str = (omega == nil) and "No game"
    or (omega.minigame_count ~= nil and string.format("%d/12", omega.minigame_count) or "Not in omeg00")
  local area_label = omega
    and string.format("Airship: %s · Primer XXVI: %s · v31: %s", yn("omega_airship_unlocked"), yn("omeg00_primer_26"), counter_str)
    or "Area & Minigame Counter (v31): No game"
  local area_desc = (omega and omega.minigame_count ~= nil)
    and ("Read-only: Airship (+0x0c81 b2), Primer XXVI (+0x3d10 b25), omeg00 v31 next prize: " .. tostring(omega.minigame_next_reward))
    or "Read-only: Airship (+0x0c81 b2), Primer XXVI (+0x3d10 b25), and omeg0000 script RAM v31 (storage 6 + 0x94; resets on room load)."
  ffxu.menu.action("omega-progress-area", area_label, function() refresh() end, {
    section = "omega-progress",
    description = area_desc,
  })
end

refresh = function()
  local party = ffxu.save.party()
  local ronso = ffxu.save.ronso()
  local omega = ffxu.save.omega()
  local status_label = party and "Refresh from save block  [Loaded]" or "Refresh from save block  [No game loaded]"
  ffxu.menu.action("refresh", status_label, function() refresh() end, {
    section = "status",
    description = "Re-read party, Ronso Rages, and Omega Ruins flags from g_SaveData. Edits apply to the next in-game save.",
  })
  register_party_rows(party)
  register_ronso_rows(ronso)
  register_omega_rows(omega)
end

refresh()

-- Refresh when a save loads, a room changes, a battle ends (e.g. Lancet), or Esc opens; no per-frame listener.
ffxu.on("map_loaded", function()
  refresh()
end)

ffxu.on("battle_end", function()
  refresh()
end)

ffxu.on("menu_open", function(kind)
  if kind == "pc" then
    refresh()
  end
end)
