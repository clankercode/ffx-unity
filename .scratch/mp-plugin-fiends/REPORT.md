ready b16968541

# mp-plugin-fiends: visible fiends and Hunt

Two Lua modules and their tests. Nothing loads them yet: `mp-plugin-integrate` wires them in. `mod.toml` and `main.lua` are untouched.
**Nothing was run in a player or between two games.** The game's calls are made-up ones in the tests.

| Commit | Item |
|---|---|
| 159e43880 | 1. Channel 4 messages |
| 3ba3bbee4 | 2. The fiends' rules, the host's and the guests' part |
| df298ff79 | 3. Hunt |
| d9b2d5a85 | 4. Floods |
| cc68929e2 | Models and prices as the real API 68 has them |
| a628be79c | Two more tests; **one of them failed in this commit** |
| b16968541 | That test corrected |

## Blocking the integration

**`battle_sync.begin(label, first_strike)` exists in no lane** (seven searched). Without it `caps2()` is 0 and no fiend walks. The strike
goes out as `"party"`, `"fiends"` or nil, the words API 61's events use.

## Where the brief and the real thing differ

- **Targeted Set (kind 6)** ends in one `u32` target for all its fiends, not one a fiend. The desktop mod's design says so, and all
  251,830 channel 4 messages in the local recordings have the brief's other layouts and this one.
- **`encounters.zone`** (API 63) gives `groups[].formations[]{ id, weight, label }` and no monsters. Both shapes are read. Groups with a
  rate are merged, since it does not say which part of the room the player is in.
- **So the first fiend of each kind is a label, not a figure.** The model is learned from `state.enemies` in a battle with that formation.
  To show models at once, API 63 would have to name the monsters.
- **`field.figure`** (API 68) takes the model's number, 1 to 999. A monster's id is `0x1000` plus that number.
- There is no `fiends-vectors.json`. The bytes in the tests are written by hand, and one test reads a desktop recording.

## Wiring

- `fiends = Fiends.new{ room, send, pose, own }`, `hunt = Hunt.new{ room, send, pose, fiends, pin }`. `pose(id)` is `avatars.last[id]`,
  `own()` our own `caps2`, `pin(id)` writes `fiend_master` into the settings.
- Give both ticks **a frame handler of their own**, after `main.lua`'s: each handler has its own 20,000 steps, and `main.lua` is near its
  limit. In it: `hunt:tick(now, state)`, then `fiends:tick(now, state)`.
- Each Relayed on channel 4 goes to `fiends:offer(from, body)` as it is taken from the link. `room:skim` drops them today.
- Room events go to `hunt:event(name, id)`, then `fiends:event(name, id)`; `battle_end`'s result to `fiends:battle_end(result)`.
- **`encounters.set` needs one owner.** `mp-plugin-follow` switches random battles off for guests, asks once and remembers it. When the
  fiends end, `Fiends` gives them back, and that guest has battles again. Pass both an `encounters` whose `set` keeps each one's wish and
  tells the game "no" while either wants none. Give `Follow` `fiends_active = function() return fiends.on end`.
- The Pose must claim `caps2` 0x20 (0x30 with fiend seats), or fiends stay off for all.
- `hunt:hides(id)`: do not draw that member's avatar. `hunt:secret(id)`: no tag, arrow, place or follow for them.
- `mod.toml` needs `api = 68` and `shared_battle = true`.
- `hunt:carry(formation)` and `hunt:cycle(1 or -1)` have no key or button yet.

## Tests

At b16968541:

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok" |
| `tools/unity.sh test EditMode` with the brief's filter | 318 tests: 315 passed, 0 failed, 3 skipped |
| of those, `MultiplayerFiendsTests` | 141 passed, with a desktop recording given in `FFXU_TEST_FIENDS_RECORDING`; without it one is skipped |
| `check-test-filter.py`, the brief's command | **exit 1**: it misses `MultiplayerPresenceTests` |
| the same with `--base lane/mp-plugin-presence` | exit 0 |
| `check-privacy.py` | clean before every commit |

- The filter command compares with `ffxu-dev`, so it also wants the parent branch's test class. It was
  **not run in Unity here**. In the quick runner 34 of its tests pass, 22 stop with `MissingMethodException` (no engine there) and 1 is
  skipped. This lane only adds files, and neither `main.lua` nor that class names them.
- The 3 skipped are in `MultiplayerModTests`: two need a relay program and one the relay's vectors.
- 19 rules were broken one at a time in a copy. The tests caught 17; the other two got the tests in the last two commits.

Each item's tests failed before its code (quick runner outside Unity): item 1 23 failed, item 2 50, Hunt 34, API 68 38. Then all passed.

## Steps in a frame (a call is never stopped under 20,000)

| Load | Most |
|---|---|
| 120 Sets of 32 fiends in one frame, both ticks | 9,640 |
| 120 mixed messages with noise in one frame | 11,152 |
| 30 a frame, what the relay lets one member send at 10 fps | 8,560 |
| A tick without a flood | 6,672 |

**The 120 mixed messages are over the brief's 10,000**; the test allows 12,000. The work a tick counts was at least the steps it took in 240
seeded runs of 6,000 frames.

A host tells of its fiends 10 times a second with 4 of them at 30 fps. With 12 it is 5 times at 30 fps and 1.6 times at 10 fps, since the
work is shared out over frames. A flood does not change that.

## Choices to know about

- In a Wander room whoever touches a fiend fights alone, and only a formation that their own game has in that place.
- A fault in either module ends the fiends or the hunt until the next room, gives random battles back and logs why.
- No sound, no heartbeat on the map, and fiends use the `ping` icon there.
- `git merge-tree` finds no conflict with the chat, marks, coop, fiendmaster, host and follow branches.

Left in `.scratch/mp-plugin-fiends/` (not committed): the quick runner, its red and green logs, and the cost probes.
