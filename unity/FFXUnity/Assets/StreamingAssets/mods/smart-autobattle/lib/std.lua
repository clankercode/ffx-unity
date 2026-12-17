-- Smarter Autobattle (lane B523): the small standard library profiles call, so a routine is written once and
-- named in a profile instead of spelled out rule by rule. `auto_revive` is the owner routine: Phoenix Down
-- first, then Life only when no Down can be used or Life costs 1 MP. The battle panel's Auto-revive checkbox
-- (default on) is this routine's switch; without the checkbox the profile verb `auto_revive` still runs it.
--
-- A routine answers a decision table ({ mode = "command", command, parent, target, ... }) or nil when it has
-- nothing to do this turn, exactly as lib/rules.lua's decide builds them. The context is the decide's ctx:
-- commands (the actor's live catalog, each with name/mp/usable/count), allies (the living party battlers) and
-- actor (this turn's actor). Dead allies are not in ctx.allies (lib/rules.lua drops them), so the KO list the
-- routine needs is passed as ctx.ko: the dead party members, lowest index first (the order the game lists
-- them). Nothing here allocates beyond the decision it returns.
local M = {}

-- The first usable command named <want> (case-insensitive) in <commands>, or nil. A usable command the game
-- lists with no uses left (count 0 on an item) is not usable: the host marks it unusable already, count is
-- only a belt.
local function find(commands, want)
  if not commands then return nil end
  local wl = want:lower()
  for i = 1, #commands do
    local c = commands[i]
    if c.usable and (c.count == nil or c.count > 0) and c.name and c.name:lower() == wl then
      return c
    end
  end
  return nil
end

-- Revive the first KO'd ally in <ctx.ko> (allies[1] order: the game's party order): a Phoenix Down when one
-- can be used, else Life when it costs 1 MP, else nothing (the caller goes on with its own rules; a full-cost
-- Life is never spent by the routine, so a profile that wants it writes its own rule).
function M.auto_revive(ctx)
  local ko = ctx and ctx.ko
  if not ko or #ko == 0 then return nil end
  local target = ko[1].index
  local down = find(ctx.commands, "Phoenix Down")
  if down then
    return {
      mode = "command", command = down.id, parent = down.parent_id, target = target,
      rule_id = "auto_revive", label = down.name, is_heal = true,
    }
  end
  local life = find(ctx.commands, "Life")
  if life and (life.mp or 0) == 1 then
    return {
      mode = "command", command = life.id, parent = life.parent_id, target = target,
      rule_id = "auto_revive", label = life.name, is_heal = true,
    }
  end
  return nil
end

-- Whether anyone is KO'd (the `ally_ko` condition): the routine has work.
function M.any_ko(ctx)
  return ctx ~= nil and ctx.ko ~= nil and #ctx.ko > 0
end

-- The reserve member (from ctx.reserve) who can act and is known to have <want>, or nil. Knowing is what the
-- mod has learned this battle (ctx.knows: index -> { lower-name = true }, filled from each actor's own catalog
-- as its turn came) plus the host's own steal knowledge for Steal/Mug, which the host reads for every reserve
-- member whether or not they have acted yet. A member nobody has seen act and the host does not know is not
-- guessed at: the routine passes, and the profile's next rule takes the turn.
function M.reserve_with(ctx, want)
  local ab = ctx.ab_state
  if not ab or not ab.swap_allowed or not ab.reserve then return nil end
  local wl = want:lower()
  for i = 1, #ab.reserve do
    local r = ab.reserve[i]
    if r.can_act and not r.dead and not r.stone then
      local known = ctx.knows and ctx.knows[r.index] and ctx.knows[r.index][wl]
      local host_knows = (wl == "steal" and r.can_steal) or (wl == "mug" and r.can_mug or (wl == "steal" and r.can_mug))
      if known or host_knows then return r.index end
    end
  end
  return nil
end

-- Swap the actor out for the reserve member who has <want> (the `swap_has:<name>` action). Nil when nobody
-- suitable can be swapped in now.
function M.swap_for(ctx, want)
  local member = M.reserve_with(ctx, want)
  if member == nil then return nil end
  return { mode = "swap", member = member, rule_id = "auto_swap", label = "Swap (has " .. want .. ")" }
end

-- Note what <actor> can do, from its own catalog: ctx.knows[actor][lower name] = true for every usable
-- command. Called once a turn by the decide, before its walk, so a member's abilities are known from its
-- first own turn on, and the host's steal flags cover Steal/Mug before that.
function M.learn(ctx, actor, commands)
  if not commands then return end
  local mine = ctx.knows[actor]
  if not mine then
    mine = {}
    ctx.knows[actor] = mine
  end
  for i = 1, #commands do
    local c = commands[i]
    if c.usable and c.name then mine[c.name:lower()] = true end
  end
end

return M
