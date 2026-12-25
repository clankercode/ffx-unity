-- Blitzball duels: a match between two players, one to a team, agreed on channel 10 of the relay. This file has the messages,
-- the way from an invite to the match, and the lockstep of the two games. It draws nothing and plays nothing.
--
-- lib/extras.lua joins it to the mod once the game can hold its script machine on a tick: until then the room drops the channel
-- and nothing is claimed.
local bytes = ffxu.bytes
local blitz = {}
blitz.__index = blitz

blitz.CHANNEL, blitz.VERSION = 10, 1
-- A Pose's caps2: this game plays blitzball duels; and its player takes no invites now (which counts only beside the first).
blitz.CAPS2_BLITZ, blitz.CAPS2_BLITZ_OFF = 0x01, 0x02

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end

-- ---- channel 10, the messages ------------------------------------------------------------------------------------------

-- Little-endian, to everyone in the room (the sender too), never kept. Every one is its kind u8 and its match's id u32, then:
-- 1 Invite: to u32, version u8, mode u8, flags u8, six team levels u8 (the challenger's own team, then the league's five).
-- 2 Accept: version u8, the league team played u8. 3 Decline: reason u8. 4 Start: event u8, team_b_source u8, opp_team u8, the
-- seed (282 bytes), the save block's size u32, length u32 and the block in raw deflate. 5 Ready, 6 Go and 11 Confirm: nothing
-- more. 7 Decide: tick u32, n u8 (1 to 4), n of { site u8, var u16, value i16 }. 8 Aim: tick u32, n u8 (1 to 30), n of
-- { x i8, y i8 }. 9 Hash: tick u32, h u32. 10 End: score_a u8, score_b u8, reason u8.
--
-- A Confirm is a player's "Play" on the preview, once a match, and says nothing of a Decide: that one counts when the relay
-- brings it back. Aim is reserved: it reads, and nobody acts on it.
blitz.INVITE, blitz.ACCEPT, blitz.DECLINE, blitz.START, blitz.READY, blitz.GO = 1, 2, 3, 4, 5, 6
blitz.DECIDE, blitz.AIM, blitz.HASH, blitz.END, blitz.CONFIRM = 7, 8, 9, 10, 11

-- Why a Decline, which ends a match before its Go.
blitz.DECLINED, blitz.TIMEOUT, blitz.BUSY, blitz.LEFT, blitz.UNSUPPORTED, blitz.WITHDRAWN, blitz.UPDATE_NEEDED = 0, 1, 2, 3, 4, 5, 6
-- Why an End: full time; its sender gave up; the sender's opponent left or fell silent; called off, with no result.
blitz.FULL_TIME, blitz.FORFEIT, blitz.GONE, blitz.CALLED_OFF = 0, 1, 2, 3

-- What a choice of a Decide is about. 7 (call the menu) and 8 (pause) are reserved.
blitz.BREAKTHROUGH, blitz.ACTION, blitz.PASS_TO, blitz.TECH_SHOT, blitz.TECH_PASS, blitz.TECH_DRIBBLE = 1, 2, 3, 4, 5, 6
local LAST_SITE, MOST_CHOICES, MOST_SHOTS = 8, 4, 30

-- The game's save block; where it keeps the blitzball Movement (i32, 0 for Auto, the only one a match is played with); the
-- seed: 68 words of the random table, two more, and a u16.
blitz.SAVE_SIZE, blitz.SEED_SIZE = 0x68C0, 282
local MOVEMENT, AUTO = 0x254, "\0\0\0\0"

local SIZES = {
  [blitz.INVITE] = 18, [blitz.ACCEPT] = 7, [blitz.DECLINE] = 6, [blitz.READY] = 5, [blitz.GO] = 5, [blitz.HASH] = 13,
  [blitz.END] = 8, [blitz.CONFIRM] = 5,
}
-- The two with a list: the bytes before it, the bytes of an entry, the most entries.
local LISTS = { [blitz.DECIDE] = { 10, 5, MOST_CHOICES }, [blitz.AIM] = { 10, 2, MOST_SHOTS } }
-- The longest message but a Start; what comes before a Start's packed block; the most that block may have packed.
local SHORT, START_HEAD, MOST_PACKED = 70, 298, 0x8000
-- (the first for who routes the channel, and the longest message there is)
blitz.SHORT, blitz.LONGEST = SHORT, START_HEAD + MOST_PACKED

local function u32(a, b, c, d) return a + b * 0x100 + c * 0x10000 + d * 0x1000000 end
local function signed(v, half) return v < half and v or v - 2 * half end

-- A Start's fields, with its block still packed, or nil and why. (Apart from unpack(), so that a frame does one of the two.)
local function read_start(payload)
  local size = #payload
  if size <= START_HEAD then return nil, "a Start that is cut short" end
  if size > START_HEAD + MOST_PACKED then return nil, "it is too long" end
  local r = bytes.reader(payload)
  local m = { kind = r:u8(), id = r:u32(), event = r:u8(), team_b_source = r:u8(), opp_team = r:u8() }
  m.seed = r:bytes(blitz.SEED_SIZE)
  if m.kind ~= blitz.START then return nil, "no message but a Start is that long" end
  if r:u32() ~= blitz.SAVE_SIZE then return nil, "a save block of another size" end
  if r:u32() ~= size - START_HEAD then return nil, "the length is not the stream's" end
  m.packed = r:bytes()
  return m
end

-- The block in a stream: exactly one, which ends where the message does and holds the whole block and no more.
local function unpack_save(packed)
  local save, why = bytes.inflate(packed, blitz.SAVE_SIZE)
  if not save then return nil, "the save block: " .. why end
  if #save ~= blitz.SAVE_SIZE then return nil, "a save block that is cut short" end
  return save
end

local function is_auto(save) return save:sub(MOVEMENT + 1, MOVEMENT + 4) == AUTO end

