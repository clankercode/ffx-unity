land
Reviewed at bee8b8731 (Opus 5.6 xhigh independent review 2: item 5 and review 1's m1 to m6)

# Review 2 of B613 mp-replay-check

**0 blockers, 0 majors, 3 minors.** With the probe unset, I replayed joint12, coop5 and L0b myself. All 102 turns have
the hash the desktop sent.

**Before the final landing on `ffxu-dev`:** this lane still has to merge the coming `mp-battle-drive-fix2`. Rerun the
three replays after that merge, and look for `9 of 9`, `15 of 15` and `78 of 78`. The exit status is not enough (n1).

## Real replays, `FFXU_DESKTOP_REPLAY_PROBE` unset

| Battle | Rules | Turns equal | Commands given | Private stream moved by turns |
|---|---|---|---|---|
| joint12 00010002 | 0x83 | **9 of 9** | 7 of 7 | 6 |
| coop5 00010001 | 3 | **15 of 15** | 10 of 10 | 6, 10, 13 |
| L0b.RSsTRv, with its two cheats | none | **78 of 78** | 28 of 28 | no ParityV2 |

- Every row is identical to the lane's own logs.
- My own reader (`r2/check.py`) went back to the recordings. In all 102 turns `got` is what every player sent. It is
  also the hash I compute from the fields in the desktop's own log.
- The desktop's log has the private stream move by the same turns, and start from the Start's `brnd[2]`.
- I did not replay coop10, coop6 or the two L0a battles. For those I ran my reader over the lane's logs: all equal.
- All 157 table rows in `REPORT.md` match the lane's logs.

## Review 1's minors

| # | Fixed | How I checked |
|---|---|---|
| m1 | yes | `point` is in the declaration and matches the export. L0b's five commands after turn 64 (65, 68, 71, 74, 76) went in. I changed one command of joint12: `UNFIT: turn 6 actor 4 point 1 ... no command of this actor's now`, and the replay stopped there. |
| m2 | yes | `65538`, `00990099` and a battle with its own Start: exit 101 each, with the reason. `0x00010002`: from the unit test and the lane's log. |
| m3 | yes | By reading, and the unit test. `Hashed` keeps the stream, `differs` names it, `cues_for` counts it, and other lengths are refused. I saw no live split in the stream alone. |
| m4 | yes | L6 with `party-invincible@3-9`, which panicked in review 1, gives 7 of 7, exit 0. |
| m5 | yes | It is the first point of "What this does not show". |
| m6 | yes | By reading: asserted in the parent and in the child before a game starts. I did not run it without the variable. |

m7 and m8 were not asked for. They are still open, as the report says.

## No probe cheating

- **Rules:** the battle is driven under the Start's own rules byte, and the test asserts that it is hashed under them.
- **Refused rules fail:** with the logged rules changed to 0x82, the run ends with "the drive refused the Start (rules
  0x82)", exit 101. The old fallback to playing without ParityV2 is gone.
- **`got` is FFXU's own:** it comes from the game's own recording of the battle. Nothing under `src/` knows the
  `FFXU_DESKTOP_REPLAY` variables.
- **Desktop random words:** the only write of one after the Start is `put_stream`, and it needs the probe. The Start's
  seed is the desktop's, as it is for any guest.
- **Memory writes:** the test's only other ones are the named cheats. L0b's names and times match the desktop test
  driver's script and files.

## Negative cases

| Changed | Result |
|---|---|
| joint12 under 0x81 (ParityV2 off) | 0 of 9 equal. Leaving the stream out of the desktop's hash, turns 1 to 5 agree and turn 6 splits, as the report says. **Exit 0, by design.** |
| One bit of the hash sent for turn 7 | `DIFFERS` at turn 7 only; verdict 6 of 9 |
| L0b without its cheats | splits at turn 3, as the report says |

## New findings

All in `native/ffx-unity-core/tests/desktop_replay.rs`. None affects a result above.

| # | Class | Where | Finding | Suggested fix |
|---|---|---|---|---|
| n1 | Minor | `tell_verdict` | If turn 1 differs in a battle with a rebuilt Start, the verdict is "not comparable: the rebuilt Start is not this battle's", exit 0. All three ParityV2 battles are rebuilt, so a break in ParityV2's hash would read as a bad recording. My 0x81 run did exactly that. | Say that the Start **or the rules** may be wrong. |
| n2 | Minor | `told` | It reads all events from the first each time and asserts that none is lost; 1024 are kept. A battle past that would panic before its table is printed. By reading; I estimate over 300 turns. | Keep the last `seq` between calls. |
| n3 | Minor | `battle_message` | A second command with the same turn, actor and bytes is dropped as an echo, so its menu point would get none. By reading; joint12 and coop5 have no such case. | Tell echoes by connection and direction. |

## Merges

- **`mp-battle-drive` (c804d29f5):** the committed tree is exactly what git makes by itself.
- **`mp-ai-stream` (d73911e84):** it differs from git's own merge in two places only:
  - the one conflict in `ffx_unity_core.h`;
  - `battle_sync_ai_stream.rs`, whose change is line for line `after-merge.patch`.
- **Header:** no sentence was lost. The ones that are gone were replaced by the other lane. The same holds for
  `multiplayer-battle-tap.md` and `FfxGame.BattleSync.cs`.
- **Paths:** nothing under `upstream/`, `Settings/*.asset`, `ProjectSettings/` or `Packages/`. Both submodules are clean.
- **What comes next:** test merges with `ffxu-dev` (f47c7f904) and `lane/mp-battle-drive` are clean. The second fix was
  not committed yet. Its uncommitted files, as they stood during this review, also merged without conflict and keep
  submit's signature.
- The tests declare `ffxu_battle_sync_submit` by hand, so no compiler would notice if that signature changed again.

## Checks I ran

| Command | Outcome |
|---|---|
| `git status --short`, before and after | clean, HEAD bee8b8731 |
| `python3 -I tools/check-privacy.py`, before and after | clean, exit 0 |
| `tools/native.sh clippy` | exit 0, 0 warnings |
| `tools/native.sh test linux --test desktop_replay`, no variables | exit 0, 10 passed; the two recording tests did nothing |
| `tools/native.sh test linux --test battle_sync_ai_stream -- --test-threads=1` | exit 0, 3 passed |
| `tools/native.sh test linux --test battle_sync_drive -- --test-threads=1` | exit 0, 16 passed |
| `tools/native.sh test linux --lib -- battle_sync` | exit 0, 63 passed |

- In each of the two `battle_sync_*` test files, one of the passes is a real-clock test that only says SKIP.
- The report lists `battle_sync_drive` as not run on the merged code. It now has been.
- **Not run by me:** the whole native suite, `tools/unity.sh check` and the EditMode tests. The merge changes C# files,
  so the landing needs the Unity check.

The replays, for example joint12 (exact commands for all of them: `r2/r2.sh`, `r2/r2b.sh`, `r2/r2c.sh`):

```
J=<notes>/mp-mixed/joint12/evidence/run.I1WdLhdB
FFXU_DESKTOP_REPLAY=$J/frames-24.jsonl FFXU_DESKTOP_REPLAY_TRACE=$J/module-full-24-L1.log \
FFXU_DESKTOP_REPLAY_BLOCK=00010002=$J/C1-post-24.bin \
tools/native.sh test linux --test desktop_replay -- --nocapture --test-threads=1
```

## Privacy and leftovers

- No recording or save block is tracked, and none was added in these commits.
- For the altered runs I made changed copies of a desktop text log and of 25 command and hash messages, in the
  git-ignored `r2/altered/`. They held no Start and no save block, and are deleted.
- My first try at those four runs failed on relative paths in my script (exit 101 in `status2.txt`). It proves nothing.
  The valid runs are in `status3.txt`.
- `r2/` (3 MB) holds my logs and scripts. `drive.log` is cut down to its result lines. All of it can be deleted.
