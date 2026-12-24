-- A player's colour as words can be read in it. Everybody picks their own, and near black or a deep blue cannot be read on the
-- chat window or on the dark plate of a figure's name.
local ink = {}

-- The least brightness (relative luminance, linear, 0 to 1): a contrast of 4.5 to 1 on the window's ground, #0d242d. Every
-- colour of the relay's palette has it (purple with little to spare), so those stay as they are.
ink.LEAST = 0.2442
local LINEAR, RED, GREEN, BLUE = {}, 0.2126, 0.7152, 0.0722
for i = 0, 255 do
  local v = i / 255
  LINEAR[i] = v <= 0.04045 and v / 12.92 or ((v + 0.055) / 1.055) ^ 2.4
end

-- A channel with so much white (0 to 1) mixed in, as light mixes, and never darker than that.
local function mixed(v, white)
  v = LINEAR[v] + (1 - LINEAR[v]) * white
  v = v <= 0.0031308 and 12.92 * v or 1.055 * v ^ (1 / 2.4) - 0.055
  return math.min(255, math.ceil(v * 255))
end

-- Colours worked out before: there are few, but a bad relay may send a new one with each line.
local KEPT = 256
local known, count = {}, 0

-- An RRGGBBAA number to an RRGGBBAA number, without a transparency of its own.
function ink.of(color)
  local out = known[color]
  if out then return out end
  local rgb = math.floor(color / 0x100)
  local r, g, b = math.floor(rgb / 0x10000), math.floor(rgb / 0x100) % 0x100, rgb % 0x100
  local bright = RED * LINEAR[r] + GREEN * LINEAR[g] + BLUE * LINEAR[b]
  if bright < ink.LEAST then
    local white = (ink.LEAST - bright) / (1 - bright)
    rgb = mixed(r, white) * 0x10000 + mixed(g, white) * 0x100 + mixed(b, white)
  end
  out = rgb * 0x100 + 0xFF
  if count >= KEPT then known, count = {}, 0 end
  known[color], count = out, count + 1
  return out
end

-- The same as "#rrggbb".
function ink.hex(color) return string.format("#%06x", math.floor(ink.of(color) / 0x100)) end

return ink
