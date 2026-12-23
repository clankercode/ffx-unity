ready d6be526a1a05be4daeb121072a88dfd92f8b355f

# mp-battle-tap (B603): all five items done, review 1 fixed

FFXU can now watch a battle at the desktop multiplayer mod's own points: the start (seed, save block, label, first
strike), every accepted turn with its state hash, each opened command window, and the end. It is off by default and only
reads the game. `docs/multiplayer-battle-tap.md` has the offsets, the moments and the recording format.

`ffxu-dev` at 156367325 is merged in, and `lane/mp-native-routes` with it. `ffxu-dev` has since moved to 40888fd90
(mp-figures, C# and docs). It changes none of this lane's files and `git merge-tree` merges it cleanly; I did not merge or
test it.

## For battle-drive

- A game over is reported only after the player dismisses its screen. Until then the tap says the battle runs, so a
  shared battle must read the outcome itself when the game decides it (`g_BtlEndForced`, `g_BtlEndKind`).

## Fixed after review 1

| Finding | Now |
|---|---|
| Major 1: a disarm during a battle's start left the tap "running", and a re-arm misnumbered turns | such a battle is not tapped at all, also when a new arm follows the disarm |
| Major 2: a load from a battle was told as an escape | told as aborted, with the game's own end kind kept; a real flee is still an escape |
| Minor 1: wrong cause for the hash difference, and a loose test | cause corrected below; the live test now needs all 12 hashes to match |
| Minor 2: a game over is told late | documented, and noted above |
| Minor 3: the recorder wrote to disk under the tap's lock, without a size limit | written after the lock is released; a recording stops before 64 MiB |
| Minor 4: nothing checked the C# struct sizes | asserted in Rust and in an EditMode test |

One more fault turned up in the full test run, in the tests only: a unit test that plays the real game ended the battle
a tap test had open in the same process. The two now take turns.

## For the lead

- **Outside my listed paths:** three lines in `game.rs`. One registers the tap, just before `entry`; one wraps the
  battle leave, so a load is told as aborted; one calls `battle_sync::reset()` when the game stops. Without the
  reset the tap would stay armed into the next game in the same process.
- **B598's route for `MsRegistInputCue` works:** the tap's chain on it saw 13 turns in each full live battle, and
  B598's own link on the same address did not disturb it. The tap uses none of the other five routes, so this lane says
  nothing about them.
- **Not shown: that FFXU and the desktop game agree.** The hash matches the 20 published vectors, and FFXU agrees with
  itself. Whether both games stay equal over a battle is for mp-replay-check.

## What was added

| Export | What it does |
|---|---|
| `ffxu_battle_sync_arm` | arms or disarms, with the protocol's rules byte |
| `ffxu_battle_sync_start` | the newest battle's seed, label, first strike and, if asked, its save block |
| `ffxu_battle_sync_status` | armed, running, the newest turn and its hash |
| `ffxu_battle_sync_events` | copies events after a sequence number; 1024 are kept, and what was missed is counted |

C#: `FfxGame.BattleSync.cs`, P/Invoke and thin wrappers only. Recording: `--battle-tap-record=PATH` or
`FFXU_BATTLE_TAP_RECORD=PATH`.

## Choices

- Arming takes effect at the next battle's start, so a battle is tapped whole or not at all.
- Arming refuses ParityV2 (FFXU has no private stream for monsters yet) and duel rules (their hash covers more). A
  refusal is better than a hash that is quietly wrong.
- A battle that stops without the game's end callback is reported as aborted; one the tap is disarmed in, as unknown.
- A recording holds a save: new files only, owner-readable, and never inside a git work tree.

## Checks

All on d6be526a1, the commit named at the top:

| Command | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test` | 1207 passed, 0 failed, 4 ignored; no game-gated test skipped |
| `tools/native.sh test linux --test battle_sync_live -- --nocapture` | 4 passed |
| `tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture` | passed |
| `tools/native.sh build linux`, `install-unity linux`, `build windows` | exit 0 each |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/unity.sh test EditMode` with the struct test and five rule tests as filter | 32 passed, 0 failed, 0 skipped |

- **Determinism:** developer save 7, battle 6, played whole by the auto-battle in two processes on the virtual clock.
  13 turns each, all 13 equal in turn, actor and hash, from equal seeds and save blocks. Same build, same machine. In
  an earlier run the second battle started one game update later than the first; I did not look into why. The recorded
  `update` is therefore not comparable between runs, as the page says.
- **The hash is taken at the right moment.** By the end of the same update 4 of 12 differ, and the cause is the
  monster: its own command joins the queue later in that update, so the queued-command count is one higher. My first
  report blamed the overdrive gauges, which was wrong. All four are the monster's turns.
- **A load from a battle**, live, both ways: aborted with end kind 3 (leave) and 5 (forced end).
- **Disarmed:** the battle A/B test's 38 events are byte-equal to the ones from before the tap.
- **Exports:** the Linux and Windows plug-ins export the same 357 `ffxu_` functions.
- Native baseline before this lane, from ec000d05c's commit message (I did not run it): 1178 passed, 0 failed, 4 ignored.

## Not verified

- The Windows DLL was built and its exports compared. It was never loaded or run.
- The C# wrappers compile and their struct sizes are tested, but nothing has called them against a running game.
- Live I saw a victory and the two ways a load leaves a battle. A real flee, a defeat and disarming in a battle are
  tested only on the unit tests' test game. The reviewer saw a game over live; I did not.
- The start race is tested only on the test game, as the fix plan allows.
- One battle, from one save. No boss, aeon or story battle was tapped.
- No player run: everything ran in the native test harness.

## Not done, by design

Driving a battle, injecting commands, the turn barrier and ParityV1's seed restore (mp-battle-drive); ParityV2's stream
(mp-ai-stream); replaying desktop recordings (mp-replay-check); the Lua calls (mp-battle-api).

Notes: `.scratch/mp-battle-tap/impl.txt` and `.scratch/mp-battle-tap/fix-1.txt`.
