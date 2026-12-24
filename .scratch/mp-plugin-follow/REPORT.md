ready 77c7df54af8dc60316a925ecdeeb16a02add95c2

# mp-plugin-follow: guests without random battles, and following the host

`lib/follow.lua` (295 lines) and `MultiplayerFollowTests.cs` (59 cases) are done and pass in Unity. Nothing loads the
library yet: `main.lua` and `mod.toml` are untouched, as asked. It has not run in the game or against the real API 63.

| Commit | What |
|---|---|
| 50fbb4caa | a guest has no random battles of their own |
| 94f9097a4 | the offer to go where the host is, and the jump on a press only |
| 77c7df54a | the step limits of a frame |

## Where the brief did not fit

1. **F10 is FFXU's own Settings key**, so FFXU refuses it to every mod. `follow:bind()` asks for F10 and then takes 8, 7 or
   6, and the banner names the key it got (`[8]` with default keys). Real F10 would need a change in FFXU: the owner's call.
2. **`places.name()` takes the game's place index, not a room number.** The banner uses the host's Place message, else the
   game's own name if we were in that room ourselves (needs `ffxu.state.place`, API 65), else "another room".
3. **200 poses in one frame take 5,533 steps, over the 5,000 asked for.** 3,629 of them are the test's own loop and calls.
   The first such frame takes 7,124. The test therefore limits the count without the loop. `main.lua` passes on one
   pose a frame, which takes 613 steps at most (2,209 in the first frame).
4. **The brief's filter check fails against `ffxu-dev`** (exit 1): it also lists `MultiplayerPresenceTests`, which came with the
   base branch. Against this lane's base (`--base 8367fbdb4`) it passes.

## For mp-plugin-integrate

- **`mod.toml`:** `api = 65` and `shared_battle = true` (beside `net = true`). Without `shared_battle` every `set` and `warp` is
  refused. Land API 63 first.
- **`wiring.diff`** in this folder is a trial of the `main.lua` changes, not committed. It does not draw the banner yet:
  `follow:banner()` gives `{ text, items }` for a window, or nil.
- **Step limit.** Calling `follow:tick()` every frame without counting it broke 9 flood tests (up to 19,312 steps; the limit is
  18,000). The diff counts it (900, or 2,900 with unread settings) and puts it off in a full frame. Most then: 17,951.
  The other lanes add work of their own, so measure again after merging.
- **One wired test is not judged:** `SettingsAtTheRelaysLimitsDoNotFillTheInboxWhileOthersWalk(10,16)` passed unwired in my
  quick runner, and wired it reaches an engine call the runner lacks. Run `MultiplayerMod|MultiplayerPresence` in Unity.
- **A trade in the diff:** it leaves out `follow:on_room_updated()`, because a flood of settings makes that dear. A changed setting
  then counts at the next `tick()`, a few frames late at worst. The library itself reacts at once when it is called.
- **`deps.fiends_active()`** should come from `mp-plugin-fiends`. Without it, a Hunt or `overworld_fiends = true` turns random
  battles off even when no fiends can be shown.
- `accept_jump()` belongs to the key (`follow:press(name)`) and the banner's button only.

## Behaviour worth knowing

- While nobody hosts during a handover, we still count as a guest. Alone in the room, random battles are back.
- A refused `set` is tried again after 0.5, 1, 2, 4 and then every 8 s. A refused jump is said once and never retried.
- After a jump, the next press and the next offer wait 2 s.
- No offer goes out for a host who is no longer a member, or when the host moved away and back between two frames.

## Checks, on 77c7df54a

| Check | Result |
|---|---|
| `tools/unity.sh check` | compile ok, exit 0 |
| `check-test-filter.py`, as in the brief | exit 1 (point 4) |
| `check-test-filter.py --base 8367fbdb4` | ok, exit 0 |
| `tools/unity.sh test EditMode` with the brief's filter | 236 cases: 233 passed, 0 failed, 3 skipped, exit 0 |
| `check-privacy.py` | clean |

The three skipped are `MultiplayerModTests` that need a relay program or its vectors. `MultiplayerFollowTests`: 59 of 59.

**Red, then green** (quick runner outside Unity, for iterating only):

| Step | Before | After |
|---|---|---|
| Item 1 | 19 failed | 19 passed |
| Item 2 | 33 failed, 19 passed | 55 passed, 2 need Unity |
| Item 3 | 2 step tests failed (16,535 steps for 250 poses) | passed after a cheaper pose path and the limits of point 3 |

- The three banner and key tests, and the one for a host who left, were written together with their code: not seen red.
- 22 deliberate faults put into the library, among them a jump from a frame, a pose and a place, were all caught
  (`mutants.txt`).
- The jump rule is tested by 500 frames of hostile messages in 9 variants, and by a check that the source calls `warp` in
  `accept_jump()` alone.

**Steps a frame** (Hunt, 16 members): usual 373 to 613; 50 room changes 4,405; 4 KiB of new settings 2,879; other members
each frame 2,142.

## Not run

The game itself, two players over a real relay, API 63's real calls, and the banner on screen.

## Left in `.scratch/mp-plugin-follow/`

This report, `wiring.diff`, the red and green lists, the final logs, `mutants.*`, and the quick runner (`harness/`).
