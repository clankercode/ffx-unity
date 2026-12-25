-- The one owner of ffxu.encounters.set (API 63). FFXU keeps a single "no random battles" for the whole mod, but two parts
-- of it want one: a guest who walks with the host (lib/follow.lua), and visible fiends that stand in for the random battles
-- (lib/fiends.lua). If each called FFXU itself, the first to stop wanting it would give the battles back to both.
--
-- Each part gets a face of its own with ffxu.encounters' calls. set(false) there is "I want none" and always asks the game
-- (FFXU lets go of the switch without a word when the player turns network mods off, so asking again has to be a real
-- question). set(true) is "I do not mind any more": the game gets its battles back only once nobody wants them gone.
local quiet = {}
quiet.__index = quiet

-- encounters: ffxu.encounters, or nil in an FFXU without it: then share() gives nil too, and each part says so itself.
function quiet.new(encounters) return setmetatable({ encounters = encounters, wants = {} }, quiet) end

-- Does anybody want no random battles now?
function quiet:wanted() return next(self.wants) ~= nil end

-- What a part asked for. Answers as FFXU does: true, or false and why. A refused "none" is not counted: FFXU has no wish of
-- ours then, and the part asks again.
local function set(self, who, on)
  if on then
    self.wants[who] = nil
    if self:wanted() then return true end
    return self.encounters.set(true)
  end
  local ok, why = self.encounters.set(false)
  self.wants[who] = ok and true or nil
  return ok, why
end

-- The face of one part, by its name.
function quiet:share(who)
  local encounters = self.encounters
  if not encounters then return nil end
  return setmetatable({ set = function(on) return set(self, who, on) end }, { __index = encounters })
end

return quiet
