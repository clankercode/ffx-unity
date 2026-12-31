# Duels: the records, the level sync and the rules

Lane `mp-duel-records`. The part of a duel that needs no running game: what travels, what a character fights with, both
teams in one save block, and the rules both games have to agree on. Nothing calls it yet: FFXU still refuses a duel's Start
(`StartCodec`), and `lib/duels.lua` has the way from a challenge to the Start.

Code: `Assets/FFXU/Runtime/Modding/Net/Pvp*.cs`. It is ported from the desktop multiplayer mod's pure duel code, which is in
the public domain (CC0-1.0 OR Unlicense). The browser client's code is under the AGPL: do not port from it.

## The files

| File | What |
|---|---|
| `PvpTeams.cs` | `PvpTeams` (who fights for whom, whom each side aims at, the result), `PvpDraft` (A B B A A B) |
| `PvpSync.cs` | The sphere grid's sums, the cut to the bracket, the game's own sum of base, grid and gear |
| `PvpRecords.cs` | `OpponentRecord`, `OpponentTeam` (layout version 2), `PvpBag`, `OpponentBlock` |
| `PvpWire.cs` | The messages of channel 9, the rules byte, what a duel adds to a turn's hash |
| `PvpApply.cs` | `PvpSave.Team` (a team out of a save), `PvpApply.Field` (both teams in one block), `DuelSave` (the way back) |
| `PvpStart.cs` | Seats, the Start's save and block, the check against what was agreed, who drops out, who may challenge |

Everything read from another player is refused with a reason, never with an exception.

## A duel, in the order of the calls

1. **May they?** `PvpGate.Check` on the challenger's side, `PvpGate.RoomAllows` on the other's.
2. **After the draft** each game sends `PvpSave.Team(save, picks, bracket, sums, ability)` of its player's own save.
   `sums` is `PvpSync.Sums` over the save's grid (`PvpSave.Grid`). The two tables, node kinds and a_ability, come from the
   player's own game.
3. **The other's records arrive:** `DuelWire.Read`, then `OpponentTeam.Playable()` before anything is shown. A character without
   a weapon crashes the original's battle load. The characters have to be that player's picks, in their order.
4. **The challenger's Start:** `PvpStart.Changed` (an item used meanwhile calls the duel off), then `Seats`, `SaveFor`, `Block`,
   and `PvpRules.For` for the rules. No `ParityV1` in them, no duel.
5. **The accepter** asks `PvpStart.TakesStart`, then `PvpStart.Problem`, before it takes anything from the Start.
6. **Both games** keep the player's save (`new DuelSave(live)`), then load `PvpApply.Field(...).Save`. Its `AbilityTable` goes into
   `g_BtlAbilityMap` (`0x01135E00`, 28 bytes a character), or a change of weapon in the battle would bring the unsynced stats back.
7. **Every turn** `PvpHash.Extend` carries the battle's hash on.
8. **Out of it:** `DuelDrops` gets every Dropped of the battle and every member who left, in the relay's order, the game's own too.
9. **The end:** `DuelSave.Due` is true once, when the battle ran and its status is back at 0. `Restore` then puts the player's save
   back byte for byte: a duel wins, spends and loses nothing.

## What is easy to get wrong

- **The bags in the hash are the Start's**, and stay the same all battle: A's from the Start's save, B's from the block. The game's
  own bag is A's in both games, so B's items come out of A's. The desktop mod does the same.
- **The order in which gear finds its slots is part of the protocol.** Free slots first, then those of the challenger's gear for B's
  characters; weapons worn, armours worn, then the rest. Two games that place it differently are out of sync.
- **A character who wears none of a kind loses the first piece of that list** in the battle. The desktop mod does so, and both games
  have to agree.
- **Sixteen pieces of a kind** are all a record carries, so team A's lists are cut to sixteen too.
- **The save borrow does not fit a duel as it is** ([multiplayer-save-borrow.md](multiplayer-save-borrow.md)). A duel ends in both
  games the way a won battle does, and after a win the borrow pays the spoils out: a duel has none. It also keeps the guest's own
  names in the block, where a duel needs the ones `Field` wrote. And in a duel the challenger's save has to go back too, not only
  a guest's. Its guard against saving meanwhile is needed all the same.
- **Go is the line.** Before it a duel is called off, after it whoever is out has lost. A report of silence means the other one, and
  the first one the relay ordered decides for both games.

## Tests

`PvpSyncTests`, `PvpRecordsTests`, `PvpApplyTests` and `PvpStartTests` need nothing. `PvpVectorsTests` checks every case of the desktop
mod's published vectors, and skips itself without them:

    FFXU_TEST_PVP_VECTORS=<the mod>/docs/pvp-vectors.json tools/unity.sh test EditMode "Pvp"
