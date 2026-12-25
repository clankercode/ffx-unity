-- Fiend Master: some players of a room command the party, others the fiends. Who does which, as plain Lua: every client asks
-- the same rules of the same room (the relay tells all of them each member's role), and what counts for a battle is what its
-- Start then says.
local fiends = {}

-- A member's role, as SetState sends it: 1 wants the fiends, 0 the party.
fiends.WANTS = 1

-- Who gets the fiends: those of `players` (ids in join order) who want them. When all do, the host plays the party, since
-- somebody has to. With none the fiends act on their own: nobody is made to play them. So the room setting `fiend_master`, by
-- which the desktop mod pins one player to the fiends, is not read; it changes nothing between FFXU's games, since the
-- host's Start names every seat.
function fiends.masters(room, players)
  local out, all = {}, true
  for _, id in ipairs(players) do
    if room.members[id].role == fiends.WANTS then out[#out + 1] = id else all = false end
  end
  if all then
    for i, id in ipairs(out) do if id == room.host then table.remove(out, i) break end end
  end
  return out
end

return fiends
