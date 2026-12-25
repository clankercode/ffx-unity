land
Reviewed at 802ab1dcc (Opus 5.6 xhigh independent review 1)

# B612 mp-ai-stream (ParityV2): review 1

0 blockers, 0 majors, 5 minors. The generator, the rule for who draws, the lifecycle and the hash follow the protocol.
All published vector tests ran and passed. None of the minors has to hold up the landing.

Land `lane/mp-battle-drive` first. The merge with it needs the two hand changes named in REPORT.md (see "Merge readiness").

## Findings

| # | Class | Where | What | Suggested fix |
|---|---|---|---|---|
| 1 | Minor | `native/include/ffx_unity_core.h:374`; `native/ffx-unity-core/src/battle_sync.rs:235`, `:777` | The header now says a start's `rules` is "the rules byte the battle is hashed under". That is not true for a battle armed or driven with 0x03 that never got its stream: one left at the barrier (`ABANDONED`), or one begun before Go (`BEGAN` with b = 0, c = 1). Its start keeps 0x02, while `live_hash` drops the rule. | Say in the header and the document that after `ABANDONED`, or `BEGAN` with b = 0, turns are hashed without 0x02. |
| 2 | Minor | `native/ffx-unity-core/src/battle_sync/drive.rs:235` and `:476` | Whether a host's own battle is held is read twice: by the tap (`holds()`, for the start's rules) and later by `own_battle` (`d.hold`). If another thread calls `ffxu_battle_sync_hold(g, 0)` between the two, the start says 0x02, but the battle is not held and has no stream. The window is very short. | Read `hold` once, before the game's function runs, and use that answer in both places. |
| 3 | Minor | `native/ffx-unity-core/src/battle_sync.rs:133` | The comment on `Start::rules` still says "The rules byte the tap was armed with". The C header was corrected, this was not: 0x02 can be left out now. | Use the header's wording, with finding 1's exception. |
| 4 | Minor | `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.BattleSync.cs:170` | The comment on `ArmBattleSync` does not say that 0x02 has no effect without `HoldBattleSync(true)`. The C header and the document do. A plugin author reading only the C# would arm 0x03, get `true`, and host without ParityV2. | Add one sentence that names `HoldBattleSync`. |
| 5 | Minor | `docs/multiplayer-battle-tap.md:358` | "2.4 to 3.8 updates a second" does not match the lane's own `i5-real.log`: the last guest ran at 4.1. | "2.4 to 4.1". |

Findings 1 and 2 come from reading the code; I did not reproduce them. For finding 1, the lane's own test
`a_battle_without_a_stream_never_says_it_has_one` (`ai_stream_tests.rs:472-477`) shows the hash without the word for a
battle left at the barrier, but does not look at that battle's start rules.

## What I verified

**Generator**
- `rng::step_indexed` shifts signed (`cast_signed() >> 16`) and wraps. `output` masks with 0x7fffffff.
- I worked the 128 `random16` draws out again in Python: 0 wrong with the signed shift, 120 wrong with an unsigned one.
- The lane's own known answers also fail with an unsigned shift, so the test without vectors guards this too.
- `Random(n)` pops its argument with the function the game's native uses, and treats n below 1 as 1, as the game does.

**Who draws**
- Only manager 3 and the file's worker for signal 0x3D draw privately, through the hooks on 0xA6 and 0xA9.
- Blocks are numbered as the game's `Mon_LoadAll` registers them: monster slots 0 to 7 with `+0x48` set, in order.
- The party's slots are not counted as files, but their `+0xdf6` still adds to the worker base, as in the game's
  `MsAtelGetHandler`.
- The lane's mutation log shows three tests failing when the party's weapon data counts as a file.

