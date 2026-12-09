-- Wave: plays clips/wave.clip.json (made by tools/make-wave-clip.py) in place of the motions in settings.motions.
-- The arms and chest take the clip; the legs, Hips and the walk itself stay the game's. Shown on the person stand-in
-- (--anim-standin=c001) or any model mapped to the person rig; the Classic look never plays it.

local motions = ffxu.settings.motions or { "c001:0x1040" }
local blend = tonumber(ffxu.settings.blend) or 0

for _, motion in ipairs(motions) do
  local id, why = ffxu.anim.override(motion, { asset = "clips/wave.clip.json", blend = blend, loop = true })
  if id then
    ffxu.log("wave on " .. motion .. " (id " .. id .. ")")
  else
    ffxu.log("wave refused on " .. motion .. ": " .. tostring(why))
  end
end

-- the party's motion changes, as the game plays them (once per change)
ffxu.on("motion", function(slot, motion, frame)
  ffxu.log(string.format("motion slot %d 0x%08x at frame %.1f", slot, motion, frame))
end)
