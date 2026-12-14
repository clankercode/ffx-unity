-- Airship Helper (FFXU's own Lua mod, API 17): lists all 9 discoverable airship destinations (6 Search coordinates and
-- 3 Input passwords) with live found state from the save. Shows automatically on the airship NavMap (hiku21, map 382)
-- and on the airship password screen, and can also be toggled from Esc › Mods. Every destination name and password is
-- read from the game's own localized text at run time. Unlock buttons are cheat-gated (Settings › Mods › "Allow cheat
-- mods") and applied on the game thread at the frame boundary.

local NAVMAP_ID = 382
local WINDOW_ID = "airship-helper"

local pinned = false
local show_passwords = ffxu.settings.show_passwords == true
local selected = 1
local pw_selected = 1
local window_open = false
local last_sig = ""
local last_menu_sig = ""
local cached_list = nil
local draw

local function fetch_destinations()
  local list = ffxu.airship.destinations()
  if list then cached_list = list end
  return list
end

local function list_signature(list, on_nav, pw_open, cheats_ok)
  if not list then return "none" end
  local bits = {}
  for i = 1, #list do
    local d = list[i]
    bits[i] = (d.found and "1" or "0") .. d.name
  end
  return (on_nav and "N" or "n")
    .. (pw_open and "P" or "p")
    .. (pinned and "K" or "k")
    .. (show_passwords and "W" or "w")
    .. (cheats_ok and "C" or "c")
    .. ":" .. tostring(selected) .. ":" .. tostring(pw_selected)
    .. ":" .. table.concat(bits, "|")
end

local function unlock_target(target)
  if ffxu.state.battle then
    ffxu.ui.toast("Airship Helper: not in battle")
    return
  end
  -- ffxu.cheats.unlock_airship enforces cheats = true and Allow cheat mods and logs/toasts refusals itself
  ffxu.cheats.unlock_airship(target, function()
    last_sig = ""
    local list = fetch_destinations()
    if list then
      -- refresh window on the next draw call after save flags change
      draw(true)
    end
  end)
end

local function format_row(d)
  local mark = d.found and "[✓] " or "[ ] "
  local how
  if d.method == "search" then
    how = string.format("X %d, Y %d", d.x, d.y)
  elseif show_passwords and d.password and d.password ~= "" then
    how = d.password
  else
    how = "Pw #" .. tostring(d.password_num)
  end
  return mark .. d.name .. " · " .. how
end

local function format_pw_row(d)
  local mark = d.found and "[✓] " or "[ ] "
  if show_passwords and d.password and d.password ~= "" then
    return mark .. "#" .. tostring(d.password_num) .. ": " .. d.password
  end
  return mark .. "Password #" .. tostring(d.password_num) .. " (hidden)"
end

local function format_hint(d)
  if not d then return "" end
  if d.method == "search" then
    return d.found
      and string.format("%s: found (Search X %d, Y %d).", d.name, d.x, d.y)
      or string.format("Search at X %d, Y %d on the world map.", d.x, d.y)
  end
  if show_passwords and d.password and d.password ~= "" then
    return (d.found and (d.name .. ": found · Password #") or (d.name .. " · Password #"))
      .. tostring(d.password_num) .. ": " .. d.password
  end
  return d.found
    and (d.name .. ": found (Password #" .. tostring(d.password_num) .. ").")
    or (d.name .. ": needs Password #" .. tostring(d.password_num) .. " (click Show passwords).")
end

