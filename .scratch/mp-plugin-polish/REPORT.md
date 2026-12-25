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

## Checks, at e4a6b902a

| Check | Result |
| --- | --- |
| `net_relay_tests.sh`, seven classes and the guards | 1450 passed, 0 failed, inconclusive or skipped |
| `mp_pair_tests.sh`, ten times | 10 of 10 |
| `tools/unity.sh check` | `FFXU compile ok` |
| privacy, test filter, `merge-tree` | exit 0 |

Most steps: core 17,839 (`lib/overdrive.lua` alone in its own test 17,861), fiends 5,998, blitzball 14,318, duels 10,279, scenes
14,962. An earlier full run failed one test (18,051 steps, my first version of minor 2); I changed the code and ran all again.

## Know this

- **18,800 is the review's figure** (18,724, outside Unity); my mixtures reached 17,484. The new test allows 18,800, not 18,000.
- With everything on, no battle began within 20 s in 12 of 12 mixtures at 10 fps and 10 of 12 at 12 fps. All 24 at 15 and 30 fps
  were played to the end (outside Unity, first version of minor 2).
- Three players flooding with results slow a 10 fps host more than before: 14 turns a minute, not 21.
- **Seen, not changed:** while the host's role is on offer, guests refuse a Start. The new test makes no offers then.
- Not run: a real player, x-left, the public relay.

Left in `.scratch/mp-plugin-polish/`: `full.sh`, `q.sh`, `harness/`, logs.
