-- Blitz Scorers Editor (FFXU's own Lua mod, API 23): shows the active Spira League or Yevon Cup top scorers table
-- under Esc › Mods (in a match, at half-time, on the stadium menu, or on the field) and provides inline buttons
-- (-1, +1, -5, +5, 0) to adjust each scorer's saved competition goal tally through ffxu.cheats.set_blitz_goals.
-- Edits are applied on the game thread at the next frame boundary and refused while Settings › Mods › "Allow cheat
-- mods" is off, in battle, in the sphere grid, during a room change, while saving, or before Luca blitzball unlocks.

local SHORT_TEAMS = {
  ["Besaid Aurochs"] = "Aurochs",
  ["Luca Goers"] = "Goers",
  ["Kilika Beasts"] = "Beasts",
  ["Al Bhed Psyches"] = "Psyches",
  ["Ronso Fangs"] = "Fangs",
  ["Guado Glories"] = "Glories",
  ["Free"] = "Free",
}

local GOAL_MAX = 9999
local MAX_ROWS = 10
local SEC_CONTROLS = "competition"
local SEC_SCORERS = "scorers"

local comp_mode = "auto"
local last_live_version = -1
local last_sig = ""
local shown_rows = 0

local function short_team(name)
  if name == nil or name == "" then return "" end
  return SHORT_TEAMS[name] or name
end

local function comp_title(sc)
  if sc == nil then
    if comp_mode == "league" then return "Spira League Top Scorers (inactive)" end
    if comp_mode == "tournament" then return "Yevon Cup Top Scorers (inactive)" end
    return "Top Scorers (no active competition)"
  end
  local name = sc.competition == "league" and "League" or "Cup"
  local round_part = (sc.round ~= nil and sc.round > 0) and (" R" .. tostring(sc.round)) or ""
  local where = sc.in_match and "in match"
    or (sc.half_time and "half-time"
    or (sc.in_setup and "setup" or "saved"))
  return string.format("%s%s Top Scorers (%s)", name, round_part, where)
end

local function make_sig(sc)
  if sc == nil then return "nil:" .. comp_mode end
  local parts = {
    comp_mode,
    tostring(sc.competition),
    tostring(sc.round),
    tostring(sc.in_match),
    tostring(sc.in_setup),
    tostring(sc.half_time),
    tostring(#sc.rows),
  }
  for i = 1, math.min(#sc.rows, MAX_ROWS) do
    local r = sc.rows[i]
    parts[#parts + 1] = string.format("%d:%d:%s:%s:%d:%d:%d",
      r.rank or 0, r.player or -1, r.name or "", r.team or "",
      r.goals or 0, r.saved_goals or 0, r.match_goals or 0)
  end
  return table.concat(parts, "|")
end

local function clear_scorer_rows()
  for i = 1, shown_rows do
    ffxu.menu.remove("scorer-" .. i)
  end
  shown_rows = 0
  ffxu.menu.remove("scorer-empty")
end

local rebuild

local function apply_goals(comp, player, current_saved, target)
  local clamped = math.max(0, math.min(GOAL_MAX, target))
  if clamped == current_saved and current_saved == 0 then
    ffxu.ui.toast("Blitz Scorers Editor: saved is already 0")
    return
  end
  ffxu.cheats.set_blitz_goals(comp, player, clamped, function()
    rebuild(true)
  end)
end

local function register_controls()
  local mode_label = comp_mode == "auto" and "Auto"
    or (comp_mode == "league" and "League" or "Cup")
  ffxu.menu.section(SEC_CONTROLS, "Competition (" .. mode_label .. ")", {
    collapsed = false,
    description = "Pick which blitzball competition to view and edit, or refresh the table.",
  })
  ffxu.menu.row("comp-pick", "View", {
    {
      id = "auto",
      label = comp_mode == "auto" and "[Auto]" or "Auto",
      description = "Show the active League or Cup automatically.",
      fn = function() comp_mode = "auto"; rebuild(true) end,
    },
    {
      id = "league",
      label = comp_mode == "league" and "[League]" or "League",
      description = "Show Spira League top scorers.",
      fn = function() comp_mode = "league"; rebuild(true) end,
    },
    {
      id = "tournament",
      label = comp_mode == "tournament" and "[Cup]" or "Cup",
      description = "Show Yevon Cup tournament top scorers.",
      fn = function() comp_mode = "tournament"; rebuild(true) end,
    },
    {
      id = "refresh",
      label = "Refresh",
      description = "Re-read the competition top scorers from the save.",
      fn = function() rebuild(true) end,
    },
  }, {
    section = SEC_CONTROLS,
    description = "Switch between Auto, Spira League, and Yevon Cup.",
  })
end

rebuild = function(force)
  local sc = ffxu.blitz.competition_scorers(comp_mode)
  local sig = make_sig(sc)
  if not force and sig == last_sig then
    return
  end
  last_sig = sig

  register_controls()

  ffxu.menu.section(SEC_SCORERS, comp_title(sc), {
    collapsed = false,
    description = "Adjust a player's saved competition goals (live match goals stay untouched).",
  })

  if sc == nil then
    clear_scorer_rows()
    ffxu.menu.action("scorer-empty", "No active League or Cup found", function()
      rebuild(true)
    end, {
      section = SEC_SCORERS,
      description = "Load a post-Luca save with an active League or Tournament (or switch View above).",
    })
    return
  end

  ffxu.menu.remove("scorer-empty")
  local n = math.min(#sc.rows, MAX_ROWS)
  if n == 0 then
    clear_scorer_rows()
    ffxu.menu.action("scorer-empty", "No goals scored yet", function()
      rebuild(true)
    end, {
      section = SEC_SCORERS,
      description = "No player has scored in this competition yet.",
    })
    return
  end

  local comp = sc.competition
  for i = 1, n do
    local r = sc.rows[i]
    local player = r.player
    local total = r.goals or 0
    local live = r.match_goals or 0
    local saved = r.saved_goals or math.max(0, total - live)
    local team = short_team(r.team)
    local who = team ~= ""
      and string.format("%d. %s (%s)", r.rank, r.name, team)
      or string.format("%d. %s", r.rank, r.name)
    local label = live > 0
      and string.format("%s — %d (%d+%d)", who, total, saved, live)
      or string.format("%s — %d", who, total)
    local desc = live > 0
      and string.format("%s (#%d): %d total (%d saved + %d this match). Edits change saved goals.", r.name, player, total, saved, live)
      or string.format("%s (#%d): %d saved goals.", r.name, player, saved)

    ffxu.menu.row("scorer-" .. i, label, {
      {
        id = "m1",
        label = "-1",
        description = string.format("Decrease %s's saved goals from %d to %d.", r.name, saved, math.max(0, saved - 1)),
        fn = function() apply_goals(comp, player, saved, saved - 1) end,
      },
      {
        id = "p1",
        label = "+1",
        description = string.format("Increase %s's saved goals from %d to %d.", r.name, saved, math.min(GOAL_MAX, saved + 1)),
        fn = function() apply_goals(comp, player, saved, saved + 1) end,
      },
      {
        id = "m5",
        label = "-5",
        description = string.format("Decrease %s's saved goals by 5 (to %d).", r.name, math.max(0, saved - 5)),
        fn = function() apply_goals(comp, player, saved, saved - 5) end,
      },
      {
        id = "p5",
        label = "+5",
        description = string.format("Increase %s's saved goals by 5 (to %d).", r.name, math.min(GOAL_MAX, saved + 5)),
        fn = function() apply_goals(comp, player, saved, saved + 5) end,
      },
      {
        id = "zero",
        label = "0",
        description = string.format("Reset %s's saved goals to 0.", r.name),
        fn = function() apply_goals(comp, player, saved, 0) end,
      },
    }, {
      section = SEC_SCORERS,
      description = desc,
    })
  end

  for i = n + 1, shown_rows do
    ffxu.menu.remove("scorer-" .. i)
  end
  shown_rows = n
end

-- Zero steady-state work outside matches: only re-read on live scorer version bumps, menu opens, or room loads.
ffxu.on("update", function()
  local ver = ffxu.blitz.scorers_version()
  if ver ~= last_live_version then
    last_live_version = ver
    rebuild(false)
  end
end)

ffxu.on("menu_open", function() rebuild(false) end)
ffxu.on("room_enter", function() last_live_version = -1; rebuild(false) end)
ffxu.on("map_loaded", function() last_live_version = -1; rebuild(false) end)

rebuild(true)
