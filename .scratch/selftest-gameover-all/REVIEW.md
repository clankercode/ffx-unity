land with follow-ups

# Review of lane B565 selftest-gameover-all (glm-5.4, high)

Branch `lane/selftest-gameover-all`, implementer `ready 6d179da54`. `ffxu-dev` had not moved when the review
began (tip and merge-base `44b1974ea`), so no merge was needed.

Review commits, on top of `d179e052b`:

| commit | what |
| --- | --- |
| `9ca386db5` | native: a planted loss waits while the battle is busy and lands once (test first) |
| `50c9b054f` | C#: one watch ends a run on game over; the census gets a floor per folder and three more checks |
| `5259bc394` | C#: the planted loss's gate is pinned by a test; dev-tools names the flags |

## What was checked and found right

- **Planted loss is dev-only.** Three gates, one behind another: C# `RequestBattleLose` returns false in a
  release build (`FfxGame.cs:447`, compiled out) and otherwise goes through `_allowDevBattleWin`; native
  `request_battle_lose` (`game.rs:1122`) needs the one-shot `dev_battle_win` latch (taken by
  `ffxu_enable_dev_battle_win` before `ffxu_start`) and `--selftest-wipe` in the process's own arguments
  (`selftest_wipe_running`, `battle.rs:1969`); the game thread checks the latch again inside `lose_battle`.
  The only caller in the tree is `SelfTestGameOverWatch.cs:75`; `FFXU.Modding` has no call to it, the F12 panel
  has no button for it, and nothing in the menus names it.
- **The native side writes only inside a live battle.** `lose_battle` returns before any write unless `STATUS` is 1,
  so a request that lands after the battle ended (0x17..=0x21), during a room change (0), or while the battle is
  still opening (3..=0x16) writes nothing. The writes are three bytes: `CAMERA_STATE` 0, `END_FORCED` 1, `STATUS` 2.
  Asked again every 20 frames: once the end is forced, `STATUS` is 2 or more, so the later asks were already
  refused for the status (and now for the forced end too).
- **The shared watch** (`SelfTestGameOverWatch.cs`): installed for any `--selftest`, `--selftest-...`,
  `--selftest=...` argument (`SelfTestInput.SelfTestRun`) and for nothing else; resets when the battle flag rises
  (`:52-54`); no per-frame allocation (a struct field, two int reads, strings only on FAIL); fires only on load
  code 11 inside a battle, or at the title map after it was seen in that battle, so a flee, a won battle's results
  and a story loss the script goes on from stay null (`ModdingB544GameOverTests`); it quits once (`_quit`, `:66`).
- **ABI.** `native/include/ffx_unity_core.h:101` `int32_t ffxu_request_battle_lose(ffxu_game *g);`,
  `NativeMethods.cs:159` `int ffxu_request_battle_lose(IntPtr g)`, `abi/core.rs:279`
  `pub unsafe extern "C" fn ffxu_request_battle_lose(g: *mut Game) -> i32`: same name, same one argument, same
  32-bit result, C convention. The ABI version stays 3 (`ExpectedAbi`): adding an export does not change the layout.
  The repo has no export-count or header census test to update (the release check counts exports for its log
  only).

## Findings and fixes

### 1. A planted loss could hold the battle for good (fixed, `9ca386db5`)

