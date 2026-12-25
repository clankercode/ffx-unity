ready 4633e4006

# B611 mp-battle-api: merged, ParityV2 on, `bs.begin`

Merged: `ffxu-dev` at 62e4849bc and `lane/mp-ai-stream` at 984f6a1d2. Review 2 passed before this round; **what is below has had no review**.

## Before landing: one patch by hand

`ffxu-dev` has moved to d71fcf605. The merge has no conflict, but one test breaks silently: `tests/desktop_replay.rs` (from
`mp-replay-check`) starts a guest's battle without borrowing the save first, which this lane refuses. Apply
`.scratch/mp-battle-api/after-merge.patch` (in this worktree, not in git) after the merge. I only checked that it applies: that merge was
not built or tested here.

## What changed

| Item | Commit | What |
|---|---|---|
| Merge `ffxu-dev` | 2db356925 | Four conflicts, both sides kept, `CurrentApi` 67. API 61 and 63 share one gate, `ModHost.SharedBattleRefusal` |
| Merge `mp-ai-stream` | d4738b008 | Two conflicts, both sides kept. Its replay test had the same missing borrow, fixed there |
| ParityV2 | 3b7f3f0dd | `supported().parity2` is true, `arm` takes 2, a guest plays a Start that has it |
| `bs.begin` | 3f7223092 | below. New export `ffxu_battle_sync_begin`, new refusal 12 `NO_CONTROL` |
| R2 minor B | 3f7223092 | `own_battle` holds only if the tap's generation is still the one of the battle's start |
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

Native at 4633e4006. Unity at 3893ee6bc; the one commit after it changes only a native test.

| Command | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `build linux`, `install-unity linux`, `build windows` | exit 0; 381 `ffxu_` exports, the same names on both; the installed plug-in is this build |
| `test linux --lib -- battle_sync save_borrow encounter` | 130 passed, 0 failed |
| `--test battle_sync_drive` (real game) | 22 passed, 0 failed |
| `--test battle_sync_ai_stream` (real game) | 3 passed; its real-clock part was not run. ParityV2: 31 of 31 turns equal |
| `--test save_borrow` (real game) | 23 passed, 0 failed |
| `tools/unity.sh check` | exit 0 |
| EditMode, with the vectors and a test relay | 1251 total, 1250 passed, 0 failed, 1 skipped (needs `FFX_GAME_DIR`) |
| `check-test-filter.py` with the brief's filter | **exit 1**: it leaves out `SaveBorrowTests` and `PauseViewPolishTests`. The filter that ran adds them, `ModNet`, `NoAutoLife` and `OptionsPanelDescriptions`: exit 0 |
| `check-privacy.py` | clean |
| `git merge-tree` with 62e4849bc, 984f6a1d2 and d71fcf605 | exit 0 each |

**Failed first:** 42 EditMode tests and 6 native ones, minor B's among them (it held a battle for nobody). In most of the `begin` tests
that was only the missing call.

**On the real game** (`a_battle_begun_by_its_label_is_this_games_own`): three battles began by their label. Strikes 1 and 2 were the
battle's own, a host's waited at the barrier, a guest's did not. A menu refused it, and so did a room coming up, for 19 updates.

## Not verified

- **No player was run**, and no battle between two games. `lib/fiends.lua` was not run against the real `begin`.
- **A talk, a cutscene and an event's effect** were refused in unit tests with made-up memory, not in a real scene.
- The whole native suite was not run on the merged code.

Left in `.scratch/mp-battle-api/wire/`: the logs (`red-*`, `green-*`, `final-*`) and scripts of this round.
