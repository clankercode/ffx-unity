-- Room Flags (FFXU's own Lua mod, API 34, lane B445):
-- Lists the running room's door, gate and lift flags: the save bytes (g_SaveData + offset) its event script tests
-- before it opens, closes, moves or hides a map object, read by FFXU from the room's own script. Each row shows the
-- flag's value and offers the values the script compares it with; "& reload" re-enters the room by the entrance the
-- player came in by, so the room's scripts place the object anew (a gate the game closed behind you opens again).
-- Edit rows declare `cheats = true` so Esc › Mods keeps them collapsed and greyed while "Allow cheat mods" is off.
-- No per-frame work: reads ffxu.save.room_flags() on load, map_loaded, an edit's answer, or Refresh.

local MAX_ROWS = 30 -- 32 actions per mod: Refresh + 30 flag rows + one "more" note
local MAX_VALUES = 3 -- 2 buttons a value (set, set & reload): 6 of the 8 a row may hold

ffxu.menu.section("room", "Room", {
  collapsed = false,
  cheats = false,
  description = "The room the game is in and the flags its event script tests before a door, gate or lift moves.",
})
ffxu.menu.section("flags", "Door, Gate and Lift Flags", {
  collapsed = false,
  cheats = true,
  description = "Set a flag, or set it and re-enter the room so its scripts place the door again. Saved by your next in-game save.",
})

local shown = {}
local refresh

local function after_edit()
  refresh()
end

local function reader_text(r)
  local who = "w" .. tostring(r.worker) .. " " .. r.kind
  if r.object ~= nil then who = who .. " (map group " .. tostring(r.object) .. ")" end
  local effects = {}
  for _, e in ipairs(r.effects) do effects[#effects + 1] = e end
  if #effects == 0 then return who .. " tests it " .. r.when end
  return who .. " when " .. r.when .. ": " .. table.concat(effects, ", ")
end

local function writer_text(f)
  if #f.writers == 0 then return "nothing in this room sets it" end
  local parts = {}
  for _, w in ipairs(f.writers) do
    local v = (w.value ~= nil) and tostring(w.value) or "a computed value"
    parts[#parts + 1] = "w" .. tostring(w.worker) .. " " .. w.kind .. " sets " .. v
  end
  local text = table.concat(parts, "; ")
  if f.one_way then text = text .. " (never cleared in this room)" end
  return text
end

local function flag_row(rf, f)
  local at = string.format("save+0x%x", f.save_offset)
  local value = (f.value ~= nil) and tostring(f.value) or "?"
  local label = f.label .. " · " .. at .. " = " .. value
  if f.one_way then label = label .. " · one-way" end
  local buttons = {}
  local n = 0
  for _, v in ipairs(f.values) do
    if n >= MAX_VALUES then break end
    n = n + 1
    local target = v
    buttons[#buttons + 1] = {
      id = "set-" .. tostring(target),
      label = "Set " .. tostring(target),
      fn = function() ffxu.cheats.save_set_room_flag(rf.map, f.save_offset, target, false, after_edit) end,
      description = "Write " .. tostring(target) .. " to " .. at .. ". The room shows it when you next enter it.",
    }
    buttons[#buttons + 1] = {
      id = "reload-" .. tostring(target),
      label = "Set " .. tostring(target) .. " & reload",
      fn = function() ffxu.cheats.save_set_room_flag(rf.map, f.save_offset, target, true, after_edit) end,
      description = "Write " .. tostring(target) .. " to " .. at .. " and re-enter the room by entrance "
        .. tostring(rf.entrance) .. " so its scripts place the object again.",
    }
  end
  local readers = {}
  for _, r in ipairs(f.readers) do readers[#readers + 1] = reader_text(r) end
  local desc = at .. " (script var offset " .. string.format("0x%x", f.var_offset) .. "): "
    .. table.concat(readers, "; ") .. ". " .. writer_text(f) .. "."
  return label, buttons, desc
end

refresh = function()
  local rf = ffxu.save.room_flags()
  local keep = {}
  local status
  if rf == nil then
    status = "Refresh  [No game loaded]"
  elseif not rf.ready then
    status = "Refresh  [Room " .. tostring(rf.map) .. ": " .. tostring(rf.reason) .. "]"
  else
    status = string.format("Refresh  [Room %d %s, entrance %s: %d flag%s]", rf.map, rf.event,
      tostring(rf.entrance), #rf.flags, #rf.flags == 1 and "" or "s")
  end
  ffxu.menu.action("refresh", status, function() refresh() end, {
    section = "room",
    description = "Re-read the room's flags from its running event script and the save block.",
  })
  if rf ~= nil and rf.ready then
    for i, f in ipairs(rf.flags) do
      if i > MAX_ROWS then
        local id = "more"
        ffxu.menu.action(id, string.format("… %d more flags not shown", #rf.flags - MAX_ROWS), function() refresh() end, {
          section = "flags",
          description = "This room tests more flags than one page shows; ffxu.save.room_flags() lists them all.",
        })
        keep[id] = true
        break
      end
      local id = string.format("flag-%x", f.save_offset)
      local label, buttons, desc = flag_row(rf, f)
      ffxu.menu.row(id, label, buttons, { section = "flags", description = desc })
      keep[id] = true
    end
  end
  for id in pairs(shown) do
    if not keep[id] then ffxu.menu.remove(id) end
  end
  shown = keep
end

refresh()

-- Refresh when a room loads (also after "& reload") or Esc opens; no per-frame listener.
ffxu.on("map_loaded", function()
  refresh()
end)

ffxu.on("menu_open", function(kind)
  if kind == "pc" then
    refresh()
  end
end)
