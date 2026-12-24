land
Reviewed at c1393215b (Opus 5.6 xhigh independent review 2, focused on findings 1-6 of review 1, `926e7ca54..c1393215b`)

All six findings are fixed, and no regression was found. 0 blockers, 0 majors, 2 minors; neither has to hold the landing.
Paths: `M/` is `unity/FFXUnity/Assets/FFXU/Runtime/Modding/`, `N/` is `native/ffx-unity-core/src/`.

## The six findings

| # | Verdict | Evidence |
|---|---|---|
| 1 Major, arming again | Fixed | `M/SharedBattle.cs:138` disarms first when armed, `:153` always says the hold. Natively a disarm clears the hold and the held battle. host->guest and host->host with a start not read yet: tests pass, and the model run below never left a battle waiting |
| 2 Major, a win lost | Fixed on both sides | C#: `:395` and `:601` send no return once the battle is over. Native: `N/save_borrow.rs:538` drops an abort after the end. `an_abort_under_the_results_keeps_the_win` passes in the real game: exit `win`, 0 bytes differ. Leaving before the end still pays nothing and gives the save back |
| 3 Minor, machine path | Fixed | The folder comes from `FFXU_MP_VECTORS` only. Set without the file fails, unset is skipped and says so. No line this branch adds has a machine path |
| 4 Minor, documented gate | Fixed | `start_message` answers `nil, why`. `EveryCallAnswersARefusalAsItIsDocumented` holds all 16 calls to the text, for 3 gates |
| 5 Minor, `cheats.allowed()` | Fixed | The same checks in the same order as `CheatGate`. `no-auto-life` names the shared battle and applies again once the player plays alone. See minor A |
| 6 Minor, digest | Fixed | Kept once it is not 0. Forgotten for another game, one that stopped, a mod loaded or stopped, an override set or cleared. The game fills these tables during start-up and mods load after its first update, so no half-read table is kept |

**Model run for 1 and 2.** A harness outside the repository compiles the lane's `SharedBattle.cs` against a model of the native rules and
calls it in random orders: arm, own battle, start, go, win, close results, abort, end.

| C# | Native abort rule | Runs | Held with nothing shared | Wins lost |
|---|---|---|---|---|
| fixed | fixed | 40,000 | never, in 104,558 arms on an armed one | 0 of 7,837 |
| fixed | before f420cdc65 | 6,000 | never | 158 of 1,129 |
| before the fix | before f420cdc65 | 6,000 | yes; 107 battles never went on | 185 of 998 |

So the native half of fix 2 is needed: C# alone still loses wins. Nobody who left before the end was paid, and the player's own save came
back in every run on the fixed code. 245 of the 7,837 wins were neither paid nor lost: the model lets another battle start
before the update that gives the save back.

## New findings

**A. Minor: other bundled mods still blame the switch.** `allowed()` now says no in a shared battle, and only `no-auto-life` reads why.
`mix-tracker/main.lua` says "cheats are off" (`:708`, `:753`, `:762`, `:771`), "All Mixes (Cheat off)" (`:431`) and "Allow cheat mods in
Settings › Mods" (`:576`) while the switch may be on. Its window is a battle window, so a player will meet it. The same wording is in
`ability-curator` (`:97`), `primer-helper` (`:439`) and `airship-helper` (`:275`), which matter less. Only the text is wrong.
**Fix:** say the second value of `allowed()`, or "battle is shared".

**B. Minor, older than this lane, read and not reproduced: a very narrow race can still hold a battle nobody shares.** `own_battle`
(`N/battle_sync/drive.rs:495-507`) checks that the battle is tapped, lets go of the lock, and then reads `d.hold`. If a host's whole
second arm (disarm, dropped events, arm, hold) falls between the two, the battle is held and its Start is gone, as in finding 1.
That gap is a few instructions, and the long part before it is safe through the generation check. It came with f41f9284a and is the
same in `lane/mp-battle-drive`.
**Fix, there:** take the tap's generation with `tapped`, and hold only if it is still the same.

## Checks run

All in this worktree at c1393215b. The tracked tree was clean before and after.

| Check | Result |
|---|---|
| `git status --short` | empty, before and after |
| `python3 -I tools/check-privacy.py` | exit 0, clean, before and after |
| `tools/native.sh clippy` | exit 0, 0 warnings |
| `tools/native.sh test linux --lib -- battle_sync save_borrow` | exit 0: 82 passed, 0 failed, 0 game-gated skipped |
| `tools/native.sh test linux --test save_borrow -- --test-threads=1` | exit 0: 23 passed, 0 failed, 0 game-gated skipped |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/check-test-filter.py` with the brief's filter | exit 0, selects all 9 changed test classes |
| EditMode through `tools/tests/net_relay_tests.sh`, the brief's filter, `FFXU_MP_VECTORS` set | exit 0: 998 total, 997 passed, 0 failed, 1 skipped |
| Sorted `ffxu_` exports, Linux and Windows | 372 == 372, the same names |

- **`StartCodecTests` was not skipped:** 9 of 9 passed, `EveryVectorReadsAndIsWrittenBackByteForByte` among them.
- The one skip is `Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, which needs `FFX_GAME_DIR`.
- One live restore says 15 bytes differ: `a_second_borrow_in_another_room_keeps_the_place`. It changes the room on purpose, and the save
  then names the new one. This round did not touch that test. Every other restore says 0.
- The export sets are those of the lane's own builds at af82a38a4. Nothing under `native/`, `unity/` or `tools/` changed after it. They were
  not built again here. The installed Linux plug-in is that build.

## For whoever lands it

- Land `lane/mp-battle-drive` first. It has moved on to dac0eecc5; a test merge shows no conflict.
- `ffxu-dev` at d2199ceb3 has one conflict, in `ModRuntime.cs`, the one the lane's report names. Neither merge was built or tested.

## Not checked

- No player was started: neither major was played in a running FFXU, and no battle ran between two real games.
- `battle_sync_drive` (18 live tests) was not run again. The lane's own log at af82a38a4 says 18 passed.
- The whole native suite and an IL2CPP player were not run.
