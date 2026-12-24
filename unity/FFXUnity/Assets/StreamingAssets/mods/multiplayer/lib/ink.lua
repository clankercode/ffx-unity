-- A player's colour as words can be read in it. Everybody picks their own, and near black or a deep blue cannot be read on the
-- chat window or on the dark plate of a figure's name.
local ink = {}

-- The least brightness (relative luminance, linear, 0 to 1): a contrast of 4.5 to 1 on the window's ground, #0d242d. Every
-- colour of the relay's palette has it (purple with little to spare), so those stay as they are.
ink.LEAST = 0.2442
local RED, GREEN, BLUE, GAMMA, LINE = 0.2126, 0.7152, 0.0722, 1 / 2.4, 0.0031308
local floor, ceil = math.floor, math.ceil

-- A channel, 0 to 255, as an amount of light, 0 to 1; each worked out once, when it is asked for.
local LIGHT = {}
local function light(v)
  local l = v / 255
  l = l <= 0.04045 and l / 12.92 or ((l + 0.055) / 1.055) ^ 2.4
  LIGHT[v] = l
  return l
end

-- Colours worked out before: there are few, but a bad relay may send a new one with each line.
local KEPT = 256
local known, count = {}, 0

-- The colour for a picked one when it was worked out before, else nil.
function ink.ready(color) return known[color] end

-- An RRGGBBAA number to an RRGGBBAA number, without a transparency of its own. A new one takes some 300 steps.
function ink.of(color)
  local out = known[color]
  if out then return out end
  local rgb = floor(color / 0x100)
  local r, g, b = floor(rgb / 0x10000), floor(rgb / 0x100) % 0x100, rgb % 0x100
  r, g, b = LIGHT[r] or light(r), LIGHT[g] or light(g), LIGHT[b] or light(b)
  local bright = RED * r + GREEN * g + BLUE * b
  if bright < ink.LEAST then
    -- so much white is mixed in, as light mixes
    local white = (ink.LEAST - bright) / (1 - bright)
    local rest = 1 - white
    r, g, b = r * rest + white, g * rest + white, b * rest + white
    r = ceil((r > LINE and 1.055 * r ^ GAMMA - 0.055 or 12.92 * r) * 255)
    g = ceil((g > LINE and 1.055 * g ^ GAMMA - 0.055 or 12.92 * g) * 255)
    b = ceil((b > LINE and 1.055 * b ^ GAMMA - 0.055 or 12.92 * b) * 255)
    rgb = (r < 256 and r or 255) * 0x10000 + (g < 256 and g or 255) * 0x100 + (b < 256 and b or 255)
  end
  out = rgb * 0x100 + 0xFF
  if count >= KEPT then known, count = {}, 0 end
  known[color], count = out, count + 1
  return out
end

-- The same as "#rrggbb".
function ink.hex(color) return string.format("#%06x", math.floor(ink.of(color) / 0x100)) end

return ink
