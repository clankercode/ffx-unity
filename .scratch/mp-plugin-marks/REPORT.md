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

(As of the first round; "After Review 1" has the present numbers.) The worst frame in the tests is **17,909 steps**, against the
limit of 18,000. It was 17,854 before this lane.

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

- `lane/mp-plugin-chat` conflicts in `mod.toml` **and** `main.lua` (`git merge-tree` at its 4859cc294).
  - `mod.toml`: keep its `api = 65`; the first lines and the description need both lanes' texts, in 200 letters.
  - `main.lua`, line 1: a comment. `presence()`: keep both `marks:hide()` in the early return and the `avatars:tint()` block after it.
- That lane adds its own work to the same frame. With both in, run the `Multiplayer` tests again and expect to retune:
  the few steps left ("After Review 1") will not hold both.
- `README.md` is out of date: it does not mention pings and waypoints, and still says 17,854 steps. The chat lane edits it too.

## Not checked

- Nothing was run in a player: how the arrows and labels look, and the keys on a real keyboard, are untested.
- No desktop mod was used; the desktop side is covered by its seven shared vectors only. (Marks across a real relay: tested after
  Review 1.)
- `lib/follow.lua` is not written.

## After Review 1

Both majors and minors B2 to B7 are fixed, except that `README.md` still waits for the merge. B1 is reduced, not ruled out ("To
know"). HEAD of the code: fece09d85.

| Commit | Finding | What changed |
|---|---|---|
| 0065496f1 | A1 | The look at the marks also runs in a battle, removes by index, takes 16 a frame and goes on where it stopped. No mark is read while more than two a member and eight stand |
| 8f5fbea99 | A2 | A new look is asked for only when the game's room, the battle or the members changed |
| c55df9454 | B2 | A refused arrow is tried again after a second, also for who stands still |
| 55e73378d | B3 | What a member sent after a MemberLeft that still waits is read after it. This holds for poses and places too |
| a5c78253f | B4 | The keys do nothing when our own record is gone |
| 58a7e4440 | B1 | Two message costs were counted too low; `MOST_WORK` 17450 to 17350 |
| c98592a35 | B6 | `mod.toml`: API 62, and a description that fits the 200 letters FFXU shows |
| fece09d85 | B7 | A test takes a waypoint, a ping and a clear across a real relay on 127.0.0.1 |

### Red, then green

The final `MultiplayerMarksTests` against the mod of ff8245f86: 84 total, 57 passed, **27 failed**. At HEAD all 84 pass.

| Finding | Failed before | Before | At HEAD |
|---|---|---|---|
| A1, 60 to 200 who came, marked and left | 6 of 6 | mod stopped, or marks never back | 6,914 steps at most, marks back in the first frame |
| A1, a look in full frames | 4 of 6 | 201 marks standing | 16 at most |
| A2, settings flood in a battle, 70 s | 6 of 7 (10 fps; 30 fps passed) | 1,186 to 1,211 waiting and growing | 114 to 129, the same as outside a battle |
| B2, B4 | 1 each | no arrow; mod stopped | pass |
| B3, behind 30 and 60 messages | 2 of 4 (0 and 12 passed) | marks lost | pass |
| B1, 32 random mixes | 4 of 4 | 18,007 to 18,423 steps | 17,898 steps at most |

- The other 3 of the 27 are `EveryTickCountsAtLeastTheStepsItTakes`, which now uses a field the old mod lacks, so they prove nothing.
  Before that change, seed 3 failed on the old mod with 373 steps for 370 counted. Now the nearest is 41 steps under its count.
- `AMemberLeftThatDoesNotReadSilencesNobody` passes on the old mod. It guards a fault in my first B3 fix, against which both cases failed.
- The relay test also passes on the old mod: it adds cover and fixes nothing.

### Checks at HEAD

| Check | Result |
|---|---|
| `tools/tests/net_relay_tests.sh` with the brief's filter, both vector files | exit 0: **338 total, 338 passed, 0 failed, 0 skipped** (Marks 84, Mod 146, Presence 77, guards 31) |
| `tools/unity.sh check` | exit 0, "FFXU compile ok" |
| `check-privacy.py`, `check-test-filter.py` | exit 0 both; all 3 classes selected |

The brief's presence vectors path does not exist. `/data/ff33-wt/mps-main/docs/presence-vectors.json` was used, as in Review 1.

### To know

- **The frame budget is still thin.** The worst frame of the committed tests is 17,916 steps of 18,000. Over 200 mixes (44,000 frames, not
  committed) the worst was 18,007, in one frame, so 7 over the limit the tests use; a call can be stopped from 20,000.
- **One test of the first round was changed.** In `AFloodOfMarksNeverStopsTheMod` with members leaving, member 7 now stays. With the B3
  fix, somebody who leaves and rejoins several times a second in a flood may have none of their marks shown.
- Only the final tree was tested, not each commit by itself.
- Still not run in a player.
- Left in `.scratch/mp-plugin-marks/` (not committed): `red-r1.txt`, `red-final.txt`, `head.txt`, `wide-head.txt`, `finalchecks.txt`,
  `probe-3-kinds.txt` (steps for each kind of message) and the scripts `fix1.sh` and `finalchecks.sh`.
