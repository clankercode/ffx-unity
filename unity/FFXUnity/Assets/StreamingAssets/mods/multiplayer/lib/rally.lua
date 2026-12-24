-- Rally: in a shared Co-op battle the characters of a player who is far from it are still on their way, and walk in some
-- turns later. The host plans who comes when, and the plan rides in the battle's Start, so every game walks them in at the
-- same menu. Nothing here touches the battle or the network: that is for who calls it.
local Pose = require("lib.pose")
local bytes = ffxu.bytes
local rally = {}

-- ---- who can play it -------------------------------------------------------------------------------------------------

-- What a Pose claims: byte 39 (caps2), the game walks latecomers in; byte 35 (caps), it knows the rallying cry.
rally.CAPS2_RALLY, rally.CAPS_RALLY_CALL = 0x08, 0x08

-- Does everybody else claim the bit? True, or false and whose game does not. Who only watches counts too, since the Start and
-- the commands reach them as well; and so does who has sent no Pose yet, as one who cannot.
local function all_claim(members, me, poses, byte, bit)
  for _, m in ipairs(members) do
    if m.id ~= me then
      local pose = poses[m.id]
      if not pose then return false, "we do not know yet what " .. m.name .. "'s game can do" end
      if bit32.band(pose[byte] or 0, bit) == 0 then return false, m.name .. "'s game cannot do it" end
    end
  end
  return true
end

-- May a battle that starts now have latecomers? True, or false and why not. settings: the room's values (lib/room.lua).
-- members: everybody in the room, { id, name }. poses: the last Pose of each by id (lib/pose.lua), nil for who sent none.
-- It does not look at the room's mode, and `rally` is on by default in every one: ask first whether this is Co-op.
function rally.allowed(settings, members, me, poses)
  if settings.rally ~= true then return false, "Rally is off in this room" end
  return all_claim(members, me, poses, "caps2", rally.CAPS2_RALLY)
end

-- And may they cry out from afar (below)? A setting that is not there means yes.
function rally.call_allowed(settings, members, me, poses)
  local ok, why = rally.allowed(settings, members, me, poses)
  if not ok then return false, why end
  if settings.rally_call == false then return false, "the rallying cry is off in this room" end
  return all_claim(members, me, poses, "caps", rally.CAPS_RALLY_CALL)
end

-- ---- the plan --------------------------------------------------------------------------------------------------------

-- The front line has three slots, 0 to 2. Who comes late is one of the seven; Seymour (7) stands in the line only.
local SLOTS, NOBODY, LAST_LATE, SEYMOUR = 3, 0xFF, 6, 7
-- Within NEAR units of the host a player is there from the start; farther, their characters come before the party's first
-- menu, and a menu later for each EACH units more, but before the MOST_TURNSth at the latest. Only the way over the ground
-- counts, not the height. Nobody knows how far away somebody in another room is, or somebody without a Pose, or one whose
-- game is loading or has no player to show: FAR.
local NEAR, EACH, MOST_TURNS, FAR = 300, 450, 6, 4
local NOWHERE = Pose.LOADING + Pose.NO_PLAYER

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end

-- Before which menu of the party's a player's characters come; 0: they are there from the start.
local function turns_for(host, pose)
  if not pose or pose.fresh ~= true or pose.room ~= host.room then return FAR end
  if bit32.band(pose.state or 0, NOWHERE) ~= 0 then return FAR end
  local x, z = pose.x - host.x, pose.z - host.z
  local far = math.sqrt(x * x + z * z)
  if far <= NEAR then return 0 end
  if not (far < math.huge) then return FAR end -- (no number)
  return math.min(MOST_TURNS, 1 + math.floor((far - NEAR) / EACH))
end

-- Why nobody can be sent this line and these latecomers, or nil. The same for what we write and what a stranger wrote.
local function flaw(front, late)
  local seen, standing = {}, 0
  for i = 1, SLOTS do
    local chr = front[i]
    if chr ~= NOBODY then
      if not whole(chr, 0, SEYMOUR) or seen[chr] then return "slot " .. i - 1 .. " of the line is wrong" end
      seen[chr], standing = true, standing + 1
    end
  end
  if #late >= standing then return "nobody starts the battle" end
  local taken = {}
  for i = 1, #late do
    local m = late[i]
    if type(m) ~= "table" or not whole(m.slot, 0, SLOTS - 1) or taken[m.slot] then return "a latecomer's slot is wrong" end
    if not whole(m.chr, 0, LAST_LATE) or front[m.slot + 1] ~= m.chr then return "a latecomer is not in the line" end
    if not whole(m.arrive, 1, MOST_TURNS) then return "a latecomer's turn is wrong" end
    taken[m.slot] = true
  end
