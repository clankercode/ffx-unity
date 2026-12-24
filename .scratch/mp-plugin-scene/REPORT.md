ready 1fcbaa41a7027e02b17ca669ef96ba95a4df0d06

# mp-plugin-scene: a friend's scene in our room, and walking as somebody of the room

`lib/scene_mirror.lua` and `lib/possess.lua` are done against a fake game. Nothing loads them yet: `main.lua` and
`mod.toml` are untouched, as asked. Neither has run in the game, with a real relay or with a desktop player.

| Commit | What |
|---|---|
| 4ef84c795 | channel 7 codec |
| 6769478cc | sending our scenes, playing a friend's |
| a3d8d37bd | Possess |
| b721b7af5 | nobody is borrowed by an old look at the room; joined tests; step counts with FFXU's own actor list |
| 1fcbaa41a | three more tests, for planted faults that nothing caught |

## Contract with `mp-scene-actors` (API 69)

The signatures are in the comments above `mirror.new` and `possess.new`. I read that lane's API 69 at its commit
6fab6e532 (not landed); nothing here ran against it. `deps` needs an adapter, because the two differ:

| The libraries | API 69 | The adapter |
|---|---|---|
| false from `pose` means the actor was taken: they release it and wait 2 s | false also for a value out of range | leave out `clip_start`, `clip_end` and `loops` unless `row.clip`, also an empty clip, negative `loops` and a negative `frame` |
| pass `t` and expect smooth playout between poses, 15 a second | "a pose is not smoothed" | **nobody does this yet**: without it people move in steps |
| `release_all()` is the scene's actors only | `release_all_actors()` is all of the mod's | release slot by slot, or Possess loses its people |
| `pose_npc` gives `facing` | takes `yaw` | rename |

- It gives everything back when the mod stops, which the libraries cannot do themselves.
- It also gives all back when a menu opens. The libraries hold through 500 ms of menu, so they notice at the next pose and ask
  again 2 s later.
- `ffxu.field.actors()` has no clip range, loops, held or restart count. Until its rows carry them they go out as 0, and a
  repeated motion does not restart for the others.
- Not checked: that FFXU's motion numbers are the desktop's.

## For `mp-plugin-integrate`

- `room:open(Mirror.CHANNEL, Mirror.KIND, Mirror.MOST)`, then `mirror:tick(ffxu.state, spare)` and `possess:tick(ffxu.state)` once a
  frame. Pass every pose that reads to `possess:heard(id, p)`.
- Call `mirror:reset()` **before** LeaveRoom goes out, or the others wait 2 s for the End.
- `lib/pose.lua` writes "nobody" in every Pose. Wrap its payload in `Possess.stamp(payload, possess:fields())`, and count a
  change of those fields as a change, so that a start or stop goes out at once.
- `deps.taken = mirror:has`, and `deps.borrow` refuses where `possess:has(slot)`. A test holds the two apart this way.
- Hide a member's figure while `possess:plays(id)`; move it by `deps.lead` while their scene runs.
- **Count scene messages dearer in `main.lua`.** `lib/room.lua` takes 351 steps to look at one of 48 actors, and `take_messages`
  counts 289. By that arithmetic a flood of them takes up to about 3,300 steps a frame more than it believes.

## Choices

- Unknown flag bits refuse the frame, as the desktop mod does. There are no scene mirror vectors in its docs: the layout
  comes from `mod.md` 3.6 and is tested against bytes written in C#.
- The End waits for one second of free walking (a scene may hand back control briefly). It is sent at once on a battle, a
  load, another room or `reset()`.
- A scene is `cutscene` or `no_player` in `ffxu.state.scene`, without a battle, a load or a menu. When nobody is the player's, the
  lead is guessed by the last leader's model. Both need a look in the real game.
- One scene is watched at a time: the lowest player id's, until it ends.

## Steps in a frame (a mod may always do 20,000)

| Case | Most |
|---|---|
| 100 frames of 48 actors at once, six kinds, good and hostile | 5,255 |
| sending 48 of 49 actors | 3,929 |
| no scene | 367 |
| Possess: 15 others as 15 people, all with new poses | 3,670 |
| Possess: each of them as another person every frame | 7,772 |

API 69's own charges are not in these figures: 32 a borrow and 24 a pose.

**The first row is what the library adds.** `lib/room.lua`'s own look at each message comes before it: 100 messages at 351 steps
are about 35,000, so the brief's 8,000 does not hold for a whole flood in one frame. `main.lua` spreads it over several.

To stay within these figures a crowd is spread over several frames. So 48 actors go out 6 times a second at 30 fps, 12 at 60
and 14 at 144; up to 16 actors reach 14 to 15 at each (`send-rates.txt`).

## Checks, on 1fcbaa41a

| Check | Result |
|---|---|
| `tools/unity.sh check` | **not run on this commit**: exit 0, "compile ok" on b721b7af5 (below) |
| `check-test-filter.py --base 8367fbdb4` | ok, exit 0 |
| `tools/unity.sh test EditMode` with the brief's filter | 420 cases: 416 passed, 0 failed, 4 skipped, exit 0 |
| `check-privacy.py` | clean, exit 0 |

**The compile check:** on the last commit it waited 2,310 s and then 8,130 s for a build slot and never got one, so I withdrew it.
1fcbaa41a changes only `MultiplayerSceneTests.cs` (41 lines), and the Unity test run above compiled that commit without an error.
Run `tools/unity.sh check` once before landing.

`MultiplayerSceneTests`: 166 of 166. The four skipped are `MultiplayerModTests` (3) and `MultiplayerPresenceTests` (1), which need a
relay program or its vectors.

**Red, then green** (a quick runner outside Unity, for iterating):

| Step | Before | After |
|---|---|---|
| Item 1 | 12 failed | 12 passed |
| Item 2 | 51 failed, 12 passed | 77 passed |
| Item 3 | 75 failed, 77 passed | 152 passed |
| Old looks, late drop | 7 failed, 155 passed | 162 passed |
| Borrowed twice | 1 failed | 163 passed |

Tests were added and a few changed between red and green. Two changes matter: a watched member who starts to send nonsense
keeps our people for up to 2 s (first written: none), and a friend's change of person may take 0.1 s.

**Planted faults:** 49 in the two libraries, one at a time. 46 were caught at once. The other three got a test each (1fcbaa41a), and
those catch them (`mutants.txt`, `mutants-2.txt`).

## Left in `.scratch/mp-plugin-scene/`

This report, the red and green lists, the final logs (`run1/`: those of b721b7af5), `mutants.*`, `send-rates.txt` and the quick runner (`harness/`).
