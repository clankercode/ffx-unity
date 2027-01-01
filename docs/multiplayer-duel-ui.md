# Multiplayer: a duel on the battle's screens

Lane `mp-duel-battle-ui`. What FFXU's battle UI does when three party members fight three others.
[multiplayer-duel-engine.md](multiplayer-duel-engine.md) has the native side. The screens around a duel (challenge, draft,
preview, banners) are not here.

## Who is a foe: `BattleSides`

`Assets/FFXU/Runtime/UI/Battle/BattleSides.cs`. In an ordinary battle the slot says it: 20 and up are monsters. In a duel
everybody is in a party slot, so nothing may ask the slot: ask `BattleSides`.

| | |
| --- | --- |
| `IsDuel` | A duel is on screen |
| `TeamOf(slot)` | 0 team A, 1 team B, -1 neither (and always outside a duel) |
| `LocalTeam`, `ViewerTeam` | The player's team (-1 for a spectator), and the one the screen is drawn for (then team A) |
| `IsFoeOfViewer(slot)` | Fights against the player at this screen |
| `IsFoeOfActor(target, acting)` | On the game's side 1 when `acting` picks a target |
| `PlayerChooses(menus)` | The player picks a command or a target now. Ask it before `Menus.BattleTarget` or the open list is believed |
| `Result`, `Outcome` | How it ended, and in the words of `battle_end` for the viewer. Kept until the results are closed |
| `ResultsAreADuels` | The results that are up, or come next, are a duel's |

`BattlerInfo.IsFoe` and `.Team` ask it too. `BattlerInfo.Monster` stays "a real monster": Sensor, pyreflies, fiend letters,
the enemy Overdrive gauge and a fiend's picture go by that.

**Whoever starts a duel has to say which side the player is on.** The native library tells that a duel is fought and how it
ended (`ffxu_battle_sync_duel`), but not who is in which team:

```csharp
BattleSides.Announce(new DuelSideSnapshot(
    DuelSideSnapshot.Mask(teamA), DuelSideSnapshot.Mask(teamB), localTeam, nameA, nameB));
```

- Call it on both duelists' games, before `ffxu_battle_sync_drive_duel` or later. It starts nothing: the screens change once
  the native duel stands (stage 2) and go back when its battle is over. It is good for one duel.
- `BattleSides.Withdraw()` forgets a duel that did not come about.
- Without it the teams are read from the duel's save block (team A is the front line), and the player is taken for a
  spectator: **the accepter would see their own three as the foes.** Aiming works even then, as it goes by who acts.
- Names are optional; without them the panels say "Your team" and "Opponents".

## What is different on the screen

| | |
| --- | --- |
| **Aiming** | The game's side 1 is the other team of whoever picks. `AimWalk` asks for the acting battler |
| **Gauges** | The player's team where the party is, with a title. The opponents in a smaller panel at the top left |
| **The opponent's turn** | No commands, target list, mark or outline, as in a fiend's turn. The game opens no window then, and leaves the last pick in memory |
| **Turn order** | `ctb-foe` for the opponents |
| **Avatars** | The opponents stand before the turn order's foe colour. Everybody is framed as a party member |
| **Mods** | `enemy` is true for the opponents, always `revealed`, without a `monster_id`. `battle_end` says how it went for the player: a draw or a duel called off is `"fled"` |
| **Results** | Never shown. Confirm is sent where the game waits for it (`EmptyResultsSkip`), in an unfocused window too |
| **Switch** | No rule here: the native duel takes the command, and the button shows "Party · locked" |

The opponents' panel moves down for the booster badges and gets smaller where the command window leaves it too little room.
Both panels are keep-outs for the mods' windows. None of it is made before the first duel.

## Checks

`BattleSidesTests` and `BattleDuelUiTests`. `--duel-sides=0,1:2[:a|b]` draws any battle as a duel between those characters,
seen by a spectator or by that team. Only the drawing changes: the game still plays an ordinary battle, so aiming at the
"other team" does not work there.
