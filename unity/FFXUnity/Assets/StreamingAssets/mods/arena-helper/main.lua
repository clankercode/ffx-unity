-- Arena helper (FFXU's own Lua mod, API 52): main.lua declares the mod's two settings and loads the
-- parts. window.lua is the resizable Arena window (Regions / Species / Creations tabs); counter.lua is
-- the small Region counter chip under the minimap. Both hide in battle, cutscenes and full-screen
-- menus (show = "field"), come back where they were left (remember), and are purely event-driven:
-- arena_region_changed and captures_changed redraw them, plus one draw here as the mod loads or
-- reloads (the state is pushed before a mod's chunks run, so the arena list may be known already).
-- No update or frame handler, no per-update work, no toasts.
--
-- main.lua requires the parts before declaring the settings: the saved setting values exist when a
-- mod's chunks run, so each part reads its own at load (the same order capture-helper uses).

local window_mod = require("window")
local counter = require("counter")

ffxu.ui.settings({
  {
    key = "window", label = "Arena window", kind = "bool", default = false,
    description = "A resizable window listing the monster arena: regions, species and the arena's own creations, "
      .. "with capture counts (a region is done only when every fiend has 10/10).",
    on_change = function(_, value) window_mod(value) end,
  },
  {
    key = "counter", label = "Region counter", kind = "bool", default = false,
    description = "A small chip under the minimap with the current region's name and its done/total count "
      .. "(fiends at 10/10).",
    on_change = function(_, value) counter(value) end,
  },
})
