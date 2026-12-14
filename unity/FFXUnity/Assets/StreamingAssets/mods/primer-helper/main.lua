-- Primer Helper (FFXU's own Lua mod, API 18): scans every save FFXU can see (both books' slots, whatever their number,
-- the autosaves and the quick saves) for the 26 Al Bhed primers, shows the primers known now, the missing ones (Primer
-- I..XXVI) and which save holds each, and with cheat mods allowed learns them the way picking a primer up does. The
-- window shows on the compilation sphere's own screen (the game's list stops at slot 199) and can be toggled from
-- Esc › Mods. The scan reads 4 bytes of each save and writes nothing.

local WINDOW_ID = "primer-helper"
local LINE = 8            -- primers a line
local MOST_ROWS = 8       -- saves listed; more go into one "... more saves" row

local pinned = false
local scanning = false
local result = nil        -- ffxu.primers.last()
local selected = 1
local window_open = false
local last_known, last_scanning, last_cheats, last_pinned, last_on_sphere = -1, false, false, false, nil
local last_result = false
local draw

local function learn(target)
  -- ffxu.cheats.learn_primers enforces cheats = true and Allow cheat mods, and logs and toasts refusals itself
  ffxu.cheats.learn_primers(target, function() draw(false) end)
end

local function start_scan()
  local ok, why = ffxu.primers.scan()
  if not ok then
    ffxu.ui.toast("Primer Helper: " .. tostring(why))
    return
  end
  scanning = true
  draw(true)
end

