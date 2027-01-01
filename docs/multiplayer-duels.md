# Duels: the records, the level sync and the rules

Lanes `mp-duel-records` and `mp-duel-engine`. What travels, what a character fights with, both teams in one save block, the
rules both games have to agree on, and how the battle is started and ended. In the bundled multiplayer mod `lib/duels.lua` has
the way from a challenge to the Start, `lib/duel_fight.lua` the messages of the battle and `lib/duel_ui.lua` the windows (its
README, "Duels"); they call `ffxu.battle_sync` ([modding.md](modding.md#duels)). The fight itself is native:
[multiplayer-duel-engine.md](multiplayer-duel-engine.md).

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
| `PvpStart.cs` | Seats, the challenger's Start (`Make`), the check against what was agreed, who drops out, who may challenge |
| `PvpFacts.cs` | The player's own save and tables from the running game, and the team made of them |
| `StartCodec.cs` | The Start on the wire: with rule `0x20` the opponent block stands before the two encounter bytes |
| `../SharedBattle.Duel.cs` | The duel as a shared battle, in both games alike |
| `../ModHost.Duel.cs` | The calls for a mod |
| `Interop/BattleDuelState.cs` | The sides, for whoever draws the battle: `FfxGame.DuelState`. The start of a duel tells them to `BattleSides` too ([multiplayer-duel-ui.md](multiplayer-duel-ui.md)) |

Everything read from another player is refused with a reason, never with an exception.

## A duel, in the order of the calls

1. **May they?** `PvpGate.Check` on the challenger's side, `PvpGate.RoomAllows` on the other's.
2. **After the draft** each game sends `PvpFacts.Team(picks, bracket)` of its player's own save: `PvpSave.Team` with
   `PvpSync.Sums` over the save's grid. The two tables, node kinds and a_ability, come from the player's own game.
3. **The other's records arrive:** `DuelWire.Read`, then `OpponentTeam.Playable()` before anything is shown. A character without
   a weapon crashes the original's battle load. The characters have to be that player's picks, in their order.
4. **The challenger's Start:** `PvpStart.Make` with the rules of `PvpRules.For`. An item used meanwhile calls the duel off
   (`Changed`). No `ParityV1`, no duel.
5. **The accepter** asks `PvpStart.TakesStart`.
6. **Both games** call `SharedBattle.PlayDuel` with that Start and what their own player agreed to. It holds the Start against
   that (`PvpStart.Problem`), arms and seats, borrows the player's save for `PvpApply.Field(...).Save` and drives the battle.
   The challenger has no battle of its own to share: it is driven as the accepter's is, waits for Ready, and says Go.
7. **Every turn** the native hash is sent as it comes.
8. **Out of it:** `Dropped` and `Left` get every Dropped of the battle and every member who left, in the relay's order, the
   game's own too. `Forfeit` is this player's own way out.
9. **The end:** a `duel` event says who has won, as soon as the game knows it, and the player's save is back byte for byte: a
   duel wins, spends and loses nothing.

## Auto-Life

Whom Auto-Life brings back is not out, if both games are FFXUs that know this rule. Each says so in its announce
("duel_auto_life"), and the challenger's Start has it as flag `0x80` of the opponent block (`OpponentBlock.AutoLife`). The
accepter plays by what the Start says. The desktop mod and the web client refuse a block with any flag and judge without this
rule, so against them the flag is 0 and a team has lost when its last one falls, whatever they have on. They would need the
rule and a way to say so: the desktop mod's `PvpTeams.Result` and its `pvp_flags`.

## What is easy to get wrong

- **The bags in the hash are the Start's**, and stay the same all battle: A's from the Start's save, B's from the block. The game's
  own bag is A's in both games, so B's items come out of A's. The desktop mod does the same.
- **The order in which gear finds its slots is part of the protocol.** Free slots first, then those of the challenger's gear for B's
  characters; weapons worn, armours worn, then the rest. Two games that place it differently are out of sync.
- **A character who wears none of a kind loses the first piece of that list** in the battle. The desktop mod does so, and both games
  have to agree.
- **Sixteen pieces of a kind** are all a record carries, so team A's lists are cut to sixteen too.
- **The native turn hash has the duel's part in it already** (the stats, both bags, who left). `PvpHash.Extend` is for a game that
  hashes the battle alone, and for the published vectors: never call it on what the tap gives.
- **The save borrow is used in its own way** ([multiplayer-save-borrow.md](multiplayer-save-borrow.md)). Both players' saves are
  borrowed, not only a guest's. Nobody is said to command anybody (`ffxu_save_borrow_commanded`), as whoever does is paid after a
  win, and the game's word for a duel's end is "won" in both games. Of the player's own only the settings stay in the block: the
  names are the six duelists'.
- **Go is the line, in the relay's order.** Before it a duel is called off, after it whoever is out has lost. So let the battle
  go when the relay brings Go back, on the challenger's game too, not when it is sent. A report of silence means the other one,
  and the first one the relay ordered decides for both games.
- **The game's result comes first.** Seconds pass between the deciding blow and the battle's end, and who leaves in them has not
  lost by it. `SharedBattle` asks the native side before a forfeit, a Dropped, a member who left or a lost link counts.
- **An end without an answer** (a load, the title, a soft reset) is a forfeit after Go. The other game waits for this player's
  turns, so it has to be told: the `duel` event has `tell`.
- **`DuelSave`, `MayStart` and `StartLost`** are the desktop mod's own bookkeeping of the same things. Here the native borrow and
  the drive's refusals do that work.

## Tests

`PvpSyncTests`, `PvpRecordsTests`, `PvpApplyTests` and `PvpStartTests` need nothing, and neither do those of the battle:
`StartCodecDuelTests`, `SharedBattleDuelTests`, `ModBattleSyncDuelTests` (the Lua calls) and `FfxGameBattleDuelStructTests`.
`MultiplayerCrossCodecTests` sends a duel's Start to the browser client's codec and back. `PvpVectorsTests` checks every case of
the desktop mod's published vectors, and skips itself without them:

    FFXU_TEST_PVP_VECTORS=<the mod>/docs/pvp-vectors.json tools/unity.sh test EditMode "Pvp"
