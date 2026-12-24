ready f38ce0923aeceea15ea1dc363730af967f657420

# mp-plugin-scene: a friend's scene in our room, and walking as somebody of the room

Tested against a fake game only: no real game, relay or desktop player. Nothing loads the two libraries yet.

## Fix round 1

1. We send only what a desktop reads: its own reader took all 8,117 odd frames we wrote.
2. A held clip is played with `loops = 1`.
3. `release(slot)` for each person; `release_all` is gone.
4. Both ticks take `(state, most)`, include API 69's charges and return the steps they counted.
5. Table below.
6. New tests catch the missed faults.

## Adapter to API 69

| The libraries | The adapter |
|---|---|
| `pose` false: taken back, asked again after 2 s | API 69 also refuses bad values: cap `frame` to 0..1,000,000; pass clip and loops only if `row.clip`, `clip_start` < `clip_end` <= 1,000,000 and loops >= 0 |
| `pose_npc`: `facing`, gait -1 (unknown) | `yaw`, gait `min(speed / 1.5, 200)` |
| 15 poses a second with `t` | **nobody smooths them yet** |

Never call `release_all_actors()`: it takes Possess's too.

## For `mp-plugin-integrate`

- Raise `api` to 69, open the mirror's channel, tick both once a frame, pass poses to `possess:heard`.
- `mirror:reset()` before LeaveRoom, then no tick until RoomLeft.
- Our Pose: `Possess.stamp(payload, possess:fields())`.
- `deps.taken = mirror:has`; `deps.borrow` refuses if `possess:has(slot)`.
- `lib/room.lua` takes 351 steps a scene message; `main.lua` counts 289.

| Steps | WORK (default) | LEAST (all gets done) | FLOOR (`most` = 0) | Measured |
|---|---|---|---|---|
| mirror | 6,000 | 5,200 | 5,100 | 5,385 |
| Possess | 6,200 | 4,200 | 2,000 | 5,564 |

`main.lua` plans up to 17,650 of 20,000: **it must plan less in a room**, or both FLOORs do not fit.
Below LEAST people may stand still.

## Checks on f38ce0923

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `check-test-filter.py` | ok |
| `tools/unity.sh test EditMode`, brief's filter | 508 cases: 504 passed, 0 failed, 4 skipped (no relay here) |
| `check-privacy.py` | clean |
| Planted faults | 94 of 95 caught; the other (a look at our room outlives a change of sender) is harmless |

Not checked: motion numbers and slots in the real game. Left in `.scratch/`: logs, faults, quick runner.
