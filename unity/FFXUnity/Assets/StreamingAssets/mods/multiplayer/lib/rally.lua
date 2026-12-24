-- Rally: in a shared Co-op battle the characters of a player who is far from it are still on their way, and walk in some
-- turns later. The host plans who comes when, and the plan rides in the battle's Start, so every game walks them in at the
-- same menu. Nothing here touches the battle or the network: that is for who calls it.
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
      if not pose then return false, m.name .. "'s game has not reported in yet" end
      if bit32.band(pose[byte] or 0, bit) == 0 then return false, m.name .. "'s game cannot do it" end
    end
  end
  return true
end

-- May a battle that starts now have latecomers? True, or false and why not. settings: the room's values (lib/room.lua).
-- members: everybody in the room, { id, name }. poses: the last Pose of each by id (lib/pose.lua), nil for who sent none.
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
-- menu, and a menu later for each EACH units more, but before the MOST_TURNSth at the latest. Nobody knows how far away
-- somebody in another room is, or somebody without a Pose: FAR.
local NEAR, EACH, MOST_TURNS, FAR = 300, 450, 6, 4

local function whole(v, least, most) return type(v) == "number" and v >= least and v <= most and v % 1 == 0 end

-- Before which menu of the party's a player's characters come; 0: they are there from the start.
local function turns_for(host, pose)
  if not pose or pose.fresh ~= true or pose.room ~= host.room then return FAR end
  local x, y, z = pose.x - host.x, pose.y - host.y, pose.z - host.z
  local far = math.sqrt(x * x + y * y + z * z)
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
-- o.host: the host's id. o.host_pos: { room, x, y, z }. o.member_poses: by id, { room, x, y, z, fresh }. o.seats: who has each
-- character, by number from 0, or a lib/seats.lua table (nobody's are the host's). o.party_front: the line, 255 for an empty
-- slot. o.party_reserve: the others, 255 for a free place. o.caught: the id of the player whom a fiend's touch pulled into
-- this battle: it began where they are, so they are there wherever that is.
--
-- { front, late, line, reserve }: the line as it is, who of it comes late { slot, chr, arrive }, and the two lists to begin
-- the battle with, where who comes late waits in the reserve. With nobody late the Start says nothing of Rally.
function rally.plan(o)
  if not o.host or not o.host_pos then return nil, "nobody knows where the host is" end
  local front, reserve, seats = {}, {}, o.seats.owners or o.seats
  for i = 1, SLOTS do front[i] = o.party_front[i] or NOBODY end
  for i, chr in ipairs(o.party_reserve) do reserve[i] = chr end
  local why = flaw(front, {})
  if why then return nil, why end

  local late, first, standing = {}, nil, false
  for slot = 0, SLOTS - 1 do
    local chr = front[slot + 1]
    if chr ~= NOBODY then
      local id = seats[chr] or 0
      local there = id == 0 or id == o.host or id == o.caught or chr > LAST_LATE
      local arrive = there and 0 or turns_for(o.host_pos, o.member_poses[id])
      if arrive == 0 then standing = true
      else
        late[#late + 1] = { slot = slot, chr = chr, arrive = arrive }
        if not first or arrive < late[first].arrive then first = #late end
      end
    end
  end
  if not standing then table.remove(late, first) end -- somebody has to: who would come first, in the lowest slot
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

return rally
