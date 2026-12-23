ready 501fc1b43b05986af45a690b7473a34fcda5135e

# B599 mp-field-read: mod API 59

Read-only, no gate. A mod at api 58 or lower sees none of it.

## What a mod gets

- `ffxu.state.leader`: `yaw`, `speed`, `gait`, `motion`, `model`, `model_id` beside `x`, `y`, `z`. The positions were
  already the game's own field coordinates (y down), so there is no second set; the docs say it.
- `ffxu.state.scene`: `battle`, `menu`, `cutscene`, `dialog`, `loading`, `no_player`, `free` and `bits` (the Pose's state
  byte; bit 64, typing, is the mod's own to add).
- Event `scene_changed(bits, old_bits)`: once a change, never for the state the mod loaded in.
- `ffxu.field.actors()`: a new read-only array, at most 64 rows, 16 steps + 40 a row, about 110 small
  blocks a call and 135 a row. `slot` is the index in the game's character table, the desktop mod's own number; `id` is
  the model key its scene message carries. Empty outside a field room, a battle's results page included.
- `ffxu.state.room.id` is already the Pose's room. No `game_id` was added.
- docs/modding.md, "API version 59", with a Pose example that a test reads out of the file and runs.

## For the reviewer

- One small native read, `ffxu_player_gait` (the player character's +0x154): the snapshot has no such field, and speed
  over the ground is not it (running against a wall). -1 when unknown or when the plug-in lacks the export.
- Vendored MoonSharp: `DynValue.SetNumber`, so a walking leader's numbers are rewritten in place, and `rawget` and `next`
  give a copy of a number, so no mod holds the one that changes. Noted in its README and THIRD-PARTY-NOTICES.
- `scene_changed` is the 33rd ModEvent. The word trace's `string[32]`, filled in ModRuntime's static constructor, threw on
  it (7 tests failed); it is sized by the event list now and the mask has 64 bits. Another lane that adds an event
  without this change hits the same fault.
- docs/modding.md line 41 ("this FFXU runs 46") was stale before this lane and is left alone.

## Review 1

2 majors and 7 minors, all fixed; each one with its test is in `fix-1.txt` beside this file. `ffxu-dev` was merged twice, the
second time with mp-bytes (API 57): three additive conflicts, both sides kept, `CurrentApi` 59.

## Tests

On the head named above (this report is the only later commit):

- `tools/unity.sh check`: compile ok, exit 0.
- `tools/unity.sh test EditMode "ModFieldRead|ModBytes|BattleInfo|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  602 total, 601 passed, 0 failed, 1 skipped (needs the game folder), exit 0. 18 of the tests are this lane's. The full
  EditMode suite was not run.
- `tools/native.sh test` and `clippy`: exit 0. They ran before the second merge, which changed nothing in `native/`.

## Live, x-boss, headless, this lane's player with a logging mod

This run was BEFORE the review fixes. No player was run since.

- Devsave 64 (room 137), the auto-run self-test's walker, 77 samples over 15 s: speed up to 56.5, gait 0 to 37.71.
  On the 23 straight steps the heading matched `yaw` with a median error of 0.002 rad (max 0.196). On the ten steps
  compared, `speed` equalled distance / time within 0.2 on seven; it was 5 to 6 lower on three, where it was still
  averaging a change of speed.
- `scene_changed` through load, field, battle and results: 48, 36, 0, 33, 49, 33, 32, 34, 50, 34 ... `loading` toggled
  several times during the results page: the game's asset loads, which no longer count (review 1).
- `actors()` gave the leader as slot 0 with `player` set, and marked the party members who are not on screen hidden.
- Devsave 7, which the brief named, gave only a standing leader: the click-move self-test stopped before it walked.

Both self-tests used as walkers end in FAIL, and fail the same way on build 288, which is older than this lane:
click-move "idle allocated N bytes" (also with mods off), and auto-run-until "the steps used up the run's 240 s".
Neither was looked into.

## Not done, not verified

- Not seen live: the review fixes (an empty `actors()` and a steady `loading` on the results page), the `dialog` bit, the Esc menu and save-screen part of `menu`, a leader other than Tidus, a mod reload
  during play, `speed` at a game speed other than 1, and the Windows plug-in running.
- `slot` and `room.id` being the desktop mod's own numbers comes from reading its documents and code, not from a session
  with a desktop client.
