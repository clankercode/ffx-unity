# Multiplayer: the duel in the game's engine

Lane `mp-duel-six-actor-spike`. How the native side fights a duel: three party members against three, in the original
battle engine. [multiplayer-duels.md](multiplayer-duels.md) has what comes before it (records, level sync, both teams
in one save block), and how C# starts one.

Code: `native/ffx-unity-core/src/battle_sync/duel.rs` and `weapon_slots.rs`. The rules are the desktop multiplayer
mod's, which is in the public domain (CC0-1.0 OR Unlicense): both games have to decide alike. The browser client's
code is under the AGPL: do not port from it.

## Starting one

`ffxu_battle_sync_drive_duel(g, start, duel, block, len, keep)`, on **both** duelists' games. It is [a driven
start](multiplayer-battle-tap.md#drive) with a duel's data beside it, so the borrow, the load barrier, Go, seats, menu
points, commands and events are those of any driven battle.

- `start`: rules with `0x20` and ParityV1, the label `0x01A90005` (the Calm Lands' open plain), first strike -1.
- `block`: team A's three in the party list (0xff past them), team B's first in the reserve, team B's records and gear
  in place already. `PvpApply.Field` makes such a block.
- `duel` (`ffxu_battle_duel`): the teams, team B's shared commands and bag, and the ability records of the six.
- `keep`: 0, or `KEEP_CONFIG` for a guest's own settings. Never `KEEP_NAMES`: the block has the names of both teams.

A start with rule `0x20` through the ordinary call is refused (`RULES`), and so is arming the tap with it. The tap is
armed as for any battle, and the duel is hashed under its own start's rules.

What is no duel's start is refused before the game is asked: without ParityV1 `RULES`; a first strike, encounter bytes
other than 0 or `KEEP_NAMES` `BAD_START`.

`ffxu_battle_sync_duel` tells how it stands. `ffxu_battle_sync_duel_forfeit` ends it when a duelist is gone (0 or 1:
that team has lost) or when it is called off (2). It counts from the moment the duel is accepted, before its battle has
started too, and the first word stays. From an accepted duel until its battle starts, `ffxu_battle_sync_duel` says
nothing of the one before.

`ffxu_battle_sync_duel_facts` reads what a player's team is made of: the live save block, and the game's tables of
sphere grid nodes, gear abilities and grid sums.

**Disarming the tap.** Before the battle starts it takes the duel back: the stage is not started either, since without
its teams it would be a fight against the stage's monster. Once it has started, it stays a battle of six to its end.

**Auto-battle** never plays in a duel: it would take the other team, who are party members, for friends. A mod's takeover
stands aside (`autobattle.rs`). The game's own (F4) is off from the start of the duel's battle to its end: the game asks
`canUseAutoBattle` every frame, as for the story's battles that have none, and a duel answers no. So one that was on goes
off, F4 does not bring it back, and the game says that it cannot be used. After the duel it stays off until the player
presses F4 again.

## What is different from a battle

| | How |
| --- | --- |
| **Six in the party** | After `MsSetRamChrData` team B gets the battle's party slots 3 to 5 and leaves the reserve |
| **Places** | The stage has three. Its group in the battle's copy of the position file gets tables of six: the three, then each mirrored through the middle between the party's and the monsters' centres. Ways out too |
| **Facing** | After `MsCalcChrDirAll` each faces the centre of the other team |
| **The stage's monster** | Hidden and out of the battle, again before each step and menu: the end of a command shows every model |
| **Target windows** | The two lists, the two masks and the groups are the own team and the other. A command for a group is for a team |
| **"The monsters", "the party"** | `MsGetChrBit`'s selectors -0xf and -0xe answer by the team of whoever asks: Berserk, Confuse, Provoke, a target that fell |
| **Commands** | Switch, Summon and Grand Summon are taken from all six |
| **Shared commands** | The save has one set. Team B's stands in its place while `MsSetRamChr` runs for one of them |
| **Escape and Flee** | They always succeed (`g_BtlEscapeRule` 2) and give the duel up |
| **The end** | `MsGetBattleEndStatus` says 0 while both teams stand, then 2 (won). No monster fell, so nobody gets anything |
| **No game over** | The game's "a lost battle is no game over" bit is set as for rule `0x40` |
| **Weapon effects** | The game has four slots, and a fifth owner's first effect crashes the original. Four more are kept here |

The escape rule is put back once the battle is freed. All the rest is in memory the next battle sets up anew.

**Who has won**, looked at in this order: a team that left has lost; then a team with somebody fled. Flee marks all
six as fled, so then it is the team whose turn it was. Then a team with nobody able to fight has lost; both at once is
a draw. With the duel's flag `FFXU_DUEL_AUTO_LIFE` a character that Auto-Life brings back counts as able (next section).
The first answer stays: `ffxu_battle_sync_duel` has it from then on, `ffxu_battle_sync_duel_forfeit` answers 0, and
the battle's END follows some seconds later. C# asks for it every frame and before anybody's leaving counts
(`SharedBattle.HearResult`), so a winner who leaves in those seconds has still won.

An Overdrive that throws its target out of the battle (Auron's `0x3064` can) marks that one as fled, so it decides the
duel at once. The desktop mod's rule is the same.

## Auto-Life

The game KOs who falls with Auto-Life like anybody else: `+0xDCC` 1, no HP, and every status gone, Auto-Life too. In the same
step (`MsDamageCheckDeath`) it queues the command `0x311F` of that actor on itself, which brings it back some frames later. An
ordinary battle bears that: `MsGetBattleEndStatus` may say "lost" meanwhile, and the battle only ends if it still does once the
queue is empty. A duel's first answer stays, so the last of a team lost the duel in the frame it fell, and then stood up.

With `flags` `FFXU_DUEL_AUTO_LIFE` in `ffxu_battle_duel` an actor is able, too, while

- it is KO'd and the queue (`0x0112AC70`) holds its `0x311F`, which stays there until the command is over; or
- it has no HP left, is not KO'd yet, and has Auto-Life (`+0x616` bit 9): between the blows of one command.

Once it is used up the next fall counts. Whoever fled or is stone is out as before.

**Both games need the same rule.** The desktop mod's `PvpTeams.Result` has no such case, nor had FFXU up to build 305: they decide
the duel when the last one falls. So the flag is set only when both games are FFXUs that know it
([multiplayer-duels.md](multiplayer-duels.md#auto-life)). Against the others a duel ends as it did.

## The hash of a turn

The battle's own hash ([the state hash](multiplayer-battle-tap.md#the-state-hash)) goes on over:

1. for each slot from 0 to 0x1E with a live actor (`+0xDD2` not 0) the 8 bytes at `+0x5A8`: strength to accuracy;
2. team A's bag, 336 bytes: 0x70 IDs of two bytes, then 0x70 counts;
3. team B's bag, the same;
4. one byte for the side that left: 0 A, 1 B, 3 nobody.

Both bags are the start's and stay the same all battle, as on the desktop. The game's own bag is team A's on every
game, and team B's items come out of it.

## Zero cost elsewhere

Every hook reads one atomic and calls the game's function. It is set from a duel's `MsBattleExe` until its battle is
freed, by a driven duel only. A duel stays a battle of six when the tap is disarmed halfway.

The hooks need the carried patch [ffx-rust-duel-hook-routes](upstream/ffx-rust-duel-hook-routes.md).

## Tests

- `battle_sync/duel_tests.rs`: every rule on the game's own functions over a bare image, with the desktop mod's
  published vectors for the hash and the result; and that without a duel nothing is touched.
- `battle_sync/weapon_slots.rs`: six owners, each answered as the first.
- `tests/battle_sync_drive.rs`, on the real game (skipped without `FFX_GAME_DIR`):
  - `a_duel_of_six_is_the_same_on_two_games`: a duel between the six of a developer save, played to its end, then
    again from its recording on a game with another save, other random streams and another wait at the barrier. Every
    turn's hash is the same, and is worked out again from the recorded state.
  - `a_duel_goes_on_while_auto_life_brings_the_last_one_back`: the last of a team falls with Auto-Life on, comes back and falls
    again, with the flag; and without it the first fall decides.
  - `a_duels_windows_offer_the_other_team`: the game's own windows, for a member of each team; and F4, which was on, is
    off in the duel and chooses nothing.
  - `a_duels_overdrives_are_the_same_on_two_games`: ParityV2 and Overdrives in a duel, two of them with a mini-game that
    is played on the first game only and whose result the second takes over. Every turn's hash is the same.
  - `every_way_out_of_a_duel_leaves_the_players_own_game`: called off, left, Escape, Flee, a load, and a disarm before
    the start. The save block, the ability records and the escape rule are the player's own after each, and so is the
    next battle. A disarm in the moment between the game being asked and its start is tested in `drive.rs` alone: the
    real game does both within one step.

Not tested: a duel against the desktop mod.
