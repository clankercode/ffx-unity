ready c03e1c0fbe9489cf853781192db039c6c83296d8

# B606 mp-battle-drive: starting and driving a battle another game started

Fix round 2: review 2's major 1 and minors 1 to 3 are fixed. No export, struct or code number changed. What the lane
exposes: `docs/multiplayer-battle-tap.md`, "Drive". Logs: `.scratch/mp-battle-drive/fix-2.txt` (not committed).

| Commit | What |
|---|---|
| 1087c090e | Major 1: a command in the actor's own first list is accepted, unless the battle took it away |
| 833879e78 | Minor 1: the plain command may wait behind another, and is used if that one is refused |
| c03e1c0fb | Minor 3: a developer save in game over is refused at once. Minor 2: Scan is in the page's limits |

Minor 1 is a fallback, not a replacement: a good queued command was played by the games ahead, so playing the plain one
would split from them.

## Red, then green

The new tests ran on c804d29f5's source first. Real game, but for the last row.

| Test | Before | After |
|---|---|---|
| Sisters, two replays on another save | UNFIT 2 at turn 1 | 0x3124 by 0xf, 0x10, 0x11: no UNFIT, 8 of 8 turns equal, both |
| Bad, then plain | plain refused as DUPLICATE | plain played at the same menu point |
| Good, then plain | the same | the recorded battle, all turns equal |
| Game over | no answer in 30 updates | refused with the reason |
| Unit tests | 47 passed, 3 failed | 50 passed |

## Checks on c03e1c0fb

| Check | Result |
|---|---|
| `native.sh clippy` | exit 0 |
| builds, Linux (installed) and Windows | exit 0; 369 exports each, same list |
| `--lib -- battle_sync` | 50 passed |
| `--test battle_sync_drive` | 19 passed; the real-clock test skips itself |
| `--test battle_sync_live` | 4 passed |
| `--test fast_paths_battle_ab` | 38 of 38 events byte-equal |
| `unity.sh check`, EditMode filter | ok; 32 passed (before the commits, same C# file) |
| `r1-rec/` | 6 of 6 sha256 unchanged, untracked |

No test failed. Not run: the real clock, the full native suite, a player.

## Limits

- Of the sisters' commands only 0x3124 was played on the real game; 0x312a and 0x3056 are in unit tests, 0x3126 in none.
- Which other battles write a first list was not looked for.
- Scan has no test; its line rests on review 2's runs.
- Round 1's limits stand.

## For mp-battle-api

Merge this: it has the sisters' fault too. Scan waits for confirm in every game: close it, or tell the player.
