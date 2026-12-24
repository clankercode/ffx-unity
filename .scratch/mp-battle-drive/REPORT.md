ready 3c1de6cab

# B606 mp-battle-drive: starting and driving a battle another game started

Fix round 1 is done: the blocker, the majors 1 to 5 and the minors 1 to 3 of review 1. Minor 4 belongs to B611
(mp-battle-api) and is named in the header. What each fix did, with its runs before and after, is in
`.scratch/mp-battle-drive/fix-1.txt` in the lane's worktree (not committed).

## What is exposed

`docs/multiplayer-battle-tap.md`, "Drive", has the order of operations, the refusals and the limits.

| Native export | `FfxGame` | What |
|---|---|---|
| `ffxu_battle_sync_drive_start` | `DriveBattle` | start a recorded or received battle on a given save block |
| `ffxu_battle_sync_hold`, `_go` | `HoldBattleSync`, `GoBattleSync` | the load barrier; ParityV1's seed restore |
| `ffxu_battle_sync_seats` | `SeatBattleSync` | who chooses for each actor, fiends too |
| `ffxu_battle_sync_submit`, `_command` | `SubmitBattleSync`, `TryBattleSyncCommand` | commands in and out |

Events: REFUSED 5, READY 6, BEGAN 7, POINT 8, COMMAND 9, and new in this round ABANDONED 10 and UNFIT 11. Disarmed,
every hook only calls the game's own function.

## Changed in this round

| Commit | What |
|---|---|
| c54c8b5a1 | G1: the copied comment is gone, the rule derived from ffx-rust |
| f63c8eda9 | G2: a waiting turn goes back to its own side: a monster's to its own mind, never the player's window |
| 9301358e6 | G3: a held battle can be left for a load, the title or a developer save |
| e129863a4 | G4: a cancelled start writes nothing |
| 4a527feb0 | G5: a peer's command is checked before the game sees it; menu points are numbered |
| db98598ac | G6: a disarm between the tap's two reads no longer leaves a battle marked as tapped |
| 3c1de6cab | `ffxu-dev` at 853053734 merged (save borrow, figures polish); one conflict in `game.rs`, both changes kept |

**Changed for callers:** `ffxu_battle_sync_submit` has a new argument, the menu point's number (from 1), before the
block. `ffxu_battle_command` is 112 bytes (was 104). The last word of `ffxu_battle_event` is the menu point's number
(was reserved). New refusals DUPLICATE 5 and FAR 6. A lane built on the old signature (mp-battle-api) must follow.

## Go/no-go

1. **Go.** Started from the recording's start alone, on another save with other random streams: 13 of 13 turn hashes
   equal (virtual clock).
2. **Go, for the one battle tried.** Replay by commands with both games on the real clock under load: 13 of 13 equal
   again after this round, at 8 to 9 updates a second (the machine was busier than in the first 6 runs, all equal, at
   18.6 to 24.5).

## Tests

On the merged head 3c1de6cab:

| Command | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test` | exit 0, no failure, no game-gated test skipped |
| `... --test fast_paths_battle_ab -- --nocapture` (disarmed) | 38 events, byte-equal to battle-tap's baseline |
| real clock, `FFXU_BATTLE_DRIVE_REAL_CLOCK=1` | 13 of 13 turns equal |
| `build linux`, `install-unity linux`, `build windows` | exit 0; 369 exports, the same list on both |
| `tools/unity.sh check` | FFXU compile ok |
| EditMode, `BattleSyncInteropTests` and the guards | 32 passed |

Each fix group had its own gate before its commit. New on the real game in this round:

- Every way to leave a held battle and a waiting turn (load, title, developer save, force, stop).
- Turns handed back, party and monsters, with the auto-battle on and off.
- Three battles played through the game's own windows by its keys, replayed on another save with equal hashes.
- Review 1's five bad blocks refused, and the battle then as recorded.
- 2,690 random blocks and 2,690 with one field changed: no hang, no exit, and both battles came to their end.
- Review 1's six recordings, through a copy of its probe: every command accepted, all six replays equal.

## Limits

- **An overdrive's score is not carried.** Tidus's, Auron's, Lulu's and Wakka's scores are made while the overdrive
  plays and are not in the command. The desktop protocol sends them by itself (design 3.7); nothing here takes or gives
  one.
- **A monster's scripted moves.** A player can give a monster only the moves of its own record. Its script can name
  others (304 of 992 in the census, 155 monsters). The plain command still lets its own mind use them.
- **Kinds of command not made by the real menu in a test:** Use, Bribe and Pay, the sisters, a command given by a
  battle's script, and Auron's, Lulu's and Wakka's overdrives. The first four are accepted in the unit tests on the test
  game.
- **A developer save asked for inside a battle can hang the game while the tap is off**, in any battle and before this
  lane too. With the tap armed it now waits until the battle is left. The frontend leaves the battle first, so a player
  does not meet it.
- One battle was tried on the real clock. Nothing has gone over a network, and nobody has looked at a held battle.

## For mp-battle-api

- The live save block is written over and not kept: borrow the player's save first, and refuse a block while nothing is
  borrowed (review 1, minor 4).
- There is no time limit at the barrier or at a menu point. Whoever drives must go on, or disarm.
- An UNFIT event leaves the turn waiting. The host answers it with the plain command.
- Who may command whom is the caller's to check. One command is kept for each menu point; a second is refused.
- A fiend whose master left gets seat 3 (host), not 0, and the host's plain command.
- While a turn waits, the battle view says "list open" though no window is. Use the events.
