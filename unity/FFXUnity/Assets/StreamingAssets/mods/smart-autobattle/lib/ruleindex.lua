-- Smarter Autobattle (lane B544): where each character's rules are in a profile, so a turn does not look at every
-- rule. Rules.decide walked the whole profile on every turn to find the few rules whose character was the actor's,
-- asked every rule again whether one protects a chest, and walked it once more to find the rule that decided, by
-- its id: O(rules) a turn (119 rules were 11 resumes). The index keeps, per character, the positions of its rules
-- and of the "any" rules, in profile order. A turn then walks only those, in that order, so it looks at the same
-- rules in the same order as the scan did and decides the same (the EditMode test
-- ModdingTests.B544TheIndexedTurnDecidesWhatTheScanDoes compares the two on random profiles).
--
-- The index is a prefix: it covers the first rules of the profile, as far as the turns have reached, and the turns
-- write it themselves. A turn writes a rule down as it reaches it, so no one call of the mod grows with a profile
-- (a turn that reaches far was a scan before, and still is, one rule at a time), and a turn that ends early, on one
-- of its own rules, leaves the rest to the next one. Among the rules written down a turn skips the ones that are
-- neither its character's nor "any"; those past them it looks at one by one, as before, and writes them down as it
-- passes. A profile no turn ever walks to the end of is indexed as far as its turns go.
--
-- The app announces every change of its rules (main.lua hands this module to the rules with Rules.use_index;
-- app:rules_changed and app:adopt_profile call Rules.reindex): what was written down is dropped then, and the
-- turns that follow write it again. A table that was never announced, or is not the one announced last, is always
-- walked whole. What the index offers are positions only, and each rule there is looked at as the scan looked at
-- it, so a rule turned off without an announcement is still passed over, and a profile that grew or shrank without
-- one is written down again from its first rule. A rule's character or id, or its place in the profile, changed in
-- place without an announcement is the one thing the index cannot see.
local M = {}

local HUGE = math.huge
local EMPTY = {}

-- The one indexed table (the profile in use): { rules = the table, gen = the changes announced for it, len = its
-- length as last seen, upto = how many of its first rules are written down, any = the positions of the "any" rules
-- among them, by = a character's rules' positions among them (by actor), unnamed = those of rules naming a
-- character the game does not know (they match only an actor that is nil), chest = the positions of the rules among
-- them that may protect a chest, ids = a rule id's first position among them, noid = the first position of a rule
-- among them without an id }.
local cur = nil

local function is_any(c)
  return not c or c == "" or c == "any" or c == "*"
end

