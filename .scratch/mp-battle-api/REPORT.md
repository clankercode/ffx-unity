ready 52561fc4c

# B611 mp-battle-api

Lane mp-battle-api (B611): mod API 61, `ffxu.battle_sync`. Stacked on `lane/mp-battle-drive` at 3c1de6cab,
which has `ffxu-dev` at 853053734 in it. Land that lane first.

## Fix round 1 (REVIEW-R1.md: 2 majors, 4 minors)

All six are fixed. Each test below failed on the old code first and passes now.

| # | Fix | Commit | Tests, and what the old code answered |
|---|---|---|---|
| 1 Major, arming again | `SharedBattle.Arm` disarms first when it is armed, then drops the old events. `ArmGame` always says the hold: on for a host, off for a guest | b44d26d00 | `AHostThatBecomesAGuestHoldsNoBattleOfItsOwn` (hold still on), `ABattleThatIsHeldAlreadyIsLetGoByTheNextArm` for both next roles (still at the barrier), `ARoleThatChangesLeavesNoBattleWaiting` from Lua (still at the barrier) |
| 2 Major, a win lost, C# | `End` and `Drop` do not ask for the save once the battle on it is over | b44d26d00 | `TheEndOfTheSharingLeavesAWinToItsResults`, `AStartThatComesUnderTheResultsCostsNoWin(false)` (a `return` was sent), `NoWayOutCostsAWin` for 8 ways out (exit `abort`, not `win`) |
| 2 Major, a win lost, native | An abort after the battle's end is dropped. One from before the end still pays nothing | f420cdc65 | Unit: `an_abort_after_the_battles_end_keeps_what_was_won` and `a_win_is_paid_whatever_is_asked_under_its_results` (`abort`, 0 gil, 0 AP). **Real game:** `an_abort_under_the_results_keeps_the_win` (`abort` for `win`) |
| 3 Minor, machine path | The folder comes from `FFXU_MP_VECTORS` only. Set without the file: fails. Unset: skipped, and says so | 8ade59a05 | `AFolderWithoutTheVectorsFails` (ignored, with the old skip left in the new helper for the red run) |
| 4 Minor, documented gate | `start_message` refuses with `nil, why`. `docs/modding.md` says which calls ask the gate, and that `supported`, `read_start`, `status` and `poll` only read | b44d26d00 | `EveryCallAnswersARefusalAsItIsDocumented` for 3 gates, `OnlyTheOwnerGetsAnywhere` (`false`, not `nil`) |
| 5 Minor, `cheats.allowed()` | The same check as `CheatGate` | b388536d2 | `CheatsAllowedSaysWhatTheGateDoes` (`true`), `TheAutoLifeOptionNamesTheSharedBattleAndNotTheSwitch` |
| 6 Minor, digest | Kept once it is not 0, for the running game. Worked out again for another game, one that stopped, a mod loaded or stopped, or a file override set or cleared | b44d26d00 | `TheTablesAreDigestedOnceForEachGame` (3 digests for 3 calls, now 1) |

