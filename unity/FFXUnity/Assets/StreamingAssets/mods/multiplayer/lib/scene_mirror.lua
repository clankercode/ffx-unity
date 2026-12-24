-- The scene mirror (channel 7): while a member's game plays a scene, whoever stands in the same room of the game sees it
-- played by the characters of their own room. Their own story does not move, and whoever plays a part is given back.
--
-- Payload, little-endian: u8 1, u32 tick, u16 room, u8 flags (1: the scene is over), u8 n (48 at most), then n times 39
-- bytes: u8 slot, u16 key, f32 x y z facing, u32 motion, i32 frame, u8 flags (1 hidden, 2 clip, 4 lead, 8 held), i32 clip
-- start, i32 clip end, i16 loops, u8 motion serial. Frames are in 256ths. Nothing may follow.
--
-- In Lua an actor is a row as ffxu.field.actors() gives it (slot, id: the key, x, y, z, yaw, motion, frame, hidden), with
-- what a scene has more: lead (the sender's own character), clip (only the frames clip_start to clip_end play, `loops`
-- times), held (that clip is over and stands on its last frame) and serial (another number when a motion starts again).
local Pose = require("lib.pose")
local bytes = ffxu.bytes
local mirror = {}
mirror.__index = mirror

mirror.CHANNEL, mirror.KIND = 7, 1
mirror.HEAD, mirror.ROW, mirror.ACTORS = 9, 39, 48
mirror.SIZE = mirror.HEAD + mirror.ACTORS * mirror.ROW -- the longest payload
mirror.MOST = 27 + mirror.SIZE -- the longest relay on the channel, its header included
local HEAD, ROW, ACTORS = mirror.HEAD, mirror.ROW, mirror.ACTORS

-- The squares of the farthest place and facing any game sends.
local PLACE_2, FACING_2 = 100000 ^ 2, (4 * math.pi) ^ 2
-- We send no more than a desktop player's mod reads: it drops a whole frame for one actor outside its rules (channel 7 in
-- the relay's docs/protocol.md), and those are narrower than ours. A place under 100,000 (this is the last f32 before it), a
-- facing to 8, a slot to 127, a clip of whole frames that ends by frame 32,767.
local SENT_PLACE_2, SENT_FACING_2, SENT_SLOT, SENT_FRAME = 99999.9921875 ^ 2, 8 ^ 2, 127, 32767
local MOST_I16, MOST_I32 = 0x7FFF, 0x7FFFFFFF
-- An actor's flags by their byte; a byte that is not here has a bit nobody defined.
local FLAGS = {}
for i = 0, 15 do FLAGS[i] = { hidden = i % 2 == 1, clip = i % 4 > 1, lead = i % 8 > 3, held = i > 7 } end

-- Can it stand there? A NaN fails every comparison.
local function stands(x, y, z, yaw)
  return x * x <= PLACE_2 and y * y <= PLACE_2 and z * z <= PLACE_2 and yaw * yaw <= FACING_2
end

-- Begins to read a payload, the last `size` bytes of a reader: { tick, room, ended, n, rows (none yet), by (the rows by
-- slot) }, or nil when its first bytes or its length are no scene's.
local function open(r, size)
  if size < HEAD or size > mirror.SIZE or r:left() ~= size then return nil end
  local kind, tick, room, flags, n = r:u8(), r:u32(), r:u16(), r:u8(), r:u8()
  if kind ~= mirror.KIND or flags > 1 or size ~= HEAD + n * ROW then return nil end
  return { reader = r, tick = tick, room = room, ended = flags == 1, n = n, rows = {}, by = {} }
end

-- Reads up to `most` rows more; false when one of them cannot be, and then nothing of the frame counts.
local function read(frame, most)
  local r, rows, by, t = frame.reader, frame.rows, frame.by, frame.t
  for i = #rows + 1, math.min(#rows + most, frame.n) do
    local slot, id, x, y, z, yaw = r:u8(), r:u16(), r:f32(), r:f32(), r:f32(), r:f32()
    local motion, at, flags = r:u32(), r:i32(), FLAGS[r:u8()]
    local first, last, loops, serial = r:i32(), r:i32(), r:i16(), r:u8()
    if not flags or by[slot] or not stands(x, y, z, yaw) then return false end
    -- a clip runs forwards, and its frame is one past the end at most
    if flags.clip and (first < 0 or last < first or at > last + 256) then return false end
    local row = {
      slot = slot, id = id, x = x, y = y, z = z, yaw = yaw, motion = motion, frame = at / 256, hidden = flags.hidden,
      clip = flags.clip, lead = flags.lead, held = flags.held, clip_start = first / 256, clip_end = last / 256,
      loops = loops, serial = serial, t = t,
    }
    rows[i], by[slot] = row, row
  end
  return true