draw = function(force)
  local s = ffxu.state
  local on_nav = s.map == NAVMAP_ID
  local pw_open = s.password_entry == true
  local want = on_nav or pw_open or pinned

  if not want then
    if window_open then
      ffxu.ui.close(WINDOW_ID)
      window_open = false
      last_sig = ""
    end
    return
  end

  local list = fetch_destinations()
  if not list or #list == 0 then
    if window_open then
      ffxu.ui.close(WINDOW_ID)
      window_open = false
      last_sig = ""
    end
    return
  end

  if selected < 1 or selected > #list then selected = 1 end
  local cheats_ok = ffxu.cheats.allowed() == true
  local sig = list_signature(list, on_nav, pw_open, cheats_ok)
  if not force and window_open and sig == last_sig then return end
  last_sig = sig
  window_open = true

  local found_count = 0
  local rows = {}
  local pw_entries = {}
  local pw_found = 0
  for i = 1, #list do
    local d = list[i]
    if d.found then found_count = found_count + 1 end
    if d.method == "password" then
      pw_entries[#pw_entries + 1] = d
      if d.found then pw_found = pw_found + 1 end
    end
    rows[i] = format_row(d)
  end
  local remaining = #list - found_count

  local display_rows, cur, cur_selected, on_row_select, title, unlock_one_label
  if pw_open and #pw_entries > 0 then
    if pw_selected < 1 or pw_selected > #pw_entries then pw_selected = 1 end
    display_rows = {}
    for i = 1, #pw_entries do display_rows[i] = format_pw_row(pw_entries[i]) end
    cur = pw_entries[pw_selected]
    cur_selected = pw_selected
    on_row_select = function(idx)
      if idx ~= pw_selected then
        pw_selected = idx
        draw(true)
      end
    end
    title = string.format("Airship Passwords (%d/%d)", pw_found, #pw_entries)
    unlock_one_label = "Unlock Password #" .. tostring(cur.password_num)
  else
    display_rows = rows
    cur = list[selected]
    cur_selected = selected
    on_row_select = function(idx)
      if idx ~= selected then
        selected = idx
        draw(true)
      end
    end
    title = string.format("Airship Destinations (%d/%d)", found_count, #list)
    unlock_one_label = "Unlock: " .. cur.name
  end

  local unlock_all_label = remaining > 0
    and string.format("Unlock all (%d left)", remaining)
    or "Unlock all (all found)"

  local items = {
    {
      "list",
      display_rows,
      id = "dest-list",
      selected = cur_selected,
      on_select = on_row_select,
    },
    { "space", 4 },
    { "text", format_hint(cur), id = "hint", size = 13, color = cur.found and "good" or "gold" },
    { "space", 4 },
    {
      "button",
      unlock_one_label,
      id = "unlock-one",
      color = "gold",
      on_click = function()
        unlock_target(cur.id)
      end,
    },
    {
      "button",
      unlock_all_label,
      id = "unlock-all",
      color = "accent",
      on_click = function()
        unlock_target("all")
      end,
    },
    {
      "button",
      show_passwords and "Hide passwords" or "Show passwords",
      id = "toggle-pw",
      on_click = function()
        show_passwords = not show_passwords
        draw(true)
      end,
    },
  }

  if pinned and not on_nav and not pw_open then
    items[#items + 1] = {
      "button",
      "Close window",
      id = "close-win",
      on_click = function()
        pinned = false
        draw(true)
      end,
    }
  end

  if not cheats_ok then
    items[#items + 1] = {
      "text",
      "Allow cheat mods in Settings › Mods to unlock.",
      size = 12,
      color = "muted",
    }
  end

  ffxu.ui.window(WINDOW_ID, {
    title = title,
    anchor = "top_right",
    area = "safe",
    x = 0,
    y = 76,
    width = pw_open and 256 or 368,
    show = { "field", "password" },
    items = items,
  })
end

-- ---- Esc › Mods menu -----------------------------------------------------------------------

ffxu.menu.section("airship-helper", "Airship Helper", {
  collapsed = false,
  description = "Toggle the discoverable airship destinations helper window and password display.",
})
ffxu.menu.section("airship-unlocks", "Airship Unlocks (Cheat)", {
  collapsed = false,
  description = "Unlock hidden Search and Password airship destinations (requires Allow cheat mods).",
})

ffxu.menu.action("toggle-window", "Show / Hide Airship Helper window", function()
  pinned = not pinned
  draw(true)
end, {
  section = "airship-helper",
  description = "Show or hide the Airship Destinations helper window outside the airship screen.",
})

ffxu.menu.action("toggle-passwords", "Show / Hide airship passwords", function()
  show_passwords = not show_passwords
  draw(true)
end, {
  section = "airship-helper",
  description = "Show or hide the localized passwords in the Airship Destinations helper.",
})

ffxu.menu.action("unlock-all", "Unlock all discoverable destinations", function()
  unlock_target("all")
end, {
  section = "airship-unlocks",
  description = "Unlock all 9 discoverable Search and Password destinations at once.",
})

local function register_destination_rows()
  local list = fetch_destinations() or cached_list
  if not list or #list == 0 then return end
  local names = {}
  for i = 1, #list do names[i] = list[i].name end
  local sig = table.concat(names, "|")
  if sig == last_menu_sig then return end
  last_menu_sig = sig

  local search_btns, pw_btns = {}, {}
  for i = 1, #list do
    local d = list[i]
    local target_id = d.id
    local desc = d.method == "search"
      and string.format("Unlock %s (Search X %d, Y %d).", d.name, d.x, d.y)
      or ("Unlock " .. d.name .. " (Password #" .. tostring(d.password_num) .. ").")
    local btn = {
      id = target_id,
      label = d.name,
      fn = function() unlock_target(target_id) end,
      description = desc,
    }
    if d.method == "search" then
      search_btns[#search_btns + 1] = btn
    else
      pw_btns[#pw_btns + 1] = btn
    end
  end
  if #search_btns > 0 then
    ffxu.menu.row("unlock-search", "Search", search_btns, {
      section = "airship-unlocks",
      description = "Unlock one Search coordinate destination.",
    })
  end
  if #pw_btns > 0 then
    ffxu.menu.row("unlock-password", "Passwords", pw_btns, {
      section = "airship-unlocks",
      description = "Unlock one Password destination.",
    })
  end
end

-- ---- Settings › Mods declarative option ----------------------------------------------------

ffxu.ui.settings({
  {
    key = "show_passwords",
    kind = "bool",
    label = "Show passwords",
    description = "Display localized airship passwords in the helper window.",
    default = false,
    on_change = function(_, val)
      show_passwords = val == true
      draw(true)
    end,
  },
})

register_destination_rows()
draw(true)

ffxu.on("map_loaded", function()
  register_destination_rows()
  draw(true)
end)

ffxu.on("update", function()
  local s = ffxu.state
  local on_nav = s.map == NAVMAP_ID
  local pw_open = s.password_entry == true
  if on_nav or pw_open or pinned or window_open then
    draw(false)
  end
end)
