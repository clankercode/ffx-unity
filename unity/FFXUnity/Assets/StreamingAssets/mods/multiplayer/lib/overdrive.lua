-- The Overdrives of a shared battle whose score is made while they play: Tidus's timing, Auron's buttons, Lulu's turns and
-- Wakka's reels. Only the player who commands the character plays; every other game waits for their result.
--
-- First the two messages of the battle channel (channel 3) that carry a result, little-endian. Limit, 22 bytes: u8 11, u32
-- battle, u8 chr (0 Tidus, 2 Auron, 5 Lulu), i32 seq, i32 count, f32 x, f32 y. Reel, 302 bytes: u8 12, u32 battle, u8 4
-- (Wakka), i32 seq, 12 symbols, f32 time, f32 start, 68 u32 of the battle's random numbers. `seq` counts the character's
-- mini-games in this battle, from 1.
local bytes = ffxu.bytes
local overdrive = {}

overdrive.CHANNEL = 3
overdrive.LIMIT, overdrive.REEL = 11, 12
overdrive.LIMIT_BYTES, overdrive.REEL_BYTES = 22, 302
-- No battle has more mini-games of one character.
overdrive.MOST_SEQ = 1024
local LIMIT, REEL, LIMIT_BYTES, REEL_BYTES, MOST_SEQ = 11, 12, 22, 302, overdrive.MOST_SEQ
-- The most hits of those who have a window: Lulu's are counted, the others hit or miss.
local WAKKA, COUNTS = 4, { [0] = 1, [2] = 1, [5] = 16 }
local SYMBOLS, WORDS, LAST_SYMBOL, NO_SYMBOL = 12, 68, 10, 0xFF
local MOST_F32 = 3.4028234663852886e38

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end
local function finite(v) return v - v == 0 end

-- Why no reels stop like this, or nil. Three symbols for each kind of reels (Element, Attack, Status, Aurochs), all of them
-- or none: 0xFF is a spin that did not run. One did, or the game that takes the result crashes on it.
local function spins(symbols)
  local ran = false
  for i = 1, SYMBOLS, 3 do
    local a, b, c = symbols[i], symbols[i + 1], symbols[i + 2]
    if a <= LAST_SYMBOL and b <= LAST_SYMBOL and c <= LAST_SYMBOL then ran = true
    elseif a ~= NO_SYMBOL or b ~= NO_SYMBOL or c ~= NO_SYMBOL then return "a spin has symbols no reel has" end
  end
  if not ran then return "no reel was spun" end
end

-- Whose result a body is: its kind, battle, chr and seq; or nil and why no player's game makes it. All of it is checked, and
-- it never raises, whatever a stranger sent.
local function check(body)
  if type(body) ~= "string" then return nil, "it is no message" end
  local size = #body
  if size ~= LIMIT_BYTES and size ~= REEL_BYTES then return nil, "it has " .. size .. " bytes" end
  local ok, r = pcall(bytes.reader, body)
  if not ok then return nil, "it is no byte string" end
  local kind, battle, chr, seq = r:u8(), r:u32(), r:u8(), r:i32()
  if kind ~= (size == LIMIT_BYTES and LIMIT or REEL) then return nil, "it is of kind " .. kind end
  if seq < 1 or seq > MOST_SEQ then return nil, "its seq is " .. seq end
  if kind == LIMIT then
    local most, count = COUNTS[chr], r:i32()
    if not most then return nil, "character " .. chr .. " has no window" end
    if count < 0 or count > most then return nil, "its count is " .. count end
  else
    if chr ~= WAKKA then return nil, "character " .. chr .. " has no reels" end
    local why = spins({ body:unicode(11, 10 + SYMBOLS) })
    if why then return nil, why end
    r:skip(SYMBOLS)
  end
  if not finite(r:f32()) or not finite(r:f32()) then return nil, "its times are no numbers" end
  return kind, battle, chr, seq
end

-- What a body says of itself, { kind, battle, chr, seq }, or nil and why it is no Limit and no Reel.
function overdrive.inspect(body)
  local kind, battle, chr, seq = check(body)
  if not kind then return nil, battle end
  return { kind = kind, battle = battle, chr = chr, seq = seq }
end

-- A reader of a body of this kind that is past its head, and the head; or nil and why.
local function open(body, wanted, name)
  local head, why = overdrive.inspect(body)
  if not head then return nil, why end
  if head.kind ~= wanted then return nil, "it is no " .. name end
  local r = bytes.reader(body)
  r:skip(10)
  head.kind = nil
  return r, head
end

-- { battle, chr, seq, count, x, y }, or nil and why.
function overdrive.decode_limit(body)
  local r, m = open(body, LIMIT, "limit")
  if not r then return nil, m end
  m.count, m.x, m.y = r:i32(), r:f32(), r:f32()
  return m
end

-- { battle, chr = 4, seq, symbols, time, start, brnd }, or nil and why.
function overdrive.decode_reel(body)
  local r, m = open(body, REEL, "reel")
  if not r then return nil, m end
  m.symbols, m.brnd = {}, {}
  for i = 1, SYMBOLS do m.symbols[i] = r:u8() end
  m.time, m.start = r:f32(), r:f32()
  for i = 1, WORDS do m.brnd[i] = r:u32() end
  return m
end

local function time_ok(v) return type(v) == "number" and v >= -MOST_F32 and v <= MOST_F32 end

-- A writer with the head of a message, or nil and why.
local function head(m, kind)
  if type(m) ~= "table" then return nil, "it is no table" end
  if not whole(m.battle, 0, 0xFFFFFFFF) then return nil, "battle is no u32" end
  if not whole(m.seq, 1, MOST_SEQ) then return nil, "seq is not 1 to " .. MOST_SEQ end
  return bytes.writer():u8(kind):u32(m.battle):u8(m.chr):i32(m.seq)
end

-- The body of what decode_limit gives, or nil and why no mini-game gives that.
function overdrive.encode_limit(m)
  local most = type(m) == "table" and COUNTS[m.chr]
  if not most then return nil, "chr is not 0, 2 or 5" end
  if not whole(m.count, 0, most) then return nil, "count is not 0 to " .. most end
  if not time_ok(m.x) or not time_ok(m.y) then return nil, "x and y are not two numbers" end
  local w, why = head(m, LIMIT)
  if not w then return nil, why end
  return w:i32(m.count):f32(m.x):f32(m.y):str()
end

local function list_ok(list, count, most)
  if type(list) ~= "table" or #list ~= count then return false end
  for i = 1, count do if not whole(list[i], 0, most) then return false end end
  return true
end

-- The body of what decode_reel gives, or nil and why no reels give that.
function overdrive.encode_reel(m)
  if type(m) ~= "table" or m.chr ~= WAKKA then return nil, "chr is not 4" end
  if not list_ok(m.symbols, SYMBOLS, 0xFF) then return nil, "symbols are not " .. SYMBOLS .. " bytes" end
  local bad = spins(m.symbols)
  if bad then return nil, bad end
  if not time_ok(m.time) or not time_ok(m.start) then return nil, "time and start are not two numbers" end
  if not list_ok(m.brnd, WORDS, 0xFFFFFFFF) then return nil, "brnd is not " .. WORDS .. " u32" end
  local w, why = head(m, REEL)
  if not w then return nil, why end
  for i = 1, SYMBOLS do w:u8(m.symbols[i]) end
  w:f32(m.time):f32(m.start)
  for i = 1, WORDS do w:u32(m.brnd[i]) end
  return w:str()
end

return overdrive
