ready a14dea3f6

# mp-plugin-marks: minimap players, pings and waypoints

Branch `lane/mp-plugin-marks`, stacked on `lane/mp-plugin-presence` (8367fbdb4). Four commits, one per item:

| Commit | Item |
|---|---|
| 63479f042 | 1. The ping and waypoint message (23 bytes, channel 6) |
| c0c62c74d | 2. The others as arrows on the minimap |
| 1f95bf117 | 3. Pings and waypoints, on the map and in the field |
| a14dea3f6 | 4. Tests for hostile marks and the frame budget |

## What changed

- `lib/marks.lua` (new): the codec, the arrows, pings and waypoints, the two keys.
- `main.lua`: hooks for `marks` (new, reset, drop, tick, sort, key), and a comment where `lib/follow.lua` goes (API 63, B614).
- `mod.toml`: `api = 60` became `62`; the markers and labels need it. `enabled = false` is unchanged.
- `Tests/EditMode/MultiplayerMarksTests.cs` (new). Nothing in `Runtime/` or `native/`.

## How it behaves

- **Arrows:** everybody who is drawn as a figure in our room, in their colour, turned the way they face, over the fog.
  Four arrows move a frame, in turn, so with seven others each moves on every second frame.
- **Ping:** `,` marks the spot 30 units ahead for 8 s. We send one in 2 s; one a member in 1.5 s and four a second in all are shown.
- **Waypoint:** `;` sets it where we stand; within 20 units of it the key clears it. It is sticky, so later joiners get it.
- `9` and `0` are asked for when those keys are held. Keys are taken with the first room joined, and a toast names them.
- Marks go on a room change, in a battle, on leaving, disconnecting or stopping the mod. Those still valid come back after.
- At most 23 markers (of 64) and 16 labels (of 32).

## Choices to know about

- A mark carries no text on the wire. Its label is the member's name, cut to 24 letters by API 62.
- What a ping snapped to (a fiend, a script worker) is read and ignored: it is drawn at the x, y, z it was sent with. The desktop
  mod's notes allow that. Our own pings never snap.
- A mark in another room of the game is kept and shows when we get there. There is no toast for it.
- There is no switch to turn marks off, no pad button and no click on the map.

## Frame budget

The worst frame in the tests is **17,909 steps**, against the limit of 18,000. It was 17,854 before this lane.

- The margin is thin: 91 steps. Four numbers in `main.lua` changed to make room: `TAKE` 64 to 62, `WORK` 15500 to 15150,
  `DRAWING` 4000 to 4200, `MOST_WORK` 17650 to 17450.
- Everybody walking, most steps: 9,479 with 8 members (7,630 before), 14,159 with 16 (13,338 before).
- At the relay's limits with 16 members at 10 frames a second, 216 messages wait after 55 s (151 before); the test allows
  what waited after 5 s (489).

## Tests

| Run | Result |
|---|---|
| `tools/unity.sh test EditMode "Multiplayer\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | exit 0: 306 total, 303 passed, 0 failed, 3 skipped (they need a relay: next row) |
| `tools/tests/net_relay_tests.sh MultiplayerMod`, a relay on 127.0.0.1 | exit 0: 146 of 146, those 3 among them |
| `tools/unity.sh check` | exit 0, "FFXU compile ok" |
| `python3 -I tools/check-test-filter.py` with that filter | ok, selects all 3 classes |
| `python3 -I tools/check-privacy.py` before each commit | clean |

- Passed by class: `MultiplayerMarksTests` 52 (new), `MultiplayerModTests` 143, `MultiplayerPresenceTests` 77. Those two files are unchanged.
- The shared vectors need `FFXU_TEST_MAPMARK_VECTORS=/data/ff33-wt/notes/mp-minimap/mapmark-vectors.json`; without it that test skips.
- The tests of items 1 to 3 failed before their code was written. Item 4's hostile-mark, oversized-name and full-map tests passed at once, so three
  faults were put into `marks.lua` on purpose: the 6 tests run against them all failed. The oversized-name test was not in that run.
- The log of failing and passing runs is `.scratch/mp-plugin-marks/impl.txt` (not committed).

## For whoever merges

- `lane/mp-plugin-chat` conflicts in `mod.toml` only (tried with `git merge-tree` at d28ce3a47). Keep its `api = 65`.
- That lane adds its own work to the same frame. With both in, run the `Multiplayer` tests again and expect to retune:
  91 steps will not hold both.
- `README.md` and the texts in `mod.toml` are out of date: they do not mention pings and waypoints, and the README still
  says 17,854 steps. They were not in this lane's files, and the chat lane edits both.

## Not checked

- Nothing was run in a player: how the arrows and labels look, and the keys on a real keyboard, are untested.
- No real relay, desktop mod or second player was used; the desktop side is covered by its seven shared vectors only.
- `lib/follow.lua` is not written.
