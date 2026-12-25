-- The clocks and the book-keeping of a shared battle, as plain Lua: the time that all its deadlines count, the player's own
-- turn timer, the load barrier and the comparison of the games' hashes. Nothing here sends anything or asks the game.
local turns = {}

-- ---- the battle's time -----------------------------------------------------------------------------------------------

-- It stands still while the host is changing or our own link is down, and while another player's link is quiet or lost: for
-- each of them PAUSE_MS in WINDOW_MS at most, so that nobody can hold a battle up for good. A game that stood still itself
-- counts no more than STEP_MS for it: what the others sent meanwhile was not read yet.
turns.PAUSE_MS, turns.WINDOW_MS, turns.STEP_MS = 60000, 300000, 500
local clock = {}
clock.__index = clock

function turns.clock() return setmetatable({ ms = 0, used = {}, since = {} }, clock) end

-- now: milliseconds that only go up. held: it stands still, at nobody's cost. late: the ids whose links are quiet or lost.
function clock:tick(now, held, late)
  local dt = math.max(0, math.min(now - (self.last or now), turns.STEP_MS))
  self.last = now
  if held or dt == 0 then return self.ms end
  local paused = false
  for _, id in ipairs(late) do
    if not self.since[id] or now - self.since[id] >= turns.WINDOW_MS then self.since[id], self.used[id] = now, 0 end
    if self.used[id] < turns.PAUSE_MS then self.used[id], paused = self.used[id] + dt, true end
  end
  if not paused then self.ms = self.ms + dt end
  return self.ms
end

-- ---- the player's own turn -------------------------------------------------------------------------------------------

-- It runs from the moment the player's menu opens to the moment a command leaves it. When it is over the player's game,
-- and no other, plays on instinct for them: once for each menu point. An actor may come to a second one in the same turn, and
-- that has a time of its own.
local timer = {}
timer.__index = timer

-- limit_ms: 0 for no limit.
function turns.timer(limit_ms) return setmetatable({ limit = limit_ms, done = {} }, timer) end

-- (more points than that in one turn share the last one's time)
local POINTS = 256
local function key(turn, actor, point) return (turn * 32 + actor) * POINTS + math.min(point or 1, POINTS - 1) end

-- point: which of the actor's menu points in this turn; the first when nobody says.
function timer:open(turn, actor, ms, point)
  local k = key(turn, actor, point)
  if self.key == k or self.done[k] then return end
  self.key, self.turn, self.actor, self.since = k, turn, actor, ms
end

-- A command for this actor has left the menu. One for another actor stops nothing.
function timer:chosen(actor) if self.actor == actor then self:stop() end end

function timer:stop() self.key, self.turn, self.actor, self.since = nil, nil, nil, nil end

-- Another turn has begun: no menu of an older one is open.
function timer:next(turn)
  if self.turn and self.turn < turn then self:stop() end
  for k in pairs(self.done) do if k < key(turn, 0, 0) then self.done[k] = nil end end
end

-- The milliseconds left, or nil when no menu is open or there is no limit.
function timer:left(ms) return self.key and self.limit > 0 and math.max(0, self.limit - (ms - self.since)) or nil end

-- The turn and the actor to play on instinct now, or nil.
function timer:due(ms)
  if self:left(ms) ~= 0 then return nil end
  local turn, actor = self.turn, self.actor
  self.done[self.key] = true
  self:stop()
  return turn, actor
end

-- ---- the load barrier ------------------------------------------------------------------------------------------------

local barrier = {}
barrier.__index = barrier

-- ids: whom the host waits for, once its own battle has loaded.
function turns.barrier(ids)
  local self = setmetatable({ missing = {} }, barrier)
  for i, id in ipairs(ids) do self.missing[i] = id end
  return self
end

-- A player is ready, or will not be: gone, or out of the battle. True when they were waited for.
function barrier:drop(id)
  for i, m in ipairs(self.missing) do if m == id then table.remove(self.missing, i) return true end end
  return false
end

-- ---- are the games still the same? -----------------------------------------------------------------------------------

-- Every game tells the hash of its battle after each turn. Some are ahead, so what comes early waits for our own; nobody
-- can be further ahead than AHEAD turns. Each player is compared for themselves: made-up hashes of one hide no split from
-- another. `split`: the earliest known, { turn, id }; `news`: the ids whose first or an earlier one was just found.
turns.AHEAD = 1024
-- How far a command may be ahead of the host's game: FFXU's own limit (SharedBattle.TurnsAhead).
turns.COMMANDS_AHEAD = 64
local ledger = {}
ledger.__index = ledger

function turns.ledger()
  return setmetatable({ own = {}, early = {}, splits = {}, news = {}, last = 0, compared = 0, equal = 0 }, ledger)
end

local function compare(self, id, turn, mine, theirs)
  self.compared = self.compared + 1
  if mine == theirs then self.equal = self.equal + 1 return end
  local known = self.splits[id]
  if known and turn >= known then return false end
  self.splits[id], self.news[#self.news + 1] = turn, id
  if not self.split or turn < self.split.turn then self.split = { turn = turn, id = id } end
  return true
end

-- A player is out of the battle: what their game shows is no trouble of it any more.
function ledger:forget(id)
  self.splits[id], self.early[id], self.split = nil, nil, nil
  for other, turn in pairs(self.splits) do
    if not self.split or turn < self.split.turn then self.split = { turn = turn, id = other } end
  end
end

-- Our own turn was counted. True when a hash that waited for it shows an earlier split from its player than was known.
function ledger:mine(turn, hash)
  self.own[turn], self.own[turn - turns.AHEAD], self.last = hash, nil, turn
  local news = false
  for id, of in pairs(self.early) do
    if of[turn] then
      news = compare(self, id, turn, hash, of[turn]) or news
      of[turn] = nil
    end
  end
  return news
end

-- Another game's turn. True as above.
function ledger:theirs(id, turn, hash)
  if turn > self.last + turns.AHEAD then return false end
  local mine = self.own[turn]
  if mine then return compare(self, id, turn, mine, hash) == true end
  if turn > self.last then
    local of = self.early[id]
    if not of then of = {} self.early[id] = of end
    of[turn] = hash
  end
  return false
end

return turns
