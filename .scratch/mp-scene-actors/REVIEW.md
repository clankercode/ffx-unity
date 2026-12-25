land

# mp-scene-actors: review 2

HEAD `5503c11d5`, code `d1b919f8c`. **0 blockers, 0 majors, 2 new minors.** All 8 findings of review 1 are closed.

**Before landing: the branch now conflicts with `ffxu-dev`.** `git merge-tree --write-tree ffxu-dev HEAD` gave 0 at 12:16,
against `d71fcf605`. Two lanes landed at 12:38 (`027a15dbe`), and it gives 1 since. The conflict is one line, the interface
list of `ModRuntime` (`ModRuntime.cs:33`): keep both `IModBattleSync` and `IModSceneActors`. The other five files both sides
changed merge by themselves, and `CurrentApi` stays 69. The merged code was not built or tested here.

## Findings of review 1

| # | State | How it was checked |
|---|---|---|
| M1 script and pose motions apart | closed | Live test: save 7 slots 2 to 6 walk 150 ticks frame by frame, their scripts wait, then go on. Unit tests: a script that starts another motion, one that takes the control away, a moved or freed motion group |
| M2 give-back exact | closed | Live test: save 8 slot 8 `[29..73)` and save 26 slot 3 `[76..126)` get range, rounds, wait byte and next frame back after four kinds of pose. Unit test: the same to the byte |
| M3 clip range | closed | Live test: 5 to 16 loops, 8 to 12 once stands on 11 for 56 updates. Unit test: an end past the motion, a range outside it. A backwards range is refused. See N1 for `loops` without a range |
| M4 cameras with a hidden leader | closed | Read, and EditMode with made-up rooms. See N2 |
| m5 a freed leader's things | closed | Unit test |
| m6 scene hold after a room change | closed | EditMode |
| m7 a pose with only `frame` | closed | Live test ("frame") |
| m8 live tests | closed | They step the game update by update and compare every frame with the game's tick count |

**Other edge cases of the brief**

- Character freed while lent: the loan is dropped and the slot left alone (unit test, read).
- Raw clip: the character is given back (unit test, which only sets the flag). The only place found in the ported game code
  that sets this flag is the model viewer, so a field should not reach it.

**Normal play is unchanged when no mod hides the leader** (read): `Follows` is then just `Shown`, the search goes in the
same order as before, and `SceneHold` gets `|| false`. `GameStateView` only makes one constant `internal`. `GameHost` adds
one small native call a frame.

## New findings

| # | Severity | Where | What | Evidence |
|---|---|---|---|---|
| N1 | Minor | `scene_actors.rs` `play`/`seek`, `docs/modding.md` | `loops = 1` without a clip range does not hold on a motion made of several clips, when it is posed once | real game |
| N2 | Minor | `CameraModes.cs:1281` | First person hides only the leader's own body, not the borrowed one that stands in his place | read only |

**N1.** Some motions play a start clip and then a part that loops for ever. The pose's rounds go to the clip that plays at
that moment, so the looping part never hears of them. 12 tries in saves 8 and 26, on 10 such motions:

- posed once: 12 of 12 went on looping;
- posed again each update: 12 of 12 stood still, but at the end of the looping part.

The docs say "with 1 a clip plays once and holds". With a clip range it does. The scene mirror always sends a range with a
held clip, so it is not hit. Changing the docs' sentence is enough.

**N2.** Possess puts the borrowed person where the hidden leader walks. First person now goes on there (M4), with its eye at
the leader's head, inside or right beside the borrowed head. `Hide` skips only `LeaderSlot` and what he carries. The
borrowed person's face or hair may be in the picture. Look at it in a player before Possess is offered with First person.

## Checks

| Check | Result |
|---|---|
| `git status --short`, before and after | clean |
| `check-privacy.py` | clean, exit 0 |
| `merge-tree` with `d71fcf605` / with `ffxu-dev` now | exit 0 / **exit 1** (above) |
| Merge commit `1089f66f8` | the lane's changes are the same before and after it, but for two notes about API 68 and the old number |
| `CurrentApi` | 69 |
| `native.sh clippy` | exit 0 |
| `native.sh test linux --lib`, `scene_actors` and the C header test | 34 passed, 0 failed |
| `native.sh test linux --test scene_actors_live` | 3 passed, 0 skipped, 150 s on the real game |
| `unity.sh check` | exit 0, "FFXU compile ok" |
| `check-test-filter.py --base d71fcf605` | ok, all 3 classes |
| `unity.sh test EditMode`, the fix round's filter | 899 run, 898 passed, 0 failed, 1 skipped; all 24 tests of the lane passed |
| Exports, Linux and Windows | the same 384; every function of the header and all 377 P/Invoke names are among them |
| The lane's 7 calls and 3 structs | header, Rust and C# agree (48, 12 and 16 bytes) |

The exports are those of the fix round's builds (11:54 and 11:57, same native code as HEAD). They were not rebuilt.

## Probe on the real game

Six developer saves (7, 8, 13, 20, 23, 26), with the lane's Linux build:

| What | Result |
|---|---|
| Blend at the give-back | 16 of 16 people: the way back is spread over 4 ticks, then the bones move as before. Same motion, range, rounds and wait byte |
| 10 s without a call | 6 of 6 saves: all 21 people back in place, the leader seen |
| The game's own menu | 6 of 6: all 21 back in place with their own motion, the leader seen |
| Room change with 3 to 12 people lent | 6 of 6: everything given back, the game runs on, the new room's leader is seen |

In save 13 the new room's leader has `+0x181` set. He has it as well when he was never hidden.

## Not verified

- No player was started: nobody has looked at the blends, cloth, cameras or WASD with a hidden leader, or at N2.
- C# against the real library. EditMode uses a fake one.
- The Windows library was compared by its exports only, not run.
- On the real game: a leader or a lent person freed by the game, a motion group that moves or goes, a cutscene, the title.
- The branch merged with `027a15dbe`.

## Left behind

Scripts, logs and the EditMode results are in `/tmp/r2-scene-actors.7R5ze0/` (probes in `probe/`). The game documents the
probes used are deleted. No tracked file was changed and nothing was committed.