-- The message in a payload, or nil and why. Each has one length and no tail, and nothing here raises. Reasons, versions and
-- teams nobody knows are read as they are: what to answer to them is not the wire's business.
-- (A short one is looked at as characters, all at once: a reader's call for every field takes three times the work.)
function blitz.decode(payload)
  local size = #payload
  if size > SHORT then
    local m, why = read_start(payload)
    if not m then return nil, why end
    m.save, why = unpack_save(m.packed)
    if not m.save then return nil, why end
    if not is_auto(m.save) then return nil, "Movement is not Auto" end
    m.packed = nil
    return m
  end
  local kind, i0, i1, i2, i3, a, b, c, d, e, f, g, h, i, j, k, l, n = payload:unicode(1, SIZES[blitz.INVITE])
  local list = LISTS[kind]
  if list then
    if size < list[1] then return nil, "it is cut short" end
    if e == 0 or e > list[3] then return nil, "kind " .. kind .. " with " .. e .. " entries" end
    if size ~= list[1] + e * list[2] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  elseif not SIZES[kind] then return nil, kind == blitz.START and "a Start that is cut short" or "no such kind of message"
  elseif size ~= SIZES[kind] then return nil, "kind " .. kind .. " with " .. size .. " bytes" end
  local m = { kind = kind, id = u32(i0, i1, i2, i3) }
  if kind == blitz.INVITE then
    m.to, m.version, m.mode, m.flags, m.levels = u32(a, b, c, d), e, f, g, { h, i, j, k, l, n }
  elseif kind == blitz.ACCEPT then m.version, m.opp_team = a, b
  elseif kind == blitz.DECLINE then m.reason = a
  elseif kind == blitz.HASH then m.tick, m.h = u32(a, b, c, d), u32(e, f, g, h)
  elseif kind == blitz.END then m.score_a, m.score_b, m.reason = a, b, c
  elseif kind == blitz.DECIDE then
    m.tick, m.choices = u32(a, b, c, d), {}
    for at = 1, e do
      local site, v0, v1, x0, x1 = payload:unicode(at * 5 + 6, at * 5 + 10)
      if site == 0 or site > LAST_SITE then return nil, "no such site" end
      m.choices[at] = { site = site, var = v0 + v1 * 0x100, value = signed(x0 + x1 * 0x100, 0x8000) }
    end
  elseif kind == blitz.AIM then
    m.tick, m.shots = u32(a, b, c, d), {}
    for at = 1, e do
      local x, y = payload:unicode(at * 2 + 9, at * 2 + 10)
      m.shots[at] = { x = signed(x, 0x80), y = signed(y, 0x80) }
    end
  end
  return m
end

local function build(w, m)
  local kind = m.kind
  w:u8(kind):u32(m.id)
  if kind == blitz.INVITE then
    w:u32(m.to):u8(m.version):u8(m.mode):u8(m.flags)
    for at = 1, 6 do w:u8(m.levels[at]) end
  elseif kind == blitz.ACCEPT then w:u8(m.version):u8(m.opp_team)
  elseif kind == blitz.DECLINE then w:u8(m.reason)
  elseif kind == blitz.START then
    local packed = m.packed or bytes.deflate(m.save)
    w:u8(m.event):u8(m.team_b_source):u8(m.opp_team):bytes(m.seed):u32(#m.save):u32(#packed):bytes(packed)
  elseif kind == blitz.DECIDE then
    w:u32(m.tick):u8(#m.choices)
    for _, choice in ipairs(m.choices) do w:u8(choice.site):u16(choice.var):i16(choice.value) end
  elseif kind == blitz.AIM then
    w:u32(m.tick):u8(#m.shots)
    for _, shot in ipairs(m.shots) do w:i8(shot.x):i8(shot.y) end
  elseif kind == blitz.HASH then w:u32(m.tick):u32(m.h)
  elseif kind == blitz.END then w:u8(m.score_a):u8(m.score_b):u8(m.reason) end
end

-- The bytes of a message, or nil and why. (The writer raises on a value its field does not hold.)
local function built(m)
  local w = bytes.writer()
  local ok, why = pcall(build, w, m)
  if not ok then return nil, "it does not fit: " .. tostring(why) end
  return w:str()
end

-- Why a Start must not go out, or nil.
local function start_fault(m)
  if type(m.save) ~= "string" or #m.save ~= blitz.SAVE_SIZE then return "a save block of another size" end
  if type(m.seed) ~= "string" or #m.seed ~= blitz.SEED_SIZE then return "a seed of another size" end
  if not is_auto(m.save) then return "Movement is not Auto" end
end

-- The payload of a message, a table as decode() gives one, or nil and why: nothing goes out that a reader would refuse. A
-- short one is read back; a Start's block is looked at instead, for unpacking it again would be a frame's work.
function blitz.encode(m)
  if m.kind == blitz.START then
    local fault = start_fault(m)
    if fault then return nil, fault end
    return built(m)
  end
  local raw, why = built(m)
  if not raw then return nil, why end
  local ok
  ok, why = blitz.decode(raw)
  if not ok then return nil, why end
  return raw
end

-- ---- decisions -----------------------------------------------------------------------------------------------------------

-- The tech that goes with an action.
local TECH_OF = { [0] = blitz.TECH_PASS, [1] = blitz.TECH_SHOT, [2] = blitz.TECH_DRIBBLE }
local PASS, SHOOT, DRIBBLE, AT_GOAL, FIRST_B, LAST_B = 0, 1, 2, 100, 8, 12

-- May a player of team B who holds the ball (`holder`, 8 to 12, or the keeper) and was met by `met` do this: break through
-- `brk` of them, then pass to another of the team, shoot (at 100), or dribble on, which only who broke through all of them may?
function blitz.legal_team_b(holder, met, brk, action, pass)
  if holder < FIRST_B or brk < 0 or brk > met then return false end
  if action == PASS then return pass >= FIRST_B and pass <= LAST_B and pass ~= holder end
  if action == SHOOT then return pass == AT_GOAL end
  return action == DRIBBLE and brk == met
end

-- What a decision's choices come to: the ones to write, or nil and why there is nothing to write. `value` gives a site's value
-- or nil; what it does not give is the game's own. d: a decision, as on_decision() takes it.
local function settle(d, value)
  local sites, out = d.sites, {}
  local function add(site, v) if v then out[#out + 1] = { site = site, var = sites[site].var, value = v } end end
  if d.team == "a" then
    local site, of = next(sites)
    local row = value(site)
    if not row or row < 0 or row > of.most then return nil, "no such row" end
    add(site, row)
    return out
  end
  local brk, action, pass = value(1), value(2), value(3)
  action = action or sites[2].default
  if not blitz.legal_team_b(d.holder, sites[1].most, brk or sites[1].default, action, pass or sites[3].default) then
    return nil, "They can't do that."
  end
  add(1, brk)
  add(2, value(2))
  -- Who dribbles passes to nobody: the AI's own stays, whatever was said. It is said all the same, for the desktop mod takes no
  -- Decide of team B's without the sites 1 to 3.
  add(3, action ~= DRIBBLE and pass or pass and sites[3].default)
  local tech = TECH_OF[action]
  local picked = sites[tech] and value(tech)
  if picked and picked >= 0 and picked <= sites[tech].most then add(tech, picked) end
  return out
end

-- ---- from an invite to full time -----------------------------------------------------------------------------------------

-- How long, in milliseconds: an answer; both "Play"s; from those to the Start (the way through the menus and the time a
-- message may take on top); the load; the owner's time for a decision; and what nobody waits longer for: a decision, once its
-- owner's game is there; that game to get there (one in the background runs slowly); and a sign of the other player.
blitz.INVITE_MS, blitz.PREVIEW_MS, blitz.COUNTDOWN_MS, blitz.STALL_MS = 20000, 30000, 3000, 10000
blitz.START_MS, blitz.LOAD_MS = blitz.COUNTDOWN_MS + 240000 + 20000, 60000
-- What the one who asked waits on top for a yes of the last moment.
blitz.WAY_MS = 2000
blitz.DECIDE_MS, blitz.HOLD_MS, blitz.LAG_MS, blitz.SILENCE_MS = 20000, 30000, 90000, 30000

-- What a frame reads at most of the other player of our match: HEARD messages, of which WORDS are more than a glance, and besides
-- them any number of hashes, of which the first HASHES and the newest are compared (after a link that stood still, minutes of them
-- come at once, with a decision behind them, which must not be lost for that). Of anybody else: STRANGER each (an invite, taken
-- back, and another) and STRANGERS of all together. The rest of a flood is lost unread. Our own come back as we sent them, and
-- none of those is lost for what others send.
-- One invite a frame is looked into, and none in a frame that worked on a Start. That work takes most of what a frame may do, so
-- it waits for one with CALM messages of the other player at most and none of a stranger; who talk on without end are not read in
-- the frame after PATIENCE such ones, and it is done then.
local HEARD, HASHES, WORDS, STRANGER, STRANGERS, CALM, PATIENCE = 40, 6, 8, 3, 8, 2, 3
local HASH_SIZE = SIZES[blitz.HASH] -- (no other message is as long)
-- Decisions kept that our game has not come to yet, and hashes that wait for the other side's.
local MOST_EARLY, MOST_WAITING = 8, 64
-- The most a Start's block may have packed for us to unpack it (a real one has 3 to 9 KB). The wire allows 32 KiB, but that
-- many bytes can hold nothing but the work of reading them, more than a frame may do.
local MOST_UNPACKED = 0x2800
-- The steps there are for the work on a Start. Where one handler does it behind the frame's messages, CROWD comes off in a frame
-- that did not read a crowd, for how many it sent nobody counted (it holds for 128 of them, twice what main.lua takes). A block
-- with no room beside that waits for a frame without.
local MOST_STEPS, CROWD = 17500, 5120
-- What the frame that unpacks a block of that many bytes takes at most. (Measured in EditMode: a step for every 4 bytes of the
-- save block, for every 16 that are read, and for each block of the stream, the shortest of which has ten bits.)
local function unpacking(size) return 7100 + math.ceil(size * 0.8625) end
-- The time between two noes to the same player, one no a frame. (Only the last invite of a player is answered.)
local AGAIN_MS = 500

local EVERYONE = 0xFFFFFFFF

-- deps, all of the game and the mod:
--   room               a lib/room.lua room
--   clock_ms()         milliseconds that only go up
--   blitz_supported    true once the game can hold its script machine on a tick. Until then nothing is claimed, and nothing on
--                      the channel read, sent or answered.
--   send(channel, target, flags, payload)   true, or false and why
--   caps2(id)          the second capability byte of a member's last Pose, nil without one
--   busy()             in a battle, a scene, a menu, or a match or duel of another kind
--   levels()           the six team levels of our save, our own team first
--   make_start(team)   the challenger's: { seed, save }, once its game has left the field and kept its own block: the whole
--                      block, Movement on Auto, the league's team as opponent. nil: not yet; false and why: it can't.
--   load_start(start)  puts the player's own block away and loads the match: { seed, save, opp_team }. true, or false and why.
--                      The game calls on_seeded() when it stands before tick 0 with the Start written. On "closed" it puts the
--                      player's own block back, if it had put one away.
--   hold_tick(tick)    the script machine does not run `tick`, nor any after it, until release_tick(); it draws on. Asked
--                      before the load for tick 0. false: it can't. A decision holds by itself, in the tick it comes up.
--   release_tick()     lets go of any hold, a decision's too, and does no harm without one. false: not done, ask again.
--   write_var(var, value, site)   a script variable, between two ticks. A tech (site 4 to 6) is kept for the script's own next
--                      store to it; a row of team A's (its decision has the one site) is what the window then answers.
--   read_hash()        tick and hash of the next record the game made, nil for none: every 30 ticks from tick 0, and at each
--                      decision, before it is answered
--   on(event, what)    a phase's name and the match, whenever something of it changed; "hold" and "released" and the match;
--                      "out_of_step" and the match, once; "closed" and how it ended: id, phase, other, kind (DECLINE or END:
--                      whose reason it is), reason, by (who ended it), winner (a player's id), score_a, score_b, split
--
-- And the game calls: on_seeded(); on_decision(d); on_full_time(score_a, score_b). d: { tick, team = "a" or "b", sites = { [site]
-- = { var, most, default } } }: team A's window is one site, `most` its last row and `default` the row it opens on; team B's are
-- the sites 1 to 3 with what the AI picked (`most` of site 1: how many met the holder), sites 4 to 6 for the kinds of tech the
-- holder has (`most`: how many, for 0 is none), and `holder`, their slot.
--
-- `match` is the one match this player is in, or nil: id, phase, other, challenger (team A), accepter (team B), team (the
-- league's, that B plays), levels, hold (the decision both games stand at: d, mine, since, sent), gave_up (our player did, and
-- the relay has not said so yet). `blitz_off` is the player's own switch. The phases:
--   offered    we invited and wait               asked      they did, and our player has not answered
--   preview    both look at the teams            armed      both said Play: the countdown, the menus, the Start
--   loading    the Start is out, until the Go    playing    after it
--
-- A step counts when the relay brings its message back, to both games in one order: a forfeit too, but it lets go of our game
-- at once (`gave_up`). Only a no and a player who is gone count at once, and a forfeit of who leaves the room. Whatever ends a
-- match goes through close(), which lets go of the game first.
function blitz.new(deps)
  local self = setmetatable({ deps = deps, room = deps.room, blitz_off = false, holding = false }, blitz)
  -- the last invite of each member that is not looked into yet (false: taken back), and the members in the order they came
  self.callers, self.line = {}, {}
  self.noes = {} -- by player: the no they are owed ({ id, reason, after }), `after` the time it may go out
  self:count_anew()
  self.seq = math.floor(deps.clock_ms()) % 0xFFFF
  return self
end

-- Since the last tick: the messages of the other player, the hashes and the read ones among them, those of strangers together and
-- by player, whose are not read any more, whose hashes are passed by, and the newest of those.
function blitz:count_anew()
  self.heard, self.hashes, self.words, self.strange, self.counts, self.deaf = 0, 0, 0, 0, {}, {}
  self.passing, self.newest = nil, nil
end

-- The capabilities to put in our Pose's second byte.
function blitz:caps2()
  if self.deps.blitz_supported ~= true then return 0 end
  return blitz.CAPS2_BLITZ + (self.blitz_off and blitz.CAPS2_BLITZ_OFF or 0)
end

local function say(self, m)
  local payload, why = blitz.encode(m)
  if not payload then return false, why end
  return self.deps.send(blitz.CHANNEL, EVERYONE, 0, payload)
end

local function enter(self, phase)
  local match = self.match
  match.phase, match.since = phase, self.deps.clock_ms()
  self.deps.on(phase, match)
end

local function hold(self, tick)
  self.holding = true
  return self.deps.hold_tick(tick) ~= false
end

local function release(self)
  self.holding = self.deps.release_tick() == false
end

local function winner_by(match, a, b) return a > b and match.challenger or b > a and match.accepter or nil end

-- The match is over, however it came to that.
local function close(self, how)
  local match = self.match
  self.match, self.past, match.hold = nil, match.id, nil
  if self.holding then release(self) end
  local full = match.full
  if full and how.kind == blitz.END and how.reason == blitz.GONE then
    how.reason, how.score_a, how.score_b, how.winner = blitz.FULL_TIME, full[1], full[2], winner_by(match, full[1], full[2])
  end
  how.id, how.phase, how.other, how.split = match.id, match.phase, match.other, match.split
  self.deps.on("closed", how)
end

-- Ends our match with a message, which goes out later when the link does not take it now.
local function finish(self, message, how)
  message.id = self.match.id
  if not self.match.said_forfeit and not say(self, message) then self.owed = message end
  how.kind, how.by = message.kind, how.by or self.room.me
  how.reason = how.reason or message.reason
  close(self, how)
end

local function end_of(match, reason)
  local full = match.full or { 0, 0 }
  return { kind = blitz.END, id = match.id, score_a = full[1], score_b = full[2], reason = reason }
end

-- An End of ours that counts at once: before the Go nobody has won.
local function over(self, reason)
  local match = self.match
  local playing = match.phase == "playing"
  finish(self, end_of(match, reason),
    { winner = playing and (reason == blitz.GONE and match.me or reason == blitz.FORFEIT and match.other) or nil })
end

-- `shown`: the reason for our own player, where it is another. (With the Start loaded the Go may be on its way, and a desktop
-- game that plays reads no Decline: it would wait half a minute for us. An End closes it before the Go and after.)
local function call_off(self, reason, shown)
  if self.match.phase == "loading" then return over(self, blitz.CALLED_OFF) end
  finish(self, { kind = blitz.DECLINE, reason = reason }, { reason = shown })
end

-- Our forfeit. It lets go of our game at once, but ends the match when the relay brings it back: full time may have been first
-- there, and then that is what both cards show.
local function give_up(self)
  local match = self.match
  match.gave_up, match.hold = self.deps.clock_ms(), nil
  match.said_forfeit = say(self, end_of(match, blitz.FORFEIT))
  if self.holding then release(self) end
  self.deps.on("playing", match)
end

local open

-- Whose invites this room carries: two players', in a room without shared battles.
local function plays(room, member)
  local me = room.members[room.me]
  return room.mode == room.WANDER and me ~= nil and not me.spectator and not member.spectator
end

-- Invites a member. The match's id, or false and why not.
function blitz:invite(to)
  local room, deps = self.room, self.deps
  local member = room.members and room.members[to]
  local caps = member and deps.caps2(to) or 0
  if deps.blitz_supported ~= true then return false, "This version can't play blitzball together yet." end
  if not member or room.replaying or to == room.me then return false, "They are not in the room." end
  if not plays(room, member) then return false, "Blitzball is for the players of a Wander room." end
  if bit32.band(caps, blitz.CAPS2_BLITZ) == 0 then return false, member.name .. " can't play blitzball together." end
  if bit32.band(caps, blitz.CAPS2_BLITZ_OFF) ~= 0 then return false, member.name .. " isn't taking blitzball invites right now." end
  if member.gone then return false, member.name .. " is away." end
  if self.match then return false, "You are in a match already." end
  if deps.busy() then return false, "Not in a battle, a scene or a menu." end
  self.seq = self.seq % 0xFFFF + 1
  local id, levels = room.me % 0x10000 * 0x10000 + self.seq, deps.levels()
  local ok, why = say(self, {
    kind = blitz.INVITE, id = id, to = to, version = blitz.VERSION, mode = 0, flags = 0, levels = levels,
  })
  if not ok then return false, why end
  open(self, id, room.me, to, levels)
  return id
end

local BEFORE = { offered = true, asked = true, preview = true, armed = true, loading = true }

-- Our match with this id in one of these phases, or nil and why not.
local function ours(self, id, phases)
  local match = self.match
  if not match or match.id ~= id then return nil, "That match is over." end
  if not phases[match.phase] then return nil, "Not now." end
  return match
end

local ASKED, PREVIEW = { asked = true }, { preview = true }

-- Our player says yes to an invite, and plays this team of the league's (0 to 4). Nothing else does.
function blitz:accept(id, team)
  local match, why = ours(self, id, ASKED)
  if not match then return false, why end
  if match.accepted then return false, "You said yes." end
  team = team or 0
  if not whole(team, 0, 4) then return false, "No such team." end
  if self.deps.busy() then return false, "Not in a battle, a scene or a menu." end
  local ok
  ok, why = say(self, { kind = blitz.ACCEPT, id = id, version = blitz.VERSION, opp_team = team })
  if not ok then return false, why end
  match.accepted = true
  return true
end

-- Our player says no, or backs out: at any time before the Go.
function blitz:decline(id, reason)
  local match, why = ours(self, id, BEFORE)
  if not match then return false, why end
  reason = reason or match.phase == "asked" and blitz.DECLINED or blitz.WITHDRAWN
  if not whole(reason, 0, blitz.UPDATE_NEEDED) then return false, "No such reason." end
  call_off(self, reason)
  return true
end

-- Our player has seen the two teams and presses Play.
function blitz:confirm(id)
  local match, why = ours(self, id, PREVIEW)
  if not match then return false, why end
  if match.said_play then return false, "You said yes." end
  local ok
  ok, why = say(self, { kind = blitz.CONFIRM, id = id })
  if ok then match.said_play = true end
  return ok, why
end

function blitz:forfeit()
  if not self.match or self.match.phase ~= "playing" then return false, "There is no match to give up." end
  if self.match.gave_up then return false, "You gave up." end
  give_up(self)
  return true
end

local function send_choices(self, choices)
  local held = self.match.hold
  -- (the AI's own Pass to of a dribble may be anything: no game reads it, but it has to fit)
  for _, choice in ipairs(choices) do if not whole(choice.value, -0x8000, 0x7FFF) then choice.value = -1 end end
  local ok, why = say(self, { kind = blitz.DECIDE, id = self.match.id, tick = held.d.tick, choices = choices })
  if ok then held.sent = true end
  return ok, why
end

-- The choices of a decision with these picks ({ [site] = value }), and for team B the AI's own for what is not picked.
local function choices_of(d, picks)
  local all = {}
  for site, v in pairs(picks) do all[site] = v end
  if d.team == "a" then
    local site, of = next(d.sites)
    all[site] = all[site] or of.default
  else
    for site = 1, 3 do all[site] = all[site] or d.sites[site].default end
  end
  return settle(d, function(site) return all[site] end)
end

-- Our player's decision at the hold of this tick: picks is { [site] = value }, a row for team A, values for team B.
function blitz:decide(tick, picks)
  local held = self.match and self.match.hold
  if not held or held.d.tick ~= tick then return false, "That moment is over." end
  if not held.mine then return false, "It is not your decision." end
  if held.sent then return false, "You have decided." end
  for site, v in pairs(picks) do
    if not held.d.sites[site] or not whole(v, -0x8000, 0x7FFF) then return false, "There is no such choice." end
  end
  local choices, why = choices_of(held.d, picks)
  if not choices then return false, why end
  -- a tech that does not go with the action, or that they don't have, would only be left out, as a dribble's Pass to would
  for site in pairs(picks) do
    local there = false
    for _, choice in ipairs(choices) do there = there or choice.site == site and choice.value == picks[site] end
    if not there then return false, "That does not go together." end
  end
  return send_choices(self, choices)
end

-- Takes a Decide for the hold both games stand at: writes what is legal and lets the game go on. false for one that is not
-- about this decision, which changes nothing.
local function take_decide(self, m)
  local match = self.match
  local d, given = match.hold.d, {}
  for _, choice in ipairs(m.choices) do
    local of = d.sites[choice.site]
    if not of or of.var ~= choice.var or given[choice.site] then return false end
    given[choice.site] = choice.value
  end
  -- Values nobody may pick are dropped by both games alike, and the game's own stand: the AI's are there already, a window is
  -- answered with the row it opened on.
  local choices = settle(d, function(site) return given[site] end)
  if not choices and d.team == "a" then
    local site, of = next(d.sites)
    choices = { { site = site, var = of.var, value = of.default } }
  end
  for _, choice in ipairs(choices or {}) do self.deps.write_var(choice.var, choice.value, choice.site) end
  match.done, match.hold = d.tick, nil
  release(self)
  self.deps.on("released", match)
  return true
end

-- Is this player the one whose Decide counts at our hold?
local function decides(match, from)
  local held = match.hold
  return from == held.owner and (not held.mine or held.sent)
end

-- The game stands before tick 0 with the Start written.
function blitz:on_seeded()
  local match = self.match
  if not match or match.phase ~= "loading" then return release(self) end
  match.seeded = true
  match.said_ready = say(self, { kind = blitz.READY, id = match.id })
end

-- The game stands at a decision, and holds. Without a match to decide it, it goes on by itself.
function blitz:on_decision(d)
  local match = self.match
  if not match or match.phase ~= "playing" or match.gave_up then return release(self) end
  local owner = d.team == "a" and match.challenger or match.accepter
  match.hold = { d = d, tick = d.tick, owner = owner, mine = owner == match.me, since = self.deps.clock_ms() }
  if not hold(self, d.tick) then return give_up(self) end
  local early = match.early[d.tick]
  for tick in pairs(match.early) do
    if tick <= d.tick then match.early[tick], match.waiting = nil, match.waiting - 1 end
  end
  if early and owner == match.other then
    local m = blitz.decode(early)
    if m and take_decide(self, m) then return end
  end
  self.deps.on("hold", match)
end

-- Our game saw the end of the match. The challenger's word counts, and theirs shows when he never says it.
function blitz:on_full_time(score_a, score_b)
  local match = self.match
  if match and match.phase == "playing" and not match.gave_up then match.full = { score_a, score_b } end
end

-- A member left the room.
function blitz:on_left(id)
  self.noes[id] = nil
  local match = self.match
  if not match or id ~= match.other then return end
  if match.phase == "playing" then close(self, { kind = blitz.END, reason = blitz.GONE, by = id, winner = match.me })
  else close(self, { kind = blitz.DECLINE, reason = blitz.LEFT, by = id }) end
end

-- We are about to leave the room: the other player hears it from us.
function blitz:leave()
  if not self.match then return end
  if BEFORE[self.match.phase] then call_off(self, blitz.LEFT) else over(self, blitz.FORFEIT) end
end

-- The room is gone, or another one: nobody won.
function blitz:reset()
  if self.match then close(self, { kind = blitz.END, reason = blitz.GONE }) end
  self.callers, self.line, self.noes, self.owing, self.owed = {}, {}, {}, false, nil
  self:count_anew()
end

-- ---- what comes ------------------------------------------------------------------------------------------------------------

-- The match can't be played, here or at all: it ends without a result.
local function no_match(self) over(self, blitz.CALLED_OFF) end

-- hear[kind](self, match, from, m), in the phases of WHEN; `from` is one of the two.
local hear, WHEN = {}, {
  [blitz.ACCEPT] = { offered = true, asked = true }, [blitz.CONFIRM] = PREVIEW,
  -- (a back-out may cross the Go: whoever sent it is out of the match, so it ends one that plays too)
  [blitz.DECLINE] = { offered = true, asked = true, preview = true, armed = true, loading = true, playing = true },
  [blitz.READY] = { armed = true, loading = true }, [blitz.GO] = { loading = true },
  [blitz.END] = { armed = true, loading = true, playing = true },
}

hear[blitz.ACCEPT] = function(self, match, from, m)
  if from ~= match.accepter or from == match.me and not match.accepted then return end
  if m.version ~= blitz.VERSION then return call_off(self, blitz.UPDATE_NEEDED) end
  if m.opp_team > 4 then return call_off(self, blitz.UNSUPPORTED) end
  match.team = m.opp_team
  enter(self, "preview")
end

hear[blitz.CONFIRM] = function(self, match, from)
  match.play[from] = true
  if match.play[match.me] and match.play[match.other] then enter(self, "armed") else self.deps.on("preview", match) end
end

-- (Never our own: a no of ours has ended the match before it comes back.)
hear[blitz.DECLINE] = function(self, _, from, m) close(self, { kind = blitz.DECLINE, reason = m.reason, by = from }) end

-- (After a frame that stood still their Ready may come right behind the Start, which waits to be unpacked.)
hear[blitz.READY] = function(_, match, from)
  if match.phase == "loading" or match.arrived then match.ready[from] = true end
end

hear[blitz.GO] = function(self, match, from)
  if from ~= match.challenger or not (match.ready[match.me] and match.ready[match.other]) then return end
  match.heard = self.deps.clock_ms()
  release(self)
  enter(self, "playing")
end

-- Two games' hashes of the same tick. One side is ahead of the other, so only its records wait.
local function compare(self, match, side, tick, h)
  local last = match.last_hash
  if tick <= last[side] then return end
  last[side] = tick
  local waiting = match.hashes
  if waiting.side ~= side then
    while waiting[waiting.first] and waiting[waiting.first][1] < tick do
      waiting[waiting.first], waiting.first = nil, waiting.first + 1
    end
    local other = waiting[waiting.first]
    if other then
      if other[1] == tick then
        waiting[waiting.first], waiting.first = nil, waiting.first + 1
        if other[2] ~= h and not match.split then
          match.split = tick
          self.deps.on("out_of_step", match)
        end
      end
      return
    end
    waiting.side, waiting.first, waiting.last = side, 1, 0
  end
  if waiting.last - waiting.first + 1 >= MOST_WAITING then return end
  waiting.last = waiting.last + 1
  waiting[waiting.last] = { tick, h }
end

-- A hash of the other player's.
local function hear_hash(self, match, payload)
  if match.phase ~= "playing" then return end
  local a, b, c, d, e, f, g, h = payload:unicode(6, 13)
  compare(self, match, "theirs", u32(a, b, c, d), u32(e, f, g, h))
end

hear[blitz.END] = function(self, match, from, m)
  local how = { kind = blitz.END, reason = m.reason, by = from }
  if m.reason == blitz.FULL_TIME then
    if from ~= match.challenger or match.phase ~= "playing" then return end
    how.score_a, how.score_b, how.winner = m.score_a, m.score_b, winner_by(match, m.score_a, m.score_b)
  elseif match.phase == "playing" then
    if m.reason == blitz.FORFEIT then how.winner = from == match.me and match.other or match.me
    elseif m.reason == blitz.GONE then how.winner = from end
  end
  close(self, how)
end

open = function(self, id, challenger, accepter, levels)
  local tag, heads = bytes.writer():u32(id):str(), {}
  for kind = blitz.ACCEPT, blitz.CONFIRM do heads[string.char(kind) .. tag] = kind end
  local me = self.room.me
  self.match = {
    id = id, challenger = challenger, accepter = accepter, me = me, other = me == accepter and challenger or accepter,
    levels = levels, heads = heads, play = {}, ready = {}, crowded = 0,
    -- the other player's decisions ahead of our game by tick, how many, and the last tick decided; hashes nobody compared yet
    early = {}, waiting = 0, done = -1, hashes = { first = 1, last = 0 }, last_hash = { ours = -1, theirs = -1 },
  }
  enter(self, me == accepter and "asked" or "offered")
end

-- A Decide of one of the two: for the hold we stand at, or kept until our game gets there. The first for a tick counts.
local function hear_decide(self, match, from, payload)
  local held, a, b, c, d = match.hold, payload:unicode(6, 9)
  if not d then return end
  local tick = u32(a, b, c, d)
  if held and tick == held.tick then
    local m = decides(match, from) and blitz.decode(payload)
    if m then take_decide(self, m) end
  elseif tick > match.done and not (held and tick < held.tick) and from == match.other and not match.early[tick]
    and match.waiting < MOST_EARLY then
    match.early[tick], match.waiting = payload, match.waiting + 1
  end
end

-- A message that is none of our match's: an invite, or one taken back.
local function hear_invite(self, from, payload)
  local kind = payload:unicode()
  if kind == blitz.INVITE then
    if from == self.room.me or not self.room.members or not self.room.members[from] then return end
    if self.callers[from] == nil then self.line[#self.line + 1] = from end
    self.callers[from] = payload
  elseif kind == blitz.DECLINE and self.callers[from] and self.callers[from]:sub(2, 5) == payload:sub(2, 5) then
    self.callers[from] = false
  end
end

-- One relay of channel 10, in the order they came and our own too. A flood ends in the first two. (Nothing long is even glanced
-- at unless it is the Start we wait for: a look at a string costs by its length.) `replayed`: it is an old one the relay hands
-- on to who joins, and so is every one while the room is `replaying`. Nothing old counts here.
function blitz:on_wire(from, payload, replayed)
  if self.deaf[from] then return end
  if from == self.passing and #payload == HASH_SIZE then self.newest = payload return end
  if replayed or self.room.replaying or self.deps.blitz_supported ~= true then return end
  local match = self.match
  local theirs = match and from == match.other
  if theirs then
    self.heard = self.heard + 1
    if #payload == HASH_SIZE then
      self.hashes = self.hashes + 1
      if self.hashes == HASHES then self.passing = from end
    elseif self.heard - self.hashes == HEARD then self.deaf[from] = true end
  elseif not match or from ~= match.me then
    local count = (self.counts[from] or 0) + 1
    self.counts[from], self.strange = count, self.strange + 1
    if count == STRANGER or self.strange >= STRANGERS then self.deaf[from] = true end
    if self.strange <= STRANGERS and #payload <= SHORT then hear_invite(self, from, payload) end
    return
  end
  if #payload > SHORT then
    if match.phase == "armed" and from == match.challenger and (theirs or match.sent_start) then
      match.arrived = match.arrived or payload
    end
    return
  end
  local kind = match.heads[payload:sub(1, 5)]
  if kind == blitz.HASH then
    if theirs and #payload == HASH_SIZE then hear_hash(self, match, payload) end
    return
  end
  if kind == blitz.AIM then return end
  if theirs then
    self.words = self.words + 1
    if self.words == WORDS then self.deaf[from] = true end
  end
  if not kind then return hear_invite(self, from, payload) end
  if kind == blitz.DECIDE then
    if match.phase == "playing" then hear_decide(self, match, from, payload) end
    return
  end
  local when = WHEN[kind]
  local m = when and when[match.phase] and blitz.decode(payload)
  if m then hear[kind](self, match, from, m) end
end

-- Reads a player's invite: it is asked, or gets a no.
local function call(self, from, payload)
  local m, room = blitz.decode(payload), self.room
  local member = room.members and room.members[from]
  if not m or not member or m.to ~= room.me then return end
  -- An id has its maker in it, and is good for one match: made again, it would take a yes meant for the first. 0 is none.
  if m.id ~= 0 and math.floor(m.id / 0x10000) ~= from % 0x10000 or m.id == self.past or self.match and self.match.id == m.id then
    return
  end
  local reason
  if not plays(room, member) or m.id == 0 then reason = blitz.UNSUPPORTED
  elseif m.version ~= blitz.VERSION then reason = blitz.UPDATE_NEEDED
  elseif m.mode ~= 0 or m.flags ~= 0 then reason = blitz.UNSUPPORTED
  elseif self.blitz_off then reason = blitz.DECLINED
  elseif self.match or self.deps.busy() then reason = blitz.BUSY end
  if not reason then return open(self, m.id, from, room.me, m.levels) end
  local no = self.noes[from] or { after = 0 }
  no.id, no.reason = m.id, reason
  self.noes[from], self.owing = no, true
end

local function answer(self, now)
  local tried, left = false, false
  for _, no in pairs(self.noes) do
    if no.id then
      if not tried and now >= no.after then
        tried = true
        if say(self, { kind = blitz.DECLINE, id = no.id, reason = no.reason }) then no.id, no.after = nil, now + AGAIN_MS end
      end
      left = left or no.id ~= nil
    end
  end
  self.owing = left
end

-- ---- what time does ----------------------------------------------------------------------------------------------------------

-- run[phase](self, match, now, waited, spare): `waited` milliseconds in this phase; `spare`: the steps there are for work on a
-- Start, or false in a frame that has none for it. True for one that did some.
local run = {}

function run.offered(self, _, _, waited)
  if waited >= blitz.INVITE_MS + blitz.WAY_MS then call_off(self, blitz.WITHDRAWN, blitz.TIMEOUT) end
end

function run.asked(self, match, _, waited)
  -- a yes on its way back to us is given its time
  if waited >= blitz.INVITE_MS + (match.accepted and blitz.STALL_MS or 0) then call_off(self, blitz.TIMEOUT) end
end

function run.preview(self, _, _, waited)
  if waited >= blitz.PREVIEW_MS then call_off(self, blitz.WITHDRAWN) end
end

-- The Start of the relay's: held first, so that no tick runs before the Go.
local function load(self, start)
  local match = self.match
  enter(self, "loading")
  if self.match ~= match then return end -- (whoever was told ended it: nothing is held or loaded)
  if (not hold(self, 0) or not self.deps.load_start(start)) and self.match == match then no_match(self) end
end

-- The challenger's: the block made and looked at, packed, written and sent (again until the link takes it), and loaded when it
-- comes back. Each a frame's work.
local function send_start(self, match, waited)
  if match.arrived then load(self, match.start) return true end
  if match.sent_start or waited < blitz.COUNTDOWN_MS then return end
  if not match.start then
    if self.deps.busy() then return end
    local made = self.deps.make_start(match.team)
    if made == nil then return end
    if not made then no_match(self) return true end
    local start = {
      kind = blitz.START, id = match.id, event = 0, team_b_source = 0, opp_team = match.team, seed = made.seed, save = made.save,
    }
    if start_fault(start) then no_match(self) else match.start = start end
  elseif not match.start.packed then match.start.packed = bytes.deflate(match.start.save)
  elseif #match.start.packed > MOST_UNPACKED then no_match(self) -- (an FFXU on the other side would refuse it)
  else
    match.raw = match.raw or built(match.start)
    if not match.raw then no_match(self)
    else match.sent_start = self.deps.send(blitz.CHANNEL, EVERYONE, 0, match.raw) end
  end
  return true
end

-- The other player's: the Start read, its block unpacked, looked at and loaded.
local function take_start(self, match, spare)
  local start = match.start
  if not start then
    if not match.arrived then return end
    start = #match.arrived <= START_HEAD + MOST_UNPACKED and read_start(match.arrived)
    if not start or start.event ~= 0 or start.team_b_source ~= 0 or start.opp_team ~= match.team or start.id ~= match.id then
      no_match(self)
    end
    match.start = start
  elseif start.packed then
    if unpacking(#start.packed) > spare then return end
    start.save, start.packed = unpack_save(start.packed), nil
  elseif not start.save then no_match(self) -- (in a frame of its own: the one before had no room for it)
  elseif not self.deps.busy() then
    if is_auto(start.save) then load(self, start) else no_match(self) end
  end
  return true
end

function run.armed(self, match, _, waited, spare)
  if waited >= blitz.START_MS then return call_off(self, blitz.WITHDRAWN) end
  if not spare then return end
  if match.me == match.challenger then return send_start(self, match, waited) end
  return take_start(self, match, spare)
end

function run.loading(self, match, _, waited)
  if waited >= blitz.LOAD_MS then return no_match(self) end
  if match.seeded and not match.said_ready then match.said_ready = say(self, { kind = blitz.READY, id = match.id }) end
  if match.me == match.challenger and not match.said_go and match.ready[match.me] and match.ready[match.other] then
    match.said_go = say(self, { kind = blitz.GO, id = match.id })
  end
end

-- Our next record, to the other player and to compare: one a frame, and there is one a second. One the link does not take now
-- waits, and the ones after it with it.
local function send_hash(self, match)
  if not match.record then
    local tick, h = self.deps.read_hash()
    if not tick or tick <= match.last_hash.ours then return end
    match.record = { kind = blitz.HASH, id = match.id, tick = tick, h = h }
    compare(self, match, "ours", tick, h)
    if self.match ~= match then return end -- (whoever was told of a split ended it)
  end
  if say(self, match.record) then match.record = nil end
end

function run.playing(self, match, now)
  if match.gave_up then
    match.said_forfeit = match.said_forfeit or say(self, end_of(match, blitz.FORFEIT))
    if now - match.gave_up >= blitz.STALL_MS then over(self, blitz.FORFEIT) end
    return
  end
  local held = match.hold
  if held then
    local waited = now - held.since
    -- (their game's hash of this tick comes as it gets here)
    if not held.there and (held.mine or match.last_hash.theirs >= held.tick) then held.there = now end
    if waited >= blitz.LAG_MS or held.there and now - held.there >= blitz.HOLD_MS then
      if held.mine then return give_up(self) end
      return over(self, blitz.GONE)
    end
    if held.mine and not held.sent and waited >= blitz.DECIDE_MS then
      -- the game's own pick; an odd one goes out as -1 at every site a Decide must have, which is legal nowhere: both games
      -- then keep their own
      local choices = choices_of(held.d, {})
      if not choices then
        choices = {}
        for site = 1, LAST_SITE do
          local of = held.d.sites[site]
          if of and (held.d.team == "a" or site <= blitz.PASS_TO) then
            choices[#choices + 1] = { site = site, var = of.var, value = -1 }
          end
        end
      end
      send_choices(self, choices)
    end
  end
  if now - match.heard >= blitz.SILENCE_MS then return over(self, blitz.GONE) end
  send_hash(self, match)
  if self.match ~= match then return end
  if match.full and match.me == match.challenger and not match.said_end then
    match.said_end = say(self, end_of(match, blitz.FULL_TIME))
  end
end

-- Is the match still one between two players of this room?
local function stands(self, match)
  local room = self.room
  local member = room.members and room.me == match.me and room.members[match.other]
  if not member then close(self, { kind = blitz.END, reason = blitz.GONE }) return false end
  if BEFORE[match.phase] and not plays(room, member) then call_off(self, blitz.UNSUPPORTED) return false end
  return true
end

-- The most steps the next tick() takes when there is work on a Start, or 0: it is a tick as any other then, of under TICK_STEPS.
-- (Measured in EditMode, where the tests hold every tick to it. The challenger's block is made and looked at, packed, written,
-- and loaded when it is back; the other's is read, unpacked, looked at and loaded.)
blitz.TICK_STEPS = 2000
function blitz:due()
  local match = self.match
  if not match or match.phase ~= "armed" then return 0 end
  local start = match.start
  if match.me == match.challenger then
    if self.deps.clock_ms() - match.since < blitz.COUNTDOWN_MS - 1000 then return 0 end
    return start and not start.packed and 8800 or 2500
  end
  return start and start.packed and unpacking(#start.packed) or 2500
end

-- Once a frame, after the frame's messages, and in a frame handler of its own: main.lua registers a second ffxu.on("frame") for it
-- (mp-plugin-integrate). Every handler has 20,000 steps in which the clock never stops the mod, and the one frame that unpacks a
-- Start takes up to 16,000 of them, which main.lua's own work leaves no room for.
-- `apart`: true says that this is so. Without it the work on a Start waits for a frame with few messages before it, and a block of
-- over 6 KB for one that nobody else says anything in.
function blitz:tick(apart)
  local heard, strange, newest = self.heard, self.strange, self.newest
  local spare = apart and MOST_STEPS
    or heard <= CALM and strange == 0 and MOST_STEPS - (next(self.deaf) and CROWD or 0)
  -- (nobody stays unread for longer than the frame that was for)
  if heard > 0 or strange > 0 or next(self.deaf) then self:count_anew() end
  local match = self.match
  if newest and match and match.heads[newest:sub(1, 5)] == blitz.HASH then
    hear_hash(self, match, newest)
    match = self.match -- (whoever was told of a split may have ended it)
  end
  -- a release the game did not take is asked for again
  if self.holding and not (match and (match.hold or match.phase == "loading")) then release(self) end
  if not (match or self.line[1] or self.owing or self.owed) then return end
  if self.deps.blitz_supported ~= true then return self:leave() end
  local now, worked = self.deps.clock_ms(), false
  if match and stands(self, match) then
    if heard > 0 then match.heard = now end
    match.crowded = not apart and strange > 0 and match.phase == "armed" and match.crowded + 1 or 0
    if match.crowded == PATIENCE then
      match.crowded = 0
      for id in pairs(self.room.members) do self.deaf[id] = id ~= match.other and id ~= match.me or nil end
    end
    worked = run[match.phase](self, match, now, now - match.since, spare)
  end
  if worked then return end
  if self.owed and say(self, self.owed) then self.owed = nil end
  local from = self.line[1]
  if from then
    table.remove(self.line, 1)
    local payload = self.callers[from]
    self.callers[from] = nil
    if payload then call(self, from, payload) end
  end
  if self.owing then answer(self, now) end
end

return blitz