The red runs: `fix1/red-edit.txt` (135 tests, 23 failed: 22 of them for the findings, 1 because it pins the order of the
calls, where a guest's arm now says `hold off`),
`fix1/red-lib.log` (22 passed, 2 failed), `fix1/red-live.log` (1 passed, 1 failed). Some new tests pass on the old code as
well and only hold the edges down: `ABattleLeftBeforeItsEndBringsNothing`, `AWinNobodyHasReadYetIsPaidToo`,
`AStartThatComesUnderTheResultsCostsNoWin(true)`. Three came with the fix and never ran on the old code:
`ABorrowGrantedRightAfterTheResultsGoesBack`, `ABattleThatWasThrownAwayIsNotOverForTheSave`, and natively
`a_held_battle_goes_on_when_the_tap_is_disarmed_and_armed_anew`, whose product code did not change.

**For the reviewer to look at:**

- The brief asks for no `ReturnSave` while a battle "was fought" on the borrow. It is still sent while the battle runs, so that who leaves
  before the end gets nothing, as before. It stops at the end of a battle that was won, lost or fled; one that was thrown away still asks.
- Finding 5 reached a bundled mod. `no-auto-life` took any no from `allowed()` for the player's switch being off and would have said "needs
  cheat mods on" in a shared battle. It says "battle is shared" now, and the toast of a refused cheat has the same short form.
- A mod that arms again keeps its seats, as before. `docs/modding.md` says so now.

## What is there

| Brief item | Commit | Where |
|---|---|---|
| 1 Start codec | c225cf891 | `Runtime/Modding/Net/StartCodec.cs` |
| no guest battle without a borrow | 161dc1e5a | `battle_sync/drive.rs`, refusal 11 right before the first write |
| 2 gate and owner | ce40f3a0c | `ModManifest.SharedBattle`, `ModHost.Api61.cs` |
| 3 rules of a shared battle, table digest | 403490a07 | `battle_sync/house.rs`, `battle_sync/tables.rs` |
| 3 the battle calls and the ways out | 7ebc02273, 0cc0226f7, 5506f0f85 | `SharedBattle.cs`, `BattleSyncGame.cs`, `ModHost.Api61.cs`, `PauseView.cs` |
| 4 fiend calls | 10c806ef1, 7896964d4 | `battle_sync/fiend.rs`, `SharedBattle.FiendCommand` |
| 5 documentation | 01d1b2bba | `docs/modding.md`, "API version 61", its example run by a test |
| merge of mp-battle-drive: numbered menu points, commands checked against the battle | 0ec692b6d, fc99177cd | `SharedBattle.Take`, event `unfit` |

New exports: `ffxu_battle_sync_enforce`, `ffxu_battle_sync_data_hash`, `ffxu_battle_sync_fiend_moves`. All P/Invoke of this lane
beside the drive's own is in `Interop/FfxGame.BattleShare.cs`; `FfxGame.BattleSync.cs` only has the drive's calls.

## Checks

All on af82a38a4, tree clean. The commit after it, 52561fc4c, only moves a paragraph of `docs/multiplayer-save-borrow.md`. Logs: `.scratch/mp-battle-api/fix1/final-*`.

| Command | Result |
|---|---|
| `tools/native.sh clippy` | exit 0, no warning |
| `tools/native.sh build linux`, `install-unity linux`, `build windows` | exit 0; the installed plug-in is this build; 372 `ffxu_` exports, the same names on both |
| `tools/native.sh test linux --lib -- battle_sync save_borrow` | exit 0, 82 passed, 0 failed, no game-gated test skipped |
| `tools/native.sh test linux --test battle_sync_drive -- --test-threads=1` | exit 0, 18 passed, 0 failed, none skipped; all 6 way-out scenes: 0 bytes differ |
| `tools/native.sh test linux --test save_borrow -- --test-threads=1` | exit 0, 23 passed, 0 failed, none skipped; `an_abort_under_the_results_keeps_the_win` gives back `win`, 0 bytes differ |
| `tools/unity.sh check` | exit 0 |
| `tools/check-test-filter.py` with the brief's filter | exit 1: it leaves out `SharedBattle`, `SaveBorrow`, `PauseViewPolish` and `ModdingTests`. Widened, below: exit 0, selects all 9 |
| EditMode through `tools/tests/net_relay_tests.sh`, `FFXU_MP_VECTORS` set | exit 0: 998 total, 997 passed, 0 failed, 1 skipped |
| `tools/check-privacy.py` | clean |

The filter that ran: `StartCodec|BattleSync|SharedBattle|ModHostApi61|ModNet|ModManifest|ModdingApi12|ModdingTests|NoAutoLife|SaveBorrow|PauseViewPolish|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
`StartCodecTests`: 9 passed, none skipped, `EveryVectorReadsAndIsWrittenBackByteForByte` among them. The one skip is
`Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, which needs `FFX_GAME_DIR`. The whole native suite was last run
before this round (g-full2.log, all passed), and not again.

## Not verified

- **No live battle between two games.** The two sides of the documentation's example are fake games with a fake relay.
- **No player was run.** The Lua calls against the real game, the Esc row, the toasts and the picture of a held battle were
  not looked at in a running FFXU. The native side was, by the live tests.
- **Major 1 was not played in a real game.** Its proof is the fake game and, natively, the drive's unit test.
- **A host's save during a shared battle.** FFXU refuses a save in any battle ("Not during a battle."); no test here says so for
  a shared one.
- **Fiend calls** were seen live for one monster with one move, in one battle. Groups, whole sides and bosses only in unit tests.
- **The digest across languages** was checked on two `command.bin` files, not on the other four tables.

## Where it differs from the plan

- `command` and `plain` take a last table `{ own = true, point = n }`: this player's own word, and the menu point (a Switch can
  bring an actor to a second one in a turn). `menu` and `local` events carry `point`.
- An event `began`, and a seat word `"host"` for a monster whose master left.
- A turn may be 64 ahead, as mp-battle-drive's fix plan has it, not the brief's 1024.
- `arm` takes the rules as its second value, and needs a link with a session. A new session ends the sharing.
- The player's own auto-battle (F4) is no conflict; ce40f3a0c named it as one, 7ebc02273 took that back.
- A battle that waits 60 s for `go` is played alone.
- The label is not checked by itself before the drive: the drive refuses an unknown one (9) with nothing written.
- An `unfit` event. A peer's command that the actor could not have been given at its menu point is not used, and every game gives
  the plain command itself. mp-battle-drive's doc leaves that to the host's word, but it could reach a game that is not at that
  menu point yet and be refused there as a second one. Tested with the fake game only.

## For whoever lands it

- `fiend.rs` (what a monster can do) and mp-battle-drive's `allow.rs` (what a peer may command) still work out the targets each for
  itself. `fiend::tests::what_is_offered_is_what_may_be_commanded` holds them together. One shared function would be better.
- The merge with 3c1de6cab had one conflict, a comment in `ffx_unity_core.h` on who refuses a start without a borrow.
- mp-battle-drive's `REPORT.md` still named an older commit (fb1dbdad1) when 3c1de6cab was merged. If that lane gets more commits,
  they have to be merged here too.
- No branch was merged in this round, as asked. `git merge-tree` at 52561fc4c says (nothing of it was built or tested):
  - `lane/mp-battle-drive` at c03e1c0fb (its fix round 2): no conflict.
  - `ffxu-dev` at 71a035a77: one, the list of interfaces in `ModRuntime.cs`. It was there before this round. Keep all of them:
    `IModBattleSync`, `IModFieldActors`, `IModGameMenu`.
  - `lane/mp-ai-stream` at d73911e84: `battle_sync.rs`, `battle_sync/drive.rs` and `ffx_unity_core.h`, the same three as before
    this round.
- `ModdingToastFitTests` counts the bundled mods' toasts (80 here, 79 in `ffxu-dev`). Another lane that adds one needs the sum.

## Left in `.scratch/mp-battle-api/`

`fix1/`: the logs of the red and the final runs, the scripts that ran them, and the edit scripts. The older logs are of the
implementation and of review 1.