draw = function(force)
  local s = ffxu.state
  local on_sphere = s.compilation_sphere == true
  if not pinned and not on_sphere then
    if window_open then
      ffxu.ui.close(WINDOW_ID)
      window_open = false
    end
    return
  end
  local list = ffxu.primers.list()
  local known = ffxu.primers.known()
  if not list or not known then
    if window_open then
      ffxu.ui.close(WINDOW_ID)
      window_open = false
    end
    return
  end
  local cheats_ok = ffxu.cheats.allowed() == true
  if not force and window_open and known == last_known and scanning == last_scanning and cheats_ok == last_cheats
    and pinned == last_pinned and on_sphere == last_on_sphere and result == last_result then
    return
  end
  last_known, last_scanning, last_cheats, last_pinned, last_on_sphere = known, scanning, cheats_ok, pinned, on_sphere
  last_result = result
  window_open = true

  local missing, missing_count = {}, 0
  for i = 1, 26 do
    if not list[i].known then
      missing_count = missing_count + 1
      missing[missing_count] = i
    end
  end

  local items = {}
  local function line(text, id, color, size)
    local item = { "text", text, id = id }
    if color then item.color = color end
    if size then item.size = size end
    items[#items + 1] = item
  end
  local function numerals(nums, from, to)
    local parts = {}
    for i = from, to do parts[#parts + 1] = list[nums[i]].numeral end
    return table.concat(parts, ", ")
  end

  if missing_count == 0 then
    line("All 26 primers known.", "status", "good")
  else
    local at = 1
    while at <= missing_count do
      local to = math.min(at + LINE - 1, missing_count)
      line((at == 1 and "Missing: " or "") .. numerals(missing, at, to), "missing" .. at)
      at = to + 1
    end
  end

  -- one row a save that holds a missing primer (the list FFXU scanned; the game's own list stops at slot 199)
  local gain = 0
  local per_save = {}
  if result and not result.error then
    local by_save = {}
    for i = 1, missing_count do
      local holders = result.holders[missing[i]]
      if holders and #holders > 0 then
        gain = gain + 1
        for _, idx in ipairs(holders) do
          local row = by_save[idx]
          if not row then
            row = { index = idx, count = 0, nums = {} }
            by_save[idx] = row
            per_save[#per_save + 1] = row
          end
          row.count = row.count + 1
          row.nums[#row.nums + 1] = missing[i]
        end
      end
    end
    table.sort(per_save, function(a, b)
      if a.count ~= b.count then return a.count > b.count end
      return a.index < b.index
    end)
  end

  local rows = {}
  for i = 1, math.min(#per_save, MOST_ROWS) do
    rows[i] = string.format("%s (%d)", result.saves[per_save[i].index].name, per_save[i].count)
  end
  if #per_save > MOST_ROWS then
    rows[#rows + 1] = string.format("... %d more saves", #per_save - MOST_ROWS)
  end
  if selected < 1 or selected > #rows then selected = 1 end

  local function hint_lines()
    local row = per_save[selected]
    if not row then return { "Every save that holds a primer you are missing is listed here, most first." } end
    local lines, at = {}, 1
    local prefix = result.saves[row.index].name .. " holds Primer "
    while at <= #row.nums do
      local to = math.min(at + LINE - 1, #row.nums)
      local text = numerals(row.nums, at, to)
      lines[#lines + 1] = prefix == "" and text or prefix .. text
      prefix = ""
      at = to + 1
    end
    return lines
  end

  items[#items + 1] = { "space", 4 }
  if scanning then
    line("Scanning every save…", "scanstate", "muted")
  elseif not result then
    line("Your saves were not scanned yet.", "scanstate", "muted")
  elseif result.error then
    line("The scan failed: " .. string.sub(tostring(result.error), 1, 90), "scanstate", "gold")
  elseif missing_count == 0 then
    -- every primer is known: nothing to look for
  elseif gain == 0 then
    line("No scanned save holds a primer you are missing.", "scanstate", "muted")
  else
    items[#items + 1] = {
      "list",
      rows,
      id = "saves",
      selected = selected,
      on_select = function(i)
        if i ~= selected then
          selected = i
          draw(true)
        end
      end,
    }
    items[#items + 1] = { "space", 4 }
    for i, l in ipairs(hint_lines()) do line(l, "held" .. i, nil, 13) end
  end

  if not scanning then
    items[#items + 1] = { "space", 4 }
    items[#items + 1] = {
      "button",
      result and "Scan all my saves again" or "Scan all my saves",
      id = "scan",
      on_click = start_scan,
    }
  end
  if result and not result.error and gain > 0 then
    items[#items + 1] = {
      "button",
      string.format("Learn all primers from my saves (%d)", gain),
      id = "learn-saves",
      color = "gold",
      on_click = function()
        learn("scanned")
      end,
    }
  end
  if missing_count > 0 then
    items[#items + 1] = {
      "button",
      string.format("Learn all 26 (%d left)", missing_count),
      id = "learn-all",
      color = "accent",
      on_click = function()
        learn("all")
      end,
    }
  end
  if pinned and not on_sphere then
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
    line("Allow cheat mods in Settings › Mods to learn.", "cheatnote", "muted", 12)
  end

  ffxu.ui.window(WINDOW_ID, {
    title = string.format("Al Bhed Primers (%d/26)", 26 - missing_count),
    anchor = "top_right",
    area = "safe",
    x = 0,
    y = 76,
    width = 376,
    show = { "field", "sphere" },
    items = items,
  })
end

-- ---- Esc › Mods menu -----------------------------------------------------------------------

ffxu.menu.section("primer-helper", "Primer Helper", {
  collapsed = false,
  description = "The Al Bhed primers known and missing, and which of your saves holds each.",
})
ffxu.menu.section("primer-learn", "Learn Primers (Cheat)", {
  collapsed = false,
  description = "Learn Al Bhed primers the way picking them up does (requires Allow cheat mods).",
})

ffxu.menu.action("toggle-window", "Show / Hide Primer Helper window", function()
  pinned = not pinned
  draw(true)
end, {
  section = "primer-helper",
  description = "Show or hide the primer window outside the compilation sphere's own screen.",
})

ffxu.menu.action("scan-saves", "Scan all my saves for primers", function()
  start_scan()
end, {
  section = "primer-helper",
  description = "Read the primers in every save (4 bytes each); nothing is written.",
})

ffxu.menu.action("learn-saves", "Learn all primers from my saves", function()
  learn("scanned")
end, {
  section = "primer-learn",
  description = "Learn every primer any of your saves holds (scan first).",
})

ffxu.menu.action("learn-all", "Learn all 26 primers", function()
  learn("all")
end, {
  section = "primer-learn",
  description = "Learn Primer I to XXVI.",
})

-- ---- Events: the window is redrawn only when something changed --------------------------------------------

ffxu.on("primers_scanned", function()
  scanning = false
  result = ffxu.primers.last()
  selected = 1
  draw(true)
end)

ffxu.on("primers_changed", function()
  draw(false)
end)

ffxu.on("menu_close", function()
  draw(false)
end)

draw(true)
