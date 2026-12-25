# mp-plugin-polish: the five minors of mp-plugin-integrate's review 1

| Minor | Fix | Red, then green |
| --- | --- | --- |
| 1, flaky price test | 24 people a call instead of 48; each measured call must stay under 18,000 steps | 21,226 steps, now about 10,600 |
| 2, lost Overdrive results | `battle:tick` keeps a result there is no room for, and all behind it, for a later frame | links 30 s and 55 s late: 5 lost and DESYNC, now 0 lost and in step |
| 3, README | 15 fps and 18,800 steps with everything on; the exceptions at 10 fps are named | a guard, not a fix: its test passes on the old code too |
| 4, `mp-pair.sh` | `note` writes to a copy of the first output, which background programs do not inherit | TERM during the verdict: failed 3 of 3, now passes |
| 5, lobby height | the list is 102 high for Co-op, 84 for Fiend Master, 156 for Wander | 11 to 67 over with 2 to 64 rooms, now 0 |

**Minor 2 goes further than the brief.** Results that still wait to be checked count against the four, so a later frame may have
room for one only. Only results that can still count are kept: when all were, three players flooding together filled the row
at 10 fps and the host dropped out. A test covers that.

## Fix 1: review 1's major

**Two or three players who flood with results no longer put a slow host out of the battle.** A result that finds its player full and
cannot count was charged 1,770 steps before it was dropped, so the host read less than came in and its row of 1,024 filled. Now
`battle:tick` asks first: one that can still count waits, any other is dropped for 700 steps. `judging()` holds that price, so
`needs()` sets the same aside. A drop takes 364 to 590 steps when measured. At 400 the mod was stopped in a flood of reels.

| 180 s floods, the host | `351c14c44` | `49f796681` | Fix 1 |
| --- | --- | --- | --- |
| Three flood, 10 fps (the lane's test, was 60 s) | stays | out after 135 s | stays, 55 in the row |
| Two flood, 10 fps, Take Turns, all at once | stays | out after 159 s | stays, 394 in the row |
| Two flood, 10 fps, Take Turns, spread out | stays | out after 98 s | stays, 370 in the row |
| Three flood, 15 fps, Take Turns, spread out | stays | out after 65 s | stays, 580 in the row |

- These four are tests now. The last three send results that can still count.
- The review's 16 mixtures: the host stays in all of them, also in the four at 10 fps with three players, which the base lost in
  the review's runs. Six of them (all with Take Turns) ran for 600 s: the row stops growing within the first minute.
- Links 9, 20, 30 and 55 s late: 0 lost, in step, in order, at most 4 a frame. The base fails all four. 9 and 20 s are new cases.
- The Fix 1 column and the late links gave the same figures in Unity. The older columns, the mixtures, the 600 s runs, the price
  of a drop and the try at 400 are from outside Unity only.

## Checks, at e97eba3ea

| Check | Result |
| --- | --- |
| `net_relay_tests.sh`, seven classes and the guards | 1455 passed, 0 failed, inconclusive or skipped |
| `mp_pair_tests.sh`, ten times | 10 of 10 (at e4a6b902a; not run again, nothing of it changed) |
| `tools/unity.sh check` | `FFXU compile ok` |
| privacy, test filter, `merge-tree` | exit 0 |

Most steps: core 17,843 (`lib/overdrive.lua` alone in its own test 17,861), fiends 5,998, blitzball 14,318, duels 10,279, scenes
14,962. Everything at once: 17,269.

## Know this

- **18,800 is the review's figure** (18,724, outside Unity); my mixtures reached 17,484. The new test allows 18,800, not 18,000.
- With everything on, no battle began within 20 s in 12 of 12 mixtures at 10 fps and 10 of 12 at 12 fps. All 24 at 15 and 30 fps
  were played to the end (outside Unity, first version of minor 2).
- A flood still slows a 10 fps host: 18 turns a minute with three players in the lane's test, as on the base.
- **Seen, not changed:** while the host's role is on offer, guests refuse a Start. The new test makes no offers then.
- Not run: a real player, x-left, the public relay.

Left in `.scratch/mp-plugin-polish/`: `full.sh`, `q.sh`, `harness/`, `LongProbe.cs`, `CostProbe.cs`, logs
(`f1-*` are Fix 1's).
