land

Reviewed: e7a54c101 (code f38ce0923), the changes since 406901203; independent review 2, 2026-12-25.

**0 blockers, 0 majors, 3 new minors.** All seven findings of review 1 are closed, and I found no regression. None of the
three minors needs a fix before landing: nothing loads the two libraries yet. Minors 1 and 2 matter to
`mp-plugin-integrate`.

"Over API 69" below means: the lane's Lua files with API 69's real C# side (its lane's build), a fake game behind it, and an
adapter written from the report's table. It ran in /tmp, outside Unity.

## Findings of review 1

| # | Finding | State | Evidence |
|---|---|---|---|
| 1 (major) | One odd actor makes a desktop drop our frame | **closed** | `scene_mirror.lua:81-104` has every rule of the desktop's reader. I compiled that reader (`SceneFrame.TryRead`): it read all 8,061 odd frames this library wrote. The test's own copy of the rules agreed with it on all 28,028 frames I tried |
| 2 (major) | A held clip loops | **closed** | `scene_mirror.lua:359`. Over API 69 the held row arrives with loops 1, frame 7936, clip 256..8192. By `ch_motion_loop_frame` that stops on the last whole frame. Test: `AClipThatIsOverHasOneRoundLeftAndNotForEver` |
| 3 (minor) | The list is emptied before the release | **closed** | `scene_mirror.lua:283-298` releases each slot, then forgets it; `release_all` is gone. Seven ways out over API 69: 46 of 46 released, and Possess's person stayed lent |
| 4 (minor) | Steps too low, no limit for Possess | **closed** | Both ticks take `most` and count API 69's charges. In 74,000 random ticks over API 69 neither passed its limit (`most`, or FLOOR if that is more). Worst ticks: mirror 5,754 of 6,000, Possess 5,527 of 6,200 |
| 5 (minor) | Two cases missing in the adapter table | **closed** | Both are in the table and in the code's comments. 6,000 random rows through that adapter: API 69 refused none. An unknown gait gives `speed / 1.5` |
| 6 (minor) | 11 planted faults not caught | **closed** | I planted all eleven again, on the new code: all caught |
| 7 (minor) | Report too long | **closed** | 397 words, no machine path |

## New findings

### 1. Minor: with too few steps, Possess also stops giving way

- **Where:** `possess.lua:405`, and the comment at 379-381.
- **What:** the comment and the report say that below LEAST "people may stand still". But the whole look at the others' poses is
  skipped then. So we do not give our person up to a lower player, and a friend's talk with them does not end our walk.
- **Evidence:** a full room (7 players, 8 who watch), a lower player walks as our person. With 0, 2,000, 3,000 and 3,500 steps we
  still had them after 300 ticks; with 4,200 we gave way after one. By the constants the border is 3,570 there.
- **Fix:** say so in both places. `mp-plugin-integrate` should give Possess LEAST whenever we walk as somebody.

### 2. Minor: a press has no limit, and no figure in the report

- **Where:** `possess.lua:166` (`nearest`, which `step_in` calls). Older than this fix round; review 1 missed it.
- **What:** it looks at everybody at once: 6,182 steps with 49 people in the room, 7,742 with 64 (7 others in the room of
  players; 0.45 and 0.54 ms). Together with both ticks at their worst that is about 19,000 of the 20,000 free steps, before
  anything else `main.lua` does.
- **Fix:** put the figure in the notes; skip or shorten the ticks in the frame of a press.

### 3. Minor: four more planted faults are not caught

I planted 41: the eleven of review 1 and 30 new ones. 35 were caught. Two of the other six change nothing that
matters. The rest:

| Fault | What it would do |
|---|---|
| Three messages are heard with nothing to spare (`:477`) | 5,618 steps, over the FLOOR of 5,100 |
| `loops` that is no whole number passes (`:85`) | The writer raises an error, which stops the mod |
| `most` above WORK is taken as it is (`:468`) | The tick takes more than WORK |
| `changed()` is not called for the others' people (`possess.lua:354`) | Whoever listens to it draws the wrong figures |

The code is right in all four.

## Checks

| Check | Result |
|---|---|
| `git status --short` | clean before and after |
| `check-privacy.py` | "privacy: clean", exit 0 |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `check-test-filter.py --base 8367fbdb4` | ok, selects the one class, exit 0 |
| `tools/unity.sh test EditMode` with the brief's filter | 508 cases: **504 passed, 0 failed**, 4 skipped, exit 0; `MultiplayerSceneTests` 254 of 254 |
| Scope since review 1 | only the two libraries, the test file and `REPORT.md` |
| `mod.toml` (`enabled = false`), `main.lua`, `room.lua`, `Runtime/`, `native/`, `Settings/`, `Packages/`, `upstream/` | untouched since the base |

The four skipped tests need a relay program or its vectors, as in review 1.

**Besides, over API 69:**

| What | Result |
|---|---|
| Both libraries at once, 6 seeds of 3,000 rounds | nobody lent and forgotten, nobody in both hands; nobody left after `reset()` |
| Worst tick with nothing to spare | mirror 4,800 (FLOOR 5,100), Possess 1,143 (FLOOR 2,000) |
| Both at LEAST: a scene of 30 and 7 friends who walk as somebody | all served, after 0.2 s at 60 fps and 2.7 s at 10 |
| Our reader against the desktop's, 19,967 frames | the desktop reads none that we refuse |

## For the lead and `mp-plugin-integrate`

- The base 8367fbdb4 is not in `ffxu-dev`: this lane stands on `lane/mp-plugin-presence`. A trial merge with `ffxu-dev` d71fcf605
  had no conflict.
- The limits hold for an adapter as plain as the table. Mine first had a counter and a `has()` check in `release`, and the
  mirror then took up to 513 steps more than its limit.
- A tick's answer can be more than FLOOR: in the worst case the mirror counted 7,330 and took 4,800. In 7 of 32,000 ticks it was
  too low, by 9 steps at most; no limit was passed.
- A crowd of 48 now takes longer to come: 0.16 s at 60 fps (0.1 before), 0.33 at 30 (0.2), 1.1 at 10 (0.7). That is the price
  of the limit.
- The lane's 254 tests took 76 s of the run, on a loaded machine.

## Not verified

- Nothing ran in the game, with a real relay or with a desktop player. The desktop's reader ran, not its mod.
- API 69's native side was read, not run: I did not see a held clip stand still.
- API 69 was the build of its lane from 04:31 today; its `ModHost.Api69.cs` has not changed since.
- Motion numbers and slots against a desktop's, and whether the guessed lead is right, need the real game.
- I did not repeat the lane's own 95 planted faults; its logs show 94 caught, as the report says.
