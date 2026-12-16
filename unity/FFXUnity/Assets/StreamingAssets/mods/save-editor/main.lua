-- Save Editor (FFXU's own Lua mod, API 36; slices 1 and 4):
-- Edits the running game's save block (g_SaveData, written by the next in-game save); never edits .dat files on disk.
-- Sections are organized so later slices (attributes, gear, items/key items/primers, blitzball) add sections cleanly.
-- Edit sections declare `cheats = true` so Esc › Mods keeps them collapsed and greyed while "Allow cheat mods" is off.
-- Zero per-frame work: reads ffxu.save.party() / ronso() / omega() / items() / key_items() / primers() only on load,
-- map_loaded, edit callback, Refresh, or a click in the slice 4 window.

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

-- ---- Slice 4 (API 36, lane B457): items, key items and primers -------------------------------------------------
-- Esc › Mods holds 32 entries at most and the three lists have 112, 51 and 26, so one row here opens a window over
-- the game. Every window hides under the Esc menu, so it shows once the menu is closed. Names are the game's own text
-- (ffxu.data.item_name / key_item_name), cached until the next map loads. No per-frame listener: a draw is a task
-- started on open, on a tab or card click and when an edit is answered (refresh() starts one too), and it ends
-- a few frames later.

local NUMERALS = {
  "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII",
  "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX", "XXI", "XXII", "XXIII", "XXIV", "XXV", "XXVI",
}
local LISTS_WINDOW = "save-editor-lists"
local PRIMER_FIRST, PRIMER_LAST = 0xa004, 0xa01d -- Al Bhed Primers are key items 4..29 of the game's list
local lists = { open = false, tab = "items", item = nil, confirm_key = nil }
local lists_busy = false -- one edit at a time: the next press waits for the edit's answer
local item_names, key_names = {}, {}
local lists_edited -- set below refresh(): re-reads every section and draws the window
local draw_lists
local CHUNK = 16 -- cards a slice of the build task adds: each slice has its own 4 ms budget

local function item_label(id)
  local name = item_names[id]
  if name == nil then
    name = ffxu.data.item_name(id)
    item_names[id] = name or false
  end
  return name or string.format("item 0x%04x", id)
end

local function key_label(id)
  local name = key_names[id]
  if name == nil then
    name = ffxu.data.key_item_name(id)
    key_names[id] = name or false
  end
  return name or nil -- nil: the catalogue record has no name
end

local function queue_edit(queued)
  -- The host refused before queueing (cheats off, a bad argument): no callback will come, so unlock and redraw now.
  if not queued then
    lists_busy = false
    draw_lists()
  end
end

local function answered()
  lists_busy = false
  lists_edited()
end

local function step_item(step)
  local id = lists.item
  if id == nil or lists_busy then return end
  local count = 0
  local inv = ffxu.save.items()
  if inv then
    for _, h in ipairs(inv.held) do
      if h.item == id then count = h.count end
    end
  end
  local target
  if step == "+1" then target = count + 1
  elseif step == "-1" then target = count - 1
  elseif step == "+10" then target = count + 10
  elseif step == "-10" then target = count - 10
  elseif step == "99" then target = 99
  else target = 0 end
  if target < 0 then target = 0 end
  if target > 99 then target = 99 end
  if target == count then return end
  lists_busy = true
  queue_edit(ffxu.cheats.save_set_item_count(id, target, answered))
end

local function toggle_key(k)
  if k == nil or lists_busy then return end
  local want = not k.held
  local confirm = lists.confirm_key == k.id
  -- Releasing a key item a script asks for needs a second press: the first is refused by the game and arms this.
  lists.confirm_key = (not want and k.story and not confirm) and k.id or nil
  lists_busy = true
  queue_edit(ffxu.cheats.save_set_key_item(k.id, want, confirm, answered))
end

local function toggle_primer(p)
  if p == nil or lists_busy then return end
  lists_busy = true
  queue_edit(ffxu.cheats.save_set_primer(p.n, not p.known, answered))
end

draw_lists = function()
  if not lists.open then return end
  lists.gen = (lists.gen or 0) + 1
  local gen, tab = lists.gen, lists.tab
  -- The build is a task, a slice a frame: 112 cards with their names never fit one handler's 4 ms budget (the mod
  -- would be stopped). A newer draw (a click, a tab change) supersedes an older one between slices.
  local ok, reason = ffxu.task(function()
    local cards, selected, line = {}, 0, "No game loaded"
    local order, held_by_item, list, in_order = {}, {}, {}, {}
    if tab == "items" then
      local inv = ffxu.save.items()
      if inv then
        for _, h in ipairs(inv.held) do
          held_by_item[h.item] = h
          order[#order + 1] = h.item
        end
        for _, id in ipairs(inv.ids) do
          if held_by_item[id] == nil then order[#order + 1] = id end
        end
        for _, id in ipairs(order) do in_order[id] = true end
        if not in_order[lists.item] then lists.item = order[1] end
        for i, id in ipairs(order) do
          local h = held_by_item[id]
          if h then
            cards[#cards + 1] = { badge = "x" .. h.count, badge_color = "accent", title = item_label(id), sub = "bag slot " .. (h.slot + 1) }
          else
            cards[#cards + 1] = { badge = "-", title = item_label(id), sub = "not in the bag: +1 adds it", muted = true }
          end
          if id == lists.item then selected = i end
          if i % CHUNK == 0 then
            ffxu.yield()
            if lists.gen ~= gen then return end
          end
        end
        line = string.format("%d of %d bag slots used. Click an item, then a step: 0 removes it the way the game does.",
          inv.used, inv.capacity)
      end
    elseif tab == "key_items" then
      local keys = ffxu.save.key_items()
      if keys then
        for i, k in ipairs(keys.items) do
          if (k.id < PRIMER_FIRST or k.id > PRIMER_LAST) and key_label(k.id) ~= nil then list[#list + 1] = k end
          if i % CHUNK == 0 then
            ffxu.yield()
            if lists.gen ~= gen then return end
          end
        end
      end
      local held = 0
      for i, k in ipairs(list) do
        local card = { badge = k.held and "Held" or "-", badge_color = k.held and "accent" or nil, title = key_label(k.id) }
        if k.held then held = held + 1 end
        if k.story then
          card.mark = "game checks"
          card.mark_color = "gold"
          card.sub = k.held and "the game asks for it: press twice to release" or "the game asks for it later"
        end
        if lists.confirm_key == k.id then card.sub = "press again to release"; card.highlight = true end
        cards[#cards + 1] = card
        if i % CHUNK == 0 then
          ffxu.yield()
          if lists.gen ~= gen then return end
        end
      end
      if #list > 0 then
        line = string.format("%d key items held (Al Bhed Primers have their own tab). Click one to hold or release it.", held)
      end
    else
      local p = ffxu.save.primers()
      if p then
        for _, pr in ipairs(p.primers) do list[#list + 1] = pr end
        line = string.format("%d of 26 letters known. Click a primer to learn or forget its letter: the Primer Helper follows.", p.known_count)
      end
      for i, pr in ipairs(list) do
        cards[#cards + 1] = {
          badge = pr.known and "Known" or "-",
          badge_color = pr.known and "accent" or nil,
          title = key_label(pr.item) or ("Al Bhed Primer " .. NUMERALS[pr.n]),
          highlight = pr.known,
        }
        if i % CHUNK == 0 then
          ffxu.yield()
          if lists.gen ~= gen then return end
        end
      end
    end
    ffxu.yield()
    if lists.gen ~= gen then return end
    local items = {
      { "tabs", {
        { id = "items", label = "Items", active = tab == "items" },
        { id = "key_items", label = "Key Items", active = tab == "key_items" },
        { id = "primers", label = "Primers", active = tab == "primers" },
      }, on_click = function(id)
        lists.tab = id
        lists.confirm_key = nil
        draw_lists()
      end },
    }
    items[#items + 1] = { "text", line, size = 14, color = "muted" }
    if #cards > 0 then
      if tab == "items" then
        items[#items + 1] = { "cards", cards, id = "list", max_height = 380, selected = selected,
          on_select = function(row) lists.item = order[row]; draw_lists() end }
        items[#items + 1] = { "tabs", {
          { id = "-10", label = "-10" }, { id = "-1", label = "-1" }, { id = "+1", label = "+1" },
          { id = "+10", label = "+10" }, { id = "99", label = "Set 99" }, { id = "0", label = "Remove" },
        }, on_click = step_item }
      elseif tab == "key_items" then
        items[#items + 1] = { "cards", cards, id = "list", max_height = 420,
          on_select = function(row) toggle_key(list[row]) end }
      else
        items[#items + 1] = { "cards", cards, id = "list", max_height = 420,
          on_select = function(row) toggle_primer(list[row]) end }
      end
    end
    items[#items + 1] = { "button", "Close", on_click = function()
      lists.open = false
      ffxu.ui.close(LISTS_WINDOW)
    end }
    ffxu.ui.window(LISTS_WINDOW, {
      title = "Save Editor",
      anchor = "center",
      width = 440,
      draggable = true,
      collapsible = true,
      show = "field",
      items = items,
    })
  end)
  if not ok then ffxu.log("Save Editor: could not start the list build: " .. tostring(reason)) end
end

local function open_lists(tab)
  lists.open = true
  lists.tab = tab
  lists.confirm_key = nil
  draw_lists()
end

ffxu.menu.section("items-key-primers", "Items, Key Items & Primers", {
  collapsed = false,
  cheats = true,
  description = "Items (0-99 each, the game's 112 bag slots), key items and Al Bhed Primers, in a window over the game.",
})

ffxu.menu.row("lists", "Items · Key Items · Primers", {
  {
    id = "items",
    label = "Items",
    fn = function() open_lists("items") end,
    description = "Every item with its count, in bag order (opens a window over the game: leave this menu to see it).",
  },
  {
    id = "key-items",
    label = "Key Items",
    fn = function() open_lists("key_items") end,
    description = "Every key item: click one to hold or release it. Ones a script asks for release on a second press.",
  },
  {
    id = "primers",
    label = "Primers",
    fn = function() open_lists("primers") end,
    description = "Al Bhed Primers I..XXVI: click one to learn or forget its letter. The Primer Helper follows at once.",
  },
}, {
  section = "items-key-primers",
  description = "Edits the running game's save block (saved on your next in-game save).",
})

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
  if lists.open then draw_lists() end -- slice 4: an answered edit redraws its window
end

lists_edited = function()
  refresh()
end

refresh()

-- Refresh when a save loads, a room changes, a battle ends (e.g. Lancet), or Esc opens; no per-frame listener.
ffxu.on("map_loaded", function()
  item_names, key_names = {}, {} -- the game's text can change with a load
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
