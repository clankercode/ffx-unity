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

-- The seats of a battle, or nil and why. players: the ids of those who play, in join order. masters: those of them who
-- play the fiends (lib/fiend_master.lua), nil or none for the game's own mind; the others play the party. The characters are
-- dealt round, the host first; Seymour stays with the first, and the aeons go with Yuna. The fiends are dealt round too.
function seats.plan(players, host, masters)
  local order, plays, fiends = {}, false, {}
  for _, id in ipairs(masters or {}) do fiends[id] = true end
  for _, id in ipairs(players) do
    if id == host then plays = true end
    if not fiends[id] then table.insert(order, id == host and 1 or #order + 1, id) end
  end
  if not plays then return nil, "the host only watches" end
  if #order == 0 then return nil, "nobody plays the party" end
  local owners = {}
  for slot = 0, seats.COUNT - 1 do
    owners[slot] = slot <= CHARACTERS_LAST and order[slot % #order + 1] or 0
  end
  if masters and masters[1] then
    for slot = MONSTER_FIRST, MONSTER_LAST do owners[slot] = masters[(slot - MONSTER_FIRST) % #masters + 1] end
  end
  owners[SEYMOUR] = order[1]
  for slot = SEYMOUR + 1, PARTY_LAST do owners[slot] = owners[YUNA] end
  return owners
end

-- The seats of a battle that starts, or nil and why this version cannot play them. owners: [0 to 30], as a Start has them.
-- take_turns: the party's turns go round the players, whoever's character is up. fiends: players may command monsters.
-- duel: who was not picked has no seat (0), as in the desktop mod's duels. In any other battle somebody has to play everyone.
function seats.new(owners, take_turns, fiends, duel)
  if type(owners) ~= "table" then return nil, "no seats" end
  local self = setmetatable({ owners = {}, moved = {}, seated = {}, rotation = {}, take_turns = take_turns == true, count = 0 }, seats)
  local own, seen, good = self.owners, {}, false -- (good: the last id that was found to be one)
  for slot = 0, seats.COUNT - 1 do
    local id = owners[slot]
    if id ~= good then
      if type(id) ~= "number" or id < 0 or id > 0xFFFFFFFF or id % 1 ~= 0 then return nil, "seat " .. slot .. " is no player" end
      good = id
    end
    if slot <= PARTY_LAST then
      if id == 0 and not duel then return nil, "seat " .. slot .. " is empty" end
    elseif id ~= 0 then
      if slot < MONSTER_FIRST or slot > MONSTER_LAST then return nil, "seat " .. slot .. " is nobody's" end
      if not fiends then return nil, "a player commands monsters" end
      self.commanded, self.seated[slot] = true, true -- (some player has fiends, or had them: this one)
    end
    own[slot] = id
    if slot <= CHARACTERS_LAST and id ~= 0 and not seen[id] then
      seen[id] = true
      self.rotation[#self.rotation + 1] = id
    end
  end
  return self
end

-- Do the party's turns go round, and is this actor of the party?
function seats:round(actor) return self.take_turns and actor <= PARTY_LAST end

-- Whose menu point this is: a player's id, or 0. To be asked once for each, in the order the battle comes to them: taking
-- turns, the party's menu points are counted here, each one. A Switch brings a second one in the same turn, and that is the
-- next player's (as in the desktop mod: every game comes to the same ones in the same order).
function seats:point(_, actor)
  if actor > PARTY_LAST or not self.take_turns then return self.owners[actor] or 0 end
  self.count = self.count + 1
  return self.rotation[self:place()]
end

-- The place in the round whose turn the last menu point is.
function seats:place() return (self.count - 1) % #self.rotation + 1 end

-- Whose the last menu point is now, after seats may have moved.
function seats:whose(actor)
  if actor > PARTY_LAST or not self.take_turns then return self.owners[actor] or 0 end
  return self.rotation[self:place()]
end

-- The places in the round a player's command may be for, as { [place] = true }: their own; of the host's all, since it plays
-- for whoever does not answer.
function seats:places(id, host)
  local out = {}
  for i, who in ipairs(self.rotation) do if who == id or id == host then out[i] = true end end
  return out
end

-- Does a player command fiends?
function seats:fiends(id)
  for slot = MONSTER_FIRST, MONSTER_LAST do if self.owners[slot] == id then return true end end
  return false
end

-- A player's seats go to another, and their place in the round with them, so that it keeps its length and every game goes
-- on counting the same turns. Their fiends go to nobody, whoever else commands some: the host has them act on instinct from
-- then on. Answers how many seats moved, and how many of them are nobody's now.
function seats:move(from, to)
  if from == 0 or from == to then return 0, 0 end
  local n, freed = 0, 0
  for slot = 0, MONSTER_LAST do
    if self.owners[slot] == from then
      n = n + 1
      if slot <= PARTY_LAST then self.owners[slot], self.moved[slot] = to, true
      else self.owners[slot], freed = 0, freed + 1 end
    end
  end
  for i, id in ipairs(self.rotation) do if id == from then self.rotation[i] = to end end
  return n, freed
end

-- Does a player hold a seat, or a place in the round?
function seats:holds(id)
  for slot = 0, PARTY_LAST do if self.owners[slot] == id then return true end end
  return self:fiends(id)
end

-- May this player command the actor? Judged when a command arrives, before anybody can know whose turn it will be: taking
-- turns, anyone of the round may, for any of the party. The host may for every actor: it plays for a player who does not
-- answer (it stands in for them), and decides for a monster nobody holds.
function seats:may(who, actor, host)
  if actor > PARTY_LAST and actor < MONSTER_FIRST or actor > MONSTER_LAST or who == 0 then return false end
  if who == host or self.owners[actor] == who then return true end
  if actor <= PARTY_LAST and self.take_turns then
    for _, id in ipairs(self.rotation) do if id == who then return true end end
  end
  return false
end

-- Is a command of this player for the actor known to be another's to give, so that they stand in for them? (Taking turns
-- that shows only at the menu point.)
function seats:stands_in(who, actor)
  local owner = self.owners[actor]
  return owner ~= 0 and owner ~= who and not self:round(actor)
end

-- Is this a monster nobody ever commanded? Its turns are the game's own in every game, and no command is for it.
function seats:wild(actor) return actor > PARTY_LAST and not self.seated[actor] end

-- Does the menu of this actor of the party open only when the game has come to it and nothing was chosen for it before?
function seats:asks(actor) return actor <= PARTY_LAST and (self.take_turns or self.moved[actor] == true) end

-- What the game is told for each seat: "local" (this player's menu opens; a monster's turn waits for their command),
-- "remote" (the turn waits), "ai" or "host" (the turn waits for the host's word). Taking turns everything of the party waits,
-- but for the menu point that is ours (`up`): then its menu opens. So does a seat of the party that was another's before: what
-- they chose for it earlier comes first, and only here is it known whether there is something. A monster whose player is gone
-- is "host" to the end of the battle: its turn waits for what that player chose before, or for the host's word.
function seats:here(me, up)
  local out = {}
  for slot = 0, PARTY_LAST do
    local mine
    if self.take_turns then mine = up == true
    else mine = self.owners[slot] == me and (up == true or not self.moved[slot]) end
    out[slot] = mine and "local" or "remote"
  end
  for slot = PARTY_LAST + 1, seats.COUNT - 1 do
    local owner = self.owners[slot]
    if owner == 0 then out[slot] = self.seated[slot] and "host" or "ai"
    else out[slot] = owner == me and "local" or "remote" end
  end
  return out
end

return seats
