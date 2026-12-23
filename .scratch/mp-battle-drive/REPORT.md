ready fb1dbdad1

# B606 mp-battle-drive: starting and driving a battle another game started

All six items are done. The branch is stacked on `lane/mp-battle-tap` at 83138b3f4 and needs it landed first (its review
round was still open when this was written).

## What is exposed

`docs/multiplayer-battle-tap.md`, "Drive", has the order of operations, the refusals and the limits.

| Native export | `FfxGame` | What |
|---|---|---|
| `ffxu_battle_sync_drive_start` | `DriveBattle` | start a recorded or received battle on a given save block |
| `ffxu_battle_sync_hold`, `_go` | `HoldBattleSync`, `GoBattleSync` | the load barrier; ParityV1's seed restore |
| `ffxu_battle_sync_seats` | `SeatBattleSync` | who chooses for each actor, fiends too |
| `ffxu_battle_sync_submit`, `_command` | `SubmitBattleSync`, `TryBattleSyncCommand` | commands in and out |

New events: REFUSED 5, READY 6, BEGAN 7, POINT 8, COMMAND 9. Disarmed, every hook only calls the game's own function.

## Go/no-go

1. **Go.** Started from the recording's start alone, on another save with other random streams: 13 of 13 turn hashes equal
   (virtual clock).
2. **Go, for the one battle tried.** Replay by commands with both games on the real clock, free-running, on 4 hardware
   threads shared with 16 busy loops: 13 of 13 equal in 6 of 6 runs, at 18.6 to 24.5 updates a second. No split, so no
   field to name. This is one battle (developer save 7, battle 6), not proof for others.

## Tests

| Command | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test` | exit 0, no failure, no game-gated test skipped |
| `tools/native.sh test linux --lib -- battle_sync` | 33 passed (one test added after the full run; tests only) |
| `... --test fast_paths_battle_ab -- --nocapture` | events 38/38/38, common 38 |
| `... --test battle_sync_drive` | 8 passed, side by side (3 runs) |
| real clock, `FFXU_BATTLE_DRIVE_REAL_CLOCK=1` | 6 of 6 runs equal; skipped without the variable |
| `build linux`, `install-unity linux`, `build windows` | exit 0; 363 exports, the same list on both |
| `tools/unity.sh check` | FFXU compile ok |
| EditMode, `BattleSyncInteropTests` and the guards | 32 passed |

The first full `tools/native.sh test` failed: live tests that record alike shared one folder when run side by side, and one
read another's half-written recording. My earlier gates ran one test at a time and hid it. Each test has its own folder now.

## Changes in battle-tap's files

- `battle_sync.rs`: my events in the recorder, commands kept in the tap's state, and each `turn` line's `state` (the bytes
  that were hashed). Only a recording pays for the last.
- `BattleSyncInteropTests.cs`: one line, the command struct's size.
- No defect found in battle-tap beyond two clippy errors it has since fixed itself (78cd2c14a).

## For mp-battle-api

- The live save block is written over and not kept: borrow the player's save first.
- There is no time limit at the barrier or at a menu point. Whoever drives must go on, or disarm.
- Two commands for one (turn, actor) are both kept, for a Switch's second menu point. "The first valid one wins" and who
  may command whom are the caller's to check.
- A fiend whose master left gets seat 3 (host), not 0, and the host's plain command.
- While a turn waits, the battle view says "list open" though no window is. Use the events.

## Not done, not verified

- ParityV2 (mp-ai-stream), Lua (mp-battle-api), replaying a desktop recording (mp-replay-check).
- A live battle between two games. Everything here replays a recording.
- How a held battle or a waiting turn looks in a real player: no player was run.
- Other battles, monsters with several menu points in a turn, scripted bosses, moves on the whole party. A Switch's second
  menu point has a unit test only.
- The Windows library was built and its exports compared, not run.
