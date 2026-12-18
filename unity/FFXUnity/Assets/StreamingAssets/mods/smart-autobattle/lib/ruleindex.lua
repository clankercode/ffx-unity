-- Smarter Autobattle (lane B544): where each character's rules are in a profile, so a turn does not look at every
-- rule. Rules.decide walked the whole profile on every turn to find the few rules whose character was the actor's,
-- asked every rule again whether one protects a chest, and walked it once more to find the rule that decided, by
-- its id: O(rules) a turn (119 rules were 11 resumes). The index keeps, per character, the positions of its rules
-- and of the "any" rules, in profile order. A turn then walks only those, in that order, so it looks at the same
-- rules in the same order as the scan did and decides the same (the EditMode test
-- ModdingTests.B544TheIndexedTurnDecidesWhatTheScanDoes compares the two on random profiles).
--
-- The index is built from the rules as they are at one moment. The app announces every change of its rules
-- (main.lua hands this module to the rules with Rules.use_index; app:rules_changed and app:adopt_profile call
-- Rules.reindex), and a walk that yielded takes the new index when it goes on. A table that was never announced, or
-- is not the one announced last, is not indexed: it is scanned rule by rule, as before. What the index offers are
-- candidates only, and each is looked at as the scan looked at it, so a rule turned off, or given another
-- character, without an announcement is still passed over.
local M = {}

local HUGE = math.huge
local EMPTY = {}

-- The one indexed table: { rules = the table, gen = the changes announced for it, built = the gen it is indexed
-- as of, n = its length as indexed, any = the positions of the "any" rules, by = a character's rules' positions
-- (by actor), unnamed = those of rules naming a character the game does not know (they match only an actor that
-- is nil), chest = the positions of the rules that protect a chest, ids = a rule id's first position, noid = the
-- first position of a rule without an id, walks = per actor the positions a turn walks, walk_nil = the same for an
-- actor that is nil }.
local cur = nil

local function is_any(c)
  return c == nil or c == "" or c == "any" or c == "*"
end

