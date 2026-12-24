-- Who commands whom in a shared battle. Plain Lua without a clock or the network: every game keeps one of these a battle,
-- made from the Start's seats and changed only by what the relay brings in one order, so all of them agree.
--
-- Actor slots: 0 to 6 the seven characters, 7 Seymour, 8 to 0x11 the aeons, 0x14 to 0x1B the monsters; 31 seats in all.
-- A seat holds a player's id; 0 is nobody's, and the game's own mind chooses there.
local seats = {}
seats.__index = seats

seats.COUNT = 31
local CHARACTERS_LAST, SEYMOUR, PARTY_LAST, YUNA = 6, 7, 0x11, 1
local MONSTER_FIRST, MONSTER_LAST = 0x14, 0x1B

-- The seats of a Co-op battle, or nil and why. players: the ids of those who play, in join order. The characters are dealt
-- round, the host first; Seymour stays with the host, and the aeons go with Yuna.
function seats.plan(players, host)
  local order, plays = { host }, false
  for _, id in ipairs(players) do
    if id == host then plays = true else order[#order + 1] = id end
  end
  if not plays then return nil, "the host only watches" end
  local owners = {}
  for slot = 0, seats.COUNT - 1 do
    owners[slot] = slot <= CHARACTERS_LAST and order[slot % #order + 1] or 0
  end
  owners[SEYMOUR] = host
  for slot = SEYMOUR + 1, PARTY_LAST do owners[slot] = owners[YUNA] end
  return owners
end

-- The seats of a battle that starts, or nil and why this version cannot play them. owners: [0 to 30], as a Start has them.
-- take_turns: the party's turns go round the players, whoever's character is up.
function seats.new(owners, take_turns)
  if type(owners) ~= "table" then return nil, "no seats" end
  local self = setmetatable({ owners = {}, moved = {}, rotation = {}, take_turns = take_turns == true, count = 0 }, seats)
  local seen = {}
  for slot = 0, seats.COUNT - 1 do
    local id = owners[slot]
    if type(id) ~= "number" or id < 0 or id > 0xFFFFFFFF or id % 1 ~= 0 then return nil, "seat " .. slot .. " is no player" end
    if slot <= PARTY_LAST and id == 0 then return nil, "seat " .. slot .. " is empty" end
    if slot > PARTY_LAST and id ~= 0 then return nil, "a player commands monsters" end
    self.owners[slot] = id
    if slot <= CHARACTERS_LAST and not seen[id] then
      seen[id] = true
      self.rotation[#self.rotation + 1] = id
    end
  end
  return self
end

-- Whose menu point this is: a player's id, or 0. To be asked once for each, in the order the battle comes to them: taking
-- turns, the party's turns are counted here. A Switch brings a second one in the same turn, which is the same player's.
function seats:point(turn, actor)
  if actor > PARTY_LAST or not self.take_turns then return self.owners[actor] or 0 end
  if turn ~= self.turn then self.turn, self.count = turn, self.count + 1 end
  return self.rotation[self:place()]
end

-- The place in the round whose turn the last menu point is.
function seats:place() return (self.count - 1) % #self.rotation + 1 end

-- Whose the last menu point is now, after seats may have moved.
function seats:whose(actor)
  if actor > PARTY_LAST or not self.take_turns then return self.owners[actor] or 0 end
  return self.rotation[self:place()]
end

-- The places a player has in the round, as { [place] = true }.
function seats:places(id)
  local out = {}
  for i, who in ipairs(self.rotation) do if who == id then out[i] = true end end
  return out
end

-- A player's seats go to another, and their place in the round with them, so that it keeps its length and every game goes
-- on counting the same turns. Answers how many seats moved.
function seats:move(from, to)
  if from == 0 or from == to then return 0 end
  local n = 0
  for slot = 0, PARTY_LAST do
    if self.owners[slot] == from then self.owners[slot], self.moved[slot], n = to, true, n + 1 end
  end
  for i, id in ipairs(self.rotation) do if id == from then self.rotation[i] = to end end
  return n
end

-- Does a player hold a seat, or a place in the round?
function seats:holds(id)
  for slot = 0, PARTY_LAST do if self.owners[slot] == id then return true end end
  return false
end

-- May this player command the actor? Judged when a command arrives, before anybody can know whose turn it will be: taking
-- turns, anyone of the round may, for any of the party. What nobody holds is the host's to decide.
function seats:may(who, actor, host)
  if actor <= PARTY_LAST then
    if not self.take_turns then return self.owners[actor] == who end
    for _, id in ipairs(self.rotation) do if id == who then return true end end
    return false
  end
  return actor >= MONSTER_FIRST and actor <= MONSTER_LAST and who == host
end

-- Does the menu of this actor open only when the game has come to it and nothing was chosen for it before?
function seats:asks(actor) return self.take_turns or self.moved[actor] == true end

-- What the game is told for each seat: "local" (this player's menu opens), "remote" (the turn waits) or "ai". Taking turns
-- everything of the party waits, but for the menu point that is ours (`up`): then its menu opens. So does a seat that was
-- another's before: what they chose for it earlier comes first, and only here is it known whether there is something.
function seats:here(me, up)
  local out = {}
  for slot = 0, seats.COUNT - 1 do
    local mine
    if self.take_turns then mine = up == true
    else mine = self.owners[slot] == me and (up == true or not self.moved[slot]) end
    out[slot] = slot > PARTY_LAST and "ai" or mine and "local" or "remote"
  end
  return out
end

return seats
