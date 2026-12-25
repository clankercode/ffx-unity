ready 3f5362b45

# B611 mp-battle-api: merged, ParityV2 on, `bs.begin`

Merged: `ffxu-dev` at d71fcf605 (`mp-fiends-host`, API 68, and `mp-replay-check`) and `lane/mp-ai-stream` at 984f6a1d2.
Review 2 passed before this round; **what is below has had no review**.

## The last merge

392b52539 merges `ffxu-dev` at d71fcf605 without a conflict; `CurrentApi` is 68. Its `tests/desktop_replay.rs` started a guest's
battle without borrowing the save first, which this lane refuses. 3f5362b45 adds the borrow. That test is the only file under
`native/` that differs from 4633e4006.

## What changed

| Item | Commit | What |
|---|---|---|
| Merge `ffxu-dev` | 2db356925 | Four conflicts, both sides kept, `CurrentApi` 67. API 61 and 63 share one gate, `ModHost.SharedBattleRefusal` |
| Merge `mp-ai-stream` | d4738b008 | Two conflicts, both sides kept. Its replay test had the same missing borrow, fixed there |
| ParityV2 | 3b7f3f0dd | `supported().parity2` is true, `arm` takes 2, a guest plays a Start that has it |
| `bs.begin` | 3f7223092 | below. New export `ffxu_battle_sync_begin`, new refusal 12 `NO_CONTROL` |
| R2 minor B | 3f7223092 | `own_battle` holds only if the tap's generation is still the one of the battle's start |
| Merge `ffxu-dev` again | 392b52539, 3f5362b45 | above |
| Follow-ups | aa0bcf7b7, 3893ee6bc, 4633e4006 | two lints, a setting's text over its 120 characters, the live test |

## `bs.begin(label [, first_strike])`: `true`, or `false, why`

- **`first_strike` is `"party"`, `"fiends"` or nil**, as `lib/fiends.lua` and `lib/hunt.lua` pass it. The brief's `"ambush"` and
  `"none"` are errors in the mod.
- **Refused in Lua**, by the same check as `field.warp`: a battle, menu, talk, cutscene, room load or pause, or no player character.
  Also when nothing is armed, while a battle is shared, and for a host while `arm` would be refused (Supercharge, file mods).
- **Refused natively**, at the call and again right before the game is asked: the same from the game's own memory, a screen fade, an
  event's effect, a start that waits, a borrowed save, and a label that `encounters::has_label` does not have.
- What comes up after a `true` is told by a new event, `refused { why }`.
- **Armed as host** the battle is held and shared. **Armed as guest** it is the player's alone.

## For the plugins

- `begin` needs `acquire` and `arm`, and `mp-plugin-fiends` calls neither yet. In a Wander room each game has to arm as `"guest"`: a
  host's battle waits up to 60 s for a `go`.
- `rules = 2` arms as 3, since the protocol has no Start with ParityV2 alone.
- Without a first strike the game rolls for one, as in any random battle.

## Checks

At 3f5362b45, after the last merge:

| Command | Result |
|---|---|
| `check-privacy.py` | clean |
| `tools/native.sh clippy` | exit 0 |
| `build linux`, `install-unity linux`, `build windows` | exit 0; 381 `ffxu_` exports, the same names on both |
| `test linux --lib -- battle_sync save_borrow encounter` | 130 passed, 0 failed |
| `--test desktop_replay`, no recording named | 10 passed; the two that need a recording do nothing |
| `--test desktop_replay` with each of B613's nine battles (real game) | exit 0 each; **157 of 157 turns equal**, every row as in B613's own logs. ParityV2: joint12 9 of 9, coop5 15 of 15, coop10 8 of 8 |
| `tools/unity.sh check` | exit 0 |
| EditMode, with the vectors and a test relay | 1218 total, 1215 passed, 0 failed, 3 skipped (they need `FFX_GAME_DIR`, one an import cache too) |
| `check-test-filter.py` with the filter that ran | exit 0 |

The test only prints where a replay splits and passes all the same, so the turns were counted from its tables.
The EditMode filter: `SharedBattleTests|StartCodecTests|ModFiendsHostTests|SaveBorrowTests|ModBattleSync|ModEncountersTests|`
`ModdingTests|ModManifest|PauseViewPolishTests|RemoteFigure|WalkMeshFloorTests`. The tests in `ModFiendsHostTests.cs` belong to
the class `ModdingTests`.

Before that merge, at 4633e4006, and not run again:

| Command | Result |
|---|---|
| `--test battle_sync_drive` (real game) | 22 passed, 0 failed |
| `--test battle_sync_ai_stream` (real game) | 3 passed; its real-clock part was not run. ParityV2: 31 of 31 turns equal |
| `--test save_borrow` (real game) | 23 passed, 0 failed |
| EditMode at 3893ee6bc, with `ModNet`, `NoAutoLife` and `OptionsPanelDescriptions` too | 1251 total, 1250 passed, 0 failed, 1 skipped |

**Failed first:** 42 EditMode tests and 6 native ones, minor B's among them (it held a battle for nobody). In most of the `begin` tests
that was only the missing call.

**On the real game** (`a_battle_begun_by_its_label_is_this_games_own`): three battles began by their label. Strikes 1 and 2 were the
battle's own, a host's waited at the barrier, a guest's did not. A menu refused it, and so did a room coming up, for 19 updates.

## Not verified

- **No player was run**, and no battle between two games. `lib/fiends.lua` was not run against the real `begin`.
- **A talk, a cutscene and an event's effect** were refused in unit tests with made-up memory, not in a real scene.
- The whole native suite was not run on the merged code.

Left in `.scratch/mp-battle-api/`, not in git: the logs and scripts of this round (`wire/`) and of the last merge (`sync/`).
