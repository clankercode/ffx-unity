-- Fiend Master: some players of a room command the party, others the fiends. Who does which, as plain Lua: every client asks
-- the same rules of the same room (the relay tells all of them each member's role), and what counts for a battle is what its
-- Start then says.
local fiends = {}

-- A member's role, as SetState sends it: 1 wants the fiends, 0 the party.
fiends.WANTS = 1

-- Whom a host gives the fiends when nobody asked for them: the player whom the room's settings name (`fiend_master`), or the
-- first who came. The desktop mod and the web version have no button to ask by, so their hosts always do it (`all`), and
-- FFXU's do it with their players, whose games say that they can play them (their Pose's caps2). Among FFXU's players alone
-- nobody is made to play them.
local PLAYS = 0x10
local function unasked(room, players, all)
  local first
  local known = room:known()
  local named = known and known.values.fiend_master
  for _, id in ipairs(players) do
    local m = room.members[id]
    if id ~= room.host and (all or id ~= room.me and not m.ffxu and bit32.band(m.caps2 or 0, PLAYS) ~= 0) then
      if id == named then return id end
      first = first or id
    end
  end
  return first
end

-- Who gets the fiends: those of `players` (ids in join order) who want them. When all do, the host plays the party, since
-- somebody has to. When none does, one who could not ask; and with none of those the fiends act on their own. A host of
-- another game gives all of them to one player, the first who wants them, or to one who did not ask. (What a guest's game
-- shows of it before the battle is a guess: the host's Start names every seat.)
function fiends.masters(room, players)
  local out, all = {}, true
  for _, id in ipairs(players) do
    if room.members[id].role == fiends.WANTS then out[#out + 1] = id else all = false end
  end
  local host = room.members[room.host]
  if host and room.host ~= room.me and not host.ffxu then return { out[1] or unasked(room, players, true) } end
  if all then
    for i, id in ipairs(out) do if id == room.host then table.remove(out, i) break end end
  end
  if not out[1] then out[1] = unasked(room, players) end
  return out
end

return fiends