end

-- The whole frame of a payload, or nil. (The receiver reads one in slices instead: 48 rows are more than a frame's work.)
function mirror.decode(payload)
  local frame = open(bytes.reader(payload), #payload)
  return frame and read(frame, ACTORS) and frame or nil
end

-- Frames as 256ths; one that is no number, or too far, or before the first, is the first.
local function fixed(frames)
  local v = math.floor((frames or 0) * 256 + 0.5)
  return v >= 0 and v <= MOST_I32 and v or 0
end

-- The flags an actor's clip may claim, `at` being its frame in 256ths: 2, and 8 more when it is over and stands on its last
-- whole frame; 0 when it has none, or its numbers do not fit together.
local function clip_flags(a, at)
  local first, last, loops = a.clip_start, a.clip_end, a.loops or 0
  if not a.clip or not first or not last then return 0 end
  -- (a NaN and an infinity are no whole numbers)
  if first % 1 ~= 0 or last % 1 ~= 0 or loops % 1 ~= 0 or first < 0 or last <= first or last > SENT_FRAME
    or loops < 0 or loops > MOST_I16 or at < first * 256 or at > last * 256 + 256 then return 0 end
  return a.held and loops == 0 and at == last * 256 - 256 and 10 or 2
end

-- Writes an actor; false for one a desktop player would drop the frame for (or whose slot is in `by` already), and then
-- nothing is written. Without a clip its numbers are 0.
local NO_CLIP = string.rep("\0", 10)
local function put(w, a, lead, by)
  local slot, id, x, y, z, yaw = a.slot, a.id, a.x, a.y, a.z, a.yaw
  if by[slot] or slot < 0 or slot > SENT_SLOT or id > 0xFFFF or not (x * x <= SENT_PLACE_2 and y * y <= SENT_PLACE_2
    and z * z <= SENT_PLACE_2 and yaw * yaw <= SENT_FACING_2) then return false end
  by[slot] = true
  local at = fixed(a.frame)
  local clip = clip_flags(a, at)
  w:u8(slot):u16(id):f32(x):f32(y):f32(z):f32(yaw):u32(a.motion):i32(at):u8((a.hidden and 1 or 0) + (lead and 4 or 0) + clip)
  if clip == 0 then w:bytes(NO_CLIP) else w:i32(a.clip_start * 256):i32(a.clip_end * 256):i16(a.loops or 0) end
  w:u8((a.serial or 0) % 256)
  return true
end

-- The payload with `n` rows that were written already (none: "").
local function payload(tick, room, ended, n, rows)
  return bytes.writer():u8(mirror.KIND):u32(tick):u16(room):u8(ended and 1 or 0):u8(n):bytes(rows):str()
end

-- The payload of { tick, room, ended, rows }, or nil when a row cannot be sent, there are too many, or an End has any.
function mirror.encode(frame)
  local w, rows, by = bytes.writer(), frame.rows or {}, {}
  if #rows > ACTORS or frame.ended and #rows > 0 then return nil end
  for _, row in ipairs(rows) do if not put(w, row, row.lead, by) then return nil end end
  return payload(frame.tick, frame.room, frame.ended, #rows, w:str())
end

-- ---- both sides ------------------------------------------------------------------------------------------------------

-- What a tick may do, in steps of the mod's budget; the figures below are what each thing was measured to take. A scene of
-- 48 is read or written over several ticks: it is still one moment of the scene, and what comes meanwhile waits, the newest
-- in place of the one before it.
mirror.WORK = 4500
local HEARING = 3 -- new messages looked at a tick: the first bytes, not the actors
local READING, POSING, WRITING, LOOKING, LOOKING_EACH, FINDING, CHOOSING = 265, 130, 370, 60, 75, 32, 47
local HEARD, BORROWING = 450, 70 -- one of the HEARING; to borrow somebody, besides POSING

-- room: a lib/room.lua room with the channel opened (CHANNEL, KIND, MOST). deps, the game's side (lane mp-scene-actors):
--   actors(): who is in our room, rows as above (`player`: the player's own).
--   borrow(slot, key): takes somebody from their script: true, or false when they are not free (also when lib/possess.lua
--     has them) or not in that slot now.
--   pose(slot, row): what they are to look like at row.t (ms, the relay's clock): true, or false when they are not ours any
--     more, because their own script took them, or they are gone. FFXU plays the rows out and moves them every frame.
--     row.loops: the rounds left, 0 for ever; 1 whenever row.held, so that the clip stands still where it ended.
--   release(slot): gives one of the scene's back, as they were; for somebody who is not borrowed: nothing. Every way out calls
--     it for each of them, while has(slot) still says so: nobody else needs a list, and lib/possess.lua keeps its people.
--   lead(member id, row): the member's own character, which no person of ours plays: their figure does. nil: no more.
--   clock_ms(), and send(message): true when the link took it.
function mirror.new(room, deps)
  local self = setmetatable({ room = room, deps = deps, sources = {}, borrowed = {}, wait = {} }, mirror)
  self.hear = function(member, body) self:heard(member, body) end
  return self
end

-- ---- ours, to the others ---------------------------------------------------------------------------------------------

mirror.STEP_MS = 66 -- 15 a second at most
-- A scene that gives the player back for less than this goes on.
local OVER_MS = 1000
local AGAIN_MS = 250 -- an End the link refused
-- A scene has taken the character from the player: then FFXU says "no player", or "cutscene" when it left them there.
local DETACHED, ELSEWHERE = Pose.CUTSCENE + Pose.NO_PLAYER, Pose.BATTLE + Pose.LOADING
local band = bit32.band
-- Who a party model is: the scenes have models of their own for them.
local CHARACTER = {}
for i = 1, 8 do CHARACTER[i], CHARACTER[0x64 + i] = i, i end

-- Tells the others that the scene they heard of is over. One the link refuses is said again later.
local function pay(self, now)
  if self.owed_ms and now < self.owed_ms then return end
  local message = self.room:relay(mirror.CHANNEL, 0, 0, payload(now % 0x100000000, self.owed, true, 0, ""))
  if message and self.deps.send(message) then self.owed, self.owed_ms = nil, nil
  else self.owed_ms = now + AGAIN_MS end
end

local function finish(self, now)
  if self.told then self.owed = self.scene end
  self.scene, self.told, self.film, self.shot_ms = nil, nil, nil, nil
  if self.owed then pay(self, now) end
end

-- Who of them is the player's own: the one with the control, else of the last leader's character; one who is seen before
-- one who is hidden (scenes often hide the player's and bring another).
local function find_lead(film, me)
  local actors, ranks, lead, most = film.actors, {}, nil, 0
  if me then ranks[me], ranks[CHARACTER[me] and me + 0x64 or me] = 2, CHARACTER[me] and 1 or 2 end
  for i = 1, #actors do
    local a = actors[i]
    local rank = a.player and 3 or ranks[a.id]
    if rank then
      if not a.hidden then rank = rank + 8 end
      if rank > most then lead, most = a, rank end
    end
  end
  film.lead, film.looked = lead, true
end

-- Of more than fit, the lead comes first, then who is seen.
local function choose(film)
  local actors, lead, out, rest = film.actors, film.lead, { film.lead }, {}
  for i = 1, #actors do
    local a = actors[i]
    if a ~= lead then
      if a.hidden then rest[#rest + 1] = a elseif #out < ACTORS then out[#out + 1] = a end
    end
  end
  for i = 1, ACTORS - #out do out[#out + 1] = rest[i] end
  film.actors = out
end

-- Our scene, when there is one. work: the steps there are for it.
local function send_scene(self, now, state, work)
  local bits, here = state.scene.bits, state.room.id
  if state.leader.model_id then self.me = state.leader.model_id end
  if self.scene and (self.scene ~= here or band(bits, ELSEWHERE) ~= 0) then finish(self, now) end
  if self.owed then pay(self, now) return end
  if band(bits, ELSEWHERE) ~= 0 then return end
  local detached = band(bits, DETACHED) ~= 0
  if not self.scene then
    if not detached or band(bits, Pose.MENU) ~= 0 then return end
    self.scene = here
  end
  if detached or band(bits, Pose.DIALOG) ~= 0 then self.on_ms = now
  elseif now - self.on_ms >= OVER_MS then finish(self, now) return end
  if self.room:count() < 2 then self.told = nil return end -- (nobody is left who heard of it)
  local film = self.film
  if not film then
    if work <= 0 or self.shot_ms and now - self.shot_ms < mirror.STEP_MS then return end
    local actors = self.deps.actors()
    self.shot_ms, work = now, work - LOOKING - LOOKING_EACH * #actors
    if #actors == 0 then return end
    film = { actors = actors, tick = now % 0x100000000, writer = bytes.writer(), by = {}, at = 0, n = 0 }
    self.film = film
  end
  if not film.looked then
    if work <= 0 then return end
    work = work - FINDING * #film.actors
    find_lead(film, self.me)
  end
  if #film.actors > ACTORS then
    if work <= 0 then return end
    work = work - CHOOSING * #film.actors
    choose(film)
  end
  local actors, w, lead = film.actors, film.writer, film.lead
  while film.at < #actors do
    if work <= 0 then return end
    work, film.at = work - WRITING, film.at + 1
    local a = actors[film.at]
    if put(w, a, a == lead, film.by) then film.n = film.n + 1 end
  end
  if self.sent_ms and now - self.sent_ms < mirror.STEP_MS then return end
  self.film = nil
  if film.n == 0 then return end
  local message = self.room:relay(mirror.CHANNEL, 0, 0, payload(film.tick, here, false, film.n, w:str()))
  if message and self.deps.send(message) then self.told, self.sent_ms = true, now end
end

-- ---- a member's, in our room -----------------------------------------------------------------------------------------

mirror.STALE_MS = 2000
-- One of our menus holds the scene as it is for this long; anything more of ours gives everybody back.
local MENU_MS = 500
-- Who was refused or taken back is asked again after LATER_MS, and who is not here is looked for again after MISSING_MS.
-- Nobody is asked by an older look at the room than FRESH_MS: they may be somebody else, or the player's, by now.
local LATER_MS, MISSING_MS, FRESH_MS = 2000, 1000, 200

local function give_back(self, slot)
  self.deps.release(slot)
  self.borrowed[slot] = nil
end

-- Everybody goes back to their own scripts.
local function let_go(self)
  local lead = self.lead
  self.lead, self.from, self.frame = nil, nil, nil
  if lead then self.deps.lead(lead, nil) end
  for slot in pairs(self.borrowed) do give_back(self, slot) end
end

-- The newest message of a member on the channel: a whole Relayed. One that does not read changes nothing.
function mirror:heard(member, body)
  local id = member.id
  if id == self.room.me then return end
  local r = bytes.reader(body)
  r:skip(15) -- type u8, from u32, channel u8, flags u8, seq u64
  local server_ms = tonumber(r:u64())
  local frame = open(r, r:u32())
  if not frame then return end
  if frame.ended or frame.room ~= self.here then self.sources[id] = nil return end
  local source = self.sources[id]
  if not source then source = {} self.sources[id] = source end
  frame.t, frame.at = server_ms, self.now
  source.new = frame
end

-- Whose scene we watch: the same one's while frames of it come that read, else the lowest player's who has a new one.
local function source_of(self, now)
  local members, sources, from = self.room.members, self.sources, self.from
  local source, member = sources[from or 0], members[from or 0]
  local heard = source and (source.good or self.frame and self.frame.at) -- (their first frame may take several ticks)
  if heard and now - heard <= mirror.STALE_MS and member and not member.gone and not member.spectator then
    return from, source
  end
  from = nil
  for id, s in pairs(sources) do
    member = members[id]
    if s.new and now - s.new.at <= mirror.STALE_MS and now >= (s.bad or 0) and member and not member.gone
      and not member.spectator and (not from or id < from) then from = id end
  end
  return from, sources[from or 0]
end

-- Who is in our room and may play a part, by slot.
local function look(self, now)
  local cast, actors = {}, self.deps.actors()
  for i = 1, #actors do
    local a = actors[i]
    if not a.player then cast[a.slot] = a.id end
  end
  self.cast, self.looked_ms = cast, now
  return LOOKING + LOOKING_EACH * #actors
end

-- One row of the scene, played by whoever is the same person in the same slot here, if anybody is. borrowed[slot] is
-- { id, frame: the last one they were in }.
local function play(self, now, id, row, frame)
  local slot, deps, borrowed = row.slot, self.deps, self.borrowed
  -- A clip that is over comes with 0 loops, which is "for ever" to the game: with one round left it stops on its last frame.
  if row.held then row.loops = 1 end
  if row.lead then
    if frame.lead then return end
    self.lead, frame.lead = id, true
    deps.lead(id, row)
    return
  end
  local who = borrowed[slot]
  if not who then
    if now < (self.wait[slot] or 0) then return end
    if self.cast[slot] ~= row.id then self.wait[slot] = now + MISSING_MS return end
    if not deps.borrow(slot, row.id) then self.wait[slot] = now + LATER_MS return end
    who = { id = row.id }
    borrowed[slot] = who
  elseif who.id ~= row.id then return end
  who.frame = frame
  if not deps.pose(slot, row) then
    self.wait[slot] = now + LATER_MS
    give_back(self, slot)
  end
end

-- The scene of a member in our room, when there is one and we are free to watch.
local function show_scene(self, now, bits, work)
  if self.scene then let_go(self) return end -- (our own scene may go on)
  if bits == 0 then self.menu_ms = nil
  elseif bits == Pose.MENU then
    self.menu_ms = self.menu_ms or now
    if now - self.menu_ms > MENU_MS then let_go(self) return end
  else let_go(self) return end
  local id, source = source_of(self, now)
  if not id then let_go(self) return end
  if id ~= self.from then
    if self.lead then self.deps.lead(self.lead, nil) self.lead = nil end
    self.from, self.frame = id, nil
  end
  if self.menu_ms then return end
  local frame, all = self.frame, work
  if not frame then
    frame, source.new = source.new, nil
    if not frame then return end
    self.frame, frame.shown = frame, 0
  end
  -- every actor is read before the first one moves
  local rows = frame.rows
  while #rows < frame.n do
    if work <= 0 then return end
    local n = math.min(math.ceil(work / READING), frame.n - #rows)
    work = work - n * READING
    if not read(frame, n) then
      self.frame, source.bad = nil, now + LATER_MS
      return
    end
  end
  while frame.shown < frame.n do
    if work <= 0 then return end
    local row = rows[frame.shown + 1]
    if not row.lead and not self.borrowed[row.slot] and now >= (self.wait[row.slot] or 0) then
      if not self.cast or now - self.looked_ms > FRESH_MS then
        if work < all * 2 / 3 then return end -- a look at a full room is most of a tick's work: it waits for the next one
        work = work - look(self, now)
      end
      work = work - BORROWING
    end
    work, frame.shown = work - POSING, frame.shown + 1
    play(self, now, id, row, frame)
  end
  -- who is not in it has no part any more
  for slot, who in pairs(self.borrowed) do if who.frame ~= frame then give_back(self, slot) end end
  if self.lead and not frame.lead then
    self.deps.lead(self.lead, nil)
    self.lead = nil
  end
  self.frame, source.good = nil, frame.at
end

-- ---- what main.lua calls ---------------------------------------------------------------------------------------------

-- Another room of players, or none (before the LeaveRoom goes out: the others then hear that our scene is over).
function mirror:reset()
  if self.scene then finish(self, self.deps.clock_ms()) end
  self.owed, self.owed_ms, self.sent_ms = nil, nil, nil
  let_go(self)
  self.sources, self.cast, self.wait, self.menu_ms = {}, nil, {}, nil
end

-- A member is gone from the room.
function mirror:drop(id)
  self.sources[id] = nil
  if self.from == id then let_go(self) end
end

-- Once a frame in a room, whatever the game does. state: ffxu.state. most: the steps to spare for a scene's actors (WORK at
-- most, also when it is not given); without any, everybody who must go back still does.
function mirror:tick(state, most)
  if not self.room:joined() or self.room.replaying then let_go(self) return end
  local now, here, work = self.deps.clock_ms(), state.room.id, math.min(most or mirror.WORK, mirror.WORK)
  if self.here ~= here then
    let_go(self)
    self.here, self.sources, self.cast, self.wait = here, {}, nil, {}
  end
  self.now = now
  work = work - HEARD * self.room:newest(mirror.CHANNEL, self.hear, HEARING)
  show_scene(self, now, state.scene.bits, work)
  send_scene(self, now, state, work)
end

-- Is this person of our room playing a part?
function mirror:has(slot) return self.borrowed[slot] ~= nil end

-- The member whose scene we watch, or nil.
function mirror:watching() return next(self.borrowed) ~= nil and self.from or self.lead end

return mirror
