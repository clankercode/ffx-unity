-- Blitzball top scorers (FFXU's own Lua mod, API 21):
--   1. Half-time / team set-up card: adds a "Top Scorers" section (top 5, Besaid Aurochs highlighted) to BlitzCards.
--   2. In-match HUD (League & Tournament only): opens a compact bottom-right "Top Scorers" window (top 5) using the
--      blitz card style (Remastered blitz-card look, Classic square game-window look) with HUD avoidance so it never
--      covers the radar, TIME/score box, minimap, play menu, or technique card.
-- Hidden in exhibition matches, the Luca story match, the tutorial, the main stadium menu, and outside blitzball.
-- Uses ffxu.blitz.scorers_version() so steady-state frames do zero table reads and zero allocations.

local WINDOW_ID = "blitz-top-scorers"
local SECTION_ID = "top-scorers"
local MAX_ROWS = 5

local SHORT_TEAMS = {
  ["Besaid Aurochs"] = "Aurochs",
  ["Luca Goers"] = "Goers",
  ["Kilika Beasts"] = "Beasts",
  ["Al Bhed Psyches"] = "Psyches",
  ["Ronso Fangs"] = "Fangs",
  ["Guado Glories"] = "Glories",
  ["Free"] = "Free",
}

local last_version = -1
local window_open = false
local section_open = false

local function short_team(name)
  if name == nil or name == "" then return "" end
  local s = SHORT_TEAMS[name]
  if s ~= nil then return s end
  if #name > 10 then return string.sub(name, 1, 9) .. "." end
  return name
end

local function close_window()
  if window_open then
    ffxu.ui.close(WINDOW_ID)
    window_open = false
  end
end

local function clear_section()
  if section_open then
    ffxu.blitz.clear_card_section(SECTION_ID)
    section_open = false
  end
end

local function format_label(r)
  local team = short_team(r.team)
  if team ~= "" then
    return string.format("%d. %s (%s)", r.rank, r.name, team)
  end
  return string.format("%d. %s", r.rank, r.name)
end

local function competition_title(sc)
  if sc.competition == "league" then
    if sc.round ~= nil and sc.round > 0 then
      return "Top Scorers · League R" .. tostring(sc.round)
    end
    return "Top Scorers · League"
  end
  return "Top Scorers · Cup"
end

local function refresh()
  local ver = ffxu.blitz.scorers_version()
  if ver == last_version then
    return
  end
  last_version = ver

  if ver == 0 then
    close_window()
    clear_section()
    return
  end

  local sc = ffxu.blitz.scorers()
  if sc == nil then
    close_window()
    clear_section()
    return
  end

  local title = competition_title(sc)
  local n = math.min(#sc.rows, MAX_ROWS)

  if sc.in_setup then
    close_window()
    local card_rows = {}
    for i = 1, n do
      local r = sc.rows[i]
      card_rows[i] = {
        label = format_label(r),
        value = tostring(r.goals),
        highlight = r.ours == true,
      }
    end
    ffxu.blitz.set_card_section(SECTION_ID, {
      title = title,
      empty = "No goals yet",
      standalone = sc.half_time == true,
      rows = card_rows,
    })
    section_open = true
  else
    clear_section()
  end

  if sc.in_match then
    local items = {}
    if n == 0 then
      items[1] = { "text", "No goals yet", size = 13, color = "muted" }
    else
      for i = 1, n do
        local r = sc.rows[i]
        items[i] = {
          "row",
          format_label(r),
          tostring(r.goals),
          size = 13,
          highlight = r.ours == true,
        }
      end
    end
    ffxu.ui.window(WINDOW_ID, {
      title = title,
      anchor = "bottom_right",
      show = "field",
      style = "blitz",
      avoid_hud = true,
      items = items,
    })
    window_open = true
  else
    close_window()
  end
end

ffxu.on("update", refresh)
ffxu.on("room_enter", function()
  last_version = -1
  refresh()
end)

-- Sync immediately on load / hot-reload.
refresh()