local function add(lists, key, position)
  local list = lists[key]
  if not list then
    list = {}
    lists[key] = list
  end
  list[#list + 1] = position
end

-- Both lists ascending, as one ascending list (they never share a position).
local function merge(a, b)
  if #a == 0 then return b end
  if #b == 0 then return a end
  local out, i, j = {}, 1, 1
  while i <= #a and j <= #b do
    if a[i] < b[j] then
      out[#out + 1] = a[i]
      i = i + 1
    else
      out[#out + 1] = b[j]
      j = j + 1
    end
  end
  while i <= #a do
    out[#out + 1] = a[i]
    i = i + 1
  end
  while j <= #b do
    out[#out + 1] = b[j]
    j = j + 1
  end
  return out
end

-- One pass over the rules, in order. Whose a rule is follows Rules.matches_character: "any" (nil, "", "any", "*")
-- is every actor's; a number is that actor's; a name is the party member or aeon it names; anything else is the
-- nil actor's only. The chest guard's question is asked here of every rule in order, as Rules.chest_guard_enabled
-- asked it (a rule that cannot be asked throws here, as it did there).
local function build(Rules, rules)
  local ix = cur
  local any, by, unnamed, chest, ids = {}, {}, {}, {}, {}
  local noid = nil
  local n = #rules
  for i = 1, n do
    local r = rules[i]
    if r.enabled and (r.when:find("chest_", 1, true) ~= nil or r.target == "chest") then chest[#chest + 1] = i end
    local c = r.character
    if is_any(c) then
      any[#any + 1] = i
    elseif type(c) == "number" then
      if c == c then add(by, c, i) end -- a number that is not a number (NaN) is nobody's
    elseif type(c) == "string" then
      local num = tonumber(c)
      if num then
        if num == num then add(by, num, i) end
      else
        local id = Rules.CHARACTER_IDS[c:lower()]
        if id ~= nil then add(by, id, i) else unnamed[#unnamed + 1] = i end
      end
    else
      unnamed[#unnamed + 1] = i
    end
    local id = r.id
    if id == nil then
      noid = noid or i
    elseif not (type(id) == "number" and id ~= id) and ids[id] == nil then
      ids[id] = i
    end
  end
  ix.n, ix.any, ix.by, ix.unnamed, ix.chest, ix.ids, ix.noid = n, any, by, unnamed, chest, ids, noid
  ix.walks, ix.walk_nil = {}, nil
  ix.built = ix.gen
end

-- The index of <rules>, built as of its last announcement; nil when <rules> is not indexed (never announced, or
-- another table was announced since): the scan. A change of the table's length without an announcement (a rule put
-- in or taken out by hand) is read as an announcement too.
local function current(Rules, rules)
  local ix = cur
  if not ix or ix.rules ~= rules then return nil end
  if ix.built ~= ix.gen or ix.n ~= #rules then build(Rules, rules) end
  return ix
end

--- Announces that <rules> changed in place, or is the profile in use now (another table than before). The rules
--- are indexed again at the next turn, not here.
function M.changed(rules)
  if type(rules) ~= "table" then
    cur = nil
  elseif not cur or cur.rules ~= rules then
    cur = { rules = rules, gen = 1, built = 0 }
  else
    cur.gen = cur.gen + 1
  end
end

-- The positions a turn of <actor> walks: the "any" rules' and its own character's, ascending. Kept per actor for
-- as long as the index is as announced.
local function walk_of(ix, actor)
  if actor == nil then
    local w = ix.walk_nil
    if not w then
      w = merge(ix.any, ix.unnamed)
      ix.walk_nil = w
    end
    return w
  end
  local w = ix.walks[actor]
  if w then return w end
  local own = (type(actor) == "number" and actor ~= actor) and EMPTY or (ix.by[actor] or EMPTY)
  w = merge(ix.any, own)
  if not (type(actor) == "number" and actor ~= actor) then ix.walks[actor] = w end
  return w
end

local function step_all(i) return i + 1 end

--- What the walk of one turn steps with: next(i) is the position after <i> of the next rule the turn looks at, or
--- past the last one. <i> is the position just looked at, so the scan's next position is i + 1, and that is what
--- this is without an index (every rule is looked at). The walk looks at position 1 before its first step, whoever's
--- rule it is, so a candidate there is not offered again.
function M.advancer(Rules, rules, actor)
  local ix = current(Rules, rules)
  if not ix then return step_all end
  local w = walk_of(ix, actor)
  local gen, k, m = ix.gen, (w[1] == 1) and 1 or 0, #w
  local plain = false
  return function(i)
    if not plain and (cur ~= ix or gen ~= ix.gen) then
      -- The rules changed while the walk yielded: go on from where the scan would be, with the index as it is
      -- now, or with the scan when the table is no longer the one announced.
      if current(Rules, rules) then
        w = walk_of(ix, actor)
        gen, m = ix.gen, #w
        k = 0
        while k < m and w[k + 1] <= i do k = k + 1 end
      else
        plain = true
      end
    end
    if plain then return i + 1 end
    k = k + 1
    if k <= m then return w[k] end
    return HUGE
  end
end

--- Whether one of <rules>' rules that is on protects a chest: asked of the rules the index knows may, or of every
--- rule in order (Rules.chest_guard_scan) when <rules> is not indexed.
function M.chest_guard(Rules, rules)
  local ix = current(Rules, rules)
  if not ix then return Rules.chest_guard_scan(rules) end
  local chest = ix.chest
  for k = 1, #chest do
    local r = rules[chest[k]]
    if r.enabled and (r.when:find("chest_", 1, true) ~= nil or r.target == "chest") then return true end
  end
  return false
end

--- The first position of a rule of <rules> whose id is <base>, nil when there is none; <base> nil finds the first
--- rule without an id. The rules are walked for it when <rules> is not indexed, as M.decide did.
function M.rule_position(rules, base)
  local ix = cur
  if not ix or ix.rules ~= rules or ix.built ~= ix.gen or ix.n ~= #rules then
    for i = 1, #rules do
      if rules[i].id == base then return i end
    end
    return nil
  end
  if base == nil then return ix.noid end
  if type(base) == "number" and base ~= base then return nil end
  return ix.ids[base]
end

--- For tests and the log: whether <rules> is indexed, and as what. nil when it is not (the scan).
function M.status(rules)
  local ix = cur
  if not ix or ix.rules ~= rules or ix.built ~= ix.gen or ix.n ~= #rules then return nil end
  return { n = ix.n, any = #ix.any, chest = #ix.chest }
end

return M