**Lifecycle and rules**
- 0x02 without 0x01 is refused by `arm` and by a driven start.
- The stream is seeded from the start's `brnd[2]` in the step that passes 0x16, right after the seed is written back.
- It is a field of the drive's `Battle`, so it goes with it: the end callback (any end kind), a free without it, a battle
  started over it, disarm, a leave at the barrier, and stop. Unit tests cover each way. The end callback is tested with one
  end kind; the code does not look at the kind when it drops the battle.
- A battle that nobody holds has 0x02 taken out of its start and is hashed without the word.
- Without a shared battle each hook reads one atomic and goes on.

**ABI, safety, privacy**
- No export was added or changed, and `src/abi/battle_sync.rs` is untouched by this lane. There is no new `unsafe` outside
  the tests.
- The drive's lock is not held while game code runs.
- `FFXU_MP_VECTORS` comes from the environment only, and the tests say "skipped" with the reason without it. The added
  lines have no machine paths.
- The vector file's sha256 is the one published in `docs/multiplayer/ffx-multiplayer-surface.md` (e08d4cd9...).

## Checks run at 802ab1dcc

| Check | Result |
|---|---|
| `git status --short` | clean, before and after |
| `python3 -I tools/check-privacy.py` | pass, "privacy: clean" |
| `tools/native.sh clippy` | pass, exit 0, no warnings |
| `tools/native.sh test linux --lib -- battle_ --nocapture --test-threads=1`, vectors set | pass, exit 0: 107 passed, 0 failed, 0 ignored; 0 game-gated tests skipped |
| Published ParityV2 vectors, in that run | **all ran**: 148 draws, 15 workers, 18 draw cases, 10 battle hashes (6 with the stream, 4 without) |
| Published state hash vectors, in that run | 20 equal |
| `--test battle_sync_ai_stream -- --nocapture --test-threads=1` | exit 0, 3 passed; one of them, the real-clock test, only printed SKIP (needs `FFXU_AI_STREAM_REAL_CLOCK`) |
| `--test fast_paths_battle_ab -- --nocapture` | pass, exit 0; 38 events, byte-equal to the drive lane's and to the events from before the tap |

The live replay (`kino01_00`, 31 turns, virtual clock) gave the lane's figures:

| Rules | Guest | Equal to the host |
|---|---|---|
| ParityV2 | same start | 31 of 31 |
| ParityV2 | `brnd[2]` overwritten before every update | 31 of 31 |
| ParityV2 | the same, with the recorded commands | 31 of 31 |
| ParityV2 | another seed | 6 of 31 (battle state) |
| ParityV1 | left alone | 6 of 31 |

## Merge readiness

- A simulated merge with 3c1de6cab has one text conflict, in `ffx_unity_core.h`, as REPORT.md says. For
  `ffxu_battle_sync_arm`, keep the drive lane's sentences on turn counting and this lane's "Returns 1, or 0 ...".
- `after-merge.patch` applies cleanly to that merged tree (`git apply --check`), and its `point` argument is in the right
  place for the drive lane's export. It must not be forgotten: without it the test still compiles and calls the export with
  the wrong arguments.
- `lane/mp-battle-drive` has moved on to c804d29f5. Only its REPORT.md differs from 3c1de6cab.
- This branch alone conflicts with `ffxu-dev` in `game.rs`. So does its base 1e5530112, while 3c1de6cab does not. That is
  one more reason to land the drive lane first.

## Not verified

- I did not build or test the merged code. The lane's trial logs show 121 unit tests, clippy, 3 replay tests and the 16
  drive tests passing on it.
- I did not run the real-clock test. I read the lane's log: ParityV2 31 of 31 in all three battles.
- I did not run the full `tools/native.sh test`, the Windows build or `tools/unity.sh check`.
- `docs/multiplayer-battle-tap.md:313-314` says that most monsters that choose at random use `Native_Random16`, and that
  banter scripts draw from the same word. I found no source for either in the protocol document or the lane's notes.
- No desktop game took part (B613).

My logs are `r1-clippy.log`, `r1-lib.log`, `r1-live.log` and `r1-ab.log` in this folder (not in git).
