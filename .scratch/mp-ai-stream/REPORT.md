ready 4d992b053

# B612 mp-ai-stream: monsters choose from their own random stream (ParityV2)

All six items are done. The branch is stacked on `lane/mp-battle-drive` at 1e5530112 and needs that lane landed first.

## What it does

- A shared battle whose rules have ParityV1 and ParityV2 gives its monsters a random word of their own. It starts from the
  Start's `brnd[2]` when the seed is restored at the load barrier, and goes away with the shared battle on every way out.
- Only the script worker that takes a monster's turn draws there. Everything else keeps the game's word.
- Each turn's hash ends with that word.
- `docs/multiplayer-battle-tap.md`, "ParityV2: the monsters' private stream", has the rule and the measurements.

No new export and no Lua. What changed for callers of the existing ones:

| Call | Now |
|---|---|
| `ffxu_battle_sync_arm` | takes 0x02 together with 0x01 (it refused 0x02); still refuses 0x02 alone |
| `ffxu_battle_sync_drive_start` | the same |
| a battle that nobody holds | its Start is told without 0x02, since it gets no restore and so no stream |

**For the co-op plugin:** a host must arm with both bits and also call `ffxu_battle_sync_hold(g, 1)`.

## Can the hook tell which worker asked?

Yes, nothing was missing. The routes of B598 hand the worker over as the first argument. `native.md` 8 is out of date there.

One thing the notes do not say: the party's actors keep their weapons' data in the field where a monster keeps its file
(`+0x48`). Only the monsters' slots may be counted as files, or the workers are numbered wrong.

## Measured on the real game

Battle `kino01_00`, where Lamashtu chooses at random. Host on developer save 60, guest on save 109, 31 turns.

| Guest | ParityV2 | ParityV1 alone |
|---|---|---|
| virtual clock | 31 of 31 turns equal | 6 of 31 |
| the shared word overwritten before every update | 31 of 31 | 31 of 31, by chance |
| the same, with the party's commands from the recording | 31 of 31 | not run |
| real clock under load, 3 battles | 31 of 31 each | 6, 6 and 31 of 31 |

- With another seed in the Start the battle changes after turn 6, which is Lamashtu's first choice. So the monsters choose
  at random, and by that word.
- Without the rule, equal turns are luck: Lamashtu chooses five times among few moves.
- The control test failed twice before it was right, both times because I expected the wrong pair to be equal or to differ.
  It now compares one guest with itself, with and without the overwriting.

## Tests

| Command | Result |
|---|---|
| `tools/native.sh test` | exit 0, no failure, no game-gated test skipped; core unit tests: 1138 passed, 2 ignored |
| published vectors (`FFXU_MP_VECTORS` set) | 148 draws, 15 workers, 18 draw cases, 10 battle hashes: all equal |
| the same without the variable | exit 0; each vector test says "skipped" and why |
| `... --test battle_sync_ai_stream` | 3 passed; the real-clock part needs `FFXU_AI_STREAM_REAL_CLOCK=<times>` |
| `... --test fast_paths_battle_ab` | 38 events, byte-equal to the base lane's |
| `clippy`, `build linux`, `install-unity linux`, `build windows` | exit 0; 363 exports, the same list on both |
| `tools/unity.sh check` | FFXU compile ok |
| five wrong versions of the hooks | each fails at least one test |

After the full run, the real-clock run and `unity.sh check`, one line moved: the `mod ai_stream;` line in
`battle_sync.rs`, to merge cleanly. The
`battle_` unit tests (107 passed), clippy, both builds and the battle comparison ran again after that.

## Merging

`lane/mp-battle-drive` has moved on since this branch was stacked on it. A merge with its 3c1de6cab needs **two changes by
hand**:

1. `native/include/ffx_unity_core.h`, the comment of `ffxu_battle_sync_arm`: a text conflict. Keep that lane's new sentences
   about how turns are counted, and this lane's "Returns 1, or 0 ..." (0x02 is refused only without 0x01).
2. `native/ffx-unity-core/tests/battle_sync_ai_stream.rs`: no conflict, and **the compiler does not notice**.
   `ffxu_battle_sync_submit` has a new argument `point` after `actor`, and the test declares that export itself. Add
   `point: u32` to the declaration, read `point` from the recording's `command` lines, and pass it on.

The second change is saved as `.scratch/mp-ai-stream/after-merge.patch` in this worktree (not in git).

I made that merge with both changes, tested it, and undid it, so this branch does not contain it. On the merged code:

| Command | Result |
|---|---|
| unit tests `battle_`, vectors included | exit 0, 121 passed |
| `clippy` | exit 0 |
| `--test battle_sync_ai_stream` (virtual clock) | exit 0; ParityV2 31 of 31 turns, also with the recorded commands |
| `--test battle_sync_drive` | exit 0, all 16 of that lane's tests |

The full `tools/native.sh test`, the Windows build and `tools/unity.sh check` did not run on the merged code.

## Not done

- One battle and one monster were tried, and no desktop game took part (B613).
- Telling other players that this game knows ParityV2: the co-op plugin decides.
