-- Save Editor (FFXU's own Lua mod, API 25, slice 1):
-- Edits the running game's save block (g_SaveData, written by the next in-game save); never edits .dat files on disk.
-- Sections are organized so later slices (attributes, gear, items/key items/primers, blitzball) add sections cleanly.
-- Edit sections declare `cheats = true` so Esc › Mods keeps them collapsed and greyed while "Allow cheat mods" is off.
-- Zero per-frame work: reads ffxu.save.party() / ffxu.save.omega() only on load, map_loaded, edit callback, or Refresh.

local DEFAULT_PARTY = { [0] = "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" }

local DEFAULT_OMEGA_MINIGAME = {
  { id = "omeg00_south",     room = "omeg00", label = "South Alcove (2 chests)",     save_offset = 0x03be, bit_mask = 0x08, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_west",      room = "omeg00", label = "West Alcove (3 chests)",      save_offset = 0x03be, bit_mask = 0x10, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_northwest", room = "omeg00", label = "Northwest Alcove (3 chests)", save_offset = 0x03be, bit_mask = 0x20, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
  { id = "omeg00_north",     room = "omeg00", label = "North Alcove (4 chests)",     save_offset = 0x03be, bit_mask = 0x40, gives = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic" },
}

local DEFAULT_OMEGA_FIXED = {
  { id = "omeg00_center", room = "omeg00", label = "Center Platform",             save_offset = 0x03be, bit_mask = 0x80, gives = "Teleport Sphere x1" },
  { id = "omeg01_lower",  room = "omeg01", label = "Inner Ruins Lower Path",      save_offset = 0x03bf, bit_mask = 0x01, gives = "Friend Sphere x1" },
  { id = "omeg01_upper",  room = "omeg01", label = "Inner Ruins Upper Platform",  save_offset = 0x03bf, bit_mask = 0x02, gives = "Magic Sphere x1" },
}

local DEFAULT_OMEGA_FLAGS = {
  { id = "omeg00_intro",           room = "omeg00", label = "Intro cutscene watched",      note = "Read-only: omeg0000 w30 entrance cutscene trigger" },
  { id = "omeg00_ultima_weapon",   room = "omeg00", label = "Ultima Weapon defeated",      note = "Read-only: omeg0000 w45 boss trigger" },
  { id = "omeg01_omega_weapon",    room = "omeg01", label = "Omega Weapon defeated",       note = "Read-only: omeg0100 platform & boss triggers" },
  { id = "omega_airship_unlocked", room = "hiku21", label = "Airship destination unlocked", note = "Read-only: use Airship Helper to unlock" },
  { id = "omeg00_primer_26",       room = "omeg00", label = "Al Bhed Primer Vol. XXVI",    note = "Read-only: use Primer Helper or primers slice" },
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

local function register_omega_rows(omega)
  local chests_by_id = {}
  if omega and omega.chests then
    for _, c in ipairs(omega.chests) do
      chests_by_id[c.id] = c
    end
  end

  -- 12-chest minigame reset-all row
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

  -- Read-only Omega Ruins progress flags
  local flags_by_id = {}
  if omega and omega.flags then
    for _, f in ipairs(omega.flags) do
      flags_by_id[f.id] = f
    end
  end
  for _, def in ipairs(DEFAULT_OMEGA_FLAGS) do
    local f = flags_by_id[def.id]
    local state = (f == nil) and "No game" or (f.set and "Yes" or "No")
    ffxu.menu.action("flag-" .. def.id, def.label .. ": " .. state, function() refresh() end, {
      section = "omega-progress",
      description = def.note .. " (Confirm refreshes values).",
    })
  end

  local counter_label
  local counter_desc
  if omega == nil then
    counter_label = "In-room minigame counter (v31): No game"
    counter_desc = "Read-only script RAM counter (omeg0000 storage 6 + 0x94; not saved in g_SaveData)."
  elseif omega.minigame_count ~= nil then
    counter_label = string.format("In-room minigame counter (v31): %d / 12", omega.minigame_count)
    counter_desc = "Next non-Mimic prize: " .. tostring(omega.minigame_next_reward) .. " (script RAM only; resets to 0 on room load)."
  else
    counter_label = "In-room minigame counter (v31): Not in omeg00"
    counter_desc = "Read-only: lives in omeg0000 script RAM (storage 6 + 0x94), not in g_SaveData; resets to 0 on room load."
  end
  ffxu.menu.action("omega-v31", counter_label, function() refresh() end, {
    section = "omega-progress",
    description = counter_desc,
  })
end

refresh = function()
  local party = ffxu.save.party()
  local omega = ffxu.save.omega()
  local status_label = party and "Refresh from save block  [Loaded]" or "Refresh from save block  [No game loaded]"
  ffxu.menu.action("refresh", status_label, function() refresh() end, {
    section = "status",
    description = "Re-read party and Omega Ruins flags from g_SaveData. Edits apply to the next in-game save (chests on room reload).",
  })
  register_party_rows(party)
  register_omega_rows(omega)
end

refresh()

-- Refresh when a save loads or room changes; no per-frame update listener.
ffxu.on("map_loaded", function()
  refresh()
end)