end

-- The line without who comes late.
local function starters(front, late)
  local line = { front[1], front[2], front[3] }
  for _, m in ipairs(late) do line[m.slot + 1] = NOBODY end
  return line
end

-- The host's plan for a battle that starts now, or nil and why there is none. Nothing given is changed.
-- o.host: the host's id. o.host_pos: { room, x, z }. o.member_poses: by id, { room, x, z, state, fresh }. o.seats: who has
-- each character, by number from 0, or a lib/seats.lua table (nobody's are the host's). o.party_front: the line, 255 for an
-- empty slot. o.party_reserve: the others, 255 for a free place. o.caught: the id of the player whom a fiend's touch pulled
-- into this battle: it began where they are, so they are there wherever that is.
--
-- { front, late, line, reserve }: the line as it is, who of it comes late { slot, chr, arrive } in the order they come (those
-- of one turn by slot), and the two lists to begin the battle with, where who comes late waits in the reserve. With nobody
-- late the Start says nothing of Rally.
function rally.plan(o)
  if not o.host or not o.host_pos then return nil, "nobody knows where the host is" end
  local front, reserve, seats = {}, {}, o.seats.owners or o.seats
  for i = 1, SLOTS do front[i] = o.party_front[i] or NOBODY end
  for i, chr in ipairs(o.party_reserve) do reserve[i] = chr end
  local why = flaw(front, {})
  if why then return nil, why end

  local late, standing = {}, false
  for slot = 0, SLOTS - 1 do
    local chr = front[slot + 1]
    if chr ~= NOBODY then
      local id = seats[chr] or 0
      local there = id == 0 or id == o.host or id == o.caught or chr > LAST_LATE
      local arrive = there and 0 or turns_for(o.host_pos, o.member_poses[id])
      if arrive == 0 then standing = true else late[#late + 1] = { slot = slot, chr = chr, arrive = arrive } end
    end
  end
  table.sort(late, function(a, b)
    if a.arrive ~= b.arrive then return a.arrive < b.arrive end
    return a.slot < b.slot
  end)
  if not standing then table.remove(late, 1) end -- somebody has to: who would come first, in the lowest slot
  for _, m in ipairs(late) do
    local at = #reserve + 1
    for i = #reserve, 1, -1 do if reserve[i] == NOBODY then at = i end end
    reserve[at] = m.chr
  end
  return { front = front, late = late, line = starters(front, late), reserve = reserve }
end

-- A plan's bytes in the Start (its step 5, with the Rally flag): u8 front[3], u8 count, count x { u8 slot, u8 chr, u8 arrive }.
-- Nil and why for what is no plan.
function rally.encode_plan(plan)
  if type(plan) ~= "table" or type(plan.front) ~= "table" or type(plan.late) ~= "table" then return nil, "it is no plan" end
  local front, late = plan.front, plan.late
  local why = flaw(front, late)
  if why then return nil, why end
  local w = bytes.writer():u8(front[1]):u8(front[2]):u8(front[3]):u8(#late)
  for _, m in ipairs(late) do w:u8(m.slot):u8(m.chr):u8(m.arrive) end
  return w:str()
end

-- { front, late, line } of those bytes, all of them; or nil and why no host writes them. It never raises.
function rally.decode_plan(block)
  if type(block) ~= "string" then return nil, "it is no block" end
  local ok, r = pcall(bytes.reader, block)
  if not ok then return nil, "it is no byte string" end
  local front, late, n = { r:u8(), r:u8(), r:u8() }, {}, r:u8()
  if not r:ok() or n > SLOTS or r:left() ~= 3 * n then return nil, "it has " .. #block .. " bytes" end
  for i = 1, n do late[i] = { slot = r:u8(), chr = r:u8(), arrive = r:u8() } end
  local why = flaw(front, late)
  if why then return nil, why end
  return { front = front, late = late, line = starters(front, late) }
end

-- ---- the walk-ins ----------------------------------------------------------------------------------------------------

-- Who of a battle's plan is still on the way. Every game has one of these and has to walk the same characters in at the same
-- place of the battle: so nothing here hangs on when a message came, only on the plan and on what all games' battles do.
local arrivals = {}
arrivals.__index = arrivals
rally.arrivals = arrivals

-- deps.bring_in(slot, chr): the battle puts the character into that slot of the line; false, or an error, when it does not.
-- deps.log(text), optional.
function arrivals.new(deps)
  local self = setmetatable({ bring_in = deps.bring_in, log = deps.log or function() end }, arrivals)
  self:reset()
  return self
end

-- The battle is over, let go before it began, or we are out of the room: nobody is on the way.
function arrivals:reset() self.late, self.turn, self.aeon, self.alone = {}, 0, false, false end

-- A battle begins. plan: rally.plan's or rally.decode_plan's, nil for none. seats: who has each character at the Start.
-- The plan is taken as it is. One that came another way, such as from the engine's own reader of a Start (StartCodec, which
-- lets through some that decode_plan refuses), has to pass rally.encode_plan first: that answers nil and why for a bad one.
function arrivals:begin(plan, seats)
  self:reset()
  local owners = seats.owners or seats
  for i, m in ipairs(plan and plan.late or {}) do
    self.late[i] = { slot = m.slot, chr = m.chr, arrive_turn = m.arrive, arrived = false, owner = owners[m.chr] or 0 }
  end
end

-- Walks in who is due, in the plan's order; `all`: everybody. Answers who came, as { slot, chr }.
local function walk_in(self, all)
  local came = {}
  if self.aeon then return came end -- (they would vanish with it: they come when the party is back)
  for _, m in ipairs(self.late) do
    if not m.arrived and (all or self.alone or self.turn >= m.arrive_turn) then
      m.arrived = true -- (first, so that nothing the battle does meanwhile brings them twice)
      local ok, taken, why = pcall(self.bring_in, m.slot, m.chr)
      if ok and taken ~= false then came[#came + 1] = { slot = m.slot, chr = m.chr }
      else self.log("character " .. m.chr .. " could not walk in: " .. tostring(why or taken)) end
    end
  end
  return came
end

-- The party's turn-th menu of this battle is about to open (1 is the first; an aeon's count too, the fiends' do not). Every
-- time one opens is another turn, the one after a Switch too. Whoever was switched in by then has to be told first
-- (on_switched_in).
function arrivals:on_turn(turn)
  if turn > self.turn then self.turn = turn end
  return walk_in(self)
end

-- An aeon takes the party's place, or has left it. Tell of every Switch first (on_switched_in): whoever is due walks in here,
-- and one who was switched in unsaid would come a second time.
function arrivals:on_aeon(out)
  self.aeon = out
  return walk_in(self)
end

-- A player's own Switch brought them in: they do not walk in any more. True when they were on the way. Say it as soon as it
-- happens, and in any case before on_turn, on_aeon, should_veto_wipe, rescue and go_alone: the party can fall before its next
-- menu opens.
function arrivals:on_switched_in(chr)
  for _, m in ipairs(self.late) do
    if m.chr == chr and not m.arrived then m.arrived = true return true end
  end
  return false
end

-- The host gave a player's seats to another: who left is on the way no more, their characters are. They come all the same,
-- at the same turn, and are the other's. The games hear of it at different turns, so one that called a walk-in off for it
-- would have another battle than the rest.
function arrivals:on_seat(from, to)
  for _, m in ipairs(self.late) do if m.owner == from then m.owner = to end end
end

-- Is this character still on the way?
function arrivals:on_the_way(chr)
  for _, m in ipairs(self.late) do if m.chr == chr then return not m.arrived end end
  return false
end

-- Who is still on the way: { slot, chr, arrive_turn, owner }.
function arrivals:pending()
  local out = {}
  for _, m in ipairs(self.late) do
    if not m.arrived then out[#out + 1] = { slot = m.slot, chr = m.chr, arrive_turn = m.arrive_turn, owner = m.owner } end
  end
  return out
end

-- The party has fallen: is the battle not lost yet? When so, rescue() has to follow at once, in the same step of the battle:
-- no menu opens for a party that lies on the ground, so waiting for a turn would never end. While an aeon is out this is
-- false, since the game itself brings the party back when it falls.
function arrivals:should_veto_wipe()
  if self.aeon then return false end
  for _, m in ipairs(self.late) do if not m.arrived then return true end end
  return false
end

-- The party has fallen: everybody on the way arrives now. Tell of every Switch first (on_switched_in), before the question
-- above: one who was switched in and fell with the others would be brought in a second time.
function arrivals:rescue() return walk_in(self, true) end

-- The battle goes on, but not together with the others any more: nobody counts on the plan, so everybody comes now, or as
-- soon as an aeon that is out has gone. Here too, tell of every Switch first (on_switched_in).
function arrivals:go_alone()
  self.alone = true
  return walk_in(self)
end

-- ---- the rallying cry ------------------------------------------------------------------------------------------------

-- A player whose character is still on the way may cry out once in a battle, and everybody of the party who is there has one
-- more Cheer. The cry goes to all as a Call. The next command that any game sends for the party carries it, as one byte more,
-- and each game cheers when it plays that command: so all do at the same turn, however far behind one is. What a Call says
-- changes nothing by itself.
--
-- Call, on the battle channel (3) and to everybody, the sender too: u8 14, u32 battle, u32 chr, u32 0. A command has 86
-- bytes, and in a battle whose rules allow the cry (rally.call_allowed, and a plan with latecomers) it may have the caller
-- behind them: u8 chr, 255 for none.
rally.CHANNEL, rally.EVERYONE = 3, 0xFFFFFFFF
local CALL, CALL_BYTES, COMMAND_BYTES = 14, 13, 86

-- The bytes of a Call, or nil and why.
function rally.encode_call(battle, chr)
  if not whole(battle, 0, 0xFFFFFFFF) then return nil, "battle is no u32" end
  if not whole(chr, 0, LAST_LATE) then return nil, "chr is not 0 to " .. LAST_LATE end
  return bytes.writer():u8(CALL):u32(battle):u32(chr):u32(0):str()
end

-- { battle, chr } of a Call for this battle, or nil and why it is none. It never raises.
function rally.decode_call(body, battle)
  if type(body) ~= "string" or #body ~= CALL_BYTES then return nil, "it is not " .. CALL_BYTES .. " bytes" end
  local ok, r = pcall(bytes.reader, body)
  if not ok then return nil, "it is no byte string" end
  local kind, of, chr, rest = r:u8(), r:u32(), r:u32(), r:u32()
  if kind ~= CALL or rest ~= 0 then return nil, "it is no call" end
  if of ~= battle then return nil, "it is another battle's" end
  if chr > LAST_LATE then return nil, "there is no character " .. chr end
  return { battle = of, chr = chr }
end

-- A command's bytes with a caller behind them (calls:carry's; nil: none).
function rally.add_caller(command, chr) return chr and command .. string.char(chr) or command end

-- A command's own 86 bytes, and the caller behind them or nil; nil and why for another length. on: the battle has the cry.
-- The command counts whoever the caller is said to be: calls:apply() judges that.
function rally.take_caller(body, on)
  local size = type(body) == "string" and #body
  if size == COMMAND_BYTES then return body end
  if not on or size ~= COMMAND_BYTES + 1 then return nil, "it is no command" end
  local chr = body:unicode(size)
  return body:sub(1, COMMAND_BYTES), chr ~= NOBODY and chr or nil
end

local MOST_CHEER, PARTY_LAST = 5, 0x11
local calls = {}
calls.__index = calls
rally.calls = calls

-- deps.arrivals: this battle's rally.arrivals. deps.send(message): true when the link took it. deps.party(): who stands in
-- the battle, a list of { slot, cheer, exists, in_battle, ko, escaped }. deps.cheer(slot, stacks): the battle sets it.
-- deps.log(text), optional.
function calls.new(deps)
  local self = setmetatable({ arrivals = deps.arrivals, send = deps.send, party = deps.party, cheer = deps.cheer,
    log = deps.log or function() end }, calls)
  self:reset()
  return self
end

function calls:reset()
  self.battle = nil
  self.owners = {} -- [chr of a latecomer] = whose it was at the Start: the cry stays theirs, whoever has the seat later
  self.heard = {} -- [player id][body] = chr: every Call that may still count. Whatever else comes costs a look in here.
  self.queue = {} -- the characters whose cry waits for a command
  self.asked, self.called = {}, {} -- by player: a Call of theirs is under way or came; their cry was cheered for
end

-- A battle begins, after arrivals:begin() with the same plan and seats. on: its rules allow the cry.
function calls:begin(battle, on, plan, seats)
  self:reset()
  if not on or not plan then return end
  self.battle = battle
  local owners = seats.owners or seats
  for _, m in ipairs(plan.late) do
    local id = owners[m.chr] or 0
    if id ~= 0 then
      self.owners[m.chr] = id
      self.heard[id] = self.heard[id] or {}
      self.heard[id][rally.encode_call(battle, m.chr)] = m.chr
    end
  end
end

-- The character for whom this player may cry out now, or nil and why not.
function calls:callable(id)
  if self.asked[id] or self.called[id] then return nil, "they have cried out in this battle" end
  for _, m in ipairs(self.arrivals.late) do
    if self.owners[m.chr] == id and not m.arrived then return m.chr end
  end
  return nil, "nobody of theirs is on the way"
end

-- Our player cries out. True when it is on its way: it counts once the relay brings it back. Or false and why not.
function calls:cry(me)
  local chr, why = self:callable(me)
  if not chr then return false, why end
  local body = rally.encode_call(self.battle, chr)
  if not self.send{ type = "Relay", channel = rally.CHANNEL, target = rally.EVERYONE, flags = 0, payload = body } then
    return false, "the link did not take it"
  end
  self.asked[me] = true
  return true
end

-- A Call from the battle channel, `from` as the relay says it, in the relay's order. True when it waits for a command now.
function calls:on_wire(from, body)
  local of = self.heard[from]
  local chr = of and #body == CALL_BYTES and of[body] -- (the length first: to look a body up is to hash all of it)
  if not chr then return false, "it is no call that counts from them" end
  of[body] = nil
  if not self.arrivals:on_the_way(chr) then return false, "they are there already" end
  self.heard[from], self.asked[from] = nil, true
  self.queue[#self.queue + 1] = chr
  return true
end

-- Whom a command of ours for this actor carries, or nil: to be asked once for each command that goes out, a turn played on
-- instinct too. Only the party's carry one, and one each.
function calls:carry(actor)
  if actor > PARTY_LAST then return nil end
  while self.queue[1] do
    local chr = table.remove(self.queue, 1)
    if self.arrivals:on_the_way(chr) then return chr end
  end
  return nil
end

-- A command of another game that counts has this caller behind it: ours need not carry it. The cheer comes with its turn.
function calls:carried(chr)
  for i = #self.queue, 1, -1 do if self.queue[i] == chr then table.remove(self.queue, i) end end
end

-- Nothing more of a player's is heard or carried.
local function silence(self, id)
  self.heard[id] = nil
  for i = #self.queue, 1, -1 do if self.owners[self.queue[i]] == id then table.remove(self.queue, i) end end
end

-- A player left the room. What a command carries of theirs already counts, as it does in the other games.
function calls:on_left(id) silence(self, id) end

-- A command is about to be played, ours or another's, and has this caller behind it (nil: none). To be said right before the
-- battle gets it, and after arrivals:on_turn() for its menu. Every game judges the byte alone, by what all of them know: so
-- one that is made up is nothing to any of them. Answers whose cry it was, or nil and why it is none.
function calls:apply(chr)
  local id = self.owners[chr or NOBODY]
  if not id then return nil, "nobody cried out" end
  if self.called[id] then return nil, "they have cried out in this battle" end
  if not self.arrivals:on_the_way(chr) then return nil, "they are there already" end
  self.called[id] = true
  silence(self, id)
  local ok, why = pcall(function()
    for _, m in ipairs(self.party()) do
      if m.slot <= PARTY_LAST and m.exists and m.in_battle and not m.ko and not m.escaped and m.cheer < MOST_CHEER then
        self.cheer(m.slot, m.cheer + 1)
      end
    end
  end)
  if not ok then self.log("the party did not hear the cry: " .. tostring(why)) end
  return id
end

return rally
