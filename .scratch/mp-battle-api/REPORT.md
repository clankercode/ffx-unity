ready 24df65e46

# B611 mp-battle-api

Lane mp-battle-api (B611): mod API 61, `ffxu.battle_sync`. Stacked on `lane/mp-battle-drive` at 3c1de6cab,
which has `ffxu-dev` at 853053734 in it. Land that lane first.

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

All on the merged tree, fc99177cd. The commit after it, 24df65e46, changes one passage of a doc.

| Command | Result |
|---|---|
| `tools/native.sh build linux`, `build windows`, `install-unity linux` | exit 0; 372 `ffxu_` exports, the same list on both |
| `tools/native.sh clippy` | exit 0, no warning |
| `tools/native.sh test linux --lib -- battle_sync` | exit 0, 57 passed |
| `tools/native.sh test` | **first run exit 101**: 1165 lib tests passed, 2 failed, and it stopped there (below) |
| `tools/native.sh test linux --no-fail-fast` | second run, same tree: exit 0; lib 1167 passed, `battle_sync_drive` 18, `battle_sync_live` 4, `save_borrow` 22; no game-gated test skipped |
| `tools/unity.sh check` | exit 0 |
| EditMode, the brief's filter and `SharedBattle`, `StartCodec`, `PauseViewPolish`, `SaveBorrow` | **first run 1 failed** of 959 (below); second run exit 0: 946 passed, 0 failed, 13 skipped |

The 13 skipped: 12 need the test relay or the TLS peer (`tools/tests/net_relay_tests.sh`, not run), 1 needs `FFX_GAME_DIR`.

Three tests failed once and passed in the next run without a change. The load average was about 150 on 32 threads in the first native run.

- `headless_real_clock_and_besaid_devsave`: 23.4 updates a second, the test wants 24. It also passed alone (30.0). Known to
  fail under load (`farplane-stop/REVIEW.md`, 7).
- `ring_concurrent_reads_never_see_torn_rows`: the reader got no row before the writer was done (`checked > 0`). This lane does not
  touch `host_cost.rs`. Load is the likely cause; I did not show it, and found no earlier record of it.
- `SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor`: the mod went over its 500 ms loading budget. It also
  passed alone. Known (`docs/lanes/BACKLOG.md`, g).

Red before green for each item: `.scratch/mp-battle-api/impl.txt`.

## Not verified

- **No live battle between two games.** The two sides of the documentation's example are fake games with a fake relay.
- **No player was run.** The Lua calls against the real game, the Esc row, the toasts and the picture of a held battle were
  not looked at in a running FFXU. The native side was, by the live tests.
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
- `git merge-tree` with `ffxu-dev` at ba58cf46d shows no conflict. That merge was not made, built or tested here.