local function add(lists, key, position)
  local list = lists[key]
  if not list then
    list = {}
    lists[key] = list
  end
  list[#list + 1] = position
end

local function fresh(ix)
  ix.any, ix.by, ix.unnamed, ix.chest, ix.ids, ix.noid = {}, {}, {}, {}, {}, nil
end

-- Whether what was written down of <ix> is still where it was written. A profile that grew or shrank with no
-- announcement may have its rules anywhere now: what was written down is dropped here then (the turns that follow
-- write it again from the first rule), as an announcement drops it.
local function kept(ix)
  if ix.len == #ix.rules then return true end
  ix.upto, ix.len = 0, #ix.rules
  fresh(ix)
  return false
end

--- Announces that <rules> changed in place, or is the profile in use now (another table than before). What was
--- written down is dropped here; the turns that follow write it again, a rule at a time as they reach them.
function M.changed(rules)
  if type(rules) ~= "table" then
    cur = nil
    return
  end
  if not cur or cur.rules ~= rules then
    cur = { rules = rules, gen = 1, len = #rules, upto = 0 }
  else
    cur.gen, cur.upto, cur.len = cur.gen + 1, 0, #rules
  end
  fresh(cur)
end

-- One rule, at position <i>, as a turn looking at it sees it. Whose it is follows Rules.matches_character: "any"
-- (nil, false, "", "any", "*") is every actor's; a number is that actor's; a name is the party member or aeon it
-- names; anything else is the nil actor's only. A rule that may protect a chest is one whose when holds "chest_"
-- or whose target is a chest (asked again, live, of these few).
local function record(Rules, ix, rules, i)
  local r = rules[i]
  local when = r.when
  if (type(when) == "string" and when:find("chest_", 1, true) ~= nil) or r.target == "chest" then
    ix.chest[#ix.chest + 1] = i
  end
  local c = r.character
  if is_any(c) then
    ix.any[#ix.any + 1] = i
  elseif type(c) == "number" then
    if c == c then add(ix.by, c, i) end -- a number that is not a number (NaN) is nobody's
  elseif type(c) == "string" then
    local num = tonumber(c)
    if num then
      if num == num then add(ix.by, num, i) end
    else
      local id = Rules.CHARACTER_IDS[c:lower()]
      if id ~= nil then add(ix.by, id, i) else ix.unnamed[#ix.unnamed + 1] = i end
    end
  else
    ix.unnamed[#ix.unnamed + 1] = i
  end
  local id = r.id
  if id == nil then
    ix.noid = ix.noid or i
  elseif not (type(id) == "number" and id ~= id) and ix.ids[id] == nil then
    ix.ids[id] = i
  end
end

local function own_of(ix, actor)
  if actor == nil then return ix.unnamed end
  if type(actor) == "number" and actor ~= actor then return EMPTY end
  return ix.by[actor] or EMPTY
end

local function step_all(i) return i + 1 end

-- The walk of one turn. next(i) is the position after <i> of the next rule the turn looks at, or past the last
-- one; it is asked for as the turn reaches <i>, before the rule there is looked at (so a rule is written down
-- also when the turn ends on it). Among the rules written down (the first <upto>) the turn goes to the next of
-- the "any" rules and of its own character's only; the walk looks at position 1 before its first step, whoever's
-- rule it is, so one there is not offered again. Past them every rule is looked at, and written down as it is
-- reached, as long as this walk began on the rules as announced: one announced again, or longer or shorter, while
-- the walk yielded goes on from where the plain scan would be and writes nothing down.
local function walker(Rules, ix, rules, actor)
  local gen, any, own = ix.gen, ix.any, own_of(ix, actor)
  local upto, na, no = ix.upto, #any, #own
  local ka, ko, scan, live = 1, 1, upto == 0, true
  return function(i)
    if live and (cur ~= ix or ix.gen ~= gen or ix.upto < upto or not kept(ix)) then
      live = false -- announced again, longer or shorter with no announcement, or what was written down was
      -- dropped, while the walk yielded
    end
    if not live then return i + 1 end
    if not scan then
      while ka <= na and any[ka] <= i do ka = ka + 1 end
      while ko <= no and own[ko] <= i do ko = ko + 1 end
      local a, o = ka <= na and any[ka] or HUGE, ko <= no and own[ko] or HUGE
      local nxt = a < o and a or o
      if nxt <= upto then return nxt end
      scan = true
      if i < upto then return upto + 1 end -- nothing of the turn's until the end of what is written down
    end
    if i == ix.upto + 1 then
      record(Rules, ix, rules, i)
      ix.upto, ix.len = i, #rules
    end
    return i + 1
  end
end

--- What the walk of one turn steps with: next(i) is the position after <i> of the next rule the turn looks at, or
--- past the last one. <i> is the position just reached, so the plain walk's next position is i + 1: that is what
--- this is for a table that was not announced, and past the rules written down of an announced one (which also
--- writes the index). Among the rules written down only those that are the actor's character's or "any" are looked
--- at, in profile order.
function M.advancer(Rules, rules, actor)
  local ix = cur
  if not ix or ix.rules ~= rules then return step_all end
  return walker(Rules, ix, rules, actor)
end

local function may_guard_chest(r)
  return r.enabled and (r.target == "chest" or (type(r.when) == "string" and r.when:find("chest_", 1, true) ~= nil))
end

--- Whether one of <rules>' rules that is on protects a chest: asked of the rules written down that may, and of
--- every rule past them in order (as Rules.chest_guard_scan asks all of them).
function M.chest_guard(Rules, rules)
  local ix = cur
  if not ix or ix.rules ~= rules then return Rules.chest_guard_scan(rules) end
  kept(ix)
  local chest = ix.chest
  for k = 1, #chest do
    if may_guard_chest(rules[chest[k]]) then return true end
  end
  for i = ix.upto + 1, #rules do
    if may_guard_chest(rules[i]) then return true end
  end
  return false
end

--- The first position of a rule of <rules> whose id is <base>, nil when there is none; <base> nil finds the first
--- rule without an id. Found among the rules written down, and past them in order, as M.decide walked them before.
function M.rule_position(rules, base)
  local ix = cur
  local at = nil
  if not ix or ix.rules ~= rules then
    for i = 1, #rules do
      if rules[i].id == base then return i end
    end
    return nil
  end
  kept(ix)
  if base == nil then
    at = ix.noid
  elseif not (type(base) == "number" and base ~= base) then
    at = ix.ids[base]
  end
  if at then return at end
  for i = ix.upto + 1, #rules do
    if rules[i].id == base then return i end
  end
  return nil
end

--- For tests and the log: how far the index of <rules> is. nil when <rules> was not announced (always walked
--- whole); else { complete = whether every rule of it is written down, gen = the changes announced, upto = the
--- rules written down so far, n = the profile's length }.
function M.status(rules)
  local ix = cur
  if not ix or ix.rules ~= rules then return nil end
  kept(ix)
  return { complete = ix.upto >= #rules, gen = ix.gen, upto = ix.upto, n = #rules }
end

return M
