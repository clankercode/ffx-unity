-- Chat with the others over the relay (its protocol document, section 6): the messages, and the rules for a line's text.
-- Chat is the relay's own service, not a room channel: a line goes to the relay, which hands it to whoever may hear it.
local Ink = require("lib.ink")
local bytes = ffxu.bytes
local chat = {}

chat.PARTY, chat.REGION, chat.WORLD, chat.DM = 0, 1, 2, 3
-- A Say's flags, a Said's, ChatSub's listen bits, a WhoList row's flags.
chat.SAY_SPOT, chat.SAY_QUICK = 1, 2
chat.HISTORY, chat.SPOT, chat.QUICK, chat.SYSTEM = 1, 2, 4, 8
chat.HEAR_WORLD, chat.HEAR_REGION, chat.DM_ANY, chat.DM_ROOM = 1, 2, 4, 8
chat.IN_ROOM, chat.DM_OPEN, chat.WEB, chat.RECONNECTING = 1, 2, 4, 8
-- A line has at most this many characters (an emoji is one) and bytes of UTF-8; a text field on the wire this many bytes.
chat.TEXT_MOST, chat.TEXT_BYTES, chat.WIRE_BYTES = 200, 800, 1024
chat.HANDLE_BYTES, chat.PREFIX_BYTES, chat.SPOT_MOST, chat.REGION_MOST, chat.ROWS_MOST = 128, 96, 100000, 31, 50

-- ---- the messages ---------------------------------------------------------------------------------------------------

-- Fields in the order of the wire: a name, a kind and the most it may be (a number's value, a text's bytes). `tail`: only
-- there when the message's flags have that bit. A u64 is digits in text, since a Lua number holds 53 bits.
local U8, U16, U32 = 0xFF, 0xFFFF, 0xFFFFFFFF
local SPOT = { { "room", "u16", U16 }, { "x", "f32" }, { "y", "f32" }, { "z", "f32" } }
local QUICK = { { "template", "u16", U16 }, { "noun_kind", "u8", U8 }, { "noun_id", "u16", U16 } }
local ROW = { { "id", "u32", U32 }, { "handle", "str", chat.HANDLE_BYTES }, { "color", "u32", U32 }, { "region", "u8", chat.REGION_MOST },
  { "flags", "u8", U8 } }

local TYPES = {
  Say = { 0x12, { { "scope", "u8", chat.DM }, { "to", "u32", U32 }, { "cid", "u32", U32 }, { "flags", "u8", 3 },
    { "text", "str", chat.WIRE_BYTES }, { "spot", SPOT, tail = chat.SAY_SPOT }, { "quick", QUICK, tail = chat.SAY_QUICK } } },
  ChatSub = { 0x13, { { "listen", "u8", 15 }, { "region", "u8", chat.REGION_MOST }, { "room", "u16", U16 }, { "have_world", "u64" },
    { "have_region", "u64" } } },
  Who = { 0x14, { { "prefix", "str", chat.PREFIX_BYTES }, { "region", "u8", chat.REGION_MOST } } },
  Block = { 0x15, { { "id", "u32", U32 }, { "on", "u8", 1 } } },
  Said = { 0x95, { { "scope", "u8", chat.DM }, { "flags", "u8", 15 }, { "mid", "u64" }, { "seq", "u64" }, { "server_ms", "u64" },
    { "from", "u32", U32 }, { "to", "u32", U32 }, { "cid", "u32", U32 }, { "region", "u8", chat.REGION_MOST },
    { "handle", "str", chat.HANDLE_BYTES }, { "color", "u32", U32 }, { "text", "str", chat.WIRE_BYTES },
    { "spot", SPOT, tail = chat.SPOT }, { "quick", QUICK, tail = chat.QUICK } } },
  ChatRefused = { 0x96, { { "cid", "u32", U32 }, { "reason", "u8", U8 }, { "retry_ms", "u32", U32 } } },
  WhoList = { 0x97, { { "total", "u16", U16 }, { "entries", ROW, count = chat.ROWS_MOST } } },
  ContactState = { 0x98, { { "id", "u32", U32 }, { "state", "u8", 2 } } },
  ChatHistoryDone = { 0x99, { { "scope", "u8", chat.WORLD }, { "region", "u8", chat.REGION_MOST }, { "seq", "u64" } } },
}
local by_id = {}
for name, t in pairs(TYPES) do
  t.id, t.name, t.fields = t[1], name, t[2]
  by_id[t[1]] = t
end

-- The type byte of a message's name.
function chat.id(name) return TYPES[name].id end
-- Is a frame body with this first byte one of the relay's chat messages to us?
function chat.is(kind) return kind >= 0x95 and kind <= 0x99 end

-- What the fields alone do not say; answers why not, or nil.
local rules = {}
function rules.Say(m)
  if m.cid == 0 then return "cid is 0" end
  if m.scope ~= chat.DM and m.to ~= 0 then return "a target outside a DM" end
  if m.spot and m.scope ~= chat.REGION then return "a spot outside region chat" end
