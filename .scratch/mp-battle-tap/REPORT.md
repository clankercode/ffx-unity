ready 00fd3dd1c8e1ba12532f0175b7bdced420222e26

# mp-battle-tap (B603): all five items done

FFXU can now watch a battle at the desktop multiplayer mod's own points: the start (seed, save block, label, first
strike), every accepted turn with its state hash, each opened command window, and the end. It is off by default and only
reads the game. `docs/multiplayer-battle-tap.md` has the offsets, the moments and the recording format.

`ffxu-dev` is merged in (B598 and B596 had landed). One conflict: two `mod` lines at one place in `lib.rs`, both kept.

`ffxu-dev` has since moved to 7155b5b17 (mp-net). `git merge-tree` merges it cleanly; I did not merge or test that.

## For the lead

- **Outside my listed paths:** two lines in `game.rs`. One registers the tap, just before `entry`; the other calls
  `battle_sync::reset()` beside the other resets when the game stops. Without the reset the tap would stay armed into
  the next game in the same process.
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

On the merged tree, d1b642d24 (only a sentence in the docs page changed after it):

| Command | Result |
|---|---|
| `tools/native.sh test` | 1204 passed, 0 failed, 4 ignored; no game-gated test skipped |
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux --test battle_sync_live -- --nocapture` | 3 passed |
| `tools/native.sh test linux --test fast_paths_battle_ab -- --nocapture` | passed |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/native.sh build linux`, `install-unity linux`, `build windows` | exit 0 each |

- **Determinism:** developer save 7, battle 6, played whole by the auto-battle in two processes on the virtual clock.
  13 turns each, all 13 equal in turn, actor and hash, from equal seeds and save blocks. Same build, same machine. In
  the last run the second battle started one game update later than the first; I did not look into why. The recorded
  `update` is therefore not comparable between runs, as the page says.
- **Disarmed:** the battle A/B test's 38 events are byte-equal to the ones from before the tap.
- **Exports:** the Linux and Windows plug-ins export the same 356 `ffxu_` functions.
- Native baseline before this lane, from ec000d05c's commit message (I did not run it): 1178 passed, 0 failed, 4 ignored.

## Not verified

- The Windows DLL was built and its exports compared. It was never loaded or run.
- The C# wrappers compile, but nothing has called them, and no test asserts their struct sizes (324, 28 and 40 bytes).
- Only a victory was seen live. Escape, defeat, abort and disarming mid-battle are tested on the unit tests' test game.
- One battle, from one save. No boss, aeon or story battle was tapped.
- The hash must be taken right after the cue is accepted: by the end of the same update 4 of 12 differed. The likely
  cause is the overdrive gauges the caller raises next; I did not trace it to a byte.
- No player run: everything ran in the native test harness.

## Not done, by design

Driving a battle, injecting commands, the turn barrier and ParityV1's seed restore (mp-battle-drive); ParityV2's stream
(mp-ai-stream); replaying desktop recordings (mp-replay-check); the Lua calls (mp-battle-api).

Notes: `.scratch/mp-battle-tap/impl.txt`.