`native/ffx-unity-core/src/battle.rs`, `lose_battle` (lane's lines 1996-2021) wrote `STATUS` 1 to 2 whatever the
game was doing. The game's end step 2 (`MsBattleProcess_Status`, ffx-battle `battle_end.rs:741-745`) returns while
a command is queued or damage numbers are up, and the command queue is run only by `MsBattleProcess_Order`, which
runs at `STATUS` 1 alone (`process.rs:899-901`). So a wipe asked for during any attack left the battle at `STATUS` 2
for good: no game over, no FAIL, only the run's own timeout. The watch asks again every 20 frames, so in a battle
whose enemy acts before the party it was a matter of time. Step 2 can also put `STATUS` back to 1 for a summoner's
dismissal with `END_FORCED` still set; a second wipe in that frame cut across the game's own end.

Fix: refused while busy, as `leave_battle` already is (`battle.rs:2050`), and refused once this battle's end is
forced (`END_FORCED` or `END_GAME_OVER` set). Test first: `lose_battle_waits_while_busy_and_lands_once_per_battle`
(`battle.rs:3366-3393`) failed on the old body (`native-lose-red.log`: `a queued command: "battle lose: party fell
through the game's end-of-battle path (END_FORCED=1)"`), passes now.

### 2. Two FAIL lines for one lost battle (fixed, `50c9b054f`)

`Runtime/Modding/SmartAutobattleSelfTest.cs:45, 99-104, 246` (at `d179e052b`) kept B544's own game-over watch
beside the lane's shared one. The shared watch runs first (order 50), the test at 1106, so in the frame the party
is seen lost both logged a verdict: `ffx selftest: FAIL (...)` and `ffx selftest smart-autobattle [mode]: FAIL
...`. The shared watch names the battle (`--battle=`) and the save and resets per battle, which is all the own
watch did. Removed.

### 3. The census could pass by accident (fixed, `50c9b054f`)

`Tests/EditMode/SelfTestGameOverCensusTests.cs` (lane's version) counted battle-entering self-test files against
one floor of 20. There are 89 (SelfTests 43, UI 17, Modding 14, Look 10, Debug 3, Effects 2), and the floor still
passed with three of the six folders lost. It also only counted; it never checked that a counted file runs as a
self-test run, so `SelfTests/BenchTest.cs` (`--bench=...`, no watch installed) counted as covered. Now:

- a floor per folder (40, 15, 12, 8, 3, 2), so a scan that loses any one folder fails on that folder's line;
- `NoBattleSelfTestOptsOutOfTheSharedWatch`: the opt-out marker is a failure on its own;
- `EveryBattleSelfTestRunsAsASelfTestRun`: every other battle file names a `--selftest*` flag; `BenchTest.cs` is
  the one exemption, with its reason in the test;
- `OnlyTheSharedWatchEndsARunOnGameOver`: `SelfTestGameOverWatch.cs` is the only user of `SelfTestGameOver.Watch`.

Mutations, tried locally and restored (`unity-red-census.log`, exit 8: 3 failed, 1 passed):

| change | result |
| --- | --- |
| marker removed from the watch | `EveryBattleSelfTestIsCoveredByTheSharedWatch`: "the shared watch (selftest-gameover: shared) is missing" |
| `selftest-gameover: off` added to `GameOverSelfTest.cs` | `NoBattleSelfTestOptsOutOfTheSharedWatch`: "a silent opt-out is not a cover: SelfTests/GameOverSelfTest.cs" |
| the tree as the lane left it | `OnlyTheSharedWatchEndsARunOnGameOver`: expected 1 watch user, actual 2 |

### 4. The gate had no test of its own (guards added, `5259bc394`)

`BattleUiTests` pins the win gate only. `Tests/EditMode/SelfTestGameOverGateTests.cs` now pins the lose gate:
`ffxu_request_battle_lose` is P/Invoked in `FFXU.Interop.NativeMethods` alone; `FFXU.Modding` has no call to
`FfxGame.RequestBattleLose`; the one Runtime caller is the shared watch and it reads `--selftest-wipe` first; a
release-configured `FfxGame` refuses it; header, `NativeMethods.cs` and `abi/core.rs` agree on name and shape.
The `--selftest-wipe`-first check is a text check (the flag's string comes before the call in the file), not a
behaviour test: the watch needs a live game host.

### 5. The flags were not in dev-tools (fixed, `5259bc394`)

`docs/dev-tools.md` had no entry for `--selftest-gameover` or `--selftest-wipe`. Added under the self-test rules.

### 6. Noted, not changed

- `SelfTestGameOverWatch.cs:63-64` reads `game.LoadAvailability` twice in a battle frame and once more out of
  battle, where the value is unused. Two int reads per frame in self-test runs; no allocation.
- Each refused wipe ask pushes one line into the request results, which the watch never drains. One short string
  every 20 frames, bounded by the run.

## What was run

Evidence in `.scratch/selftest-gameover-all/review/`.

| step | result |
| --- | --- |
| `tools/native.sh test linux lose_battle` | 2 passed |
| `tools/native.sh test` (full) | core 1051 passed, 0 failed, 2 ignored; integration binaries all ok; exit 0 |
| `tools/native.sh clippy` | clean, exit 0 |
| `tools/unity.sh test EditMode "SelfTestGameOverCensusTests"` with the three mutations above | exit 8, 3 failed as listed |
| `tools/unity.sh test EditMode "SelfTestGameOver\|GameOver\|SelfTest\|SmartAutobattle\|QuitCodes\|SelfEndingFlags"` | 196 passed, 0 failed, 0 skipped; exit 0 |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 |
| `tools/native.sh build linux` + `install-unity linux`, `tools/unity.sh build linux64` | succeeded, 0 errors |
| x-left, build `5259bc394`, `--selftest-gameover --devsave=7 --battle=3,0,0 --selftest-wipe` | exit 1; one verdict line: `ffx selftest: FAIL (game over in battle 3,0,0 (devsave 7): the party lost it, so nothing more can be checked)`; no PASS; native wrote the wipe once (`ffx: battle lose: party fell ... (END_FORCED=1)`), then quit and teardown |
| x-left, same without `--selftest-wipe` | exit 0; `ffx selftest: PASS (battle 3,0,0 won and left)`; no FAIL |

The EditMode filter is narrower than the brief's `SelfTestGameOver|SelfTest|Battle`: `Battle` names hundreds of
classes and most of the suite. `check-test-filter.py` confirms the filter selects both test classes this branch
adds.

Not run: the full EditMode suite, and no run with an aeon summoned (see follow-up 2).

## Follow-ups

1. **`win_battle` has the same hold.** `battle.rs:1949-1963` writes `STATUS` 2 with `END_FORCED` 2 while a command
   is queued or damage numbers are up, and the game then waits at `STATUS` 2 for good, by the mechanism in finding
   1. It is older than this lane (B92, B310) and outside its diff, so it is not changed here. It matters for the
   dev win key and for any caller that asks once (`EnemyEditorSelfTest.cs:278`, `MultipartBattleSelfTest.cs:249`).
   `GameOverSelfTest` asks again every 0.35 s and passed today. Fix: the busy refusal as in `lose_battle`, then
   make the once-only callers ask again.
2. **A planted wipe with an aeon out.** Step 2 inserts the aeon's dismissal and puts `STATUS` back to 1 with
   `END_FORCED` still set. `leave_battle` resumes step 1 for that (`battle.rs:2065-2071`, `END_FORCED` 3, from the
   B148 review); `lose_battle` does not (`END_FORCED` 1). The watch wipes 45 frames after the battle flag rises,
   before anything can be summoned, so it cannot be reached today. If `--selftest-wipe` is ever used in a battle
   with a summon, mirror the resume.
3. **What the census cannot see.** It covers files named `*SelfTest.cs` and `*Test.cs`. Six other `RequestBattle`
   users are dev tools, not self-test runs, and have no watch by design: `Debug/BugReports.cs`,
   `Debug/StateOverlay.cs`, `Debug/EnemyEditor/EnemyEditorView.cs`, `Look/FallingWater/FallingWaterPlace.cs`,
   `Shadow/BattleStartCheckpoint.cs`, `Shadow/ShadowHarness.cs`. `--bench=battle` scenes have no watch either.
4. **"No PASS after a FAIL" is by ordering, not enforced.** The watch runs at order 50 and quits; a self-test
   that logged its own verdict later in that same frame would still print it. Today's logs show one verdict line,
   then quit and teardown. `tools/repeat-run.sh:75` takes the first verdict line, so the run is judged FAIL either
   way.
5. **`--selftest-wipe=...`** is accepted by native (`selftest_wipe_running`) and not by C# (`GameSettings.Flag`
   wants the exact flag). C# is the stricter side, so it is harmless; make them agree when either is next touched.
