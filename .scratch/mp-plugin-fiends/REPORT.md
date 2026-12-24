ready 2de4ac9c6

# mp-plugin-fiends: visible fiends and Hunt, review 1 fixed

Nothing loads the modules yet. **Not run in a player, between two games or against a desktop client.**

| # | Fix |
|---|---|
| 1 | The codec alone turns `facing` (`pi/2 - facing`, both ways) |
| 2 | A fiend that caught a Wander guest stays until their Pose says Battle, 1,000 ms at most |
| 3 | Without a floor to ask, fiends stand still |
| 4 | Typing (64) no longer protects, from fiends or in a Hunt |
| 5 | Where random battles are off, hunters and Wander guests start none |
| 6 | An id leaves `fought` once a Set lacks it, also during our battle |
| 7 | Random battles come back first; every removal is guarded |
| 8 | Comment rewritten |
| 9 | `host_zone` removed |
| Pin | A pin on the host counts for nothing, as in `lib/follow.lua` |

Also: a Wander guest is not touched for 2.5 s after their battle. A Spawn's steps are counted.

| Check | Result |
|---|---|
| New tests, old libraries (quick runner) | 144 passed, **35 failed** |
| New tests, new libraries (quick runner) | **179 passed, 0 failed** |
| 23 rules broken one at a time | all caught, one only after 2de4ac9c6 |
| `unity.sh test EditMode`, the brief's filter and recording | 356: **353 passed, 0 failed**, 3 skipped (they need a relay program or its vectors) |
| `unity.sh check` | "FFXU compile ok" at e099b09a0. Not run at 2de4ac9c6 (tests only), which the EditMode run compiled |
| `check-test-filter.py`, base 8367fbdb4 | exit 0 |
| `check-privacy.py` | clean |

- Two simulated games, 20, 60 and 80 ms each way, guest running at 37 and 63 units/s: 24 of 24 battles each (at 20 ms before the
  fix too).
- A facing under a millionth of a radian may not come back to the byte.
- 120 mixed messages in a frame take 11,131 steps; the first brief said 10,000.

## For the integration

- **`battle_sync.begin(label, first_strike)` was in no lane when searched.** Without it no fiend walks. It must refuse in a menu, talk or cutscene.
- **`encounters.set` needs one owner**: `mp-plugin-follow` sets it too.
- Both ticks in a frame handler of their own, the hunt's first; room events in the same order.
- Channel 4: `fiends:offer(from, body)`. `battle_end`: `fiends:battle_end(result)`.
- Pose `caps2`: 0x20 (0x30 with fiend seats). `mod.toml`: `api = 68`, `shared_battle = true`.
- `hunt:hides(id)`: no avatar. `hunt:secret(id)`: no tag, arrow, place or follow. `hunt:carry`, `hunt:cycle`: no key yet.
- A formation's first fiend is a label until a battle teaches its model.

Left in `.scratch/`: runner, logs, scripts.
