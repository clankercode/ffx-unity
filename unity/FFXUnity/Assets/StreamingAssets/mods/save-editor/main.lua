-- Save Editor (FFXU's own Lua mod, API 43; slices 1, 2, 3 and 4):
-- Edits the running game's save block (g_SaveData, written by the next in-game save); never edits .dat files on disk.
-- Sections are organized so later slices (blitzball) add sections cleanly.
-- Edit sections declare `cheats = true` so Esc › Mods keeps them collapsed and greyed while "Allow cheat mods" is off.
-- Zero per-frame work: reads ffxu.save.party() / ronso() / omega() / items() / key_items() / primers() / stats() /
-- abilities() / gear() only on load, map_loaded, edit callback, Refresh, or a click in a slice window.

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

-- ---- Slice 2 (API 39): the party's and the aeons' attributes and abilities, in a second window -----------------
-- One character at a time: strips pick the character and the value, a strip steps it. Every edit is one queued
-- ffxu.cheats call; the native side owns the limits and refuses with a toast that says why.
local ATTR_WINDOW = "save-editor-attributes"
local AEON_FIRST = 8 -- 7 is Seymour's guest record: never shown, never edited
local PICK = {
  { 0, 1, 2, 3, 4, 5, 6 }, -- the party
  { 8, 9, 10, 11, 12 }, -- Valefor .. Bahamut
  { 13, 14, 15, 16, 17 }, -- Anima, Yojimbo, the Magus Sisters
}
local NAMES = {
  [0] = "Tidus", [1] = "Yuna", [2] = "Auron", [3] = "Kimahri", [4] = "Wakka", [5] = "Lulu", [6] = "Rikku",
  [8] = "Valefor", [9] = "Ifrit", [10] = "Ixion", [11] = "Shiva", [12] = "Bahamut", [13] = "Anima", [14] = "Yojimbo",
  [15] = "Cindy", [16] = "Sandy", [17] = "Mindy",
}
local STATS = { "strength", "defense", "magic", "magic_defense", "agility", "luck", "evasion", "accuracy" }
local FULL = {
  strength = "Strength", defense = "Defense", magic = "Magic", magic_defense = "Magic Defense",
  agility = "Agility", luck = "Luck", evasion = "Evasion", accuracy = "Accuracy",
}
local KEY_SETS = { { "hp", "mp", "max_hp", "max_mp" }, STATS, { "ap", "slv", "kills" } }
local KEY_LABELS = {
  hp = "HP", mp = "MP", max_hp = "Max HP", max_mp = "Max MP", ap = "AP", slv = "S.Lv", kills = "Kills",
  strength = "Str", defense = "Def", magic = "Mag", magic_defense = "MDef", agility = "Agi", luck = "Luck",
  evasion = "Eva", accuracy = "Acc",
}
local STEPS = {
  hp = { "-100", "-10", "-1", "+1", "+10", "+100", "max" },
  mp = { "-100", "-10", "-1", "+1", "+10", "+100", "max" },
  max_hp = { "-5000", "-500", "-100", "-1", "+1", "+100", "+500", "max" },
  max_mp = { "-500", "-100", "-10", "-1", "+1", "+10", "+100", "max" },
  ap = { "-10000", "-1000", "-100", "+100", "+1000", "+10000" },
  slv = { "-10", "-1", "+1", "+10" },
  kills = { "-1000", "-100", "-10", "-1", "+1", "+10", "+100" },
}
local STAT_STEP = { "-50", "-10", "-1", "+1", "+10", "+50", "min", "max" }
local attr = { open = false, chr = 0, view = "stats", stat = "hp", tab = 1, od = "learn", stats = nil, gen = 0 }
local attr_busy = false -- one edit at a time: the next press waits for the edit's answer
local attr_pending = {} -- what the last queued step asked for, by key: a press before the window redraws steps from it
local attr_edited -- set below refresh(): re-reads every section and draws the window
local draw_attr

local function comma(n)
  if n == nil then return "-" end
  local out = tostring(n):reverse():gsub("(%d%d%d)", "%1,") -- thousands from the right
  out = out:gsub(",$", "") -- no comma before a number whose length is a multiple of three
  return out:reverse()
end

local function clamp(v, lo, hi)
  if v < lo then return lo end
  if v > hi then return hi end
  return v
end

-- One edit: `fn` is the ffxu.cheats call. The window redraws when the answer comes; a call the host refused before
-- queueing (cheats off, a bad argument) gets no callback, so the next press is free again at once.
local function edit(fn)
  if attr_busy then return end
  attr_busy = true
  if not fn() then
    attr_busy = false
    draw_attr()
  end
end

local function attr_answered(result)
  if result == nil or not result.ok then attr_pending = {} end -- refused: the next press steps from what the game holds
  attr_busy = false
  attr_edited()
end

local function pick_chr(chr)
  if attr_busy or attr.chr == chr then return end
  attr.chr = chr
  attr.stats = nil
  attr.tab = 1
  if chr >= AEON_FIRST then -- aeons have no AP, S.Lv or Overdrive modes of their own
    attr.view = "stats"
    if attr.stat == "ap" or attr.stat == "slv" then attr.stat = "hp" end
  end
  draw_attr()
end

local function step_stat(id)
  -- "<key>:<step>" steps from what the editor sets; "<key>:max" and "<key>:min" go to the limit the game allows.
  if attr_busy or attr.stats == nil then return end
  local key, what = id:match("^([%w_]+):([%+%-]?%w+)$")
  local s = attr.stats
  local now, lo, hi
  if key == "hp" then
    now, lo, hi = s.hp, 1, s.max_hp
  elseif key == "mp" then
    now, lo, hi = s.mp, 0, s.max_mp
  elseif key == "max_hp" then
    -- what is worn pushes the maximum up by as much as it does now, so the limit leaves room for it
    now, lo = s.base_max_hp, s.min_max_hp
    hi = math.max(lo, s.limit_max_hp - math.max(0, s.max_hp - s.base_max_hp))
  elseif key == "max_mp" then
    now, lo = s.base_max_mp, s.min_max_mp
    hi = math.max(lo, s.limit_max_mp - math.max(0, s.max_mp - s.base_max_mp))
  elseif key == "ap" then
    now, lo, hi = s.ap, 0, 999999999
  elseif key == "slv" then
    now, lo, hi = s.slv, 0, 99
  elseif key == "kills" then
    now, lo, hi = s.kills, 0, 99999999
  elseif key ~= nil and s["base_" .. key] ~= nil then
    now, lo, hi = s["base_" .. key], s["min_" .. key], 255
  end
  if now == nil then return end
  now = attr_pending[key] or now -- a press before the window has redrawn steps from what the last one asked for
  local target = what == "max" and hi or what == "min" and lo or clamp(now + tonumber(what), lo, hi)
  if target == now then return end
  edit(function()
    if not ffxu.cheats.save_set_stat(attr.chr, key, target, attr_answered) then return false end
    attr_pending[key] = target
    return true
  end)
end

local function toggle_ability(a)
  if a == nil or attr_busy then return end
  if a.learned and not a.can_forget then return end -- its line says why it stays
  edit(function() return ffxu.cheats.save_set_learned(attr.chr, a.cmd, not a.learned, attr_answered) end)
end

local function pick_mode(m)
  if m == nil or attr_busy or attr.stats == nil then return end
  local using = attr.stats.overdrive_mode == m.mode
  if attr.od == "use" then
    if m.learned and not using then
      edit(function() return ffxu.cheats.save_set_overdrive_current(attr.chr, m.mode, attr_answered) end)
    end
  elseif not using then -- the mode in use stays: the game's own rule
    edit(function() return ffxu.cheats.save_set_overdrive_mode(attr.chr, m.mode, not m.learned, attr_answered) end)
  end
end

draw_attr = function()
  if not attr.open then return end
  attr.gen = attr.gen + 1
  local gen, chr, view = attr.gen, attr.chr, attr.view
  -- The draw is a task, a slice a frame (as slice 4's): a newer draw supersedes an older one between slices.
  local ok, reason = ffxu.task(function()
    local who = ffxu.save.stats(chr)
    local list, pt = nil, nil
    if view == "abilities" then list = ffxu.save.abilities(chr) end
    if who then pt = ffxu.save.party() end -- the party's own names
    attr.stats = who
    if not attr_busy then attr_pending = {} end -- a fresh read with no edit in flight shows what the game holds
    ffxu.yield()
    if attr.gen ~= gen then return end
    local party = chr < AEON_FIRST
    if not party and (attr.stat == "ap" or attr.stat == "slv") then attr.stat = "hp" end
    local status = "  [No game loaded]"
    if who then
      status = who.joined and "" or (who.aeon and "  [not obtained yet]" or "  [not joined yet]")
    end
    local items = {
      { "text", (who and who.name or NAMES[chr]) .. status, size = 15, color = "title" },
    }
    if pt then
      for _, m in ipairs(pt.members) do
        if m.name then NAMES[m.index] = m.name end
      end
    end
    for _, group in ipairs(PICK) do
      local tabs = {}
      for _, c in ipairs(group) do
        tabs[#tabs + 1] = { id = "c" .. c, label = NAMES[c] or ("character " .. c), active = c == chr }
      end
      items[#items + 1] = { "tabs", tabs, on_click = function(id) pick_chr(tonumber(string.sub(id, 2))) end }
    end
    items[#items + 1] = { "tabs", {
      { id = "stats", label = "Attributes", active = view == "stats" },
      { id = "abilities", label = "Abilities", active = view == "abilities" },
      { id = "overdrive", label = "Overdrive", active = view == "overdrive", disabled = not party },
    }, on_click = function(id)
      attr.view = id
      draw_attr()
    end }
    if view == "stats" then
      local key, s = attr.stat, who
      for n, set in ipairs(KEY_SETS) do
        local keys = set
        if not party and n == 3 then keys = { "kills" } end -- of the party's own, an aeon has its kill counter only
        if #keys > 0 then
          local tabs = {}
          for _, k in ipairs(keys) do tabs[#tabs + 1] = { id = k, label = KEY_LABELS[k], active = k == key } end
          items[#items + 1] = { "tabs", tabs, on_click = function(id)
            attr.stat = id
            draw_attr()
          end }
        end
      end
      if s then
        local row, extra, note, steps = nil, nil, nil, STEPS[key] or STAT_STEP
        if key == "hp" then
          row = { "row", "HP", comma(s.hp) .. " of " .. comma(s.max_hp), id = "value", highlight = true }
          note = "Never above the maximum; 0 is refused: it would knock the character out."
        elseif key == "mp" then
          row = { "row", "MP", comma(s.mp) .. " of " .. comma(s.max_mp), id = "value", highlight = true }
          note = "Never above the maximum."
        elseif key == "max_hp" then
          row = { "row", "Max HP (before gear)", comma(s.base_max_hp), id = "value", highlight = true }
          extra = { "row", "In the game (with gear)", comma(s.max_hp), id = "geared" }
          note = string.format("Up to %s with what is worn (9,999, or 99,999 with Break HP Limit); %s at least.",
            comma(s.limit_max_hp), comma(s.min_max_hp))
        elseif key == "max_mp" then
          row = { "row", "Max MP (before gear)", comma(s.base_max_mp), id = "value", highlight = true }
          extra = { "row", "In the game (with gear)", comma(s.max_mp), id = "geared" }
          note = string.format("Up to %s with what is worn (999, or 9,999 with Break MP Limit); %s at least.",
            comma(s.limit_max_mp), comma(s.min_max_mp))
        elseif key == "ap" then
          row = { "row", "AP", comma(s.ap), id = "value", highlight = true }
          extra = { "row", "Next S.Lv at", comma(s.next_ap), id = "next" }
          note = "Raising goes through the game's own AP routine and never levels up: set the S.Lv itself."
        elseif key == "slv" then
          row = { "row", "S.Lv", comma(s.slv), id = "value", highlight = true }
          extra = { "row", "AP / next S.Lv at", comma(s.ap) .. " / " .. comma(s.next_ap), id = "next" }
          note = "0 to 99. The AP must not already pay for the next level: lower the AP first."
        elseif key == "kills" then
          row = { "row", "Kills", comma(s.kills), id = "value", highlight = true }
          note = "The game's own counter, up to 99,999,999."
        else
          row = { "row", FULL[key] .. " (before gear)", comma(s["base_" .. key]), id = "value", highlight = true }
          extra = { "row", "In the game (with gear)", comma(s[key]), id = "geared" }
          note = string.format("255 at most, %s at least (%s).", comma(s["min_" .. key]),
            party and "the sphere grid gives it" or "Yuna's stats give it")
        end
        items[#items + 1] = row
        if extra then items[#items + 1] = extra end
        items[#items + 1] = { "text", note, size = 14, color = "muted" }
        local tabs = {}
        for _, step in ipairs(steps) do
          tabs[#tabs + 1] = { id = key .. ":" .. step, label = step == "max" and "Max" or (step == "min" and "Min" or step) }
        end
        items[#items + 1] = { "tabs", tabs, on_click = step_stat }
      end
    elseif view == "abilities" then
      local tabs, cards, page = {}, {}, nil
      if list then
        if attr.tab > #list.tabs then attr.tab = 1 end
        page = list.tabs[attr.tab]
        for i, t in ipairs(list.tabs) do
          local page_name = FULL[t.tab] or (t.tab:gsub("^%l", string.upper))
          tabs[#tabs + 1] = { id = tostring(i), label = string.format("%s (%d)", page_name, t.learned), active = i == attr.tab }
        end
        for i, a in ipairs(page.abilities) do
          local sub
          if a.learned then
            sub = a.can_forget and "click to forget" or ("stays: " .. (a.refuse or "the game keeps it"))
          elseif a.refuse then
            sub = a.refuse
          else
            sub = "click to learn"
          end
          cards[#cards + 1] = {
            badge = a.learned and "Learned" or "-",
            badge_color = a.learned and "accent" or nil,
            title = a.name,
            sub = sub,
            muted = not a.learned,
            highlight = a.learned,
          }
          if i % CHUNK == 0 then
            ffxu.yield()
            if attr.gen ~= gen then return end
          end
        end
      end
      if #tabs > 0 then
        items[#items + 1] = { "tabs", tabs, on_click = function(id)
          attr.tab = tonumber(id)
          draw_attr()
        end }
      end
      items[#items + 1] = { "text", page and (#cards == 0 and "Nothing on this page." or "Click an ability to learn or forget it. Ones a character starts with, and ones the sphere grid teaches, stay.")
        or "No ability list for this character.", size = 14, color = "muted" }
      if #cards > 0 then
        items[#items + 1] = { "cards", cards, id = "abilities", max_height = 400, on_select = function(row)
          toggle_ability(page.abilities[row])
        end }
      end
    else -- Overdrive: party members only
      local cards, current = {}, nil
      if who and who.overdrive_modes then
        for i, m in ipairs(who.overdrive_modes) do
          local using = who.overdrive_mode == m.mode
          if using then current = m end
          local sub
          if attr.od == "use" then
            sub = using and "in use" or (m.learned and "click to switch to it" or "not learned")
          elseif using then
            sub = "in use: switch to another before forgetting it"
          elseif m.learned then
            sub = "click to forget"
          elseif m.learnable then
            sub = m.left and (comma(m.left) .. " to go") or "not learned"
          else
            sub = "never learns this one"
          end
          cards[#cards + 1] = {
            badge = using and "In use" or (m.learned and "Learned" or "-"),
            badge_color = (using or m.learned) and "accent" or nil,
            title = m.name,
            sub = sub,
            muted = not m.learned,
            highlight = m.learned,
          }
        end
      end
      items[#items + 1] = { "tabs", {
        { id = "learn", label = "Learn / Forget", active = attr.od == "learn" },
        { id = "use", label = "Switch", active = attr.od == "use" },
      }, on_click = function(id)
        attr.od = id
        draw_attr()
      end }
      items[#items + 1] = { "text", current and ("Overdrive: " .. current.name .. ". Click a mode to "
        .. (attr.od == "use" and "switch to it." or "learn or forget it."))
        or "No Overdrive data for this character.", size = 14, color = "muted" }
      if #cards > 0 then
        items[#items + 1] = { "cards", cards, id = "modes", max_height = 400, on_select = function(row)
          pick_mode(who.overdrive_modes[row])
        end }
      end
    end
    ffxu.yield()
    if attr.gen ~= gen then return end
    items[#items + 1] = { "button", "Close", on_click = function()
      attr.open = false
      ffxu.ui.close(ATTR_WINDOW)
    end }
    ffxu.ui.window(ATTR_WINDOW, {
      title = "Save Editor",
      anchor = "center",
      width = 440,
      draggable = true,
      collapsible = true,
      show = "field",
      items = items,
    })
  end)
  if not ok then ffxu.log("Save Editor: could not start the attribute draw: " .. tostring(reason)) end
end

local function open_attr(view)
  attr.open = true
  attr.view = view
  attr.stats = nil
  draw_attr()
end

ffxu.menu.section("attributes", "Party & Aeons: Attributes", {
  collapsed = false,
  cheats = true,
  description = "HP, MP, their maximums and the eight stats of every character and aeon, with AP, S.Lv, kills, Overdrive modes and abilities, in a window over the game.",
})

ffxu.menu.row("attributes", "Attributes · Abilities · Overdrive", {
  {
    id = "attributes",
    label = "Attributes",
    fn = function() open_attr("stats") end,
    description = "HP, MP and their maximums (9,999 / 999 unless Break Limits are worn), the eight stats (255 at most), AP, S.Lv and kills: step buttons, the game's own limits (opens a window over the game).",
  },
  {
    id = "abilities",
    label = "Abilities",
    fn = function() open_attr("abilities") end,
    description = "Learned abilities page by page: click one to learn or forget it. Starting abilities and ones the sphere grid teaches stay.",
  },
  {
    id = "overdrive",
    label = "Overdrive",
    fn = function() open_attr("overdrive") end,
    description = "Overdrive modes learned and the one in use (party members).",
  },
}, {
  section = "attributes",
  description = "Edits the running game's save block (saved on your next in-game save).",
})

-- ---- Slice 3 (API 43): the save's equipment and its auto-abilities, in a window --------------------------------
-- Every slot in use; the edit view works one piece at a time: ability-slot strips pick the word, cards offer the
-- game's valid auto-abilities for the type (the customize list), a strip sets the slot count. Every edit is one
-- queued ffxu.cheats call; the native side owns the rules (an empty slot, an ability the type does not take, a
-- count below the abilities present) and refuses with a toast that says why. An edit to worn gear rebuilds the
-- wearer's derived stats the game's way, so they change at once.
local GEAR_WINDOW = "save-editor-gear"
local gear = { open = false, view = "list", slot = nil, index = 1, gen = 0 }
local gear_busy = false -- one edit at a time: the next press waits for the edit's answer
local gear_edited -- set below refresh(): re-reads every section and draws the window
local draw_gear

local function open_gear(slot, index)
  gear.open = true
  if slot == nil then
    gear.view = "list"
    gear.slot = nil
  else
    gear.view = "edit"
    gear.slot = slot
    if index then gear.index = index end
  end
  draw_gear()
end

-- Auto-ability ids are 0x8000-based kernel text ids, which ffxu.data.item_name does not take (it covers items only,
-- 0x2000..0x206f); the host resolves their names into ffxu.save.gear()'s ability_names map instead.
local function gear_ability_name(g, id)
  if not id or id == 0 or id == 0x00ff then return nil end
  local name = g and g.ability_names and g.ability_names[id]
  if name and name ~= "" then return name end
  return string.format("0x%04x", id)
end

local function gear_answered(result)
  gear_busy = false
  gear_edited()
end

local function gear_edit(fn)
  if gear_busy then return end
  gear_busy = true
  if not fn() then
    gear_busy = false
    draw_gear()
  end
end

draw_gear = function()
  if not gear.open then return end
  gear.gen = gear.gen + 1
  local gen, view, slot, index = gear.gen, gear.view, gear.slot, gear.index
  -- The draw is a task, a slice a frame (as slice 4's): a newer draw supersedes an older one between slices.
  local ok, reason = ffxu.task(function()
    local g = ffxu.save.gear()
    ffxu.yield()
    if gear.gen ~= gen then return end
    local items = {
      { "text", g and ("Equipment  [in use " .. (g.used or 0) .. " of " .. (g.capacity or 200) .. "]") or "  [No game loaded]",
        size = 15, color = "title" },
    }
    if view == "list" then
      local cards = {}
      if g then
        for i, row in ipairs(g.gear) do
          local ab = {}
          for j = 1, row.used do ab[#ab + 1] = gear_ability_name(g, row.abilities[j]) end
          local sub = #ab > 0 and table.concat(ab, " · ") or "no auto-abilities"
          if row.equipped_by ~= nil then
            sub = sub .. "  [worn by " .. (NAMES[row.equipped_by] or ("character " .. row.equipped_by)) .. "]"
          end
          cards[#cards + 1] = {
            badge = row.armor and "Armour" or "Weapon",
            badge_color = row.armor and nil or "accent",
            title = row.name or ("equipment " .. row.slot),
            sub = sub .. "  [" .. row.used .. "/" .. row.slots .. "]",
          }
          if i % CHUNK == 0 then
            ffxu.yield()
            if gear.gen ~= gen then return end
          end
        end
      end
      items[#items + 1] = { "text", g and "Click a piece to edit its auto-abilities and slot count." or "No gear list.",
        size = 14, color = "muted" }
      if #cards > 0 then
        items[#items + 1] = { "cards", cards, id = "gear", max_height = 400, on_select = function(r)
          local row = g and g.gear[r]
          if row then open_gear(row.slot) end
        end }
      end
    else -- edit view: one piece
      local row = nil
      if g then
        for _, r in ipairs(g.gear) do
          if r.slot == slot then row = r end
        end
      end
      if row == nil then
        items[#items + 1] = { "text", "That equipment slot is empty (the piece is gone).", size = 14, color = "muted" }
        items[#items + 1] = { "button", "Back to the list", on_click = function() open_gear() end }
      else
        items[#items + 1] = { "text", (row.name or ("equipment " .. slot)) .. (row.armor and "  [Armour]" or "  [Weapon]"),
          size = 15, color = "title" }
        local tabs = {}
        for i = 1, row.slots do
          tabs[#tabs + 1] = { id = tostring(i), label = "Slot " .. i, active = i == gear.index }
        end
        items[#items + 1] = { "tabs", tabs, on_click = function(id)
          gear.index = tonumber(id)
          draw_gear()
        end }
        local now = gear_ability_name(g, row.abilities[gear.index]) or "empty"
        items[#items + 1] = { "row", "Ability slot " .. gear.index, now, highlight = true }
        items[#items + 1] = { "button", "Clear this slot", on_click = function()
          gear_edit(function() return ffxu.cheats.save_clear_gear_ability(slot, gear.index, gear_answered) end)
        end }
        items[#items + 1] = { "text", "Click a valid auto-ability below to put it in slot " .. gear.index
          .. ". The game's customize list decides what this type takes.", size = 14, color = "muted" }
        local kind = row.armor and "armor" or "weapon"
        local valid = g and g.valid_ability_ids and g.valid_ability_ids[kind] or {}
        local cards = {}
        for i, id in ipairs(valid) do
          local in_slot = row.abilities[gear.index] == id
          cards[#cards + 1] = {
            badge = in_slot and "In slot" or "-",
            badge_color = in_slot and "accent" or nil,
            title = gear_ability_name(g, id) or ("0x%04x" .. ""),
            sub = in_slot and "in this slot" or "click to set",
            muted = in_slot,
            highlight = in_slot,
          }
          if i % CHUNK == 0 then
            ffxu.yield()
            if gear.gen ~= gen then return end
          end
        end
        if #cards > 0 then
          items[#items + 1] = { "cards", cards, id = "gear-abilities", max_height = 300, on_select = function(r)
            local id = valid[r]
            if id then
              gear_edit(function() return ffxu.cheats.save_set_gear_ability(slot, gear.index, id, gear_answered) end)
            end
          end }
        end
        local counts = {}
        for i = 1, 4 do counts[#counts + 1] = { id = tostring(i), label = tostring(i), active = i == row.slots } end
        items[#items + 1] = { "tabs", counts, on_click = function(id)
          local n = tonumber(id)
          if n and n ~= row.slots then
            gear_edit(function() return ffxu.cheats.save_set_gear_slots(slot, n, gear_answered) end)
          end
        end }
        items[#items + 1] = { "text", "Slot count: never fewer than the abilities present (" .. row.used .. " here).",
          size = 14, color = "muted" }
        items[#items + 1] = { "button", "Back to the list", on_click = function() open_gear() end }
      end
    end
    ffxu.yield()
    if gear.gen ~= gen then return end
    items[#items + 1] = { "button", "Close", on_click = function()
      gear.open = false
      ffxu.ui.close(GEAR_WINDOW)
    end }
    ffxu.ui.window(GEAR_WINDOW, {
      title = "Save Editor",
      anchor = "center",
      width = 440,
      draggable = true,
      collapsible = true,
      show = "field",
      items = items,
    })
  end)
  if not ok then ffxu.log("Save Editor: could not start the gear draw: " .. tostring(reason)) end
end

ffxu.menu.section("gear", "Equipment & Auto-Abilities", {
  collapsed = false,
  cheats = true,
  description = "Every piece of equipment in the save with its auto-abilities and slot count, in a window over the game; an edit to worn gear updates the wearer's stats at once.",
})

ffxu.menu.row("gear", "Equipment", {
  {
    id = "gear",
    label = "Gear",
    fn = function() open_gear() end,
    description = "Every equipment slot in use with its auto-abilities and slot count; click one to edit (opens a window over the game).",
  },
}, {
  section = "gear",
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
  if attr.open then draw_attr() end -- slice 2: the same for the attributes window
  if gear.open then draw_gear() end -- slice 3: the same for the gear window
end

lists_edited = function()
  refresh()
end

attr_edited = function()
  refresh()
end

gear_edited = function()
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