end
function rules.Block(m) if m.id == 0 then return "no player has the id 0" end end
function rules.Said(m)
  if m.scope ~= chat.DM and m.to ~= 0 then return "a target outside a DM" end
  if m.spot and (m.scope ~= chat.REGION or m.flags % 2 == 1) then return "a spot outside live region chat" end
  if (m.from == 0) ~= (m.flags >= chat.SYSTEM) then return "a line of nobody that is not the relay's own" end
end
function rules.ChatHistoryDone(m) if m.scope == chat.PARTY then return "party history has no such end" end end

local function whole(v, most) return type(v) == "number" and v >= 0 and v <= most and v % 1 == 0 end
-- A NaN fails the comparison.
local function near(v) return type(v) == "number" and math.abs(v) <= chat.SPOT_MOST end

local write_fields
local function write(w, field, v)
  local kind, most = field[2], field[3]
  if kind == "u8" or kind == "u16" or kind == "u32" then
    if not whole(v, most) then return "is not a whole number up to " .. most end
    w[kind](w, v)
  elseif kind == "u64" then
    if type(v) ~= "string" or not v:match("^%d+$") or #v > 20 or #v == 20 and v > "18446744073709551615" then return "is not a u64 in digits" end
    w:u64(v)
  elseif kind == "f32" then
    if not near(v) then return "is out of range" end
    w:f32(v)
  elseif kind == "str" then
    if type(v) ~= "string" then return "is not text" end
    if #v > most or #bytes.to_utf8(v) > most then return "is over " .. most .. " bytes" end
    w:str16(v)
  elseif type(v) ~= "table" then return "is missing"
  elseif field.count then
    if #v > field.count then return "has over " .. field.count .. " entries" end
    w:u8(#v)
    for i = 1, #v do
      local why = write_fields(w, kind, v[i])
      if why then return why end
    end
  else return write_fields(w, kind, v) end
end

write_fields = function(w, fields, from)
  for i = 1, #fields do
    local field = fields[i]
    local v = from[field[1]]
    if field.tail and bit32.band(from.flags, field.tail) == 0 then
      if v ~= nil then return field[1] .. " without its flag" end
    else
      local why = write(w, field, v)
      if why then return field[1] .. " " .. why end
    end
  end
end

-- The frame body of a chat message { type = "Say", ... }, or nil and why. A line's text goes out as it is: it comes from
-- chat.tidy.
function chat.encode(message)
  local entry = TYPES[message.type]
  if not entry then return nil, "no chat message " .. tostring(message.type) end
  local w = bytes.writer()
  w:u8(entry.id)
  local why = write_fields(w, entry.fields, message) or rules[entry.name] and rules[entry.name](message)
  if not why and entry.name == "Say" then
    local utf8 = bytes.to_utf8(message.text)
    local letters = #utf8:gsub("[\128-\191]", "") -- the bytes that begin a character
    if letters == 0 then why = "the text is empty"
    elseif letters > chat.TEXT_MOST or #utf8 > chat.TEXT_BYTES then why = "the text is too long" end
  end
  if why then return nil, entry.name .. ": " .. why end
  return w:str()
end

local read_fields
local function read(r, field)
  local kind, most = field[2], field[3]
  if kind == "u64" then return r:u64() end
  if kind == "f32" then
    local v = r:f32()
    if near(v) then return v end
    return nil, "is out of range"
  end
  if kind == "str" then
    local from = r:pos()
    local v = r:str16()
    if r:pos() - from - 2 > most then return nil, "is over " .. most .. " bytes" end
    return v
  end
  if type(kind) == "string" then
    local v = r[kind](r)
    if v > most then return nil, "is over " .. most end
    return v
  end
  if not field.count then return read_fields(r, kind, {}) end
  local n, list = r:u8(), {}
  if n > field.count then return nil, "has over " .. field.count .. " entries" end
  for i = 1, n do
    local row, why = read_fields(r, kind, {})
    if not row then return nil, why end
    if not r:ok() then return nil, "is cut short" end
    list[i] = row
  end
  return list
end

read_fields = function(r, fields, into)
  for i = 1, #fields do
    local field = fields[i]
    if not field.tail or bit32.band(into.flags, field.tail) ~= 0 then
      local v, why = read(r, field)
      if v == nil then return nil, field[1] .. " " .. why end
      into[field[1]] = v
    end
  end
  return into
end

-- The chat message in a frame body, or nil and why. Bytes missing or left over are an error, as everywhere on this link.
function chat.decode(body)
  local r = bytes.reader(body)
  local entry = by_id[r:u8()]
  if not entry then return nil, "unknown" end
  local message, why = read_fields(r, entry.fields, { type = entry.name })
  if not r:ok() then return nil, entry.name .. ": it is cut short or its text is not UTF-8" end
  if message and r:left() > 0 then message, why = nil, r:left() .. " bytes too many" end
  if message and rules[entry.name] then why = rules[entry.name](message) end
  if why then return nil, entry.name .. ": " .. why end
  return message
end

-- ---- a line's text --------------------------------------------------------------------------------------------------

-- The code points of an emoji's picture (Unicode 15.1's Extended_Pictographic, as the relay's document lists them): first
-- and last of each range, in order.
local PICTURES = {
  0xA9, 0xA9, 0xAE, 0xAE, 0x203C, 0x203C, 0x2049, 0x2049, 0x2122, 0x2122, 0x2139, 0x2139, 0x2194, 0x2199, 0x21A9, 0x21AA,
  0x231A, 0x231B, 0x2328, 0x2328, 0x2388, 0x2388, 0x23CF, 0x23CF, 0x23E9, 0x23F3, 0x23F8, 0x23FA, 0x24C2, 0x24C2, 0x25AA, 0x25AB,
  0x25B6, 0x25B6, 0x25C0, 0x25C0, 0x25FB, 0x25FE, 0x2600, 0x2605, 0x2607, 0x2612, 0x2614, 0x2685, 0x2690, 0x2705, 0x2708, 0x2712,
  0x2714, 0x2714, 0x2716, 0x2716, 0x271D, 0x271D, 0x2721, 0x2721, 0x2728, 0x2728, 0x2733, 0x2734, 0x2744, 0x2744, 0x2747, 0x2747,
  0x274C, 0x274C, 0x274E, 0x274E, 0x2753, 0x2755, 0x2757, 0x2757, 0x2763, 0x2767, 0x2795, 0x2797, 0x27A1, 0x27A1, 0x27B0, 0x27B0,
  0x27BF, 0x27BF, 0x2934, 0x2935, 0x2B05, 0x2B07, 0x2B1B, 0x2B1C, 0x2B50, 0x2B50, 0x2B55, 0x2B55, 0x3030, 0x3030, 0x303D, 0x303D,
  0x3297, 0x3297, 0x3299, 0x3299, 0x1F000, 0x1F0FF, 0x1F10D, 0x1F10F, 0x1F12F, 0x1F12F, 0x1F16C, 0x1F171, 0x1F17E, 0x1F17F,
  0x1F18E, 0x1F18E, 0x1F191, 0x1F19A, 0x1F1AD, 0x1F1E5, 0x1F201, 0x1F20F, 0x1F21A, 0x1F21A, 0x1F22F, 0x1F22F, 0x1F232, 0x1F23A,
  0x1F23C, 0x1F23F, 0x1F249, 0x1F3FA, 0x1F400, 0x1F53D, 0x1F546, 0x1F64F, 0x1F680, 0x1F6FF, 0x1F774, 0x1F77F, 0x1F7D5, 0x1F7FF,
  0x1F80C, 0x1F80F, 0x1F848, 0x1F84F, 0x1F85A, 0x1F85F, 0x1F888, 0x1F88F, 0x1F8AE, 0x1F8FF, 0x1F90C, 0x1F93A, 0x1F93C, 0x1F945,
  0x1F947, 0x1FAFF, 0x1FC00, 0x1FFFD,
}
local function picture(c)
  local low, high = 1, #PICTURES / 2
  while low <= high do
    local mid = math.floor((low + high) / 2)
    if c < PICTURES[2 * mid - 1] then high = mid - 1
    elseif c > PICTURES[2 * mid] then low = mid + 1
    else return true end
  end
  return false
end

-- What a character is to the rules: nil for an ordinary one.
local SPACE, DROP, JOINER, MARK, TINT = 1, 2, 3, 4, 5
local ODD = { [0xA0] = SPACE, [0x1680] = SPACE, [0x2028] = SPACE, [0x2029] = SPACE, [0x202F] = SPACE, [0x205F] = SPACE, [0x3000] = SPACE,
  [0x61C] = DROP, [0x180E] = DROP, [0x200B] = DROP, [0x200C] = DROP, [0x200E] = DROP, [0x200F] = DROP, [0x2060] = DROP, [0xFEFF] = DROP,
  [0x200D] = JOINER, [0xFE0F] = TINT }
local function kind_of(c)
  if c < 0x300 then
    if c > 0xA0 or c > 32 and c < 127 then return nil end
    if c < 32 or c >= 127 and c < 0xA0 then return (c == 9 or c == 10 or c == 13) and SPACE or DROP end
    return SPACE
  end
  if c <= 0x36F then return MARK end
  if c >= 0x3001 and c < 0xFE00 then return nil end
  if c >= 0x2000 and c <= 0x200A then return SPACE end
  if c >= 0x202A and c <= 0x202E or c >= 0x2066 and c <= 0x2069 then return DROP end
  if c >= 0x1AB0 and c <= 0x1AFF or c >= 0x1DC0 and c <= 0x1DFF or c >= 0x20D0 and c <= 0x20FF or c >= 0xFE20 and c <= 0xFE2F then return MARK end
  if c >= 0x1F3FB and c <= 0x1F3FF then return TINT end
  return ODD[c]
end

-- The text as the relay will pass it on (its document, 6.2), so that what the player sees counted is what counts: no
-- control or invisible characters, two accents on a letter at most, one space between words. A long line takes more work than
-- one handler may do, so it is tidied in steps; then `line` is it, or `why` is "empty" or "too_long".
local tidy = {}
tidy.__index = tidy

function chat.tidy(text)
  local self = setmetatable({ text = text }, tidy)
  if #bytes.to_utf8(text) == #text then -- plain ASCII: patterns do it at once (they see the low byte of any other character)
    local line = text:gsub("[\t\r\n]", " "):gsub("%c", ""):gsub(" +", " "):gsub("^ ", ""):gsub(" $", "")
    self:finish(line, #line)
  else
    self.units, self.at = { text:unicode(1, #text) }, 1
    self.out, self.letters, self.marks, self.owed, self.emoji, self.joiner = {}, 0, 0, false, false, false
  end
  return self
end

function tidy:finish(line, letters)
  self.done = true
  if letters == 0 then self.why = "empty"
  elseif letters > chat.TEXT_MOST or #bytes.to_utf8(line) > chat.TEXT_BYTES then self.why = "too_long"
  else self.line = line end
end

-- Goes on for `most` more characters, fewer where an emoji may be, which takes a search; true once all of the text is tidied.
local SEARCH = 3
function tidy:step(most)
  if self.done then return true end
  local text, units, out, i = self.text, self.units, self.out, self.at
  -- Runs of characters that stay are cut out of the text whole: from the unit `start` on. A space is owed until something
  -- follows it, and a joiner after an emoji until it is known whether another emoji does.
  local letters, marks, owed, emoji, joiner, start = self.letters, self.marks, self.owed, self.emoji, self.joiner, nil
  while most > 0 do
    local c, from = units[i], i
    if not c then break end
    most, i = most - 1, i + 1
    if c >= 0xD800 and c < 0xDC00 and units[i] then
      c = 0x10000 + (c - 0xD800) * 0x400 + units[i] - 0xDC00
      i = i + 1
    end
    local kind = kind_of(c)
    local keep = kind == nil or kind == TINT
    if kind == nil then
      marks, emoji = 0, false
      if c >= 0xA9 and (c < 0x3300 or c >= 0x1F000) then most, emoji = most - SEARCH, picture(c) end
      if joiner and emoji then
        out[#out + 1] = "\u{200D}"
        letters = letters + 1
      end
    elseif kind == TINT then marks = 0
    elseif kind == MARK then
      marks, emoji = marks + 1, false
      keep = marks <= 2
    elseif kind == SPACE then marks, emoji = 0, false end
    if kind == JOINER then joiner, emoji = joiner or emoji, false elseif kind ~= DROP then joiner = false end
    if keep then
      if owed and letters > 0 then
        out[#out + 1] = " "
        letters = letters + 1
      end
      owed, letters = false, letters + 1
      start = start or from
    elseif start then
      out[#out + 1] = text:sub(start, from - 1)
      start = nil
    end
    if kind == SPACE then owed = true end
  end
  if start then out[#out + 1] = text:sub(start, i - 1) end
  self.at, self.letters, self.marks, self.owed, self.emoji, self.joiner = i, letters, marks, owed, emoji, joiner
  if units[i] then return false end
  self:finish(table.concat(out), letters)
  return true
end

-- All of it at once, for a text known to be short: the line, or nil and why.
function chat.normalize(text)
  local t = chat.tidy(text)
  while not t:step(chat.TEXT_BYTES) do end
  if t.line then return t.line end
  return nil, t.why
end

-- What another player wrote or is called, as the relay says it. The rules are the relay's to keep, so here only what could
-- make one line look like another is taken out: control characters, what turns the text around or has no width, line ends.
-- In UTF-8 bytes, since a pattern sees the low byte alone of any other character. (A joiner stays: it holds emoji together.)
-- (written out: tables that are filled in loops took most of what loading the mod may)
local UNSEEN = {
  ["\216\156"] = "", ["\225\160\142"] = "", ["\239\187\191"] = "", ["\226\129\160"] = "", ["\226\128\168"] = " ",
  ["\226\128\169"] = " ", ["\0"] = "", ["\1"] = "", ["\2"] = "", ["\3"] = "", ["\4"] = "", ["\5"] = "", ["\6"] = "",
  ["\7"] = "", ["\8"] = "", ["\9"] = " ", ["\10"] = " ", ["\11"] = "", ["\12"] = "", ["\13"] = " ", ["\14"] = "",
  ["\15"] = "", ["\16"] = "", ["\17"] = "", ["\18"] = "", ["\19"] = "", ["\20"] = "", ["\21"] = "", ["\22"] = "",
  ["\23"] = "", ["\24"] = "", ["\25"] = "", ["\26"] = "", ["\27"] = "", ["\28"] = "", ["\29"] = "", ["\30"] = "",
  ["\31"] = "", ["\127"] = "", ["\194\128"] = "", ["\194\129"] = "", ["\194\130"] = "", ["\194\131"] = "",
  ["\194\132"] = "", ["\194\133"] = "", ["\194\134"] = "", ["\194\135"] = "", ["\194\136"] = "", ["\194\137"] = "",
  ["\194\138"] = "", ["\194\139"] = "", ["\194\140"] = "", ["\194\141"] = "", ["\194\142"] = "", ["\194\143"] = "",
  ["\194\144"] = "", ["\194\145"] = "", ["\194\146"] = "", ["\194\147"] = "", ["\194\148"] = "", ["\194\149"] = "",
  ["\194\150"] = "", ["\194\151"] = "", ["\194\152"] = "", ["\194\153"] = "", ["\194\154"] = "", ["\194\155"] = "",
  ["\194\156"] = "", ["\194\157"] = "", ["\194\158"] = "", ["\194\159"] = "", ["\226\128\139"] = "",
  ["\226\128\140"] = "", ["\226\128\142"] = "", ["\226\128\143"] = "", ["\226\128\170"] = "", ["\226\128\171"] = "",
  ["\226\128\172"] = "", ["\226\128\173"] = "", ["\226\128\174"] = "", ["\226\129\166"] = "", ["\226\129\167"] = "",
  ["\226\129\168"] = "", ["\226\129\169"] = "",
}

function chat.clean(text)
  local utf8 = bytes.to_utf8(text)
  local seen = utf8:gsub("[%z\1-\31\127\194\216\225\226\239][\128-\191]*", UNSEEN)
  if seen == utf8 then return text end
  return (bytes.from_utf8((seen:gsub(" +", " "):gsub("^ ", ""):gsub(" $", ""))))
end

-- ---- what was said --------------------------------------------------------------------------------------------------

-- As many lines of a scope are kept, and as many ids of lines remembered, so that one that comes again is known.
chat.KEPT, chat.SEEN = 200, 1024
local MISSED = "Earlier messages were missed."
local PARTY, REGION, WORLD, DM = chat.PARTY, chat.REGION, chat.WORLD, chat.DM

-- A u64 in digits, against another.
local function above(a, b) return #a > #b or #a == #b and a > b end

local talk = {}
talk.__index = talk

-- Our side of the chat. send(message): true when the link took it. changed(scope): there is something new to see.
-- on: the player's setting; asked: this link was opened with chat asked for; able: and the relay gave it; granted: and it is on.
-- lines[scope]: { text, handle, name, color, from, to, mine, history } in the order they came; without a handle it is nobody's.
-- color: "#rrggbb", as it is drawn.
-- name: the handle in lower case, as blocks go by it.
function chat.new(send, changed)
  chat.talk = setmetatable({ send = send, changed = changed or function() end, on = false, asked = false, able = false, granted = false, listen = 0, cid = 0, pending = {},
    lines = { [PARTY] = {}, [REGION] = {}, [WORLD] = {}, [DM] = {} } }, talk)
  chat.talk.unswept, chat.talk.names, chat.talk.named = {}, {}, 0
  -- The names blocked, across restarts: the handle by the name in lower case. The store keeps the table as it is used, so that
  -- loading the mod, a block and its end walk no list, however long it is: count_blocks() does, over the first frames.
  if type(ffxu.store.chat_blocked) ~= "table" then ffxu.store.chat_blocked = {} end
  chat.talk.blocked, chat.talk.uncounted, chat.talk.block_count = ffxu.store.chat_blocked, true, 0
  chat.talk:strangers()
  chat.talk:forget()
  return chat.talk
end

-- ---- the players -----------------------------------------------------------------------------------------------------

-- As many players are known at once; blocks the relay takes; partners shown to pick from.
local KNOWN, BLOCKS, PARTNERS = 1024, 256, 6

-- A new session: nobody is known by id, and no block of ours is with the relay.
function talk:strangers()
  self.known, self.met_count, self.found, self.listing, self.waiting = {}, 0, nil, nil, {}
  self.blocks, self.told = {}, {} -- the ids the relay blocks for us, and which of them a name had
end

-- An id and its handle, from anything that names both. A block is kept by name, so the relay hears of it here.
function talk:met(id, handle)
  if not self.granted or id == 0 or id == self.me then return end
  local name = handle:lower()
  local one = self.known[name]
  if not one then
    if self.met_count >= KNOWN then self.known, self.met_count = {}, 0 end
    self.known[name], self.met_count = { id = id, handle = handle }, self.met_count + 1
  else one.id = id end
  if not self.names[name] then
    if self.named >= KNOWN then self.names, self.named = {}, 0 end
    self.names[name], self.named = handle, self.named + 1
  end
  if self.blocked[name] and not self.blocks[id] and self.send({ type = "Block", id = id, on = 1 }) then
    local ids = self.told[name] or {}
    self.blocks[id], self.told[name], ids[#ids + 1] = true, ids, id
  end
end

-- The known player whose handle a text starts with, the longest such handle (one may have spaces), and the text after it.
function talk:find(text)
  local best, rest
  local at = 0
  repeat
    at = text:find(" ", at + 1, true)
    if at and at > chat.HANDLE_BYTES + 1 then return best, rest end -- no handle is that long
    local one = self.known[text:sub(1, at and at - 1 or #text):lower()]
    if one then best, rest = one, at and text:sub(at + 1) or "" end
  until not at
  return best, rest
end

-- Whom a DM goes to from now on.
function talk:write_to(id, handle)
  self.partner = nil
  for _, p in ipairs(self.partners) do if p.id == id then self.partner = p end end
  if self.partner then return end
  if #self.partners >= PARTNERS then table.remove(self.partners, 1) end
  self.partner = { id = id, handle = handle }
  self.partners[#self.partners + 1] = self.partner
end

-- (The store is a file that can be edited: what is no text in it is no name.)
function talk:is_blocked(handle) return type(self.blocked[handle:lower()]) == "string" end

-- The handle of a name in any case, when we met it, in an earlier session too: its lines may still be there to be read.
function talk:heard_of(name) return self.names[name:lower()] or self:is_blocked(name) and self.blocked[name:lower()] or nil end

-- Counts the names blocked, `most` more of them, and takes out what is none; `uncounted` until all are.
function talk:count_blocks(most)
  local blocked, key, name = self.blocked, self.counted_to, nil
  for _ = 1, most do
    key, name = next(blocked, key)
    if key == nil then self.uncounted = false return end
    if type(key) == "string" and type(name) == "string" then self.block_count = self.block_count + 1 else blocked[key] = nil end
  end
  self.counted_to = key
end

-- Blocks a name or lifts its block, here and across restarts. Nil, or why not.
function talk:block(handle, on)
  local name = handle:lower()
  local was = self:is_blocked(name)
  if on and not was and self.block_count >= BLOCKS then return "Your block list is full." end
  if not on and not was then return handle .. " is not blocked." end
  self.blocked[name], self.block_count = on and handle or nil, self.block_count + (on and 1 or 0) - (was and 1 or 0)
  if self.uncounted then self.counted_to, self.block_count = nil, 0 end -- the list is another one: from its start again
  if on then
    for scope in pairs(self.lines) do self.unswept[scope] = true end
    if self.known[name] then self:met(self.known[name].id, handle) end
    for i = #self.partners, 1, -1 do if self.partners[i].handle:lower() == name then table.remove(self.partners, i) end end
    if self.partner and self.partner.handle:lower() == name then self.partner = nil end
  else
    local ids = self.told[name] or {}
    for i = #ids, 1, -1 do
      if self.send({ type = "Block", id = ids[i], on = 0 }) then self.blocks[table.remove(ids, i)] = nil end
    end
  end
  self.changed()
end

-- Takes what blocked names said before out of a scope. The four hold 800 lines, too many for one handler: so a scope is swept
-- when it is to be drawn, and the others one a frame.
function talk:sweep(scope)
  if not self.unswept[scope] then return end
  self.unswept[scope] = nil
  local blocked, kept, n = self.blocked, {}, 0
  for _, line in ipairs(self.lines[scope]) do
    if line.mine or not blocked[line.name] then
      n = n + 1
      kept[n] = line
    end
  end
  self.lines[scope] = kept
  self.changed(scope)
end

-- Asks who is there with a name that starts so; the answer comes as `found`, a WhoList. True when the link took it.
function talk:who(prefix)
  self.found = nil
  return self.send({ type = "Who", prefix = prefix, region = 0 }) and true or false
end

-- An Error of the relay's that is about chat, in words; nil for any other.
function talk:error(text)
  if text == "chat: too many Who requests" then return "Too many searches: wait a second." end
  if text == "block list is full" then return "The relay takes no more blocks in this session." end
end

-- Another server, whose ids and numbers have nothing to do with the last one's. What was said can still be read.
function talk:forget()
  -- of each line seen, by its mid, its place in `order`; of a party's line there, in which of our rooms it was (their count)
  self.seen, self.order, self.next, self.rooms, self.room = {}, {}, 1, {}, 0
  -- the last line held of World and of each region, by scope_key(); of which of them the relay has told us all up to there
  self.have, self.whole, self.catching = {}, {}, {}
  self.code, self.partner, self.partners, self.contacts = nil, nil, {}, {}
end

-- World has one numbering of its lines, and so has each region.
local function key(scope, region) return scope == WORLD and "world" or region end

-- The session is over. What was sent and not answered: nobody will say now whether it arrived. The window's: over(), and
-- refused(said, reason, retry_ms).
local function give_up(self)
  local pending = self.pending
  self.pending = {}
  if self.refused then for _, said in pairs(pending) do self.refused(said, 0, 0) end end
  if self.over then self.over() end
end

-- A new session: nothing is subscribed. info: the link's.
function talk:welcome(info)
  give_up(self)
  self.able, self.me, self.sent = self.asked and info.features % 2 == 1, info.player_id, nil
  self.granted = self.able and self.on
  self:strangers()
  if info.boot == "" or info.boot ~= self.boot then self:forget() end
  self.boot, self.catching = info.boot, {}
  self.changed()
end
function talk:closed()
  give_up(self)
  self.able, self.granted, self.sent = false, false, nil
  self.changed()
end

-- The player turns chat on or off. Off ends it at once, here and at the relay; on begins it again in a session that may chat.
-- members: who is in our room.
function talk:turn(on, members)
  self.on = on
  if self.granted == (self.able and on) then return end
  self.granted, self.pending, self.catching = on, {}, {}
  if on then self.waiting = members else self:subscribe(0, 0) end
  self.changed()
end

-- We are in a room: its lines take the place of another one's. Theirs may come again when we go back. (Nothing here goes
-- by how many lines there are: a join takes most of a frame's work already.)
function talk:joined(code)
  if code == self.code then return end
  self.code, self.room, self.lines[PARTY] = code, self.room + 1, {}
  self.changed(PARTY)
end

local function add(self, scope, line)
  local lines = self.lines[scope]
  if #lines >= chat.KEPT then table.remove(lines, 1) end
  lines[#lines + 1] = line
  self.changed(scope, line)
end
-- A line of our own making, for this player alone.
function talk:note(scope, text) add(self, scope, { text = text, name = "" }) end

-- Did we see this line before? (Now we did.) One of a party we have left since does not count: its lines are gone.
local function known(self, mid, scope)
  local room = scope == PARTY and self.room or nil
  local at = self.seen[mid]
  if at and self.rooms[at] == room then return true end
  at = self.next
  local old = self.order[at]
  if old and self.seen[old] == at then self.seen[old] = nil end
  self.order[at], self.seen[mid], self.rooms[at], self.next = mid, at, room, at % chat.SEEN + 1
  return false
end

-- A line of World or of a region is `seq` there. A scope the relay had told us all of has a gap when the first line it
-- catches us up with is not the next one.
local function follow(self, scope, region, seq, history)
  local k = key(scope, region)
  local have = self.have[k] or "0"
  if not above(seq, have) then return end
  if history and self.whole[k] and not self.catching[k] and tonumber(seq) > tonumber(have) + 1 then self:note(scope, MISSED) end
  if history then self.catching[k] = true end
  self.have[k] = seq
end

local take = {}

function take.Said(self, m)
  local history = m.flags % 2 == 1
  m.text, m.handle = chat.clean(m.text), chat.clean(m.handle)
  if m.handle == "" and m.from ~= 0 then m.handle = "(no name)" end
  if m.scope == WORLD or m.scope == REGION then follow(self, m.scope, m.region, m.seq, history) end
  if known(self, m.mid, m.scope) or m.text == "" then return end
  self:met(m.from, m.handle)
  if m.from ~= self.me and self:is_blocked(m.handle) then return end
  local line = { text = m.text, name = m.handle:lower(), from = m.from, to = m.to, mine = m.from == self.me, history = history }
  if m.from ~= 0 then line.handle, line.color = m.handle, Ink.hex(m.color) end
  if line.mine then
    local said = self.pending[m.cid]
    self.pending[m.cid] = nil
    line.to_handle = said and said.to_handle
  end
  if m.scope == DM and m.from ~= 0 then
    local other, handle = line.mine and m.to or m.from, line.mine and line.to_handle or m.handle
    self.contacts[other] = 1
    if handle and not line.mine then
      local partner = self.partner -- a DM that comes never changes whom the next line goes to
      self:write_to(other, handle)
      self.partner = partner or self.partner
    end
  end
  add(self, m.scope, line)
end

function take.ChatRefused(self, m)
  local said = self.pending[m.cid]
  self.pending[m.cid] = nil
  if said and m.reason == 4 then self.contacts[said.to] = 0 end
  if said and self.refused then self.refused(said, m.reason, m.retry_ms) end
end

-- A WhoList is up to 50 rows, too many for one frame: this reads some more of the one that came. Once all of it reads it is
-- `found`; one that breaks a rule is dropped whole. Answers why, or nil.
function talk:read_rows(most)
  local list = self.listing
  local r, rows, why = list.reader, list.entries, nil
  for _ = 1, math.min(most, list.count - #rows) do
    local row
    row, why = read_fields(r, ROW, {})
    if row and not r:ok() then row, why = nil, "it is cut short or its text is not UTF-8" end
    if not row then break end
    row.handle = chat.clean(row.handle)
    rows[#rows + 1] = row
    self:met(row.id, row.handle)
  end
  if not why and #rows < list.count then return end
  self.listing = nil
  if not why and r:left() > 0 then why = r:left() .. " bytes too many" end
  if why then return "WhoList: " .. why end
  self.found = { total = list.total, entries = rows }
  self.changed()
end

-- Those who are in our room, a few a frame. members: the room's list, met from its end.
function talk:meet(most)
  local waiting = self.waiting
  for _ = 1, math.min(most, #waiting) do
    local member = table.remove(waiting)
    self:met(member.id, chat.clean(member.name))
  end
end

-- 0 offline, 1 online, 2 reconnecting
function take.ContactState(self, m)
  self.contacts[m.id] = m.state
  self.changed()
end

function take.ChatHistoryDone(self, m)
  local k = key(m.scope, m.region)
  local have = self.have[k] or "0"
  if above(m.seq, have) then
    if self.whole[k] and not self.catching[k] then self:note(m.scope, MISSED) end
    self.have[k] = m.seq
  end
  self.whole[k], self.catching[k] = true, nil
end

-- One of the relay's chat messages, as it came. Answers why it does not read, or nil.
function talk:take(body)
  if not self.granted then return end
  if body:unicode() == TYPES.WhoList.id then
    local r = bytes.reader(body)
    r:skip(1)
    local total, count = r:u16(), r:u8()
    if not r:ok() or count > chat.ROWS_MOST then return "WhoList: its head does not read" end
    self.listing = { reader = r, total = total, count = count, entries = {} }
    return
  end
  local message, why = chat.decode(body)
  if not message then return why end
  if take[message.type] then take[message.type](self, message) end
end

-- Is this Said, not read yet, a line of our own? (`from`, by the message's layout.)
function talk:ours(body)
  local a, b, c, d = body:unicode(28, 31)
  return d ~= nil and a + b * 0x100 + c * 0x10000 + d * 0x1000000 == self.me
end
-- Lines of a scope were let go unread: it says so, once for all that go together.
function talk:missed(scope)
  local lines = self.granted and self.lines[scope]
  local newest = lines and lines[#lines]
  if lines and not (newest and newest.text == MISSED and not newest.handle) then self:note(scope, MISSED) end
end

-- Says a line (a tidy one); a DM goes to `partner`. True when the link took it: the relay answers with the line itself, or
-- why not.
function talk:say(scope, text, partner)
  local to = scope == DM and partner or nil
  local cid = self.cid % 0xFFFFFFFF + 1
  if not self.send({ type = "Say", scope = scope, to = to and to.id or 0, cid = cid, flags = 0, text = text }) then return false end
  self.cid, self.pending[cid] = cid, { scope = scope, text = text, to = to and to.id or 0, to_handle = to and to.handle }
  return true
end

-- Tells the relay what we hear, whenever that is something else than it knows: `listen`, our region, our room of the game;
-- nothing and nowhere while chat is off (which a new session is at the relay already).
function talk:subscribe(region, room)
  local sent, listen = self.sent, self.listen
  if not self.granted then
    if not self.able or not sent then return end
    listen, region, room = 0, 0, 0
  end
  if sent and sent.listen == listen and sent.region == region and sent.room == room then return end
  local hears_region = bit32.band(listen, chat.HEAR_REGION) ~= 0
  local message = { type = "ChatSub", listen = listen, region = region, room = room, have_world = self.have.world or "0",
    have_region = self.have[region] or "0" }
  if not self.send(message) then return end -- the next frame asks again
  self.sent = message
  self.changed() -- the window names the region, or says why nothing can be said there
  -- a scope that is left, and joined again later, begins anew
  for k in pairs(self.whole) do
    if k == "world" and bit32.band(listen, chat.HEAR_WORLD) == 0 or k ~= "world" and (k ~= region or not hears_region) then self.whole[k] = nil end
  end
end

-- The player's choices, Settings › Mods. Until told otherwise World and Region are heard, and nobody may write DMs.
-- members(): who is in our room.
function chat.settings(self, members)
  local DMS = { nobody = 0, room = chat.DM_ROOM, anyone = chat.DM_ANY }
  local function read()
    local s = ffxu.settings
    self.listen = (s.chat_world ~= false and chat.HEAR_WORLD or 0) + (s.chat_region ~= false and chat.HEAR_REGION or 0)
      + (DMS[s.chat_dms] or DMS.nobody)
  end
  ffxu.ui.settings({
    { key = "chat", kind = "bool", label = "Chat", default = false,
      on_change = function()
        local on = ffxu.settings.chat == true
        self:turn(on, members())
        if self.turned then self.turned(on) end -- the window's
      end,
      description = "Talk to other players. Off ends it at once. On starts it with the next Connect, or at once if this connection began with chat." },
    { key = "chat_world", kind = "bool", label = "World chat", default = true, on_change = read,
      description = "Hear what is said to everybody on the relay." },
    { key = "chat_region", kind = "bool", label = "Region chat", default = true, on_change = read,
      description = "Hear what is said in the region of Spira you are in." },
    { key = "chat_dms", kind = "choice", label = "Direct messages from", choices = { "nobody", "room", "anyone" },
      labels = { "Nobody", "My room", "Anyone" }, default = "nobody", on_change = read,
      description = "Who may write to you alone." },
  })
  read()
  self.on = ffxu.settings.chat == true
end

return chat
